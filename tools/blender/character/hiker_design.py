"""Procedural 'sculpt' of the SplintIt hiker friend, fitted to the Mixamo rig of Character.fbx.

World space = Blender world after importing Character.fbx: metres, Z up, character faces -Y,
character's LEFT side is +X.  All shapes are signed distance fields (see sdf_core).

base_ops()   : the clean body/clothing volume (used for the low-poly and the high-poly)
detail_ops() : sculpt detail (folds, seams, pockets, treads, hair strands, facial planes)
               - only in the high-poly, transferred to the low-poly via normal map bake
region()     : material slot per point (0 skin, 1 top, 2 bottom, 3 hair+boots)
color()      : albedo per point (baked into HikerCharacter_BaseColor.png)
"""
import math
import numpy as np
from sdf_core import (Sphere, Ellipsoid, Capsule, RoundBox, Torus, Func, Group, Local,
                      frame_from_axis, rot_euler, smin, smax, smoothstep, fbm, vnoise, F32)

SKIN, TOP, BOTTOM, HAIRBOOT = 0, 1, 2, 3
MATERIAL_NAMES = ["NPC_Skin", "NPC_Cloth_Top", "NPC_Cloth_Bottom", "NPC_Hair_Boots"]


def hexcol(h):
    h = h.lstrip('#')
    c = [int(h[i:i + 2], 16) / 255.0 for i in (0, 2, 4)]
    # sRGB -> linear
    return np.array([(v / 12.92) if v <= 0.04045 else ((v + 0.055) / 1.055) ** 2.4 for v in c])


PALETTE = {
    "skin": "#D49A78",
    "skin_shadow": "#B97F63",
    "lips": "#B46A5E",
    "blush": "#C97A66",
    "undereye": "#B89287",
    "warm": "#C98266",
    "brow": "#3A2A20",
    "nail": "#E2B6A2",
    "sclera": "#ECE6E0",
    "iris": "#5B3F2A",
    "iris_rim": "#2E2018",
    "pupil": "#0E0B0A",
    "hair": "#3B2B21",
    "hair_dark": "#22180F",
    "jacket": "#2E7A87",
    "jacket_dark": "#1F4F59",
    "lining": "#8B9599",
    "zip": "#1C2024",
    "logo": "#D9DCD6",
    "pants": "#6A6452",
    "pants_dark": "#5A5444",
    "boot": "#6B4931",
    "boot_dark": "#3A2B22",
    "sole": "#2A2624",
    "lace": "#C3A276",
}
C = {k: hexcol(v) for k, v in PALETTE.items()}

# Material base colours (reported; the shared albedo map carries the detail)
MATERIAL_HEX = {
    "NPC_Skin": PALETTE["skin"],
    "NPC_Cloth_Top": PALETTE["jacket"],
    "NPC_Cloth_Bottom": PALETTE["pants"],
    "NPC_Hair_Boots": PALETTE["boot"],
}


def lerp(a, b, t):
    return a + (b - a) * t


class HikerDesign:
    # ---- region boundaries (also used as bisect planes on the low-poly) ----
    HEM_Z = 0.924            # jacket hem
    BOOT_Z = 0.187           # trouser hem / boot top
    L_CUFF_X = 0.7255        # left sleeve cuff edge
    R_ROLL_X = -0.4385       # right rolled sleeve edge (forearm exposed beyond)
    COLLAR_AXIS = np.array([0.0, -0.30, 1.0]) / math.sqrt(1.09)
    COLLAR_C = np.array([0.0, 0.035, 1.489])
    COLLAR_R = 0.067
    COLLAR_H = 0.050
    COLLAR_R_IN = 0.0578            # mpfb mode: open collar ring the MPFB neck tucks into

    # ---- face landmarks ----
    EYE = (0.0315, -0.0650, 1.684)
    EYE_R = 0.0122
    EYE_A = 0.0127                  # half width of the lid opening
    LID_T = 0.0016
    MOUTH = (0.0, -0.0835, 1.6200)
    MZ = 1.6200

    def __init__(self, bones, mpfb=False):
        self.B = bones  # name -> (head, tail) world np arrays
        # mpfb=True: head, neck, hair, hands and the bare right forearm come from the MPFB human
        # (see mpfb_parts.py); the SDF then only builds the clothed body.
        self.mpfb = mpfb

    # ------------------------------------------------------------------ helpers
    def j(self, n):
        return np.asarray(self.B["mixamorig:" + n][0], dtype=np.float64)

    def t(self, n):
        return np.asarray(self.B["mixamorig:" + n][1], dtype=np.float64)

    def collar_top(self):
        a = self.COLLAR_AXIS
        top_c = self.COLLAR_C + a * self.COLLAR_H
        return top_c, a

    def collar_plane(self):
        """Point/normal of the plane separating collar (below) from neck skin (above)."""
        top_c, a = self.collar_top()
        return top_c + a * 0.0028, a

    # hairline height as function of azimuth around the head (0 = front)
    def hairline(self, x, y):
        th = np.abs(np.arctan2(x, -(y - 0.012)))
        xs = [0.0, 0.30, 0.60, 0.85, 1.05, 1.17, 1.30, 1.42, 1.62, 1.85, 2.20, math.pi]
        zs = [1.744, 1.745, 1.739, 1.725, 1.711, 1.690, 1.695, 1.712, 1.708, 1.672, 1.640, 1.626]
        return np.interp(th, xs, zs)

    def fringe_drop(self, x, y):
        """How far below the natural hairline the swept fringe locks hang."""
        wav = 0.72 + 0.28 * np.sin((x + 0.004) * 2 * math.pi / 0.017)
        return 0.0 * x

    # ------------------------------------------------------------------ eyes
    def _lid_curves(self, u):
        a = self.EYE_A
        uu = np.clip(u / a, -1, 1)
        up = 0.0061 * np.power(np.clip(1 - ((u + 0.0022) / (a + 0.0022)) ** 2, 0, 1), 0.62) + 0.0003
        lo = -0.0042 * np.power(np.clip(1 - ((u - 0.0012) / (a + 0.0012)) ** 2, 0, 1), 0.85) + 0.0001
        return up, lo

    def eye_local(self, x, y, z, s):
        E = self.EYE
        ex, ey, ez = s * E[0], E[1], E[2]
        dx, dy, dz = x - ex, y - ey, z - ez
        u = dx * s                      # +u towards the outer corner
        v = dz - 0.10 * u               # outer corner slightly higher
        return dx, dy, dz, u, v

    def lid_fn(self, s):
        def f(x, y, z):
            dx, dy, dz, u, v = self.eye_local(x, y, z, s)
            r = np.sqrt(dx * dx + dy * dy + dz * dz)
            t = self.LID_T + 0.0009 * smoothstep(-0.001, 0.004, v)      # heavier upper lid
            shell = r - (self.EYE_R + t)
            up, lo = self._lid_curves(u)
            d_ap = np.maximum(np.maximum(v - up, lo - v), np.abs(u) - self.EYE_A)
            lid = smax(shell, -d_ap, 0.0010)
            return np.maximum(lid, dy + 0.002)
        return f

    # ------------------------------------------------------------------ BASE
    def base_ops(self):
        ops = []
        ops.append(('add', self.jacket(), 0.0))
        ops.append(('add', self.collar(), 0.012))
        ops += self.sleeves()
        if not self.mpfb:
            for s in (1, -1):
                ops.append(('add', self.hand(s), 0.010))
        ops.append(('add', self.pants(), 0.0035))
        for s in (1, -1):
            ops.append(('add', self.boot(s), 0.0025))
        if self.mpfb:
            return ops
        ops.append(('add', Capsule((0, 0.040, 1.45), (0, 0.008, 1.630), 0.0565, 0.0525), 0.006))
        ops.append(('add', self.head(), 0.032))
        ops.append(('add', self.hair(), 0.0090))
        return ops

    def jacket(self):
        sym = []
        for s in (1, -1):
            sym += [
                ('add', Ellipsoid((s * 0.204, 0.054, 1.428), (0.074, 0.068, 0.071)), 0.04),   # deltoid
                ('add', Ellipsoid((s * 0.074, 0.084, 1.345), (0.066, 0.044, 0.088)), 0.04),   # scapula
                ('add', Capsule((0, 0.045, 1.478), (s * 0.165, 0.052, 1.442), 0.05, 0.052), 0.04),  # trapezius
            ]
        ops = [
            ('add', Ellipsoid((0, 0.016, 1.330), (0.150, 0.112, 0.152)), 0.0),
            ('add', Capsule((-0.16, 0.046, 1.425), (0.16, 0.046, 1.425), 0.064, sx=1.0, sy=0.8), 0.05),
            ('add', Ellipsoid((0, 0.020, 1.150), (0.139, 0.106, 0.170)), 0.06),
            ('add', Ellipsoid((0, 0.022, 0.985), (0.160, 0.122, 0.158)), 0.06),
            ('add', Ellipsoid((0, -0.030, 1.352), (0.125, 0.080, 0.085)), 0.05),                   # chest plate
        ] + sym
        hem = self.HEM_Z

        def post(d, x, y, z):
            return smax(d, (hem - 0.0005) - z, 0.0045)
        return Group(ops, post=post)

    def collar(self):
        c, a, R, H = self.COLLAR_C, self.COLLAR_AXIS, self.COLLAR_R, self.COLLAR_H
        L = Local(c, frame_from_axis(a, (0, 1, 0)))
        rr = 0.009

        Rin = self.COLLAR_R_IN
        ring = self.mpfb

        def f(x, y, z):
            lx, ly, lz = L.to_local(x, y, z)
            rad = np.sqrt(lx * lx + (ly * 1.04) ** 2)
            qx = rad - R + rr
            qz = np.abs(lz) - H + rr
            d = np.sqrt(np.maximum(qx, 0) ** 2 + np.maximum(qz, 0) ** 2) + np.minimum(np.maximum(qx, qz), 0) - rr
            if ring:
                # open top: carve the neck hole (rounded lip), 45 mm deep
                hole = np.maximum(rad - Rin, (H - 0.045) - lz)
                d = smax(d, -hole, 0.004)
            return d
        m = R + H
        return Func(f, c - m, c + m)

    def sleeves(self):
        ops = []
        sh_l = self.j("LeftArm")
        el_l = self.j("LeftForeArm")
        wr_l = self.j("LeftHand")
        # left: full sleeve with cuff
        ops.append(('add', Capsule((0.17, 0.050, 1.432), el_l + (0, -0.002, -0.001), 0.064, 0.051), 0.030))
        ops.append(('add', Capsule(el_l + (0, -0.002, -0.001), (self.L_CUFF_X - 0.02, 0.062, 1.4345), 0.051, 0.0445), 0.012))
        cuff = Capsule((self.L_CUFF_X - 0.026, 0.0617, 1.4348), (self.L_CUFF_X - 0.009, 0.0617, 1.4350), 0.0465, 0.0465)
        if self.mpfb:
            cx = self.L_CUFF_X
            # flat, slightly rounded cuff end: the MPFB wrist emerges from it
            cuff = Group([('add', cuff, 0.0)], post=lambda d, x, y, z: smax(d, x - cx, 0.004))
        ops.append(('add', cuff, 0.003))
        # right: sleeve rolled up above the elbow, forearm bare (splint target)
        el_r = self.j("RightForeArm")
        wr_r = self.j("RightHand")
        ops.append(('add', Capsule((-0.17, 0.050, 1.432), (-0.405, 0.058, 1.4342), 0.064, 0.0535), 0.030))
        ops.append(('add', Torus((-0.421, 0.0595, 1.4343), (1, 0, 0), 0.0470, 0.0158, sz=1.05), 0.007))
        ops.append(('add', Torus((-0.401, 0.0590, 1.4343), (1, 0, 0), 0.0490, 0.0128), 0.006))
        if self.mpfb:
            return ops
        # bare elbow + forearm (clean, near-cylindrical: r ~0.043 -> 0.033)
        ops.append(('add', Capsule((-0.418, 0.060, 1.4345), el_r + (0, 0.0, -0.0005), 0.0415, 0.0425), 0.006))
        ops.append(('add', Capsule(el_r + (0, 0.0, -0.0005), wr_r + (0.012, 0, 0), 0.0428, 0.0335, sx=1.10, sy=0.94), 0.010))
        ops.append(('add', Ellipsoid((-0.535, 0.0625, 1.4375), (0.085, 0.0425, 0.0405)), 0.012))
        return ops

    # ------------------------------------------------------------------ hands
    def hand(self, s):
        side = "Left" if s > 0 else "Right"
        hb = self.j(side + "Hand")
        ops = [
            ('add', RoundBox((hb[0] + s * 0.061, 0.0695, 1.4325), (0.060, 0.0425, 0.0142), 0.0105), 0.0),
            ('add', Capsule((hb[0] - s * 0.034, 0.0617, 1.4356), (hb[0] + s * 0.016, 0.0645, 1.4342), 0.0290, 0.0305, sx=1.22, sy=0.80), 0.016),
            ('add', Ellipsoid((hb[0] + s * 0.036, 0.0365, 1.4245), (0.033, 0.019, 0.0150)), 0.012),
            ('add', Ellipsoid((hb[0] + s * 0.040, 0.101, 1.4270), (0.034, 0.0135, 0.0125)), 0.010),
        ]
        fingers = []
        for f, sc in (("Index", 1.0), ("Middle", 1.03), ("Ring", 0.97), ("Pinky", 0.85)):
            J1 = self.j(f"{side}Hand{f}1")
            J2 = self.j(f"{side}Hand{f}2")
            J3 = self.j(f"{side}Hand{f}3")
            T = self.j(f"{side}Hand{f}4")
            d = (T - J1) / np.linalg.norm(T - J1)
            fo = [
                ('add', Capsule(J1 - d * 0.024, J1, 0.0106 * sc, 0.0104 * sc, sx=1.08, sy=0.92), 0.0),
                ('add', Capsule(J1, J2, 0.0103 * sc, 0.0095 * sc, sx=1.05, sy=0.94), 0.0025),
                ('add', Capsule(J2, J3, 0.0093 * sc, 0.0086 * sc, sx=1.05, sy=0.94), 0.0022),
                ('add', Capsule(J3, T - d * 0.0072 * sc, 0.0084 * sc, 0.0074 * sc, sx=1.06, sy=0.92), 0.0020),
            ]
            fingers.append(('add', Group(fo), 0.0))
        T1, T2, T3, T4 = (self.j(f"{side}HandThumb{i}") for i in (1, 2, 3, 4))
        dt = (T4 - T3) / np.linalg.norm(T4 - T3)
        thumb = Group([
            ('add', Capsule(T1, T2, 0.0140, 0.0122), 0.0),
            ('add', Capsule(T2, T3, 0.0114, 0.0100), 0.003),
            ('add', Capsule(T3, T4 - dt * 0.0072, 0.0096, 0.0083), 0.0025),
        ])
        ops.append(('add', Group(fingers), 0.0065))
        ops.append(('add', thumb, 0.012))
        return Group(ops)

    # ------------------------------------------------------------------ legs
    def pants(self):
        ops = [('add', Ellipsoid((0, 0.022, 0.905), (0.157, 0.112, 0.120)), 0.0)]
        for s in (1, -1):
            up = self.j(("Left" if s > 0 else "Right") + "UpLeg")
            kn = self.j(("Left" if s > 0 else "Right") + "Leg")
            an = self.j(("Left" if s > 0 else "Right") + "Foot")
            ops += [
                ('add', Ellipsoid((s * 0.066, 0.060, 0.858), (0.078, 0.070, 0.086)), 0.04),
                ('add', Capsule((s * 0.088, 0.010, 0.900), kn + (0, -0.002, 0.005), 0.087, 0.0625), 0.04),
                ('add', Capsule(kn + (0, 0.0, -0.005), (an[0], an[1] - 0.002, 0.24), 0.0585, 0.0540), 0.03),
                ('add', Ellipsoid((kn[0], kn[1] + 0.030, 0.385), (0.050, 0.050, 0.110)), 0.03),
                ('add', Capsule((an[0], an[1] - 0.002, 0.25), (an[0], an[1] - 0.002, self.BOOT_Z + 0.006), 0.0548, 0.0572), 0.02),
                # cargo pocket on the outer thigh
                ('add', RoundBox((s * 0.150, 0.004, 0.668), (0.008, 0.047, 0.063), 0.007), 0.014),
            ]
        bz = self.BOOT_Z

        def post(d, x, y, z):
            return smax(d, (bz - 0.0005) - z, 0.003)
        return Group(ops, post=post)

    def boot(self, s):
        an = self.j(("Left" if s > 0 else "Right") + "Foot")
        xc = float(an[0]) + s * 0.002
        foot = Group([
            ('add', Capsule((xc, 0.030, 0.07), (xc, 0.026, 0.205), 0.0515, 0.0530), 0.0),
            ('add', Ellipsoid((xc, 0.032, 0.062), (0.0480, 0.054, 0.062)), 0.025),
            ('add', Capsule((xc, -0.090, 0.056), (xc, 0.000, 0.115), 0.0470, 0.0495), 0.030),
            ('add', Ellipsoid((xc, -0.143, 0.050), (0.0505, 0.082, 0.044)), 0.030),
        ])

        def sole_fn(x, y, z):
            fp = foot.dist(x, y, 0.036)
            return smax(fp - 0.0042, np.abs(z - 0.0165) - 0.0165, 0.0035)
        sole = Func(sole_fn, (xc - 0.07, -0.25, -0.002), (xc + 0.07, 0.11, 0.036))
        return Group([('add', foot, 0.0), ('add', sole, 0.0030)])

    # ------------------------------------------------------------------ head
    def head(self):
        MZ = self.MZ
        ops = [
            ('add', Ellipsoid((0, 0.012, 1.690), (0.0760, 0.094, 0.089)), 0.0),                    # cranium
            ('add', Ellipsoid((0, -0.028, 1.672), (0.0630, 0.0580, 0.058)), 0.028),                 # upper face
            ('add', Ellipsoid((0, -0.030, 1.630), (0.0480, 0.0530, 0.048)), 0.026),                 # lower face (narrower)
            ('add', Ellipsoid((0, -0.059, 1.622), (0.031, 0.027, 0.025)), 0.012),                   # muzzle
            ('add', Ellipsoid((0, -0.067, 1.590), (0.0175, 0.0155, 0.0135)), 0.012),                # chin
            ('add', Capsule((0, 0.030, 1.550), (0, 0.026, 1.645), 0.0470, 0.0490, sx=0.95, sy=1.10, up=(0, 1, 0)), 0.032),  # nape
            ('add', Ellipsoid((0, -0.016, 1.594), (0.034, 0.034, 0.020)), 0.026),                  # under-jaw fill
        ]
        for s in (1, -1):
            ops.append(('add', Capsule((s * 0.050, 0.028, 1.650), (s * 0.016, -0.026, 1.520), 0.0110, 0.0105), 0.036))  # sternocleidomastoid
        for s in (1, -1):
            ops += [
                ('add', Capsule((s * 0.047, 0.000, 1.634), (s * 0.016, -0.057, 1.590), 0.0090, 0.0100), 0.026),  # jaw
                ('add', Ellipsoid((s * 0.033, -0.046, 1.638), (0.018, 0.027, 0.021)), 0.022),                  # buccal fill
                ('add', Ellipsoid((s * 0.044, -0.055, 1.664), (0.020, 0.019, 0.016)), 0.020),                  # cheekbone (soft)
                ('add', Capsule((s * 0.009, -0.0820, 1.7000), (s * 0.046, -0.0720, 1.7040), 0.0078, 0.0046), 0.016),  # brow ridge
            ]
        E = self.EYE
        for s in (1, -1):
            ops.append(('sub', Ellipsoid((s * 0.0318, -0.0865, 1.6850), (0.0185, 0.0125, 0.0115)), 0.0070))
        for s in (1, -1):
            ops.append(('add', Sphere((s * E[0], E[1], E[2]), self.EYE_R), 0.0))
            ops.append(('add', Func(self.lid_fn(s), (s * E[0] - 0.017, E[1] - 0.017, E[2] - 0.017),
                                    (s * E[0] + 0.017, E[1] + 0.017, E[2] + 0.017)), 0.0012))
            # upper-lid fold (skin that overhangs the crease)
            ops.append(('add', Ellipsoid((s * (E[0] - 0.0008), E[1] - 0.0112, E[2] + 0.0090), (0.0125, 0.0032, 0.0028),
                                         rot_euler(ry=s * 0.10)), 0.0030))
        # nose: finer bridge, smaller tip
        ops += [
            ('add', Capsule((0, -0.0800, 1.6890), (0, -0.0985, 1.6545), 0.0050, 0.0066, sx=1.22, sy=1.0), 0.0060),
            ('add', Sphere((0, -0.0985, 1.6505), 0.0077), 0.0060),
            ('add', Ellipsoid((0, -0.0940, 1.6430), (0.0068, 0.0080, 0.0048)), 0.0040),
        ]
        for s in (1, -1):
            ops.append(('add', Ellipsoid((s * 0.0102, -0.0885, 1.6455), (0.0060, 0.0058, 0.0054)), 0.0040))
        for s in (1, -1):
            ops.append(('sub', Ellipsoid((s * 0.0058, -0.0930, 1.6400), (0.0029, 0.0040, 0.0019)), 0.0014))
        # lips: fuller, closed, defined corners
        ops += [
            ('add', Ellipsoid((0, -0.0822, MZ + 0.0049), (0.0208, 0.0072, 0.0052), rot_euler(rx=0.38)), 0.0026),
            ('add', Ellipsoid((0, -0.0815, MZ - 0.0060), (0.0190, 0.0088, 0.0064), rot_euler(rx=-0.25)), 0.0026),
        ]
        for s in (1, -1):
            ops.append(('sub', Sphere((s * 0.0226, -0.0782, MZ + 0.0002), 0.0019), 0.0018))
        # ears: tucked to the head
        for s in (1, -1):
            R = rot_euler(rz=-s * 0.17) @ rot_euler(rx=-0.18)
            ops.append(('add', Ellipsoid((s * 0.0762, 0.0130, 1.6740), (0.0082, 0.0175, 0.0285), R), 0.0050))
            ops.append(('sub', Ellipsoid((s * 0.0838, 0.0085, 1.6690), (0.0050, 0.0082, 0.0120), R), 0.0020))
            ops.append(('add', Ellipsoid((s * 0.0790, 0.0235, 1.6780), (0.0040, 0.0058, 0.0215), R), 0.0020))  # helix rim
        return Group(ops)

    def hair(self):
        shell = Group([
            ('add', Ellipsoid((0, 0.014, 1.695), (0.0835, 0.1000, 0.0910)), 0.0),
            ('add', Ellipsoid((0.004, 0.000, 1.744), (0.0680, 0.0860, 0.0480)), 0.030),
            ('add', Ellipsoid((-0.028, -0.048, 1.756), (0.0360, 0.0400, 0.0190), rot_euler(rz=0.25)), 0.022),   # swept front volume
            ('add', Ellipsoid((0.030, -0.030, 1.770), (0.0300, 0.0400, 0.0170)), 0.022),
        ])
        hl = self.hairline

        def f(x, y, z):
            zh = hl(x, y)
            d = shell.dist(x, y, z)
            # thickness tapers to ~0 at the hairline (no shelf, no gap) and the sides stay short
            d = d + 0.0130 * smoothstep(0.034, 0.0, z - zh) + 0.0028 * smoothstep(1.745, 1.690, z) * smoothstep(0.03, 0.07, np.abs(x))
            return smax(d, zh - z, 0.0040)
        return Func(f, shell.lo, shell.hi)

    # ------------------------------------------------------------------ DETAIL
    def detail_ops(self):
        ops = []

        def D(fn, lo, hi):
            ops.append(('disp', Func(fn, lo, hi), 0.0))

        hem, bz = self.HEM_Z, self.BOOT_Z
        # ---------------- jacket
        cpc, cpn = self.collar_plane()

        def jacket_mask(x, y, z):
            ax = np.abs(x)
            below_collar = ((x - cpc[0]) * cpn[0] + (y - cpc[1]) * cpn[1] + (z - cpc[2]) * cpn[2]) < -0.0005
            m = (z > hem - 0.002) & (z < 1.56) & below_collar
            m &= ~((x < self.R_ROLL_X + 0.002))
            m &= ~((x > self.L_CUFF_X - 0.001))
            return m.astype(F32)

        def jacket_fn(x, y, z):
            m = jacket_mask(x, y, z)
            ax = np.abs(x)
            n = 0.00028 * fbm(x, y, z, 160.0, 2, 3)
            # waist gathers above the hem
            th = np.arctan2(x, -(y - 0.02))
            g = (0.0012 * np.sin(th * 15 + 2.5 * fbm(x, y, z, 12.0, 2, 5)) *
                 smoothstep(hem + 0.11, hem + 0.01, z) * (ax < 0.22))
            # front zipper groove + teeth
            zf = (y < -0.02) & (z > hem) & (z < 1.535) & (ax < 0.2)
            zip_ = zf * (0.0011 * np.exp(-(x / 0.0016) ** 2) - 0.00035 * np.exp(-((ax - 0.0028) / 0.0012) ** 2)
                         * (0.5 + 0.5 * np.sin(z * 2 * math.pi / 0.0032)))
            # side seams & shoulder seams & armhole seams
            side = ((ax > 0.10) & (ax < 0.24) & (z < 1.36) & (z > hem)) * 0.0007 * np.exp(-((y - 0.030) / 0.0014) ** 2)
            shoulder = ((ax > 0.06) & (ax < 0.22) & (z > 1.43)) * 0.0007 * np.exp(-((y - 0.050) / 0.0014) ** 2)
            arm_r = np.sqrt((y - 0.05) ** 2 + (z - 1.43) ** 2)
            armhole = ((arm_r < 0.085)) * 0.0008 * np.exp(-((ax - 0.214) / 0.0016) ** 2)
            # hem ridge (elastic band)
            band = -0.0010 * smoothstep(hem + 0.03, hem + 0.022, z) * (z < hem + 0.031)
            band += 0.0005 * np.exp(-((z - (hem + 0.031)) / 0.0012) ** 2)
            # chest pocket (character's left chest) with zip
            u, v = x - 0.078, z - 1.335
            rect = np.maximum(np.abs(u) - 0.046, np.abs(v) - 0.056)
            front = (y < -0.035).astype(F32)
            pocket = front * (0.0008 * np.exp(-(rect / 0.0012) ** 2) - 0.0005 * (rect < 0))
            pz = front * (np.abs(u) < 0.046) * 0.0009 * np.exp(-((v - 0.048) / 0.0013) ** 2)
            # left elbow folds (inner side stronger)
            se = x - 0.462
            em = smoothstep(0.10, 0.02, np.abs(se)) * (x > 0.30)
            ef = em * 0.0019 * np.sin(se * 2 * math.pi / 0.027 + 4.0 * fbm(x, y, z, 25.0, 2, 7)) * (
                0.55 + 0.45 * np.clip((0.06 - y) / 0.05, 0, 1))
            # armpit / upper sleeve diagonal folds
            sa = np.abs(x) - 0.22
            am = smoothstep(0.09, 0.0, np.abs(sa - 0.03)) * (z < 1.44) * (ax > 0.17) * (ax < 0.36)
            af = am * 0.0013 * np.sin((sa * 1.0 + (z - 1.40) * 0.8) * 2 * math.pi / 0.03 + 3 * fbm(x, y, z, 20.0, 2, 9))
            # cuff ribbing (left)
            cr = np.sqrt((y - 0.0617) ** 2 + (z - 1.435) ** 2)
            ang = np.arctan2(z - 1.435, y - 0.0617)
            cuff = ((x > self.L_CUFF_X - 0.027) & (x < self.L_CUFF_X)) * 0.00045 * np.sin(ang * 40)
            # rolled sleeve: crumpled folds
            rm = smoothstep(0.03, 0.0, np.abs(x + 0.412)) * (x < -0.38)
            roll = rm * (0.0016 * np.sin(ang * 6 + 6 * fbm(x, y, z, 30.0, 2, 11)) + 0.0006 * fbm(x, y, z, 120.0, 2, 13))
            # collar top seam
            top_c, a = self.collar_top()
            rel = (x - top_c[0]) * a[0] + (y - top_c[1]) * a[1] + (z - top_c[2]) * a[2]
            col = 0.0006 * np.exp(-((rel + 0.007) / 0.0012) ** 2) * (z > 1.44)
            return m * (n + g + zip_ + side + shoulder + armhole + band + pocket + pz + ef + af + cuff + roll + col)

        D(jacket_fn, (-0.75, -0.16, hem - 0.01), (0.75, 0.20, 1.57))

        # ---------------- trousers
        def pants_fn(x, y, z):
            m = ((z < hem - 0.0005) & (z > bz - 0.002)).astype(F32)
            ax = np.abs(x)
            lx = ax - 0.093                                      # leg-local lateral
            n = 0.00025 * fbm(x, y, z, 150.0, 2, 21)
            # knee folds (front) and back-of-knee compression folds
            kz = z - 0.525
            km = smoothstep(0.10, 0.02, np.abs(kz))
            kf = km * 0.0016 * np.sin(kz * 2 * math.pi / 0.032 + 3.0 * fbm(x, y, z, 18.0, 2, 23) + lx * 40)
            # bunching above boots
            bm = smoothstep(0.12, 0.0, z - bz) * (z > bz)
            bf = bm * 0.0021 * np.sin((z - bz) * 2 * math.pi / 0.03 + 3.5 * fbm(x, y, z, 22.0, 2, 25) + np.arctan2(lx, y) * 1.5)
            # crotch / hip diagonal folds (front)
            cm = smoothstep(0.10, 0.0, np.abs(z - 0.80)) * (ax < 0.15) * (y < 0.0)
            cf = cm * 0.0011 * np.sin((ax * 0.9 - z) * 2 * math.pi / 0.03 + 2 * fbm(x, y, z, 15.0, 2, 27))
            # outer side seams + inseam
            sm = (z < 0.86) & (z > bz)
            seam_o = sm * (lx > 0.02) * 0.0007 * np.exp(-((y - 0.006) / 0.0014) ** 2)
            seam_i = sm * (lx < -0.02) * (z < 0.80) * 0.0006 * np.exp(-((y - 0.010) / 0.0014) ** 2)
            # cargo pocket outline + flap
            u, v = y - 0.004, z - 0.668
            rect = np.maximum(np.abs(u) - 0.046, np.abs(v) - 0.062)
            outer = (lx > 0.045).astype(F32)
            pk = outer * (0.0009 * np.exp(-(rect / 0.0012) ** 2) + 0.0008 * np.exp(-((v - 0.036) / 0.0012) ** 2) * (np.abs(u) < 0.046))
            # waist seam under the jacket edge
            return m * (n + kf + bf + cf + seam_o + seam_i + pk)

        D(pants_fn, (-0.26, -0.16, bz - 0.01), (0.26, 0.20, hem + 0.01))

        # ---------------- boots
        def boot_fn(x, y, z):
            m = (z < bz + 0.002).astype(F32)
            s = np.sign(x)
            xc = s * 0.095
            lx = x - xc
            # tread lugs on the bottom
            bot = smoothstep(0.006, 0.0015, z)
            lug = 0.5 + 0.5 * np.sin(y * 2 * math.pi / 0.016 + np.abs(lx) * 90.0)
            tread = bot * 0.0030 * smoothstep(0.35, 0.65, lug)
            # sole side grooves + welt line
            side = smoothstep(0.034, 0.030, z) * (z > 0.004)
            ss = side * 0.0009 * smoothstep(0.3, 0.7, 0.5 + 0.5 * np.sin(np.arctan2(lx, y + 0.07) * 70))
            welt = 0.0009 * np.exp(-((z - 0.036) / 0.0012) ** 2) + 0.0006 * np.exp(-((z - 0.022) / 0.0010) ** 2)
            # toe cap stitch
            tc = np.sqrt((lx / 0.05) ** 2 + ((y + 0.15) / 0.06) ** 2)
            stitch = 0.0006 * np.exp(-((tc - 1.0) / 0.03) ** 2) * (z > 0.035)
            # laces criss-cross on the instep
            lm = (np.abs(lx) < 0.022) & (y > -0.125) & (y < 0.02) & (z > 0.06)
            ph_ = np.mod((y + 0.125) / 0.019, 1.0)
            lace = lm * -0.0016 * smoothstep(0.25, 0.08, np.abs(ph_ - 0.5) - 0.25) * smoothstep(0.021, 0.016, np.abs(lx))
            eyelet = lm * -0.0008 * np.exp(-(((np.abs(lx) - 0.0195) / 0.0018) ** 2 + ((ph_ - 0.5) / 0.08) ** 2))
            tongue = lm * 0.0007 * np.exp(-((np.abs(lx) - 0.020) / 0.0015) ** 2)
            # padded ankle collar
            pad = -0.0012 * smoothstep(0.16, 0.18, z) * (z < bz)
            # leather flex creases
            fm = smoothstep(0.03, 0.0, np.abs(y + 0.085)) * (z > 0.05)
            flex = fm * 0.0008 * np.sin(y * 2 * math.pi / 0.012 + 3 * fbm(x, y, z, 30.0, 2, 31))
            n = 0.00018 * fbm(x, y, z, 220.0, 2, 33)
            return m * (tread + ss + welt + stitch + lace + eyelet + tongue + pad + flex + n)

        D(boot_fn, (-0.17, -0.25, -0.01), (0.17, 0.11, bz + 0.01))

        # ---------------- hair strands / clumps
        hl = self.hairline

        fdrop = self.fringe_drop

        def hair_fn(x, y, z):
            m = smoothstep(-0.003, 0.002, z - (hl(x, y) - fdrop(x, y)))
            cx, cy = 0.020, 0.040
            dx, dy = x - cx, y - cy
            rr = np.sqrt(dx * dx + dy * dy)
            phi = np.arctan2(dy, dx)
            w = fbm(x, y, z, 35.0, 2, 41)
            w2 = fbm(x, y, z, 70.0, 2, 43)
            swirl = rr * 22.0
            clump = np.sin(phi * 14 + w * 6.0 + swirl)
            clump2 = np.sin(phi * 9 + w2 * 5.0 + swirl * 1.7 + 1.3)
            strand = np.sin(phi * 150 + w * 8.0 + w2 * 4.0 + swirl * 4.0)
            fade = smoothstep(0.004, 0.03, rr)
            lumps = 0.0010 * fbm(x, y, z, 45.0, 2, 47)
            disp = (0.0021 * (0.5 - 0.5 * clump) + 0.0011 * (0.5 - 0.5 * clump2)
                    + 0.00022 * (0.5 - 0.5 * strand) + lumps)
            edge = smoothstep(0.0, 0.012, z - hl(x, y))           # soft hairline: detail fades out
            return m * fade * disp * edge
        if not self.mpfb:
            D(hair_fn, (-0.10, -0.12, 1.60), (0.10, 0.13, 1.81))

        # ---------------- face planes
        E = self.EYE

        def face_fn(x, y, z):
            front = smoothstep(-0.03, -0.06, y)
            ax = np.abs(x)
            out = 0.0
            # nasolabial folds
            p0 = np.array([0.0195, -0.0880, 1.6440])
            p1 = np.array([0.0290, -0.0780, self.MZ - 0.0055])
            seg = p1 - p0
            L2 = float(seg @ seg)
            t = np.clip(((ax - p0[0]) * seg[0] + (y - p0[1]) * seg[1] + (z - p0[2]) * seg[2]) / L2, 0, 1)
            dd = np.sqrt((ax - p0[0] - t * seg[0]) ** 2 + (y - p0[1] - t * seg[1]) ** 2 + (z - p0[2] - t * seg[2]) ** 2)
            out = out + 0.0007 * np.exp(-(dd / 0.0028) ** 2)
            # philtrum
            ph = ((z > self.MZ + 0.009) & (z < self.MZ + 0.018)).astype(F32)
            out = out + ph * (0.00035 * np.exp(-(x / 0.0018) ** 2) - 0.00035 * np.exp(-((ax - 0.0048) / 0.0014) ** 2))
            # upper-lid crease and lower-lid line
            for s in (1, -1):
                dx, dy, dz, u, v = self.eye_local(x, y, z, s)
                up, lo = self._lid_curves(u)
                near = (np.abs(u) < 0.016) & (dy < 0)
                out = out + near * 0.00085 * np.exp(-((v - up - 0.0046) / 0.0010) ** 2) * smoothstep(0.017, 0.010, np.abs(u))
                out = out + near * 0.00030 * np.exp(-((v - lo + 0.0030) / 0.0010) ** 2) * smoothstep(0.015, 0.008, np.abs(u))
                # cornea bulge / iris dip
                r = np.sqrt(dx * dx + dy * dy + dz * dz)
                fwd = -dy / np.maximum(r, 1e-6)
                cor = (r < E[0] + 0.02) * smoothstep(0.86, 0.93, fwd) * (r < self.EYE_R + 0.0008)
                out = out - 0.00045 * cor
            # brow hair texture
            bm = smoothstep(0.004, 0.0, np.abs(z - (1.7045 + 0.004 * np.sin(np.clip((ax - 0.012) / 0.045, 0, 1) * math.pi) - 0.002 * (ax > 0.045)))) * (ax > 0.010) * (ax < 0.058)
            out = out - bm * (0.00025 + 0.00015 * np.sin(ax * 2 * math.pi / 0.0016 + z * 3000))
            # lip lines
            lipm = smoothstep(0.012, 0.0, np.sqrt((x / 2.2) ** 2 + (z - self.MZ) ** 2)) * (np.abs(z - self.MZ) > 0.0015)
            out = out + lipm * 0.00010 * np.sin(x * 2 * math.pi / 0.0022)
            # crisp vermilion border (lip outline) and closed mouth line
            lipb = np.sqrt((x / 0.0215) ** 2 + ((z - (self.MZ - 0.0004)) / 0.0108) ** 2)
            out = out - 0.00030 * np.exp(-((lipb - 1.0) / 0.06) ** 2) * (y < -0.07)
            out = out + 0.00045 * np.exp(-((z - self.MZ) / 0.0007) ** 2) * smoothstep(0.024, 0.018, ax)
            n = 0.00012 * fbm(x, y, z, 400.0, 2, 51) * smoothstep(0.03, 0.01, y) * smoothstep(1.55, 1.57, z) \
                * smoothstep(0.085, 0.07, ax) * smoothstep(1.74, 1.72, z)
            return front * out + n
        if not self.mpfb:
            D(face_fn, (-0.085, -0.13, 1.55), (0.085, 0.03, 1.74))

        # ---------------- hands: knuckles, nails, joint creases
        hand_specs = []
        for s, side in ((1, "Left"), (-1, "Right")):
            for f in ("Index", "Middle", "Ring", "Pinky"):
                J = [self.j(f"{side}Hand{f}{i}") for i in (1, 2, 3, 4)]
                hand_specs.append(J)
            hand_specs.append([self.j(f"{side}HandThumb{i}") for i in (2, 3, 4)] + [None])

        def hand_fn(x, y, z):
            out = 0.0
            for J in hand_specs:
                pts = [p for p in J if p is not None]
                for k, P in enumerate(pts[1:-1] if len(pts) > 2 else []):
                    d = np.sqrt((x - P[0]) ** 2 + (y - P[1]) ** 2 + (z - P[2]) ** 2)
                    out = out + 0.00045 * np.exp(-((d - 0.009) / 0.0012) ** 2) * (d < 0.014)
                # nail on the distal segment, dorsal (+z)
                A, Bp = pts[-2], pts[-1]
                ax_ = (Bp - A) / np.linalg.norm(Bp - A)
                rel = np.stack(np.broadcast_arrays(x - A[0], y - A[1], z - A[2]), -1)
                tt = rel @ ax_
                L = float(np.linalg.norm(Bp - A))
                perp = rel - tt[..., None] * ax_
                dorsal = perp[..., 2]
                lateral = np.sqrt(np.maximum((perp ** 2).sum(-1) - dorsal ** 2, 0))
                nail = (tt > 0.40 * L) & (tt < L) & (dorsal > 0.004) & (lateral < 0.0062)
                out = out - nail * 0.00045
                ring_ = (tt > 0.38 * L) & (tt < 0.44 * L) & (dorsal > 0.004) & (lateral < 0.0062)
                out = out + ring_ * 0.0004
            n = 0.00010 * fbm(x, y, z, 450.0, 2, 61)
            return out + n

        for s in (1, -1):
            if self.mpfb:
                break
            lo = (min(s * 0.70, s * 1.02), -0.06, 1.33)
            hi = (max(s * 0.70, s * 1.02), 0.13, 1.47)
            D(hand_fn, lo, hi)
        return ops

    # ------------------------------------------------------------------ REGIONS
    def region(self, P):
        P = np.asarray(P)
        x, y, z = P[:, 0], P[:, 1], P[:, 2]
        r = np.full(len(P), TOP, dtype=np.int32)
        r[z < self.HEM_Z] = BOTTOM
        r[z < self.BOOT_Z] = HAIRBOOT
        pc, n = self.collar_plane()
        above_collar = ((x - pc[0]) * n[0] + (y - pc[1]) * n[1] + (z - pc[2]) * n[2]) > 0
        head = (np.abs(x) < 0.14) & above_collar & (z > 1.45)
        r[head] = SKIN
        r[x > self.L_CUFF_X] = SKIN
        r[x < self.R_ROLL_X] = SKIN
        cand = np.nonzero(head & (z > 1.6))[0]
        if len(cand):
            if not hasattr(self, "_hair_prim"):
                self._hair_prim = self.hair()
                self._head_prim = self.head()
            q = P[cand].astype(np.float32)
            dh = self._hair_prim.dist(q[:, 0], q[:, 1], q[:, 2])
            dk = self._head_prim.dist(q[:, 0], q[:, 1], q[:, 2])
            r[cand[dh < dk + 0.0006]] = HAIRBOOT
        return r

    # ------------------------------------------------------------------ COLOURS
    def color(self, P):
        P = np.asarray(P, dtype=np.float64)
        x, y, z = P[:, 0], P[:, 1], P[:, 2]
        reg = self.region(P)
        col = np.zeros((len(P), 3))
        ax = np.abs(x)
        # ---- jacket
        m = reg == TOP
        if m.any():
            c = np.tile(C["jacket"], (m.sum(), 1))
            xm, ym, zm = x[m], y[m], z[m]
            axm = np.abs(xm)
            yoke = (zm > 1.392 - 0.10 * np.clip(axm - 0.12, 0, 1)) & (axm < 0.30)
            side = (axm > 0.105) & (zm < 1.30) & (np.abs(ym - 0.030) < 0.045)
            cuff = (xm > self.L_CUFF_X - 0.027)
            hemb = zm < self.HEM_Z + 0.031
            top_c, a = self.collar_top()
            collar = ((xm - self.COLLAR_C[0]) ** 2 + (ym - self.COLLAR_C[1]) ** 2 < (self.COLLAR_R + 0.012) ** 2) & (zm > 1.44)
            dark = yoke | side | cuff | hemb | collar
            c[dark] = C["jacket_dark"]
            roll = (xm < -0.385)
            c[roll] = C["lining"] * 0.92
            zipm = (np.abs(xm) < 0.0035) & (ym < -0.02) & (zm < 1.536)
            c[zipm] = C["zip"]
            pz = (ym < -0.035) & (np.abs(xm - 0.078) < 0.046) & (np.abs(zm - 1.335 - 0.048) < 0.0018)
            c[pz] = C["zip"]
            logo = (ym < -0.04) & (np.abs(xm + 0.080) < 0.013) & (np.abs(zm - 1.372) < 0.0065)
            c[logo] = C["logo"]
            c *= (1.0 + 0.05 * fbm(xm, ym, zm, 60.0, 2, 71))[:, None]
            col[m] = c
        # ---- trousers
        m = reg == BOTTOM
        if m.any():
            xm, ym, zm = x[m], y[m], z[m]
            c = np.tile(C["pants"], (m.sum(), 1))
            knee = (np.abs(zm - 0.53) < 0.075) & (ym < 0.0)
            c[knee] = C["pants_dark"]
            c *= (1.0 + 0.05 * fbm(xm, ym, zm, 70.0, 2, 73))[:, None]
            col[m] = c
        # ---- skin
        m = reg == SKIN
        if m.any():
            xm, ym, zm = x[m], y[m], z[m]
            axm = np.abs(xm)
            c = np.tile(C["skin"], (m.sum(), 1))
            c *= (1.0 + 0.035 * fbm(xm, ym, zm, 90.0, 2, 81))[:, None]
            # warmth: cheeks / nose / ears slightly redder, under-eye slightly cooler, gentle mottling
            blush = (np.exp(-(((axm - 0.041) / 0.017) ** 2 + ((zm - 1.648) / 0.015) ** 2)) * (ym < -0.04)
                     + 0.8 * np.exp(-((xm / 0.012) ** 2 + ((zm - 1.648) / 0.011) ** 2)) * (ym < -0.08)
                     + 0.7 * np.exp(-(((axm - 0.079) / 0.010) ** 2 + ((zm - 1.674) / 0.026) ** 2 + ((ym - 0.014) / 0.022) ** 2))
                     + 0.25 * np.exp(-((xm / 0.02) ** 2 + ((zm - 1.590) / 0.012) ** 2)) * (ym < -0.06))
            blush = np.clip(blush, 0, 1)
            c = c * (1 - 0.40 * blush[:, None]) + C["blush"] * 0.40 * blush[:, None]
            und = np.exp(-(((axm - 0.031) / 0.013) ** 2 + ((zm - 1.6705) / 0.0045) ** 2)) * (ym < -0.05)
            c = c * (1 - 0.30 * und[:, None]) + C["undereye"] * 0.30 * und[:, None]
            mott = fbm(xm, ym, zm, 260.0, 2, 83)
            c = c * (1 - 0.10 * np.clip(mott, 0, 1)[:, None]) + C["warm"] * 0.10 * np.clip(mott, 0, 1)[:, None]
            # lips
            lipd = np.sqrt((xm / 0.0215) ** 2 + ((zm - (self.MZ - 0.0003)) / 0.0105) ** 2)
            lip = smoothstep(1.03, 0.90, lipd) * (ym < -0.072) * 0.85
            c = c * (1 - lip[:, None]) + C["lips"] * lip[:, None]
            mline = np.exp(-((zm - self.MZ) / 0.0009) ** 2) * smoothstep(0.023, 0.017, axm) * (ym < -0.07)
            c = c * (1 - 0.62 * mline[:, None])
            # brows
            bz = 1.7045 + 0.004 * np.sin(np.clip((axm - 0.012) / 0.045, 0, 1) * math.pi) - 0.002 * (axm > 0.045)
            bw = 0.0042 - 0.0020 * np.clip((axm - 0.012) / 0.045, 0, 1)
            brow = smoothstep(bw + 0.0012, bw - 0.0010, np.abs(zm - bz)) * smoothstep(0.008, 0.012, axm) * smoothstep(0.059, 0.052, axm) * (ym < -0.055)
            brow *= 0.80 + 0.20 * np.sin(axm * 2 * math.pi / 0.0014 + zm * 2000)
            brow *= 0.92
            c = c * (1 - brow[:, None]) + C["brow"] * brow[:, None]
            # eyes
            for s in (1, -1):
                E = np.array([s * self.EYE[0], self.EYE[1], self.EYE[2]])
                rel = np.stack([xm, ym, zm], 1) - E
                r = np.linalg.norm(rel, axis=1)
                on = r < self.EYE_R + 0.0006
                gaze = np.array([-s * 0.05, -1.0, -0.035])
                gaze /= np.linalg.norm(gaze)
                cosang = (rel @ gaze) / np.maximum(r, 1e-6)
                ang = np.arccos(np.clip(cosang, -1, 1))
                ce = np.tile(C["sclera"], (len(xm), 1))
                iris = ang < 0.48
                rim = (ang > 0.42) & (ang < 0.48)
                pupil = ang < 0.19
                iv = (1.0 + 0.18 * np.sin(np.arctan2(rel[:, 2], rel[:, 0]) * 23))[:, None]
                ce[iris] = (C["iris"] * iv)[iris]
                ce[rim] = C["iris_rim"]
                ce[pupil] = C["pupil"]
                # soft shadow of the lids on the white
                ce *= (0.85 + 0.15 * smoothstep(0.75, 0.3, ang))[:, None]
                c[on] = ce[on]
            # nails
            col[m] = c
        # nails (hands, dorsal tips)
        m = (reg == SKIN) & (ax > 0.93) & (z > 1.4385)
        col[m] = col[m] * 0.6 + C["nail"] * 0.4
        # ---- hair & boots
        m = (reg == HAIRBOOT) & (z > 1.0)
        if m.any():
            xm, ym, zm = x[m], y[m], z[m]
            cx, cy = 0.020, 0.040
            phi = np.arctan2(ym - cy, xm - cx)
            rr = np.sqrt((xm - cx) ** 2 + (ym - cy) ** 2)
            w = fbm(xm, ym, zm, 35.0, 2, 41)
            w2 = fbm(xm, ym, zm, 70.0, 2, 43)
            strand = 0.5 + 0.5 * np.sin(phi * 150 + w * 8.0 + w2 * 4.0 + rr * 88.0)
            clump = 0.5 + 0.5 * np.sin(phi * 14 + w * 6.0 + rr * 22.0)
            t = (0.55 * strand + 0.45 * clump)[:, None]
            col[m] = C["hair_dark"] * (1 - t) + C["hair"] * t * 1.15
        m = (reg == HAIRBOOT) & (z <= 1.0)
        if m.any():
            xm, ym, zm = x[m], y[m], z[m]
            s = np.sign(xm)
            lx = xm - s * 0.095
            c = np.tile(C["boot"], (m.sum(), 1))
            c *= (1.0 + 0.07 * fbm(xm, ym, zm, 80.0, 2, 91))[:, None]
            toe = (ym < -0.168 + 0.030 * (lx / 0.05) ** 2) & (zm < 0.075)
            c[toe] = C["boot_dark"]
            heelcap = (ym > 0.045) & (zm < 0.085)
            c[heelcap] = C["boot_dark"]
            collar = zm > 0.163
            c[collar] = C["boot_dark"]
            sole = zm < 0.0345
            c[sole] = C["sole"]
            lm = (np.abs(lx) < 0.020) & (ym > -0.125) & (ym < 0.02) & (zm > 0.06)
            ph_ = np.mod((ym + 0.125) / 0.019, 1.0)
            lace = lm & (np.abs(ph_ - 0.5) < 0.17) & (np.abs(lx) < 0.0175)
            c[lace] = C["lace"]
            eye_ = lm & (np.abs(np.abs(lx) - 0.0195) < 0.0022) & (np.abs(ph_ - 0.5) < 0.12)
            c[eye_] = C["zip"]
            col[m] = c
        # clean collar/neck boundary: blend across the collar plane by signed distance (no ragged vertex steps)
        pc, pn = self.collar_plane()
        pd = (x - pc[0]) * pn[0] + (y - pc[1]) * pn[1] + (z - pc[2]) * pn[2]
        cn = (np.abs(pd) < 0.0035) & (np.abs(x) < 0.14) & (z > 1.45) & (z < 1.60)
        if cn.any():
            t = smoothstep(-0.0016, 0.0016, pd[cn])[:, None]
            skin = C["skin"] * (1.0 + 0.035 * fbm(x[cn], y[cn], z[cn], 90.0, 2, 81))[:, None]
            col[cn] = C["jacket_dark"] * 0.92 * (1 - t) + skin * t
        # soft hairline: thin hair roots over the skin just below, slightly lighter hair tips just above
        zh = self.hairline(x, y)
        near = (np.abs(x) < 0.11) & (z > 1.60) & (np.abs(z - zh) < 0.008) & ((reg == SKIN) | (reg == HAIRBOOT))
        if near.any():
            t = smoothstep(-0.0045, 0.0045, (z - zh)[near])[:, None]
            skin = C["skin"] * 0.93
            hair = C["hair"] * 0.95
            cur = col[near]
            mix = skin * (1 - t) + hair * t
            col[near] = np.where((reg[near] == SKIN)[:, None], cur * (1 - 0.45 * t) + mix * 0.45 * t,
                                 cur * 0.85 + (C["hair"] * 0.9) * 0.15)
        return np.clip(col, 0, 1)

    # ------------------------------------------------------------------ bisect planes for crisp material borders
    def bisect_planes(self):
        pc, n = self.collar_plane()
        return [
            ((0, 0, self.HEM_Z), (0, 0, 1)),
            ((0, 0, self.BOOT_Z), (0, 0, 1)),
            ((self.L_CUFF_X, 0, 0), (1, 0, 0)),
            ((self.R_ROLL_X, 0, 0), (1, 0, 0)),
            (tuple(pc), tuple(n)),
        ]
