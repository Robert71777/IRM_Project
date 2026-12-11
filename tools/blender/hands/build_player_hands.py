"""SplintIt player hands: builds the left/right first-person hand meshes + baked textures.

Base: the XR Hands "HandVisualizer" sample hand (LeftHand.fbx, Unity Companion License, already rigged to the
OpenXR / XR Hands 26-joint layout). This script
  1. cuts the flat wrist cap and adds a short forearm with a knitted brand cuff (navy + teal stripe),
  2. smooths the silhouette (Catmull-Clark x1 -> collapse-decimate to <= TARGET_TRIS), limits to 4 weights,
  3. re-unwraps and bakes (high = smooth subdivided copy) per-texel world position / normal, a tangent-space
     smoothing normal map and AO; then evaluates the skin detail analytically PER TEXEL in numpy
     (nails with free edge + lunula, nail folds, knuckle wrinkles, flexion creases, palm lines, fingertip
     flush, knit cuff ribs + stripe) -> base colour (+AO, smoothness in alpha) and a detail normal map,
  4. exports PlayerHand_L.fbx / PlayerHand_R.fbx (right = mirror, same UVs -> both hands share one material).
The Unity editor tool (SplintIt > Hands > Build Player Hand Prefabs) re-binds these meshes onto the
HandVisualizer skeleton so bone orientations exactly match what XRHandSkeletonDriver expects.

Run (headless; writes into --out, default: a "hands_out" folder next to this script's repo root /Temp):
  blender -b --factory-startup --python tools/blender/hands/build_player_hands.py -- --out <dir> [--preview <dir>] [--fast]
Then copy PlayerHand_L.fbx, PlayerHand_R.fbx, PlayerHand_BaseColor.png, PlayerHand_Normal.png to
Assets/SplintItDemo/Art/Hands/.
"""
import sys, os, math, struct, zlib
import bpy, bmesh
import numpy as np
from mathutils import Vector, Matrix

argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.abspath(os.path.join(HERE, "..", "..", ".."))
HV = os.path.join(ROOT, "Assets", "Samples", "XR Hands", "1.10.0", "HandVisualizer", "Models", "LeftHand.fbx")
OUT = argv[argv.index("--out") + 1] if "--out" in argv else os.path.join(ROOT, "Temp", "hands_out")
PREVIEW = argv[argv.index("--preview") + 1] if "--preview" in argv else None
FAST = "--fast" in argv
TEX = 512 if FAST else 1024
TARGET_TRIS = 5600
THUMB_ROLL = math.radians(float(argv[argv.index("--thumbroll") + 1])) if "--thumbroll" in argv else math.radians(62)


def log(*a):
    print("[hands]", *a, flush=True)


def srgb(h):
    h = h.lstrip("#")
    c = np.array([int(h[i:i + 2], 16) / 255.0 for i in (0, 2, 4)])
    return np.where(c <= 0.04045, c / 12.92, ((c + 0.055) / 1.055) ** 2.4)


def to_srgb8(lin):
    lin = np.clip(lin, 0.0, 1.0)
    s = np.where(lin <= 0.0031308, lin * 12.92, 1.055 * np.power(lin, 1 / 2.4) - 0.055)
    return np.clip(np.round(s * 255.0), 0, 255).astype(np.uint8)


def write_png(path, rgba8):
    """rgba8: (H, W, 4) uint8, row 0 = top."""
    h, w, _ = rgba8.shape
    raw = b"".join(b"\x00" + rgba8[y].tobytes() for y in range(h))

    def chunk(t, d):
        c = struct.pack(">I", len(d)) + t + d
        return c + struct.pack(">I", zlib.crc32(t + d) & 0xffffffff)
    png = b"\x89PNG\r\n\x1a\n" + chunk(b"IHDR", struct.pack(">IIBBBBB", w, h, 8, 6, 0, 0, 0)) \
        + chunk(b"IDAT", zlib.compress(raw, 9)) + chunk(b"IEND", b"")
    with open(path, "wb") as f:
        f.write(png)


def deselect_all():
    bpy.context.view_layer.update()
    for o in bpy.context.scene.objects:
        o.select_set(False)


def set_active(ob):
    deselect_all()
    ob.select_set(True)
    bpy.context.view_layer.objects.active = ob


def tri_count(ob):
    ob.data.calc_loop_triangles()
    return len(ob.data.loop_triangles)


def nrm(v):
    v = np.asarray(v, dtype=np.float64)
    return v / max(np.linalg.norm(v), 1e-12)


def nrm_rows(v):
    return v / np.maximum(np.linalg.norm(v, axis=-1, keepdims=True), 1e-12)


def smoothstep(e0, e1, x):
    t = np.clip((x - e0) / (e1 - e0), 0.0, 1.0)
    return t * t * (3 - 2 * t)


def apply_mod(ob, kind, **props):
    set_active(ob)
    m = ob.modifiers.new("M", kind)
    for k, v in props.items():
        setattr(m, k, v)
    bpy.ops.object.modifier_apply(modifier=m.name)


# ------------------------------------------------------------------------------------------ import
bpy.ops.wm.read_factory_settings(use_empty=True)
bpy.ops.import_scene.fbx(filepath=HV, automatic_bone_orientation=False, ignore_leaf_bones=False)
arm = next(o for o in bpy.data.objects if o.type == 'ARMATURE')
src = next(o for o in bpy.data.objects if o.type == 'MESH')
J = {b.name[2:]: np.array(arm.matrix_world @ b.head_local) for b in arm.data.bones}   # "Wrist", "IndexTip", ...
log("joints", len(J), "source tris", tri_count(src))

W = J["Wrist"]
F = nrm(J["MiddleProximal"] - W)                                   # toward the fingers
LAT = nrm(J["LittleProximal"] - J["IndexProximal"])                 # index -> little
D = nrm(np.cross(F, LAT))                                           # dorsal (back of hand)
if D[2] < 0:
    D = -D
LAT = nrm(np.cross(D, F)) * np.sign(np.dot(np.cross(D, F), LAT))

# work copy in world space (metres), no parent / modifiers, same vertex groups
me = src.data.copy()
work = bpy.data.objects.new("PlayerHand_L", me)
bpy.context.scene.collection.objects.link(work)
me.transform(src.matrix_world)
work.vertex_groups.clear()
for g in src.vertex_groups:
    work.vertex_groups.new(name=g.name)
for v in src.data.vertices:
    for ge in v.groups:
        work.vertex_groups[ge.group].add([v.index], ge.weight, 'REPLACE')
bpy.data.objects.remove(src)
for p in me.polygons:
    p.use_smooth = True

# ------------------------------------------------------------------------------------------ forearm + cuff
bm = bmesh.new()
bm.from_mesh(me)
deform = bm.verts.layers.deform.verify()
wrist_gi = work.vertex_groups["L_Wrist"].index

# the source closes the wrist with a flat, rounded cap: cut the stump with a clean plane well before it
A0 = nrm(W - J["MiddleProximal"])
amax = max(float(np.dot(np.array(v.co[:]) - W, A0)) for v in bm.verts)
cut_at = amax - 0.016
bmesh.ops.bisect_plane(bm, geom=bm.verts[:] + bm.edges[:] + bm.faces[:], dist=1e-5,
                       plane_co=Vector((W + A0 * cut_at).tolist()), plane_no=Vector(A0.tolist()),
                       clear_outer=True, clear_inner=False)
bmesh.ops.delete(bm, geom=[v for v in bm.verts if not v.link_faces], context='VERTS')
for v in bm.verts:                      # verts created by the cut: copy weights from a neighbour
    if len(v[deform]) == 0:
        nb = [e.other_vert(v) for e in v.link_edges if len(e.other_vert(v)[deform])]
        if nb:
            o = min(nb, key=lambda o: (o.co - v.co).length)
            for k, w in o[deform].items():
                v[deform][k] = w
        else:
            v[deform][wrist_gi] = 1.0
bnd = [e for e in bm.edges if e.is_boundary]
adj = {}
for e in bnd:
    a, b = e.verts
    adj.setdefault(a, []).append(b)
    adj.setdefault(b, []).append(a)
start = bnd[0].verts[0]
loop, prev, cur = [start], None, start
while True:
    nxt = [v for v in adj[cur] if v is not prev]
    if not nxt or nxt[0] is start:
        break
    loop.append(nxt[0])
    prev, cur = cur, nxt[0]
log("boundary edges", len(bnd), "loop", len(loop))
P0 = np.array([v.co[:] for v in loop])
c0 = P0.mean(0)
A = A0.copy()                                   # forearm axis (away from the fingers)
# loop orientation: make it go the same way round the axis for the face winding below
radial = P0 - c0 - np.outer((P0 - c0) @ A, A)
rlen = np.linalg.norm(radial, axis=1)
rdir = radial / rlen[:, None]
along0 = (P0 - c0) @ A

# profile: (distance along forearm from the cut, radial scale, extra radial offset (m))
PROFILE = [(0.008, 1.012, 0.0), (0.017, 1.028, 0.0), (0.026, 1.044, 0.0), (0.034, 1.056, 0.0),
           (0.0392, 1.062, 0.0)]
CUFF_FROM = 0.0398
PROFILE += [(0.0398, 1.063, 0.0016), (0.0408, 1.063, 0.0034), (0.0428, 1.064, 0.0042)]
k = 0.0455
while k < 0.0705:
    PROFILE.append((k, 1.064 + (k - 0.0455) * 0.15, 0.0044))
    k += 0.0026
PROFILE += [(0.0722, 1.068, 0.0040), (0.0738, 1.068, 0.0028), (0.0744, 1.068, 0.0009), (0.0741, 1.0, -0.0022)]
rings = [loop]
for s, sc_, off in PROFILE:
    pos = c0 + np.outer(along0 * 0.5, A) + A * s + rdir * (rlen * sc_ + off)[:, None]
    ring = []
    for p in pos:
        v = bm.verts.new(Vector(p))
        v[deform][wrist_gi] = 1.0
        ring.append(v)
    rings.append(ring)
n = len(loop)
for r0, r1 in zip(rings[:-1], rings[1:]):
    for i in range(n):
        j = (i + 1) % n
        bm.faces.new((r0[i], r0[j], r1[j], r1[i]))
last = rings[-1]
lastP = np.array([v.co[:] for v in last])
lc = lastP.mean(0)
for kk, f in enumerate((0.62, 0.3)):
    ring = []
    for p in lastP:
        v = bm.verts.new(Vector(lc + (p - lc) * f - A * 0.003 * (kk + 1)))
        v[deform][wrist_gi] = 1.0
        ring.append(v)
    for i in range(n):
        bm.faces.new((last[i], last[(i + 1) % n], ring[(i + 1) % n], ring[i]))
    last = ring
centre = bm.verts.new(Vector(lc - A * 0.009))
centre[deform][wrist_gi] = 1.0
for i in range(n):
    bm.faces.new((last[i], last[(i + 1) % n], centre))
bmesh.ops.recalc_face_normals(bm, faces=bm.faces[:])
for f in bm.faces:
    f.smooth = True
bm.to_mesh(me)
bm.free()
me.update()
CUT = float(np.dot(c0 - W, A))
CUFF_START = CUT + CUFF_FROM                      # along-forearm coordinate (from the wrist joint) of the cuff lip
CUFF_END = CUT + 0.0744
log("after cuff tris", tri_count(work), "cuff from", round(CUFF_START, 4), "to", round(CUFF_END, 4))

# ------------------------------------------------------------------------------------------ smooth + decimate
apply_mod(work, 'SUBSURF', levels=1, render_levels=1)
hi_src = work.copy()
hi_src.data = work.data.copy()
hi_src.name = "Hand_High"
bpy.context.scene.collection.objects.link(hi_src)
t_sub = tri_count(work)
apply_mod(work, 'DECIMATE', decimate_type='COLLAPSE', ratio=min(1.0, (TARGET_TRIS * 0.985) / max(1, t_sub)),
          use_collapse_triangulate=True)
apply_mod(work, 'TRIANGULATE')
log("low tris", tri_count(work), "(subdiv", t_sub, ")")
set_active(work)
bpy.ops.object.vertex_group_limit_total(group_select_mode='ALL', limit=4)
bpy.ops.object.vertex_group_normalize_all(group_select_mode='ALL', lock_active=False)

# ------------------------------------------------------------------------------------------ UVs
bpy.ops.object.mode_set(mode='EDIT')
bpy.ops.mesh.select_all(action='SELECT')
bpy.ops.uv.smart_project(angle_limit=math.radians(62), island_margin=0.006, area_weight=0.0, scale_to_bounds=False)
bpy.ops.uv.pack_islands(margin=0.004, rotate=True)
bpy.ops.object.mode_set(mode='OBJECT')
keep = work.data.uv_layers.active.name
for uvl in list(work.data.uv_layers):
    if uvl.name != keep:
        work.data.uv_layers.remove(uvl)
work.data.uv_layers.active.name = "UV0"

# high: smooth, dense copy of the pre-decimation mesh (silhouette + AO source; detail is added per texel)
high = hi_src
high.vertex_groups.clear()
apply_mod(high, 'SUBSURF', levels=1 if FAST else 2, render_levels=2)
log("high tris", tri_count(high))

# ------------------------------------------------------------------------------------------ bakes
sc = bpy.context.scene
sc.render.engine = 'CYCLES'
sc.cycles.device = 'CPU'
sc.cycles.samples = 1
arm.hide_render = True
co = np.array([v.co[:] for v in high.data.vertices])
PMIN = co.min(0) - 0.01
PSPAN = float((co.max(0) + 0.01 - PMIN).max())


def node_mat(name, build):
    mat = bpy.data.materials.new(name)
    mat.use_nodes = True
    nt = mat.node_tree
    for nd in list(nt.nodes):
        nt.nodes.remove(nd)
    out = nt.nodes.new("ShaderNodeOutputMaterial")
    em = nt.nodes.new("ShaderNodeEmission")
    nt.links.new(em.outputs[0], out.inputs[0])
    build(nt, em)
    return mat


def build_pos(nt, em):
    g = nt.nodes.new("ShaderNodeNewGeometry")
    sub = nt.nodes.new("ShaderNodeVectorMath"); sub.operation = 'SUBTRACT'
    sub.inputs[1].default_value = tuple(PMIN)
    sca = nt.nodes.new("ShaderNodeVectorMath"); sca.operation = 'SCALE'
    sca.inputs["Scale"].default_value = 1.0 / PSPAN
    nt.links.new(g.outputs["Position"], sub.inputs[0])
    nt.links.new(sub.outputs[0], sca.inputs[0])
    nt.links.new(sca.outputs[0], em.inputs["Color"])


def build_nrm(nt, em):
    g = nt.nodes.new("ShaderNodeNewGeometry")
    sca = nt.nodes.new("ShaderNodeVectorMath"); sca.operation = 'MULTIPLY_ADD'
    sca.inputs[1].default_value = (0.5, 0.5, 0.5)
    sca.inputs[2].default_value = (0.5, 0.5, 0.5)
    nt.links.new(g.outputs["Normal"], sca.inputs[0])
    nt.links.new(sca.outputs[0], em.inputs["Color"])


def build_white(nt, em):
    em.inputs["Color"].default_value = (1, 1, 1, 1)


def bake(kind, high_mat, non_color=True, margin=8, **kw):
    img = bpy.data.images.new("bake", TEX, TEX, alpha=False, float_buffer=True)
    if non_color:
        img.colorspace_settings.name = "Non-Color"
    tm = bpy.data.materials.new("target")
    tm.use_nodes = True
    tex = tm.node_tree.nodes.new("ShaderNodeTexImage")
    tex.image = img
    tm.node_tree.nodes.active = tex
    work.data.materials.clear()
    work.data.materials.append(tm)
    high.data.materials.clear()
    high.data.materials.append(high_mat)
    deselect_all()
    high.select_set(True)
    work.select_set(True)
    bpy.context.view_layer.objects.active = work
    bpy.ops.object.bake(type=kind, use_selected_to_active=True, cage_extrusion=0.003, max_ray_distance=0.012,
                        margin=margin, **kw)
    px = np.empty(TEX * TEX * 4, dtype=np.float32)
    img.pixels.foreach_get(px)
    return px.reshape(TEX, TEX, 4).copy()     # row 0 = v=0 (bottom)


plain = bpy.data.materials.new("plain")
plain.use_nodes = True
cover = bake('EMIT', node_mat("white", build_white), margin=0)[:, :, 0] > 0.5
posimg = bake('EMIT', node_mat("pos", build_pos))[:, :, :3].astype(np.float64) * PSPAN + PMIN
nrmimg = nrm_rows(bake('EMIT', node_mat("nrm", build_nrm))[:, :, :3].astype(np.float64) * 2 - 1)
smooth_n = bake('NORMAL', plain, normal_space='TANGENT')[:, :, :3].astype(np.float64) * 2 - 1
sc.cycles.samples = 16 if FAST else 128
ao = bake('AO', plain)[:, :, 0].astype(np.float64)
log("baked; coverage", round(float(cover.mean()), 3))

# ------------------------------------------------------------------------------------------ per-texel skin model
valid = np.linalg.norm(posimg - PMIN, axis=-1) > 1e-4
P = posimg[valid]
N = nrmimg[valid]
M = len(P)
log("texels", M)

FINGERS = {
    "Thumb": ["ThumbMetacarpal", "ThumbProximal", "ThumbDistal", "ThumbTip"],
    "Index": ["IndexMetacarpal", "IndexProximal", "IndexIntermediate", "IndexDistal", "IndexTip"],
    "Middle": ["MiddleMetacarpal", "MiddleProximal", "MiddleIntermediate", "MiddleDistal", "MiddleTip"],
    "Ring": ["RingMetacarpal", "RingProximal", "RingIntermediate", "RingDistal", "RingTip"],
    "Little": ["LittleMetacarpal", "LittleProximal", "LittleIntermediate", "LittleDistal", "LittleTip"],
}


def dorsal_for(u, finger):
    d0 = nrm(D - u * np.dot(D, u))
    if finger != "Thumb":
        return d0
    side = J["ThumbDistal"] - J["IndexProximal"]
    side = nrm(side - u * np.dot(side, u))
    return nrm(d0 * math.cos(THUMB_ROLL) + side * math.sin(THUMB_ROLL))


along = (P - W) @ A
cuff = smoothstep(CUFF_START - 0.0003, CUFF_START + 0.0003, along)
inner = smoothstep(0.2, 0.6, N @ A) * smoothstep(CUFF_END - 0.004, CUFF_END - 0.001, along)

seg_list = []
for f, chain in FINGERS.items():
    for kk in range(len(chain) - 1):
        seg_list.append((f, kk, chain[kk], chain[kk + 1]))
dist = np.empty((M, len(seg_list)), dtype=np.float32)
for si, (f, kk, a, b) in enumerate(seg_list):
    pa, pb = J[a], J[b]
    ab = pb - pa
    t = np.clip(((P - pa) @ ab) / max(ab @ ab, 1e-12), 0, 1)
    dist[:, si] = np.linalg.norm(P - (pa + np.outer(t, ab)), axis=1)
near_seg = dist.argmin(1)
del dist
seg_k = np.array([s[1] for s in seg_list])[near_seg]
seg_f = np.array([s[0] for s in seg_list])[near_seg]
is_digit = seg_k >= 1

z = np.zeros(M)
nail, nail_edge, nail_fold, free_edge, lunula, tipred = z.copy(), z.copy(), z.copy(), z.copy(), z.copy(), z.copy()
crease, wrinkle, knuckle = z.copy(), z.copy(), z.copy()
for f, chain in FINGERS.items():
    mine = (seg_f == f) & (seg_k >= len(chain) - 3) & (cuff < 0.5)
    a, b = J[chain[-2]], J[chain[-1]]
    u = nrm(b - a)
    L = np.linalg.norm(b - a)
    dors = dorsal_for(u, f)
    lat = np.cross(u, dors)
    rel = P - a
    t = (rel @ u) / L
    rad = rel - np.outer(rel @ u, u)
    rd, rl = rad @ dors, rad @ lat
    R = np.linalg.norm(rad, axis=1) + 1e-9
    theta = np.arctan2(rl, rd)
    t0, t1 = (0.36, 0.99) if f != "Thumb" else (0.30, 0.99)
    halfw = {"Thumb": 0.0068, "Index": 0.0058, "Middle": 0.0060, "Ring": 0.0056, "Little": 0.0048}[f]
    uu = (t - (t0 + t1) / 2) / ((t1 - t0) / 2)
    vv = rl / halfw * (1.0 + 0.25 * np.clip(-uu, 0, 1))      # slightly narrower towards the cuticle
    shape = np.where(uu < 0, (np.abs(uu) ** 2.4 + np.abs(vv) ** 2.4) ** (1 / 2.4),
                     np.maximum(np.abs(vv) ** 1.0, 0) + np.maximum(uu - 0.92, 0) * 6)
    sel = mine & (np.abs(theta) < 1.35) & (t > 0.1)
    nm = (1.0 - smoothstep(0.93, 1.0, shape)) * sel
    nail = np.maximum(nail, nm)
    nail_edge = np.maximum(nail_edge, np.exp(-((shape - 1.03) / 0.035) ** 2) * sel * (uu < 0.97))
    nail_fold = np.maximum(nail_fold, np.exp(-((uu + 1.1) / 0.07) ** 2) * (np.abs(vv) < 0.95) * sel)
    free_edge = np.maximum(free_edge, smoothstep(0.86, 0.90, uu) * nm)
    lunula = np.maximum(lunula, (1 - smoothstep(0.7, 1.0, ((uu + 0.86) / 0.16) ** 2 + (vv / 0.5) ** 2)) * nm * (uu < -0.6))
    pad = smoothstep(0.2, 1.0, t) * smoothstep(-0.2, -0.75, rd / R) * mine
    tipred = np.maximum(tipred, pad)
    # joints: palmar flexion creases + dorsal knuckle wrinkles
    for ji, jn in enumerate(chain[1:-1]):
        pj = J[jn]
        u2 = nrm(J[chain[ji + 2]] - J[chain[ji]])
        dj = dorsal_for(u2, f)
        rel = P - pj
        d = rel @ u2
        rad = rel - np.outer(d, u2)
        Rr = np.linalg.norm(rad, axis=1) + 1e-9
        cosd = (rad @ dj) / Rr
        side = np.abs((rad @ np.cross(u2, dj)) / Rr)
        close = (np.linalg.norm(rel, axis=1) < 0.03) & (cuff < 0.5) & ((seg_f == f) | (ji == 0))
        palmar = smoothstep(-0.2, -0.6, cosd)
        dorsal = smoothstep(0.3, 0.7, cosd)
        if ji == 0:
            off = 0.0165 if f != "Thumb" else 0.006
            cr = np.exp(-((d - off) / 0.0007) ** 2) * palmar * close * (seg_f == f)
            if f != "Thumb":
                cr = cr + 0.7 * np.exp(-((d - off - 0.0022) / 0.0005) ** 2) * palmar * close * (seg_f == f)
            knuckle = np.maximum(knuckle, np.exp(-(d / 0.009) ** 2) * dorsal * close * 0.8)
        else:
            cr = (np.exp(-((d - 0.0009) / 0.00055) ** 2) + 0.75 * np.exp(-((d + 0.0012) / 0.0005) ** 2)) * palmar * close
            wr = 0.0
            for kq, off in enumerate((-0.0027, -0.0009, 0.0009, 0.0027)):
                wr = wr + np.exp(-((d - off) / 0.00035) ** 2) * (1.0 - 0.2 * abs(kq - 1.5))
            wr = wr * dorsal * close * smoothstep(0.9, 0.55, side)
            wrinkle = np.maximum(wrinkle, wr * (1.0 if ji == 1 else 0.6))
            knuckle = np.maximum(knuckle, np.exp(-(d / 0.0065) ** 2) * dorsal * close)
        crease = np.maximum(crease, np.clip(cr, 0, 1) * (1 - nail))

# palm lines in palm-plane coordinates (x = toward little finger, y = toward fingers)
x = (P - J["Palm"]) @ LAT
y = (P - J["Palm"]) @ F
palm_side = smoothstep(0.25, 0.65, -(N @ D)) * (~is_digit) * (cuff < 0.5) * (along < CUFF_START - 0.01)


def polyline_dist(px, py, pts):
    pts = np.array(pts)
    best = np.full(len(px), 1e9)
    for (ax, ay), (bx, by) in zip(pts[:-1], pts[1:]):
        abx, aby = bx - ax, by - ay
        t = np.clip(((px - ax) * abx + (py - ay) * aby) / (abx * abx + aby * aby), 0, 1)
        dx, dy = px - (ax + t * abx), py - (ay + t * aby)
        best = np.minimum(best, np.sqrt(dx * dx + dy * dy))
    return best


palm_lines = np.zeros(M)
for pts, w, s in [
    ([(0.046, 0.011), (0.026, 0.020), (0.007, 0.028), (-0.010, 0.037)], 0.0007, 0.8),            # heart
    ([(-0.036, 0.019), (-0.015, 0.011), (0.010, 0.002), (0.033, -0.008)], 0.00065, 0.75),         # head
    ([(-0.036, 0.020), (-0.025, 0.006), (-0.020, -0.012), (-0.018, -0.030), (-0.013, -0.046)], 0.0007, 0.8),  # life
    ([(0.004, -0.040), (0.006, -0.015), (0.010, 0.012)], 0.0005, 0.25),                            # fate
]:
    palm_lines = np.maximum(palm_lines, np.exp(-(polyline_dist(x, y, pts) / w) ** 2) * s)
palm_lines *= palm_side
crease = np.maximum(crease, palm_lines * 0.8)

# cuff: knit ribs around the circumference + teal stripe band
cr_ = P - (W + np.outer(along, A))
ang = np.arctan2(cr_ @ LAT, cr_ @ D)
rib = 0.5 + 0.5 * np.cos(ang * 56)
ca = along - CUFF_START
stripe = smoothstep(0.0128, 0.0134, ca) * (1 - smoothstep(0.0176, 0.0182, ca))
stripe2 = smoothstep(0.0204, 0.0209, ca) * (1 - smoothstep(0.0218, 0.0223, ca))
stripe = np.maximum(stripe, stripe2) * cuff * (1 - inner)

# colours (linear)
C_DORSAL, C_PALM = srgb("#EDB089"), srgb("#F4BDA0")
C_RED, C_TIP = srgb("#DD8B74"), srgb("#EE9C8A")
C_NAIL, C_FREE, C_LUNULA = srgb("#EBB2A6"), srgb("#FBF0E8"), srgb("#F8DCD3")
C_CREASE = srgb("#B66F5B")
C_NAVY, C_NAVY_D, C_TEAL, C_INNER = srgb("#1E4562"), srgb("#14334C"), srgb("#22C9BE"), srgb("#0E2234")


def mix(a, b, w):
    w = np.asarray(w)[:, None]
    return a * (1 - w) + b * w


lowfreq = np.sin(P[:, 0] * 173.0 + 1.3) * np.sin(P[:, 1] * 151.0 + 0.4) * np.sin(P[:, 2] * 197.0 + 2.1)
pores = np.sin(P[:, 0] * 2900.0) * np.sin(P[:, 1] * 3100.0 + 1.0) * np.sin(P[:, 2] * 2700.0 + 2.0)
palmar_w = smoothstep(-0.1, -0.6, N @ D) * (1 - cuff)
col = mix(np.tile(C_DORSAL, (M, 1)), C_PALM[None, :], palmar_w)
col = col * (1.0 + 0.04 * lowfreq[:, None] + 0.012 * pores[:, None])
col = mix(col, C_RED[None, :], 0.32 * knuckle)
col = mix(col, C_TIP[None, :], 0.5 * tipred)
col = mix(col, C_CREASE[None, :], 0.5 * crease)
col = mix(col, C_CREASE[None, :], 0.16 * wrinkle)
nail_col = mix(np.tile(C_NAIL, (M, 1)), C_FREE[None, :], free_edge)
nail_col = mix(nail_col, C_LUNULA[None, :], 0.6 * lunula)
col = mix(col, nail_col, nail)
col = mix(col, C_RED[None, :], 0.3 * nail_edge)
cuffc = mix(np.tile(C_NAVY, (M, 1)), C_NAVY_D[None, :], 0.35 * rib)
cuffc = mix(cuffc, C_TEAL[None, :], stripe)
cuffc = mix(cuffc, C_INNER[None, :], inner)
col = mix(col, cuffc, cuff)

smooth = 0.42 - 0.10 * palmar_w - 0.12 * crease - 0.03 * pores
smooth = smooth * (1 - nail) + (0.74 - 0.2 * free_edge) * nail
smooth = smooth * (1 - cuff) + (0.14 - 0.04 * rib) * cuff

height = (0.00024 * nail * (1 - 0.25 * free_edge) - 0.00016 * nail_edge + 0.00010 * nail_fold
          - 0.00026 * crease - 0.00011 * wrinkle + 0.00008 * knuckle
          + 0.00030 * (rib - 0.5) * cuff * (1 - inner) - 0.00008 * stripe
          + 0.000012 * pores * (1 - cuff) * (1 - nail))

# back to images
col_img = np.zeros((TEX, TEX, 3))
col_img[valid] = col
sm_img = np.full((TEX, TEX), 0.4)
sm_img[valid] = smooth
h_img = np.zeros((TEX, TEX))
h_img[valid] = height
ao = np.where(valid, ao, 1.0)

# detail normals from the height field (texture-space gradients / metres per texel)
dPdu = np.gradient(posimg, axis=1)
dPdv = np.gradient(posimg, axis=0)
mu = np.linalg.norm(dPdu, axis=-1)
mv = np.linalg.norm(dPdv, axis=-1)
med = float(np.median(mu[cover])) if cover.any() else 1e-3
ok = cover & (mu < med * 4) & (mv < med * 4) & (mu > 1e-7) & (mv > 1e-7)
dhu = np.gradient(h_img, axis=1)
dhv = np.gradient(h_img, axis=0)
su = np.where(ok, dhu / np.maximum(mu, 1e-7), 0.0)
sv = np.where(ok, dhv / np.maximum(mv, 1e-7), 0.0)
det = nrm_rows(np.stack([-su, -sv, np.ones_like(su)], -1))
base_n = nrm_rows(smooth_n)
fin_n = nrm_rows(np.stack([base_n[..., 0] + det[..., 0], base_n[..., 1] + det[..., 1], base_n[..., 2] * det[..., 2]], -1))
fin_n = np.where(valid[..., None], fin_n, base_n)

# dilate colour / smoothness into the empty texels (cheap push-pull) so mip levels don't bleed grey
filled = valid.copy()
for it in range(24):
    if filled.all():
        break
    acc = np.zeros_like(col_img)
    acs = np.zeros_like(sm_img)
    cnt = np.zeros((TEX, TEX))
    for dy, dx in ((0, 1), (0, -1), (1, 0), (-1, 0)):
        sh = np.roll(np.roll(filled, dy, 0), dx, 1)
        acc += np.roll(np.roll(col_img, dy, 0), dx, 1) * sh[..., None]
        acs += np.roll(np.roll(sm_img, dy, 0), dx, 1) * sh
        cnt += sh
    new = (~filled) & (cnt > 0)
    col_img[new] = acc[new] / cnt[new][:, None]
    sm_img[new] = acs[new] / cnt[new]
    filled |= new

aof = 0.6 + 0.4 * np.clip(ao, 0, 1)
albedo = col_img * aof[..., None]
os.makedirs(OUT, exist_ok=True)
rgba = np.zeros((TEX, TEX, 4), dtype=np.uint8)
rgba[..., :3] = to_srgb8(albedo)
rgba[..., 3] = np.clip(np.round(np.clip(sm_img, 0, 1) * 255), 0, 255).astype(np.uint8)
write_png(os.path.join(OUT, "PlayerHand_BaseColor.png"), rgba[::-1])
n8 = np.zeros((TEX, TEX, 4), dtype=np.uint8)
n8[..., :3] = np.clip(np.round((fin_n * 0.5 + 0.5) * 255), 0, 255).astype(np.uint8)
n8[..., 3] = 255
write_png(os.path.join(OUT, "PlayerHand_Normal.png"), n8[::-1])
log("textures written to", OUT)

# ------------------------------------------------------------------------------------------ export
bpy.data.objects.remove(high)
work.data.materials.clear()
skin = bpy.data.materials.new("PlayerHandSkin")
work.data.materials.append(skin)
for a in list(work.data.color_attributes):
    work.data.color_attributes.remove(a)


def export(mesh_ob, arm_ob, path):
    mesh_ob.parent = arm_ob
    mesh_ob.matrix_parent_inverse = arm_ob.matrix_world.inverted()
    for md in list(mesh_ob.modifiers):
        mesh_ob.modifiers.remove(md)
    md = mesh_ob.modifiers.new("Armature", 'ARMATURE')
    md.object = arm_ob
    deselect_all()
    mesh_ob.select_set(True)
    arm_ob.select_set(True)
    bpy.context.view_layer.objects.active = arm_ob
    bpy.ops.export_scene.fbx(filepath=path, use_selection=True, object_types={'ARMATURE', 'MESH'},
                             add_leaf_bones=False, bake_anim=False, use_mesh_modifiers=False,
                             mesh_smooth_type='OFF', use_tspace=False, apply_scale_options='FBX_SCALE_ALL',
                             axis_forward='-Z', axis_up='Y', primary_bone_axis='Y', secondary_bone_axis='X')
    log("exported", path, "tris", tri_count(mesh_ob), "verts", len(mesh_ob.data.vertices))


export(work, arm, os.path.join(OUT, "PlayerHand_L.fbx"))

# right hand = mirror across world X (the source's lateral axis), groups / bones renamed L_ -> R_
right = work.copy()
right.data = work.data.copy()
right.name = "PlayerHand_R"
bpy.context.scene.collection.objects.link(right)
right.parent = None
right.matrix_world = Matrix.Identity(4)
co = np.array([v.co[:] for v in right.data.vertices])
co[:, 0] *= -1
right.data.vertices.foreach_set("co", co.astype(np.float32).ravel())
bm = bmesh.new()
bm.from_mesh(right.data)
bmesh.ops.reverse_faces(bm, faces=bm.faces[:])
bm.to_mesh(right.data)
bm.free()
right.data.update()
for g in right.vertex_groups:
    g.name = "R_" + g.name[2:]
arm_r = arm.copy()
arm_r.data = arm.data.copy()
arm_r.name = "Armature_R"
bpy.context.scene.collection.objects.link(arm_r)
set_active(arm_r)
bpy.ops.object.mode_set(mode='EDIT')
inv = arm_r.matrix_world.inverted()
mw = arm_r.matrix_world.copy()
for eb in arm_r.data.edit_bones:
    h = mw @ eb.head
    t = mw @ eb.tail
    eb.head = inv @ Vector((-h.x, h.y, h.z))
    eb.tail = inv @ Vector((-t.x, t.y, t.z))
    eb.roll = -eb.roll
    eb.name = "R_" + eb.name[2:]
bpy.ops.object.mode_set(mode='OBJECT')
export(right, arm_r, os.path.join(OUT, "PlayerHand_R.fbx"))

# ------------------------------------------------------------------------------------------ preview renders
if PREVIEW:
    os.makedirs(PREVIEW, exist_ok=True)
    for o in (right, arm, arm_r):
        o.hide_render = True
    work.modifiers.clear()
    base = bpy.data.images.load(os.path.join(OUT, "PlayerHand_BaseColor.png"))
    nimg = bpy.data.images.load(os.path.join(OUT, "PlayerHand_Normal.png"))
    nimg.colorspace_settings.name = "Non-Color"
    skin.use_nodes = True
    nt = skin.node_tree
    bsdf = nt.nodes["Principled BSDF"]
    t1 = nt.nodes.new("ShaderNodeTexImage"); t1.image = base
    t2 = nt.nodes.new("ShaderNodeTexImage"); t2.image = nimg
    nm_ = nt.nodes.new("ShaderNodeNormalMap")
    inv_ = nt.nodes.new("ShaderNodeMath"); inv_.operation = 'SUBTRACT'; inv_.inputs[0].default_value = 1.0
    nt.links.new(t1.outputs["Color"], bsdf.inputs["Base Color"])
    nt.links.new(t1.outputs["Alpha"], inv_.inputs[1])
    nt.links.new(inv_.outputs[0], bsdf.inputs["Roughness"])
    nt.links.new(t2.outputs["Color"], nm_.inputs["Color"])
    nt.links.new(nm_.outputs[0], bsdf.inputs["Normal"])
    sc.render.engine = 'BLENDER_EEVEE'
    sc.render.resolution_x = 1000
    sc.render.resolution_y = 800
    wd = bpy.data.worlds.new("W"); sc.world = wd; wd.use_nodes = True
    wd.node_tree.nodes["Background"].inputs[0].default_value = (0.75, 0.78, 0.82, 1)
    wd.node_tree.nodes["Background"].inputs[1].default_value = 0.6
    ld = bpy.data.lights.new("Sun", 'SUN'); ld.energy = 3.5; ld.color = (1.0, 0.96, 0.9)
    lo = bpy.data.objects.new("Sun", ld); sc.collection.objects.link(lo)
    lo.rotation_euler = (math.radians(40), math.radians(15), math.radians(35))
    cd = bpy.data.cameras.new("Cam"); cd.lens = 70
    cam = bpy.data.objects.new("Cam", cd); sc.collection.objects.link(cam); sc.camera = cam
    ctr = J["Palm"] + A * 0.02

    def shot(name, d, dist=0.42, focus=None):
        c = Vector((ctr if focus is None else focus).tolist())
        d = Vector(tuple(d)).normalized()
        cam.location = c + d * dist
        cam.rotation_euler = (c - cam.location).to_track_quat('-Z', 'Y').to_euler()
        sc.render.filepath = os.path.join(PREVIEW, name)
        bpy.ops.render.render(write_still=True)

    shot("hand_back.png", D * 1.0 + A * 0.1)
    shot("hand_palm.png", -D * 1.0 + A * 0.1)
    shot("hand_side.png", -LAT * 1.0 + D * 0.4)
    shot("hand_nails.png", D * 0.7 + F * 0.6, dist=0.2, focus=J["MiddleDistal"])
    shot("hand_thumb.png", D * 0.5 - LAT * 0.8 + F * 0.3, dist=0.2, focus=J["ThumbDistal"])
    shot("hand_cuff.png", A * 0.6 + LAT * 0.6 + D * 0.4, dist=0.3)
log("done")
