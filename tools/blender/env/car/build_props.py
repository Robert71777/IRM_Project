"""Car-breakdown environment props (all palette/decal-atlas UV'd, authored around their own origin, Unity frame
via car_lib.U).  blender -b --factory-startup --python build_props.py -- <out.fbx>
Objects (names = Unity mesh names): guard rail, delineator, utility pole, road signs (+ _Face decal meshes),
km stone, warning triangle, hay bales, fence, trees/hedges/bushes (+ _Far low-detail variants), hills, verge tufts and flowers."""
import bpy, bmesh, math, random, sys, os
from mathutils import Vector, Matrix

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import car_lib as L
from car_lib import U

OUT = []


def keep(o, name):
    o.name = o.data.name = name
    OUT.append(o)
    return o


def bar(name, a, b, r, cls, seg=6):
    d = b - a
    ob = L.cyl(name, (0, 0, 0), r, d.length, axis="y", seg=seg)
    q = Vector((0, 0, 1)).rotation_difference(d.normalized())
    L.transform(ob, q.to_matrix().to_4x4())
    L.transform(ob, Matrix.Translation((a + b) * 0.5))
    return L.paint(ob, cls)


def sheet(name, prof, z0, z1, dz_fn=None):
    """Double-sided strip extruded along Unity z from a (x, y) profile; dz_fn(t)->(dx, dy) bends it."""
    verts, faces = [], []
    n = len(prof)
    steps = 4 if dz_fn else 1
    for k in range(steps + 1):
        t = k / steps
        z = z0 + (z1 - z0) * t
        dx, dy = dz_fn(t) if dz_fn else (0, 0)
        for x, y in prof:
            verts.append(U(x + dx, y + dy, z))
    for k in range(steps):
        for i in range(n - 1):
            a = k * n + i
            faces.append([a, a + 1, a + n + 1, a + n])
            faces.append([a, a + n, a + n + 1, a + 1])
    return L.from_pydata(name, verts, faces)


# ------------------------------------------------------------------ road furniture

def guard_rail():
    prof = [(0.0, 0.45), (0.06, 0.50), (0.025, 0.565), (0.025, 0.635), (0.06, 0.70), (0.0, 0.75)]
    parts = [L.paint(sheet("beam", prof, 0.0, 4.0), "rail_steel")]
    parts.append(L.paint(L.box("post", (-0.14, 0.36, 0.0), (0.10, 0.72, 0.055)), "rail_post"))
    parts.append(L.paint(L.box("spacer", (-0.06, 0.60, 0.0), (0.10, 0.22, 0.06)), "rail_post"))
    parts.append(L.paint(L.box("bolt", (0.035, 0.60, 0.0), (0.02, 0.05, 0.05)), "rail_post"))
    keep(L.join(parts, "x"), "Rail")
    # terminal: ramps down into the ground over 4 m and flares away from the road
    parts = [L.paint(sheet("beam", prof, 0.0, 4.0, lambda t: (-0.25 * t * t, -0.62 * t)), "rail_steel")]
    parts.append(L.paint(L.box("post", (-0.14, 0.36, 0.0), (0.10, 0.72, 0.055)), "rail_post"))
    parts.append(L.paint(L.box("post2", (-0.20, 0.20, 2.0), (0.10, 0.40, 0.055)), "rail_post"))
    keep(L.join(parts, "x"), "RailEnd")


def delineator():
    sec = [(-0.06, -0.04), (0.06, -0.04), (0.035, 0.05), (-0.035, 0.05)]     # (x, z) trapezoid, wide side to -z

    def post(y0, y1, cls):
        verts = [U(x, y0, z) for x, z in sec] + [U(x, y1, z) for x, z in sec]
        faces = [[0, 1, 2, 3][::-1], [4, 5, 6, 7]] + [[i, (i + 1) % 4, 4 + (i + 1) % 4, 4 + i] for i in range(4)]
        o = L.from_pydata("p", verts, faces); L.fix_normals(o)
        return L.paint(o, cls)
    parts = [post(-0.2, 0.74, "delin_white"), post(0.74, 1.0, "delin_black")]
    parts.append(L.paint(L.box("refl", (0, 0.86, -0.043), (0.045, 0.13, 0.008)), "reflector_orange"))
    for dx in (-0.015, 0.015):
        parts.append(L.paint(L.cyl("dot", (dx, 0.88, 0.052), 0.011, 0.006, axis="z", seg=6), "reflector_white"))
    parts.append(L.paint(L.box("cap", (0, 1.005, 0.005), (0.125, 0.02, 0.10), rot=(12, 0, 0)), "delin_black"))
    keep(L.join(parts, "x"), "Delineator")


def utility_pole():
    parts = [L.paint(L.cyl("pole", (0, 4.6, 0), 0.14, 9.6, axis="y", seg=8, r2=0.10), "pole_wood")]
    parts.append(L.paint(L.box("arm", (0, 8.55, 0), (1.9, 0.11, 0.11)), "pole_wood_dark"))
    for s in (-1, 1):
        parts.append(bar("brace", U(0, 8.05, 0.0), U(s * 0.55, 8.52, 0.0), 0.025, "pole_wood_dark", 4))
    for x in (-0.82, 0.0, 0.82):
        y = 8.62 if x else 9.42
        parts.append(L.paint(L.cyl("ins", (x, y, 0), 0.05, 0.16, axis="y", seg=8, r2=0.035), "insulator"))
        parts.append(L.paint(L.cyl("ins2", (x, y + 0.03, 0), 0.065, 0.025, axis="y", seg=8), "insulator"))
    parts.append(L.paint(L.cyl("cap", (0, 9.42 - 0.09, 0), 0.105, 0.06, axis="y", seg=8), "pole_wood_dark"))
    parts.append(L.paint(L.cyl("tx", (0.0, 6.6, 0.22), 0.20, 0.55, axis="y", seg=10), "silo_grey"))   # small transformer can
    keep(L.join(parts, "x"), "Pole")


def plate_face(name, verts_xy, rect, z, mapping):
    """Flat decal face (facing -z) from (x, y) polygon; mapping(x, y)->(s, t)."""
    o = L.from_pydata(name, [U(x, y, z) for x, y in verts_xy], [list(range(len(verts_xy)))])
    L.fix_normals(o)
    me = o.data
    uv = me.uv_layers.new(name="UVMap")
    # ensure facing -z (Blender -Y)
    if me.polygons[0].normal.y > 0:
        me.flip_normals()
    for poly in me.polygons:
        for li in poly.loop_indices:
            co = me.vertices[me.loops[li].vertex_index].co
            s, t = mapping(co.x, co.z)
            uv.data[li].uv = L.decal_uv(rect, s, t)
    o["target"] = "decal"
    return o


def signs():
    # speed limit (round), face towards -z
    H = 2.15
    parts = [L.paint(L.cyl("post", (0, 1.25, 0.03), 0.035, 2.5, axis="y", seg=8), "sign_post")]
    parts.append(L.paint(L.cyl("disc", (0, H, 0.0), 0.32, 0.02, axis="z", seg=24), "sign_back"))
    parts.append(L.paint(L.box("clamp", (0, H, 0.022), (0.08, 0.3, 0.02)), "sign_post"))
    keep(L.join(parts, "x"), "SignSpeed")
    ring = [(math.cos(a) * 0.31, H + math.sin(a) * 0.31) for a in [k / 24 * math.tau for k in range(24)]]
    keep(plate_face("f", ring, "speed", -0.0115, lambda x, y: (x / 0.64 + 0.5, (y - H) / 0.64 + 0.5)), "SignSpeed_Face")

    # deer warning (triangle) with priority-road sign below? keep separate: warning sign
    S, H = 0.95, 1.75
    w, h = S * 244 / 256, S * 226 / 256
    tri = [(0, H + h), (w / 2, H), (-w / 2, H)]
    parts = [L.paint(L.cyl("post", (0, (H + h) / 2, 0.03), 0.035, H + h * 0.8, axis="y", seg=8), "sign_post")]
    back = L.from_pydata("back", [U(x, y, 0.0) for x, y in [(0, H + h + 0.03), (w / 2 + 0.035, H - 0.02), (-w / 2 - 0.035, H - 0.02)]], [[0, 1, 2]])
    sol = back.modifiers.new("s", 'SOLIDIFY'); sol.thickness = 0.02; L.apply_mod(back, sol); L.fix_normals(back)
    parts.append(L.paint(back, "sign_back"))
    keep(L.join(parts, "x"), "SignDeer")
    keep(plate_face("f", tri, "deer", -0.012, lambda x, y: (x / S + 0.5, 1 - 232 / 256 + (y - H) / S)), "SignDeer_Face")

    # priority road (diamond)
    D, H = 0.30, 2.0
    parts = [L.paint(L.cyl("post", (0, 1.15, 0.03), 0.035, 2.3, axis="y", seg=8), "sign_post")]
    back = L.box("back", (0, H, 0.0), (D * 1.414 + 0.03, D * 1.414 + 0.03, 0.02), rot=(0, 0, 45))
    parts.append(L.paint(back, "sign_back"))
    keep(L.join(parts, "x"), "SignPriority")
    dia = [(0, H + D), (D, H), (0, H - D), (-D, H)]
    keep(plate_face("f", dia, "priority", -0.0115, lambda x, y: (x / (2 * D) + 0.5, (y - H) / (2 * D) + 0.5)), "SignPriority_Face")

    # yellow direction sign on two posts
    W, Hs, H = 1.6, 0.4, 1.9
    parts = [L.paint(L.cyl("post", (x, 1.05, 0.03), 0.035, 2.1, axis="y", seg=8), "sign_post") for x in (-0.6, 0.6)]
    parts.append(L.paint(L.box("back", (0, H, 0.0), (W + 0.03, Hs + 0.03, 0.025)), "sign_back"))
    keep(L.join(parts, "x"), "SignDirection")
    rc = [(-W / 2, H - Hs / 2), (W / 2, H - Hs / 2), (W / 2, H + Hs / 2), (-W / 2, H + Hs / 2)]
    keep(plate_face("f", rc, "direction", -0.0135, lambda x, y: (x / W + 0.5, (y - H) / Hs + 0.5)), "SignDirection_Face")

    # farm shop board on wooden posts
    W, Hs, H = 1.3, 0.33, 1.15
    parts = [L.paint(L.box("post", (x, 0.7, 0.04), (0.08, 1.4, 0.08)), "fence_wood_dark") for x in (-0.55, 0.55)]
    parts.append(L.paint(L.box("board", (0, H, 0.0), (W + 0.06, Hs + 0.06, 0.03)), "fence_wood"))
    parts.append(L.paint(L.box("roof", (0, H + 0.25, 0.0), (W + 0.2, 0.04, 0.2), rot=(0, 0, 0)), "roof_tile"))
    keep(L.join(parts, "x"), "FarmSign")
    rc = [(-W / 2, H - Hs / 2), (W / 2, H - Hs / 2), (W / 2, H + Hs / 2), (-W / 2, H + Hs / 2)]
    keep(plate_face("f", rc, "farmshop", -0.016, lambda x, y: (x / W + 0.5, (y - H) / Hs + 0.5)), "FarmSign_Face")

    # km stone: white post with black cap band, faces on -z and +z
    st = L.box("stone", (0, 0.32, 0), (0.24, 0.64, 0.20), bevel=0.03, seg=2)
    L.paint_faces(st, lambda c, n: "km_black" if c.z > 0.56 else "km_white")
    keep(st, "KmPost")
    f1 = plate_face("f", [(-0.1, 0.2), (0.1, 0.2), (0.1, 0.56), (-0.1, 0.56)], "km", -0.1015, lambda x, y: (x / 0.2 + 0.5, 0.05 + (y - 0.2) / 0.36 * 0.72))
    f2 = plate_face("f", [(-0.1, 0.2), (0.1, 0.2), (0.1, 0.56), (-0.1, 0.56)], "km", -0.1015, lambda x, y: (x / 0.2 + 0.5, 0.05 + (y - 0.2) / 0.36 * 0.72))
    L.transform(f2, Matrix.Rotation(math.pi, 4, 'Z'))
    keep(L.join([f1, f2], "x"), "KmPost_Face")


def warning_triangle():
    side, y0 = 0.46, 0.075
    h = side * 0.866
    l, r, t = U(-side / 2, y0, 0), U(side / 2, y0, 0), U(0, y0 + h, 0)
    parts = []
    nz = Vector((0, 1, 0))        # Unity z (plate normal)
    for a, b in ((l, r), (r, t), (t, l)):
        d = (b - a).normalized()
        p = d.cross(nz).normalized()
        cen = (l + r + t) / 3
        if p.dot((a + b) * 0.5 - cen) < 0: p = -p        # outward
        a2, b2 = a - d * 0.02, b + d * 0.02
        vs = []
        for q in (a2, b2):
            for pw in (-0.045, 0.01):
                for tz in (-0.006, 0.006):
                    vs.append(q + p * pw + nz * tz)
        fs = [[0, 1, 3, 2], [4, 6, 7, 5], [0, 4, 5, 1], [2, 3, 7, 6], [0, 2, 6, 4], [1, 5, 7, 3]]
        o = L.from_pydata("beam", vs, fs); L.fix_normals(o)
        parts.append(o)
    frame = L.join(parts, "x")
    frame["target"] = "triangle"
    keep(frame, "Triangle_Frame")
    st = [bar("leg", U(-0.2, 0.01, 0.12), U(0.2, 0.01, 0.12), 0.01, "triangle_case"),
          bar("leg", U(-0.18, 0.01, -0.04), U(-0.18, 0.01, 0.12), 0.008, "triangle_case"),
          bar("leg", U(0.18, 0.01, -0.04), U(0.18, 0.01, 0.12), 0.008, "triangle_case"),
          bar("leg", U(0, y0 + h * 0.4, 0.005), U(0, 0.01, 0.14), 0.006, "triangle_case")]
    keep(L.join(st, "x"), "Triangle_Stand")


def hay_bales():
    for name, cls, cap in (("HayBale", "hay", "hay_dark"), ("HayBaleWrap", "bale_wrap", "bale_wrap")):
        o = L.cyl("b", (0, 0.72, 0), 0.72, 1.2, axis="x", seg=16)
        L.bevel_apply(o, 0.12, 2, 30)
        L.paint_faces(o, lambda c, n, cap=cap, cls=cls: cap if abs(n.x) > 0.8 else cls)
        L.shade(o, 50)
        keep(o, name)


def fence():
    parts = []
    for x in (0.0, 3.0):
        parts.append(L.paint(L.box("post", (0, 0.55, x), (0.1, 1.1, 0.1)), "fence_wood_dark"))
    for y in (0.45, 0.85):
        parts.append(L.paint(L.box("rail", (0, y, 1.5), (0.05, 0.1, 3.0)), "fence_wood"))
    keep(L.join(parts, "x"), "Fence")


# ------------------------------------------------------------------ vegetation

def blob(name, c, s, subdiv, seed, jitter=0.1):
    return L.ico(name, c, s, subdiv=subdiv, jitter=jitter, seed=seed)


def tree(name, seed, kind, lod):
    rnd = random.Random(seed)
    parts = []
    if kind == "round":
        h, cr = 5.2, 2.3
        trunk = L.cyl("t", (0, h * 0.3, 0), 0.17, h * 0.6, axis="y", seg=6 if lod == 0 else 4, r2=0.11)
        parts.append(L.paint(trunk, "trunk"))
        if lod == 0:
            for k in range(3):
                a = rnd.uniform(0, math.tau)
                parts.append(bar("br", U(0, h * 0.42, 0), U(math.cos(a) * 0.9, h * 0.62, math.sin(a) * 0.9), 0.06, "trunk", 4))
        blobs = [((0, h * 0.78, 0), (cr, cr * 0.82, cr))]
        n = 4 if lod == 0 else 1
        for k in range(n):
            a = k / n * math.tau + rnd.uniform(-0.4, 0.4)
            blobs.append(((math.cos(a) * cr * 0.55, h * rnd.uniform(0.70, 0.95), math.sin(a) * cr * 0.55), (cr * 0.62,) * 3))
        grad = ("canopy_a", "canopy_b", "canopy_c")[seed % 3]
    elif kind == "poplar":
        h, cr = 9.0, 1.0
        parts.append(L.paint(L.cyl("t", (0, 1.2, 0), 0.15, 2.4, axis="y", seg=6 if lod == 0 else 4, r2=0.1), "trunk"))
        blobs = [((0, 4.6, 0), (cr * 1.2, 3.4, cr * 1.2))]
        if lod == 0:
            blobs += [((0.15, 3.2, 0.1), (cr, 1.6, cr)), ((-0.1, 6.8, 0.0), (cr * 0.8, 1.9, cr * 0.8))]
        grad = "poplar"
    elif kind == "fruit":
        h, cr = 3.2, 1.6
        parts.append(L.paint(L.cyl("t", (0, 0.7, 0), 0.12, 1.4, axis="y", seg=6 if lod == 0 else 4, r2=0.09), "trunk"))
        blobs = [((0, 2.3, 0), (cr, cr * 0.7, cr))]
        if lod == 0:
            blobs += [((0.7, 2.1, 0.2), (0.9, 0.7, 0.9)), ((-0.6, 2.2, -0.3), (0.9, 0.7, 0.9))]
        grad = "canopy_b"
    elif kind == "bush":
        blobs = [((0, 0.55, 0), (1.0, 0.75, 0.9))]
        if lod == 0:
            blobs += [((0.7, 0.4, 0.2), (0.65, 0.5, 0.65)), ((-0.6, 0.45, -0.25), (0.7, 0.55, 0.6))]
        grad = "hedge"
    elif kind == "pine":
        parts.append(L.paint(L.cyl("t", (0, 0.8, 0), 0.14, 1.6, axis="y", seg=5 if lod == 0 else 4, r2=0.1), "trunk"))
        tiers = [(1.2, 2.0, 2.6), (2.6, 1.5, 2.2), (3.8, 1.05, 1.9), (4.9, 0.6, 1.5)] if lod == 0 else [(1.2, 1.9, 3.2), (3.3, 1.2, 2.6)]
        for y, r, hh in tiers:
            c = L.cyl("cone", (0, y + hh / 2, 0), r, hh, axis="y", seg=7 if lod == 0 else 5, r2=0.0)
            parts.append(c)
        blobs = []
        grad = "pine"
    elif kind == "hedge":
        blobs = []
        n = 6 if lod == 0 else 2
        for k in range(n):
            z = -3.0 + (k + 0.5) * 6.0 / n
            blobs.append(((rnd.uniform(-0.1, 0.1), 0.75, z), (0.95, rnd.uniform(0.75, 0.95), 6.0 / n * 0.75)))
        grad = "hedge"
    for k, (c, s) in enumerate(blobs):
        parts.append(blob("b", c, s, 2 if lod == 0 else 1, seed * 31 + k, 0.05 if lod == 0 else 0.0))
    canopy = [p for p in parts if not p.data.uv_layers]
    wood = [p for p in parts if p.data.uv_layers]
    cj = L.join(canopy, "c")
    lo, hi = L._range(cj.data, 2)
    L.paint(cj, grad, grad_range=(lo, hi))
    o = L.join([cj] + wood, name)
    L.shade(o, None)
    return keep(o, name + ("_Far" if lod else ""))


def hills():
    for name, grad, sub in (("HillA", "hill_green", 3), ("HillB", "hill_green", 3), ("HillFar", "hill_far", 2)):
        o = L.ico("h", (0, 0, 0), (1, 1, 1), subdiv=sub, jitter=0.0, seed=1)
        rnd = random.Random(len(name) * 7 + sub)
        for v in o.data.vertices:
            v.co *= 1.0 + rnd.uniform(-0.06, 0.06)
            if v.co.z < 0: v.co.z = -0.02
        o.data.update()
        L.paint(o, grad, grad_range=(0.0, 1.0))
        L.shade(o, None)
        keep(o, name)
    # distant tree clump (several blobs) for hill tops / field edges
    parts = []
    rnd = random.Random(5)
    for k in range(7):
        a = rnd.uniform(0, math.tau); d = rnd.uniform(0, 3.5)
        s = rnd.uniform(1.6, 2.6)
        parts.append(blob("b", (math.cos(a) * d, s * 0.9, math.sin(a) * d), (s, s * 0.9, s), 1, k, 0.0))
    cj = L.join(parts, "c")
    L.paint(cj, "canopy_a", grad_range=L._range(cj.data, 2))
    L.shade(cj, None)
    keep(cj, "TreeClump")


def tufts():
    for name, blades, hmin, hmax, grad in (("Tuft", 6, 0.22, 0.45, "grass_tall"), ("Tuft_Far", 3, 0.25, 0.45, "grass_tall"),
                                            ("TuftTall", 8, 0.5, 0.9, "grass_tall")):
        rnd = random.Random(len(name) + blades)
        verts, faces = [], []
        for b in range(blades):
            a = rnd.uniform(0, math.tau); off = rnd.uniform(0, 0.08)
            cx, cz = math.cos(a) * off, math.sin(a) * off
            h = rnd.uniform(hmin, hmax)
            lean = rnd.uniform(0.05, 0.25) * h
            ra = rnd.uniform(0, math.tau)
            w = 0.035
            i = len(verts)
            verts += [U(cx + math.cos(ra) * w, 0, cz + math.sin(ra) * w), U(cx - math.cos(ra) * w, 0, cz - math.sin(ra) * w),
                      U(cx + math.cos(a) * lean, h, cz + math.sin(a) * lean)]
            faces += [[i, i + 1, i + 2], [i, i + 2, i + 1]]
        o = L.from_pydata(name, verts, faces)
        L.paint(o, grad, grad_range=(0.0, hmax))
        L.shade(o, None)
        keep(o, name)
    for name, cls in (("FlowerRed", "poppy_red"), ("FlowerWhite", "flower_white"), ("FlowerBlue", "flower_blue"), ("FlowerYellow", "flower_yellow")):
        stem = L.from_pydata("s", [U(-0.008, 0, 0), U(0.008, 0, 0), U(0.01, 0.42, 0.02)], [[0, 1, 2], [0, 2, 1]])
        L.paint(stem, "grass_tall", grad_range=(0.0, 0.45))
        head = L.cyl("h", (0.01, 0.43, 0.02), 0.045, 0.035, axis="y", seg=5, r2=0.02)
        L.paint(head, cls)
        o = L.join([stem, head], name)
        L.shade(o, None)
        keep(o, name)


def corn():
    """Single maize plant (~20 tris) for the near crop rows."""
    rnd = random.Random(3)
    parts = [L.paint(L.cyl("stalk", (0, 0.9, 0), 0.02, 1.8, axis="y", seg=3, r2=0.012), "corn")]
    verts, faces = [], []
    for k in range(5):
        a = k * 2.4 + rnd.uniform(-0.3, 0.3)
        y = 0.35 + k * 0.28
        d = Vector((math.cos(a), 0, math.sin(a)))
        i = len(verts)
        p0 = U(0, y, 0); p1 = U(d.x * 0.35, y + 0.22, d.z * 0.35); p2 = U(d.x * 0.6, y + 0.05, d.z * 0.6)
        side = U(-d.z * 0.05, 0, d.x * 0.05)
        verts += [p0 - side, p0 + side, p1 + side, p1 - side, p2]
        faces += [[i, i + 1, i + 2, i + 3], [i + 3, i + 2, i + 4], [i, i + 3, i + 2, i + 1], [i + 3, i + 4, i + 2]]
    lv = L.from_pydata("leaves", verts, faces)
    L.paint(lv, "corn", grad_range=(0.0, 1.9))
    parts.append(lv)
    parts.append(L.paint(L.cyl("tassel", (0, 1.9, 0), 0.04, 0.2, axis="y", seg=3, r2=0.0), "field_wheat"))
    o = L.join(parts, "Corn")
    L.shade(o, None)
    keep(o, "Corn")


def main():
    out = sys.argv[sys.argv.index("--") + 1]
    L.reset()
    guard_rail(); delineator(); utility_pole(); signs(); warning_triangle(); hay_bales(); fence()
    for lod in (0, 1):
        tree("TreeA", 1, "round", lod); tree("TreeB", 2, "round", lod); tree("TreeC", 3, "round", lod)
        tree("Poplar", 4, "poplar", lod); tree("FruitTree", 5, "fruit", lod); tree("Bush", 6, "bush", lod)
        tree("Pine", 7, "pine", lod); tree("Hedge", 8, "hedge", lod)
    hills(); tufts(); corn()
    for o in OUT:
        if not o.data.uv_layers: o.data.uv_layers.new(name="UVMap")
        print("OBJ", o.name, L.tris(o), o.get("target", "palette"))
    L.export_fbx(OUT, out)


if __name__ == "__main__":
    main()
