"""Shared helpers for the SplintIt PARK environment asset pipeline (Blender 5.x, headless).

Conventions
-----------
* Blender space is Z-up, metres. Every exported model has its pivot at the bottom centre of its
  footprint, faces "front" towards Blender -Y, and is exported with axis_forward='-Z', axis_up='Y'
  so Unity sees Y-up, front = -Z ... the Unity builder only relies on the footprint/pivot and applies
  its own yaw, so the facing convention is documented in the C# helpers (ParkArtLoad*).
* All park props share ONE 1024 gradient atlas (Tiny Treats palette, CC0) -> one material, few
  draw calls. Cells are 8 columns x 4 rows (128 px). cell_uv(col,row,t) returns the UV inside a cell
  where t = 0 bottom (darker) .. 1 top (lighter) of the vertical gradient.
* City buildings use the KayKit City Builder Bits atlas (CC0) as a second material.
"""

import math
import os

import bmesh
import bpy
from mathutils import Matrix, Vector

ATLAS_COLS = 8
ATLAS_ROWS = 4


def reset():
    bpy.ops.wm.read_factory_settings(use_empty=True)
    bpy.context.scene.unit_settings.system = 'METRIC'
    bpy.context.scene.unit_settings.scale_length = 1.0


def cell_uv(col, row, t, u_jit=0.0):
    """UV inside atlas cell (col 0..7 left->right, row 0..3 top->bottom); t=0 bottom, 1 top."""
    t = min(max(t, 0.0), 1.0)
    margin = 0.12
    u = (col + 0.5 + max(-0.35, min(0.35, u_jit))) / ATLAS_COLS
    v_lo = 1.0 - (row + 1) / ATLAS_ROWS
    v = v_lo + (margin + t * (1.0 - 2 * margin)) / ATLAS_ROWS
    return (u, v)


def uv_cell_of(u, v):
    col = int(math.floor((u % 1.0) * ATLAS_COLS))
    row = int(math.floor((1.0 - (v % 1.0)) * ATLAS_ROWS))
    return (min(col, ATLAS_COLS - 1), min(row, ATLAS_ROWS - 1))


def import_gltf(path):
    before = set(bpy.data.objects)
    bpy.ops.import_scene.gltf(filepath=path)
    return [o for o in bpy.data.objects if o not in before]


def join_meshes(objs, name):
    """Bake parents/transforms and join every mesh into one object called name."""
    meshes = [o for o in objs if o.type == 'MESH']
    for o in meshes:
        mw = o.matrix_world.copy()
        o.parent = None
        o.matrix_world = mw
    for o in objs:
        if o.type != 'MESH':
            bpy.data.objects.remove(o, do_unlink=True)
    bpy.ops.object.select_all(action='DESELECT')
    for o in meshes:
        o.select_set(True)
    bpy.context.view_layer.objects.active = meshes[0]
    if len(meshes) > 1:
        bpy.ops.object.join()
    ob = bpy.context.view_layer.objects.active
    bpy.ops.object.transform_apply(location=True, rotation=True, scale=True)
    ob.name = name
    ob.data.name = name
    return ob


def transform(ob, scale=(1, 1, 1), yaw_deg=0.0):
    m = Matrix.Rotation(math.radians(yaw_deg), 4, 'Z') @ Matrix.Diagonal((scale[0], scale[1], scale[2], 1.0))
    ob.data.transform(m)
    if m.determinant() < 0:
        ob.data.flip_normals()
    ob.data.update()


def pivot_bottom_centre(ob):
    vs = [v.co for v in ob.data.vertices]
    mn = Vector((min(v.x for v in vs), min(v.y for v in vs), min(v.z for v in vs)))
    mx = Vector((max(v.x for v in vs), max(v.y for v in vs), max(v.z for v in vs)))
    off = Vector(((mn.x + mx.x) * 0.5, (mn.y + mx.y) * 0.5, mn.z))
    ob.data.transform(Matrix.Translation(-off))
    ob.data.update()
    return mx - mn


def single_material(ob, mat_name):
    mat = bpy.data.materials.get(mat_name) or bpy.data.materials.new(mat_name)
    ob.data.materials.clear()
    ob.data.materials.append(mat)
    for p in ob.data.polygons:
        p.material_index = 0


def tri_count(ob):
    return sum(len(p.vertices) - 2 for p in ob.data.polygons)


def decimate(ob, ratio):
    if ratio >= 0.999:
        return
    mod = ob.modifiers.new("dec", 'DECIMATE')
    mod.ratio = ratio
    mod.use_collapse_triangulate = True
    bpy.context.view_layer.objects.active = ob
    bpy.ops.object.modifier_apply(modifier=mod.name)


def cells_used(ob):
    uvl = ob.data.uv_layers.active
    used = {}
    if uvl is None:
        return used
    for p in ob.data.polygons:
        u = sum(uvl.data[li].uv.x for li in p.loop_indices) / len(p.loop_indices)
        v = sum(uvl.data[li].uv.y for li in p.loop_indices) / len(p.loop_indices)
        c = uv_cell_of(u, v)
        used[c] = used.get(c, 0) + 1
    return used


def remap_cells(ob, mapping):
    """mapping {(col,row): (col,row)} moves the UVs of faces in a source cell into the target cell."""
    uvl = ob.data.uv_layers.active
    for p in ob.data.polygons:
        u = sum(uvl.data[li].uv.x for li in p.loop_indices) / len(p.loop_indices)
        v = sum(uvl.data[li].uv.y for li in p.loop_indices) / len(p.loop_indices)
        c = uv_cell_of(u, v)
        if c in mapping:
            dc, dr = mapping[c][0] - c[0], mapping[c][1] - c[1]
            for li in p.loop_indices:
                uvl.data[li].uv.x += dc / ATLAS_COLS
                uvl.data[li].uv.y -= dr / ATLAS_ROWS


def export_fbx(ob, path):
    os.makedirs(os.path.dirname(path), exist_ok=True)
    bpy.ops.object.select_all(action='DESELECT')
    ob.select_set(True)
    bpy.context.view_layer.objects.active = ob
    bpy.ops.export_scene.fbx(
        filepath=path, use_selection=True, object_types={'MESH'},
        apply_unit_scale=True, apply_scale_options='FBX_SCALE_ALL', global_scale=1.0,
        axis_forward='-Z', axis_up='Y', bake_space_transform=True,
        use_mesh_modifiers=True, mesh_smooth_type='OFF', use_tspace=False,
        add_leaf_bones=False, bake_anim=False, path_mode='STRIP', embed_textures=False)


def new_mesh_object(name, bm):
    me = bpy.data.meshes.new(name)
    bm.to_mesh(me)
    bm.free()
    ob = bpy.data.objects.new(name, me)
    bpy.context.scene.collection.objects.link(ob)
    return ob


def shade_smooth(ob, angle_deg=60.0):
    for p in ob.data.polygons:
        p.use_smooth = True
    try:
        bpy.context.view_layer.objects.active = ob
        ob.select_set(True)
        bpy.ops.object.shade_auto_smooth(angle=math.radians(angle_deg))
    except Exception:
        pass
