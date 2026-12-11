"""Quick Workbench preview renders of an exported Car FBX (textured with the palette / decal atlases).
blender -b --factory-startup --python car_preview.py -- <in.fbx> <atlasDir> <outPrefix> [filter] [cam presets...]
filter: substring that object names must contain (e.g. LOD0). Cameras are given as
        name:ex,ey,ez:tx,ty,tz:lens  in UNITY coordinates (x right, y up, z forward)."""
import bpy, sys, os, math
from mathutils import Vector

a = sys.argv[sys.argv.index("--") + 1:]
fbx, atlas, prefix = a[0], a[1], a[2]
flt = a[3] if len(a) > 3 else ""
cams = a[4:] or ["rear:1.6,1.6,-2.4:0.2,0.8,1.5:35", "side:-5.5,1.6,2.0:0.2,0.7,2.0:40", "front:3.2,1.4,7.2:0.2,0.7,2.0:40"]
bpy.ops.wm.read_factory_settings(use_empty=True)
bpy.ops.import_scene.fbx(filepath=fbx)


def img(name):
    p = os.path.join(atlas, name)
    return bpy.data.images.load(p) if os.path.exists(p) else None


def mat(name, image=None, color=(1, 1, 1, 1), alpha=1.0, emit=0.0):
    m = bpy.data.materials.new(name)
    m.use_nodes = True
    nt = m.node_tree
    bsdf = nt.nodes["Principled BSDF"]
    bsdf.inputs["Base Color"].default_value = color
    if image:
        t = nt.nodes.new("ShaderNodeTexImage"); t.image = image; t.interpolation = 'Closest'
        nt.links.new(t.outputs["Color"], bsdf.inputs["Base Color"])
    if alpha < 1:
        bsdf.inputs["Alpha"].default_value = alpha
    m.diffuse_color = color[:3] + (alpha,)
    return m


pal = mat("pal", img("T_CarPalette.png"))
dec = mat("dec", img("T_CarDecals.png"))
glass = mat("glass", color=(0.15, 0.22, 0.3, 1), alpha=0.45)
tail = mat("tail", color=(0.85, 0.1, 0.1, 1))
haz = mat("haz", color=(1.0, 0.6, 0.1, 1))
for o in list(bpy.context.scene.objects):
    if o.type != 'MESH': continue
    if flt and flt not in o.name and not o.name.startswith(("CarBag", "CarSpare")):
        bpy.data.objects.remove(o, do_unlink=True); continue
    n = o.name
    m = glass if "Glass" in n else tail if "Tail" in n else haz if "Hazard" in n else dec if ("Plate" in n or "Decal" in n) else pal
    o.data.materials.clear(); o.data.materials.append(m)
    if n.startswith("CarBag"):
        o.location = Vector((0.48, -0.75, 0.56))

sc = bpy.context.scene
sc.render.engine = 'BLENDER_WORKBENCH'
sh = sc.display.shading
sh.light = 'STUDIO'; sh.color_type = 'TEXTURE'; sh.show_shadows = True; sh.show_cavity = True
sh.cavity_type = 'BOTH'
sc.render.resolution_x, sc.render.resolution_y = 1200, 800
sc.render.film_transparent = False
w = bpy.data.worlds.new("w"); sc.world = w
cam = bpy.data.objects.new("cam", bpy.data.cameras.new("cam")); sc.collection.objects.link(cam); sc.camera = cam
# FBX import back into Blender: Unity (x, y, z) -> Blender (-x?, ...) ; detect by the bounds of the body
body = [o for o in sc.objects if o.name.startswith("CarBody")]
from mathutils import Matrix
def to_b(v):
    return Vector((-v[0], v[2], v[1])) if FLIP else Vector((v[0], v[2], v[1]))
# the car front (Unity z ~4.1) must map to +Blender Y after import; check sign of X via the steering wheel side later
FLIP = False
for c in cams:
    name, e, t, lens = c.split(":")
    e = [float(x) for x in e.split(",")]; t = [float(x) for x in t.split(",")]
    E, T = Vector((-e[0], -e[2], e[1])), Vector((-t[0], -t[2], t[1]))   # Unity -> Blender after FBX import
    cam.location = E
    d = T - E
    cam.rotation_euler = d.to_track_quat('-Z', 'Y').to_euler()
    cam.data.lens = float(lens)
    sc.render.filepath = prefix + "_" + name + ".png"
    bpy.ops.render.render(write_still=True)
    print("RENDER", sc.render.filepath)
for o in sc.objects:
    if o.type == 'MESH':
        bb = [o.matrix_world @ Vector(v) for v in o.bound_box]
        print("BOUNDS", o.name, [round(min(p[i] for p in bb), 2) for i in range(3)], [round(max(p[i] for p in bb), 2) for i in range(3)])
