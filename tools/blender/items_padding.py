"""Padding items in their loose / folded state: Jacket, T-shirt, Towel.

Envelopes (Unity item-local, metres) match the C# procedural meshes/colliders:
  Item_Jacket  x +-0.13, y -0.025..0.035, z +-0.12   (box 0.26 x 0.06 x 0.24, centre y 0.005)
               NOTE: the builder rotates the jacket "Model" 180 deg about Y.
  Item_TShirt  x +-0.115, y +-0.021, z +-0.12        (box 0.23 x 0.042 x 0.24)
  Item_Towel   x +-0.12, y +-0.026, z +-0.10         (box 0.24 x 0.052 x 0.20)
"""

import math

import bmesh
from mathutils import Vector

from item_lib import (Item, part_sweep, part_rounded_box, part_slab, part_lathe, circle_pts, profile_ellipse,
                      profile_rrect, assign_by_face, xf, lerp, n3)

PALETTE_JACKET = [("Jacket", "#FF5A36", 0.1), ("JacketDark", "#C23A1E", 0.1), ("JacketLining", "#FFE2B8", 0.1),
                  ("Zip", "#FFD23F", 0.6), ("JacketSleeve", "#FF7E57", 0.1)]
PALETTE_TSHIRT = [("Shirt", "#FFB703", 0.08), ("ShirtDark", "#E09600", 0.08), ("ShirtPrint", "#1D3557", 0.1)]
PALETTE_TOWEL = [("Towel", "#2EC4B6", 0.05), ("TowelStripe", "#FFFFFF", 0.05), ("TowelDark", "#1E9E92", 0.05)]


def _soft_body(size, centre, radius, div, bulge, wrinkle, seed):
    """Rounded cloth block; returns (bmesh, top_y(x, z)) with the top puffed up."""
    hx, hy, hz = size[0] / 2, size[1] / 2, size[2] / 2
    cx, cy, cz = centre

    def puff(x, z):
        return bulge * max(0.0, 1.0 - (x / hx) ** 2) * max(0.0, 1.0 - (z / hz) ** 2)

    def wr(x, z):
        return wrinkle * n3(x * 26.0 + seed, 0.37, z * 26.0)

    def deform(p):
        k = max(0.0, min(1.0, (p.y + hy * 0.3) / (hy * 1.3)))
        side = 0.0012 * (1.0 - (p.y / hy) ** 2)  # slightly bowed side walls
        sx = side * (1 if p.x > 0 else -1) if abs(p.x) > hx * 0.9 else 0.0
        sz = side * (1 if p.z > 0 else -1) if abs(p.z) > hz * 0.9 else 0.0
        return Vector((p.x + sx, p.y + k * (puff(p.x, p.z) + wr(p.x, p.z)), p.z + sz))

    bm = part_rounded_box(size, radius, segs=2, div=div, deform=deform)
    bmesh.ops.translate(bm, vec=Vector(centre), verts=bm.verts)

    def top_y(x, z):
        return cy + hy + puff(x - cx, z - cz) + wr(x - cx, z - cz)
    return bm, top_y


# ------------------------------------------------------------------ jacket

def build_jacket():
    item = Item("Item_Jacket", PALETTE_JACKET, shading='weighted', sharp_angle=55.0)
    J, JD, JL, Z, JS = (item.m(n) for n in ("Jacket", "JacketDark", "JacketLining", "Zip", "JacketSleeve"))

    body, top_y = _soft_body((0.25, 0.034, 0.222), (0.0, -0.009, 0.002), 0.011, (4, 1, 4), 0.004, 0.0011, 3.1)
    for f in body.faces:
        f.material_index = J
    item.add(body)

    # ribbed hem band along the front edge
    hem = part_rounded_box((0.256, 0.037, 0.022), 0.0095, segs=2, div=(4, 1, 1), mat=JD,
                           deform=lambda p: Vector((p.x, p.y + 0.0006 * math.cos(p.x * 160.0), p.z)))
    item.add(hem, matrix=xf((0.0, -0.009, 0.103)))

    # zip: placket (dark), teeth (yellow), puller
    zs = [-0.066 + k * (0.166 / 5) for k in range(6)]
    plk = [Vector((0.0, top_y(0.0, z) + 0.0012, z)) for z in zs]
    item.add(part_sweep(plk, profile_rrect([-0.0075, 0.0075], 0.0088, 0.0011, 0.0006), mat=JD,
                        side=(1.0, 0.0, 0.0)), sharp=50.0)
    teeth = [p + Vector((0.0, 0.0012, 0.0)) for p in plk]
    item.add(part_sweep(teeth, [(-0.0028, -0.0008), (0.0028, -0.0008), (0.0028, 0.0008), (-0.0028, 0.0008)],
                        mat=Z, side=(1.0, 0.0, 0.0)), sharp=50.0)
    pz = -0.054
    py = top_y(0.0, pz) + 0.0036
    item.add(part_rounded_box((0.0078, 0.0026, 0.0125), 0.0011, segs=2, mat=Z), matrix=xf((0.0, py, pz), (6.0, 0.0, 0.0)))
    tab = part_rounded_box((0.0062, 0.0018, 0.012), 0.0008, segs=2, mat=Z)
    item.add(tab, matrix=xf((0.0, py + 0.0004, pz + 0.0115), (-4.0, 0.0, 0.0)))

    # collar: band standing around the neck, lining on the inside, plus inner neck panel
    ccx, ccz, crx, crz = 0.0, -0.079, 0.058, 0.027
    angs = [math.radians(-50 + k * (280.0 / 8)) for k in range(9)]
    cpath = [Vector((ccx + crx * math.cos(a), 0.0, ccz - crz * math.sin(a))) for a in angs]
    cpath = [Vector((p.x, top_y(p.x, p.z) + 0.0078, p.z)) for p in cpath]
    collar = part_sweep(cpath, profile_rrect([-0.0075, 0.0075], 0.0092, 0.0036, 0.0016),
                        side=(0.0, 1.0, 0.0), scales=[(1.0 + 0.15 * math.sin(a) if math.sin(a) > 0 else 1.0, 1.0) for a in angs])

    def collar_mat(c, nrm, old):
        radial = Vector((c.x - ccx, 0.0, c.z - ccz))
        if radial.length > 1e-6 and nrm.dot(radial.normalized()) < -0.45:
            return JL
        return J
    assign_by_face(collar, collar_mat)
    item.add(collar, sharp=50.0)
    neck_pts = circle_pts(crx - 0.004, 12, ccx, ccz, crz - 0.004)
    nb = max(top_y(x, z) for (x, z) in neck_pts)
    item.add(part_slab(neck_pts, nb - 0.0025, 0.0028, mat=JL), sharp=60.0)
    item.add(part_slab([(-0.009, -0.093), (0.009, -0.093), (0.009, -0.083), (-0.009, -0.083)], nb + 0.0002, 0.0007, mat=JD),
             sharp=60.0)

    # sleeves folded across the front in an X: they come up over the side edges
    # from the shoulders, cuffs dark, lining visible in the cuff opening
    xc_z = 0.036
    for s in (-1, 1):
        p0 = Vector((s * 0.106, 0.0, -0.082))
        p1 = Vector((-s * 0.03, 0.0, 0.07))
        path, scl = [], []
        # start below the top surface, just outside the body's side edge
        path.append(Vector((s * 0.119, top_y(s * 0.118, -0.096) - 0.013, -0.096)))
        scl.append((0.85, 0.72))
        path.append(Vector((s * 0.117, top_y(s * 0.117, -0.091) - 0.0015, -0.091)))
        scl.append((1.0, 0.86))
        for t in (0.0, 0.3, 0.55, 0.8, 0.92, 1.0):
            p = p0.lerp(p1, t)
            lift = 0.0 if s < 0 else 0.0124 * math.exp(-((p.x ** 2 + (p.z - xc_z) ** 2) / 0.036 ** 2))
            y = top_y(p.x, p.z) + 0.0058 + lift
            path.append(Vector((p.x, y, p.z)))
            w = lerp(1.0, 0.8, t) * (1.0 + 0.04 * math.sin(t * 9.0 + s))
            scl.append((1.0 if t < 0.9 else 1.12, w * (1.1 if t > 0.9 else 1.0)))
        prof = profile_ellipse(0.0060, 0.0225, 8, math.pi / 8)
        sl = part_sweep(path, prof, side=(0.0, 1.0, 0.0), scales=scl, cap=True, cap_mats=(JS, JL),
                        mat_fn=lambda i, j: JD if i >= 6 else JS)
        item.add(sl, sharp=60.0)

    # welt pockets
    for s in (-1, 1):
        x, z = s * 0.079, 0.052
        item.add(part_rounded_box((0.05, 0.003, 0.0075), 0.0012, segs=2, mat=JD),
                 matrix=xf((x, top_y(x, z) + 0.0006, z), (0.0, s * 12.0, 0.0)))
    return item


# ------------------------------------------------------------------ t-shirt

def build_tshirt():
    item = Item("Item_TShirt", PALETTE_TSHIRT, shading='weighted', sharp_angle=55.0)
    S, SD, SP = item.m("Shirt"), item.m("ShirtDark"), item.m("ShirtPrint")
    body, top_y = _soft_body((0.196, 0.032, 0.226), (0.0, 0.0, 0.0), 0.009, (4, 1, 5), 0.0028, 0.0008, 7.3)
    for f in body.faces:
        f.material_index = S
    item.add(body)

    # folded sleeves sticking out at the shoulders, with hem cuffs
    for s in (-1, 1):
        rot = (0.0, -s * 14.0, 0.0)
        item.add(part_rounded_box((0.026, 0.027, 0.074), 0.0085, segs=2, div=(1, 1, 2), mat=S),
                 matrix=xf((s * 0.099, -0.001, 0.058), rot))
        item.add(part_rounded_box((0.006, 0.028, 0.074), 0.0028, segs=2, mat=SD),
                 matrix=xf((s * 0.099, -0.001, 0.058), rot) @ xf((s * 0.0118, 0.0, 0.0)))

    # crew-neck rib (closed ellipse, front dips toward the chest) + inner back panel + label
    ncz = 0.091
    n = 16
    ring = []
    for k in range(n):
        a = 2 * math.pi * k / n
        x = 0.041 * math.cos(a)
        z = ncz + (0.009 if math.sin(a) > 0 else 0.022) * math.sin(a)
        ring.append(Vector((x, top_y(x, z) + 0.0016, z)))
    item.add(part_sweep(ring, profile_ellipse(0.0047, 0.0026, 6), mat=SD, side=(0.0, 1.0, 0.0), closed_path=True,
                        ), sharp=70.0)
    inner = [(0.036 * math.cos(2 * math.pi * k / n), ncz + (0.0055 if math.sin(2 * math.pi * k / n) > 0 else 0.0175) *
              math.sin(2 * math.pi * k / n)) for k in range(n)]
    ib = max(top_y(x, z) for (x, z) in inner)
    item.add(part_slab(inner, ib - 0.0028, 0.0026, mat=SD), sharp=60.0)
    item.add(part_slab([(-0.008, ncz + 0.001), (0.008, ncz + 0.001), (0.008, ncz + 0.008), (-0.008, ncz + 0.008)],
                       ib - 0.0001, 0.0005, mat=SP), sharp=60.0)

    # chest print: mountain badge (ring + two peaks + sun)
    px, pz = 0.0, -0.012
    pts_ring = []
    for k in range(20):
        a = 2 * math.pi * k / 20
        x, z = px + 0.04 * math.cos(a), pz + 0.04 * math.sin(a)
        pts_ring.append(Vector((x, top_y(x, z) + 0.0004, z)))
    item.add(part_sweep(pts_ring, [(-0.0024, -0.0004), (0.0024, -0.0004), (0.0024, 0.0004), (-0.0024, 0.0004)],
                        mat=SP, side=(0.0, 1.0, 0.0), closed_path=True), sharp=70.0)
    peaks = [(-0.031, -0.012), (-0.012, 0.018), (-0.001, 0.003), (0.011, 0.024), (0.031, -0.012)]
    peaks = [(px + x, pz + z) for (x, z) in peaks]
    yb = max(top_y(x, z) for (x, z) in peaks)
    item.add(part_slab(peaks, yb - 0.0008, 0.0012, mat=SP), sharp=60.0)
    sun = circle_pts(0.0065, 10, px - 0.016, pz + 0.019)
    item.add(part_slab(sun, max(top_y(x, z) for (x, z) in sun) - 0.0008, 0.0012, mat=SD), sharp=60.0)

    # fold creases + bottom hem stitch line
    for s in (-1, 1):
        path = [Vector((s * 0.066, top_y(s * 0.066, z) + 0.0004, z)) for z in (-0.108, -0.05, 0.0, 0.05, 0.075)]
        item.add(part_sweep(path, [(-0.0011, -0.0004), (0.0011, -0.0004), (0.0011, 0.0004), (-0.0011, 0.0004)],
                            mat=SD, side=(1.0, 0.0, 0.0)), sharp=70.0)
    path = [Vector((x, top_y(x, -0.104) + 0.0004, -0.104)) for x in (-0.092, -0.046, 0.0, 0.046, 0.092)]
    item.add(part_sweep(path, [(-0.0013, -0.0004), (0.0013, -0.0004), (0.0013, 0.0004), (-0.0013, 0.0004)],
                        mat=SD, side=(0.0, 0.0, 1.0)), sharp=70.0)
    return item


# ------------------------------------------------------------------ towel

def build_towel():
    """Towel folded in thirds: an S-shaped thick ribbon, swept along its fold path
    (in the YZ plane) with the 0.24 m width along X.  Stripes run along Z."""
    item = Item("Item_Towel", PALETTE_TOWEL, shading='weighted', sharp_angle=60.0)
    T, TS, TD = item.m("Towel"), item.m("TowelStripe"), item.m("TowelDark")
    dy, tk = 0.0172, 0.0150
    rf = dy / 2
    zA, zB = 0.0838, -0.0838
    path = []
    for z in (-0.096, -0.088, -0.03, 0.03, zA):                    # bottom layer
        path.append(Vector((0.0, -dy, z)))
    for a in (-45.0, 0.0, 45.0):                                   # fold at +z
        r = math.radians(a)
        path.append(Vector((0.0, -dy / 2 + rf * math.sin(r), zA + rf * math.cos(r))))
    for z in (zA, 0.03, -0.03, zB):                                # middle layer
        path.append(Vector((0.0, 0.0, z)))
    for a in (-45.0, 0.0, 45.0):                                   # fold at -z
        r = math.radians(a)
        path.append(Vector((0.0, dy / 2 + rf * math.sin(r), zB - rf * math.cos(r))))
    for z in (zB, -0.03, 0.03, 0.088, 0.096):                      # top layer (free edge)
        path.append(Vector((0.0, dy, z)))
    # small sag so the layers read as soft cloth
    for k, p in enumerate(path):
        p.y += 0.0007 * math.sin(k * 1.7)

    us = [-0.117, -0.089, -0.071, -0.062, -0.054, -0.025, 0.0, 0.025, 0.054, 0.062, 0.071, 0.089, 0.117]
    prof = profile_rrect(us, 0.12, tk / 2, 0.0035,
                         top_v=lambda k, u: 0.0013 * (1.0 - (u / 0.12) ** 2))
    nseg = len(path) - 1

    def mat_fn(i, j):
        if i == 0 or i == nseg - 1:
            return TD                                              # hemmed ends
        u0, u1 = prof[j][0], prof[(j + 1) % len(prof)][0]
        um = abs(u0 + u1) / 2
        if abs(u1 - u0) < 1e-6:
            return T                                               # side walls
        if 0.071 <= um <= 0.089:
            return TS
        if 0.054 <= um <= 0.062:
            return TD
        return T
    bm = part_sweep(path, prof, side=(1.0, 0.0, 0.0), cap=True, cap_mats=(TD, TD), mat_fn=mat_fn)
    item.add(bm, sharp=60.0)

    # little hanging loop on the free edge
    loop = []
    for k in range(9):
        a = math.pi * k / 8
        loop.append(Vector((0.084 + 0.007 * math.cos(a), dy + tk / 2 + 0.0012, 0.08 + 0.011 * math.sin(a))))
    item.add(part_sweep(loop, [(-0.0035, -0.0007), (0.0035, -0.0007), (0.0035, 0.0007), (-0.0035, 0.0007)],
                        mat=TD, side=(0.0, 1.0, 0.0)), sharp=60.0)
    return item
