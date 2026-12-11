"""Blender helpers for the hiker build: mesh creation, rendering, camera framing."""
import math
import bpy
import bmesh
import numpy as np
from mathutils import Vector, Matrix


def log(*a):
    print("[hiker]", *a, flush=True)


def reset_scene():
    bpy.ops.wm.read_factory_settings(use_empty=True)


def import_character(path):
    bpy.ops.import_scene.fbx(filepath=path, automatic_bone_orientation=False, use_anim=False,
                             ignore_leaf_bones=False)
    arm = next(o for o in bpy.data.objects if o.type == 'ARMATURE')
    return arm


def bone_dict(arm):
    mw = arm.matrix_world
    out = {}
    for b in arm.data.bones:
        out[b.name] = (np.array(mw @ b.head_local), np.array(mw @ b.tail_local))
    return out


def mesh_from_arrays(name, verts, faces, link=True):
    """faces: (F,4) or (F,3) int array."""
    verts = np.asarray(verts, dtype=np.float32)
    faces = np.asarray(faces, dtype=np.int32)
    n = faces.shape[1]
    me = bpy.data.meshes.new(name)
    me.vertices.add(len(verts))
    me.vertices.foreach_set("co", verts.ravel())
    me.loops.add(len(faces) * n)
    me.loops.foreach_set("vertex_index", faces.ravel())
    me.polygons.add(len(faces))
    me.polygons.foreach_set("loop_start", np.arange(0, len(faces) * n, n, dtype=np.int32))
    try:
        me.polygons.foreach_set("loop_total", np.full(len(faces), n, dtype=np.int32))
    except Exception:
        pass
    me.update(calc_edges=True)
    me.validate(clean_customdata=False)
    ob = bpy.data.objects.new(name, me)
    if link:
        bpy.context.scene.collection.objects.link(ob)
    return ob


def mesh_verts(ob):
    me = ob.data
    co = np.empty(len(me.vertices) * 3, dtype=np.float32)
    me.vertices.foreach_get("co", co)
    return co.reshape(-1, 3).astype(np.float64)


def set_mesh_verts(ob, co):
    ob.data.vertices.foreach_set("co", np.asarray(co, dtype=np.float32).ravel())
    ob.data.update()


def face_centers(ob):
    me = ob.data
    c = np.empty(len(me.polygons) * 3, dtype=np.float32)
    me.polygons.foreach_get("center", c)
    return c.reshape(-1, 3).astype(np.float64)


def vertex_normals(ob):
    me = ob.data
    n = np.empty(len(me.vertices) * 3, dtype=np.float32)
    me.vertices.foreach_get("normal", n)
    return n.reshape(-1, 3).astype(np.float64)


def set_vertex_colors(ob, rgb, name="Col"):
    me = ob.data
    if name in me.color_attributes:
        me.color_attributes.remove(me.color_attributes[name])
    a = me.color_attributes.new(name, 'FLOAT_COLOR', 'POINT')
    rgba = np.ones((len(rgb), 4), dtype=np.float32)
    rgba[:, :3] = rgb
    a.data.foreach_set("color", rgba.ravel())
    me.color_attributes.active_color = a
    return a


def tri_count(ob):
    me = ob.data
    me.calc_loop_triangles()
    return len(me.loop_triangles)


def apply_modifiers_eval(ob):
    """Bake the modifier stack into the mesh without bpy.ops."""
    dg = bpy.context.evaluated_depsgraph_get()
    ev = ob.evaluated_get(dg)
    me = bpy.data.meshes.new_from_object(ev, preserve_all_data_layers=True, depsgraph=dg)
    old = ob.data
    ob.modifiers.clear()
    ob.data = me
    bpy.data.meshes.remove(old)


def set_active(ob, select_only=True):
    if select_only:
        for o in bpy.context.view_layer.objects:
            o.select_set(False)
    ob.select_set(True)
    bpy.context.view_layer.objects.active = ob


def smooth_shading(ob):
    me = ob.data
    me.polygons.foreach_set("use_smooth", np.ones(len(me.polygons), dtype=bool))
    me.update()


# ------------------------------------------------------------------ materials
def vcol_material(name="VCol", rough=0.6):
    m = bpy.data.materials.get(name) or bpy.data.materials.new(name)
    m.use_nodes = True
    nt = m.node_tree
    nt.nodes.clear()
    out = nt.nodes.new("ShaderNodeOutputMaterial")
    bs = nt.nodes.new("ShaderNodeBsdfPrincipled")
    ca = nt.nodes.new("ShaderNodeVertexColor")
    ca.layer_name = "Col"
    nt.links.new(ca.outputs["Color"], bs.inputs["Base Color"])
    bs.inputs["Roughness"].default_value = rough
    nt.links.new(bs.outputs["BSDF"], out.inputs["Surface"])
    return m


# ------------------------------------------------------------------ render
def setup_render(res=(900, 1200), engine=None, samples=32):
    sc = bpy.context.scene
    chosen = None
    for e in ([engine] if engine else []) + ['BLENDER_EEVEE', 'BLENDER_EEVEE_NEXT', 'CYCLES']:
        try:
            sc.render.engine = e
            chosen = e
            break
        except TypeError:
            continue
    if chosen == 'CYCLES':
        sc.cycles.device = 'CPU'
        sc.cycles.samples = samples
        try:
            sc.cycles.use_denoising = True
        except Exception:
            pass
    else:
        try:
            sc.eevee.taa_render_samples = samples
        except Exception:
            pass
    sc.render.resolution_x, sc.render.resolution_y = res
    sc.render.resolution_percentage = 100
    sc.render.film_transparent = False
    try:
        sc.view_settings.view_transform = 'Standard'
        sc.view_settings.look = 'None'
        sc.view_settings.exposure = -0.3
    except Exception:
        pass
    if sc.world is None:
        sc.world = bpy.data.worlds.new("World")
    w = sc.world
    w.use_nodes = True
    bg = w.node_tree.nodes.get("Background")
    if bg is None:
        bg = w.node_tree.nodes.new("ShaderNodeBackground")
        w.node_tree.links.new(bg.outputs[0], w.node_tree.nodes.new("ShaderNodeOutputWorld").inputs[0])
    bg.inputs[0].default_value = (0.42, 0.46, 0.52, 1.0)
    bg.inputs[1].default_value = 0.38
    # lights
    for o in [o for o in bpy.data.objects if o.type == 'LIGHT']:
        bpy.data.objects.remove(o)

    def light(name, kind, loc, energy, size, color=(1, 1, 1), target=(0, 0, 1.0)):
        ld = bpy.data.lights.new(name, kind)
        ld.energy = energy
        ld.color = color
        if kind == 'AREA':
            ld.size = size
        ob = bpy.data.objects.new(name, ld)
        sc.collection.objects.link(ob)
        ob.location = loc
        d = Vector(target) - Vector(loc)
        ob.rotation_euler = d.to_track_quat('-Z', 'Y').to_euler()
        return ob
    light("Key", 'AREA', (-1.6, -2.4, 2.6), 300, 2.0, (1.0, 0.96, 0.9))
    light("Fill", 'AREA', (2.2, -1.8, 1.4), 100, 3.0, (0.85, 0.9, 1.0))
    light("Rim", 'AREA', (0.8, 2.6, 2.4), 260, 2.0, (1.0, 1.0, 1.0))
    return chosen


def ground_plane(size=6.0, z=0.0, color=(0.30, 0.31, 0.29)):
    me = bpy.data.meshes.new("PreviewGround")
    s = size / 2
    me.from_pydata([(-s, -s, z), (s, -s, z), (s, s, z), (-s, s, z)], [], [(0, 1, 2, 3)])
    ob = bpy.data.objects.new("PreviewGround", me)
    bpy.context.scene.collection.objects.link(ob)
    m = bpy.data.materials.new("PreviewGroundMat")
    m.use_nodes = True
    m.node_tree.nodes["Principled BSDF"].inputs["Base Color"].default_value = (*color, 1)
    m.node_tree.nodes["Principled BSDF"].inputs["Roughness"].default_value = 0.9
    me.materials.append(m)
    return ob


def camera_look(name, loc, target, lens=50.0, ortho_scale=None):
    sc = bpy.context.scene
    cam = bpy.data.objects.get(name)
    if cam is None:
        cd = bpy.data.cameras.new(name)
        cam = bpy.data.objects.new(name, cd)
        sc.collection.objects.link(cam)
    cam.location = loc
    d = Vector(target) - Vector(loc)
    cam.rotation_euler = d.to_track_quat('-Z', 'Y').to_euler()
    if ortho_scale:
        cam.data.type = 'ORTHO'
        cam.data.ortho_scale = ortho_scale
    else:
        cam.data.type = 'PERSP'
        cam.data.lens = lens
    cam.data.clip_start = 0.01
    cam.data.clip_end = 100
    sc.camera = cam
    return cam


def frame_camera(name, target, height, direction, aspect=0.75, lens=50.0, margin=1.12):
    """Place a perspective camera looking along -direction at target so `height` m fits."""
    sensor = 36.0  # default sensor width (fit = AUTO uses larger dimension)
    # vertical fov when portrait (res_y > res_x): sensor applies to the larger (vertical) side
    fov = 2 * math.atan(sensor / (2 * lens))
    dist = (height * margin / 2) / math.tan(fov / 2)
    d = Vector(direction).normalized()
    loc = Vector(target) + d * dist
    return camera_look(name, loc, target, lens)


def render_to(path):
    sc = bpy.context.scene
    sc.render.filepath = path
    sc.render.image_settings.file_format = 'PNG'
    bpy.ops.render.render(write_still=True)
    log("rendered", path)


def delete_faces_where(ob, mask_fn):
    """Delete faces whose centre satisfies mask_fn(centers (F,3)) -> bool array."""
    import bmesh as _bm
    c = face_centers(ob)
    kill = mask_fn(c)
    if not kill.any():
        return 0
    bm = _bm.new()
    bm.from_mesh(ob.data)
    bm.faces.ensure_lookup_table()
    faces = [bm.faces[i] for i in np.nonzero(kill)[0]]
    _bm.ops.delete(bm, geom=faces, context='FACES')
    bm.to_mesh(ob.data)
    bm.free()
    ob.data.update()
    return int(kill.sum())
