"""Report UV bounds and dump embedded textures of glTF files.
blender -b --factory-startup --python car_uvcheck.py -- outdir file.glb ..."""
import bpy, sys, os
args = sys.argv[sys.argv.index("--") + 1:]
out = args[0]; os.makedirs(out, exist_ok=True)
for f in args[1:]:
    bpy.ops.wm.read_factory_settings(use_empty=True)
    bpy.ops.import_scene.gltf(filepath=f)
    for o in bpy.context.scene.objects:
        if o.type != 'MESH' or not o.data.uv_layers: continue
        uv = o.data.uv_layers[0].data
        us = [d.uv[0] for d in uv]; vs = [d.uv[1] for d in uv]
        print("UV", os.path.basename(f), o.name, round(min(us), 3), round(max(us), 3), round(min(vs), 3), round(max(vs), 3))
    for im in bpy.data.images:
        if im.size[0] == 0: continue
        p = os.path.join(out, os.path.splitext(os.path.basename(f))[0] + "_" + im.name.replace(":", "_") + ".png")
        im.filepath_raw = p; im.file_format = 'PNG'; im.save()
        print("IMG", p, im.size[0], im.size[1])
