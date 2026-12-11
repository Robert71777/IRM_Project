"""Blender 5.x (headless): SplintIt VR main-menu diorama, modelled after the SplintIt badge
(floating diamond tile with a cream stone border, grass, a winding river that pours over the edge as a
waterfall, a snow-capped mountain in the back corner, cartoon pines, rocks and white flowers).

Everything opaque shares ONE palette atlas (T_MenuPalette.png, 16 x 16 cells of 16 px; v inside a cell is a
dark -> light gradient) so the whole island is a single draw call. Vertex colour alpha = wind sway weight
(0 rigid .. 1 free) for SplintIt/MenuPalette. The water mesh has its own UVs (u across, v = metres along the
flow) and vertex alpha 0 = river, 1 = waterfall, read by SplintIt/MenuWater.

Front of every asset = Blender +Y (becomes Unity -Z: towards the player who looks down Unity +Z).

usage: blender --background --factory-startup --python build_island.py -- <art_mainmenu_dir> [preview.png]
writes <dir>/Models/MM_Island.fbx, MM_Platform.fbx, MM_Islets.fbx, MM_Clouds.fbx and <dir>/Textures/T_MenuPalette.png"""
import bpy, bmesh, math, os, random, struct, sys, zlib
from mathutils import Vector, Matrix, noise

ARGS = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
OUT = ARGS[0] if ARGS else os.path.abspath("mm_out")
PREVIEW = ARGS[1] if len(ARGS) > 1 else None

# ---------------------------------------------------------------- palette
GRID, CELL = 16, 16
PALETTE = {                      # key: (dark, light)  sRGB hex
    "grass":      ("#3E8A36", "#9AD35A"),
    "grass_dark": ("#2F6E30", "#6FB04A"),
    "bank":       ("#A99068", "#E9D8AA"),
    "stone":      ("#A6967C", "#F1E6CF"),
    "stone_dark": ("#6F6253", "#A89880"),
    "soil":       ("#4C3426", "#8A6346"),
    "rock":       ("#555B66", "#A9B1BC"),
    "rock_warm":  ("#6B625A", "#B9AEA1"),
    "snow":       ("#B9D3E6", "#FFFFFF"),
    "pine":       ("#1B5234", "#4FA055"),
    "pine_b":     ("#24603A", "#6AB65C"),
    "leaf":       ("#2F7D3A", "#8DCB55"),
    "bark":       ("#4A3022", "#86603F"),
    "petal":      ("#D9DCE0", "#FFFFFF"),
    "petal_pink": ("#E79AB8", "#FFD6E6"),
    "pollen":     ("#E39B1C", "#FFD94A"),
    "wood":       ("#7A5134", "#C9935E"),
    "accent":     ("#118E8C", "#5FF2EC"),
    "white":      ("#E6EEF2", "#FFFFFF"),
    "cloud":      ("#B9CCD6", "#FFFFFF"),
    "moss":       ("#4E7A35", "#8DB257"),
}
KEYS = list(PALETTE.keys())


def hex_rgb(h):
    h = h.lstrip("#")
    return tuple(int(h[i:i + 2], 16) for i in (0, 2, 4))


def write_palette(path):
    size = GRID * CELL
    rows = []
    for y in range(size):                     # PNG rows top -> bottom
        row = bytearray([0])
        cell_row = y // CELL                   # row 0 = top of the image
        for x in range(size):
            i = cell_row * GRID + x // CELL
            if i < len(KEYS):
                a, b = (hex_rgb(c) for c in PALETTE[KEYS[i]])
                # v increases upwards inside the cell: bottom pixel = dark, top = light
                t = 1.0 - ((y % CELL) + 0.5) / CELL
                t = min(max((t - 0.06) / 0.88, 0), 1)
                c = [round(a[k] + (b[k] - a[k]) * t) for k in range(3)]
            else:
                c = [255, 0, 255]
            row += bytes(c)
        rows.append(bytes(row))
    raw = b"".join(rows)

    def chunk(tag, data):
        return struct.pack(">I", len(data)) + tag + data + struct.pack(">I", zlib.crc32(tag + data) & 0xFFFFFFFF)
    png = b"\x89PNG\r\n\x1a\n" + chunk(b"IHDR", struct.pack(">IIBBBBB", size, size, 8, 2, 0, 0, 0)) + \
        chunk(b"IDAT", zlib.compress(raw, 9)) + chunk(b"IEND", b"")
    os.makedirs(os.path.dirname(path), exist_ok=True)
    open(path, "wb").write(png)
    print("palette", path)


def cell_uv(key, t):
    i = KEYS.index(key)
    col, row = i % GRID, i // GRID
    t = min(max(t, 0.06), 0.94)
    return ((col + 0.5) / GRID, 1.0 - (row + 1) / GRID + t / GRID)


def sstep(a, b, x):
    t = min(max((x - a) / (b - a), 0.0), 1.0)
    return t * t * (3 - 2 * t)


def n2(x, y, s=1.0, seed=0.0):
    return noise.noise(Vector((x * s + seed, y * s - seed * 0.7, seed * 0.31)))


# ---------------------------------------------------------------- mesh builder
class Asset:
    def __init__(self, name):
        self.name = name
        self.bm = bmesh.new()
        self.uv = self.bm.loops.layers.uv.new("UVMap")
        self.col = self.bm.loops.layers.color.new("Col")
        self.bend = {}

    def paint(self, faces, key, t=lambda co: 0.5, w=lambda co: 0.0, smooth=False, bend=None):
        for f in faces:
            f.smooth = smooth
            for l in f.loops:
                co = l.vert.co
                k = key if isinstance(key, str) else key(co)
                l[self.uv].uv = cell_uv(k, t(co))
                l[self.col] = (1.0, 1.0, 1.0, min(max(w(co), 0.0), 1.0))
            if bend is not None:
                for v in f.verts:
                    self.bend[v] = bend

    def faces_of(self, verts):
        return list({f for v in verts for f in v.link_faces})

    def blob(self, centre, scale, subdiv=1, jitter=0.12, seed=0, rot=0.0):
        r = bmesh.ops.create_icosphere(self.bm, subdivisions=subdiv, radius=1.0,
                                       matrix=Matrix.Translation(centre) @ Matrix.Rotation(rot, 4, "Z") @ Matrix.Diagonal((scale[0], scale[1], scale[2], 1)))
        rnd = random.Random(seed)
        for v in r["verts"]:
            n = (v.co - Vector(centre)).normalized()
            v.co += n * (noise.noise(v.co * 2.3 + Vector((seed * 1.3, seed * 0.7, 0))) * jitter * max(scale) + rnd.uniform(-0.25, 0.25) * jitter * 0.3 * max(scale))
        return self.faces_of(r["verts"])

    def box(self, centre, size, rot=0.0, bevel=0.0):
        r = bmesh.ops.create_cube(self.bm, size=1.0, matrix=Matrix.Translation(centre) @ Matrix.Rotation(rot, 4, "Z") @ Matrix.Diagonal((size[0], size[1], size[2], 1)))
        verts = r["verts"]
        if bevel > 0:
            edges = list({e for v in verts for e in v.link_edges})
            res = bmesh.ops.bevel(self.bm, geom=verts + edges, offset=bevel, segments=1, affect="EDGES", profile=0.5)
            verts = list({v for f in res["faces"] for v in f.verts} | set(v for v in verts if v.is_valid))
        return self.faces_of([v for v in verts if v.is_valid])

    def tube(self, pts, radii, sides=6, cap1=True):
        bm = self.bm
        rings = []
        for i, p in enumerate(pts):
            p = Vector(p)
            d = (Vector(pts[min(i + 1, len(pts) - 1)]) - Vector(pts[max(i - 1, 0)])).normalized()
            a = Vector((0, 0, 1)) if abs(d.z) < 0.9 else Vector((1, 0, 0))
            x = d.cross(a).normalized(); y = d.cross(x).normalized()
            rings.append([bm.verts.new(p + (x * math.cos(s * 2 * math.pi / sides) + y * math.sin(s * 2 * math.pi / sides)) * radii[i]) for s in range(sides)])
        faces = []
        for i in range(len(rings) - 1):
            for s in range(sides):
                faces.append(bm.faces.new((rings[i][s], rings[i][(s + 1) % sides], rings[i + 1][(s + 1) % sides], rings[i + 1][s])))
        if cap1:
            faces.append(bm.faces.new(rings[-1]))
        return faces

    def build(self, transform=None):
        bm = self.bm
        if transform is not None:
            bmesh.ops.transform(bm, matrix=transform, verts=bm.verts[:])
        bmesh.ops.recalc_face_normals(bm, faces=bm.faces[:])
        me = bpy.data.meshes.new(self.name)
        # custom (bent) normals: remember per-vertex bend before to_mesh invalidates the bmesh refs
        bm.verts.index_update()
        bend_idx = {v.index: (Vector(c) if transform is None else transform @ Vector(c), s) for v, (c, s) in self.bend.items() if v.is_valid}
        bm.to_mesh(me)
        bm.free()
        obj = bpy.data.objects.new(self.name, me)
        bpy.context.collection.objects.link(obj)
        if bend_idx:
            me.update()
            normals = []
            for poly in me.polygons:
                fn = Vector(poly.normal)
                for li in poly.loop_indices:
                    vi = me.loops[li].vertex_index
                    if vi in bend_idx and poly.use_smooth:
                        c, s = bend_idx[vi]
                        d = (Vector(me.vertices[vi].co) - c)
                        d = d.normalized() if d.length > 1e-6 else fn
                        normals.append((fn * (1 - s) + d * s).normalized())
                    else:
                        normals.append(fn if not poly.use_smooth else Vector(me.vertices[vi].normal))
            me.normals_split_custom_set(normals)
        return obj


# ---------------------------------------------------------------- island layout (square coords, rotated 45 deg at the end)
H = 1.08            # half side of the tile (corner-to-corner 3.05 m)
BW = 0.13           # stone border width
HI = H - BW
TOP = 0.0
RIVER_W = 0.17
MOUNT = [((-0.52, -0.52), 0.74, 1.42, 3), ((-0.02, -0.82), 0.38, 0.78, 5), ((-0.84, -0.04), 0.38, 0.66, 9)]
RIVER_PTS = [(0.06, -0.50), (0.24, -0.33), (0.20, -0.08), (-0.02, 0.10), (-0.10, 0.34), (0.04, 0.58), (0.22, 0.74), (0.27, 0.92), (0.28, H + 0.03)]


def catmull(pts, per=10):
    out = []
    P = [Vector((p[0], p[1])) for p in pts]
    P = [P[0] * 2 - P[1]] + P + [P[-1] * 2 - P[-2]]
    for i in range(1, len(P) - 2):
        p0, p1, p2, p3 = P[i - 1], P[i], P[i + 1], P[i + 2]
        for k in range(per):
            t = k / per
            out.append(0.5 * ((2 * p1) + (-p0 + p2) * t + (2 * p0 - 5 * p1 + 4 * p2 - p3) * t * t + (-p0 + 3 * p1 - 3 * p2 + p3) * t * t * t))
    out.append(P[-2])
    return out


RIVER = catmull(RIVER_PTS, 12)


def river_dist(u, v):
    p = Vector((u, v))
    best, along = 1e9, 0.0
    acc = 0.0
    for i in range(len(RIVER) - 1):
        a, b = RIVER[i], RIVER[i + 1]
        ab = b - a
        L = ab.length
        t = max(0.0, min(1.0, (p - a).dot(ab) / (L * L)))
        d = (a + ab * t - p).length
        if d < best:
            best, along = d, acc + L * t
        acc += L
    return best, along


def river_half_width(along):
    # narrow spring at the source, widening downstream
    return RIVER_W * 0.5 * (0.55 + 0.45 * sstep(0.0, 0.6, along))


def mountain_height(u, v):
    h = 0.0
    for (cu, cv), r, mh, seed in MOUNT:
        d = math.hypot(u - cu, v - cv)
        if d < r:
            k = 1 - d / r
            h = max(h, mh * k ** 1.25)
    return h


def ground_h(u, v):
    z = TOP + 0.018 * n2(u, v, 3.1, 1.7) + 0.012 * n2(u, v, 7.3, 4.1)
    z += 0.05 * sstep(0.2, -0.9, u + v)         # gentle rise towards the back corner
    d, along = river_dist(u, v)
    hw = river_half_width(along)
    z -= 0.065 * (1 - sstep(hw * 0.6, hw + 0.06, d))
    return z


def to_world():
    return Matrix.Rotation(math.radians(45), 4, "Z")


# ---------------------------------------------------------------- parts
def grass_top(A):
    N = 46
    bm = A.bm
    grid = [[bm.verts.new((-HI + 2 * HI * i / N, -HI + 2 * HI * j / N, 0)) for j in range(N + 1)] for i in range(N + 1)]
    for i in range(N + 1):
        for j in range(N + 1):
            v = grid[i][j]
            v.co.z = ground_h(v.co.x, v.co.y)
    faces = []
    for i in range(N):
        for j in range(N):
            a, b, c, d = grid[i][j], grid[i + 1][j], grid[i + 1][j + 1], grid[i][j + 1]
            # split along the shorter diagonal so the river banks stay smooth
            if (a.co - c.co).length < (b.co - d.co).length:
                faces += [bm.faces.new((a, b, c)), bm.faces.new((a, c, d))]
            else:
                faces += [bm.faces.new((a, b, d)), bm.faces.new((b, c, d))]

    def key(co):
        d, along = river_dist(co.x, co.y)
        return "bank" if d < river_half_width(along) + 0.03 else "grass"
    for f in faces:
        c = f.calc_center_median()
        d, along = river_dist(c.x, c.y)
        hw = river_half_width(along)
        if d < hw + 0.028:
            A.paint([f], "bank", t=lambda co: 0.35 + 0.4 * n2(co.x, co.y, 9, 2) + 0.2, smooth=True)
        else:
            shade = 0.55 + 0.25 * n2(c.x, c.y, 2.2, 5.0) + 0.1 * n2(c.x, c.y, 6.0, 1.0)
            near_rim = max(abs(c.x), abs(c.y)) > HI - 0.06
            A.paint([f], "grass", t=lambda co, s=shade, r=near_rim: s - (0.18 if r else 0) + 0.15 * sstep(-0.5, 0.9, co.x + co.y), smooth=True)
    # skirt down to the border base so no gaps show between grass and stones
    ring = []
    for i in range(N + 1): ring.append(grid[i][0])
    for j in range(1, N + 1): ring.append(grid[N][j])
    for i in range(N - 1, -1, -1): ring.append(grid[i][N])
    for j in range(N - 1, 0, -1): ring.append(grid[0][j])
    low = [bm.verts.new((v.co.x, v.co.y, -0.16)) for v in ring]
    sk = []
    for k in range(len(ring)):
        a, b = ring[k], ring[(k + 1) % len(ring)]
        c, d = low[(k + 1) % len(ring)], low[k]
        sk.append(bm.faces.new((a, b, c, d)))
    A.paint(sk, "soil", t=lambda co: 0.3)


def stone_border(A, rnd):
    notch = (0.28 - 0.16, 0.28 + 0.16)            # river exit on the v = +H edge, u in notch range
    for side in range(4):
        # walk each edge; side 0: v=-H (u from -H..H), 1: u=+H, 2: v=+H, 3: u=-H
        pos = -H
        while pos < H - 1e-4:
            L = min(rnd.uniform(0.22, 0.32), H - pos)
            if H - (pos + L) < 0.12: L = H - pos
            a, b = pos + 0.006, pos + L - 0.006
            mid = (a + b) / 2
            in_notch = side == 2 and b > notch[0] and a < notch[1]
            top = 0.045 + rnd.uniform(-0.012, 0.012)
            if in_notch: top = -0.045
            zc = (top - 0.16) / 2
            hgt = top + 0.16
            if side == 0: c, s = (mid, -H + BW / 2, zc), (b - a, BW - 0.012, hgt)
            elif side == 1: c, s = (H - BW / 2, mid, zc), (BW - 0.012, b - a, hgt)
            elif side == 2: c, s = (mid, H - BW / 2, zc), (b - a, BW - 0.012, hgt)
            else: c, s = (-H + BW / 2, mid, zc), (BW - 0.012, b - a, hgt)
            # corner blocks: square them off so the corners read as one big cornerstone
            faces = A.box(c, s, bevel=0.016)
            tone = rnd.uniform(0.5, 0.82)
            A.paint(faces, "stone", t=lambda co, tone=tone, top=top: tone + (0.14 if co.z > top - 0.02 else -0.1 if co.z < -0.1 else 0.0))
            pos += L
    # base slab under the border
    faces = A.box((0, 0, -0.19), (2 * H + 0.012, 2 * H + 0.012, 0.07), bevel=0.015)
    A.paint(faces, "stone_dark", t=lambda co: 0.45 + 0.2 * (co.z > -0.17))


def underside(A, rnd):
    bm = A.bm
    seg = 40
    rings = []
    profile = [(-0.22, 1.0), (-0.38, 0.93), (-0.6, 0.78), (-0.85, 0.58), (-1.1, 0.38), (-1.33, 0.2), (-1.5, 0.07)]
    for k, (z, s) in enumerate(profile):
        ring = []
        for i in range(seg):
            ang = i / seg * 2 * math.pi
            # square-ish cross-section that rounds off with depth
            cx, cy = math.cos(ang), math.sin(ang)
            sq = 1.0 / max(abs(cx), abs(cy))
            r = H * s * (sq * (1 - k / len(profile)) + 1.12 * (k / len(profile)))
            r = min(r, H * 1.0 * sq)
            jit = 1 + 0.12 * noise.noise(Vector((cx * 2.2, cy * 2.2, z * 2.5 + 3))) * (k > 0)
            ring.append(bm.verts.new((cx * r * jit, cy * r * jit, z + (0.06 * noise.noise(Vector((cx * 3, cy * 3, 7))) if k > 0 else 0))))
        rings.append(ring)
    faces = []
    for k in range(len(rings) - 1):
        for i in range(seg):
            faces.append(bm.faces.new((rings[k][i], rings[k + 1][i], rings[k + 1][(i + 1) % seg], rings[k][(i + 1) % seg])))
    tip = bm.verts.new((0.03, -0.02, -1.68))
    for i in range(seg):
        faces.append(bm.faces.new((rings[-1][i], tip, rings[-1][(i + 1) % seg])))
    A.paint(faces, lambda co: "soil" if co.z > -0.45 + 0.05 * noise.noise(Vector((co.x * 4, co.y * 4, 1))) else "rock_warm",
            t=lambda co: 0.25 + 0.5 * (co.z + 1.8) / 1.4 + 0.15 * noise.noise(Vector((co.x * 6, co.y * 6, co.z * 6))))
    # little rocks floating under the island
    for i, (p, s) in enumerate([((0.55, 0.62, -1.15), 0.12), ((-0.72, 0.35, -1.0), 0.09), ((0.15, -0.8, -1.3), 0.08), ((0.9, -0.2, -0.85), 0.06)]):
        f = A.blob(p, (s, s, s * 1.3), 1, 0.25, seed=40 + i)
        A.paint(f, "rock_warm", t=lambda co, z0=p[2]: 0.3 + 0.6 * sstep(z0 - 0.15, z0 + 0.12, co.z))


def mountains(A):
    bm = A.bm
    for (cu, cv), r, mh, seed in MOUNT:
        seg, rings_n = 13, 7
        rings = []
        for k in range(rings_n):
            f = k / rings_n
            rr = r * (1 - f) ** 0.9
            ring = []
            for i in range(seg):
                ang = i / seg * 2 * math.pi + seed
                jr = rr * (1 + 0.16 * noise.noise(Vector((math.cos(ang) * 2, math.sin(ang) * 2, k * 0.7 + seed))))
                z = mh * (1 - (1 - f) ** 1.0) ** 0.95
                z = mh * (f ** 0.85)
                ring.append(bm.verts.new((cu + math.cos(ang) * jr, cv + math.sin(ang) * jr, z + (ground_h(cu, cv) - 0.04 if k == 0 else 0) + 0.04 * noise.noise(Vector((ang, k, seed))))))
            rings.append(ring)
        apex = bm.verts.new((cu + 0.03, cv - 0.02, mh * 1.04))
        faces = []
        for k in range(rings_n - 1):
            for i in range(seg):
                faces.append(bm.faces.new((rings[k][i], rings[k][(i + 1) % seg], rings[k + 1][(i + 1) % seg], rings[k + 1][i])))
        for i in range(seg):
            faces.append(bm.faces.new((rings[-1][i], rings[-1][(i + 1) % seg], apex)))
        base_z = ground_h(cu, cv)
        for f in faces:
            c = f.calc_center_median()
            hrel = (c.z - base_z) / mh
            snow_line = 0.55 + 0.09 * noise.noise(Vector((c.x * 9, c.y * 9, seed)))
            if hrel > snow_line:
                A.paint([f], "snow", t=lambda co: 0.55 + 0.4 * f.normal.z + 0.05)
            elif hrel < 0.035:
                A.paint([f], "grass_dark", t=lambda co: 0.45)
            else:
                A.paint([f], "rock", t=lambda co, h=hrel: 0.25 + 0.55 * h + 0.25 * max(0.0, f.normal.dot(Vector((0.4, 0.6, 0.7)).normalized())))


def pine(A, p, Ht, seed, cell="pine"):
    rnd = random.Random(seed)
    x0, y0, z0 = p
    tf = A.tube([(x0, y0, z0 - 0.03), (x0, y0, z0 + Ht * 0.3)], [Ht * 0.05, Ht * 0.04], 6, cap1=False)
    A.paint(tf, "bark", t=lambda co: 0.5)
    tiers = 3 if Ht < 0.5 else 4
    for i in range(tiers):
        f = i / tiers
        zb = z0 + Ht * (0.17 + 0.7 * f)
        R = Ht * 0.34 * (1 - f) ** 0.8 + Ht * 0.06
        h = R * 1.15
        n = 9
        rot = rnd.uniform(0, math.pi)
        rim = []
        for s in range(n * 2):
            ang = rot + s * math.pi / n
            tip = s % 2 == 0
            rr = R * (1.0 if tip else 0.82)
            rim.append(A.bm.verts.new((x0 + math.cos(ang) * rr, y0 + math.sin(ang) * rr, zb - (0.16 * R if tip else 0.06 * R))))
        apex = A.bm.verts.new((x0, y0, zb + h))
        inner = A.bm.verts.new((x0, y0, zb + h * 0.1))
        top = [A.bm.faces.new((rim[s], rim[(s + 1) % len(rim)], apex)) for s in range(len(rim))]
        under = [A.bm.faces.new((rim[(s + 1) % len(rim)], rim[s], inner)) for s in range(len(rim))]
        centre = (x0, y0, zb + h * 0.2)
        tt = 0.35 + 0.45 * f
        A.paint(top, cell, t=lambda co, zb=zb, h=h, tt=tt: tt + 0.35 * (co.z - zb) / h, w=lambda co: ((co.z - z0) / Ht) ** 1.4 * 0.8, smooth=True, bend=(centre, 0.6))
        A.paint(under, cell, t=lambda co: 0.08, w=lambda co: ((co.z - z0) / Ht) ** 1.4 * 0.6)


def broadleaf(A, p, Ht, seed):
    rnd = random.Random(seed)
    x0, y0, z0 = p
    tf = A.tube([(x0, y0, z0 - 0.03), (x0, y0, z0 + Ht * 0.55)], [Ht * 0.06, Ht * 0.045], 6, cap1=False)
    A.paint(tf, "bark", t=lambda co: 0.55)
    for k in range(3):
        c = (x0 + rnd.uniform(-0.08, 0.08) * Ht, y0 + rnd.uniform(-0.08, 0.08) * Ht, z0 + Ht * (0.62 + 0.14 * k))
        s = Ht * (0.36 - 0.07 * k)
        f = A.blob(c, (s, s, s * 0.88), 2, 0.07, seed=seed * 7 + k)
        A.paint(f, "leaf", t=lambda co, c=c, s=s: 0.3 + 0.6 * sstep(c[2] - s, c[2] + s, co.z), w=lambda co: ((co.z - z0) / Ht) ** 1.5 * 0.7, smooth=True, bend=(c, 0.75))


def boulder(A, p, s, seed, cell="rock"):
    f = A.blob((p[0], p[1], p[2] + s * 0.35), (s, s * 0.85, s * 0.7), 1, 0.22, seed=seed, rot=seed)
    A.paint(f, cell, t=lambda co, z=p[2]: 0.45 + 0.5 * sstep(z, z + s, co.z))


def flower(A, p, seed, pink=False):
    rnd = random.Random(seed)
    x0, y0, z0 = p
    z = z0 + 0.05
    stem = A.tube([(x0, y0, z0 - 0.01), (x0, y0, z)], [0.006, 0.004], 3, cap1=False)
    A.paint(stem, "grass_dark", t=lambda co: 0.6, w=lambda co: 0.3)
    r = rnd.uniform(0.026, 0.036)
    c = A.bm.verts.new((x0, y0, z + 0.002))
    rim = [A.bm.verts.new((x0 + math.cos(a) * r * (1.0 if i % 2 == 0 else 0.55), y0 + math.sin(a) * r * (1.0 if i % 2 == 0 else 0.55), z))
           for i, a in enumerate([rnd.uniform(0, 1) + k * math.pi / 5 for k in range(10)])]
    pet = [A.bm.faces.new((c, rim[i], rim[(i + 1) % 10])) for i in range(10)]
    A.paint(pet, "petal_pink" if pink else "petal", t=lambda co: 0.8, w=lambda co: 0.35)
    ce = A.blob((x0, y0, z + 0.004), (r * 0.38, r * 0.38, r * 0.25), 1, 0.0, seed=seed)
    A.paint(ce, "pollen", t=lambda co: 0.7, w=lambda co: 0.35)


def tuft(A, p, seed, h=0.07):
    rnd = random.Random(seed)
    x0, y0, z0 = p
    faces = []
    for b in range(5):
        ang = rnd.uniform(0, math.pi * 2)
        lean = rnd.uniform(0.2, 0.5)
        hh = h * rnd.uniform(0.6, 1.0)
        dx, dy = math.cos(ang), math.sin(ang)
        px, py = -dy * 0.008, dx * 0.008
        a = A.bm.verts.new((x0 - px + dx * 0.01, y0 - py + dy * 0.01, z0 - 0.005))
        c = A.bm.verts.new((x0 + px + dx * 0.01, y0 + py + dy * 0.01, z0 - 0.005))
        t = A.bm.verts.new((x0 + dx * (0.01 + lean * hh), y0 + dy * (0.01 + lean * hh), z0 + hh))
        faces.append(A.bm.faces.new((a, c, t)))
        a2, c2, t2 = (A.bm.verts.new(v.co) for v in (a, c, t))
        faces.append(A.bm.faces.new((c2, a2, t2)))
    A.paint(faces, "grass", t=lambda co: 0.35 + 6 * (co.z - z0), w=lambda co: min(1, (co.z - z0) / h))


def signpost(A, p):
    x0, y0, z0 = p
    rot = math.radians(45)             # faces the front corner (the player)
    f = A.box((x0, y0, z0 + 0.10), (0.022, 0.022, 0.24), rot=rot, bevel=0.004)
    A.paint(f, "wood", t=lambda co: 0.45)
    d = Vector((math.cos(rot + math.pi / 2), math.sin(rot + math.pi / 2), 0)) * 0.014
    f = A.box((x0 + d.x, y0 + d.y, z0 + 0.20), (0.15, 0.016, 0.105), rot=rot, bevel=0.008)
    A.paint(f, "accent", t=lambda co: 0.55)
    d2 = Vector((math.cos(rot + math.pi / 2), math.sin(rot + math.pi / 2), 0)) * 0.024
    f = A.box((x0 + d2.x, y0 + d2.y, z0 + 0.20), (0.022, 0.006, 0.07), rot=rot)
    f += A.box((x0 + d2.x, y0 + d2.y, z0 + 0.20), (0.07, 0.006, 0.022), rot=rot)
    A.paint(f, "white", t=lambda co: 0.9)


def stepping_stones(A):
    for i, (u, v) in enumerate([(0.05, 0.10), (-0.03, 0.15), (-0.10, 0.20)]):
        f = A.blob((u, v, ground_h(u, v) + 0.02), (0.035, 0.03, 0.018), 1, 0.15, seed=90 + i)
        A.paint(f, "rock", t=lambda co: 0.75)


def free_spot(u, v, pad, spots, min_d):
    if max(abs(u), abs(v)) > HI - pad:
        return False
    d, along = river_dist(u, v)
    if d < river_half_width(along) + 0.05 + pad:
        return False
    if mountain_height(u, v) > 0.02:
        return False
    for (su, sv, sr) in spots:
        if math.hypot(u - su, v - sv) < min_d + sr:
            return False
    return True


def build_island():
    rnd = random.Random(11)
    A = Asset("MM_Island")
    grass_top(A)
    stone_border(A, rnd)
    underside(A, rnd)
    mountains(A)
    spots = []
    # hand-placed hero trees (echo the badge: pines along both side corners and behind the river)
    hero = [(-0.80, 0.58, 0.82, "pine"), (-0.62, 0.84, 0.58, "pine_b"), (0.72, -0.74, 0.86, "pine"), (0.86, -0.42, 0.6, "pine_b"),
            (-0.84, 0.30, 0.6, "pine_b"), (0.48, -0.66, 0.62, "pine_b"), (0.84, -0.12, 0.46, "pine"), (-0.28, -0.12, 0.55, "pine"),
            (0.55, -0.30, 0.5, "pine"), (-0.50, 0.10, 0.48, "pine_b")]
    for i, (u, v, h, cell) in enumerate(hero):
        if free_spot(u, v, 0.05, spots, 0.08):
            pine(A, (u, v, ground_h(u, v)), h, 100 + i, cell)
            spots.append((u, v, h * 0.3))
    for i, (u, v, h) in enumerate([(-0.62, 0.62, 0.44), (0.62, -0.02, 0.38)]):
        if free_spot(u, v, 0.05, spots, 0.08):
            broadleaf(A, (u, v, ground_h(u, v)), h, 200 + i)
            spots.append((u, v, h * 0.32))
    tries = 0
    count = 0
    while count < 4 and tries < 500:
        tries += 1
        u, v = rnd.uniform(-HI, HI), rnd.uniform(-HI, HI)
        if u + v > -0.1:      # extra trees only in the back half; the front lawn stays open
            continue
        h = rnd.uniform(0.32, 0.5)
        if free_spot(u, v, 0.06, spots, 0.06):
            pine(A, (u, v, ground_h(u, v)), h, 300 + count, "pine" if count % 2 else "pine_b")
            spots.append((u, v, h * 0.3))
            count += 1
    for i, (u, v, s) in enumerate([(0.62, 0.40, 0.085), (0.68, 0.30, 0.05), (-0.25, -0.05, 0.07), (0.38, 0.12, 0.05), (-0.62, 0.52, 0.06),
                                   (0.28, -0.52, 0.06), (0.52, 0.80, 0.045)]):
        if free_spot(u, v, 0.02, spots, 0.02):
            boulder(A, (u, v, ground_h(u, v) - 0.01), s, 400 + i)
            spots.append((u, v, s))
    # pebbles along the river banks
    for i in range(10):
        k = rnd.randint(8, len(RIVER) - 14)
        a, b = RIVER[k], RIVER[k + 1]
        side = Vector((-(b - a).y, (b - a).x)).normalized() * (RIVER_W * 0.5 + 0.035) * (1 if i % 2 else -1)
        p = a + side
        boulder(A, (p.x, p.y, ground_h(p.x, p.y)), rnd.uniform(0.018, 0.03), 500 + i, "rock_warm")
    stepping_stones(A)
    # bushes
    for i in range(8):
        for _ in range(40):
            u, v = rnd.uniform(-HI, HI), rnd.uniform(-HI, HI)
            if free_spot(u, v, 0.04, spots, 0.04):
                s = rnd.uniform(0.05, 0.08)
                f = A.blob((u, v, ground_h(u, v) + s * 0.4), (s, s, s * 0.75), 2, 0.1, seed=600 + i)
                A.paint(f, "leaf", t=lambda co, z=ground_h(u, v), s=s: 0.25 + 0.6 * sstep(z, z + s, co.z), w=lambda co: 0.12, smooth=True, bend=((u, v, ground_h(u, v)), 0.7))
                spots.append((u, v, s))
                break
    # flowers in small clusters, mostly on the front lawn
    for c in range(9):
        for _ in range(60):
            cu, cv = rnd.uniform(-0.2, HI - 0.1), rnd.uniform(-0.2, HI - 0.1)
            if c < 3:
                cu, cv = rnd.uniform(-HI + 0.1, HI - 0.1), rnd.uniform(-HI + 0.1, HI - 0.1)
            if free_spot(cu, cv, 0.03, spots, 0.0):
                break
        for k in range(rnd.randint(3, 6)):
            u, v = cu + rnd.uniform(-0.07, 0.07), cv + rnd.uniform(-0.07, 0.07)
            if free_spot(u, v, 0.02, spots, 0.0):
                flower(A, (u, v, ground_h(u, v)), 700 + c * 10 + k, pink=(c == 4 and k % 2 == 0))
    for i in range(34):
        for _ in range(30):
            u, v = rnd.uniform(-HI, HI), rnd.uniform(-HI, HI)
            if free_spot(u, v, 0.02, [], 0.0):
                tuft(A, (u, v, ground_h(u, v)), 800 + i, rnd.uniform(0.05, 0.08))
                break
    signpost(A, (0.56, 0.52, ground_h(0.56, 0.52)))
    return A.build(to_world())


def build_water():
    """River ribbon + spring pool + waterfall down the front edge (u across, v = metres along the flow)."""
    A = Asset("MM_Water")
    bm = A.bm
    pts = [p for p in RIVER]
    # trim to the stone border top, then add the fall
    left, right, vs, ws = [], [], [], []
    acc = 0.0
    prev = None
    for i, p in enumerate(pts):
        if prev is not None:
            acc += (p - prev).length
        prev = p
        a = pts[max(i - 1, 0)]; b = pts[min(i + 1, len(pts) - 1)]
        d = (b - a).normalized()
        side = Vector((-d.y, d.x))
        hw = river_half_width(acc) * 1.08
        z = -0.032 if p.y < H - BW else -0.05
        left.append(Vector((p.x + side.x * hw, p.y + side.y * hw, z)))
        right.append(Vector((p.x - side.x * hw, p.y - side.y * hw, z)))
        vs.append(acc); ws.append(0.0)
    # waterfall: follows a ballistic arc out of the notch and fades into the void
    edge = pts[-1]
    hw = river_half_width(acc) * 1.08
    for k in range(1, 15):
        f = k / 14
        y = edge.y + 0.02 + 0.22 * math.sqrt(f) + 0.05 * f
        z = -0.05 - 1.75 * f ** 1.35
        w = hw * (1 + 0.55 * f)
        acc += math.hypot(y - (left[-1].y), z - left[-1].z)
        left.append(Vector((edge.x + w, y, z)))
        right.append(Vector((edge.x - w, y, z)))
        vs.append(acc); ws.append(min(1.0, 0.25 + f))
    L = [bm.verts.new(p) for p in left]
    R = [bm.verts.new(p) for p in right]
    faces = []
    for i in range(len(L) - 1):
        faces.append(bm.faces.new((L[i], R[i], R[i + 1], L[i + 1])))
    for i, f in enumerate(faces):
        f.smooth = True
        for l in f.loops:
            idx = L.index(l.vert) if l.vert in L else R.index(l.vert)
            u = 0.0 if l.vert in L else 1.0
            l[A.uv].uv = (u, vs[idx])
            l[A.col] = (1, 1, 1, ws[idx])
    # spring pool at the source
    src = pts[0]
    c = bm.verts.new((src.x, src.y, -0.03))
    rim = [bm.verts.new((src.x + math.cos(a) * 0.085, src.y + math.sin(a) * 0.075, -0.03)) for a in [k * math.pi * 2 / 14 for k in range(14)]]
    pf = [bm.faces.new((c, rim[k], rim[(k + 1) % 14])) for k in range(14)]
    for f in pf:
        f.smooth = True
        for l in f.loops:
            l[A.uv].uv = (0.5 + (l.vert.co.x - src.x) * 3, (l.vert.co.y - src.y) * 3)
            l[A.col] = (1, 1, 1, 0.0)
    return A.build(to_world())


def build_platform():
    """Round stone platform the player stands on (top of the floor at z = 0), plus a glowing inlay ring."""
    rnd = random.Random(5)
    A = Asset("MM_Platform")
    bm = A.bm
    R0 = 1.05
    # inner floor: paved disc with mossy rim, radial rings
    rings = [0.0, 0.25, 0.5, 0.75, 0.9]
    seg = 40
    centre = bm.verts.new((0, 0, 0))
    prev = None
    faces = []
    for k, r in enumerate(rings[1:], 1):
        ring = [bm.verts.new((math.cos(i / seg * math.pi * 2) * r, math.sin(i / seg * math.pi * 2) * r, 0.003 * noise.noise(Vector((i, k, 3))))) for i in range(seg)]
        if prev is None:
            for i in range(seg):
                faces.append(bm.faces.new((centre, ring[i], ring[(i + 1) % seg])))
        else:
            for i in range(seg):
                faces.append(bm.faces.new((prev[i], ring[i], ring[(i + 1) % seg], prev[(i + 1) % seg])))
        prev = ring
    A.paint(faces, lambda co: "grass" if co.length > 0.8 else "stone", t=lambda co: 0.62 + 0.18 * noise.noise(Vector((co.x * 5, co.y * 5, 1))))
    # skirt under the inner disc
    low = [bm.verts.new((v.co.x, v.co.y, -0.25)) for v in prev]
    sk = [bm.faces.new((prev[i], prev[(i + 1) % seg], low[(i + 1) % seg], low[i])) for i in range(seg)]
    A.paint(sk, "soil", t=lambda co: 0.3)
    # stone curb blocks
    n = 22
    for i in range(n):
        a0 = (i + 0.04) / n * math.pi * 2; a1 = (i + 0.96) / n * math.pi * 2
        am = (a0 + a1) / 2
        r = (0.9 + R0) / 2
        L = 2 * math.sin((a1 - a0) / 2) * r
        top = 0.045 + rnd.uniform(-0.01, 0.01)
        f = A.box((math.cos(am) * r, math.sin(am) * r, (top - 0.3) / 2), (R0 - 0.9 - 0.012, L, top + 0.3), rot=am, bevel=0.014)
        tone = rnd.uniform(0.5, 0.8)
        A.paint(f, "stone", t=lambda co, tone=tone, top=top: tone + (0.14 if co.z > top - 0.02 else -0.06))
    # rocky underside
    prof = [(-0.3, 1.0), (-0.45, 0.9), (-0.7, 0.65), (-0.95, 0.4), (-1.15, 0.18)]
    seg2 = 26
    rings2 = []
    for k, (z, s) in enumerate(prof):
        rings2.append([bm.verts.new((math.cos(i / seg2 * math.pi * 2) * R0 * s * (1 + 0.1 * noise.noise(Vector((i * 0.7, k, 5))) * (k > 0)),
                                     math.sin(i / seg2 * math.pi * 2) * R0 * s * (1 + 0.1 * noise.noise(Vector((i * 0.7, k, 5))) * (k > 0)), z)) for i in range(seg2)])
    uf = []
    for k in range(len(rings2) - 1):
        for i in range(seg2):
            uf.append(bm.faces.new((rings2[k][i], rings2[k + 1][i], rings2[k + 1][(i + 1) % seg2], rings2[k][(i + 1) % seg2])))
    tip = bm.verts.new((0, 0, -1.3))
    for i in range(seg2):
        uf.append(bm.faces.new((rings2[-1][i], tip, rings2[-1][(i + 1) % seg2])))
    A.paint(uf, lambda co: "soil" if co.z > -0.5 else "rock_warm", t=lambda co: 0.3 + 0.4 * (co.z + 1.3))
    # a few tufts and flowers on the mossy rim
    for i in range(14):
        a = rnd.uniform(0, math.pi * 2); r = rnd.uniform(0.8, 0.88)
        if math.sin(a) > 0.55:        # keep the front (towards the island) clean
            continue
        tuft(A, (math.cos(a) * r, math.sin(a) * r, 0.0), 900 + i, 0.06)
        if i % 3 == 0:
            flower(A, (math.cos(a + 0.08) * r, math.sin(a + 0.08) * r, 0.0), 950 + i)
    plat = A.build()

    G = Asset("MM_PlatformRing")
    seg = 64
    ri, ro = 0.40, 0.43
    inner = [G.bm.verts.new((math.cos(i / seg * math.pi * 2) * ri, math.sin(i / seg * math.pi * 2) * ri, 0.006)) for i in range(seg)]
    outer = [G.bm.verts.new((math.cos(i / seg * math.pi * 2) * ro, math.sin(i / seg * math.pi * 2) * ro, 0.006)) for i in range(seg)]
    gf = [G.bm.faces.new((inner[i], inner[(i + 1) % seg], outer[(i + 1) % seg], outer[i])) for i in range(seg)]
    for f in gf:
        for l in f.loops:
            l[G.uv].uv = (0.0 if l.vert in inner else 1.0, 0.5)
            l[G.col] = (1, 1, 1, 0)
    ring = G.build()
    return [plat, ring]


def build_islet(name, r, seed, trees):
    rnd = random.Random(seed)
    A = Asset(name)
    bm = A.bm
    seg = 18
    top = [bm.verts.new((math.cos(i / seg * math.pi * 2) * r * (1 + 0.1 * noise.noise(Vector((i * 0.5, seed, 0)))),
                         math.sin(i / seg * math.pi * 2) * r * (1 + 0.1 * noise.noise(Vector((i * 0.5, seed, 0)))), 0.0)) for i in range(seg)]
    c = bm.verts.new((0, 0, 0.03))
    tf = [bm.faces.new((c, top[i], top[(i + 1) % seg])) for i in range(seg)]
    A.paint(tf, "grass", t=lambda co: 0.65, smooth=True)
    rim = [bm.verts.new((v.co.x * 1.02, v.co.y * 1.02, -0.07)) for v in top]
    rf = [bm.faces.new((top[i], rim[i], rim[(i + 1) % seg], top[(i + 1) % seg])) for i in range(seg)]
    A.paint(rf, "grass_dark", t=lambda co: 0.35)
    prof = [(-0.07, 1.02), (-0.25, 0.85), (-0.5, 0.55), (-0.8, 0.25)]
    rings = []
    for k, (z, s) in enumerate(prof):
        rings.append([bm.verts.new((v.co.x * s * (1 + 0.15 * noise.noise(Vector((i, k, seed)))), v.co.y * s * (1 + 0.15 * noise.noise(Vector((i, k, seed)))), z * r / 0.6)) for i, v in enumerate(top)])
    uf = []
    for k in range(len(rings) - 1):
        for i in range(seg):
            uf.append(bm.faces.new((rings[k][i], rings[k + 1][i], rings[k + 1][(i + 1) % seg], rings[k][(i + 1) % seg])))
    tip = bm.verts.new((0, 0, -1.15 * r / 0.6))
    for i in range(seg):
        uf.append(bm.faces.new((rings[-1][i], tip, rings[-1][(i + 1) % seg])))
    A.paint(uf, lambda co: "soil" if co.z > -0.2 * r / 0.6 else "rock_warm", t=lambda co: 0.35 + 0.3 * (co.z / r + 1.5) / 1.5)
    for k, (u, v, h) in enumerate(trees):
        pine(A, (u * r, v * r, 0.02), h, seed * 10 + k, "pine" if k % 2 == 0 else "pine_b")
    boulder(A, (rnd.uniform(-0.3, 0.3) * r, rnd.uniform(-0.3, 0.3) * r, 0.0), 0.06 * r / 0.6, seed + 3)
    return A.build()


def build_clouds():
    objs = []
    for n, (puffs, seed) in enumerate([(5, 1), (4, 2), (3, 3)]):
        A = Asset("MM_Cloud_" + "ABC"[n])
        rnd = random.Random(seed)
        for k in range(puffs):
            x = (k - (puffs - 1) / 2) * 0.55 + rnd.uniform(-0.1, 0.1)
            s = 0.55 * (1 - abs(x) * 0.35) * rnd.uniform(0.85, 1.1)
            c = (x, rnd.uniform(-0.12, 0.12), s * 0.25)
            f = A.blob(c, (s, s * 0.8, s * 0.6), 2, 0.05, seed=seed * 10 + k)
            A.paint(f, "cloud", t=lambda co: 0.25 + 0.75 * sstep(-0.15, 0.45, co.z), smooth=True, bend=(c, 0.6))
        objs.append(A.build())
    return objs


# ---------------------------------------------------------------- export
def tris(o):
    return sum(len(p.vertices) - 2 for p in o.data.polygons)


def export(objs, path):
    os.makedirs(os.path.dirname(path), exist_ok=True)
    bpy.ops.object.select_all(action="DESELECT")
    for o in objs:
        o.select_set(True)
    bpy.context.view_layer.objects.active = objs[0]
    bpy.ops.export_scene.fbx(filepath=path, use_selection=True, object_types={"MESH"},
                             apply_scale_options="FBX_SCALE_ALL", axis_forward="-Z", axis_up="Y",
                             bake_space_transform=True, use_mesh_modifiers=True, mesh_smooth_type="OFF",
                             add_leaf_bones=False, use_tspace=False, path_mode="STRIP", embed_textures=False,
                             colors_type="LINEAR", use_custom_props=False)
    print("exported", path, [(o.name, tris(o)) for o in objs])


def preview(objs_all, pal_path, path):
    """Quick EEVEE look-dev render from the player's eye (Unity (0,1.6,0) -> Blender (0,0,1.6) looking down -Y)."""
    scn = bpy.context.scene
    for eng in ("BLENDER_EEVEE", "BLENDER_EEVEE_NEXT"):
        try:
            scn.render.engine = eng
            break
        except Exception:
            pass
    img = bpy.data.images.load(pal_path)
    mat = bpy.data.materials.new("pal")
    mat.use_nodes = True
    nt = mat.node_tree
    bsdf = nt.nodes.get("Principled BSDF")
    tex = nt.nodes.new("ShaderNodeTexImage"); tex.image = img; tex.interpolation = "Closest"
    nt.links.new(tex.outputs["Color"], bsdf.inputs["Base Color"])
    bsdf.inputs["Roughness"].default_value = 0.9
    water = bpy.data.materials.new("water"); water.use_nodes = True
    water.node_tree.nodes.get("Principled BSDF").inputs["Base Color"].default_value = (0.1, 0.55, 0.75, 1)
    for o in objs_all:
        o.data.materials.clear()
        o.data.materials.append(water if o.name in ("MM_Water", "MM_PlatformRing") else mat)
    world = bpy.data.worlds.new("w"); scn.world = world; world.use_nodes = True
    world.node_tree.nodes["Background"].inputs["Color"].default_value = (0.03, 0.16, 0.19, 1)
    world.node_tree.nodes["Background"].inputs["Strength"].default_value = 0.7
    sun = bpy.data.objects.new("sun", bpy.data.lights.new("sun", "SUN")); bpy.context.collection.objects.link(sun)
    sun.data.energy = 4.5; sun.rotation_euler = (math.radians(50), math.radians(10), math.radians(-30))
    cam = bpy.data.objects.new("cam", bpy.data.cameras.new("cam")); bpy.context.collection.objects.link(cam)
    scn.camera = cam
    cam.data.lens = 22
    scn.render.resolution_x, scn.render.resolution_y = 1280, 800
    for name, loc, look in [("eye", (0, 0, 1.6), (0, -4.2, 1.1)), ("wide", (2.4, 1.5, 2.6), (0, -4.2, 0.9)), ("close", (2.6, -2.2, 1.9), (0, -4.2, 1.0))]:
        cam.location = loc
        d = Vector(look) - Vector(loc)
        cam.rotation_euler = d.to_track_quat("-Z", "Y").to_euler()
        scn.render.filepath = path.replace(".png", "_" + name + ".png")
        bpy.ops.render.render(write_still=True)
        print("preview", scn.render.filepath)


def main():
    bpy.ops.wm.read_factory_settings(use_empty=True)
    pal = os.path.join(OUT, "Textures", "T_MenuPalette.png")
    write_palette(pal)
    island = build_island()
    water = build_water()
    export([island, water], os.path.join(OUT, "Models", "MM_Island.fbx"))
    plat = build_platform()
    export(plat, os.path.join(OUT, "Models", "MM_Platform.fbx"))
    islets = [build_islet("MM_Islet_A", 0.6, 31, [(-0.2, 0.1, 0.55), (0.3, -0.25, 0.38)]),
              build_islet("MM_Islet_B", 0.42, 47, [(0.05, 0.0, 0.45)])]
    export(islets, os.path.join(OUT, "Models", "MM_Islets.fbx"))
    clouds = build_clouds()
    export(clouds, os.path.join(OUT, "Models", "MM_Clouds.fbx"))
    total = sum(tris(o) for o in [island, water] + plat + islets + clouds)
    print("TOTAL TRIS (one instance each)", total)
    if PREVIEW:
        # lay the pieces out like the Unity scene for the look-dev render (Unity (x,y,z) -> Blender (-x,-z,y))
        island.location = (0, -4.3, 0.95); water.location = island.location
        island.rotation_euler = (math.radians(-16), 0, 0); water.rotation_euler = island.rotation_euler
        for o in plat: o.location = (0, 0, 0)
        islets[0].location = (3.4, -7.5, 2.0); islets[1].location = (-3.6, -6.5, 0.6)
        clouds[0].location = (-2.5, -8, -1.0); clouds[1].location = (3, -9, -0.6); clouds[2].location = (-5, -10, 2.8)
        preview([island, water] + plat + islets + clouds, pal, PREVIEW)


main()
