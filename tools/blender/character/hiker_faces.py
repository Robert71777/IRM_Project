"""Facial shape keys for the MPFB head: expressions (Pain, Relief, Blink) and lip-sync visemes
(Rhubarb A-H + JawOpen).

Each shape = MakeHuman face-rig pose (jaw, eyelids, tongue - evaluated through MPFB's own weights)
+ procedural soft-tissue fields (lips, corners, cheeks, brows) keyed to landmarks measured on the
MPFB mesh. Everything is computed in MPFB space on the full-resolution meshes; build_mpfb maps the
deltas into our space and transfers them to the decimated mesh.
"""
import math
import numpy as np
import bpy

# ------------------------------------------------------------------ landmarks
class Landmarks:
    def __init__(self, parts, rest, weights):
        body = parts["MPFB_Body"]
        P = rest["MPFB_Body"]
        me = body.data
        lips_mat = [i for i, m in enumerate(me.materials) if m and "lips" in m.name.lower()]
        mi = np.empty(len(me.polygons), dtype=np.int32)
        me.polygons.foreach_get("material_index", mi)
        lipv = set()
        for p in me.polygons:
            if mi[p.index] in lips_mat:
                lipv.update(p.vertices)
        self.lips = np.zeros(len(P), dtype=bool)
        self.lips[list(lipv)] = True
        L = P[self.lips]
        self.jaw_w = weights["jaw"]
        self.corner_L = L[np.argmax(L[:, 0])]
        self.corner_R = L[np.argmin(L[:, 0])]
        front = L[np.abs(L[:, 0]) < 0.004]
        self.mouth_c = np.array([0.0, front[:, 1].min() + 0.004, 0.5 * (self.corner_L[2] + self.corner_R[2])])
        up = self.lips & (self.jaw_w < 0.5)
        lo = self.lips & (self.jaw_w >= 0.5)
        self.upper = up
        self.lower = lo
        def centre(mask, fallback_dz):
            Q = P[mask]
            if len(Q) == 0:
                return self.mouth_c + np.array([0, 0, fallback_dz])
            k = np.argsort(np.abs(Q[:, 0]))[:12]
            return Q[k].mean(0)
        self.upper_c = centre(up, 0.005)
        self.lower_c = centre(lo, -0.006)
        if not lo.any():
            # no jaw-weighted lip verts: split the lips at the mouth line instead
            self.lower = self.lips & (P[:, 2] < self.mouth_c[2])
            self.upper = self.lips & ~self.lower
            self.lower_c = centre(self.lower, -0.006)
            self.upper_c = centre(self.upper, 0.005)
        self.mouth_w = float(self.corner_L[0] - self.corner_R[0])
        rig = parts["MPFB_Rig"]
        M = rig.matrix_world
        self.eye_L = np.array(M @ rig.data.bones["eye.L"].head_local)
        self.eye_R = np.array(M @ rig.data.bones["eye.R"].head_local)
        B = rest["MPFB_Eyebrows"]
        self.brow_in_L = B[(B[:, 0] > 0)][np.argmin(B[B[:, 0] > 0][:, 0])]
        self.brow_out_L = B[(B[:, 0] > 0)][np.argmax(B[B[:, 0] > 0][:, 0])]
        self.brow_mid_L = 0.5 * (self.brow_in_L + self.brow_out_L) + np.array([0, 0, 0.002])
        self.chin = P[(np.abs(P[:, 0]) < 0.004) & (self.jaw_w > 0.8)]
        self.chin = self.chin[np.argmin(self.chin[:, 2])] if len(self.chin) else self.lower_c - np.array([0, 0, 0.04])
        self.face_front_y = float(P[(np.abs(P[:, 0]) < 0.05) & (P[:, 2] > self.mouth_c[2]) & (P[:, 2] < self.eye_L[2])][:, 1].min())

    def report(self):
        return {"mouth_width": round(self.mouth_w, 4), "mouth_c": self.mouth_c.round(4).tolist(),
                "eye_L": self.eye_L.round(4).tolist(), "chin": self.chin.round(4).tolist()}


def gauss(P, c, R):
    d2 = ((P - np.asarray(c)) ** 2).sum(1)
    return np.exp(-d2 / (R * R)) * (d2 < (2.6 * R) ** 2)


def smoothstep(e0, e1, x):
    t = np.clip((x - e0) / (e1 - e0), 0.0, 1.0)
    return t * t * (3 - 2 * t)


# ------------------------------------------------------------------ rig poses
def pose_rig(rig, pose):
    for pb in rig.pose.bones:
        pb.rotation_mode = 'XYZ'
        pb.rotation_euler = (0, 0, 0)
        pb.location = (0, 0, 0)
    for b, rot in pose.items():
        pb = rig.pose.bones.get(b)
        if pb is None:
            continue
        pb.rotation_euler = tuple(math.radians(a) for a in rot)
    bpy.context.view_layer.update()


def jaw_matrix(rig):
    """4x4 world transform a vertex fully weighted to the jaw undergoes in the current pose."""
    pb = rig.pose.bones["jaw"]
    b = rig.data.bones["jaw"]
    M = np.array(rig.matrix_world) @ np.array(pb.matrix) @ np.linalg.inv(np.array(b.matrix_local)) @ np.linalg.inv(np.array(rig.matrix_world))
    return M


# ------------------------------------------------------------------ shape recipes
# bone rotations in degrees (local XYZ euler). Jaw: +X opens. orbicularis03: -X closes upper lid;
# orbicularis04: +X raises lower lid.
def lids(up, lo):
    return {"orbicularis03.L": (up, 0, 0), "orbicularis03.R": (up, 0, 0),
            "orbicularis04.L": (lo, 0, 0), "orbicularis04.R": (lo, 0, 0)}


def jaw(deg):
    return {"jaw": (deg, 0, 0)}


def tongue_up(deg):
    return {"tongue01": (-deg * 0.3, 0, 0), "tongue02": (-deg * 0.5, 0, 0), "tongue03": (-deg, 0, 0), "tongue04": (-deg, 0, 0)}


class FaceShapes:
    def __init__(self, parts, rest, weights, lm, jaw_deg_12mm):
        self.parts, self.rest, self.W, self.lm = parts, rest, weights, lm
        self.jaw12 = jaw_deg_12mm

    # procedural fields on the body (MPFB space) -------------------------------------------
    def soft(self, P, kind, amt=1.0):
        lm = self.lm
        d = np.zeros_like(P)
        face = smoothstep(lm.face_front_y + 0.075, lm.face_front_y + 0.045, P[:, 1])
        mw = lm.mouth_w
        cL, cR = lm.corner_L, lm.corner_R
        mc = lm.mouth_c
        up, lo = lm.upper.astype(float), lm.lower.astype(float)
        # skin around the mouth (orbicularis oris region), weighted
        peri = gauss(P, mc, 0.026) * face
        above = smoothstep(mc[2] - 0.002, mc[2] + 0.002, P[:, 2])
        below = 1.0 - above

        def corners(dx, dy, dz, R=0.011):
            for c, s in ((cL, 1), (cR, -1)):
                w = gauss(P, c, R) * face
                d[:] += w[:, None] * np.array([s * dx, dy, dz])

        if kind == "press":          # lips pressed / rolled in (M/B/P, Pain): mostly backwards, tiny vertical
            d[:, 1] += peri * 0.0011 * amt
            d[:, 2] += (-0.0002 * above + 0.0003 * below) * gauss(P, mc, 0.016) * face * amt
        elif kind == "spread":       # corners pulled wide (EE / smile)
            corners(0.0022 * amt, 0.0010 * amt, 0.0)
        elif kind == "part":         # lips part slightly
            d[:, 2] += (0.0012 * above - 0.0010 * below) * gauss(P, mc, 0.015) * face * amt
        elif kind in ("round", "pucker"):   # rounded (AO/OW) / small pucker (UW/W)
            # mouth-shaped falloff that reaches the corners (flat across the lips, soft outside)
            w = (np.exp(-(P[:, 0] / (0.62 * mw)) ** 4) * np.exp(-((P[:, 2] - mc[2]) / 0.017) ** 2)
                 * np.exp(-((P[:, 1] - mc[1]) / 0.030) ** 2) * face)
            k = (0.30, 0.0035, 0.0) if kind == "round" else (0.46, 0.0062, 0.0009)
            d[:, 0] += -P[:, 0] * k[0] * w * amt
            d[:, 1] += -k[1] * w * amt
            d[:, 2] += (k[2] * above - k[2] * below) * w * amt
        elif kind == "fv":           # lower lip tucked under the upper teeth
            w = gauss(P, lm.lower_c, 0.013) * face * below
            d[:, 1] += 0.0042 * w * amt
            d[:, 2] += 0.0026 * w * amt
            d[:, 2] += 0.0009 * gauss(P, lm.upper_c, 0.012) * above * face * amt
        elif kind == "smile":        # closed-mouth smile
            corners(0.0024 * amt, 0.0016 * amt, 0.0036 * amt)
            for e, s in ((lm.eye_L, 1), (lm.eye_R, -1)):
                ck = np.array([s * (abs(e[0]) + 0.012), e[1] + 0.012, e[2] - 0.030])
                d[:] += (gauss(P, ck, 0.016) * face)[:, None] * np.array([s * 0.0004, -0.0007, 0.0020]) * amt
        elif kind == "frown":        # corners down, chin raised (pain)
            corners(0.0012 * amt, 0.0010 * amt, -0.0028 * amt)
            d[:, 2] += gauss(P, lm.chin + np.array([0, -0.004, 0.012]), 0.016) * face * 0.0015 * amt
            for e, s in ((lm.eye_L, 1), (lm.eye_R, -1)):
                ck = np.array([s * (abs(e[0]) + 0.010), e[1] + 0.010, e[2] - 0.028])
                d[:] += (gauss(P, ck, 0.015) * face)[:, None] * np.array([0.0, -0.0005, 0.0015]) * amt
                nose = np.array([s * 0.012, e[1] - 0.010, e[2] - 0.012])
                d[:] += (gauss(P, nose, 0.008) * face)[:, None] * np.array([0.0, -0.0003, 0.0012]) * amt
        elif kind == "brows_pain":   # inner brows up and together, corrugator bunching
            for s, bi, bo in ((1, lm.brow_in_L, lm.brow_out_L), (-1, lm.brow_in_L * [-1, 1, 1], lm.brow_out_L * [-1, 1, 1])):
                d[:] += (gauss(P, bi, 0.011) * face)[:, None] * np.array([-s * 0.0026, -0.0004, 0.0034]) * amt
                d[:] += (gauss(P, bo, 0.010) * face)[:, None] * np.array([0.0, 0.0, -0.0010]) * amt
            mid = np.array([0.0, lm.brow_in_L[1] - 0.002, lm.brow_in_L[2] - 0.004])
            d[:] += (gauss(P, mid, 0.007) * face)[:, None] * np.array([0.0, 0.0008, 0.0010]) * amt
        elif kind == "brows_relax":
            for s, bi in ((1, lm.brow_in_L), (-1, lm.brow_in_L * [-1, 1, 1])):
                d[:] += (gauss(P, bi, 0.012) * face)[:, None] * np.array([0.0, 0.0, -0.0006]) * amt
        return d

    # -----------------------------------------------------------------------------------
    def recipes(self):
        j = self.jaw12            # degrees giving ~12 mm chin drop
        return {
            "Blink":    ({**lids(-31, 9)}, []),
            "Pain":     ({**lids(-14, 8)}, [("press", 0.55), ("frown", 1.25), ("brows_pain", 1.3)]),
            "Relief":   ({**lids(-5, 4)}, [("smile", 1.25), ("brows_relax", 1.0)]),
            "JawOpen":  ({**jaw(j)}, []),
            "Viseme_A": ({}, [("press", 1.4)]),
            "Viseme_B": ({**jaw(j * 0.35)}, [("spread", 1.0), ("part", 0.8)]),
            "Viseme_C": ({**jaw(j * 1.15)}, [("spread", 0.4), ("part", 0.6)]),
            "Viseme_D": ({**jaw(j * 1.90)}, [("part", 1.0)]),
            "Viseme_E": ({**jaw(j * 1.00)}, [("round", 1.0)]),
            "Viseme_F": ({**jaw(j * 0.35)}, [("pucker", 1.0)]),
            "Viseme_G": ({**jaw(j * 0.30)}, [("fv", 1.0)]),
            "Viseme_H": ({**jaw(j * 1.10), **tongue_up(30)}, [("part", 0.6)]),
        }


def calibrate_jaw(parts, rest, lm, target=0.012):
    """Find the jaw angle (deg) that moves the front of the chin (pogonion) by `target` metres."""
    rig = parts["MPFB_Rig"]
    body = parts["MPFB_Body"]
    import mpfb_parts as mp
    P = rest["MPFB_Body"]
    cand = np.nonzero((np.abs(P[:, 0]) < 0.004) & (lm.jaw_w > 0.8) & (P[:, 2] < lm.mouth_c[2] - 0.02))[0]
    ci = cand[np.argmin(P[cand, 1])] if len(cand) else int(np.argmin(((P - lm.chin) ** 2).sum(1)))
    lm.pogonion = P[ci]
    best = 7.0
    for deg in np.linspace(1, 20, 77):
        pose_rig(rig, jaw(deg))
        disp = np.linalg.norm(mp.evaluated_coords(body)[ci] - P[ci])
        if disp >= target:
            best = float(deg)
            break
    pose_rig(rig, {})
    return best


def compute_deltas(parts, rest, fs, names_mesh):
    """Return {shape: {obj_name: delta (N,3)}} in MPFB space."""
    import mpfb_parts as mp
    rig = parts["MPFB_Rig"]
    out = {}
    for shape, (pose, fields) in fs.recipes().items():
        pose_rig(rig, pose)
        jm = jaw_matrix(rig)
        res = {}
        for n in names_mesh:
            ev = mp.evaluated_coords(parts[n])
            res[n] = ev - rest[n]
        Pb = rest["MPFB_Body"]
        for kind, amt in fields:
            res["MPFB_Body"] = res["MPFB_Body"] + fs.soft(Pb, kind, amt)
        res["__jaw__"] = jm
        out[shape] = res
    pose_rig(rig, {})
    return out
