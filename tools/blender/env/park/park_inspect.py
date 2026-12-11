"""Inspect glTF candidates: tris, size (m, Blender Z-up), materials, images.
blender --background --factory-startup --python park_inspect.py -- <dir> [<dir> ...]"""
import bpy, sys, os
args = sys.argv[sys.argv.index("--") + 1:]
for d in args:
    for fn in sorted(os.listdir(d)):
        if not fn.lower().endswith((".gltf", ".glb")):
            continue
        bpy.ops.wm.read_factory_settings(use_empty=True)
        bpy.ops.import_scene.gltf(filepath=os.path.join(d, fn))
        tris = 0; mats = set(); imgs = set()
        mn = [1e9] * 3; mx = [-1e9] * 3
        for o in bpy.context.scene.objects:
            if o.type != 'MESH':
                continue
            dg = o.evaluated_get(bpy.context.evaluated_depsgraph_get())
            me = dg.to_mesh()
            me.calc_loop_triangles()
            tris += len(me.loop_triangles)
            for v in me.vertices:
                w = o.matrix_world @ v.co
                for i in range(3):
                    mn[i] = min(mn[i], w[i]); mx[i] = max(mx[i], w[i])
            for s in o.material_slots:
                if s.material:
                    mats.add(s.material.name)
                    if s.material.node_tree:
                        for n in s.material.node_tree.nodes:
                            if n.type == 'TEX_IMAGE' and n.image:
                                imgs.add(n.image.name)
            dg.to_mesh_clear()
        size = [round(mx[i] - mn[i], 2) for i in range(3)]
        print("ASSET %-36s tris=%6d size=%s mats=%s imgs=%s" % (fn, tris, size, sorted(mats), sorted(imgs)))
