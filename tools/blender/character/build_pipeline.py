"""Full hiker build pipeline (called from build_hiker.py)."""
import os
import json
import math
import bpy
import bmesh
import numpy as np
from mathutils import Matrix, Vector

import sdf_core as sdf
import hiker_design as hd
import blender_util as bu
from blender_util import log

G = {}


def stamp(msg):
    G["stamp"](msg)


# ====================================================================== LOW POLY
def decimate_weights(design, co):
    """Per-vertex importance for the collapse decimator (face, hands, ears, joints)."""
    x, y, z = co[:, 0], co[:, 1], co[:, 2]
    w = np.zeros(len(co))
    face = np.exp(-(((x) / 0.06) ** 2 + ((y + 0.07) / 0.05) ** 2 + ((z - 1.65) / 0.07) ** 2))
    w = np.maximum(w, 1.0 * (face > 0.25))
    w = np.maximum(w, 0.65 * ((np.abs(x) < 0.11) & (z > 1.55)))                 # rest of head
    hl = design.hairline(x, y)
    w = np.maximum(w, 0.9 * ((np.abs(x) < 0.11) & (z > 1.60) & (np.abs(z - hl) < 0.014)))   # clean hairline
    w = np.maximum(w, 0.9 * (np.abs(x) > 0.70))                                 # hands
    for j, r in (("LeftForeArm", 0.07), ("RightForeArm", 0.07), ("LeftArm", 0.10), ("RightArm", 0.10),
                 ("LeftLeg", 0.09), ("RightLeg", 0.09), ("LeftUpLeg", 0.12), ("RightUpLeg", 0.12)):
        p = design.j(j)
        d = np.linalg.norm(co - p, axis=1)
        w = np.maximum(w, 0.35 * (d < r))
    w = np.maximum(w, 0.25 * (z < 0.04))                                         # sole silhouette
    return w


def add_weight_group(ob, name, w, levels=20):
    vg = ob.vertex_groups.new(name=name)
    q = np.round(np.clip(w, 0, 1) * levels).astype(int)
    for lv in np.unique(q):
        if lv == 0:
            continue
        idx = np.nonzero(q == lv)[0].tolist()
        vg.add(idx, lv / levels, 'REPLACE')
    return vg


def remove_small_islands(ob, min_faces=200):
    bm = bmesh.new()
    bm.from_mesh(ob.data)
    bm.faces.ensure_lookup_table()
    seen = set()
    kill = []
    for f in bm.faces:
        if f.index in seen:
            continue
        stack = [f]
        comp = []
        seen.add(f.index)
        while stack:
            g = stack.pop()
            comp.append(g)
            for e in g.edges:
                for h in e.link_faces:
                    if h.index not in seen:
                        seen.add(h.index)
                        stack.append(h)
        if len(comp) < min_faces:
            kill += comp
    if kill:
        bmesh.ops.delete(bm, geom=kill, context='FACES')
    bm.to_mesh(ob.data)
    bm.free()
    return len(kill)


def bisect_and_triangulate(ob, planes):
    bm = bmesh.new()
    bm.from_mesh(ob.data)
    for co, no in planes:
        co = Vector(co)
        no = Vector(no).normalized()
        # snap verts that are almost on the plane to avoid slivers
        for v in bm.verts:
            d = (v.co - co).dot(no)
            if abs(d) < 0.0016:
                # only snap verts close to the actual cut region (plane may be long)
                v.co -= no * d
        geom = bm.verts[:] + bm.edges[:] + bm.faces[:]
        bmesh.ops.bisect_plane(bm, geom=geom, dist=1e-5, plane_co=co, plane_no=no,
                               clear_inner=False, clear_outer=False)
    bmesh.ops.triangulate(bm, faces=bm.faces[:], quad_method='BEAUTY', ngon_method='BEAUTY')
    bmesh.ops.dissolve_degenerate(bm, dist=1e-6, edges=bm.edges[:])
    bmesh.ops.triangulate(bm, faces=bm.faces[:], quad_method='BEAUTY', ngon_method='BEAUTY')
    bm.to_mesh(ob.data)
    bm.free()
    ob.data.update()


def make_materials():
    mats = []
    for name in hd.MATERIAL_NAMES:
        m = bpy.data.materials.get(name) or bpy.data.materials.new(name)
        m.use_nodes = True
        col = hd.hexcol(hd.MATERIAL_HEX[name])
        bsdf = m.node_tree.nodes.get("Principled BSDF")
        bsdf.inputs["Base Color"].default_value = (*col, 1.0)
        m.diffuse_color = (*col, 1.0)
        mats.append(m)
    return mats


def uv_unwrap(ob, design):
    """Smart project with extra texel density for the head (x1.7) and hands (x1.3)."""
    co0 = bu.mesh_verts(ob)
    x, y, z = co0[:, 0], co0[:, 1], co0[:, 2]
    head_c = np.array([0.0, -0.005, 1.67])
    sh = 1.0 + 0.75 * hd.smoothstep(1.50, 1.56, z) * (np.abs(x) < 0.2)
    shand = 1.0 + 0.35 * hd.smoothstep(0.66, 0.72, np.abs(x))
    co = co0.copy()
    co = head_c + (co - head_c) * sh[:, None]
    hc = np.where(x[:, None] > 0, np.array([0.80, 0.06, 1.43]), np.array([-0.80, 0.06, 1.43]))
    co = np.where((shand > 1.0)[:, None], hc + (co - hc) * shand[:, None], co)
    bu.set_mesh_verts(ob, co)
    bu.set_active(ob)
    bpy.ops.object.mode_set(mode='EDIT')
    bpy.ops.mesh.select_all(action='SELECT')
    bpy.ops.uv.smart_project(angle_limit=math.radians(62), island_margin=0.002, area_weight=0.0,
                             correct_aspect=True, scale_to_bounds=False)
    bpy.ops.object.mode_set(mode='OBJECT')
    bu.set_mesh_verts(ob, co0)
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


def make_low(design):
    ops = design.base_ops()
    ob = G["polygonize"](ops, G["BODY_BOX"][0], G["BODY_BOX"][1], G["LOW_VOXEL"], "HikerCharacter")
    n = remove_small_islands(ob)
    stamp(f"low base: removed {n} faces in tiny islands")
    co = bu.mesh_verts(ob)
    add_weight_group(ob, "decimate_weight", decimate_weights(design, co))
    cur = bu.tri_count(ob)
    target = G["TARGET_TRIS"]
    ratio = target / cur
    for attempt in range(3):
        tmp = ob.copy()
        tmp.data = ob.data.copy()
        bpy.context.scene.collection.objects.link(tmp)
        mod = tmp.modifiers.new("Decimate", 'DECIMATE')
        mod.decimate_type = 'COLLAPSE'
        mod.ratio = ratio
        mod.use_collapse_triangulate = True
        # Blender's collapse cost grows for LOW group weights, so invert the importance map:
        # important verts (face/hands/joints) become expensive to collapse.
        mod.vertex_group = "decimate_weight"
        mod.invert_vertex_group = True
        mod.vertex_group_factor = 2.0
        bpy.context.view_layer.update()
        bu.apply_modifiers_eval(tmp)
        got = bu.tri_count(tmp)
        stamp(f"decimate attempt {attempt}: ratio {ratio:.4f} -> {got} tris")
        if abs(got - target) / target < 0.03 or attempt == 2:
            break
        bpy.data.objects.remove(tmp)
        ratio *= target / got
    old = ob.data
    ob.data = tmp.data
    bpy.data.objects.remove(tmp)
    bpy.data.meshes.remove(old)
    ob.vertex_groups.clear()
    # pull decimated verts back onto the sculpted surface (removes rare quadric outliers)
    co = bu.mesh_verts(ob)
    d0 = np.abs(sdf.eval_points(ops, co))
    out = d0 > 0.003
    if out.any():
        co[out] = sdf.project_to_surface(ops, co[out], iters=4, max_step=0.05)
    d1 = np.abs(sdf.eval_points(ops, co))
    bu.set_mesh_verts(ob, co)
    stamp(f"low poly projected: max |d| {d0.max()*1000:.1f} mm -> {d1.max()*1000:.2f} mm, >3mm: {(d1 > 0.003).sum()}")
    bisect_and_triangulate(ob, design.bisect_planes())
    stamp(f"low poly after bisect: {bu.tri_count(ob)} tris, {len(ob.data.vertices)} verts")
    # materials
    mats = make_materials()
    ob.data.materials.clear()
    for m in mats:
        ob.data.materials.append(m)
    reg = design.region(bu.face_centers(ob))
    ob.data.polygons.foreach_set("material_index", reg.astype(np.int32))
    bu.smooth_shading(ob)
    uv_unwrap(ob, design)
    stamp("low poly UVs done")
    return ob


# ====================================================================== HIGH POLY
HAND_BOX_L = ((0.704, -0.065, 1.325), (1.012, 0.140, 1.485))


def make_high(design):
    ops = design.base_ops() + design.detail_ops()
    highs = []
    hb_lo, hb_hi = G["HEAD_BOX"]
    body = G["polygonize"](ops, G["BODY_BOX"][0], G["BODY_BOX"][1], G["HI_VOXEL_BODY"], "HP_Body")
    cut_z = hb_lo[2] + 0.005

    def body_kill(c):
        head = (c[:, 2] > cut_z) & (np.abs(c[:, 0]) < hb_hi[0] - 0.002)
        hands = np.abs(c[:, 0]) > HAND_BOX_L[0][0] + 0.004
        return head | hands
    bu.delete_faces_where(body, body_kill)
    highs.append(body)
    head = G["polygonize"](ops, hb_lo, hb_hi, G["HI_VOXEL_HEAD"], "HP_Head")
    highs.append(head)
    for s in (1, -1):
        lo = np.array(HAND_BOX_L[0]).copy()
        hi = np.array(HAND_BOX_L[1]).copy()
        if s < 0:
            lo[0], hi[0] = -HAND_BOX_L[1][0], -HAND_BOX_L[0][0]
        hob = G["polygonize"](ops, lo, hi, G["HI_VOXEL_HAND"], "HP_Hand" + ("L" if s > 0 else "R"))
        highs.append(hob)
    mat = bu.vcol_material("HP_VCol")
    total = 0
    for h in highs:
        co = bu.mesh_verts(h)
        bu.set_vertex_colors(h, design.color(co))
        h.data.materials.clear()
        h.data.materials.append(mat)
        bu.smooth_shading(h)
        total += len(h.data.polygons)
    stamp(f"high poly total {total} faces")
    return highs


# ====================================================================== BAKE
def new_image(name, size, non_color):
    img = bpy.data.images.get(name)
    if img:
        bpy.data.images.remove(img)
    img = bpy.data.images.new(name, size, size, alpha=False, float_buffer=False)
    img.colorspace_settings.name = 'Non-Color' if non_color else 'sRGB'
    return img


def set_bake_target(ob, img):
    for m in ob.data.materials:
        nt = m.node_tree
        node = nt.nodes.get("BakeTarget")
        if node is None:
            node = nt.nodes.new("ShaderNodeTexImage")
            node.name = "BakeTarget"
            node.location = (-700, -400)
        node.image = img
        for n in nt.nodes:
            n.select = False
        node.select = True
        nt.nodes.active = node


def make_cage(low, design):
    cage = low.copy()
    cage.data = low.data.copy()
    cage.name = "HikerCage"
    bpy.context.scene.collection.objects.link(cage)
    co = bu.mesh_verts(cage)
    n = bu.vertex_normals(cage)
    ax = np.abs(co[:, 0])
    ext = np.full(len(co), 0.0085)
    ext = ext + (0.0040 - ext) * hd.smoothstep(0.69, 0.71, ax)          # fingers are close together
    face = hd.smoothstep(1.53, 1.57, co[:, 2]) * (ax < 0.13)
    ext = ext + (0.0055 - ext) * face                                    # smooth: no cage step / bake seam
    bu.set_mesh_verts(cage, co + n * ext[:, None])
    cage.hide_render = True
    return cage


def bake_maps(low, highs, design, size):
    os.makedirs(G["TEX_DIR"], exist_ok=True)
    sc = bpy.context.scene
    sc.render.engine = 'CYCLES'
    sc.cycles.device = 'CPU'
    try:
        sc.cycles.use_denoising = False
    except Exception:
        pass
    cage = make_cage(low, design)
    bake = sc.render.bake
    bake.use_selected_to_active = True
    bake.use_cage = True
    bake.cage_object = cage
    bake.cage_extrusion = 0.0
    bake.max_ray_distance = 0.0
    bake.margin = 16
    try:
        bake.margin_type = 'EXTEND'
    except Exception:
        pass
    bake.use_clear = True
    for o in bpy.context.view_layer.objects:
        o.select_set(False)
    for h in highs:
        h.select_set(True)
    low.select_set(True)
    bpy.context.view_layer.objects.active = low
    out = {}

    # ---- normal
    img = new_image("HikerCharacter_Normal", size, True)
    set_bake_target(low, img)
    sc.cycles.samples = 1
    bake.normal_space = 'TANGENT'
    stamp("baking normal ...")
    bpy.ops.object.bake(type='NORMAL', normal_space='TANGENT', use_selected_to_active=True,
                        use_cage=True, cage_object=cage.name, margin=16)
    out["normal"] = save_image(img, "HikerCharacter_Normal.png")
    # ---- base colour
    img = new_image("HikerCharacter_BaseColor", size, False)
    set_bake_target(low, img)
    stamp("baking base colour ...")
    bpy.ops.object.bake(type='DIFFUSE', pass_filter={'COLOR'}, use_selected_to_active=True,
                        use_cage=True, cage_object=cage.name, margin=16)
    out["basecolor"] = save_image(img, "HikerCharacter_BaseColor.png")
    # ---- ambient occlusion: baked from the LOW poly itself (no selected-to-active).
    # The old high->low AO bake produced zebra stripes / black blotches (ray misses through the cage)
    # that showed up in Unity as dark patches over skin and clothes.
    bpy.data.objects.remove(cage)
    cage = None
    img = new_image("HikerCharacter_AO", size // 2, True)
    set_bake_target(low, img)
    sc.cycles.samples = 128
    try:
        sc.world.light_settings.distance = 0.15
    except Exception:
        pass
    for o in bpy.context.view_layer.objects:
        o.select_set(False)
    low.select_set(True)
    bpy.context.view_layer.objects.active = low
    stamp("baking AO ...")
    bpy.ops.object.bake(type='AO', use_selected_to_active=False, margin=8)
    out["ao"] = save_image(img, "HikerCharacter_AO.png")
    return out


def save_image(img, fname):
    path = os.path.join(G["TEX_DIR"], fname)
    img.filepath_raw = path
    img.file_format = 'PNG'
    img.save()
    stamp(f"saved {path}")
    return path


ROUGH = {"NPC_Skin": 0.55, "NPC_Cloth_Top": 0.72, "NPC_Cloth_Bottom": 0.85, "NPC_Hair_Boots": 0.62}


def final_materials(low):
    tex = G["TEX_DIR"]

    def load(fname, non_color):
        p = os.path.join(tex, fname)
        img = bpy.data.images.get(fname)
        if img is None:
            img = bpy.data.images.load(p, check_existing=True)
        img.colorspace_settings.name = 'Non-Color' if non_color else 'sRGB'
        return img
    base = load("HikerCharacter_BaseColor.png", False)
    nrm = load("HikerCharacter_Normal.png", True)
    for m in low.data.materials:
        nt = m.node_tree
        nt.nodes.clear()
        out = nt.nodes.new("ShaderNodeOutputMaterial")
        out.location = (400, 0)
        bs = nt.nodes.new("ShaderNodeBsdfPrincipled")
        bs.location = (100, 0)
        tb = nt.nodes.new("ShaderNodeTexImage")
        tb.image = base
        tb.location = (-400, 200)
        tn = nt.nodes.new("ShaderNodeTexImage")
        tn.image = nrm
        tn.location = (-500, -250)
        nm = nt.nodes.new("ShaderNodeNormalMap")
        nm.location = (-200, -250)
        nt.links.new(tb.outputs["Color"], bs.inputs["Base Color"])
        nt.links.new(tn.outputs["Color"], nm.inputs["Color"])
        nt.links.new(nm.outputs["Normal"], bs.inputs["Normal"])
        bs.inputs["Roughness"].default_value = ROUGH.get(m.name, 0.7)
        try:
            bs.inputs["Specular IOR Level"].default_value = 0.35
        except Exception:
            pass
        if m.name == "NPC_Skin":
            try:
                bs.inputs["Subsurface Weight"].default_value = 0.08
                bs.inputs["Subsurface Radius"].default_value = (0.9, 0.35, 0.2)
                bs.inputs["Subsurface Scale"].default_value = 0.004
            except Exception:
                pass
        nt.links.new(bs.outputs["BSDF"], out.inputs["Surface"])


# ====================================================================== SKINNING
END_SUFFIXES = ("_End",)


def is_end_bone(name):
    return name.endswith("_End") or (("Hand" in name) and name[-1] == "4")


def skin(low, arm, design):
    ends = [b for b in arm.data.bones if is_end_bone(b.name)]
    for b in ends:
        b.use_deform = False
    for o in bpy.context.view_layer.objects:
        o.select_set(False)
    low.select_set(True)
    arm.select_set(True)
    bpy.context.view_layer.objects.active = arm
    bpy.ops.object.parent_set(type='ARMATURE_AUTO')
    for b in ends:
        b.use_deform = True
    stamp("automatic weights done")
    fix_weights(low, arm, design)


def read_weights(ob, names):
    idx = {n: i for i, n in enumerate(names)}
    gmap = {g.index: idx.get(g.name, -1) for g in ob.vertex_groups}
    W = np.zeros((len(ob.data.vertices), len(names)))
    for v in ob.data.vertices:
        for g in v.groups:
            j = gmap.get(g.group, -1)
            if j >= 0:
                W[v.index, j] += g.weight
    return W


def write_weights(ob, names, W):
    ob.vertex_groups.clear()
    vgs = [ob.vertex_groups.new(name=n) for n in names]
    for j, n in enumerate(names):
        nz = np.nonzero(W[:, j] > 0)[0]
        if len(nz) == 0:
            continue
        vals = W[nz, j]
        q = np.round(vals * 1000).astype(int)
        for lv in np.unique(q):
            ids = nz[q == lv].tolist()
            vgs[j].add(ids, lv / 1000.0, 'REPLACE')


def adjacency(ob):
    me = ob.data
    e = np.empty(len(me.edges) * 2, dtype=np.int32)
    me.edges.foreach_get("vertices", e)
    return e.reshape(-1, 2)


def seg_dist(P, a, b):
    ab = b - a
    t = np.clip(((P - a) @ ab) / max(ab @ ab, 1e-12), 0, 1)
    return np.linalg.norm(P - (a + t[:, None] * ab), axis=1), t


def fix_weights(low, arm, design, fingers=True, smooth_extra=None):
    names = [b.name for b in arm.data.bones]
    bidx = {n: i for i, n in enumerate(names)}
    co = bu.mesh_verts(low)
    W = read_weights(low, names)
    x = co[:, 0]
    nb = len(names)

    # 0) end bones never deform
    for n in names:
        if is_end_bone(n):
            W[:, bidx[n]] = 0.0
    # 1) side isolation (no cross-talk between left/right limbs)
    for n in names:
        j = bidx[n]
        if "Left" in n:
            W[x < -0.015, j] = 0.0
        elif "Right" in n:
            W[x > 0.015, j] = 0.0
    # 2) unweighted verts -> nearest bone segment
    B = {n: (design.B[n][0], design.B[n][1]) for n in names}
    deform = [n for n in names if not is_end_bone(n)]
    zero = np.nonzero(W.sum(1) < 1e-4)[0]
    if len(zero):
        D = np.stack([seg_dist(co[zero], B[n][0], B[n][1])[0] for n in deform], 1)
        best = np.argmin(D, 1)
        for k, vi in enumerate(zero):
            W[vi, bidx[deform[best[k]]]] = 1.0
        stamp(f"weights: {len(zero)} unweighted verts assigned to nearest bone")
    # 3) fingers: deterministic chain weights
    for s, side in (((1, "Left"), (-1, "Right")) if fingers else ()):
        chains = []
        for f in ("Index", "Middle", "Ring", "Pinky"):
            J = [design.j(f"{side}Hand{f}{i}") for i in (1, 2, 3, 4)]
            chains.append((f, J, [f"mixamorig:{side}Hand{f}{i}" for i in (1, 2, 3)]))
        J = [design.j(f"{side}HandThumb{i}") for i in (1, 2, 3, 4)]
        chains.append(("Thumb", J, [f"mixamorig:{side}HandThumb{i}" for i in (1, 2, 3)]))
        cand = np.nonzero((s * x > 0.70))[0]
        P = co[cand]
        dists, params = [], []
        for f, J, bn in chains:
            segs = [seg_dist(P, J[i], J[i + 1]) for i in range(3)]
            Ls = [np.linalg.norm(J[i + 1] - J[i]) for i in range(3)]
            dmin = np.min(np.stack([sd[0] for sd in segs], 1), 1)
            # arc-length parameter, extended before J1 along the first segment direction
            d0 = (J[1] - J[0]) / Ls[0]
            pre = (P - J[0]) @ d0
            arc = np.where(pre < 0, pre, 0.0)
            arc = np.zeros(len(P))
            best = np.argmin(np.stack([sd[0] for sd in segs], 1), 1)
            for i in range(3):
                m = best == i
                arc[m] = sum(Ls[:i]) + segs[i][1][m] * Ls[i]
            arc = np.where(pre < 0, pre, arc)
            ext_d = np.where(pre < 0, np.linalg.norm(P - J[0] - np.outer(pre, d0), axis=1), dmin)
            dists.append(ext_d)
            params.append((arc, Ls))
        dists = np.stack(dists, 1)
        owner = np.argmin(dists, 1)
        hand_j = bidx[f"mixamorig:{side}Hand"]
        for ci, (f, J, bn) in enumerate(chains):
            arc, Ls = params[ci]
            m = (owner == ci) & (dists[:, ci] < (0.024 if f == "Thumb" else 0.017))
            if f == "Thumb":
                m &= arc > 0.30 * Ls[0]
            else:
                m &= arc > -0.016
            if not m.any():
                continue
            a = arc[m]
            b1, b2 = Ls[0], Ls[0] + Ls[1]
            bw = 0.0045
            w2 = hd.smoothstep(b1 - bw, b1 + bw, a) - hd.smoothstep(b2 - bw, b2 + bw, a)
            w3 = hd.smoothstep(b2 - bw, b2 + bw, a)
            w1 = 1.0 - w2 - w3
            if f == "Thumb":
                base = hd.smoothstep(0.30 * Ls[0], 0.55 * Ls[0], a)
            else:
                base = hd.smoothstep(-0.016, 0.004, a)
            rows = cand[m]
            old = W[rows].copy()
            Wn = np.zeros_like(old)
            Wn[:, bidx[bn[0]]] = w1
            Wn[:, bidx[bn[1]]] = w2
            Wn[:, bidx[bn[2]]] = w3
            if f == "Thumb":
                W[rows] = old * (1 - base)[:, None] + Wn * base[:, None]
            else:
                hand = np.zeros_like(old)
                hand[:, hand_j] = 1.0
                W[rows] = hand * (1 - base)[:, None] + Wn * base[:, None]
    # 4) joint smoothing (shoulders, elbows, hips, knees, neck, spine, wrists)
    edges = adjacency(low)
    nv = len(co)
    deg = np.bincount(edges.ravel(), minlength=nv).astype(float)
    mask = np.zeros(nv)
    for j, r in (("LeftArm", 0.13), ("RightArm", 0.13), ("LeftForeArm", 0.08), ("RightForeArm", 0.08),
                 ("LeftUpLeg", 0.17), ("RightUpLeg", 0.17), ("LeftLeg", 0.10), ("RightLeg", 0.10),
                 ("Neck", 0.07), ("Spine", 0.12), ("Spine1", 0.12), ("Spine2", 0.12),
                 ("LeftHand", 0.035), ("RightHand", 0.035), ("LeftFoot", 0.06), ("RightFoot", 0.06)):
        d = np.linalg.norm(co - design.j(j), axis=1)
        mask = np.maximum(mask, hd.smoothstep(r, r * 0.35, d))
    finger = np.abs(x) > 0.80
    mask[finger] = 0.0
    face = (co[:, 2] > 1.58)
    mask[face] = 0.0
    alpha = 0.55 * mask
    for it in range(10):
        acc = np.zeros_like(W)
        np.add.at(acc, edges[:, 0], W[edges[:, 1]])
        np.add.at(acc, edges[:, 1], W[edges[:, 0]])
        avg = acc / np.maximum(deg, 1)[:, None]
        W = W * (1 - alpha)[:, None] + avg * alpha[:, None]
    # 5) head region rigid to head/neck
    # 6) prune, limit 4, normalise
    W[W < 0.01] = 0.0
    order = np.argsort(-W, axis=1)
    keep = np.zeros_like(W, dtype=bool)
    rows = np.arange(nv)[:, None]
    keep[rows, order[:, :4]] = True
    W = np.where(keep, W, 0.0)
    W[W < 0.01] = 0.0
    W /= np.maximum(W.sum(1, keepdims=True), 1e-9)
    write_weights(low, names, W)
    stamp(f"weights fixed: max influences {int((W > 0).sum(1).max())}, "
          f"min total {W.sum(1).min():.3f}")


# ====================================================================== SHAPE KEYS
def gauss(co, c, R):
    d2 = ((co - np.asarray(c)) ** 2).sum(1)
    return np.exp(-d2 / (R * R)) * (d2 < (2.5 * R) ** 2)


def lid_motion(design, co, up_f, lo_f, meet=0.12, tuck=0.0):
    """Rotate upper/lower eyelid verts about each eye's horizontal axis."""
    out = np.zeros_like(co)
    Rl = design.EYE_R + design.LID_T
    for s in (1, -1):
        dx, dy, dz, u, v = design.eye_local(co[:, 0], co[:, 1], co[:, 2], s)
        r = np.sqrt(dx * dx + dy * dy + dz * dz)
        up, lo = design._lid_curves(u)
        region = (np.abs(u) < 0.020) & (dy < 0.003) & (r < 0.027)
        a_up = np.arcsin(np.clip((up + 0.10 * u) / Rl, -1, 1))
        a_lo = np.arcsin(np.clip((lo + 0.10 * u) / Rl, -1, 1))
        a_meet = a_lo + meet * (a_up - a_lo)
        corner = hd.smoothstep(0.0185, 0.0125, np.abs(u))
        wU = region * hd.smoothstep(up + 0.0135, up + 0.0055, v) * (v > up - 0.0006) * corner * hd.smoothstep(0.027, 0.019, r)
        wU = np.minimum(wU * 1.12, 1.0) * (wU > 0)
        wL = region * hd.smoothstep(lo - 0.0085, lo - 0.0030, v) * (v < lo + 0.0006) * corner * hd.smoothstep(0.027, 0.019, r)
        th = -(a_up - a_meet) * wU * up_f + (a_meet - a_lo) * wL * lo_f
        q, w = -dy, dz
        alpha = np.arctan2(w, q)
        rho = np.sqrt(q * q + w * w)
        q2, w2 = rho * np.cos(alpha + th), rho * np.sin(alpha + th)
        moved = th != 0
        out[:, 1] += np.where(moved, q - q2, 0.0)
        out[:, 2] += np.where(moved, w2 - w, 0.0)
        if tuck > 0:
            # eyeball surface inside the opening slides back so no sclera sliver survives the closed lids
            ball = (r < design.EYE_R + 0.0009) & (v < up + 0.0008) & (v > lo - 0.0008) & (np.abs(u) < design.EYE_A + 0.001) & (dy < 0)
            dirn = np.stack([dx, dy, dz], 1) / np.maximum(r, 1e-6)[:, None]
            out[ball] -= dirn[ball] * tuck
    return out


def shape_keys(low, design):
    co = bu.mesh_verts(low)
    nrm = bu.vertex_normals(low)
    MZ = design.MZ
    x, y, z = co[:, 0], co[:, 1], co[:, 2]
    face = ((y < -0.025) & (z > 1.56) & (z < 1.75) & (np.abs(x) < 0.075)).astype(float)
    reg = design.region(co)
    face *= (reg == hd.SKIN)

    def mirror_ctrl(c, delta, R, extra=None):
        d = np.zeros_like(co)
        for s in (1, -1):
            cc = (s * c[0], c[1], c[2])
            dd = np.array([s * delta[0], delta[1], delta[2]])
            w = gauss(co, cc, R)
            if extra is not None:
                w = w * extra
            d += w[:, None] * dd
        return d

    above = (z > MZ + 0.0003).astype(float)
    below = (z < MZ - 0.0003).astype(float)
    keys = {}
    # ---- Blink
    keys["Blink"] = lid_motion(design, co, 1.06, 1.0, meet=0.10, tuck=0.0025)
    # ---- Pain: inner brows pinched up and together, eyes narrowed, lips pressed, corners pulled down
    d = lid_motion(design, co, 0.45, 0.62, meet=0.30)
    d += mirror_ctrl((0.012, -0.083, 1.7030), (-0.0030, -0.0004, 0.0036), 0.0105)   # inner brow up + in
    d += mirror_ctrl((0.032, -0.080, 1.7065), (-0.0008, 0.0, 0.0006), 0.0110)
    d += mirror_ctrl((0.050, -0.074, 1.7045), (0.0, 0.0, -0.0010), 0.0100)          # outer brow slightly down
    d += gauss(co, (0.0, -0.0845, 1.7000), 0.0070)[:, None] * np.array([0, 0.0007, 0.0012])   # corrugator bunch
    d += mirror_ctrl((0.012, -0.0875, 1.6640), (-0.0003, -0.0003, 0.0011), 0.0080)  # nose wrinkle
    d += mirror_ctrl((0.040, -0.066, 1.6520), (0.0002, -0.0005, 0.0013), 0.0150)    # cheeks squeeze
    d += mirror_ctrl((0.0226, -0.0785, MZ + 0.0002), (0.0012, 0.0010, -0.0026), 0.0090)   # corners down
    d += gauss(co, (0.0, -0.0890, MZ + 0.0040), 0.0110)[:, None] * above[:, None] * np.array([0, 0.0009, -0.0005])  # upper lip pressed
    d += gauss(co, (0.0, -0.0880, MZ - 0.0060), 0.0110)[:, None] * below[:, None] * np.array([0, 0.0009, 0.0011])   # lower lip pressed up
    d += gauss(co, (0.0, -0.0730, 1.5920), 0.0140)[:, None] * np.array([0, -0.0004, 0.0014])                       # chin raise
    keys["Pain"] = d
    # ---- Relief: gentle closed-mouth smile, relaxed brows, soft eyes
    d = lid_motion(design, co, 0.14, 0.28, meet=0.30)
    d += mirror_ctrl((0.0226, -0.0785, MZ + 0.0002), (0.0026, 0.0018, 0.0042), 0.0110)   # corners up/back
    d += mirror_ctrl((0.012, -0.0880, MZ + 0.0030), (0.0006, 0.0003, 0.0004), 0.0080, above)
    d += mirror_ctrl((0.012, -0.0870, MZ - 0.0040), (0.0006, 0.0003, 0.0005), 0.0080, below)
    d += mirror_ctrl((0.040, -0.066, 1.6520), (0.0004, -0.0009, 0.0022), 0.0160)        # cheeks lift
    d += mirror_ctrl((0.012, -0.083, 1.7030), (0.0002, 0.0, -0.0006), 0.0110)           # brows relax
    keys["Relief"] = d
    for k in ("Blink", "Pain", "Relief"):
        keys[k] = keys[k] * face[:, None]
    # ---- BreathIn (chest / shoulders expand)
    ax = np.abs(x)
    top = (reg == hd.TOP).astype(float)
    chest = np.exp(-(((z - 1.33) / 0.12) ** 2 + (x / 0.17) ** 2)) * (ax < 0.24) * (z > 1.05) * (z < 1.50)
    push = 0.0042 * chest * (0.55 + 0.45 * (y < 0.0))
    d = nrm * push[:, None]
    sh = 0.0040 * hd.smoothstep(0.03, 0.13, ax) * hd.smoothstep(1.33, 1.44, z) * hd.smoothstep(0.46, 0.22, ax)
    d[:, 2] += sh
    keys["BreathIn"] = d * top[:, None] + np.where((reg == hd.SKIN)[:, None] & (z > 1.48)[:, None] & (z < 1.56)[:, None], 0.0, 0.0)

    if low.data.shape_keys is None:
        low.shape_key_add(name="Basis", from_mix=False)
    for name in ("Pain", "Relief", "Blink", "BreathIn"):
        kb = low.shape_key_add(name=name, from_mix=False)
        kb.data.foreach_set("co", (co + keys[name]).astype(np.float32).ravel())
        kb.value = 0.0
        mx = np.linalg.norm(keys[name], axis=1).max()
        stamp(f"shape key {name}: max displacement {mx*1000:.2f} mm, verts moved {(np.linalg.norm(keys[name], axis=1) > 1e-5).sum()}")


# ====================================================================== EXPORT / VERIFY
def finalize_parent(low, arm):
    mw = arm.matrix_world.copy()
    world = low.matrix_world.copy()
    low.parent = None
    low.data.transform(world, shape_keys=True)
    low.matrix_world = Matrix.Identity(4)
    low.data.transform(mw.inverted(), shape_keys=True)
    low.parent = arm
    low.matrix_parent_inverse = Matrix.Identity(4)
    low.matrix_basis = Matrix.Identity(4)
    if not any(m.type == 'ARMATURE' for m in low.modifiers):
        m = low.modifiers.new("Armature", 'ARMATURE')
        m.object = arm
    for m in low.modifiers:
        if m.type == 'ARMATURE':
            m.object = arm
    low.data.update()


def export_fbx(low, arm, path):
    if arm.animation_data:
        arm.animation_data.action = None
    for pb in arm.pose.bones:
        pb.location = (0, 0, 0)
        pb.rotation_quaternion = (1, 0, 0, 0)
        pb.rotation_euler = (0, 0, 0)
        pb.scale = (1, 1, 1)
    for o in bpy.context.view_layer.objects:
        o.select_set(False)
    arm.select_set(True)
    low.select_set(True)
    bpy.context.view_layer.objects.active = arm
    bpy.ops.export_scene.fbx(
        filepath=path, use_selection=True, object_types={'ARMATURE', 'MESH'},
        use_mesh_modifiers=False, mesh_smooth_type='FACE', use_tspace=True,
        use_triangles=True, add_leaf_bones=False, primary_bone_axis='Y', secondary_bone_axis='X',
        armature_nodetype='NULL', use_armature_deform_only=False, bake_anim=False,
        axis_forward='-Z', axis_up='Y', apply_unit_scale=True, apply_scale_options='FBX_SCALE_NONE',
        global_scale=1.0, bake_space_transform=False, path_mode='RELATIVE', embed_textures=False,
        use_custom_props=False)
    stamp(f"exported {path}")


def bone_snapshot(path):
    bu.reset_scene()
    bpy.ops.import_scene.fbx(filepath=path, automatic_bone_orientation=False, use_anim=False, ignore_leaf_bones=False)
    arm = next(o for o in bpy.data.objects if o.type == 'ARMATURE')
    mw = arm.matrix_world
    bones = {}
    for b in arm.data.bones:
        M = mw @ b.matrix_local
        bones[b.name] = {"parent": b.parent.name if b.parent else None,
                         "head": list(mw @ b.head_local), "tail": list(mw @ b.tail_local),
                         "rot": [list(r) for r in M.to_3x3().normalized()]}
    meshes = []
    for o in bpy.data.objects:
        if o.type == 'MESH':
            me = o.data
            me.calc_loop_triangles()
            meshes.append({"name": o.name, "tris": len(me.loop_triangles), "verts": len(me.vertices),
                           "materials": [m.name for m in me.materials if m],
                           "shape_keys": [k.name for k in me.shape_keys.key_blocks] if me.shape_keys else [],
                           "vgroups": len(o.vertex_groups), "uv_layers": [u.name for u in me.uv_layers],
                           "dims": list(o.dimensions), "world_bbox_z": [min((o.matrix_world @ Vector(c)).z for c in o.bound_box),
                                                                         max((o.matrix_world @ Vector(c)).z for c in o.bound_box)]})
    return {"armature_obj": {"name": arm.name, "loc": list(arm.location), "rot": list(arm.rotation_euler),
                             "scale": list(arm.scale)}, "bones": bones, "meshes": meshes}


def verify(src, out, report_path):
    a = bone_snapshot(src)
    b = bone_snapshot(out)
    na, nb = set(a["bones"]), set(b["bones"])
    rep = {"bone_count_src": len(na), "bone_count_out": len(nb), "missing": sorted(na - nb), "extra": sorted(nb - na)}
    dpos, drot, parent_mismatch = 0.0, 0.0, []
    for n in na & nb:
        A, B = a["bones"][n], b["bones"][n]
        if A["parent"] != B["parent"]:
            parent_mismatch.append(n)
        dpos = max(dpos, float(np.abs(np.array(A["head"]) - np.array(B["head"])).max()),
                   float(np.abs(np.array(A["tail"]) - np.array(B["tail"])).max()))
        drot = max(drot, float(np.abs(np.array(A["rot"]) - np.array(B["rot"])).max()))
    rep.update({"parent_mismatch": parent_mismatch, "max_pos_delta_m": dpos, "max_rot_matrix_delta": drot,
                "armature_src": a["armature_obj"], "armature_out": b["armature_obj"], "meshes_out": b["meshes"]})
    rep["identical"] = (not rep["missing"] and not rep["extra"] and not parent_mismatch and dpos < 1e-4 and drot < 1e-3)
    with open(report_path, "w") as f:
        json.dump(rep, f, indent=1)
    stamp(f"verify: identical={rep['identical']} dpos={dpos:.2e} drot={drot:.2e} meshes={b['meshes']}")
    return rep


# ====================================================================== PREVIEWS
def load_seated(arm, path):
    before = set(bpy.data.objects)
    bpy.ops.import_scene.fbx(filepath=path, automatic_bone_orientation=False, use_anim=True, ignore_leaf_bones=False)
    new = [o for o in bpy.data.objects if o not in before]
    src = next(o for o in new if o.type == 'ARMATURE')
    act = src.animation_data.action
    if arm.animation_data is None:
        arm.animation_data_create()
    arm.animation_data.action = act
    try:
        if getattr(act, "slots", None) and len(act.slots):
            arm.animation_data.action_slot = act.slots[0]
    except Exception as e:
        log("slot assign:", e)
    for o in new:
        bpy.data.objects.remove(o)
    fr = act.frame_range
    return act, (int(fr[0]), int(fr[1]))


def eval_bbox(ob):
    dg = bpy.context.evaluated_depsgraph_get()
    ev = ob.evaluated_get(dg)
    me = ev.to_mesh()
    co = np.empty(len(me.vertices) * 3, dtype=np.float32)
    me.vertices.foreach_get("co", co)
    co = co.reshape(-1, 3)
    mw = np.array(ob.matrix_world)
    co = co @ mw[:3, :3].T + mw[:3, 3]
    ev.to_mesh_clear()
    return co.min(0), co.max(0)


def previews(low, arm, design, prev, seated_path, face=(0, -0.02, 1.672), extra_keys=()):
    sc = bpy.context.scene
    final_materials(low)
    eng = bu.setup_render((800, 1100), samples=48)
    stamp(f"preview engine {eng}")
    try:
        sc.eevee.use_shadows = True
    except Exception:
        pass
    bu.ground_plane(color=(0.24, 0.27, 0.22))
    paths = []

    def shot(name, target, height, direction, lens=50, res=(800, 1100)):
        sc.render.resolution_x, sc.render.resolution_y = res
        bu.frame_camera("Cam", target, height, direction, lens=lens)
        p = os.path.join(prev, name + ".png")
        bu.render_to(p)
        paths.append(p)
    sc.render.resolution_x, sc.render.resolution_y = (1400, 900)
    bu.camera_look("Cam", (0, -6, 0.93), (0, 0, 0.93), ortho_scale=2.25)
    p = os.path.join(prev, "final_front.png")
    bu.render_to(p)
    paths.append(p)
    shot("final_three_quarter", (0, 0, 0.92), 1.95, (-0.75, -1, 0.15))
    shot("final_side", (0, 0, 0.92), 1.95, (-1, 0, 0.05))
    shot("final_back", (0, 0, 0.92), 1.95, (0.5, 1, 0.12))
    shot("final_face", face, 0.30, (-0.35, -1, 0.08), lens=85, res=(900, 900))
    shot("final_face_front", face, 0.28, (0, -1, 0.03), lens=85, res=(900, 900))
    shot("final_face_profile", face, 0.30, (-1, 0.0, 0.03), lens=85, res=(900, 900))
    # ~1 m VR distance, neutral lighting, 90 deg-ish headset FOV crop
    sc.render.resolution_x, sc.render.resolution_y = (900, 900)
    bu.camera_look("Cam", (face[0] - 0.25, face[1] - 0.97, face[2] + 0.05), face, lens=30)
    p = os.path.join(prev, "final_vr_1m.png")
    bu.render_to(p)
    paths.append(p)
    shot("final_right_forearm", (-0.58, 0.05, 1.43), 0.42, (-0.3, -1, 0.6), lens=60, res=(1000, 800))
    # expressions
    keys = low.data.shape_keys.key_blocks
    for kname in ("Pain", "Relief", "Blink") + tuple(extra_keys):
        for k in keys:
            k.value = 0.0
        keys[kname].value = 1.0
        shot(f"final_key_{kname}", face, 0.24, (-0.25, -1, 0.05), lens=85, res=(700, 700))
    for k in keys:
        k.value = 0.0
    # seated test pose
    act, (f0, f1) = load_seated(arm, seated_path)
    fmid = (f0 + f1) // 2
    sc.frame_set(fmid)
    lo, hi = eval_bbox(low)
    c = (lo + hi) / 2
    h = float(max(hi[2] - lo[2], 0.6))
    log(f"seated bbox lo={lo.round(3)} hi={hi.round(3)} frames {f0}-{f1}")
    g = bpy.data.objects.get("PreviewGround")
    if g:
        g.location.z = float(lo[2])
    shot("final_seated_three_quarter", tuple(c), h * 1.25, (-0.8, -1, 0.35), lens=50, res=(1000, 900))
    shot("final_seated_side", tuple(c), h * 1.25, (-1, 0.05, 0.12), lens=50, res=(1000, 900))
    shot("final_seated_front", tuple(c), h * 1.25, (0.05, -1, 0.25), lens=50, res=(1000, 900))
    shot("final_seated_back", tuple(c), h * 1.25, (0.6, 1, 0.35), lens=50, res=(1000, 900))
    # second frame of the clip for a different pose
    sc.frame_set(f0 + (f1 - f0) // 5)
    shot("final_seated_frameB", tuple(c), h * 1.25, (-0.8, -1, 0.35), lens=50, res=(1000, 900))
    arm.animation_data.action = None
    return paths


# ====================================================================== RUN
def run(args, arm, design, g):
    G.update(g)
    G["TEX_DIR"] = g["TEX_DIR"]
    G.setdefault("HI_VOXEL_BODY", 0.0025)
    G.setdefault("HI_VOXEL_HEAD", 0.0010)
    G.setdefault("HI_VOXEL_HAND", 0.00125)
    cache = os.path.join(args["cache"], "hiker_baked.blend")
    if args["resume"] and os.path.exists(cache):
        bpy.ops.wm.open_mainfile(filepath=cache)
        arm = next(o for o in bpy.data.objects if o.type == 'ARMATURE')
        low = bpy.data.objects["HikerCharacter"]
        stamp("resumed from cache")
    else:
        low = make_low(design)
        highs = make_high(design)
        bake_maps(low, highs, design, args["bake_size"])
        for h in highs:
            bpy.data.objects.remove(h)
        bpy.ops.wm.save_as_mainfile(filepath=cache, compress=True)
        stamp(f"cached {cache}")
    skin(low, arm, design)
    shape_keys(low, design)
    finalize_parent(low, arm)
    final_materials(low)
    stamp(f"final: {bu.tri_count(low)} tris, {len(low.data.vertices)} verts, materials {[m.name for m in low.data.materials]}")
    export_fbx(low, arm, g["OUT_FBX"])
    bpy.ops.wm.save_as_mainfile(filepath=os.path.join(args["cache"], "hiker_final.blend"), compress=True)
    if not args["no_previews"]:
        previews(low, arm, design, g["PREV"], g["SEATED_FBX"])
    verify(g["SRC_FBX"], g["OUT_FBX"], os.path.join(g["PREV"], "hiker_verify.json"))
