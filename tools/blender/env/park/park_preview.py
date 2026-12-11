"""Lineup preview of exported park FBX models (workbench, texture colour).
blender --background --factory-startup --python park_preview.py -- <art_dir> <out_png> [filter]"""
import bpy, os, sys, math
a = sys.argv[sys.argv.index("--") + 1:]
ART, OUTP = a[0], a[1]
flt = a[2] if len(a) > 2 else ""
bpy.ops.wm.read_factory_settings(use_empty=True)
models = sorted(f for f in os.listdir(os.path.join(ART, "Models")) if f.endswith(".fbx") and flt in f)
imgs = {"ParkAtlas": bpy.data.images.load(os.path.join(ART, "Textures", "T_ParkAtlas.png")),
        "ParkCity": bpy.data.images.load(os.path.join(ART, "Textures", "T_ParkCityAtlas.png"))}
x = 0.0; row_w = 0.0
for f in models:
    before = set(bpy.data.objects)
    bpy.ops.import_scene.fbx(filepath=os.path.join(ART, "Models", f))
    for o in set(bpy.data.objects) - before:
        if o.type != 'MESH': continue
        w = o.dimensions.x
        o.location.x = x + w / 2; x += w + 0.6
        for s in o.material_slots:
            m = s.material; m.use_nodes = True
            nt = m.node_tree; bsdf = nt.nodes.get("Principled BSDF")
            tex = nt.nodes.new("ShaderNodeTexImage"); tex.image = imgs["ParkCity" if "City" in m.name else "ParkAtlas"]
            nt.links.new(tex.outputs[0], bsdf.inputs[0])
sc = bpy.context.scene
sc.render.engine = 'BLENDER_WORKBENCH'
sc.display.shading.color_type = 'TEXTURE'; sc.display.shading.light = 'STUDIO'
sc.display.shading.show_shadows = True
sc.render.resolution_x, sc.render.resolution_y = 2400, 700
cam = bpy.data.objects.new("cam", bpy.data.cameras.new("cam")); sc.collection.objects.link(cam); sc.camera = cam
cam.data.type = 'ORTHO'; cam.data.ortho_scale = x + 1
cam.location = (x / 2, -60, 6); cam.rotation_euler = (math.radians(86), 0, 0)
sc.render.filepath = OUTP
bpy.ops.render.render(write_still=True)
print("models", len(models), "width", x)
