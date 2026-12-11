# Blender: print objects / tris / materials / UV range / dimensions of each glTF given after "--".
import bpy, sys
args = sys.argv[sys.argv.index("--") + 1:]
for path in args:
    bpy.ops.wm.read_factory_settings(use_empty=True)
    bpy.ops.import_scene.gltf(filepath=path)
    print("=== ", path)
    for o in bpy.context.scene.objects:
        if o.type != "MESH": continue
        me = o.data
        tris = sum(len(p.vertices) - 2 for p in me.polygons)
        uv = me.uv_layers.active
        us = [d.uv for d in uv.data] if uv else []
        umin = (min(u.x for u in us), min(u.y for u in us)) if us else None
        umax = (max(u.x for u in us), max(u.y for u in us)) if us else None
        mats = [m.name if m else None for m in me.materials]
        imgs = []
        for m in me.materials:
            if m and m.use_nodes:
                for n in m.node_tree.nodes:
                    if n.type == "TEX_IMAGE" and n.image: imgs.append(n.image.name)
        print(f"  {o.name}: tris={tris} dims={tuple(round(x,3) for x in o.dimensions)} loc={tuple(round(x,2) for x in o.location)} mats={mats} uv={umin}..{umax} uvlayers={len(me.uv_layers)} imgs={imgs} blend={[m.blend_method for m in me.materials if m]}")
