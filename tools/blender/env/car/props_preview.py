"""Contact-sheet render of every object in an FBX (laid out on a grid), textured with the car atlases.
blender -b --factory-startup --python props_preview.py -- <in.fbx> <atlasDir> <out.png> [maxSize]"""
import bpy, sys, os, math
from mathutils import Vector

a = sys.argv[sys.argv.index("--") + 1:]
fbx, atlas, out = a[0], a[1], a[2]
maxs = float(a[3]) if len(a) > 3 else 12.0
bpy.ops.wm.read_factory_settings(use_empty=True)
bpy.ops.import_scene.fbx(filepath=fbx)


def mat(name, image=None, color=(1, 1, 1, 1)):
    m = bpy.data.materials.new(name)
    m.use_nodes = True
    b = m.node_tree.nodes["Principled BSDF"]
    b.inputs["Base Color"].default_value = color
    if image:
        t = m.node_tree.nodes.new("ShaderNodeTexImage"); t.image = bpy.data.images.load(os.path.join(atlas, image)); t.interpolation = 'Closest'
        m.node_tree.links.new(t.outputs["Color"], b.inputs["Base Color"])
    m.diffuse_color = color
    return m


pal, dec = mat("pal", "T_CarPalette.png"), mat("dec", "T_CarDecals.png")
red = mat("red", color=(0.9, 0.12, 0.1, 1))
objs = sorted([o for o in bpy.context.scene.objects if o.type == 'MESH'], key=lambda o: o.name)
x = 0.0; row = 0.0; rowmax = 0.0
for o in objs:
    n = o.name
    o.data.materials.clear()
    o.data.materials.append(dec if ("_Face" in n or n in ("FarmHouse", "Tractor")) else red if "Frame" in n else pal)
    bb = [o.matrix_world @ Vector(v) for v in o.bound_box]
    w = max(p.x for p in bb) - min(p.x for p in bb)
    d = max(p.y for p in bb) - min(p.y for p in bb)
    h = max(p.z for p in bb) - min(p.z for p in bb)
    s = min(1.0, maxs / max(w, d, h, 1e-3))
    o.scale = (s, s, s)
    if x > 40:
        x = 0; row += rowmax + 2; rowmax = 0
    cx = (max(p.x for p in bb) + min(p.x for p in bb)) / 2 * s
    cy = (max(p.y for p in bb) + min(p.y for p in bb)) / 2 * s
    o.location = (x - cx + w * s / 2, -row - cy, -min(p.z for p in bb) * s)
    x += w * s + 1.5
    rowmax = max(rowmax, d * s)
sc = bpy.context.scene
sc.render.engine = 'BLENDER_WORKBENCH'
sh = sc.display.shading
sh.light = 'STUDIO'; sh.color_type = 'TEXTURE'; sh.show_shadows = False; sh.show_cavity = True
sc.render.resolution_x, sc.render.resolution_y = 1800, 1100
cam = bpy.data.objects.new("cam", bpy.data.cameras.new("cam")); sc.collection.objects.link(cam); sc.camera = cam
cam.data.type = 'ORTHO'; cam.data.ortho_scale = max(48, row + 14)
cam.location = (21, -row / 2 - 30, 22)
cam.rotation_euler = (math.radians(62), 0, 0)
sc.render.filepath = out
bpy.ops.render.render(write_still=True)
