"""Shared Blender helpers for the hiking environment scripts (Blender 5.x, headless)."""
import bpy, bmesh, math, os


def reset():
    bpy.ops.wm.read_factory_settings(use_empty=True)


def select_only(objs):
    bpy.ops.object.select_all(action="DESELECT")
    for o in objs:
        o.select_set(True)
    bpy.context.view_layer.objects.active = objs[0]


def apply_all(o):
    select_only([o])
    bpy.ops.object.transform_apply(location=True, rotation=True, scale=True)


def join(objs, name):
    select_only(objs)
    if len(objs) > 1:
        bpy.ops.object.join()
    o = bpy.context.view_layer.objects.active
    o.name = name
    o.data.name = name
    return o


def base_pivot(o, center_xy=True):
    """Move geometry so the bottom centre of the bounding box sits at the origin."""
    apply_all(o)
    vs = [v.co for v in o.data.vertices]
    mn = [min(v[i] for v in vs) for i in range(3)]
    mx = [max(v[i] for v in vs) for i in range(3)]
    off = ((mn[0] + mx[0]) / 2 if center_xy else 0, (mn[1] + mx[1]) / 2 if center_xy else 0, mn[2])
    for v in o.data.vertices:
        v.co.x -= off[0]; v.co.y -= off[1]; v.co.z -= off[2]
    o.location = (0, 0, 0)


def tris(o):
    return sum(len(p.vertices) - 2 for p in o.data.polygons)


def decimate(o, target):
    t = tris(o)
    if t <= target:
        return
    bm = bmesh.new(); bm.from_mesh(o.data)        # scans often ship split vertices: weld first or collapse stalls
    bmesh.ops.remove_doubles(bm, verts=bm.verts[:], dist=1e-5)
    bm.to_mesh(o.data); bm.free()
    t = tris(o)
    select_only([o])
    m = o.modifiers.new("dec", "DECIMATE")
    m.ratio = max(0.001, target / t)
    m.use_collapse_triangulate = True
    bpy.ops.object.modifier_apply(modifier=m.name)
    if tris(o) > target * 1.5:                      # stubborn mesh: planar pass then another collapse
        m = o.modifiers.new("dec2", "DECIMATE"); m.decimate_type = "DISSOLVE"; m.angle_limit = 0.06
        bpy.ops.object.modifier_apply(modifier=m.name)
        triangulate(o)
        if tris(o) > target:
            m = o.modifiers.new("dec3", "DECIMATE"); m.ratio = max(0.001, target / tris(o))
            bpy.ops.object.modifier_apply(modifier=m.name)


def smooth_by_angle(o, deg=50.0):
    select_only([o])
    try:
        bpy.ops.mesh.customdata_custom_splitnormals_clear()
    except Exception:
        pass
    bpy.ops.object.shade_smooth_by_angle(angle=math.radians(deg))


def triangulate(o):
    bm = bmesh.new(); bm.from_mesh(o.data)
    bmesh.ops.triangulate(bm, faces=bm.faces[:])
    bm.to_mesh(o.data); bm.free()


def duplicate(o, name):
    c = o.copy(); c.data = o.data.copy()
    c.name = name; c.data.name = name
    bpy.context.collection.objects.link(c)
    return c


def export_fbx(objs, path):
    os.makedirs(os.path.dirname(path), exist_ok=True)
    for o in objs:
        # bake any modifier stack ("Smooth by Angle" is a geometry-nodes modifier in 4.1+)
        select_only([o])
        for m in list(o.modifiers):
            try:
                bpy.ops.object.modifier_apply(modifier=m.name)
            except Exception:
                o.modifiers.remove(m)
        triangulate(o)
    select_only(objs)
    bpy.ops.export_scene.fbx(filepath=path, use_selection=True, object_types={"MESH"},
                             apply_scale_options="FBX_SCALE_ALL", axis_forward="-Z", axis_up="Y",
                             bake_space_transform=True, use_mesh_modifiers=True, mesh_smooth_type="OFF",
                             add_leaf_bones=False, use_tspace=False, path_mode="STRIP", embed_textures=False,
                             colors_type="LINEAR")
    print("exported", path, [(o.name, tris(o)) for o in objs])
