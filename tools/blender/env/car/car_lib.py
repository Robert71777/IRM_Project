"""Shared helpers for the Car-breakdown environment Blender scripts (Blender 5.x, headless).

Coordinate convention: geometry is authored in UNITY space mapped onto Blender axes as
    Blender X = Unity x (right), Blender Y = Unity z (forward), Blender Z = Unity y (up)
(use U(x, y, z) with Unity-ordered arguments). export_fbx() rotates everything 180 deg about Z
before writing with axis_forward='-Z', axis_up='Y', which lands the vertices in Unity at exactly
the authored (x, y, z).

Colouring: every palette part gets UVs that point at a flat cell or a gradient strip of
T_CarPalette.png (see car_palette.json / make_car_atlas.py) so nearly all props share ONE material.
Special targets ('glass', 'tail', 'hazard', 'triangle', 'decal') are exported as separate objects.
"""
import bpy, bmesh, json, math, os
from mathutils import Vector, Matrix

HERE = os.path.dirname(os.path.abspath(__file__))
PAL = json.load(open(os.path.join(HERE, "car_palette.json")))
FLAT = {e[0]: i for i, e in enumerate(PAL["flat"])}
GRAD = {e[0]: i for i, e in enumerate(PAL["grad"])}
DECAL_RECTS = {   # x, y, w, h in pixels (top-left origin) of T_CarDecals.png (1024^2)
    "speed": (0, 0, 256, 256), "deer": (256, 0, 256, 256), "priority": (512, 0, 256, 256), "km": (768, 0, 256, 256),
    "plate": (0, 256, 512, 128), "direction": (512, 256, 512, 128), "farmshop": (512, 384, 512, 128),
    "farmhouse": (0, 512, 512, 512), "tractor": (512, 512, 512, 512),
}
SPECIAL = ("glass", "tail", "hazard", "triangle", "decal")


def U(x, y, z):
    return Vector((x, z, y))


def reset():
    bpy.ops.wm.read_factory_settings(use_empty=True)


# ------------------------------------------------------------------ palette UVs

def flat_uv(name):
    i = FLAT[name]
    return ((i % 16) * 16 + 8) / 256.0, 1.0 - ((i // 16) * 16 + 8) / 256.0


def grad_uv(name, t):
    j = GRAD[name]
    t = min(1.0, max(0.0, t))
    py = 255.5 - t * 63.0
    return (j * 16 + 8) / 256.0, 1.0 - py / 256.0


def decal_uv(rect, s, t):
    x, y, w, h = DECAL_RECTS[rect]
    return (x + s * w) / 1024.0, 1.0 - (y + (1.0 - t) * h) / 1024.0


def _uv_layer(me):
    return me.uv_layers[0] if me.uv_layers else me.uv_layers.new(name="UVMap")


def set_target(obj, target):
    obj["target"] = target
    return obj


def paint(obj, cls, grad_range=None, grad_axis=2):
    """Colour a whole object: cls is a flat cell name or a gradient name (needs grad_range=(lo,hi) along
    grad_axis in object-local Blender coordinates, default Z = up)."""
    me = obj.data
    uv = _uv_layer(me)
    if cls in GRAD:
        lo, hi = grad_range if grad_range else _range(me, grad_axis)
        for poly in me.polygons:
            for li in poly.loop_indices:
                co = me.vertices[me.loops[li].vertex_index].co
                uv.data[li].uv = grad_uv(cls, (co[grad_axis] - lo) / max(1e-6, hi - lo))
    else:
        u = flat_uv(cls)
        for d in uv.data:
            d.uv = u
    set_target(obj, obj.get("target", "palette"))
    return obj


def _range(me, axis):
    vals = [v.co[axis] for v in me.vertices]
    return (min(vals), max(vals)) if vals else (0.0, 1.0)


def paint_faces(obj, fn):
    """fn(poly_center: Vector, normal: Vector) -> flat cell name. Object must be in world == local space."""
    me = obj.data
    uv = _uv_layer(me)
    for poly in me.polygons:
        u = flat_uv(fn(poly.center, poly.normal))
        for li in poly.loop_indices:
            uv.data[li].uv = u
    obj["target"] = "palette"
    return obj


def paint_decal(obj, rect, axes=(0, 2), flip_s=False):
    """Planar-project a decal rect onto the object's bounds along the two given local axes (s, t)."""
    me = obj.data
    uv = _uv_layer(me)
    a, b = axes
    alo, ahi = _range(me, a)
    blo, bhi = _range(me, b)
    for poly in me.polygons:
        for li in poly.loop_indices:
            co = me.vertices[me.loops[li].vertex_index].co
            s = (co[a] - alo) / max(1e-6, ahi - alo)
            if flip_s: s = 1.0 - s
            t = (co[b] - blo) / max(1e-6, bhi - blo)
            uv.data[li].uv = decal_uv(rect, s, t)
    obj["target"] = "decal"
    return obj


# ------------------------------------------------------------------ mesh primitives (world space, Blender axes)

def new_obj(name, bm):
    me = bpy.data.meshes.new(name)
    bm.to_mesh(me)
    bm.free()
    ob = bpy.data.objects.new(name, me)
    bpy.context.scene.collection.objects.link(ob)
    return ob


def from_pydata(name, verts, faces):
    me = bpy.data.meshes.new(name)
    me.from_pydata([tuple(v) for v in verts], [], faces)
    me.update()
    ob = bpy.data.objects.new(name, me)
    bpy.context.scene.collection.objects.link(ob)
    return ob


def box(name, center, size, rot=None, bevel=0.0, seg=1):
    """center/size in Unity order (x, y, z); rot = Unity euler degrees (x, y, z) applied about the centre."""
    bm = bmesh.new()
    bmesh.ops.create_cube(bm, size=1.0)
    sx, sy, sz = size
    bmesh.ops.scale(bm, vec=Vector((sx, sz, sy)), verts=bm.verts)
    ob = new_obj(name, bm)
    if bevel > 0:
        bevel_apply(ob, min(bevel, min(size) * 0.45), seg)
    place(ob, center, rot)
    return ob


def cyl(name, center, radius, length, axis="y", seg=16, rot=None, r2=None, cap=True):
    """Cylinder (or cone frustum when r2 given) along a Unity axis."""
    bm = bmesh.new()
    bmesh.ops.create_cone(bm, cap_ends=cap, cap_tris=False, segments=seg, radius1=radius,
                          radius2=radius if r2 is None else r2, depth=length)
    # created along Blender Z (= Unity y)
    if axis == "x":
        bmesh.ops.rotate(bm, verts=bm.verts, cent=Vector(), matrix=Matrix.Rotation(math.radians(90), 3, 'Y'))
    elif axis == "z":
        bmesh.ops.rotate(bm, verts=bm.verts, cent=Vector(), matrix=Matrix.Rotation(math.radians(-90), 3, 'X'))
    ob = new_obj(name, bm)
    place(ob, center, rot)
    return ob


def ico(name, center, scale, subdiv=1, rot=None, jitter=0.0, seed=0):
    import random
    rnd = random.Random(seed)
    bm = bmesh.new()
    bmesh.ops.create_icosphere(bm, subdivisions=subdiv, radius=1.0)
    if jitter > 0:
        for v in bm.verts:
            v.co += Vector((rnd.uniform(-1, 1), rnd.uniform(-1, 1), rnd.uniform(-1, 1))) * jitter
    sx, sy, sz = scale
    bmesh.ops.scale(bm, vec=Vector((sx, sz, sy)), verts=bm.verts)
    ob = new_obj(name, bm)
    place(ob, center, rot)
    return ob


def lathe(name, profile, seg, axis="x"):
    """Revolve (r, a) profile points around a Unity axis (a = position along the axis). Closed ring strips."""
    verts, faces = [], []
    n = len(profile)
    for i in range(seg):
        ang = i / seg * math.tau
        c, s = math.cos(ang), math.sin(ang)
        for r, a in profile:
            if axis == "x":
                verts.append(U(a, c * r, s * r))
            elif axis == "y":
                verts.append(U(c * r, a, s * r))
            else:
                verts.append(U(c * r, s * r, a))
    for i in range(seg):
        j = (i + 1) % seg
        for k in range(n - 1):
            faces.append([i * n + k, j * n + k, j * n + k + 1, i * n + k + 1])
    ob = from_pydata(name, verts, faces)
    fix_normals(ob)
    return ob


def place(ob, center, rot=None):
    m = Matrix.Identity(4)
    if rot:
        # Unity euler (x, y, z) in degrees, applied Z then X then Y (Unity order) about Unity axes.
        # Unity axes map to Blender (X, Z, Y) with a handedness flip -> negate the angles.
        rx = Matrix.Rotation(math.radians(-rot[0]), 4, 'X')
        ry = Matrix.Rotation(math.radians(-rot[1]), 4, 'Z')
        rz = Matrix.Rotation(math.radians(-rot[2]), 4, 'Y')
        m = ry @ rx @ rz
    ob.data.transform(m)
    ob.data.transform(Matrix.Translation(U(*center)))
    ob.data.update()
    return ob


def transform(ob, mat):
    ob.data.transform(mat)
    ob.data.update()
    return ob


def rot_about_x(ob, pivot_unity, deg):
    """Rotate around the Unity x axis through pivot (positive = Unity z-forward tips toward +y)."""
    p = U(*pivot_unity)
    m = Matrix.Translation(p) @ Matrix.Rotation(math.radians(deg), 4, 'X') @ Matrix.Translation(-p)
    return transform(ob, m)


def fix_normals(ob):
    bm = bmesh.new()
    bm.from_mesh(ob.data)
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces)
    bm.to_mesh(ob.data)
    bm.free()
    ob.data.update()


def apply_mod(ob, mod):
    with bpy.context.temp_override(object=ob, active_object=ob, selected_objects=[ob]):
        bpy.ops.object.modifier_apply(modifier=mod.name)


def bevel_apply(ob, width, seg, angle=30.0):
    if width <= 0: return ob
    m = ob.modifiers.new("bev", 'BEVEL')
    m.width = width
    m.segments = seg
    m.limit_method = 'ANGLE'
    m.angle_limit = math.radians(angle)
    m.use_clamp_overlap = True
    apply_mod(ob, m)
    return ob


def boolean(ob, cutter, op='DIFFERENCE'):
    m = ob.modifiers.new("bool", 'BOOLEAN')
    m.operation = op
    m.object = cutter
    try:
        m.solver = 'EXACT'
    except Exception:
        pass
    apply_mod(ob, m)
    bpy.data.objects.remove(cutter, do_unlink=True)
    return ob


def bisect(ob, co, no):
    bm = bmesh.new()
    bm.from_mesh(ob.data)
    geom = bm.verts[:] + bm.edges[:] + bm.faces[:]
    bmesh.ops.bisect_plane(bm, geom=geom, plane_co=Vector(co), plane_no=Vector(no).normalized())
    bm.to_mesh(ob.data)
    bm.free()
    ob.data.update()


def delete_faces(ob, pred):
    bm = bmesh.new()
    bm.from_mesh(ob.data)
    kill = [f for f in bm.faces if pred(f.calc_center_median(), f.normal)]
    bmesh.ops.delete(bm, geom=kill, context='FACES')
    bm.to_mesh(ob.data)
    bm.free()
    ob.data.update()


def split_by(ob, fn, names):
    """Split ob into several objects: fn(center, normal) -> key in names (dict key -> (objname, target))."""
    out = {}
    for key, (oname, target) in names.items():
        bm = bmesh.new()
        bm.from_mesh(ob.data)
        kill = [f for f in bm.faces if fn(f.calc_center_median(), f.normal) != key]
        bmesh.ops.delete(bm, geom=kill, context='FACES')
        if len(bm.faces) == 0:
            bm.free()
            continue
        o = new_obj(oname, bm)
        o["target"] = target
        out[key] = o
    bpy.data.objects.remove(ob, do_unlink=True)
    return out


def join(objs, name):
    objs = [o for o in objs if o is not None]
    if not objs: return None
    ctx = {"object": objs[0], "active_object": objs[0], "selected_objects": objs, "selected_editable_objects": objs}
    with bpy.context.temp_override(**ctx):
        bpy.ops.object.join()
    o = objs[0]
    o.name = name
    o.data.name = name
    return o


def shade(ob, smooth_angle=None):
    """smooth_angle None -> flat shading; else smooth by angle (degrees)."""
    for p in ob.data.polygons:
        p.use_smooth = smooth_angle is not None
    if smooth_angle is not None:
        with bpy.context.temp_override(object=ob, active_object=ob, selected_objects=[ob], selected_editable_objects=[ob]):
            try:
                bpy.ops.object.shade_smooth_by_angle(angle=math.radians(smooth_angle))
            except Exception as e:
                print("shade_smooth_by_angle failed:", e)
    return ob


def tris(ob):
    return sum(len(p.vertices) - 2 for p in ob.data.polygons)


def merge_targets(parts, prefix):
    """Join parts by their 'target' property -> {target: object named prefix_target}."""
    groups = {}
    for p in parts:
        if p is None: continue
        groups.setdefault(p.get("target", "palette"), []).append(p)
    out = {}
    for t, objs in groups.items():
        for o in objs:
            if not o.data.uv_layers: _uv_layer(o.data)
        out[t] = join(objs, prefix + "_" + t.capitalize())
    return out


def export_fbx(objs, path):
    """Rotate 180 deg about Z (see module doc) and write a Unity-ready FBX (Y-up, -Z forward, metres)."""
    os.makedirs(os.path.dirname(path), exist_ok=True)
    rot = Matrix.Rotation(math.pi, 4, 'Z')
    for o in bpy.context.scene.objects:
        o.select_set(False)
    for o in objs:
        o.data.transform(rot)
        o.data.update()
        o.select_set(True)
    bpy.context.view_layer.objects.active = objs[0]
    bpy.ops.export_scene.fbx(
        filepath=path, check_existing=False, use_selection=True, object_types={'MESH'},
        global_scale=1.0, apply_unit_scale=True, apply_scale_options='FBX_SCALE_UNITS',
        axis_forward='-Z', axis_up='Y', use_space_transform=True, bake_space_transform=True,
        use_mesh_modifiers=True, mesh_smooth_type='FACE', use_triangles=True, use_tspace=False,
        add_leaf_bones=False, bake_anim=False, path_mode='STRIP', embed_textures=False)
    for o in objs:   # undo so the caller can keep using the scene
        o.data.transform(rot.inverted())
        o.data.update()
    print("EXPORT", path, " ".join("%s=%d" % (o.name, tris(o)) for o in objs))
