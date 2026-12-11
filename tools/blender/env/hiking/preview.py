"""Blender: contact-sheet render of exported hiking FBX assets (workbench, textured). usage: -- <models_dir> <textures_dir> <out.png> <fbx names...>"""
import bpy, math, os, sys
args = sys.argv[sys.argv.index("--") + 1:]
mdir, tdir, outp = args[:3]
bpy.ops.wm.read_factory_settings(use_empty=True)
imgs = {}
def img(n):
    if n not in imgs: imgs[n] = bpy.data.images.load(os.path.join(tdir, n))
    return imgs[n]
x = 0.0
for f in args[3:]:
    before = set(bpy.data.objects)
    bpy.ops.import_scene.fbx(filepath=os.path.join(mdir, f))
    new = [o for o in bpy.data.objects if o not in before and o.type == "MESH" and "LOD1" not in o.name]
    for o in [o for o in bpy.data.objects if o not in before and "LOD1" in o.name]:
        bpy.data.objects.remove(o)
    for o in new:
        n = o.name
        tex = "T_HikingPalette.png"
        if n.startswith("PH_"):
            tex = "T_HikingPropsA.png" if any(k in n for k in ("Stump", "FallenLog", "Boulder")) else ("T_Fern.png" if "Fern" in n else "T_HikingPropsB.png")
        if "Flame" in n: tex = "T_FlameGradient.png"
        m = bpy.data.materials.new(n); m.use_nodes = True
        t = m.node_tree.nodes.new("ShaderNodeTexImage"); t.image = img(tex)
        m.node_tree.links.new(t.outputs[0], m.node_tree.nodes["Principled BSDF"].inputs[0])
        o.data.materials.clear(); o.data.materials.append(m)
        w = o.dimensions.x
        o.location.x = x + w / 2; o.location.y = 0
        x += w + 0.4
cam = bpy.data.objects.new("cam", bpy.data.cameras.new("cam")); bpy.context.collection.objects.link(cam)
cam.data.type = "ORTHO"; cam.data.ortho_scale = x * 1.02
cam.location = (x / 2, -40, 4); cam.rotation_euler = (math.radians(84), 0, 0)
sc = bpy.context.scene; sc.camera = cam
sc.render.engine = "BLENDER_WORKBENCH"; sc.display.shading.light = "STUDIO"; sc.display.shading.color_type = "TEXTURE"
sc.display.shading.show_shadows = True; sc.display.shading.show_cavity = True
sc.render.resolution_x = 2400; sc.render.resolution_y = max(300, int(2400 * 12 / (x * 1.02)))
sc.render.filepath = outp
bpy.ops.render.render(write_still=True)
