"""MPFB build path: SDF-sculpted clothed body + MPFB (MakeHuman) head/neck/hands, one skinned mesh.

Called from build_hiker.py when an MPFB base .blend (made by mpfb_stage.py) is available.
"""
import os
import math
import json
import bpy
import bmesh
import numpy as np
from mathutils import Vector, Matrix
from mathutils.bvhtree import BVHTree
from mathutils.kdtree import KDTree

import sdf_core as sdf
import hiker_design as hd
import blender_util as bu
import build_pipeline as bp
import mpfb_parts as mp
import hiker_faces as hf
import montage
from blender_util import log

G = bp.G

TARGETS = {"body": 9000, "head": 5100, "handL": 720, "armR": 1000, "teeth": 600, "tongue": 140, "hair": 1150}
SHAPES = ["Pain", "Relief", "Blink", "BreathIn", "JawOpen",
          "Viseme_A", "Viseme_B", "Viseme_C", "Viseme_D", "Viseme_E", "Viseme_F", "Viseme_G", "Viseme_H"]
MPFB_MESHES = ["MPFB_Body", "MPFB_Eyes", "MPFB_Teeth", "MPFB_Tongue", "MPFB_Eyebrows", "MPFB_Eyelashes"]
SKIN_FLAT = "#D9A88F"


def stamp(m):
    G["stamp"](m)


# ====================================================================== generic helpers
def copy_object(src, name, coords=None):
    me = src.data.copy()
    ob = bpy.data.objects.new(name, me)
    bpy.context.scene.collection.objects.link(ob)
    for g in src.vertex_groups:
        ob.vertex_groups.new(name=g.name)
    if coords is not None:
        me.vertices.foreach_set("co", np.asarray(coords, dtype=np.float32).ravel())
        me.update()
    return ob


def triangulate(ob):
    bm = bmesh.new()
    bm.from_mesh(ob.data)
    bmesh.ops.triangulate(bm, faces=bm.faces[:], quad_method='BEAUTY', ngon_method='BEAUTY')
    bm.to_mesh(ob.data)
    bm.free()
    ob.data.update()


def decimate_to(ob, target, importance=None, symmetry=False, factor=2.0):
    cur = bu.tri_count(ob)
    if cur <= target:
        triangulate(ob)
        return cur
    if importance is not None:
        if "dw" in ob.vertex_groups:
            ob.vertex_groups.remove(ob.vertex_groups["dw"])
        bp.add_weight_group(ob, "dw", importance)
    ratio = target / cur
    best = None
    for attempt in range(3):
        tmp = ob.copy()
        tmp.data = ob.data.copy()
        bpy.context.scene.collection.objects.link(tmp)
        mod = tmp.modifiers.new("Dec", 'DECIMATE')
        mod.decimate_type = 'COLLAPSE'
        mod.ratio = min(1.0, ratio)
        mod.use_collapse_triangulate = True
        if symmetry:
            mod.use_symmetry = True
            mod.symmetry_axis = 'X'
        if importance is not None:
            mod.vertex_group = "dw"
            mod.invert_vertex_group = True
            mod.vertex_group_factor = factor
        bpy.context.view_layer.update()
        bu.apply_modifiers_eval(tmp)
        got = bu.tri_count(tmp)
        if best is not None:
            bpy.data.objects.remove(best)
        best = tmp
        if abs(got - target) / target < 0.04:
            break
        ratio *= target / max(got, 1)
    old = ob.data
    ob.data = best.data
    bpy.data.objects.remove(best)
    bpy.data.meshes.remove(old)
    if "dw" in ob.vertex_groups:
        ob.vertex_groups.remove(ob.vertex_groups["dw"])
    triangulate(ob)
    return bu.tri_count(ob)


def set_point_attr(ob, name, data):
    me = ob.data
    if name in me.attributes:
        me.attributes.remove(me.attributes[name])
    data = np.asarray(data, dtype=np.float32)
    if data.ndim == 1:
        a = me.attributes.new(name, 'FLOAT', 'POINT')
        a.data.foreach_set("value", data)
    else:
        a = me.attributes.new(name, 'FLOAT_VECTOR', 'POINT')
        a.data.foreach_set("vector", data.ravel())


def get_point_attr(ob, name, vec=True):
    me = ob.data
    a = me.attributes[name]
    n = len(me.vertices)
    if vec:
        out = np.empty(n * 3, dtype=np.float32)
        a.data.foreach_get("vector", out)
        return out.reshape(-1, 3).astype(np.float64)
    out = np.empty(n, dtype=np.float32)
    a.data.foreach_get("value", out)
    return out.astype(np.float64)


def tri_arrays(ob):
    me = ob.data
    me.calc_loop_triangles()
    tris = np.empty(len(me.loop_triangles) * 3, dtype=np.int32)
    me.loop_triangles.foreach_get("vertices", tris)
    return bu.mesh_verts(ob), tris.reshape(-1, 3)


def barycentric_transfer(src_co, src_tris, src_vals, dst_co):
    """Interpolate per-vertex src_vals (N,k) onto dst points via the closest triangle."""
    bvh = BVHTree.FromPolygons([tuple(v) for v in src_co], [tuple(t) for t in src_tris])
    out = np.zeros((len(dst_co), src_vals.shape[1]))
    for i, p in enumerate(dst_co):
        loc, nrm, fi, dist = bvh.find_nearest(Vector(p))
        if fi is None:
            continue
        a, b, c = (src_co[j] for j in src_tris[fi])
        v0, v1, v2 = b - a, c - a, np.array(loc) - a
        d00, d01, d11 = v0 @ v0, v0 @ v1, v1 @ v1
        d20, d21 = v2 @ v0, v2 @ v1
        den = d00 * d11 - d01 * d01
        if abs(den) < 1e-18:
            w = np.array([1 / 3, 1 / 3, 1 / 3])
        else:
            v = (d11 * d20 - d01 * d21) / den
            w_ = (d00 * d21 - d01 * d20) / den
            w = np.clip(np.array([1 - v - w_, v, w_]), 0, 1)
            w /= w.sum()
        out[i] = w @ src_vals[src_tris[fi]]
    return out


def strip(ob):
    ob.parent = None
    ob.modifiers.clear()
    ob.matrix_world = Matrix.Identity(4)
    if ob.data.shape_keys:
        ob.shape_key_clear()


# ====================================================================== materials for baking
def img_mat(name, image_path, tint=None, mix_flat=None, flat_hex=None, vcol_mul=None):
    m = bpy.data.materials.new(name)
    m.use_nodes = True
    nt = m.node_tree
    nt.nodes.clear()
    out = nt.nodes.new("ShaderNodeOutputMaterial")
    bs = nt.nodes.new("ShaderNodeBsdfPrincipled")
    tx = nt.nodes.new("ShaderNodeTexImage")
    tx.image = bpy.data.images.load(image_path, check_existing=True)
    col = tx.outputs["Color"]
    if tint is not None:
        mul = nt.nodes.new("ShaderNodeMix")
        mul.data_type = 'RGBA'
        mul.blend_type = 'MULTIPLY'
        mul.inputs[0].default_value = 1.0
        nt.links.new(col, mul.inputs[6])
        mul.inputs[7].default_value = (*tint, 1.0)
        col = mul.outputs[2]
    if mix_flat is not None:
        mx = nt.nodes.new("ShaderNodeMix")
        mx.data_type = 'RGBA'
        mx.inputs[0].default_value = mix_flat
        mx.inputs[6].default_value = (*hd.hexcol(flat_hex), 1.0)
        nt.links.new(col, mx.inputs[7])
        col = mx.outputs[2]
    if vcol_mul is not None:
        ca = nt.nodes.new("ShaderNodeVertexColor")
        ca.layer_name = vcol_mul
        mv = nt.nodes.new("ShaderNodeMix")
        mv.data_type = 'RGBA'
        mv.blend_type = 'MULTIPLY'
        mv.inputs[0].default_value = 1.0
        nt.links.new(col, mv.inputs[6])
        nt.links.new(ca.outputs["Color"], mv.inputs[7])
        col = mv.outputs[2]
    nt.links.new(col, bs.inputs["Base Color"])
    nt.links.new(bs.outputs["BSDF"], out.inputs["Surface"])
    return m


def image_mean_rgb(path):
    img = bpy.data.images.load(path, check_existing=True)
    a = np.empty(img.size[0] * img.size[1] * 4, dtype=np.float32)
    img.pixels.foreach_get(a)
    a = a.reshape(-1, 4)
    m = a[(a[:, 3] > 0.5) & (a[:, :3].sum(1) > 0.3)]
    return m[:, :3].mean(0)


def emission_mat(name, image_path, use_alpha):
    m = bpy.data.materials.new(name)
    m.use_nodes = True
    nt = m.node_tree
    nt.nodes.clear()
    out = nt.nodes.new("ShaderNodeOutputMaterial")
    em = nt.nodes.new("ShaderNodeEmission")
    tx = nt.nodes.new("ShaderNodeTexImage")
    tx.image = bpy.data.images.load(image_path, check_existing=True)
    nt.links.new(tx.outputs["Alpha" if use_alpha else "Color"], em.inputs["Color"])
    nt.links.new(em.outputs[0], out.inputs["Surface"])
    return m


def find_image_path(ob):
    for m in ob.data.materials:
        if m and m.use_nodes:
            for n in m.node_tree.nodes:
                if n.type == 'TEX_IMAGE' and n.image:
                    return bpy.path.abspath(n.image.filepath)
    return None


# ====================================================================== hair (signed distance to the fitted scalp)
class ScalpField:
    def __init__(self, head_ob, lo, hi, h=0.002):
        co, tris = tri_arrays(head_ob)
        self.bvh = BVHTree.FromPolygons([tuple(v) for v in co], [tuple(t) for t in tris])
        self.lo = np.asarray(lo, dtype=np.float64)
        self.h = h
        self.shape = tuple(int(math.ceil((hi[i] - lo[i]) / h)) + 1 for i in range(3))
        nx, ny, nz = self.shape
        xs = self.lo[0] + h * np.arange(nx)
        ys = self.lo[1] + h * np.arange(ny)
        zs = self.lo[2] + h * np.arange(nz)
        D = np.empty(self.shape, dtype=np.float32)
        f = self.bvh.find_nearest
        for i, x in enumerate(xs):
            for j, y in enumerate(ys):
                for k, z in enumerate(zs):
                    p = Vector((x, y, z))
                    loc, n, fi, d = f(p)
                    if loc is None:
                        D[i, j, k] = 0.05
                    else:
                        D[i, j, k] = d if (p - loc).dot(n) >= 0 else -d
        self.D = D

    def __call__(self, x, y, z):
        x, y, z = np.broadcast_arrays(np.asarray(x, np.float64), np.asarray(y, np.float64), np.asarray(z, np.float64))
        sh = x.shape
        gx = np.clip((x.ravel() - self.lo[0]) / self.h, 0, self.shape[0] - 1.001)
        gy = np.clip((y.ravel() - self.lo[1]) / self.h, 0, self.shape[1] - 1.001)
        gz = np.clip((z.ravel() - self.lo[2]) / self.h, 0, self.shape[2] - 1.001)
        i0, j0, k0 = gx.astype(int), gy.astype(int), gz.astype(int)
        fx, fy, fz = gx - i0, gy - j0, gz - k0
        D = self.D
        out = 0.0
        for di in (0, 1):
            wx = fx if di else 1 - fx
            for dj in (0, 1):
                wy = fy if dj else 1 - fy
                for dk in (0, 1):
                    wz = fz if dk else 1 - fz
                    out = out + wx * wy * wz * D[i0 + di, j0 + dj, k0 + dk]
        return np.asarray(out, dtype=np.float32).reshape(sh)


class HairDesign:
    """Short natural crop, volume on top swept slightly to the character's right, faded sides."""

    def __init__(self, scalp, eye_z, ear_y, top_z, ear_x):
        self.f = scalp
        self.ez, self.ey, self.tz, self.ex = eye_z, ear_y, top_z, ear_x

    def hairline(self, x, y):
        th = np.abs(np.arctan2(x, -(y - self.ey)))
        xs = [0.0, 0.30, 0.60, 0.85, 1.05, 1.17, 1.30, 1.42, 1.62, 1.85, 2.20, math.pi]
        dz = [0.057, 0.059, 0.055, 0.044, 0.031, 0.008, 0.014, 0.030, 0.026, -0.010, -0.044, -0.058]
        z = self.ez + np.interp(th, xs, dz)
        # soft, slightly irregular fringe edge (no ruler-straight helmet line)
        front = np.clip(1.0 - th / 0.9, 0.0, 1.0)
        return z - front * (0.0035 * (0.5 + 0.5 * np.sin(x * 2 * math.pi / 0.026 + 0.8)) + 0.0025 * np.clip(-x / 0.04, 0, 1))

    def thickness(self, x, y, z):
        ez = self.ez
        top = 0.0045 + 0.0090 * smooth(ez + 0.035, ez + 0.10, z)
        quiff = 0.0045 * np.exp(-(((x + 0.012) / 0.045) ** 2 + ((y - (self.ey - 0.075)) / 0.035) ** 2)) * smooth(ez + 0.04, ez + 0.08, z)
        sides = 1.0 - 0.45 * smooth(0.045, 0.075, np.abs(x)) * smooth(ez + 0.07, ez + 0.02, z)
        return (top + quiff) * sides

    def dist(self, x, y, z):
        ds = self.f(x, y, z)
        zh = self.hairline(x, y)
        s_ = smooth(zh - 0.004, zh + 0.030, z)
        t = self.thickness(x, y, z) * s_ - 0.0070 * (1.0 - s_)      # sinks below the inner wall -> vanishes cleanly
        shell = np.maximum(ds - t, -(ds + 0.004))
        return shell.astype(np.float32)

    def detail(self, x, y, z):
        zh = self.hairline(x, y)
        m = smooth(zh, zh + 0.012, z)
        cx, cy = 0.018, self.ey + 0.030
        dx, dy = x - cx, y - cy
        rr = np.sqrt(dx * dx + dy * dy)
        phi = np.arctan2(dy, dx)
        w = sdf.fbm(x, y, z, 35.0, 2, 41)
        w2 = sdf.fbm(x, y, z, 70.0, 2, 43)
        sw = rr * 22.0
        clump = np.sin(phi * 14 + w * 6.0 + sw)
        clump2 = np.sin(phi * 9 + w2 * 5.0 + sw * 1.7 + 1.3)
        strand = np.sin(phi * 150 + w * 8.0 + w2 * 4.0 + sw * 4.0)
        fade = smooth(0.004, 0.03, rr)
        disp = (0.0020 * (0.5 - 0.5 * clump) + 0.0011 * (0.5 - 0.5 * clump2) + 0.00024 * (0.5 - 0.5 * strand)
                + 0.0009 * sdf.fbm(x, y, z, 45.0, 2, 47))
        return (m * fade * disp).astype(np.float32)

    def color(self, P):
        x, y, z = P[:, 0], P[:, 1], P[:, 2]
        cx, cy = 0.018, self.ey + 0.030
        phi = np.arctan2(y - cy, x - cx)
        rr = np.sqrt((x - cx) ** 2 + (y - cy) ** 2)
        w = sdf.fbm(x, y, z, 35.0, 2, 41)
        w2 = sdf.fbm(x, y, z, 70.0, 2, 43)
        strand = 0.5 + 0.5 * np.sin(phi * 150 + w * 8.0 + w2 * 4.0 + rr * 88.0)
        clump = 0.5 + 0.5 * np.sin(phi * 14 + w * 6.0 + rr * 22.0)
        t = (0.30 * strand + 0.70 * clump)[:, None]
        c = hd.C["hair_dark"] * 0.6 * (1 - t) + hd.C["hair"] * t * 1.1 + hd.C["hair"] * 0.4 * (1 - t)
        # roots: slightly darker right at the hairline
        zh = self.hairline(x, y)
        c *= (0.85 + 0.15 * smooth(zh, zh + 0.01, z))[:, None]
        return np.clip(c, 0, 1)


def smooth(e0, e1, x):
    t = np.clip((x - e0) / (e1 - e0), 0.0, 1.0)
    return t * t * (3 - 2 * t)


# ====================================================================== stylised teeth
def teeth_strip(name, P, upper, n=14, gum=True):
    """Closed curved strip following the front dental arch of P (one row)."""
    xw = min(0.0235, float(np.abs(P[:, 0]).max()) - 0.001)
    xs = np.linspace(-xw, xw, n)
    rows = []
    for x in xs:
        sel = P[np.abs(P[:, 0] - x) < 0.0028]
        if len(sel) < 3:
            sel = P[np.argsort(np.abs(P[:, 0] - x))[:8]]
        yf = float(sel[:, 1].min()) + 0.0015          # set back a touch: hidden behind closed lips at rest
        zt, zb = float(sel[:, 2].max()), float(sel[:, 2].min())
        h = min(zt - zb, 0.0115)
        if upper:
            zb2, zt2 = zb + 0.0008, zb + 0.0008 + h
        else:
            zt2, zb2 = zt - 0.0006, zt - 0.0006 - h
        yb = yf + 0.0060
        rows.append([(x, yf, zt2), (x, yf, zb2), (x, yb, zb2), (x, yb, zt2)])
    V = [v for r in rows for v in r]
    F = []
    for i in range(n - 1):
        a, b = 4 * i, 4 * (i + 1)
        for k in range(4):
            k2 = (k + 1) % 4
            F.append((a + k, b + k, b + k2, a + k2))
    F.append((0, 3, 2, 1))
    F.append((4 * (n - 1), 4 * (n - 1) + 1, 4 * (n - 1) + 2, 4 * (n - 1) + 3))
    me = bpy.data.meshes.new(name)
    me.from_pydata(V, [], F)
    me.update()
    me.validate()
    ob = bpy.data.objects.new(name, me)
    bpy.context.scene.collection.objects.link(ob)
    bm = bmesh.new()
    bm.from_mesh(me)
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces[:])
    bm.to_mesh(me)
    bm.free()
    return ob


def teeth_colors(P, upper, zt, zb):
    x, z = P[:, 0], P[:, 2]
    c = np.tile(hd.hexcol("#ECE6D8"), (len(P), 1))
    # tooth widths from the midline: central incisor 4.3 mm, lateral 3.4, canine 3.8, premolars 3.4
    edges = np.cumsum([0.0, 0.0043, 0.0034, 0.0038, 0.0034, 0.0034]) if upper else np.cumsum([0.0, 0.0028, 0.0030, 0.0034, 0.0034, 0.0034])
    ax = np.abs(x)
    dmin = np.min(np.abs(ax[:, None] - edges[None, 1:]), 1)
    gap = np.exp(-(dmin / 0.00035) ** 2) * 0.35
    c *= (1 - gap)[:, None]
    root = (z - zb) / max(zt - zb, 1e-6)
    if not upper:
        root = 1 - root
    gum = smooth(0.72, 0.80, root)
    c = c * (1 - gum[:, None]) + hd.hexcol("#C7787A") * gum[:, None]
    return c


# ====================================================================== skin zoning (vertex colour multiplier)
def skin_warmth(ob, eyeL, mouth_c, hair=None, ears_mask=None, lips_mask=None):
    P = bu.mesh_verts(ob)
    m = np.ones((len(P), 3))

    def mix(w, col, amt):
        w = np.clip(w * amt, 0, 1)[:, None]
        m[:] = m * (1 - w) + m * np.asarray(col)[None] * w

    g = lambda c, R: np.exp(-((np.linalg.norm(P - np.asarray(c), axis=1)) / R) ** 2)
    for s in (1, -1):
        e = np.array([s * abs(eyeL[0]), eyeL[1], eyeL[2]])
        mix(g(e + [s * 0.014, 0.010, -0.030], 0.020), (1.0, 0.84, 0.80), 0.75)      # cheeks
        mix(g(e + [s * 0.002, -0.004, -0.011], 0.010), (0.93, 0.90, 0.95), 0.55)    # under-eye, cooler
        mix(g(e + [0.0, -0.002, 0.006], 0.011), (0.94, 0.86, 0.84), 0.40)           # upper lid
    nose = mouth_c + np.array([0.0, -0.014, 0.033])
    mix(g(nose, 0.011), (1.0, 0.85, 0.80), 0.7)
    mix(g(mouth_c + [0, 0.004, -0.030], 0.016), (1.0, 0.92, 0.88), 0.4)              # chin
    if ears_mask is not None:
        mix(ears_mask.astype(float), (1.0, 0.83, 0.78), 0.8)
    if lips_mask is not None:
        mix(lips_mask.astype(float), (0.95, 0.72, 0.70), 1.0)
    if hair is not None:
        zh = hair.hairline(P[:, 0], P[:, 1])
        dz = P[:, 2] - zh
        roots = smooth(-0.012, 0.002, dz) * (np.abs(P[:, 0]) < 0.1)
        mix(roots, (0.62, 0.52, 0.47), 0.55)
    # faint stubble shadow on the jaw (young adult male)
    jaw = smooth(mouth_c[2] + 0.004, mouth_c[2] - 0.012, P[:, 2]) * smooth(0.005, 0.03, np.abs(P[:, 0])) * (P[:, 1] < eyeL[1] + 0.03)
    mix(jaw, (0.92, 0.88, 0.87), 0.6)
    bu.set_vertex_colors(ob, np.clip(m, 0, 1), name="Warm")


# ====================================================================== neck into collar
def squeeze_neck(ob, design):
    """Tuck the MPFB neck inside the open collar ring so no neck surface crosses the collar."""
    from sdf_core import Local, frame_from_axis
    c, a, H, Rin = design.COLLAR_C, design.COLLAR_AXIS, design.COLLAR_H, design.COLLAR_R_IN
    Lc = Local(c, frame_from_axis(a, (0, 1, 0)))
    P = bu.mesh_verts(ob)
    lx, ly, lz = Lc.to_local(P[:, 0], P[:, 1], P[:, 2])
    rad = np.sqrt(lx * lx + (ly * 1.04) ** 2)
    rmax = Rin - 0.0035
    w = smooth(H + 0.002, H - 0.008, lz)          # only inside / at the collar lip: no creases on the visible neck
    scale = np.where(rad > rmax, rmax / np.maximum(rad, 1e-9), 1.0)
    f = 1.0 + w * (scale - 1.0)
    R = np.array(Lc.R)
    loc = np.stack([lx * f, ly * f, lz], 1)
    Pn = loc @ R.T + np.array(Lc.o)
    bu.set_mesh_verts(ob, Pn)
    return int((w * (scale < 1)).astype(bool).sum())


# ====================================================================== mouth bag
def make_mouth_bag(name, centre, radii):
    bm = bmesh.new()
    bmesh.ops.create_uvsphere(bm, u_segments=12, v_segments=8, radius=1.0)
    for v in bm.verts:
        v.co = Vector((v.co.x * radii[0], v.co.y * radii[1], v.co.z * radii[2]))
    # keep the back half only (open towards the lips), normals facing inwards
    kill = [f for f in bm.faces if f.calc_center_median().y < -0.25 * radii[1]]
    bmesh.ops.delete(bm, geom=kill, context='FACES')
    bmesh.ops.reverse_faces(bm, faces=bm.faces[:])
    bmesh.ops.triangulate(bm, faces=bm.faces[:])
    for v in bm.verts:
        v.co += Vector(centre)
    me = bpy.data.meshes.new(name)
    bm.to_mesh(me)
    bm.free()
    ob = bpy.data.objects.new(name, me)
    bpy.context.scene.collection.objects.link(ob)
    return ob


# ====================================================================== weights
def mixamo_target(mb, head_desc):
    if mb in head_desc:
        return "mixamorig:Head"
    if mb.startswith("neck"):
        return "mixamorig:Neck"
    if mb.startswith(("spine", "clavicle", "shoulder", "breast", "pectoral")):
        return "mixamorig:Spine2"
    side = "Left" if mb.endswith(".L") else ("Right" if mb.endswith(".R") else None)
    if side is None:
        return None
    if mb.startswith("upperarm"):
        return f"mixamorig:{side}Arm"
    if mb.startswith("lowerarm"):
        return f"mixamorig:{side}ForeArm"
    if mb.startswith(("wrist", "metacarpal")):
        return f"mixamorig:{side}Hand"
    if mb.startswith("finger"):
        f, j = mb.split("-")[0], mb.split("-")[1].split(".")[0]
        names = {"finger1": "Thumb", "finger2": "Index", "finger3": "Middle", "finger4": "Ring", "finger5": "Pinky"}
        return f"mixamorig:{side}Hand{names[f]}{j}"
    return None


def mapped_weight_matrix(ob, rig, mix_names, head_desc):
    bones = [b.name for b in rig.data.bones]
    W = mp.weight_matrix(ob, bones)
    out = np.zeros((W.shape[0], len(mix_names)))
    idx = {n: i for i, n in enumerate(mix_names)}
    for j, b in enumerate(bones):
        t = mixamo_target(b, head_desc)
        if t is None or t not in idx or not W[:, j].any():
            continue
        out[:, idx[t]] += W[:, j]
    return out


def limit_normalise(W, k=4, eps=0.01):
    W = W.copy()
    W[W < eps] = 0
    order = np.argsort(-W, axis=1)
    keep = np.zeros_like(W, dtype=bool)
    keep[np.arange(len(W))[:, None], order[:, :k]] = True
    W = np.where(keep, W, 0)
    s = W.sum(1, keepdims=True)
    return np.where(s > 1e-9, W / np.maximum(s, 1e-9), W)


def nearest_transfer(src_co, src_vals, dst_co):
    kd = KDTree(len(src_co))
    for i, p in enumerate(src_co):
        kd.insert(Vector(p), i)
    kd.balance()
    idx = np.array([kd.find(Vector(p))[1] for p in dst_co])
    return src_vals[idx]


# ====================================================================== main
def run(args, arm, design, g):
    G.update(g)
    G.setdefault("HI_VOXEL_BODY", 0.0025)
    prev = g["PREV"]
    cache = os.path.join(args["cache"], "hiker_mpfb_baked.blend")
    bones = bu.bone_dict(arm)
    mixf = lambda n: bones["mixamorig:" + n]
    mix_names = [b.name for b in arm.data.bones]

    if args["resume"] and os.path.exists(cache):
        bpy.ops.wm.open_mainfile(filepath=cache)
        arm = next(o for o in bpy.data.objects if o.type == 'ARMATURE' and o.name == "Armature")
        low = bpy.data.objects["HikerCharacter"]
        info = json.loads(low["hiker_info"])
        stamp("resumed MPFB build from cache")
    else:
        low, info = build_geometry_and_bake(args, arm, design, g, bones, mixf, mix_names)
        bpy.ops.wm.save_as_mainfile(filepath=cache, compress=True)
        stamp(f"cached {cache}")
    finish(args, arm, design, g, low, info)


def build_geometry_and_bake(args, arm, design, g, bones, mixf, mix_names):
    prev = g["PREV"]
    # ------------------------------------------------------------ MPFB parts
    parts = mp.load_mpfb(g["MPFB_BLEND"])
    rig = parts["MPFB_Rig"]
    hf.pose_rig(rig, {})
    rest = {n: mp.evaluated_coords(parts[n]) for n in MPFB_MESHES}
    Wjaw = mp.weight_matrix(parts["MPFB_Body"], ["jaw"])[:, 0]
    lm = hf.Landmarks(parts, rest, {"jaw": Wjaw})
    j12 = hf.calibrate_jaw(parts, rest, lm)
    fs = hf.FaceShapes(parts, rest, {"jaw": Wjaw}, lm, j12)
    D = hf.compute_deltas(parts, rest, fs, ["MPFB_Body", "MPFB_Eyes", "MPFB_Teeth", "MPFB_Tongue"])
    stamp(f"MPFB face shapes computed (jaw {j12:.1f} deg = 12 mm), landmarks {lm.report()}")
    fit = mp.Fitter(rig, mixf)
    body = parts["MPFB_Body"]
    Pb = rest["MPFB_Body"]
    head_desc = set(mp.descendants(rig, "head"))
    Wh = mp.weight_matrix(body, mp.descendants(rig, "neck01")).sum(1)
    Ph = fit.head_map(Pb)
    Pa, wa = fit.lbs(Pb, body)
    pc, pn = design.collar_plane()
    vhead = (Wh > 0.5) & (((Ph - pc) @ pn) > -0.032)
    vl = (wa > 0.5) & (Pa[:, 0] > design.L_CUFF_X - 0.016)
    vr = (wa > 0.5) & (Pa[:, 0] < -0.402)
    coords = np.where(vhead[:, None], Ph, Pa)
    set_point_attr(body, "src", np.arange(len(Pb), dtype=np.float32))
    WM = mapped_weight_matrix(body, rig, mix_names, head_desc)
    me = body.data
    head_hi = mp.submesh("HeadHi", body, coords, mp.face_vertex_all(me, vhead))
    handL_hi = mp.submesh("HandLHi", body, coords, mp.face_vertex_all(me, vl))
    armR_hi = mp.submesh("ArmRHi", body, coords, mp.face_vertex_all(me, vr))
    for o in (head_hi, handL_hi, armR_hi):
        o.modifiers.clear()
        o.parent = None
        o.matrix_world = Matrix.Identity(4)
    def mat_vmask(o, key):
        idx = [i for i, mm in enumerate(o.data.materials) if mm and key in mm.name.lower()]
        mi_ = np.empty(len(o.data.polygons), dtype=np.int32)
        o.data.polygons.foreach_get("material_index", mi_)
        mask = np.zeros(len(o.data.vertices), dtype=bool)
        for p_ in o.data.polygons:
            if mi_[p_.index] in idx:
                mask[list(p_.vertices)] = True
        return mask
    head_lips = mat_vmask(head_hi, "lips")
    head_ears = mat_vmask(head_hi, "ears")
    stamp(f"MPFB parts cut: head {len(head_hi.data.polygons)} f, handL {len(handL_hi.data.polygons)} f, armR {len(armR_hi.data.polygons)} f")
    # bare right forearm: radius profile for the splint wrap (strap zones at t ~0.17 / 0.83)
    fe, fw = mixf("RightForeArm")[0], mixf("RightHand")[0]
    fax = (fw - fe) / np.linalg.norm(fw - fe)
    fL = float(np.linalg.norm(fw - fe))
    Pf = bu.mesh_verts(armR_hi)
    tt = ((Pf - fe) @ fax) / fL
    perp = (Pf - fe) - np.outer(tt * fL, fax)
    gain = 1.0 + 0.17 * smooth(0.52, 0.74, tt) * (1.0 - smooth(0.90, 0.99, tt))
    bu.set_mesh_verts(armR_hi, fe + np.outer(tt * fL, fax) + perp * gain[:, None])
    # head-attached accessories
    acc = {}
    for n, nm in (("MPFB_Eyes", "EyesHi"), ("MPFB_Teeth", "TeethHi"), ("MPFB_Tongue", "TongueHi"),
                  ("MPFB_Eyebrows", "BrowsHi"), ("MPFB_Eyelashes", "LashesHi")):
        o = copy_object(parts[n], nm, fit.head_map(rest[n]))
        o.data.materials.clear()
        for m in parts[n].data.materials:
            o.data.materials.append(m)
        acc[nm] = o
    # per-vertex shape deltas (our space) on the hi parts
    src_head = get_point_attr(head_hi, "src", vec=False).astype(int)
    for shp in fs.recipes().keys():
        set_point_attr(head_hi, "dk_" + shp, fit.head_vec(D[shp]["MPFB_Body"][src_head]))
        for n, nm in (("MPFB_Eyes", "EyesHi"), ("MPFB_Teeth", "TeethHi"), ("MPFB_Tongue", "TongueHi")):
            set_point_attr(acc[nm], "dk_" + shp, fit.head_vec(D[shp][n]))
    # mapped (Mixamo) weights on the hi parts, stored as attributes for transfer
    W_head = WM[src_head]
    W_handL = WM[get_point_attr(handL_hi, "src", vec=False).astype(int)]
    W_armR = WM[get_point_attr(armR_hi, "src", vec=False).astype(int)]
    # landmarks in our space
    eyeL = fit.head_map(lm.eye_L[None])[0]
    mouth_c = fit.head_map(lm.mouth_c[None])[0]
    ears_mat = [i for i, m in enumerate(me.materials) if m and "ears" in m.name.lower()]
    mi = np.empty(len(me.polygons), dtype=np.int32)
    me.polygons.foreach_get("material_index", mi)
    ear_v = sorted({v for p in me.polygons if mi[p.index] in ears_mat for v in p.vertices})
    ear_c = fit.head_map(Pb[ear_v])
    ear_y = float(ear_c[:, 1].mean())
    ear_x = float(np.abs(ear_c[:, 0]).mean())
    top_z = float(bu.mesh_verts(head_hi)[:, 2].max())
    jawM = {shp: D[shp]["__jaw__"] for shp in D}
    H_ = np.eye(4)
    H_[:3, :3] = fit.head_A
    H_[:3, 3] = fit.head_dst - fit.head_A @ fit.head_src
    # remove MPFB originals
    for o in list(parts.values()):
        bpy.data.objects.remove(o, do_unlink=True)

    # ------------------------------------------------------------ hair
    hco = bu.mesh_verts(head_hi)
    lo = hco.min(0) - 0.03
    hi = hco.max(0) + 0.03
    lo[2] = max(lo[2], eyeL[2] - 0.09)
    scalp = ScalpField(head_hi, lo, hi, 0.002)
    hair = HairDesign(scalp, float(eyeL[2]), ear_y, top_z, ear_x)
    hair_lo, hair_hi = lo + 0.004, hi - 0.004
    hops_lo = [('add', sdf.Func(hair.dist, hair_lo, hair_hi), 0.0)]
    hops_hi = hops_lo + [('disp', sdf.Func(hair.detail, hair_lo, hair_hi), 0.0)]
    HairLo = G["polygonize"](hops_lo, hair_lo, hair_hi, 0.0030, "HairLo")
    bp.remove_small_islands(HairLo, 60)
    HairHi = G["polygonize"](hops_hi, hair_lo, hair_hi, 0.0012, "HairHi")
    bu.set_vertex_colors(HairHi, hair.color(bu.mesh_verts(HairHi)))
    stamp(f"hair shell: low {bu.tri_count(HairLo)} tris, high {len(HairHi.data.polygons)} faces")

    skin_warmth(head_hi, eyeL, mouth_c, hair, head_ears, head_lips)
    for o in (handL_hi, armR_hi):
        skin_warmth(o, eyeL, mouth_c)
    # ------------------------------------------------------------ mouth bag
    bag_c = mouth_c + np.array([0.0, 0.030, -0.002])
    Bag = make_mouth_bag("BagLo", bag_c, (0.020, 0.024, 0.015))
    bco = bu.mesh_verts(Bag)
    bag_jaw_w = smooth(mouth_c[2] + 0.004, mouth_c[2] - 0.010, bco[:, 2])
    H = np.eye(4)
    H[:3, :3] = fit.head_A
    H[:3, 3] = fit.head_dst - fit.head_A @ fit.head_src
    Hinv = np.linalg.inv(H)
    for shp, M in jawM.items():
        Mo = H @ M @ Hinv
        moved = bco @ Mo[:3, :3].T + Mo[:3, 3]
        set_point_attr(Bag, "dk_" + shp, (moved - bco) * bag_jaw_w[:, None])
    bu.set_vertex_colors(Bag, np.tile(hd.hexcol("#3A1C1C"), (len(bco), 1)))

    # ------------------------------------------------------------ SDF clothed body
    ops = design.base_ops()
    BodyLo = G["polygonize"](ops, G["BODY_BOX"][0], G["BODY_BOX"][1], G["LOW_VOXEL"], "BodyLo")
    bp.remove_small_islands(BodyLo)
    imp = bp.decimate_weights(design, bu.mesh_verts(BodyLo))
    got = decimate_to(BodyLo, TARGETS["body"], imp, factor=2.0)
    co = bu.mesh_verts(BodyLo)
    d0 = np.abs(sdf.eval_points(ops, co))
    out = d0 > 0.003
    if out.any():
        co[out] = sdf.project_to_surface(ops, co[out], iters=4, max_step=0.05)
        bu.set_mesh_verts(BodyLo, co)
    bp.bisect_and_triangulate(BodyLo, design.bisect_planes()[:2])
    stamp(f"SDF body low {bu.tri_count(BodyLo)} tris")
    BodyHi = G["polygonize"](design.base_ops() + design.detail_ops(), G["BODY_BOX"][0], G["BODY_BOX"][1], G["HI_VOXEL_BODY"], "BodyHi")
    bu.set_vertex_colors(BodyHi, design.color(bu.mesh_verts(BodyHi)))

    # ------------------------------------------------------------ MPFB lows
    def head_importance(o):
        P = bu.mesh_verts(o)
        w = np.zeros(len(P))
        for e in (eyeL, eyeL * [-1, 1, 1]):
            w = np.maximum(w, np.exp(-((np.linalg.norm(P - e, axis=1)) / 0.022) ** 2))
        w = np.maximum(w, np.exp(-((np.linalg.norm((P - mouth_c) * [0.8, 1.0, 1.3], axis=1)) / 0.026) ** 2))
        nose = mouth_c + np.array([0, -0.012, 0.035])
        w = np.maximum(w, 0.9 * np.exp(-((np.linalg.norm(P - nose, axis=1)) / 0.020) ** 2))
        w = np.maximum(w, 0.8 * np.exp(-((np.abs(np.abs(P[:, 0]) - ear_x) / 0.012) ** 2 + ((P[:, 1] - ear_y) / 0.02) ** 2 + ((P[:, 2] - eyeL[2]) / 0.03) ** 2)))
        w = np.maximum(w, 0.35 * (P[:, 2] < mouth_c[2] - 0.035))          # visible neck: keep it round
        return np.clip(w, 0, 1)
    squeeze_neck(head_hi, design)
    HeadLo = copy_object(head_hi, "HeadLo")
    got_h = decimate_to(HeadLo, TARGETS["head"], head_importance(HeadLo), symmetry=True, factor=3.0)
    HandLLo = copy_object(handL_hi, "HandLLo")
    decimate_to(HandLLo, TARGETS["handL"])
    ArmRLo = copy_object(armR_hi, "ArmRLo")
    decimate_to(ArmRLo, TARGETS["armR"])
    EyesLo = copy_object(acc["EyesHi"], "EyesLo")
    triangulate(EyesLo)
    # teeth: clean stylised dental arches fitted to the MPFB teeth (upper fixed, lower follows the jaw)
    tco = bu.mesh_verts(acc["TeethHi"])
    tjaw = mp.weight_matrix(acc["TeethHi"], ["jaw"])[:, 0]
    front_y = tco[:, 1].min()
    vis = tco[:, 1] < front_y + 0.020
    strips_lo, strips_hi = [], []
    for upper in (True, False):
        Prow = tco[vis & ((tjaw < 0.5) if upper else (tjaw >= 0.5))]
        lo_ = teeth_strip("TeethUp" if upper else "TeethDn", Prow, upper, n=14)
        hi_ = teeth_strip("TeethUpHi" if upper else "TeethDnHi", Prow, upper, n=90)
        sub = hi_.modifiers.new("s", 'SUBSURF')
        sub.levels = 2
        sub.subdivision_type = 'SIMPLE'
        bu.apply_modifiers_eval(hi_)
        hp = bu.mesh_verts(hi_)
        bu.set_vertex_colors(hi_, teeth_colors(hp, upper, hp[:, 2].max(), hp[:, 2].min()))
        strips_lo.append((lo_, upper))
        strips_hi.append(hi_)
    for o, upper in strips_lo:
        bco_t = bu.mesh_verts(o)
        for shp, M in jawM.items():
            if upper:
                set_point_attr(o, "dk_" + shp, np.zeros_like(bco_t))
            else:
                Mo = H_ @ M @ np.linalg.inv(H_)
                set_point_attr(o, "dk_" + shp, (bco_t @ Mo[:3, :3].T + Mo[:3, 3]) - bco_t)
    for o in bpy.context.view_layer.objects:
        o.select_set(False)
    for o, _ in strips_lo:
        o.select_set(True)
    bpy.context.view_layer.objects.active = strips_lo[0][0]
    bpy.ops.object.join()
    TeethLo = strips_lo[0][0]
    TeethLo.name = "TeethLo"
    triangulate(TeethLo)
    # tongue: keep the visible front part only (the back runs down the throat and can poke
    # through the decimated jaw underside)
    gco = bu.mesh_verts(acc["TongueHi"])
    g_front = gco[:, 1].min()
    bu.delete_faces_where(acc["TongueHi"], lambda c: (c[:, 1] > g_front + 0.040) | (c[:, 2] < mouth_c[2] - 0.022))
    TongueLo = copy_object(acc["TongueHi"], "TongueLo")
    decimate_to(TongueLo, TARGETS["tongue"])
    decimate_to(HairLo, TARGETS["hair"])
    stamp(f"MPFB lows: head {got_h}, handL {bu.tri_count(HandLLo)}, armR {bu.tri_count(ArmRLo)}, teeth {bu.tri_count(TeethLo)}, "
          f"tongue {bu.tri_count(TongueLo)}, eyes {bu.tri_count(EyesLo)}, hair {bu.tri_count(HairLo)}, bag {bu.tri_count(Bag)}")

    # ------------------------------------------------------------ transfer shape deltas to lows
    shapes_face = list(fs.recipes().keys())
    for lo_o, hi_o in ((HeadLo, head_hi), (TongueLo, acc["TongueHi"]), (EyesLo, acc["EyesHi"])):
        sco, stri = tri_arrays(hi_o)
        vals = np.concatenate([get_point_attr(hi_o, "dk_" + s) for s in shapes_face], 1)
        dco = bu.mesh_verts(lo_o)
        tv = barycentric_transfer(sco, stri, vals, dco)
        for i, s in enumerate(shapes_face):
            set_point_attr(lo_o, "dk_" + s, tv[:, 3 * i:3 * i + 3])
    stamp("shape deltas transferred to low parts")

    # ------------------------------------------------------------ weights on MPFB lows (mapped to Mixamo)
    def write_mapped(o, W):
        o.vertex_groups.clear()
        W = limit_normalise(W)
        for j, n in enumerate(mix_names):
            nz = np.nonzero(W[:, j] > 0)[0]
            if len(nz) == 0:
                continue
            vg = o.vertex_groups.new(name=n)
            q = np.round(W[nz, j] * 1000).astype(int)
            for lv in np.unique(q):
                vg.add(nz[q == lv].tolist(), lv / 1000.0, 'REPLACE')
    write_mapped(HeadLo, nearest_transfer(bu.mesh_verts(head_hi), W_head, bu.mesh_verts(HeadLo)))
    write_mapped(HandLLo, nearest_transfer(bu.mesh_verts(handL_hi), W_handL, bu.mesh_verts(HandLLo)))
    write_mapped(ArmRLo, nearest_transfer(bu.mesh_verts(armR_hi), W_armR, bu.mesh_verts(ArmRLo)))
    headonly = np.zeros((1, len(mix_names)))
    headonly[0, mix_names.index("mixamorig:Head")] = 1.0
    for o in (EyesLo, TeethLo, TongueLo, Bag, HairLo):
        write_mapped(o, np.repeat(headonly, len(o.data.vertices), 0))
    # SDF body: automatic weights on its own
    ends = [b for b in arm.data.bones if bp.is_end_bone(b.name)]
    for b in ends:
        b.use_deform = False
    for o in bpy.context.view_layer.objects:
        o.select_set(False)
    BodyLo.select_set(True)
    arm.select_set(True)
    bpy.context.view_layer.objects.active = arm
    bpy.ops.object.parent_set(type='ARMATURE_AUTO')
    for b in ends:
        b.use_deform = True
    BodyLo.parent = None
    BodyLo.modifiers.clear()
    BodyLo.matrix_world = Matrix.Identity(4)
    bp.fix_weights(BodyLo, arm, design, fingers=False)
    stamp("weights done")

    # ------------------------------------------------------------ materials + cage extrusion + join
    mats = bp.make_materials()
    reg = design.region(bu.face_centers(BodyLo))
    lows = [(BodyLo, None, 0.0085), (HeadLo, hd.SKIN, 0.0050), (HandLLo, hd.SKIN, 0.0030), (ArmRLo, hd.SKIN, 0.0040),
            (EyesLo, hd.SKIN, 0.0015), (TeethLo, hd.SKIN, 0.0012), (TongueLo, hd.SKIN, 0.0012), (Bag, hd.SKIN, 0.0015),
            (HairLo, hd.HAIRBOOT, 0.0045)]
    for o, region, ext in lows:
        o.data.materials.clear()
        for m in mats:
            o.data.materials.append(m)
        if region is None:
            o.data.polygons.foreach_set("material_index", reg.astype(np.int32))
        else:
            o.data.polygons.foreach_set("material_index", np.full(len(o.data.polygons), region, np.int32))
        ext_v = np.full(len(o.data.vertices), ext)
        part_v = None
        if o is HeadLo:
            Pc = bu.mesh_verts(o)
            ramp = smooth(mouth_c[2] - 0.015, mouth_c[2] - 0.050, Pc[:, 2])
            ext_v = ext + (0.0085 - ext) * ramp            # smooth: no cage step -> no bake seam
            part_v = np.where(Pc[:, 2] < mouth_c[2] - 0.022, 3.0, 1.0)   # jaw underside + neck
        set_point_attr(o, "cage_ext", ext_v)
        part_id = {BodyLo: 0, HairLo: 2}.get(o, 1)
        set_point_attr(o, "part", part_v if part_v is not None else np.full(len(o.data.vertices), part_id))
        for s in SHAPES:
            if "dk_" + s not in o.data.attributes:
                set_point_attr(o, "dk_" + s, np.zeros((len(o.data.vertices), 3)))
        for a in [a.name for a in o.data.attributes if a.name in ("src", "__w__")]:
            o.data.attributes.remove(o.data.attributes[a])
        # keep MPFB's hand-made head UV layout (clean seams behind the head); everything else is
        # smart-projected after the join
        keep_uv = o is HeadLo and len(o.data.uv_layers) > 0
        if keep_uv:
            while len(o.data.uv_layers) > 1:
                o.data.uv_layers.remove(o.data.uv_layers[-1])
            o.data.uv_layers[0].name = "UVMap"
        else:
            while o.data.uv_layers:
                o.data.uv_layers.remove(o.data.uv_layers[0])
            o.data.uv_layers.new(name="UVMap")
        set_point_attr(o, "uvkeep", np.full(len(o.data.vertices), 1.0 if keep_uv else 0.0))
        o.modifiers.clear()
        o.parent = None
    for o in bpy.context.view_layer.objects:
        o.select_set(False)
    for o, _, _ in lows:
        o.select_set(True)
    bpy.context.view_layer.objects.active = BodyLo
    bpy.ops.object.join()
    low = BodyLo
    low.name = "HikerCharacter"
    low.data.name = "HikerCharacter"
    bu.smooth_shading(low)
    mpfb_unwrap(low)
    stamp(f"joined low mesh: {bu.tri_count(low)} tris, {len(low.data.vertices)} verts")

    # ------------------------------------------------------------ bake sources
    skin_tex = find_image_path(head_hi)
    mean = image_mean_rgb(skin_tex)
    flat = hd.hexcol(SKIN_FLAT)
    tint = tuple(np.clip(flat / np.maximum(mean, 1e-3), 0, 3))
    skin_mat = img_mat("HP_Skin", skin_tex, tint=tint, mix_flat=0.15, flat_hex=SKIN_FLAT, vcol_mul="Warm")
    for o in (head_hi, handL_hi, armR_hi):
        o.data.materials.clear()
        o.data.materials.append(skin_mat)
        o.data.polygons.foreach_set("material_index", np.zeros(len(o.data.polygons), np.int32))
        o.modifiers.clear()
        bu.smooth_shading(o)
    for nm in ("EyesHi", "TongueHi"):
        o = acc[nm]
        p = find_image_path(o)
        if nm == "EyesHi":
            alt = os.path.join(os.path.dirname(p), "brownlight_eye.png")
            p = alt if os.path.exists(alt) else p
        o.data.materials.clear()
        o.data.materials.append(img_mat("HP_" + nm, p))
        o.data.polygons.foreach_set("material_index", np.zeros(len(o.data.polygons), np.int32))
        o.modifiers.clear()
        bu.smooth_shading(o)
    vc = bu.vcol_material("HP_VCol")
    for o in (BodyHi, HairHi):
        o.data.materials.clear()
        o.data.materials.append(vc)
        bu.smooth_shading(o)
    BagHi = make_mouth_bag("BagHi", bag_c, (0.020, 0.024, 0.015))
    bu.set_vertex_colors(BagHi, np.tile(hd.hexcol("#3A1C1C"), (len(BagHi.data.vertices), 1)))
    BagHi.data.materials.append(vc)
    for o in strips_hi:
        o.data.materials.clear()
        o.data.materials.append(vc)
        bu.smooth_shading(o)
    bpy.data.objects.remove(acc["TeethHi"], do_unlink=True)
    highs_mpfb = [head_hi, handL_hi, armR_hi, acc["EyesHi"], acc["TongueHi"], BagHi] + strips_hi
    highs_sdf = [BodyHi, HairHi]
    highs = highs_mpfb + highs_sdf
    brows, lashes = acc["BrowsHi"], acc["LashesHi"]
    bake_all(low, highs_mpfb, highs_sdf, brows, lashes, args["bake_size"])
    info = {"eyeL": eyeL.tolist(), "mouth_c": mouth_c.tolist(), "jaw12": j12, "ear_y": ear_y, "top_z": top_z}
    low["hiker_info"] = json.dumps(info)
    for o in highs + [brows, lashes]:
        bpy.data.objects.remove(o, do_unlink=True)
    for o in list(bpy.data.objects):
        if o.type == 'MESH' and o is not low and o.name not in ("PreviewGround",):
            bpy.data.objects.remove(o, do_unlink=True)
    return low, info


# ====================================================================== UVs
def mpfb_unwrap(low):
    keep_v = get_point_attr(low, "uvkeep", vec=False) > 0.5
    co0 = bu.mesh_verts(low)
    x, z = co0[:, 0], co0[:, 2]
    # extra texel density: head region (eyes/teeth/tongue) x1.75, hands x1.35 (scaled-geometry trick)
    head_c = np.array([0.0, -0.01, 1.64])
    sh = 1.0 + 0.75 * smooth(1.50, 1.56, z) * (np.abs(x) < 0.2)
    co = head_c + (co0 - head_c) * sh[:, None]
    shand = 1.0 + 0.35 * smooth(0.66, 0.72, np.abs(x))
    hc = np.where(x[:, None] > 0, np.array([0.80, 0.06, 1.43]), np.array([-0.80, 0.06, 1.43]))
    co = np.where((shand > 1.0)[:, None], hc + (co - hc) * shand[:, None], co)
    bu.set_mesh_verts(low, co)
    bu.set_active(low)
    bpy.ops.object.mode_set(mode='EDIT')
    bm = bmesh.from_edit_mesh(low.data)
    for f in bm.faces:
        f.select = not all(keep_v[v.index] for v in f.verts)
    bmesh.update_edit_mesh(low.data)
    bpy.ops.uv.smart_project(angle_limit=math.radians(62), island_margin=0.002, area_weight=0.0,
                             correct_aspect=True, scale_to_bounds=False)
    bpy.ops.object.mode_set(mode='OBJECT')
    bu.set_mesh_verts(low, co0)
    # match the kept head UVs' texel density to the rest (x1.75 linear)
    me = low.data
    uv = me.uv_layers["UVMap"].data
    def areas(sel):
        ua, wa = 0.0, 0.0
        for p in me.polygons:
            if sel(p):
                l = list(p.loop_indices)
                pts = [uv[i].uv for i in l]
                a = 0.0
                for k in range(1, len(pts) - 1):
                    a += abs((pts[k][0] - pts[0][0]) * (pts[k + 1][1] - pts[0][1]) - (pts[k + 1][0] - pts[0][0]) * (pts[k][1] - pts[0][1])) / 2
                ua += a
                wa += p.area
        return ua, wa
    head_face = lambda p: all(keep_v[v] for v in p.vertices)
    ub, wb = areas(lambda p: (not head_face(p)) and p.center.z < 1.40)
    uh, wh = areas(head_face)
    if uh > 0 and wh > 0 and ub > 0:
        k = math.sqrt((ub / wb) * 1.75 ** 2 / (uh / wh))
        pts = np.array([uv[i].uv[:] for p in me.polygons if head_face(p) for i in p.loop_indices])
        c = pts.mean(0)
        for p in me.polygons:
            if head_face(p):
                for i in p.loop_indices:
                    u = uv[i].uv
                    uv[i].uv = (c[0] + (u[0] - c[0]) * k, c[1] + (u[1] - c[1]) * k)
        stamp(f"head UV (MPFB layout) rescaled by {k:.3f} for texel density")
    bpy.ops.object.mode_set(mode='EDIT')
    bpy.ops.mesh.select_all(action='SELECT')
    try:
        bpy.ops.uv.select_all(action='SELECT')
    except Exception:
        pass
    try:
        bpy.ops.uv.pack_islands(rotate=True, margin=0.004)
    except TypeError:
        bpy.ops.uv.pack_islands(margin=0.004)
    bpy.ops.object.mode_set(mode='OBJECT')


# ====================================================================== baking
def part_copy(low, keep_parts, name):
    """Copy of the joined low mesh with only the faces whose verts belong to keep_parts."""
    o = low.copy()
    o.data = low.data.copy()
    o.name = name
    bpy.context.scene.collection.objects.link(o)
    part = get_point_attr(o, "part", vec=False)
    bm = bmesh.new()
    bm.from_mesh(o.data)
    bm.faces.ensure_lookup_table()
    kill = [f for f in bm.faces if not all(part[v.index] in keep_parts for v in f.verts)]
    bmesh.ops.delete(bm, geom=kill, context='FACES')
    bm.to_mesh(o.data)
    bm.free()
    return o


def make_cage_for(o):
    cage = o.copy()
    cage.data = o.data.copy()
    cage.name = o.name + "_Cage"
    bpy.context.scene.collection.objects.link(cage)
    co = bu.mesh_verts(cage)
    n = bu.vertex_normals(cage)
    ext = get_point_attr(cage, "cage_ext", vec=False)
    bu.set_mesh_verts(cage, co + n * ext[:, None])
    cage.hide_render = True
    return cage


def read_px(img):
    w, h = img.size
    a = np.empty(w * h * 4, dtype=np.float32)
    img.pixels.foreach_get(a)
    return a.reshape(h, w, 4)


def coverage(o, size):
    """Pixels covered by o's UV islands: emit-white bake of o itself (no margin)."""
    mats = list(o.data.materials)
    white = bpy.data.materials.new("CovWhite")
    white.use_nodes = True
    nt = white.node_tree
    nt.nodes.clear()
    out = nt.nodes.new("ShaderNodeOutputMaterial")
    em = nt.nodes.new("ShaderNodeEmission")
    em.inputs[0].default_value = (1, 1, 1, 1)
    nt.links.new(em.outputs[0], out.inputs[0])
    o.data.materials.clear()
    o.data.materials.append(white)
    img = bp.new_image("cov_" + o.name, size, True)
    tx = nt.nodes.new("ShaderNodeTexImage")
    tx.image = img
    nt.nodes.active = tx
    for ob in bpy.context.view_layer.objects:
        ob.select_set(False)
    o.select_set(True)
    bpy.context.view_layer.objects.active = o
    bpy.ops.object.bake(type='EMIT', use_selected_to_active=False, margin=0)
    cov = read_px(img)[..., 0] > 0.5
    bpy.data.images.remove(img)
    o.data.materials.clear()
    for m in mats:
        o.data.materials.append(m)
    return cov


def dilate(px, covered, iters=16):
    px = px.copy()
    cov = covered.copy()
    for _ in range(iters):
        acc = np.zeros_like(px)
        cnt = np.zeros(cov.shape, dtype=np.float32)
        for dy, dx in ((1, 0), (-1, 0), (0, 1), (0, -1)):
            sh_c = np.roll(cov, (dy, dx), (0, 1))
            sh_p = np.roll(px, (dy, dx), (0, 1))
            acc += sh_p * sh_c[..., None]
            cnt += sh_c
        grow = (~cov) & (cnt > 0)
        px[grow] = acc[grow] / cnt[grow][:, None]
        cov = cov | grow
    return px


def bake_group(o, cage, highs, kind, size, non_color, samples=1):
    sc = bpy.context.scene
    sc.cycles.samples = samples
    img = bp.new_image("grp_" + o.name + kind, size, non_color)
    bp.set_bake_target(o, img)
    for ob in bpy.context.view_layer.objects:
        ob.select_set(False)
    for h in highs:
        h.select_set(True)
    o.select_set(True)
    bpy.context.view_layer.objects.active = o
    kw = dict(use_selected_to_active=True, use_cage=True, cage_object=cage.name, margin=0)
    if kind == "NORMAL":
        bpy.ops.object.bake(type='NORMAL', normal_space='TANGENT', **kw)
    elif kind == "DIFFUSE":
        bpy.ops.object.bake(type='DIFFUSE', pass_filter={'COLOR'}, **kw)
    elif kind == "AO":
        bpy.ops.object.bake(type='AO', **kw)
    elif kind == "EMIT":
        bpy.ops.object.bake(type='EMIT', **kw)
    px = read_px(img)
    bpy.data.images.remove(img)
    return px


def bake_all(low, highs_mpfb, highs_sdf, brows, lashes, size):
    """Bake normal / base colour / AO in two isolated groups (MPFB parts vs SDF body+hair) so rays
    from the neck never pick up the collar and vice versa; composite by UV coverage, then dilate."""
    os.makedirs(G["TEX_DIR"], exist_ok=True)
    sc = bpy.context.scene
    sc.render.engine = 'CYCLES'
    sc.cycles.device = 'CPU'
    sc.render.bake.use_clear = True
    A = part_copy(low, {1, 3}, "BakeA")
    N = part_copy(low, {3}, "BakeNeck")
    B = part_copy(low, {0, 2}, "BakeB")
    cA, cB = make_cage_for(A), make_cage_for(B)
    covA, covB = coverage(A, size), coverage(B, size)
    hs = size // 2
    covA_h, covB_h = coverage(A, hs), coverage(B, hs)
    covN = coverage(N, size)
    bpy.data.objects.remove(N, do_unlink=True)
    for h in highs_mpfb + highs_sdf + [brows, lashes, low]:
        h.select_set(False)
    results = {}
    for kind, nc, fname, sz, smp in (("NORMAL", True, "HikerCharacter_Normal.png", size, 1),
                                     ("DIFFUSE", False, "HikerCharacter_BaseColor.png", size, 1),
                                     ("AO", True, "HikerCharacter_AO.png", hs, 64)):
        stamp(f"baking {kind} ...")
        if kind == "AO":
            try:
                sc.world.light_settings.distance = 0.05
            except Exception:
                pass
            for o in (A, B):
                o.visible_diffuse = o.visible_glossy = o.visible_shadow = o.visible_transmission = False
        pa = bake_group(A, cA, highs_mpfb, kind, sz, nc, smp)
        pb = bake_group(B, cB, highs_sdf, kind, sz, nc, smp)
        ca, cb = (covA, covB) if sz == size else (covA_h, covB_h)
        if kind == "DIFFUSE":
            # brows + lashes (alpha cards) composited onto the MPFB skin bake
            for cards, op in ((brows, 0.92), (lashes, 1.0)):
                p = find_image_path(cards)
                if p is None:
                    continue
                layers = []
                for use_alpha in (True, False):
                    cards.data.materials.clear()
                    cards.data.materials.append(emission_mat("E_" + cards.name + str(use_alpha), p, use_alpha))
                    layers.append(bake_group(A, cA, [cards], "EMIT", sz, use_alpha))
                m = np.clip(layers[0][..., 0], 0, 1)[..., None] * op
                pa[..., :3] = pa[..., :3] * (1 - m) + layers[1][..., :3] * 0.85 * m
        if kind == "NORMAL":
            # clamp stray texels (missed/backface rays) in the MPFB group to the flat normal
            bad = ca & (pa[..., 2] < 0.45)
            pa[bad] = (0.5, 0.5, 1.0, 1.0)
            # neck / jaw underside: grazing rays -> keep only gentle detail (fade strong tilts to flat)
            v = pa[..., :3] * 2 - 1
            tilt = np.clip((0.93 - v[..., 2]) / 0.12, 0, 1) * covN
            v = v * (1 - tilt[..., None]) + np.array([0, 0, 1.0]) * tilt[..., None]
            v /= np.maximum(np.linalg.norm(v, axis=-1, keepdims=True), 1e-6)
            pa[..., :3] = np.where(covN[..., None], v * 0.5 + 0.5, pa[..., :3])
            stamp(f"normal outliers clamped: {int(bad.sum())}, neck texels softened: {int((tilt > 0).sum())}")
        out = np.zeros_like(pa)
        out[..., 3] = 1.0
        out[cb] = pb[cb]
        out[ca] = pa[ca]
        out = dilate(out, ca | cb, 16)
        out[..., 3] = 1.0
        img = bp.new_image(fname[:-4], sz, nc)
        img.pixels.foreach_set(out.ravel())
        bp.save_image(img, fname)
    for o in (A, B, cA, cB):
        bpy.data.objects.remove(o, do_unlink=True)


# ====================================================================== finish: shape keys, export, verify, previews
def finish(args, arm, design, g, low, info):
    # shape keys from attributes
    co = bu.mesh_verts(low)
    part = get_point_attr(low, "part", vec=False)
    # BreathIn on the SDF body (chest / shoulders)
    nrm = bu.vertex_normals(low)
    x, y, z = co[:, 0], co[:, 1], co[:, 2]
    ax = np.abs(x)
    body = (part == 0)
    chest = np.exp(-(((z - 1.33) / 0.12) ** 2 + (x / 0.17) ** 2)) * (ax < 0.24) * (z > 1.05) * (z < 1.50)
    d = nrm * (0.0042 * chest * (0.55 + 0.45 * (y < 0.0)))[:, None]
    d[:, 2] += 0.0040 * smooth(0.03, 0.13, ax) * smooth(1.33, 1.44, z) * smooth(0.46, 0.22, ax)
    d *= body[:, None]
    # neck/head ride up with the shoulders a touch (avoid the collar passing through the neck)
    neck = (part == 1) & (z > 1.40) & (ax < 0.12)
    d[neck, 2] += 0.0015
    set_point_attr(low, "dk_BreathIn", d)
    if low.data.shape_keys:
        low.shape_key_clear()
    low.shape_key_add(name="Basis", from_mix=False)
    for s in SHAPES:
        dk = get_point_attr(low, "dk_" + s)
        kb = low.shape_key_add(name=s, from_mix=False)
        kb.data.foreach_set("co", (co + dk).astype(np.float32).ravel())
        kb.value = 0.0
        stamp(f"shape key {s}: max {np.linalg.norm(dk, axis=1).max() * 1000:.1f} mm, verts {(np.linalg.norm(dk, axis=1) > 1e-5).sum()}")
    for a in [a.name for a in low.data.attributes if a.name.startswith("dk_") or a.name in ("cage_ext", "part", "uvkeep")]:
        low.data.attributes.remove(low.data.attributes[a])
    # armature modifier + parent (mesh data in armature space, identity local transform)
    m = low.modifiers.new("Armature", 'ARMATURE')
    m.object = arm
    bp.finalize_parent(low, arm)
    bp.final_materials(low)
    stamp(f"final: {bu.tri_count(low)} tris, {len(low.data.vertices)} verts, materials {[mm.name for mm in low.data.materials]}")
    bp.export_fbx(low, arm, g["OUT_FBX"])
    bpy.ops.wm.save_as_mainfile(filepath=os.path.join(args["cache"], "hiker_mpfb_final.blend"), compress=True)
    face = (0.0, info["eyeL"][1] - 0.005, info["eyeL"][2] - 0.025)
    if not args["no_previews"]:
        bp.final_materials(low)
        bu.setup_render((420, 420), samples=32)
        viseme_sheet(low, face, g["PREV"])
        bp.previews(low, arm, design, g["PREV"], g["SEATED_FBX"], face=face)
    bp.verify(g["SRC_FBX"], g["OUT_FBX"], os.path.join(g["PREV"], "hiker_verify.json"))


def viseme_sheet(low, face, prev):
    keys = low.data.shape_keys.key_blocks
    names = ["Basis"] + [s for s in SHAPES if s != "BreathIn"] + ["Pain+Viseme_D", "Pain+Viseme_A", "Pain+Viseme_G", "Relief+Viseme_B"]
    sc = bpy.context.scene
    sc.render.resolution_x, sc.render.resolution_y = (420, 420)
    paths = []
    for view, d in (("front", (0, -1, 0.02)), ("34", (-0.55, -1, 0.04))):
        bu.frame_camera("Cam", face, 0.17, d, lens=85)
        for n in names:
            for k in keys:
                k.value = 0.0
            if n != "Basis":
                for part in n.split("+"):
                    keys[part].value = 1.0
            p = os.path.join(prev, f"vis_{view}_{n.replace('+', '_')}.png")
            bu.render_to(p)
            paths.append(p)
    for k in keys:
        k.value = 0.0
    montage.montage(paths, os.path.join(prev, "final_visemes_sheet.png"), cols=len(names), cell=(240, 240))
    stamp("viseme sheet written (order: " + ", ".join(names) + ")")
