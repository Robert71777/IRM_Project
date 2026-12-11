"""Rigid support items: Branch, Plank, rolled Magazine.

Each builder returns an unfinalized item_lib.Item authored in Unity
item-local coordinates (see item_lib).  Envelopes match the C# procedural
meshes / colliders:
  Item_Branch   length along Z, z in [-0.25, 0.25], r ~0.025  (capsule r 0.026, h 0.5)
  Item_Plank    box 0.085 x 0.022 x 0.5 centred                (box 0.085 x 0.022 x 0.5)
  Item_Magazine length along Z, z in [-0.17, 0.17], r 0.029    (capsule r 0.029, h 0.34)
"""

import math
import random

from mathutils import Vector

from item_lib import (Item, part_sweep, part_lathe, part_rounded_box, part_slab, circle_pts,
                      profile_ellipse, profile_rrect, xf, lerp, n3, smoothstep)

PALETTE_BRANCH = [("Bark", "#8B5530", 0.2), ("BarkDark", "#5E3519", 0.2),
                  ("CutWood", "#F6D7A0", 0.15), ("Leaf", "#5FD35A", 0.2),
                  # twig stubs get their own (last) slot so the wrap code can hide them with the leaves
                  ("Twig", "#5E3519", 0.2)]
PALETTE_PLANK = [("PlankWood", "#E0AE6E", 0.2), ("PlankGrain", "#AE7740", 0.2), ("Metal", "#E3E6EE", 0.7)]
PALETTE_MAGAZINE = [("MagCover", "#E83F6F", 0.45), ("MagCoverAlt", "#FFD23F", 0.45), ("MagPaper", "#F3F0E8", 0.1),
                    ("MagPaperDark", "#BDB8AE", 0.1), ("MagBand", "#24262B", 0.3)]


# ------------------------------------------------------------------ branch

def _branch_axis(z):
    return Vector((0.004 * math.sin(z * 9.0 + 0.3), 0.003 * math.sin(z * 13.0 + 1.0), z))


def _branch_radius(z):
    t = (z + 0.25) / 0.5
    r = lerp(0.0245, 0.0192, t)
    r *= 1.0 + 0.07 * math.exp(-((z - 0.06) / 0.018) ** 2) + 0.06 * math.exp(-((z + 0.12) / 0.016) ** 2)
    return r


def _twig(item, base, mid, tip, r0, r1, sides=5, seed=0):
    path = [Vector(base), Vector(base).lerp(Vector(mid), 0.5), Vector(mid),
            Vector(mid).lerp(Vector(tip), 0.55), Vector(tip)]
    radii = [r0, lerp(r0, r1, 0.3), lerp(r0, r1, 0.55), lerp(r0, r1, 0.8), r1]
    # every twig face (sides and cut end) lives in the "Twig" slot
    bm = part_sweep(path, profile_ellipse(1.0, 1.0, sides, 0.3 + seed), mat=item.m("Twig"),
                    scales=radii, cap=True)
    item.add(bm)


def _leaf(item, stem, direction, length, width, droop=0.004, roll=0.0):
    d = Vector(direction).normalized()
    side = d.cross(Vector((0.0, 1.0, 0.0)))
    if side.length < 1e-6:
        side = Vector((1.0, 0.0, 0.0))
    side.normalize()
    up = side.cross(d).normalized()
    if up.y < 0:
        up = -up
    n = 6
    path, scales = [], []
    for k in range(n):
        t = k / (n - 1)
        p = Vector(stem) + d * (length * t) + up * (droop * math.sin(t * math.pi) * 0.6 - droop * t * t)
        path.append(p)
        w = max(0.06, math.sin(math.pi * min(1.0, t * 1.05 + 0.02)) ** 0.8) * width * 0.5
        scales.append((w, 0.0011))
    # profile: u = across leaf (side), v = thickness, with a folded midrib (V-shape)
    prof = [(1.0, 0.6), (0.0, -0.2), (-1.0, 0.6), (0.0, 1.0)]
    bm = part_sweep(path, prof, mat=item.m("Leaf"), scales=scales, side=side + up * roll, cap=True)
    item.add(bm, sharp=30.0)


def _knot(item, z, angle, r=0.0075):
    """Raised bark knot with a dark heart, placed on the trunk surface."""
    c = _branch_axis(z)
    rad = _branch_radius(z)
    nrm = Vector((math.cos(angle), math.sin(angle), 0.0))
    prof = [(0.0, 0.0032), (r * 0.45, 0.0034), (r * 0.75, 0.0024), (r, 0.0), (r * 1.05, -0.004)]
    bm = part_lathe(prof, 7, mat_fn=lambda k, j: item.m("BarkDark") if j == 0 else item.m("Bark"))
    # lathe axis +Y -> surface normal
    rot = Vector((0.0, 1.0, 0.0)).rotation_difference(nrm).to_matrix().to_4x4()
    from mathutils import Matrix
    m = Matrix.Translation(c + nrm * (rad * 0.93)) @ rot @ Matrix.Diagonal((1.0, 1.0, 1.4, 1.0))
    item.add(bm, matrix=m)


def build_branch():
    item = Item("Item_Branch", PALETTE_BRANCH, shading='flat')
    rnd = random.Random(11)
    zs = [-0.25 + 0.5 * k / 11 for k in range(12)]
    path = [_branch_axis(z) for z in zs]
    sides = 9
    jit = [[1.0 + (rnd.random() * 2 - 1) * 0.07 for _ in range(sides)] for _ in zs]
    dark = [[rnd.random() < 0.26 for _ in range(sides)] for _ in zs]
    # bark "strips": a couple of columns that are mostly dark
    for i in range(len(zs)):
        for j in (2, 6):
            if rnd.random() < 0.7:
                dark[i][j] = True
    radii = [_branch_radius(z) for z in zs]
    prof = profile_ellipse(1.0, 1.0, sides, 0.2)
    trunk = part_sweep(path, prof, scales=radii, cap=True, twist=0.09,
                       cap_mats=(item.m("Bark"), item.m("Bark")),
                       radius_fn=lambda i, j: jit[i][j],
                       mat_fn=lambda i, j: item.m("BarkDark") if dark[i][j] else item.m("Bark"))
    item.add(trunk)
    # cut ends: bark rim + slightly recessed fresh-cut face (CutWood) + dark pith
    for e, z in ((0, zs[0]), (1, zs[-1])):
        c = path[0] if e == 0 else path[-1]
        r = radii[0] if e == 0 else radii[-1]
        out = -1.0 if e == 0 else 1.0
        # sits on the trunk's own (bark) end cap, leaving a bark rim around the fresh cut
        prof_cap = [(r * 0.84, -0.0003), (r * 0.76, 0.0009), (r * 0.2, 0.0006), (0.0, 0.0006)]
        cap = part_lathe(prof_cap, sides, angle0=0.2,
                         mat_fn=lambda k, j: item.m("BarkDark") if j == 2 else item.m("CutWood"))
        # lathe +Y -> +Z for the far end, -Z for the near end (outward along the branch)
        rot = (90.0 if e == 1 else -90.0, 0.0, 0.0)
        item.add(cap, matrix=xf((c.x, c.y, c.z), rot))
    # twigs: a leafy side shoot, a cut stub, and a small broken stub (each <= 2 cm past the bark)
    _twig(item, (0.004, 0.006, 0.050), (0.012, 0.020, 0.058), (0.022, 0.034, 0.066), 0.0085, 0.0040, seed=1)
    _twig(item, (-0.004, 0.008, -0.125), (-0.014, 0.022, -0.120), (-0.022, 0.033, -0.116), 0.0085, 0.0064, seed=2)
    _twig(item, (-0.006, -0.004, 0.170), (-0.022, -0.002, 0.180), (-0.034, -0.001, 0.186), 0.0062, 0.0044, seed=3)
    stem = Vector((0.022, 0.034, 0.066))
    _leaf(item, stem, (0.65, 0.18, 0.55), 0.050, 0.024, roll=0.25)
    _leaf(item, stem, (-0.45, 0.12, 0.75), 0.044, 0.021, roll=-0.2)
    _leaf(item, stem + Vector((0.0, 0.002, 0.0)), (0.15, 0.55, 0.20), 0.032, 0.016, roll=0.0)
    # knots
    _knot(item, -0.02, math.radians(80))
    _knot(item, 0.17, math.radians(150), 0.006)
    _knot(item, -0.19, math.radians(30), 0.0055)
    return item


# ------------------------------------------------------------------ plank

PLANK_W, PLANK_T, PLANK_L = 0.085, 0.022, 0.5


def build_plank():
    item = Item("Item_Plank", PALETTE_PLANK, shading='weighted', sharp_angle=30.0)
    hw, ht, hl = PLANK_W / 2, PLANK_T / 2, PLANK_L / 2

    def face_off(x, z, face):
        # gentle plank-face facets (so light catches the grain) + slight cupping on top
        f = 0.00045 * n3(x * 30.0, 0.0, z * 6.0 + (0.0 if face > 0 else 7.0))
        return face * f - (0.0004 * (x / hw) ** 2 if face > 0 else 0.0)

    def top_y(x, z, face=1):
        return face * ht + face_off(x, z, face)

    def warp(p):
        if abs(p.y) > ht * 0.6:
            face = 1 if p.y > 0 else -1
            return Vector((p.x, p.y + face_off(p.x, p.z, face), p.z))
        return p

    body = part_rounded_box((PLANK_W, PLANK_T, PLANK_L), 0.0032, segs=2, div=(4, 1, 10),
                            mat=item.m("PlankWood"), deform=warp)

    # darker end grain on the sawn ends
    def endgrain(c, nrm, old):
        return item.m("PlankGrain") if abs(nrm.z) > 0.9 else old
    from item_lib import assign_by_face
    assign_by_face(body, endgrain)
    item.add(body)

    # grain lines: thin raised strips that meander around a knot
    rnd = random.Random(5)
    knot = Vector((0.012, 0.0, 0.08))
    for face in (1, -1):
        count = 5 if face > 0 else 4
        for g in range(count):
            x0 = -0.030 + g * (0.060 / (count - 1)) + (rnd.random() - 0.5) * 0.004
            ln = 0.22 + rnd.random() * 0.2
            z0 = (rnd.random() - 0.5) * (0.46 - ln)
            n = 9
            path = []
            for k in range(n):
                z = z0 - ln / 2 + ln * k / (n - 1)
                x = x0 + 0.0025 * math.sin(z * 18.0 + g * 1.7)
                if face > 0:
                    dz, dx = z - knot.z, x - knot.x
                    d = math.hypot(dx, dz * 0.55)
                    if d < 0.03:
                        x += math.copysign((0.03 - d) * 0.6, dx if abs(dx) > 1e-4 else 1.0)
                x = max(-hw + 0.006, min(hw - 0.006, x))
                path.append(Vector((x, top_y(x, z, face) + face * 0.0002, z)))
            w = [lerp(0.25, 1.0, smoothstep(0.0, 0.25, k / (n - 1)) * smoothstep(1.0, 0.75, k / (n - 1))) for k in range(n)]
            prof = [(0.0011, 0.0), (0.0, 0.0005), (-0.0011, 0.0), (0.0, -0.0005)]
            bm = part_sweep(path, prof, mat=item.m("PlankGrain"), scales=[(wi, 1.0) for wi in w],
                            side=(1.0, 0.0, 0.0), cap=True)
            item.add(bm, sharp=60.0)
    # knot: elliptic rings on the top face
    for (rx, rz, h, mname) in ((0.0085, 0.0145, 0.00025, "PlankGrain"), (0.0055, 0.0095, 0.0004, "PlankWood"),
                                (0.0032, 0.0055, 0.0006, "PlankGrain")):
        pts = circle_pts(rx, 12, knot.x, knot.z, rz)
        base = max(top_y(x, z) for (x, z) in pts)
        item.add(part_slab(pts, base - 0.0006, h + 0.0006, mat=item.m(mname)), sharp=60.0)
    # nails near one end (Metal), slightly domed heads
    for s in (-1, 1):
        prof = [(0.0, 0.0011), (0.0024, 0.0010), (0.0036, 0.0005), (0.0040, 0.0), (0.0039, -0.0008)]
        bm = part_lathe(prof, 8, mat=item.m("Metal"))
        item.add(bm, matrix=xf((s * 0.022, top_y(s * 0.022, 0.226), 0.226)), sharp=60.0)
    return item


# ------------------------------------------------------------------ magazine

MAG_R, MAG_L = 0.029, 0.34


def build_magazine():
    item = Item("Item_Magazine", PALETTE_MAGAZINE, shading='weighted', sharp_angle=35.0)
    hl = MAG_L / 2
    # Outer cover: one spiral turn (r grows ~6 %) so the cover's free edge forms
    # a visible step along the roll.  Profile in (u, v) around the Z axis.
    n = 20
    prof = []
    for k in range(n + 1):
        a = 2 * math.pi * k / n
        r = MAG_R * lerp(0.94, 1.0, k / n)
        prof.append((math.cos(a) * r, math.sin(a) * r))
    # step back to the start radius (cover edge thickness)
    prof.append((math.cos(0.0) * MAG_R * 0.94 + 0.0002, -0.0004))
    zs = [-hl, -0.152, -0.104, -0.076, -0.03, 0.0, 0.04, 0.076, 0.104, 0.152, hl]
    path = [Vector((0.0, 0.0, z)) for z in zs]
    # rings: slightly pinched at the band positions (+-0.09 region) and flared at the ends
    sc = []
    for z in zs:
        k = 1.0 - 0.035 * math.exp(-((abs(z) - 0.09) / 0.02) ** 2) + 0.012 * smoothstep(0.15, hl, abs(z))
        sc.append(k)

    def cover_mat(i, j):
        zc = (zs[i] + zs[i + 1]) / 2
        if j >= n:
            return item.m("MagPaperDark")          # cover edge step
        a = 360.0 * (j + 0.5) / n
        if -0.152 < zc < -0.104:
            return item.m("MagCoverAlt")            # title band near one end
        if 0.0 < zc < 0.076 and 200 < a < 300:
            return item.m("MagCoverAlt")            # cover graphic block
        return item.m("MagCover")
    body = part_sweep(path, prof, scales=sc, side=(1.0, 0.0, 0.0), cap=False, mat_fn=cover_mat)
    item.add(body, sharp=35.0)

    # ends: the rolled pages telescope slightly into the roll; each ring follows
    # the cover spiral so the end closes the tube exactly (no gap at the seam).
    import bmesh
    for e in (-1, 1):
        k_end = sc[-1] if e > 0 else sc[0]
        rings_f = [(1.0, 0.0), (0.96, -0.0008), (0.74, -0.0036), (0.68, -0.0052), (0.42, -0.0088), (0.36, -0.0104)]
        bme = bmesh.new()
        rings = []
        for (f, d) in rings_f:
            rings.append([bme.verts.new((u * f * k_end, v * f * k_end, e * (hl + d))) for (u, v) in prof])
        pole = bme.verts.new((0.0, 0.0, e * (hl - 0.017)))
        m_ = len(prof)
        for r in range(len(rings) - 1):
            mi = item.m("MagPaperDark") if (r > 0 and r % 2 == 0) else item.m("MagPaper")
            for j in range(m_):
                j1 = (j + 1) % m_
                f_ = bme.faces.new((rings[r][j], rings[r][j1], rings[r + 1][j1], rings[r + 1][j]))
                f_.material_index = mi
        for j in range(m_):
            f_ = bme.faces.new((rings[-1][j], rings[-1][(j + 1) % m_], pole))
            f_.material_index = item.m("MagBand")   # dark hole in the middle of the roll
        item.add(bme, sharp=25.0)

    # rubber bands
    for z in (-0.09, 0.09):
        k = 1.0 - 0.035
        ring = []
        for a in range(20):
            t = (a + 0.5) / 20
            rr = MAG_R * k * lerp(0.94, 1.0, t) + 0.0012
            ring.append(Vector((math.cos(2 * math.pi * t) * rr, math.sin(2 * math.pi * t) * rr, z)))
        bm = part_sweep(ring, [(-0.0032, -0.0009), (0.0032, -0.0009), (0.0032, 0.0011), (-0.0032, 0.0011)], mat=item.m("MagBand"),
                        side=(0.0, 0.0, 1.0), closed_path=True)
        item.add(bm, sharp=50.0)

    # cover text blocks (title + cover lines) as thin raised plates following the roll
    def plate(z0, z1, a0, a1, mname, lift=0.0006, h=0.0005):
        segs = max(2, int(abs(a1 - a0) / 18))
        pts = []
        for k in range(segs + 1):
            a = math.radians(lerp(a0, a1, k / segs))
            pts.append(a)
        outer, inner = [], []
        bmp = None
        import bmesh
        bmp = bmesh.new()
        rows = []
        for z in (z0, z1):
            zr = 1.0 - 0.035 * math.exp(-((abs(z) - 0.09) / 0.02) ** 2)
            r = MAG_R * zr * lerp(0.94, 1.0, 0.0)
            row_o, row_i = [], []
            for a in pts:
                rr = MAG_R * zr * lerp(0.94, 1.0, (a % (2 * math.pi)) / (2 * math.pi))
                row_o.append(bmp.verts.new((math.cos(a) * (rr + lift + h), math.sin(a) * (rr + lift + h), z)))
                row_i.append(bmp.verts.new((math.cos(a) * (rr - 0.0003), math.sin(a) * (rr - 0.0003), z)))
            rows.append((row_o, row_i))
        (o0, i0), (o1, i1) = rows
        for k in range(segs):
            bmp.faces.new((o0[k], o0[k + 1], o1[k + 1], o1[k]))
            bmp.faces.new((i0[k], i1[k], i1[k + 1], i0[k + 1]))
            bmp.faces.new((o0[k], i0[k], i0[k + 1], o0[k + 1]))
            bmp.faces.new((o1[k], o1[k + 1], i1[k + 1], i1[k]))
        bmp.faces.new((o0[0], o1[0], i1[0], i0[0]))
        bmp.faces.new((o0[-1], i0[-1], i1[-1], o1[-1]))
        for f in bmp.faces:
            f.material_index = item.m(mname)
        item.add(bmp, sharp=50.0)

    plate(-0.145, -0.112, 60, 150, "MagCover")       # title letters on the yellow band
    plate(-0.06, -0.02, 70, 140, "MagCoverAlt")      # headline
    plate(-0.014, -0.004, 70, 125, "MagPaper")       # sub-headline
    plate(0.006, 0.014, 70, 110, "MagPaper")
    plate(0.012, 0.064, 215, 285, "MagPaper")        # photo block inside the graphic
    return item
