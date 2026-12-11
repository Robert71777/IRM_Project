"""Inspect downloaded glTF models: tris, dimensions, materials (colours / textures).
blender --background --factory-startup --python car_inspect.py -- file1.glb file2.glb ..."""
import bpy, sys
from mathutils import Vector

files = sys.argv[sys.argv.index("--") + 1:]
for f in files:
    bpy.ops.wm.read_factory_settings(use_empty=True)
    bpy.ops.import_scene.gltf(filepath=f)
    tris = 0
    lo = Vector((1e9,) * 3); hi = Vector((-1e9,) * 3)
    mats = {}
    objs = [o for o in bpy.context.scene.objects if o.type == 'MESH']
    dg = bpy.context.evaluated_depsgraph_get()
    for o in objs:
        me = o.evaluated_get(dg).to_mesh()
        me.calc_loop_triangles()
        tris += len(me.loop_triangles)
        for v in me.vertices:
            w = o.matrix_world @ v.co
            lo = Vector(map(min, lo, w)); hi = Vector(map(max, hi, w))
        for m in o.data.materials:
            if m is None: continue
            col = None; tex = None
            if m.use_nodes:
                for n in m.node_tree.nodes:
                    if n.type == 'BSDF_PRINCIPLED':
                        col = tuple(round(c, 2) for c in n.inputs['Base Color'].default_value[:3])
                    if n.type == 'TEX_IMAGE' and n.image:
                        tex = "%s %dx%d" % (n.image.name, n.image.size[0], n.image.size[1])
            mats[m.name] = (col, tex)
        o.evaluated_get(dg).to_mesh_clear()
    print("FILE", f)
    print("  objects", len(objs), "tris", tris, "min", tuple(round(c, 2) for c in lo), "max", tuple(round(c, 2) for c in hi))
    for k, v in mats.items():
        print("   mat", k, v)
