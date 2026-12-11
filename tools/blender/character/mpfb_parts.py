"""Fit the MPFB (MakeHuman) base human onto the Mixamo rig of Character.fbx and cut out the parts
the hiker uses: head + neck (with eyes, teeth, tongue, brow/lash cards for baking), the left hand
(emerging from the jacket cuff) and the bare right forearm + hand (emerging from the rolled sleeve).

MPFB space: the A-posed MPFB human as saved by mpfb_stage.py (metres, Z up, faces -Y).
Our space:  Blender world after importing Character.fbx (metres, Z up, faces -Y).

Head/neck use one similarity transform (keeps facial proportions). Arms/hands use linear blend
skinning with per-bone affine maps (rotation + stretch along the bone) so MPFB fingers land on the
Mixamo finger joints in T-pose.
"""
import math
import bpy
import bmesh
import numpy as np
from mathutils import Vector, Matrix

HEAD_CHAIN_ROOTS = ("neck01",)
HEAD_EXTRA_SCALE = 1.07        # light stylisation: a slightly larger head reads friendlier in VR
HEAD_LIFT = 0.012
FOREARM_RHO = {"lowerarm01": 1.03, "lowerarm02": 1.28}   # elbow side / wrist side radial scale              # lengthen the neck a little so the chin clears the jacket collar


# ------------------------------------------------------------------ io
def load_mpfb(path):
    names = ["MPFB_Body", "MPFB_Eyes", "MPFB_Eyebrows", "MPFB_Eyelashes", "MPFB_Teeth", "MPFB_Tongue", "MPFB_Rig"]
    with bpy.data.libraries.load(path, link=False) as (src, dst):
        dst.objects = [n for n in src.objects if n in names]
    out = {}
    for o in dst.objects:
        bpy.context.scene.collection.objects.link(o)
        out[o.name] = o
    rig = out["MPFB_Rig"]
    for pb in rig.pose.bones:
        pb.matrix_basis = Matrix.Identity(4)
    bpy.context.view_layer.update()
    return out


def rest_coords(ob):
    co = np.empty(len(ob.data.vertices) * 3, dtype=np.float32)
    ob.data.vertices.foreach_get("co", co)
    co = co.reshape(-1, 3).astype(np.float64)
    M = np.array(ob.matrix_world)
    return co @ M[:3, :3].T + M[:3, 3]


def evaluated_coords(ob):
    dg = bpy.context.evaluated_depsgraph_get()
    ev = ob.evaluated_get(dg)
    me = ev.to_mesh()
    co = np.empty(len(me.vertices) * 3, dtype=np.float32)
    me.vertices.foreach_get("co", co)
    ev.to_mesh_clear()
    co = co.reshape(-1, 3).astype(np.float64)
    M = np.array(ob.matrix_world)
    return co @ M[:3, :3].T + M[:3, 3]


def weight_matrix(ob, bone_names):
    idx = {n: i for i, n in enumerate(bone_names)}
    gmap = {g.index: idx.get(g.name, -1) for g in ob.vertex_groups}
    W = np.zeros((len(ob.data.vertices), len(bone_names)))
    for v in ob.data.vertices:
        for g in v.groups:
            j = gmap.get(g.group, -1)
            if j >= 0:
                W[v.index, j] += g.weight
    return W


def bone_world(rig, name):
    b = rig.data.bones[name]
    M = rig.matrix_world
    return np.array(M @ b.head_local), np.array(M @ b.tail_local)


def descendants(rig, root):
    out = []
    stack = [rig.data.bones[root]]
    while stack:
        b = stack.pop()
        out.append(b.name)
        stack.extend(b.children)
    return out


# ------------------------------------------------------------------ maths
def rot_between(a, b):
    a = a / np.linalg.norm(a)
    b = b / np.linalg.norm(b)
    v = np.cross(a, b)
    c = float(np.dot(a, b))
    if c < -0.999999:
        ax = np.cross(a, [1, 0, 0])
        if np.linalg.norm(ax) < 1e-6:
            ax = np.cross(a, [0, 1, 0])
        ax /= np.linalg.norm(ax)
        return 2 * np.outer(ax, ax) - np.eye(3)
    K = np.array([[0, -v[2], v[1]], [v[2], 0, -v[0]], [-v[1], v[0], 0]])
    return np.eye(3) + K + K @ K * (1.0 / (1.0 + c))


def frame(x_axis, y_hint):
    x = x_axis / np.linalg.norm(x_axis)
    z = np.cross(x, y_hint)
    z /= np.linalg.norm(z)
    y = np.cross(z, x)
    return np.stack([x, y, z], 1)


# ------------------------------------------------------------------ fitting
class Fitter:
    def __init__(self, rig, mix):
        """rig: MPFB armature object; mix(name) -> (head, tail) of a Mixamo bone (our world space)."""
        self.rig = rig
        self.mix = mix
        self.maps = {}          # mpfb bone -> (h_r, h_t, A)
        self._head_similarity()
        for s, S, side in ((1, "L", "Left"), (-1, "R", "Right")):
            self._arm(S, side)

    # head + neck: similarity from (neck base, head joint)
    def _head_similarity(self):
        n0, _ = bone_world(self.rig, "neck01")
        h0, h1 = bone_world(self.rig, "head")
        m_n0 = self.mix("Neck")[0]
        m_h0 = self.mix("Head")[0]
        v_r = h0 - n0
        v_t = m_h0 - m_n0
        R = rot_between(v_r, v_t)
        # keep the face looking straight ahead: remove any yaw/roll the 2-point fit introduced
        s = np.linalg.norm(v_t) / np.linalg.norm(v_r) * HEAD_EXTRA_SCALE
        self.head_R, self.head_s = R, s
        self.head_src, self.head_dst = h0, m_h0 + np.array([0.0, 0.0, HEAD_LIFT])
        self.head_A = s * R

    def head_map(self, P):
        return self.head_dst + (P - self.head_src) @ self.head_A.T

    def head_vec(self, D):
        return D @ self.head_A.T

    def _arm(self, S, side):
        rig, mix = self.rig, self.mix
        bw = lambda n: bone_world(rig, n)
        u1h, u1t = bw(f"upperarm01.{S}")
        u2h, u2t = bw(f"upperarm02.{S}")
        l1h, l1t = bw(f"lowerarm01.{S}")
        l2h, l2t = bw(f"lowerarm02.{S}")
        wh, wt = bw(f"wrist.{S}")
        A_h, A_t = mix(f"{side}Arm")
        F_h, F_t = mix(f"{side}ForeArm")
        H_h, _ = mix(f"{side}Hand")
        # split upper/lower arm proportionally
        fu = np.linalg.norm(u1t - u1h) / (np.linalg.norm(u1t - u1h) + np.linalg.norm(u2t - u2h))
        fl = np.linalg.norm(l1t - l1h) / (np.linalg.norm(l1t - l1h) + np.linalg.norm(l2t - l2h))
        tgt = {
            f"upperarm01.{S}": (A_h, A_h + fu * (A_t - A_h)),
            f"upperarm02.{S}": (A_h + fu * (A_t - A_h), A_t),
            f"lowerarm01.{S}": (F_h, F_h + fl * (H_h - F_h)),
            f"lowerarm02.{S}": (F_h + fl * (H_h - F_h), H_h),
        }
        # hand frame: wrist -> middle knuckle, index knuckle -> pinky knuckle
        mk_r = bw(f"finger3-1.{S}")[0]
        ik_r, pk_r = bw(f"finger2-1.{S}")[0], bw(f"finger5-1.{S}")[0]
        mk_t = mix(f"{side}HandMiddle1")[0]
        ik_t, pk_t = mix(f"{side}HandIndex1")[0], mix(f"{side}HandPinky1")[0]
        Fr = frame(mk_r - wh, pk_r - ik_r)
        Ft = frame(mk_t - H_h, pk_t - ik_t)
        R_hand = Ft @ Fr.T
        k_hand = np.linalg.norm(mk_t - H_h) / np.linalg.norm(mk_r - wh)
        rho_hand = k_hand ** 0.55
        # arm chain (minimal rotations, chained roll)
        R_par = np.eye(3)
        for b in (f"upperarm01.{S}", f"upperarm02.{S}", f"lowerarm01.{S}", f"lowerarm02.{S}"):
            h_r, t_r = bw(b)
            h_t, t_t = tgt[b]
            d_r = t_r - h_r
            R = rot_between(R_par @ d_r, t_t - h_t) @ R_par
            # forearm a touch fuller (splint target radius ~0.035-0.047 m on the bare right arm)
            rho = FOREARM_RHO.get(b.split(".")[0], 1.0)
            self._add(b, h_r, h_t, R, d_r, np.linalg.norm(t_t - h_t) / np.linalg.norm(d_r), rho)
            R_par = R
        # wrist + metacarpals: hand frame, scaled
        self._add(f"wrist.{S}", wh, H_h, R_hand, wt - wh, k_hand, rho_hand)
        fingers = {2: "Index", 3: "Middle", 4: "Ring", 5: "Pinky"}
        for i, fn in fingers.items():
            mc = f"metacarpal{i - 1}.{S}"
            mh, mt = bw(mc)
            kn_t = mix(f"{side}Hand{fn}1")[0]
            h_t = H_h + R_hand @ (mh - wh) * k_hand
            R = rot_between(R_hand @ (mt - mh), kn_t - h_t) @ R_hand
            self._add(mc, mh, h_t, R, mt - mh, np.linalg.norm(kn_t - h_t) / np.linalg.norm(mt - mh), rho_hand)
            R_par = R
            for j in (1, 2, 3):
                b = f"finger{i}-{j}.{S}"
                h_r, t_r = bw(b)
                h_t = mix(f"{side}Hand{fn}{j}")[0]
                t_t = mix(f"{side}Hand{fn}{j + 1}")[0]
                R = rot_between(R_par @ (t_r - h_r), t_t - h_t) @ R_par
                self._add(b, h_r, h_t, R, t_r - h_r, np.linalg.norm(t_t - h_t) / np.linalg.norm(t_r - h_r), rho_hand)
                R_par = R
        R_par = R_hand
        for j in (1, 2, 3):
            b = f"finger1-{j}.{S}"
            h_r, t_r = bw(b)
            h_t = mix(f"{side}HandThumb{j}")[0]
            t_t = mix(f"{side}HandThumb{j + 1}")[0]
            R = rot_between(R_par @ (t_r - h_r), t_t - h_t) @ R_par
            self._add(b, h_r, h_t, R, t_r - h_r, np.linalg.norm(t_t - h_t) / np.linalg.norm(t_r - h_r), rho_hand)
            R_par = R

    def _add(self, b, h_r, h_t, R, d_r, L, rho):
        d = d_r / np.linalg.norm(d_r)
        S = np.eye(3) + (L - 1) * np.outer(d, d) + (rho - 1) * (np.eye(3) - np.outer(d, d))
        self.maps[b] = (np.asarray(h_r), np.asarray(h_t), R @ S)

    def lbs(self, P, ob):
        names = list(self.maps.keys())
        W = weight_matrix(ob, names)
        tot = W.sum(1)
        out = np.zeros_like(P)
        for j, n in enumerate(names):
            w = W[:, j]
            nz = w > 0
            if not nz.any():
                continue
            h_r, h_t, A = self.maps[n]
            out[nz] += w[nz, None] * (h_t + (P[nz] - h_r) @ A.T)
        ok = tot > 1e-6
        out[ok] /= tot[ok, None]
        return out, tot

    def lbs_vec(self, P, D, ob):
        names = list(self.maps.keys())
        W = weight_matrix(ob, names)
        tot = np.maximum(W.sum(1), 1e-9)
        out = np.zeros_like(D)
        for j, n in enumerate(names):
            w = W[:, j]
            nz = w > 0
            if nz.any():
                out[nz] += w[nz, None] * (D[nz] @ self.maps[n][2].T)
        return out / tot[:, None]


# ------------------------------------------------------------------ mesh helpers
def submesh(name, src_ob, coords, face_mask, keep_uv=True, keep_groups=True):
    """New object with the faces of src_ob selected by face_mask, vertices at `coords`."""
    me = src_ob.data.copy()
    ob = bpy.data.objects.new(name, me)
    bpy.context.scene.collection.objects.link(ob)
    for g in src_ob.vertex_groups:
        ob.vertex_groups.new(name=g.name)
    me.vertices.foreach_set("co", np.asarray(coords, dtype=np.float32).ravel())
    bm = bmesh.new()
    bm.from_mesh(me)
    bm.faces.ensure_lookup_table()
    kill = [f for f in bm.faces if not face_mask[f.index]]
    bmesh.ops.delete(bm, geom=kill, context='FACES')
    loose = [v for v in bm.verts if not v.link_faces]
    bmesh.ops.delete(bm, geom=loose, context='VERTS')
    bm.to_mesh(me)
    bm.free()
    me.update()
    return ob


def face_vertex_all(me, vmask):
    n = len(me.polygons)
    out = np.zeros(n, dtype=bool)
    for p in me.polygons:
        out[p.index] = all(vmask[i] for i in p.vertices)
    return out


def face_vertex_any(me, vmask):
    out = np.zeros(len(me.polygons), dtype=bool)
    for p in me.polygons:
        out[p.index] = any(vmask[i] for i in p.vertices)
    return out
