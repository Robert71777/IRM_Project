"""Blender (headless): procedural stylised hiking assets on the shared palette atlas (T_HikingPalette.png).
Every face samples one palette cell (UV u = cell centre, v = gradient param t inside the cell: 0 dark .. 1 light).
Vertex colour alpha = wind sway weight (0 rigid .. 1 free) read by SplintIt/HikingPalette.
Canopies get custom normals bent away from the canopy centre (soft, painterly lighting).
usage: blender --background --factory-startup --python gen_stylised.py -- <models_out_dir>"""
import bpy, bmesh, json, math, os, random, sys
from mathutils import Vector, Matrix, noise
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import common as C

OUT = sys.argv[sys.argv.index("--") + 1:][0]
HERE = os.path.dirname(os.path.abspath(__file__))
PAL = json.load(open(os.path.join(HERE, "palette_index.json")))
GRID = 16


def cell_uv(key, t):
    i = PAL[key]
    col, row = i % GRID, i // GRID
    t = min(max(t, 0.04), 0.96)
    return ((col + 0.5) / GRID, 1.0 - (row + 1) / GRID + t / GRID)


class Asset:
    def __init__(self, name):
        self.name = name
        self.bm = bmesh.new()
        self.uv = self.bm.loops.layers.uv.new("UVMap")
        self.col = self.bm.loops.layers.color.new("Col")
        self.bend = {}          # vert -> (centre, strength)
        self.painted = set()

    def paint(self, faces, key, t=lambda co: 0.5, w=lambda co: 0.0, smooth=True, bend=None):
        for f in faces:
            f.smooth = smooth
            self.painted.add(f)
            fkey = key if isinstance(key, str) else key(f.calc_center_median())   # one cell per face (no UV smear)
            for l in f.loops:
                co = l.vert.co
                l[self.uv].uv = cell_uv(fkey, t(co))
                l[self.col] = (1.0, 1.0, 1.0, min(max(w(co), 0.0), 1.0))
            if bend is not None:
                for v in f.verts:
                    self.bend[v] = bend

    # ---------------------------------------------------------------- primitives (return new faces)
    def tube(self, pts, radii, sides=6, cap0=False, cap1=True, twist=0.0):
        bm = self.bm
        rings = []
        for i, p in enumerate(pts):
            p = Vector(p)
            d = (Vector(pts[min(i + 1, len(pts) - 1)]) - Vector(pts[max(i - 1, 0)])).normalized()
            a = Vector((0, 0, 1)) if abs(d.z) < 0.9 else Vector((1, 0, 0))
            x = d.cross(a).normalized(); y = d.cross(x).normalized()
            ring = []
            for s in range(sides):
                ang = s * 2 * math.pi / sides + twist * i
                ring.append(bm.verts.new(p + (x * math.cos(ang) + y * math.sin(ang)) * radii[i]))
            rings.append(ring)
        faces = []
        for i in range(len(rings) - 1):
            for s in range(sides):
                a, b = rings[i][s], rings[i][(s + 1) % sides]
                c, d = rings[i + 1][(s + 1) % sides], rings[i + 1][s]
                faces.append(bm.faces.new((a, b, c, d)))
        caps = []
        if cap0: caps.append(bm.faces.new(list(reversed(rings[0]))))
        if cap1: caps.append(bm.faces.new(rings[-1]))
        return faces, caps

    def blob(self, centre, scale, subdiv=1, jitter=0.12, seed=0, rot=0.0):
        r = bmesh.ops.create_icosphere(self.bm, subdivisions=subdiv + 1, radius=1.0,   # Blender: 1 = plain icosahedron
                                       matrix=Matrix.Translation(centre) @ Matrix.Rotation(rot, 4, "Z") @ Matrix.Diagonal((scale[0], scale[1], scale[2], 1)))
        verts = r["verts"]
        rnd = random.Random(seed)
        for v in verts:
            n = (v.co - Vector(centre)).normalized()
            v.co += n * (noise.noise(v.co * 1.7 + Vector((seed, seed * 0.3, 0))) * jitter * max(scale) + rnd.uniform(-0.3, 0.3) * jitter * 0.3 * max(scale))
        return list({f for v in verts for f in v.link_faces})

    def box(self, centre, size, bevel=0.0, segs=1, rot=0.0):
        r = bmesh.ops.create_cube(self.bm, size=1.0, matrix=Matrix.Translation(centre) @ Matrix.Rotation(rot, 4, "Z") @ Matrix.Diagonal((size[0], size[1], size[2], 1)))
        verts = r["verts"]
        if bevel > 0:
            edges = list({e for v in verts for e in v.link_edges})
            bmesh.ops.bevel(self.bm, geom=edges + verts, offset=bevel, segments=segs, affect="EDGES", profile=0.5, clamp_overlap=True)
            verts = [v for v in self.bm.verts if v.is_valid]
            # collect faces near the box
            c = Vector(centre); ext = max(size) * 0.9
            return [f for f in self.bm.faces if (f.calc_center_median() - c).length < ext and f not in self._before]
        return list({f for v in verts for f in v.link_faces})

    def lathe(self, prof, sides, centre=(0, 0, 0), cap_top=True):
        """prof: list of (radius, z). Returns faces."""
        bm = self.bm
        c = Vector(centre)
        rings = [[bm.verts.new(c + Vector((math.cos(s * 2 * math.pi / sides) * r, math.sin(s * 2 * math.pi / sides) * r, z))) for s in range(sides)] for r, z in prof]
        faces = []
        for i in range(len(rings) - 1):
            for s in range(sides):
                a, b = rings[i][s], rings[i][(s + 1) % sides]
                faces.append(bm.faces.new((a, b, rings[i + 1][(s + 1) % sides], rings[i + 1][s])))
        if cap_top and prof[-1][0] > 1e-4:
            faces.append(bm.faces.new(rings[-1]))
        return faces

    def mark(self):
        self._before = set(self.bm.faces)

    def build(self):
        bm = self.bm
        # unpainted faces (e.g. tube caps a caller ignored) copy the cell of a painted neighbour, never the
        # magenta palette background
        todo = [f for f in bm.faces if f not in self.painted]
        for _ in range(4):
            left = []
            for f in todo:
                src = None
                for e in f.edges:
                    for g in e.link_faces:
                        if g is not f and g in self.painted:
                            src = g; break
                    if src: break
                if src is None:
                    left.append(f); continue
                uv0 = src.loops[0][self.uv].uv.copy(); c0 = src.loops[0][self.col]
                for l in f.loops:
                    l[self.uv].uv = uv0; l[self.col] = c0
                f.smooth = False
                self.painted.add(f)
            todo = left
            if not todo: break
        bmesh.ops.recalc_face_normals(bm, faces=[f for f in bm.faces if not getattr(f, "_keep", False)]) if False else None
        me = bpy.data.meshes.new(self.name)
        bm.verts.index_update()
        bend = {v.index: b for v, b in self.bend.items() if v.is_valid}
        bm.to_mesh(me)
        bm.free()
        o = bpy.data.objects.new(self.name, me)
        bpy.context.collection.objects.link(o)
        if bend:
            cn = [Vector(c.vector) for c in me.corner_normals]
            out = []
            for li, l in enumerate(me.loops):
                b = bend.get(l.vertex_index)
                n = cn[li]
                if b:
                    radial = (me.vertices[l.vertex_index].co - Vector(b[0]))
                    if radial.length > 1e-5:
                        n = n.lerp(radial.normalized(), b[1]).normalized()
                out.append(n)
            me.normals_split_custom_set(out)
        print(self.name, "tris", sum(len(p.vertices) - 2 for p in me.polygons))
        return o


# =========================================================================== trees
def pine(name, H, seed, cell, tiers, star, lod=0):
    rnd = random.Random(seed)
    A = Asset(name)
    sides = 5 if lod else 7
    tf, tc = A.tube([(0, 0, -0.15), (0, 0, H * 0.35), (0, 0, H * 0.97)], [0.24 * H / 9, 0.17 * H / 9, 0.04], sides, cap1=False)
    A.paint(tf, "bark", t=lambda co: 0.25 + 0.6 * co.z / H, w=lambda co: (co.z / H) ** 2 * 0.25)
    Rmax = H * 0.27
    for i in range(tiers):
        f = i / tiers
        zb = H * (0.2 + 0.74 * f)
        R = Rmax * (1 - f) ** 0.85 + 0.22
        h = R * 0.95
        rot = rnd.uniform(0, math.pi)
        n = star * 2
        rim, inner = [], []
        for s in range(n):
            ang = rot + s * 2 * math.pi / n
            tip = s % 2 == 0
            rr = R * (1.0 if tip else 0.74) * rnd.uniform(0.92, 1.06)
            droop = (0.32 if tip else 0.12) * R * 0.5
            rim.append(A.bm.verts.new((math.cos(ang) * rr, math.sin(ang) * rr, zb - droop)))
            ri = R * 0.38
            inner.append(A.bm.verts.new((math.cos(ang) * ri, math.sin(ang) * ri, zb + h * 0.12)))
        apex = A.bm.verts.new((rnd.uniform(-0.04, 0.04), rnd.uniform(-0.04, 0.04), zb + h))
        top = [A.bm.faces.new((rim[s], rim[(s + 1) % n], apex)) for s in range(n)]
        under = [A.bm.faces.new((rim[(s + 1) % n], rim[s], inner[s], inner[(s + 1) % n])) for s in range(n)] if not lod else []
        centre = (0, 0, zb + h * 0.25)
        tier_t = 0.3 + 0.55 * f
        A.paint(top, cell, t=lambda co, zb=zb, R=R, tt=tier_t: tt + 0.25 * min(1, Vector((co.x, co.y)).length / R) - 0.1 * (co.z < zb),
                w=lambda co, R=R: (co.z / H) ** 1.3 * (0.35 + 0.65 * min(1, Vector((co.x, co.y)).length / R)),
                bend=(centre, 0.55))
        A.paint(under, cell, t=lambda co: 0.06, w=lambda co, R=R: (co.z / H) ** 1.3 * 0.5, bend=(centre, 0.3))
    return A.build()


def broadleaf(name, H, seed, cell, blobs, lod=0):
    rnd = random.Random(seed)
    A = Asset(name)
    sides = 5 if lod else 8
    lean = Vector((rnd.uniform(-0.3, 0.3), rnd.uniform(-0.3, 0.3), 0))
    pts = [(0, 0, -0.15), (lean.x * 0.3, lean.y * 0.3, H * 0.25), (lean.x, lean.y, H * 0.45)]
    tf, _ = A.tube(pts, [0.26 * H / 7, 0.2 * H / 7, 0.13 * H / 7], sides, cap1=True)
    A.paint(tf, "bark", t=lambda co: 0.2 + 0.6 * co.z / H, w=lambda co: (co.z / H) ** 2 * 0.2)
    top = Vector(pts[-1])
    cc = top + Vector((0, 0, H * 0.24))      # canopy centre
    CR = H * 0.36
    if not lod:
        for b in range(3):
            ang = b * 2.1 + rnd.uniform(-0.3, 0.3)
            end = cc + Vector((math.cos(ang) * CR * 0.55, math.sin(ang) * CR * 0.55, rnd.uniform(-0.1, 0.25) * CR))
            bf, _ = A.tube([top - Vector((0, 0, 0.3)), (top + end) / 2 + Vector((0, 0, 0.15)), end], [0.09 * H / 7, 0.06 * H / 7, 0.03], 5)
            A.paint(bf, "bark", t=lambda co: 0.5, w=lambda co: 0.4)
    offsets = [Vector((0, 0, 0.25))]
    for b in range(blobs - 1):
        ang = b * 2 * math.pi / (blobs - 1) + rnd.uniform(-0.3, 0.3)
        offsets.append(Vector((math.cos(ang) * rnd.uniform(0.5, 0.75), math.sin(ang) * rnd.uniform(0.5, 0.75), rnd.uniform(-0.35, 0.35))))
    zmin, zmax = cc.z - CR * 0.9, cc.z + CR * 1.2
    for k, o in enumerate(offsets):
        s = CR * (0.78 if k == 0 else rnd.uniform(0.5, 0.66))
        c = cc + o * CR
        fs = A.blob(c, (s, s, s * 0.85), 0 if lod == 2 else 1, 0.14, seed * 13 + k, rnd.uniform(0, 3))
        A.paint(fs, cell, t=lambda co: 0.1 + 0.85 * (co.z - zmin) / (zmax - zmin),
                w=lambda co: 0.55 + 0.45 * (co.z - zmin) / (zmax - zmin), bend=(tuple(cc), 0.75))
    return A.build()


def bush(name, seed, cell, blobs, berries=None):
    rnd = random.Random(seed)
    A = Asset(name)
    for k in range(blobs):
        ang = k * 2 * math.pi / blobs + rnd.uniform(-0.4, 0.4)
        d = 0 if k == 0 else rnd.uniform(0.25, 0.42)
        s = rnd.uniform(0.32, 0.45) if k else 0.48
        c = Vector((math.cos(ang) * d, math.sin(ang) * d, s * 0.75))
        fs = A.blob(c, (s, s, s * 0.8), 1, 0.15, seed * 7 + k, rnd.uniform(0, 3))
        A.paint(fs, cell, t=lambda co: 0.1 + 0.8 * min(1, co.z / 0.9), w=lambda co: min(1, co.z / 0.9) * 0.6, bend=((0, 0, 0.25), 0.7))
    if berries:
        for k in range(8):
            ang = rnd.uniform(0, 6.28); z = rnd.uniform(0.35, 0.8)
            c = Vector((math.cos(ang) * 0.48, math.sin(ang) * 0.48, z))
            fs = A.blob(c, (0.04, 0.04, 0.04), 0, 0.0, k)
            A.paint(fs, berries, t=lambda co: 0.8, w=lambda co: 0.5)
    return A.build()


# =========================================================================== camp
def tent(name, cell):
    A = Asset(name)
    W, HH, K, S = 1.05, 1.22, 8, 28
    p = 2.6
    door_ang = -math.pi / 2
    grid = []
    for k in range(K + 1):
        s = k / K
        ring = []
        for i in range(S):
            a = i * 2 * math.pi / S
            rb = 1.0 / (abs(math.cos(a)) ** p + abs(math.sin(a)) ** p) ** (1 / p)
            sag = 1 - 0.09 * s * (1 - abs(math.sin(2 * a)))
            x, y = W * s * rb * math.cos(a), W * s * rb * math.sin(a)
            z = HH * max(0, 1 - s ** 2.3) ** 0.72 * sag
            ring.append(A.bm.verts.new((x, y, z)))
        grid.append(ring)
    apex = grid[0][0]
    faces = []
    for k in range(K):
        for i in range(S):
            if k == 0:
                if i == 0: continue
                faces.append(A.bm.faces.new((grid[1][i], grid[1][(i + 1) % S], apex)) if i < S - 1 else A.bm.faces.new((grid[1][i], grid[1][0], apex)))
            else:
                faces.append(A.bm.faces.new((grid[k][i], grid[k + 1][i], grid[k + 1][(i + 1) % S], grid[k][(i + 1) % S])))
    for v in grid[0][1:]:
        A.bm.verts.remove(v)
    bmesh.ops.recalc_face_normals(A.bm, faces=faces)
    for f in faces:            # outward
        if f.normal.dot(f.calc_center_median() - Vector((0, 0, 0.3))) < 0: f.normal_flip()

    def part(co):
        a = math.atan2(co.y, co.x)
        da = abs((a - door_ang + math.pi) % (2 * math.pi) - math.pi)
        if co.z < 0.12: return "tent_dark"
        if da < 0.34 and co.z < HH * 0.8 and co.z > 0.12: return "tent_dark"
        return cell
    for f in faces:
        c = f.calc_center_median()
        A.paint([f], part(c), t=lambda co: 0.35 + 0.6 * co.z / HH, w=lambda co: 0.0)
    # poles over the diagonals
    for d in (math.pi / 4, 3 * math.pi / 4):
        pts = []
        for j in range(17):
            u = -1 + j / 8
            s = abs(u)
            a = d if u >= 0 else d + math.pi
            rb = 1.0 / (abs(math.cos(a)) ** p + abs(math.sin(a)) ** p) ** (1 / p)
            z = HH * max(0, 1 - s ** 2.3) ** 0.72 + 0.018
            pts.append((W * s * rb * math.cos(a) * 1.01, W * s * rb * math.sin(a) * 1.01, z))
        pf, _ = A.tube(pts, [0.013] * len(pts), 5, cap1=False)
        A.paint(pf, "pole_black", t=lambda co: 0.6)
    # guy lines + stakes on the four pole corners
    for q in range(4):
        a = math.pi / 4 + q * math.pi / 2
        rb = 1.0 / (abs(math.cos(a)) ** p + abs(math.sin(a)) ** p) ** (1 / p)
        s = 0.55
        top = Vector((W * s * rb * math.cos(a), W * s * rb * math.sin(a), HH * (1 - s ** 2.3) ** 0.72 + 0.01))
        peg = Vector((W * 1.85 * math.cos(a), W * 1.85 * math.sin(a), 0.03))
        gf, _ = A.tube([top, (top + peg) / 2 - Vector((0, 0, 0.02)), peg], [0.006, 0.006, 0.006], 3, cap1=False)
        A.paint(gf, "rope", t=lambda co: 0.8)
        A.mark()
        sf = A.box(peg + Vector((0, 0, 0.0)), (0.025, 0.025, 0.12), 0)
        A.paint(sf, "metal", t=lambda co: 0.6, smooth=False)
    # zipper line + door tie-back
    zf, _ = A.tube([(0, -W * 0.98, 0.14), (0, -W * 0.93, HH * 0.55), (0, -W * 0.62, HH * 0.86)], [0.012, 0.012, 0.012], 4, cap1=False)
    A.paint(zf, "pack_strap", t=lambda co: 0.5)
    return A.build()


def chair(name, fabric):
    A = Asset(name)
    r = 0.012
    legs = [((-0.27, -0.23, 0), (-0.25, -0.2, 0.46)), ((0.27, -0.23, 0), (0.25, -0.2, 0.46)),
            ((-0.27, 0.23, 0), (-0.25, 0.2, 0.46)), ((0.27, 0.23, 0), (0.25, 0.2, 0.46))]
    for a, b in legs:
        f, _ = A.tube([a, b], [r, r], 6, cap0=True); A.paint(f, "metal", t=lambda co: 0.5)
    for x in (-0.26, 0.26):          # side X braces
        for a, b in (((x, -0.22, 0.02), (x, 0.21, 0.44)), ((x, 0.22, 0.02), (x, -0.21, 0.44))):
            f, _ = A.tube([a, b], [r * 0.8] * 2, 5); A.paint(f, "metal", t=lambda co: 0.45)
    for a, b in (((-0.26, 0.22, 0.02), (0.26, 0.21, 0.44)), ((0.26, 0.22, 0.02), (-0.26, 0.21, 0.44))):
        f, _ = A.tube([a, b], [r * 0.8] * 2, 5); A.paint(f, "metal", t=lambda co: 0.45)
    for x in (-0.25, 0.25):          # back uprights + arm rests
        f, _ = A.tube([(x, 0.2, 0.46), (x * 1.02, 0.3, 0.95)], [r, r], 6); A.paint(f, "metal", t=lambda co: 0.6)
        f, _ = A.tube([(x * 1.08, -0.21, 0.62), (x * 1.06, 0.25, 0.66)], [0.02, 0.02], 6, cap0=True); A.paint(f, fabric, t=lambda co: 0.4)
        f, _ = A.tube([(x, -0.2, 0.46), (x * 1.08, -0.21, 0.62)], [r, r], 5); A.paint(f, "metal", t=lambda co: 0.5)
    # seat sling + backrest (sagging grids)
    def sheet(p0, ex, ey, nx, ny, sag, normal_up):
        vs = [[A.bm.verts.new(Vector(p0) + Vector(ex) * (i / nx) + Vector(ey) * (j / ny) + Vector(normal_up) * (-sag * math.sin(math.pi * i / nx) * (0.6 + 0.4 * math.sin(math.pi * j / ny)))) for j in range(ny + 1)] for i in range(nx + 1)]
        fs = []
        for i in range(nx):
            for j in range(ny):
                fs.append(A.bm.faces.new((vs[i][j], vs[i + 1][j], vs[i + 1][j + 1], vs[i][j + 1])))
        # back faces (double-sided fabric) on their own vertices, nudged 3 mm behind
        nu = Vector(normal_up) * (-0.003 if sag > 0 else 0.003)
        bv = [[A.bm.verts.new(v.co + nu) for v in col] for col in vs]
        for i in range(nx):
            for j in range(ny):
                fs.append(A.bm.faces.new((bv[i][j + 1], bv[i + 1][j + 1], bv[i + 1][j], bv[i][j])))
        return fs
    seat = sheet((-0.25, -0.2, 0.46), (0.5, 0, 0), (0, 0.4, 0), 4, 3, 0.06, (0, 0, 1))
    A.paint(seat, fabric, t=lambda co: 0.55)
    back = sheet((-0.25, 0.21, 0.5), (0.5, 0, 0), (0, 0.09, 0.43), 4, 3, -0.04, (0, 1, 0))
    A.paint(back, fabric, t=lambda co: 0.4 + 0.4 * (co.z - 0.5) / 0.45)
    # cup holder
    cf = A.lathe([(0.0, 0.0), (0.04, 0.0), (0.045, 0.07)], 8, (0.33, -0.12, 0.56), cap_top=False)
    A.paint(cf, "pack_strap", t=lambda co: 0.5)
    return A.build()


def backpack(name, body):
    A = Asset(name)
    A.mark(); f = A.box((0, 0, 0.32), (0.34, 0.22, 0.5), 0.06, 2); A.paint(f, body, t=lambda co: 0.25 + 0.7 * co.z / 0.62)
    A.mark(); f = A.box((0, 0.01, 0.6), (0.33, 0.24, 0.1), 0.04, 2); A.paint(f, body, t=lambda co: 0.85)
    A.mark(); f = A.box((0, -0.13, 0.25), (0.24, 0.06, 0.24), 0.025, 2); A.paint(f, body, t=lambda co: 0.45)
    for x in (-0.09, 0.09):
        A.mark(); f = A.box((x, 0.125, 0.36), (0.05, 0.03, 0.42), 0.01, 1); A.paint(f, "pack_strap", t=lambda co: 0.5)
        A.mark(); f = A.box((x, -0.115, 0.45), (0.025, 0.015, 0.25), 0.0, 1); A.paint(f, "pack_strap", t=lambda co: 0.4, smooth=False)
    m, c = A.tube([(-0.2, 0.02, 0.1), (0.2, 0.02, 0.1)], [0.08, 0.08], 12, cap0=True, cap1=True)
    A.paint(m, "mat_yellow", t=lambda co: 0.3 + 0.6 * (co.z - 0.02) / 0.17); A.paint(c, "mat_yellow", t=lambda co: 0.85, smooth=False)
    m, c = A.tube([(-0.14, -0.15, 0.62), (-0.14, -0.15, 0.78)], [0.035, 0.035], 8, cap0=True)    # water bottle in side mesh
    A.paint(m, "mug_blue", t=lambda co: 0.6); A.paint(c, "pole_black", t=lambda co: 0.6, smooth=False)
    return A.build()


def cooler(name):
    A = Asset(name)
    A.mark(); f = A.box((0, 0, 0.17), (0.6, 0.38, 0.32), 0.035, 2); A.paint(f, "cooler_red", t=lambda co: 0.3 + 0.6 * co.z / 0.33)
    A.mark(); f = A.box((0, 0, 0.35), (0.62, 0.4, 0.06), 0.025, 2); A.paint(f, "cooler_white", t=lambda co: 0.8)
    for x in (-0.33, 0.33):
        A.mark(); f = A.box((x, 0, 0.26), (0.05, 0.14, 0.04), 0.012, 1); A.paint(f, "cooler_white", t=lambda co: 0.6)
    A.mark(); f = A.box((0, -0.2, 0.31), (0.12, 0.03, 0.05), 0.01, 1); A.paint(f, "metal", t=lambda co: 0.6)
    return A.build()


def signpost(name):
    A = Asset(name)
    A.mark(); f = A.box((0, 0, 0.95), (0.11, 0.11, 2.1), 0.012, 1); A.paint(f, "sign_wood", t=lambda co: 0.25 + 0.5 * co.z / 2.0)
    A.mark(); f = A.box((0, 0, 2.02), (0.15, 0.15, 0.04), 0.01, 1); A.paint(f, "sign_dark", t=lambda co: 0.6)

    def arrow(z, yaw, length, flip):
        hl = length / 2
        pts2 = [(-hl, -0.085), (hl - 0.12, -0.085), (hl, 0), (hl - 0.12, 0.085), (-hl, 0.085)]
        if flip: pts2 = [(-x, y) for x, y in pts2][::-1]
        R = Matrix.Rotation(yaw, 4, "Z")
        off = R @ Vector((length * 0.38 * (-1 if flip else 1), -0.075, 0))
        def P(x, y, dz):     # board lies in the XZ plane (faces -Y)
            return R @ Vector((x, dz, y)) + Vector((off.x, off.y, z))
        th = 0.018
        front = [A.bm.verts.new(P(x, y, -th)) for x, y in pts2]
        back = [A.bm.verts.new(P(x, y, th)) for x, y in pts2]
        fs = [A.bm.faces.new(front[::-1]), A.bm.faces.new(back)]
        n = len(pts2)
        for i in range(n):
            fs.append(A.bm.faces.new((front[i], front[(i + 1) % n], back[(i + 1) % n], back[i])))
        bmesh.ops.recalc_face_normals(A.bm, faces=fs)
        A.paint(fs, "sign_wood", t=lambda co: 0.75, smooth=False)
        # painted trail blaze at the arrow head
        tip = 1 if not flip else -1
        bl = [A.bm.verts.new(P(tip * (hl - 0.2) + dx, dy, -th - 0.002)) for dx, dy in ((-0.03, -0.05), (0.03, -0.05), (0.03, 0.05), (-0.03, 0.05))]
        bf = A.bm.faces.new(bl if not flip else bl)
        if bf.normal.dot(R @ Vector((0, -1, 0))) < 0: bf.normal_flip()
        A.paint([bf], "sign_yellow", t=lambda co: 0.8, smooth=False)
    arrow(1.72, math.radians(12), 0.78, False)
    arrow(1.44, math.radians(-14), 0.66, True)
    return A.build()


def campfire(name):
    A = Asset(name)
    rnd = random.Random(5)
    bed = A.blob((0, 0, -0.06), (0.5, 0.5, 0.1), 2, 0.05, 3)
    A.paint(bed, lambda co: "char" if Vector((co.x, co.y)).length < 0.32 else "ash", t=lambda co: 0.4 + 0.4 * rnd.random())
    for i in range(11):                               # stone ring
        a = i * 2 * math.pi / 11 + rnd.uniform(-0.1, 0.1)
        rr = 0.6 + rnd.uniform(-0.03, 0.04)
        s = rnd.uniform(0.11, 0.16)
        c = Vector((math.cos(a) * rr, math.sin(a) * rr, s * 0.45))
        fs = A.blob(c, (s * 1.3, s, s * 0.85), 1, 0.18, 40 + i, a)
        key = "stone" if i % 3 else "stone_dark"
        A.paint(fs, key, t=lambda co, c=c: 0.2 + 0.7 * min(1, max(0, (co.z) / 0.2)) - 0.25 * (Vector((co.x, co.y)).length < 0.56), smooth=True)
    for i in range(5):                                # teepee logs
        a = i * 2 * math.pi / 5 + 0.3
        base = Vector((math.cos(a) * 0.36, math.sin(a) * 0.36, 0.03))
        top = Vector((math.cos(a) * 0.05, math.sin(a) * 0.05, 0.42))
        b0 = base - (top - base) * 0.12
        tf, caps = A.tube([b0, b0 + (top - b0) * 0.3, top], [0.05, 0.046, 0.04], 7, cap0=True, cap1=True)
        A.paint(tf, lambda co: "char" if co.z < 0.14 else "bark", t=lambda co: 0.3 + 0.5 * co.z / 0.45)
        A.paint(caps, "wood_cut", t=lambda co: 0.6, smooth=False)
    for i in range(2):                                # crossed base logs, charred
        a = i * 1.6 + 0.4
        d = Vector((math.cos(a), math.sin(a), 0))
        p0, p1 = -d * 0.42 + Vector((0, 0, 0.06)), d * 0.42 + Vector((0, 0, 0.06 + i * 0.05))
        tf, caps = A.tube([p0, p0 + (p1 - p0) * 0.3, p0 + (p1 - p0) * 0.7, p1], [0.065, 0.064, 0.062, 0.06], 7, cap0=True, cap1=True)
        A.paint(tf, lambda co: "char" if Vector((co.x, co.y)).length < 0.28 else "bark", t=lambda co: 0.35)
        A.paint(caps, "wood_cut", t=lambda co: 0.5, smooth=False)
    return A.build()


def embers(name):
    A = Asset(name)
    rnd = random.Random(9)
    for i in range(16):
        a = rnd.uniform(0, 6.28); d = rnd.uniform(0.02, 0.27)
        s = rnd.uniform(0.025, 0.05)
        fs = A.blob((math.cos(a) * d, math.sin(a) * d, 0.02), (s * 1.4, s, s * 0.6), 0, 0.1, i, a)
        A.paint(fs, "ember", t=lambda co: 0.9, smooth=False)
    return A.build()


def flame(name, h, r, seed):
    """Teardrop flame; UV v = height (flame gradient texture), u = 0.5."""
    A = Asset(name)
    rnd = random.Random(seed)
    sides, rings = 7, 7
    vs = []
    for k in range(rings + 1):
        t = k / rings
        rad = r * math.sin(math.pi * min(1, t * 1.15) ** 0.75) * (1 - t) ** 0.35 if k < rings else 0
        ring = []
        for s in range(sides):
            a = s * 2 * math.pi / sides + t * 1.7
            ring.append(A.bm.verts.new((math.cos(a) * rad + math.sin(t * 5 + seed) * 0.02 * t, math.sin(a) * rad, t * h)))
        vs.append(ring)
    fs = []
    for k in range(rings):
        for s in range(sides):
            fs.append(A.bm.faces.new((vs[k][s], vs[k][(s + 1) % sides], vs[k + 1][(s + 1) % sides], vs[k + 1][s])))
    bmesh.ops.remove_doubles(A.bm, verts=vs[-1], dist=1e-5)
    for f in A.bm.faces:
        f.smooth = True
        for l in f.loops:
            l[A.uv].uv = (0.5, min(0.98, max(0.02, l.vert.co.z / h)))
            l[A.col] = (1, 1, 1, l.vert.co.z / h)
    return A.build()


def firewood(name):
    A = Asset(name)
    rnd = random.Random(21)
    rows = [(3, 0.07), (2, 0.19), (1, 0.31)]
    for n, z in rows:
        for i in range(n):
            x = (i - (n - 1) / 2) * 0.15 + rnd.uniform(-0.01, 0.01)
            l = rnd.uniform(0.42, 0.5)
            tf, caps = A.tube([(x, -l / 2, z), (x + rnd.uniform(-0.02, 0.02), l / 2, z)], [0.07, 0.068], 6, cap0=True, cap1=True, twist=0.1)
            A.paint(tf, "bark" if (i + n) % 3 else "bark_grey", t=lambda co: 0.3 + 0.6 * co.z / 0.4)
            A.paint(caps, "wood_cut", t=lambda co: 0.55 + 0.3 * rnd.random(), smooth=False)
    return A.build()


def mushrooms(name, cap, n, seed):
    A = Asset(name)
    rnd = random.Random(seed)
    for i in range(n):
        a = rnd.uniform(0, 6.28); d = 0 if i == 0 else rnd.uniform(0.05, 0.12)
        h = rnd.uniform(0.07, 0.13) * (1.2 if i == 0 else 1)
        cr = h * rnd.uniform(0.6, 0.8)
        c = (math.cos(a) * d, math.sin(a) * d, 0)
        st = A.lathe([(0.012, 0), (0.016, h * 0.5), (0.011, h)], 6, c, cap_top=False)
        A.paint(st, "mush_cream", t=lambda co: 0.5 + 2 * co.z)
        prof = [(0.008, h * 0.95), (cr, h * 0.92), (cr * 0.95, h * 1.08), (cr * 0.7, h * 1.25), (0.0, h * 1.34)]
        cf = A.lathe(prof, 9, c, cap_top=False)
        A.paint(cf, cap, t=lambda co, h=h: 0.3 + 0.6 * (co.z - h * 0.9) / (h * 0.45))
    return A.build()


def seat_log(name):
    """The injured friend's seat log (1.6 m, r 0.22 m) on T_SeatLog: bark wraps once around (u), v = 0.25..1 along the
    length; end caps sample the end-grain squares in the bottom quarter. Centred at the origin, long axis = X."""
    A = Asset(name)
    bm = A.bm
    sides, segs, L, R0 = 18, 8, 1.6, 0.22
    rnd = random.Random(12)
    rings = []
    for j in range(segs + 1):
        x = -L / 2 + L * j / segs
        ring = []
        for i in range(sides):
            a = i * 2 * math.pi / sides
            rr = R0 * (1 + 0.035 * noise.noise(Vector((x * 3, math.cos(a) * 2, math.sin(a) * 2))) + (0.015 if j in (0, segs) else 0))
            ring.append(bm.verts.new((x, math.cos(a) * rr, math.sin(a) * rr)))
        rings.append(ring)
    for j in range(segs):
        for i in range(sides):
            i2 = (i + 1) % sides
            f = bm.faces.new((rings[j][i], rings[j][i2], rings[j + 1][i2], rings[j + 1][i]))
            f.smooth = True
            for l, (uu, vv) in zip(f.loops, ((i, j), (i + 1, j), (i + 1, j + 1), (i, j + 1))):
                l[A.uv].uv = (uu / sides, 0.255 + 0.74 * vv / segs)
                l[A.col] = (1, 1, 1, 0)
    for k, j in enumerate((0, segs)):
        c = bm.verts.new((-L / 2 - 0.004 if j == 0 else L / 2 + 0.004, 0, 0))
        for i in range(sides):
            i2 = (i + 1) % sides
            f = bm.faces.new((c, rings[j][i2], rings[j][i]) if j == 0 else (c, rings[j][i], rings[j][i2]))
            f.smooth = False
            for l in f.loops:
                co = l.vert.co
                cu, cv = (0.125 + 0.25 * k), 0.125
                l[A.uv].uv = (cu + co.y / R0 * 0.115, cv + co.z / R0 * 0.115)
                l[A.col] = (1, 1, 1, 0)
    # snapped branch stub
    sf, sc = A.tube([(0.42, 0.06, 0.15), (0.45, 0.1, 0.27), (0.47, 0.12, 0.33)], [0.045, 0.034, 0.027], 7, cap1=True)
    for f in sf + sc:
        f.smooth = f in sf
        for l in f.loops:
            l[A.uv].uv = (0.3 + 0.2 * (l.vert.co.y + 0.1), 0.4 + 0.3 * l.vert.co.z)
            l[A.col] = (1, 1, 1, 0)
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces[:])
    return A.build()


def stump(name, R, Hs, roots, seed):
    """Stylised cut stump: tapered bark sides, root flares, ring-graded top (wood_cut light centre -> wood_ring)."""
    A = Asset(name)
    rnd = random.Random(seed)
    sides = 10
    prof = [(R * 1.25, -0.05), (R * 1.08, 0.06), (R, Hs * 0.5), (R * 0.97, Hs)]
    rings = []
    for r, z in prof:
        rings.append([A.bm.verts.new((math.cos(i * 2 * math.pi / sides) * r * rnd.uniform(0.95, 1.05), math.sin(i * 2 * math.pi / sides) * r * rnd.uniform(0.95, 1.05), z + (rnd.uniform(-0.02, 0.02) if z == Hs else 0))) for i in range(sides)])
    fs = []
    for j in range(len(rings) - 1):
        for i in range(sides):
            fs.append(A.bm.faces.new((rings[j][i], rings[j][(i + 1) % sides], rings[j + 1][(i + 1) % sides], rings[j + 1][i])))
    A.paint(fs, "bark", t=lambda co: 0.25 + 0.55 * co.z / Hs)
    c = A.bm.verts.new((0, 0, Hs + 0.01))
    top = [A.bm.faces.new((rings[-1][i], rings[-1][(i + 1) % sides], c)) for i in range(sides)]
    A.paint(top, "wood_cut", t=lambda co: 0.95 - 0.55 * min(1, Vector((co.x, co.y)).length / R), smooth=False)
    rim = A.tube([(0, 0, Hs - 0.005), (0, 0, Hs + 0.004)], [R * 1.0, R * 1.0], sides, cap1=False)[0]
    A.paint(rim, "wood_ring", t=lambda co: 0.4)
    for k in range(roots):
        a = k * 2 * math.pi / roots + rnd.uniform(-0.3, 0.3)
        d = Vector((math.cos(a), math.sin(a), 0))
        rf, rc = A.tube([d * R * 0.6 + Vector((0, 0, Hs * 0.35)), d * R * 1.25 + Vector((0, 0, 0.05)), d * R * 1.9 + Vector((0, 0, -0.04))], [R * 0.3, R * 0.2, R * 0.08], 5)
        A.paint(rf + rc, "bark", t=lambda co: 0.3 + 0.4 * co.z / Hs)
    bmesh.ops.recalc_face_normals(A.bm, faces=A.bm.faces[:])
    return A.build()


# =========================================================================== run
C.reset()
objs = []
pine_cells = ["pine_mid", "pine_dark", "pine_teal"]
for i, (H, tiers, star) in enumerate(((9.0, 8, 9), (11.0, 9, 8), (7.5, 7, 9))):
    objs.append(pine("Gen_Pine%d" % i, H, 100 + i, pine_cells[i], tiers, star))
    objs.append(pine("Gen_Pine%d_LOD1" % i, H, 100 + i, pine_cells[i], tiers - 2, 7, lod=1))
    objs.append(pine("Gen_Pine%d_LOD2" % i, H, 100 + i, pine_cells[i], max(4, tiers // 2), 5, lod=2))
broad_cells = ["leaf_green", "leaf_lime", "leaf_orange"]
for i, (H, blobs) in enumerate(((7.0, 7), (6.0, 6), (6.5, 6))):
    objs.append(broadleaf("Gen_Broad%d" % i, H, 200 + i, broad_cells[i], blobs))
    objs.append(broadleaf("Gen_Broad%d_LOD1" % i, H, 200 + i, broad_cells[i], 3, lod=1))
    objs.append(broadleaf("Gen_Broad%d_LOD2" % i, H, 200 + i, broad_cells[i], 3, lod=2))
C.export_fbx(objs, os.path.join(OUT, "Gen_Trees.fbx"))

C.reset()
objs = [bush("Gen_Bush0", 1, "bush_green", 5, "berry_pink"), bush("Gen_Bush1", 2, "bush_dark", 4, "flower_white"), bush("Gen_Bush2", 3, "leaf_green", 4)]
objs += [mushrooms("Gen_MushroomsRed", "mush_red", 4, 1), mushrooms("Gen_MushroomsBrown", "mush_brown", 5, 2)]
objs += [stump("Gen_Stump0", 0.27, 0.44, 5, 1), stump("Gen_Stump1", 0.22, 0.3, 4, 2), stump("Gen_Stump2", 0.34, 0.22, 6, 3)]
C.export_fbx(objs, os.path.join(OUT, "Gen_Plants.fbx"))

C.reset()
objs = [tent("Gen_TentOrange", "tent_orange"), tent("Gen_TentTeal", "tent_teal"), chair("Gen_ChairBlue", "chair_blue"), chair("Gen_ChairRed", "chair_red"),
        backpack("Gen_BackpackOrange", "pack_orange"), backpack("Gen_BackpackGreen", "pack_green"), cooler("Gen_Cooler"), signpost("Gen_Signpost"),
        campfire("Gen_Campfire"), firewood("Gen_Firewood")]
C.export_fbx(objs, os.path.join(OUT, "Gen_Camp.fbx"))

C.reset()
C.export_fbx([seat_log("Gen_SeatLog")], os.path.join(OUT, "Gen_SeatLog.fbx"))

C.reset()
objs = [embers("Gen_Embers"), flame("Gen_Flame0", 0.55, 0.13, 1), flame("Gen_Flame1", 0.38, 0.1, 2), flame("Gen_Flame2", 0.3, 0.09, 3)]
C.export_fbx(objs, os.path.join(OUT, "Gen_Fire.fbx"))
