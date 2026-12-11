"""Dump armature / mesh info of an FBX (diagnostic helper).

Usage: blender --background --factory-startup --python inspect_fbx.py -- <file.fbx> [out.json]
"""
import bpy, sys, json, math

argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
path = argv[0]
out = argv[1] if len(argv) > 1 else None

bpy.ops.wm.read_factory_settings(use_empty=True)
bpy.ops.import_scene.fbx(filepath=path, automatic_bone_orientation=False)

info = {"objects": [], "bones": []}
for o in bpy.data.objects:
    d = {"name": o.name, "type": o.type, "parent": o.parent.name if o.parent else None,
         "loc": list(o.location), "rot": list(o.rotation_euler), "scale": list(o.scale),
         "dims": list(o.dimensions)}
    if o.type == 'MESH':
        me = o.data
        me.calc_loop_triangles()
        d["verts"] = len(me.vertices)
        d["tris"] = len(me.loop_triangles)
        d["mats"] = [m.name if m else None for m in me.materials]
        d["vgroups"] = len(o.vertex_groups)
        d["shapekeys"] = [k.name for k in me.shape_keys.key_blocks] if me.shape_keys else []
        d["mods"] = [m.type for m in o.modifiers]
    info["objects"].append(d)
    if o.type == 'ARMATURE':
        mw = o.matrix_world
        for b in o.data.bones:
            info["bones"].append({
                "name": b.name, "parent": b.parent.name if b.parent else None,
                "head": [round(v, 5) for v in (mw @ b.head_local)],
                "tail": [round(v, 5) for v in (mw @ b.tail_local)],
                "roll_mat": [[round(v, 5) for v in row] for row in b.matrix_local.to_3x3()],
            })
        info["anim"] = o.animation_data.action.name if o.animation_data and o.animation_data.action else None

s = json.dumps(info, indent=1)
if out:
    open(out, "w").write(s)
else:
    print(s)
print("INSPECT_DONE")
