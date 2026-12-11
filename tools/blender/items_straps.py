"""Strap items in their loose state: Scarf, Belt, Tow strap, Shoelace.

All straps run along local X (as in the C# builder).  Envelopes:
  Item_Scarf     x +-0.275, y -0.02..0.0, z +-0.05      (box 0.55 x 0.04 x 0.10)
  Item_Belt      x +-0.225, y -0.017..-0.005, z +-0.03  (box 0.45 x 0.03 x 0.06, centre y -0.002)
  Item_TowStrap  x -0.285..0.275, y +-0.008, z +-0.03   (box 0.56 x 0.016 x 0.06)
  Item_Shoelace  x +-0.275, y +-0.006, z +-0.03         (box 0.56 x 0.012 x 0.06)
"""

import math

from mathutils import Vector

from item_lib import (Item, part_sweep, part_lathe, part_rounded_box, profile_ellipse, profile_rrect, xf, lerp,
                      smoothstep, n3)

PALETTE_SCARF = [("ScarfPurple", "#B23BDA", 0.2), ("ScarfCream", "#FFF4E0", 0.2), ("ScarfPink", "#FF6FAE", 0.2)]
PALETTE_BELT = [("Leather", "#7A4320", 0.2), ("LeatherDark", "#3E2210", 0.2), ("Stitch", "#F2C98A", 0.2),
                ("Metal", "#E3E6EE", 0.7)]
PALETTE_TOWSTRAP = [("TowStrap", "#FF7B00", 0.2), ("TowStitch", "#B84F00", 0.2), ("Metal", "#E3E6EE", 0.7)]
PALETTE_SHOELACE = [("Lace", "#E4483B", 0.15), ("LaceTip", "#24262B", 0.5)]


def _quad_prof(hw, ht):
    return [(-hw, -ht), (hw, -ht), (hw, ht), (-hw, ht)]


# ------------------------------------------------------------------ scarf

def build_scarf():
    item = Item("Item_Scarf", PALETTE_SCARF, shading='weighted', sharp_angle=60.0)
    P, C, K = item.m("ScarfPurple"), item.m("ScarfCream"), item.m("ScarfPink")
    half = 0.25
    ends = [0.0, 0.012, 0.026, 0.038, 0.05, 0.062, 0.075, 0.1]
    xs = sorted(set([round(-half + d, 5) for d in ends] + [round(half - d, 5) for d in ends] +
                    [round(-0.15 + k * 0.0375, 5) for k in range(9)]))

    def centre(x):
        return Vector((x, -0.0105 + 0.0026 * math.sin(x * 14.0), 0.006 * math.sin(x * 6.0 + 0.5)))
    path = [centre(x) for x in xs]
    scl = [(1.0 + 0.035 * math.sin(x * 23.0), 1.0) for x in xs]
    # knit ribs on the top face: u across the width (local Z), v up
    hw, ht = 0.045, 0.0046
    top = [(-0.043 + k * (0.086 / 8), ht + (0.0011 if k % 2 else 0.0)) for k in range(9)]
    prof = list(reversed(top)) + [(-hw, ht - 0.002), (-hw, -ht + 0.002), (-0.03, -ht), (0.0, -ht), (0.03, -ht),
                                  (hw, -ht + 0.002), (hw, ht - 0.002)]

    def band(d):
        if d < 0.012:
            return P
        if d < 0.026:
            return C
        if d < 0.038:
            return K
        if d < 0.05:
            return C
        if d < 0.062:
            return P
        if d < 0.075:
            return K
        return P

    def mat_fn(i, j):
        xm = (xs[i] + xs[i + 1]) / 2
        return band(half - abs(xm))
    item.add(part_sweep(path, prof, scales=scl, side=(0.0, 0.0, -1.0), cap=True, mat_fn=mat_fn,
                        cap_mats=(P, P)), sharp=60.0)

    # fringe: little yarn tassels at both ends, splayed and drooping
    cols = [C, K, P, C, K, P, C]
    for e in (-1, 1):
        c0 = centre(e * half)
        for k in range(7):
            z = c0.z - 0.036 + k * 0.012
            ln = 0.021 + ((k * 7 + (e + 1) * 3) % 5) * 0.0016
            spl = (k - 3) * 0.0022
            p0 = Vector((e * (half - 0.004), c0.y - 0.0005, z))
            p1 = Vector((e * (half + ln * 0.5), c0.y - 0.0015, z + spl * 0.5))
            p2 = Vector((e * (half + ln), c0.y - 0.0045, z + spl))
            item.add(part_sweep([p0, p1, p2], profile_ellipse(0.0029, 0.0022, 4, math.pi / 4), mat=cols[k],
                                scales=[1.0, 0.9, 0.62], side=(0.0, 0.0, 1.0)), sharp=70.0)
    return item


# ------------------------------------------------------------------ belt

def _belt_z(x):
    return 0.007 * math.sin(2 * math.pi * (x + 0.225) / 0.45)


def _belt_y(x):
    return -0.014 + 0.0012 * math.sin(x * 11.0)


def build_belt():
    item = Item("Item_Belt", PALETTE_BELT, shading='weighted', sharp_angle=45.0)
    L, LD, ST, M = item.m("Leather"), item.m("LeatherDark"), item.m("Stitch"), item.m("Metal")
    W, T = 0.035, 0.006
    tip = [(-0.225, 0.14), (-0.2238, 0.42), (-0.2205, 0.7), (-0.2148, 0.92), (-0.2075, 1.0)]
    xs = [p[0] for p in tip] + [-0.19 + k * (0.382 / 13) for k in range(14)]
    ws = [p[1] for p in tip] + [1.0] * 14
    path = [Vector((x, _belt_y(x), _belt_z(x))) for x in xs]
    prof = profile_rrect([-0.0158, 0.0, 0.0158], W / 2, T / 2, 0.0017)

    def mat_fn(i, j):
        u0, u1 = prof[j][0], prof[(j + 1) % len(prof)][0]
        return LD if abs((u0 + u1) / 2) > 0.0162 else L
    item.add(part_sweep(path, prof, scales=[(w, 1.0) for w in ws], side=(0.0, 0.0, -1.0), cap=True,
                        cap_mats=(LD, LD), mat_fn=mat_fn), sharp=45.0)

    def frame(x):
        dz = (_belt_z(x + 0.001) - _belt_z(x - 0.001)) / 0.002
        s = Vector((-dz, 0.0, 1.0)).normalized()
        return Vector((x, _belt_y(x), _belt_z(x))), s

    # edge stitching
    for u in (-0.0127, 0.0127):
        pts = []
        for k in range(12):
            x = lerp(-0.196, 0.15, k / 11)
            c, s = frame(x)
            pts.append(c + s * u + Vector((0.0, T / 2 + 0.0001, 0.0)))
        item.add(part_sweep(pts, _quad_prof(0.0009, 0.00045), mat=ST, side=(0.0, 0.0, 1.0)), sharp=70.0)
    # stitched tip outline
    pts = []
    for k in range(7):
        a = math.radians(lerp(-80, 80, k / 6))
        x = -0.2075 + 0.0 - math.cos(a) * 0.0128
        pts.append(Vector((x - 0.0, _belt_y(x) + T / 2 + 0.0001, _belt_z(x) + math.sin(a) * 0.0127)))
    pts = [Vector((-0.196, pts[0].y, pts[0].z))] + pts + [Vector((-0.196, pts[-1].y, pts[-1].z))]
    pts[0].z = frame(-0.196)[0].z - 0.0127
    pts[-1].z = frame(-0.196)[0].z + 0.0127
    item.add(part_sweep(pts, _quad_prof(0.0009, 0.00045), mat=ST, side=(0.0, 1.0, 0.0)), sharp=70.0)

    # holes
    for h in range(5):
        x = -0.172 + h * 0.022
        c, s = frame(x)
        prof_h = [(0.0, -0.0004), (0.0027, -0.0004), (0.0029, 0.0003), (0.0039, 0.0002), (0.0042, -0.0006)]
        bm = part_lathe(prof_h, 8, mat_fn=lambda k, j: LD if j <= 1 else L)
        item.add(bm, matrix=xf((c.x, c.y + T / 2, c.z)), sharp=50.0)

    # buckle: rounded-rect frame, prong, leather fold round the bar, keeper loop
    bx, by = 0.205, -0.0112
    bz = _belt_z(0.19)
    hx, hz, rc = 0.0172, 0.0255, 0.0065
    loop = []
    for (cx, cz, a0) in ((hx - rc, hz - rc, 0), (-hx + rc, hz - rc, 90), (-hx + rc, -hz + rc, 180), (hx - rc, -hz + rc, 270)):
        for k in range(3):
            a = math.radians(a0 + 45 * k)
            loop.append(Vector((bx + cx + math.cos(a) * rc, by, bz + cz + math.sin(a) * rc)))
    item.add(part_sweep(loop, profile_ellipse(0.0031, 0.0029, 6), mat=M, side=(0.0, 1.0, 0.0), closed_path=True),
             sharp=70.0)
    prong = [Vector((bx - hx + 0.001, by + 0.0016, bz)), Vector((bx, by + 0.0037, bz)),
             Vector((bx + hx + 0.0005, by + 0.0012, bz))]
    item.add(part_sweep(prong, profile_ellipse(0.0017, 0.0017, 6), mat=M, scales=[1.0, 1.0, 0.75]), sharp=70.0)
    item.add(part_rounded_box((0.013, 0.0105, W + 0.0008), 0.0042, segs=2, mat=L),
             matrix=xf((bx - hx - 0.0012, by - 0.0006, bz)))
    item.add(part_rounded_box((0.0085, 0.0098, W + 0.0045), 0.0026, segs=2, mat=LD),
             matrix=xf((0.164, _belt_y(0.164) + 0.0004, _belt_z(0.164))))
    return item


# ------------------------------------------------------------------ tow strap

def _tow_z(x):
    return 0.0095 * math.sin(x * 8.0)


def _tow_y(x):
    return -0.0042 + 0.0012 * math.sin(x * 19.0 + 0.6)


def build_towstrap():
    item = Item("Item_TowStrap", PALETTE_TOWSTRAP, shading='weighted', sharp_angle=50.0)
    TS, TD, M = item.m("TowStrap"), item.m("TowStitch"), item.m("Metal")
    W, T = 0.048, 0.0036
    xs = [-0.214 + k * (0.444 / 13) for k in range(14)]
    path = [Vector((x, _tow_y(x), _tow_z(x))) for x in xs]
    # woven webbing: shallow longitudinal ribs on top, darker woven edge stripes
    us = [-0.0225, -0.0185, -0.009, 0.0, 0.009, 0.0185, 0.0225]
    prof = profile_rrect(us, W / 2, T / 2, 0.0012, top_v=lambda k, u: 0.0004 if (k % 2 == 1 and abs(u) < 0.016) else 0.0)

    def mat_fn(i, j):
        u0, u1 = prof[j][0], prof[(j + 1) % len(prof)][0]
        um = abs(u0 + u1) / 2
        return TD if (um > 0.0185 and abs(u1 - u0) > 1e-6) else TS
    item.add(part_sweep(path, prof, side=(0.0, 0.0, -1.0), cap=True, cap_mats=(TS, TS), mat_fn=mat_fn), sharp=50.0)

    # sewn eye loop at +X (webbing folded narrow, lying flat) + box-X reinforcement stitching
    x0 = xs[-1]
    zc = _tow_z(x0)
    loop = [Vector((x0 - 0.012, _tow_y(x0), zc + 0.011)), Vector((x0 + 0.004, -0.0012, zc + 0.017)),
            Vector((x0 + 0.022, -0.0008, zc + 0.016)), Vector((x0 + 0.034, -0.0008, zc + 0.006)),
            Vector((x0 + 0.035, -0.0008, zc - 0.006)), Vector((x0 + 0.022, -0.0008, zc - 0.016)),
            Vector((x0 + 0.004, -0.0012, zc - 0.017)), Vector((x0 - 0.012, _tow_y(x0), zc - 0.011))]
    item.add(part_sweep(loop, profile_rrect([-0.0062, 0.0062], 0.0072, 0.0021, 0.0009), mat=TS, side=(0.0, 1.0, 0.0),
                        cap=True), sharp=60.0)
    sx0, sx1 = 0.168, 0.212
    for (a, b) in (((sx0, -0.014), (sx1, -0.014)), ((sx0, 0.014), (sx1, 0.014)), ((sx0, -0.014), (sx0, 0.014)),
                   ((sx1, -0.014), (sx1, 0.014)), ((sx0, -0.014), (sx1, 0.014)), ((sx0, 0.014), (sx1, -0.014))):
        pts = []
        for k in range(3):
            x = lerp(a[0], b[0], k / 2)
            u = lerp(a[1], b[1], k / 2)
            pts.append(Vector((x, _tow_y(x) + T / 2 + 0.0004, _tow_z(x) + u)))
        item.add(part_sweep(pts, _quad_prof(0.0008, 0.0004), mat=TD, side=(0.0, 1.0, 0.0)), sharp=70.0)

    # ratchet at -X: side plates, spool, lever with grip, cross bar
    rx = -0.228
    rz = _tow_z(-0.214)
    for s in (-1, 1):
        item.add(part_rounded_box((0.034, 0.0135, 0.0026), 0.0011, segs=2, mat=M),
                 matrix=xf((rx, -0.0012, rz + s * 0.0262)))
    spool = part_lathe([(0.0, -0.025), (0.0048, -0.025), (0.0052, -0.0235), (0.0052, 0.0235), (0.0048, 0.025), (0.0, 0.025)],
                       8, mat=M)
    item.add(spool, matrix=xf((rx + 0.007, -0.0018, rz), (90.0, 0.0, 0.0)), sharp=60.0)
    item.add(part_rounded_box((0.032, 0.0024, 0.03), 0.001, segs=2, mat=M),
             matrix=xf((rx + 0.02, 0.0042, rz), (0.0, 0.0, -7.0)))
    item.add(part_rounded_box((0.016, 0.0052, 0.034), 0.0022, segs=2, mat=TD),
             matrix=xf((rx + 0.034, 0.0052, rz), (0.0, 0.0, -7.0)))
    bar = part_lathe([(0.0, -0.027), (0.0028, -0.027), (0.0028, 0.027), (0.0, 0.027)], 6, mat=M)
    item.add(bar, matrix=xf((rx - 0.0135, -0.0015, rz), (90.0, 0.0, 0.0)), sharp=60.0)

    # J-hook with safety latch
    hz = rz
    hook = [Vector((rx - 0.012, -0.0015, hz)), Vector((rx - 0.027, -0.0015, hz)), Vector((rx - 0.042, -0.0015, hz + 0.004)),
            Vector((rx - 0.052, -0.0015, hz + 0.014)), Vector((rx - 0.05, -0.0015, hz + 0.025)),
            Vector((rx - 0.04, -0.0015, hz + 0.029)), Vector((rx - 0.031, -0.0015, hz + 0.024))]
    item.add(part_sweep(hook, profile_ellipse(0.0048, 0.0048, 8), mat=M,
                        scales=[1.1, 1.1, 1.05, 1.0, 0.95, 0.88, 0.72], cap=True), sharp=60.0)
    latch = [Vector((rx - 0.028, 0.0002, hz + 0.003)), Vector((rx - 0.031, 0.0004, hz + 0.0215))]
    item.add(part_sweep(latch, _quad_prof(0.0016, 0.0009), mat=M, side=(0.0, 1.0, 0.0)), sharp=70.0)
    return item


# ------------------------------------------------------------------ shoelace

def build_shoelace():
    item = Item("Item_Shoelace", PALETTE_SHOELACE, shading='weighted', sharp_angle=70.0)
    LC, LT = item.m("Lace"), item.m("LaceTip")
    half = 0.255
    zoff = -0.008
    pts = []
    # left run (wavy)
    for k in range(17):
        x = lerp(-half, -0.005, k / 16)
        pts.append(Vector((x, 0.0, zoff + 0.012 * math.sin(x * 17.0 + 0.4) * smoothstep(-0.005, -0.06, x) +
                           0.004 * math.sin(x * 5.0))))
    # loose coil: one loop of radius ~0.018 that crosses over itself
    r = 0.0175
    x0 = -0.005
    z0 = pts[-1].z
    for k in range(1, 15):
        a = 2 * math.pi * k / 14
        lift = 0.0042 * smoothstep(0.55, 1.0, k / 14)
        pts.append(Vector((x0 + r * math.sin(a) + 0.006 * k / 14, lift, z0 + r * (1.0 - math.cos(a)))))
    # right run, settling back onto the table after the crossing
    xs = pts[-1].x
    for k in range(1, 17):
        x = lerp(xs, half, k / 16)
        lift = 0.0042 * (1.0 - smoothstep(0.0, 0.25, k / 16))
        pts.append(Vector((x, lift, zoff + 0.011 * math.sin(x * 15.0 + 1.1) * smoothstep(xs, xs + 0.05, x) +
                           0.004 * math.sin(x * 5.0) + (z0 - zoff) * (1.0 - smoothstep(xs, xs + 0.05, x)))))
    item.add(part_sweep(pts, profile_ellipse(0.0021, 0.0042, 6), mat=LC, side=(0.0, 1.0, 0.0), cap=True,
                        twist=0.0), sharp=70.0)
    # aglets
    for e in (0, 1):
        end = pts[0] if e == 0 else pts[-1]
        prev = pts[1] if e == 0 else pts[-2]
        d = (end - prev).normalized()
        ag = [end - d * 0.002, end + d * 0.008, end + d * 0.016]
        item.add(part_sweep(ag, profile_ellipse(0.0029, 0.0039, 6), mat=LT, side=(0.0, 1.0, 0.0),
                            scales=[1.0, 0.92, 0.8], cap=True), sharp=60.0)
    return item
