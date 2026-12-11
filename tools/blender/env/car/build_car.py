"""Procedural stylised estate/hatchback for the SplintIt car-breakdown scenario (rear hatch open, NPC sits
in the boot).  Run headless:
  blender --background --factory-startup --python build_car.py -- <out.fbx>
Unity-local frame: x right, y up, z forward; rear bumper face at z~0, front at z~4.12, width 1.76.
Matches the gameplay colliders in HikingDemoSceneBuilder.EnvCar.cs (boot floor top 0.44, boot walls
|x|<=0.76, rear seat back at z~1.02, roof 1.46, hatch hinge (0, 1.43, 0.27)).
Exports per LOD (0..2): CarBody_LODn (palette), CarGlass_LODn, CarTail_LODn, CarHazard_LODn, CarPlate_LOD0
(decal atlas), plus CarBag (palette, authored around its own origin) and CarSpare (ground props).
"""
import bpy, bmesh, math, sys, os
from mathutils import Vector, Matrix

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import car_lib as L
from car_lib import U

PROFILE = [(0.03, 0.22), (0.0, 0.30), (0.0, 0.52), (0.04, 0.60), (0.07, 0.97), (0.25, 1.40), (0.45, 1.46),
           (2.45, 1.46), (2.78, 1.40), (3.50, 0.97), (3.70, 0.93), (4.15, 0.84), (4.36, 0.74), (4.44, 0.55),
           (4.43, 0.30), (4.36, 0.22)]          # (z, y) side silhouette
HALF_W = 0.88
AXLES = (0.85, 3.58)
WHEEL_R, WHEEL_X, WHEEL_Y = 0.31, 0.775, 0.31
CAVITY = [(-0.40, 0.50), (0.10, 0.50), (0.13, 0.44), (1.00, 0.44), (1.02, 0.30), (3.40, 0.30), (3.45, 0.92),
          (2.757, 1.361), (2.45, 1.395), (0.38, 1.395), (-0.40, 1.395)]   # interior volume (z, y)
WIN_LO, WIN_HI = 0.99, 1.37
HINGE = (0.0, 1.43, 0.27)
HATCH_OPEN_DEG = -130.0


def cavity_hw(y):
    return 0.76 - 0.12 * min(1.0, max(0.0, (y - 0.95) / 0.45))


def tumble(x, y):
    return x * (1.0 - 0.14 * min(1.0, max(0.0, (y - 0.95) / 0.5)))


def a_pillar_z(y):
    return 2.78 + (1.40 - y) * (0.72 / 0.43) - 0.10


def in_poly(z, y, poly):
    inside = False
    n = len(poly)
    for i in range(n):
        z1, y1 = poly[i]; z2, y2 = poly[(i + 1) % n]
        if (y1 > y) != (y2 > y):
            zc = z1 + (y - y1) / (y2 - y1) * (z2 - z1)
            if z < zc: inside = not inside
    return inside


def prism(name, prof, hw_fn):
    """Extrude a (z, y) polygon across x with half-width hw_fn(y)."""
    n = len(prof)
    verts = [U(-hw_fn(y), y, z) for z, y in prof] + [U(hw_fn(y), y, z) for z, y in prof]
    faces = [list(range(n))[::-1], list(range(n, 2 * n))]
    for i in range(n):
        j = (i + 1) % n
        faces.append([i, j, n + j, n + i])
    ob = L.from_pydata(name, verts, faces)
    L.fix_normals(ob)
    return ob


# ------------------------------------------------------------------ body shell

def build_shell(lod):
    body = prism("shell", PROFILE, lambda y: HALF_W)
    if lod < 2:
        L.bevel_apply(body, 0.07 if lod == 0 else 0.05, 3 if lod == 0 else 1, 28)
    # bisect so window / pillar classification follows clean edges
    for z in (0.36, 0.96, 1.08, 1.93, 2.06):
        L.bisect(body, U(0, 0, z), U(0, 0, 1))
    for y in (0.30, WIN_LO, WIN_HI):
        L.bisect(body, U(0, y, 0), U(0, 1, 0))
    for x in (-0.66, 0.66):
        L.bisect(body, U(x, 0, 0), U(1, 0, 0))
    L.bisect(body, U(0, 1.40, 2.68), U(0, 0.72, 0.43))     # A-pillar line parallel to the windscreen
    # tumblehome + plan-view taper at the ends
    me = body.data
    for v in me.vertices:
        x, z, y = v.co.x, v.co.y, v.co.z
        x = tumble(x, y)
        if z < 0.35: x *= 1.0 - 0.05 * ((0.35 - z) / 0.35) ** 2
        if z > 3.90: x *= 1.0 - 0.10 * ((z - 3.90) / 0.54) ** 2
        v.co.x = x
    me.update()
    # wheel arches
    for az in AXLES:
        for s in (-1, 1):
            c = L.cyl("arch", (s * 0.93, WHEEL_Y, az), WHEEL_R + 0.065, 0.66, axis="x", seg=28 if lod == 0 else 14)
            L.boolean(body, c)
    # interior volume
    cav = prism("cavity", CAVITY, cavity_hw)
    L.boolean(body, cav)
    return body


def classify_shell(c, n):
    x, z, y = c.x, c.y, c.z
    ax = abs(x)
    # interior?
    if in_poly(z, y, CAVITY) and ax <= cavity_hw(y) + 0.004 and not (z < 0.12 and y > 0.49):
        if n.z > 0.7: return "car_carpet"
        if n.z < -0.7: return "car_headliner"
        return "car_int_light"
    # wheel wells
    for az in AXLES:
        if ax > 0.55 and (abs(n.x) < 0.5 or ax < 0.75) and (Vector((z, y)) - Vector((az, WHEEL_Y))).length < WHEEL_R + 0.075:
            return "car_trim"
    if WIN_LO < y < WIN_HI:
        if abs(n.x) > 0.3:
            if 0.36 < z < 0.96 or 1.08 < z < 1.93 or (2.06 < z < a_pillar_z(y)):
                return "glass"
            if 0.96 <= z <= 1.08 or 1.93 <= z <= 2.06:
                return "car_black"
        elif n.y > 0.25 and n.z > 0.2 and ax < 0.66 and z > 2.6:
            return "glass"
    if y < 0.30: return "car_trim"
    if z > 4.3 and y < 0.42 and ax < 0.62: return "car_grille"
    if z < 0.06 and y < 0.50 and n.y < -0.5 and y > 0.31: return "car_paint"
    return "car_paint"


def kill_inner_windows(c, n):
    x, z, y = c.x, c.y, c.z
    if not (WIN_LO < y < WIN_HI): return False
    if not (in_poly(z, y, CAVITY) and abs(x) <= cavity_hw(y) + 0.004): return False
    if abs(n.x) > 0.3 and (0.36 < z < 0.96 or 1.08 < z < 1.93 or 2.06 < z < a_pillar_z(y)):
        return True
    if n.y < -0.25 and n.z < -0.2 and abs(x) < 0.66 and z > 2.6:
        return True
    return False


def shell_parts(lod):
    body = build_shell(lod)
    L.delete_faces(body, kill_inner_windows)
    parts = L.split_by(body, lambda c, n: "glass" if classify_shell(c, n) == "glass" else "paint",
                       {"glass": ("shell_glass", "glass"), "paint": ("shell_paint", "palette")})
    if "paint" in parts:
        L.paint_faces(parts["paint"], lambda c, n: classify_shell(c, n))
    return list(parts.values())


# ------------------------------------------------------------------ hatch (opened)

def build_hatch(lod):
    pts = [(0.27, 1.43), (0.25, 1.40), (0.16, 1.19), (0.07, 0.97), (0.05, 0.78), (0.04, 0.60), (0.02, 0.51)]
    xs = [-1.0, -0.66, -0.33, 0.0, 0.33, 0.66, 1.0] if lod == 0 else [-1.0, 0.0, 1.0]
    verts, faces = [], []
    for z, y in pts:
        hw = 0.73 - 0.09 * min(1.0, max(0.0, (y - 0.95) / 0.45))
        for t in xs:
            verts.append(U(t * hw, y, z + 0.035 * t * t))      # slight plan curvature
    w = len(xs)
    for i in range(len(pts) - 1):
        for k in range(w - 1):
            a = i * w + k
            faces.append([a, a + 1, a + w + 1, a + w])
    hatch = L.from_pydata("hatch", verts, faces)
    sol = hatch.modifiers.new("sol", 'SOLIDIFY')
    sol.thickness = 0.05
    sol.offset = 1.0
    L.apply_mod(hatch, sol)
    L.fix_normals(hatch)
    if lod == 0:
        L.bevel_apply(hatch, 0.012, 1, 40)

    def hcls(c, n):
        x, z, y = c.x, c.y, c.z
        outer = n.y < -0.2      # faces looking backwards (-z) are the outside skin when closed
        if outer and 0.99 < y < 1.36 and abs(x) < 0.58: return "glass"
        if not outer and abs(n.y) > 0.2: return "car_int_dark"
        return "car_paint"
    parts = L.split_by(hatch, lambda c, n: "glass" if hcls(c, n) == "glass" else "paint",
                       {"glass": ("hatch_glass", "glass"), "paint": ("hatch_paint", "palette")})
    if "paint" in parts:
        L.paint_faces(parts["paint"], hcls)
    out = list(parts.values())
    # spoiler, third brake light, wiper, badge, inner tail-light segments
    out.append(L.paint(L.box("spoiler", (0, 1.445, 0.215), (1.28, 0.04, 0.16), rot=(-8, 0, 0), bevel=0.015 if lod == 0 else 0, seg=2), "car_paint"))
    out.append(L.set_target(L.box("brake3", (0, 1.415, 0.205), (0.36, 0.025, 0.02)), "tail"))
    if lod == 0:
        out.append(L.paint(L.box("wiper", (0.05, 1.06, 0.075), (0.62, 0.012, 0.015), rot=(0, 0, 12)), "car_black"))
        out.append(L.paint(L.cyl("badge", (0, 0.86, 0.035), 0.045, 0.012, axis="z", seg=12), "car_chrome"))
        out.append(L.paint(L.box("handle", (0, 0.70, 0.032), (0.22, 0.03, 0.02)), "car_chrome"))
    for s in (-1, 1):
        out.append(L.set_target(L.box("htail", (s * 0.56, 0.88, 0.055), (0.24, 0.09, 0.03), rot=(-8, 0, 0)), "tail"))
    for o in out:
        L.rot_about_x(o, HINGE, HATCH_OPEN_DEG)
    # gas struts (body -> hatch) stay in body space
    hinge = U(*HINGE)
    for s in (-1, 1):
        a = U(s * 0.74, 0.86, 0.30)
        p = U(s * 0.66, 1.0, 0.27)          # point on the closed hatch ~40% down
        pr = (p - hinge)
        rm = Matrix.Rotation(math.radians(HATCH_OPEN_DEG), 3, 'X')
        b = hinge + rm @ pr
        out.append(bar("strut", a, b, 0.011, "car_black" if lod else "car_chrome"))
    return out


def bar(name, a, b, r, cls, seg=6):
    d = b - a
    ob = L.cyl(name, (0, 0, 0), r, d.length, axis="y", seg=seg)
    q = Vector((0, 0, 1)).rotation_difference(d.normalized())
    L.transform(ob, q.to_matrix().to_4x4())
    L.transform(ob, Matrix.Translation((a + b) * 0.5))
    return L.paint(ob, cls)


# ------------------------------------------------------------------ wheels

def wheel(name, cx, cy, cz, side, lod, flat=False):
    seg = (24, 12, 8)[lod]
    tw = 0.105
    tyre_prof = [(0.205, -tw * 0.92), (0.26, -tw), (0.295, -tw * 0.9), (0.31, -tw * 0.55), (0.31, tw * 0.55),
                 (0.295, tw * 0.9), (0.26, tw), (0.205, tw * 0.92)]
    if lod == 2: tyre_prof = [(0.2, -tw), (0.31, -tw), (0.31, tw), (0.2, tw)]
    tyre = L.lathe(name + "_tyre", tyre_prof, seg, axis="x")
    me = tyre.data
    for v in me.vertices:
        if flat and v.co.z < -0.17:                       # squashed bottom of the flat tyre (Blender Z = up)
            v.co.z = -0.17 - (-0.17 - v.co.z) * 0.25
            v.co.x *= 1.0 + 0.12 * min(1.0, (-0.17 - v.co.z + 0.03) / 0.05)
    me.update()
    L.paint_faces(tyre, lambda c, n: "car_tyre" if abs(n.x) < 0.6 else "car_tyre_side")
    parts = [tyre]
    rim_x = side * 0.055
    rim = L.cyl(name + "_rim", (rim_x, 0, 0), 0.205, 0.03, axis="x", seg=seg)
    L.paint(rim, "car_rim")
    parts.append(rim)
    if lod < 2:
        barrel = L.cyl(name + "_barrel", (-side * 0.01, 0, 0), 0.19, 0.17, axis="x", seg=seg, cap=False)
        L.paint(barrel, "car_disc")
        parts.append(barrel)
    if lod == 0:
        # 5 spokes + hub + brake disc + rim dish
        hole = L.cyl(name + "_dish", (rim_x + side * 0.016, 0, 0), 0.165, 0.004, axis="x", seg=seg)
        L.paint(hole, "car_tyre_side")
        parts.append(hole)
        for k in range(5):
            sp = L.box(name + "_spoke", (rim_x + side * 0.02, 0.11, 0.0), (0.035, 0.17, 0.05))
            L.transform(sp, Matrix.Rotation(math.radians(k * 72.0), 4, 'X'))
            L.paint(sp, "car_rim")
            parts.append(sp)
        hub = L.cyl(name + "_hub", (rim_x + side * 0.028, 0, 0), 0.06, 0.03, axis="x", seg=10)
        L.paint(hub, "car_chrome")
        parts.append(hub)
        disc = L.cyl(name + "_disc", (-side * 0.03, 0, 0), 0.15, 0.02, axis="x", seg=seg)
        L.paint(disc, "car_disc")
        parts.append(disc)
    for p in parts:
        L.transform(p, Matrix.Translation(U(cx, cy, cz)))
    return parts


# ------------------------------------------------------------------ details & interior

def arch_trims(lod):
    out = []
    seg = 20 if lod == 0 else 10
    for az in AXLES:
        for sx in (-1, 1):
            prof = [(WHEEL_R + 0.065, -0.035), (WHEEL_R + 0.11, -0.02), (WHEEL_R + 0.11, 0.02), (WHEEL_R + 0.065, 0.035)]
            r = L.lathe("arch_trim", prof, seg * 2, axis="x")
            bm = bmesh.new(); bm.from_mesh(r.data)
            bmesh.ops.delete(bm, geom=[v for v in bm.verts if v.co.z < -0.05], context='VERTS')
            bm.to_mesh(r.data); bm.free()
            L.transform(r, Matrix.Translation(U(sx * 0.868, WHEEL_Y, az)))
            out.append(L.paint(r, "car_trim"))
    return out


def details(lod):
    out = []
    # tail-light clusters on the D-pillars + amber hazard segments, reverse lamp, red reflectors
    for s in (-1, 1):
        out.append(L.set_target(L.box("tail", (s * 0.795, 0.82, 0.058), (0.15, 0.24, 0.04), rot=(-9, 0, 0)), "tail"))
        out.append(L.set_target(L.box("tail_wrap", (s * 0.868, 0.82, 0.13), (0.03, 0.22, 0.12)), "tail"))
        out.append(L.set_target(L.box("haz_r", (s * 0.795, 0.665, 0.042), (0.15, 0.06, 0.04)), "hazard"))
        out.append(L.set_target(L.box("refl", (s * 0.62, 0.36, -0.006), (0.16, 0.03, 0.02)), "tail"))
        # headlights, front indicators, side repeaters
        out.append(L.paint(L.box("head", (s * 0.53, 0.67, 4.385), (0.38, 0.12, 0.07), rot=(20, s * -10, 0), bevel=0.02 if lod == 0 else 0, seg=2), "car_headlamp"))
        out.append(L.set_target(L.box("haz_f", (s * 0.745, 0.665, 4.30), (0.09, 0.07, 0.09), rot=(20, s * -30, 0)), "hazard"))
        out.append(L.set_target(L.box("haz_s", (s * 0.884, 0.80, 3.12), (0.02, 0.025, 0.07)), "hazard"))
        # mirrors
        out.append(L.paint(L.box("mirror", (s * 0.99, 1.04, 3.22), (0.13, 0.11, 0.17), bevel=0.03 if lod == 0 else 0, seg=2), "car_paint"))
        out.append(L.paint(L.box("mirror_arm", (s * 0.91, 1.0, 3.26), (0.08, 0.04, 0.08)), "car_black"))
        out.append(L.paint(L.box("mirror_glass", (s * 0.99, 1.04, 3.13), (0.11, 0.09, 0.01)), "car_black"))
        if lod < 2:
            # door handles + shut lines
            for z in (1.55, 2.62):
                out.append(L.paint(L.box("dhandle", (s * 0.887, 0.90, z), (0.02, 0.03, 0.15), bevel=0.008 if lod == 0 else 0), "car_chrome"))
            # roof rails with feet
            out.append(L.paint(L.box("rail", (s * 0.58, 1.515, 1.45), (0.04, 0.035, 1.8), bevel=0.01 if lod == 0 else 0), "car_chrome"))
            for z in (0.62, 1.45, 2.28):
                out.append(L.paint(L.box("rail_foot", (s * 0.58, 1.48, z), (0.05, 0.05, 0.08)), "car_black"))
        if lod == 0:
            for z, ylo in ((1.05, 0.64), (2.03, 0.32), (3.10, 0.40)):
                out.append(L.paint(L.box("shut", (s * 0.884, (ylo + 0.965) / 2, z), (0.006, 0.965 - ylo, 0.008)), "car_black"))
            out.append(L.paint(L.box("sill_line", (s * 0.884, 0.33, 2.2), (0.006, 0.006, 1.9)), "car_black"))
    # grille, badge, plate back, lip, exhaust, antenna, wipers, fuel flap
    out.append(L.paint(L.box("grille", (0, 0.46, 4.425), (0.86, 0.17, 0.04), bevel=0.02 if lod == 0 else 0), "car_grille"))
    out.append(L.paint(L.box("grille_bar", (0, 0.60, 4.41), (0.70, 0.05, 0.03)), "car_chrome"))
    out.append(L.paint(L.box("lip", (0, 0.505, 0.075), (1.50, 0.02, 0.13)), "car_lip"))
    out.append(L.paint(L.box("plate_back", (0, 0.335, -0.006), (0.55, 0.13, 0.012)), "car_black"))
    if lod < 2:
        out.append(L.paint(L.cyl("exhaust", (-0.5, 0.22, 0.02), 0.035, 0.2, axis="z", seg=10), "car_chrome"))
        out.append(L.paint(L.box("antenna", (0, 1.49, 0.6), (0.05, 0.06, 0.18), rot=(-10, 0, 0), bevel=0.02 if lod == 0 else 0), "car_black"))
        out.append(L.paint(L.cyl("badge_f", (0, 0.62, 4.435), 0.05, 0.012, axis="z", seg=12), "car_chrome"))
    if lod == 0:
        for s, x in ((-1, -0.32), (1, 0.30)):
            out.append(L.paint(L.box("wiper", (x, 0.99, 3.46), (0.55, 0.012, 0.015), rot=(0, s * 4, 0)), "car_black"))
        out.append(L.paint(L.cyl("fuel", (0.884, 0.83, 0.62), 0.07, 0.006, axis="x", seg=12), "car_paint"))
    return out


def interior(lod):
    out = []
    seat = "car_int_dark"
    b = 0.03 if lod == 0 else 0
    out.append(L.paint(L.box("rear_back", (0, 0.70, 1.04), (1.44, 0.54, 0.12), rot=(-10, 0, 0), bevel=b, seg=2), seat))
    out.append(L.paint(L.box("rear_cushion", (0, 0.46, 1.36), (1.44, 0.16, 0.48), bevel=b, seg=2), seat))
    if lod == 0:
        for x in (-0.46, 0.0, 0.46):
            out.append(L.paint(L.box("rear_head", (x, 1.04, 1.0), (0.22, 0.13, 0.08), rot=(-10, 0, 0), bevel=0.025, seg=2), seat))
        out.append(L.paint(L.box("seat_split", (0.16, 0.72, 0.975), (0.008, 0.48, 0.01), rot=(-10, 0, 0)), "car_black"))
    if lod < 2:
        for x in (-0.37, 0.37):
            out.append(L.paint(L.box("f_cush", (x, 0.50, 2.22), (0.48, 0.14, 0.50), bevel=b, seg=2), seat))
            out.append(L.paint(L.box("f_back", (x, 0.86, 1.92), (0.48, 0.62, 0.12), rot=(-12, 0, 0), bevel=b, seg=2), seat))
            out.append(L.paint(L.box("f_head", (x, 1.25, 1.84), (0.26, 0.16, 0.09), rot=(-12, 0, 0), bevel=0.03 if lod == 0 else 0, seg=2), seat))
        out.append(L.paint(L.box("console", (0, 0.44, 2.5), (0.2, 0.22, 0.75)), "car_dash"))
        out.append(L.paint(L.box("dash", (0, 0.84, 3.24), (1.46, 0.24, 0.42), rot=(-8, 0, 0), bevel=b, seg=2), "car_dash"))
        out.append(L.paint(L.box("dash_top", (0, 0.97, 3.12), (1.40, 0.04, 0.30), rot=(-14, 0, 0)), "car_int_light"))
    for sx in (-1, 1):   # wheel housings intruding into the boot
        h = L.cyl("housing", (sx * 0.70, WHEEL_Y, AXLES[0]), WHEEL_R + 0.06, 0.15, axis="x", seg=20 if lod == 0 else 10)
        bm = bmesh.new(); bm.from_mesh(h.data)
        bmesh.ops.bisect_plane(bm, geom=bm.verts[:] + bm.edges[:] + bm.faces[:], plane_co=U(0, 0.43, 0), plane_no=U(0, 1, 0), clear_inner=True)
        bm.to_mesh(h.data); bm.free()
        out.append(L.paint(h, "car_int_light"))
    if lod == 0:
        out.append(L.paint(L.box("binnacle", (-0.37, 1.0, 3.10), (0.34, 0.08, 0.14), bevel=0.02, seg=2), "car_dash"))
        sw = L.lathe("wheel_rim", [(0.17 + 0.022 * math.cos(a), 0.022 * math.sin(a)) for a in [k / 6 * math.tau for k in range(7)]], 18, axis="z")
        L.paint(sw, "car_black")
        L.transform(sw, Matrix.Rotation(math.radians(-25), 4, 'X'))
        L.transform(sw, Matrix.Translation(U(-0.37, 0.93, 2.92)))
        out.append(sw)
        out.append(L.paint(L.box("wheel_hub", (-0.37, 0.93, 2.93), (0.12, 0.08, 0.05), rot=(-25, 0, 0)), "car_black"))
        out.append(L.paint(L.box("mirror_in", (0, 1.30, 2.76), (0.22, 0.06, 0.03)), "car_black"))
        out.append(L.paint(L.box("boot_mat", (0, 0.445, 0.58), (1.40, 0.008, 0.80)), "car_carpet"))
    return out


def bag():
    out = []
    body = L.box("bag", (0, 0, 0), (0.40, 0.25, 0.29), bevel=0.07, seg=3)
    L.paint(body, "car_bag")
    out.append(body)
    out.append(L.paint(L.box("strap", (0, 0.0, 0), (0.07, 0.256, 0.296)), "car_bag_strap"))
    out.append(L.paint(L.box("strap2", (0.13, 0.0, 0), (0.07, 0.256, 0.296)), "car_bag_strap"))
    out.append(L.paint(L.box("zip", (0, 0.126, 0), (0.34, 0.006, 0.012)), "car_bag_zip"))
    for x in (-0.06, 0.13):
        h = L.lathe("handle", [(0.075 + 0.012 * math.cos(a), 0.012 * math.sin(a)) for a in [k / 5 * math.tau for k in range(6)]], 10, axis="x")
        me = h.data
        # keep the upper half of the ring only
        bm = bmesh.new(); bm.from_mesh(me)
        bmesh.ops.delete(bm, geom=[v for v in bm.verts if v.co.z < -0.002], context='VERTS')
        bm.to_mesh(me); bm.free()
        L.transform(h, Matrix.Translation(U(x, 0.12, 0)))
        out.append(L.paint(h, "car_bag_strap"))
    return L.join(out, "CarBag")


def spare_props():
    out = []
    t = L.lathe("spare", [(0.2, -0.1), (0.3, -0.1), (0.31, -0.05), (0.31, 0.05), (0.3, 0.1), (0.2, 0.1)], 24, axis="y")
    L.paint_faces(t, lambda c, n: "car_tyre" if abs(n.z) < 0.6 else "car_tyre_side")
    L.transform(t, Matrix.Translation(U(-1.30, 0.105, 2.70)))
    out.append(t)
    out.append(L.paint(L.cyl("spare_rim", (-1.30, 0.2, 2.70), 0.2, 0.02, axis="y", seg=24), "car_rim"))
    out.append(L.paint(L.cyl("spare_hub", (-1.30, 0.215, 2.70), 0.06, 0.02, axis="y", seg=10), "car_chrome"))
    out.append(bar("brace", U(-1.02, 0.015, 3.20), U(-1.37, 0.015, 3.45), 0.012, "car_chrome"))
    out.append(bar("brace2", U(-1.37, 0.015, 3.35), U(-1.37, 0.015, 3.55), 0.012, "car_chrome"))
    for k in range(4):   # wheel nuts in a little pile
        out.append(L.paint(L.cyl("nut", (-1.0 + k * 0.035, 0.01, 3.05 + (k % 2) * 0.03), 0.012, 0.02, axis="y", seg=6), "car_chrome"))
    return L.join(out, "CarSpare")


def plate():
    p = L.box("plate", (0, 0.335, -0.014), (0.52, 0.11, 0.004))
    L.paint_decal(p, "plate", axes=(0, 2), flip_s=False)
    return p


def build_lod(lod):
    parts = shell_parts(lod) + build_hatch(lod) + details(lod) + interior(lod) + (arch_trims(lod) if lod < 2 else [])
    for i, (az) in enumerate(AXLES):
        for s in (-1, 1):
            parts += wheel("w%d%d" % (i, s), s * WHEEL_X, WHEEL_Y, az, s, lod, flat=(i == 1 and s == -1))
    groups = L.merge_targets(parts, "Car")
    out = []
    for t, o in groups.items():
        name = {"palette": "CarBody", "glass": "CarGlass", "tail": "CarTail", "hazard": "CarHazard"}.get(t, "Car" + t.capitalize())
        o.name = o.data.name = "%s_LOD%d" % (name, lod)
        L.shade(o, 40 if t in ("palette", "glass") else None)
        out.append(o)
    return out


def main():
    out_path = sys.argv[sys.argv.index("--") + 1]
    L.reset()
    objs = []
    for lod in (0, 1, 2):
        objs += build_lod(lod)
    pl = plate(); pl.name = pl.data.name = "CarPlate_LOD0"; objs.append(pl)
    bg = bag(); L.shade(bg, 50); objs.append(bg)
    sp = spare_props(); L.shade(sp, 40); objs.append(sp)
    for o in objs:
        print("OBJ", o.name, L.tris(o))
    L.export_fbx(objs, out_path)


if __name__ == "__main__":
    main()
