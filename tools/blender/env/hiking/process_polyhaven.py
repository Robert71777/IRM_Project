"""Blender (headless): turn downloaded Poly Haven CC0 scans into Quest-sized hiking props.
 - decimate to a tri budget (+ a _LOD1 at ~30 %), bottom-centre pivot, metres, smooth-by-angle normals
 - remap UVs into the shared 1024 atlases built by process_textures.py (atlas_layout.json)
 - lantern glass faces split into their own mesh (gets an emissive material in Unity)
 - FBX export Y-up / -Z forward into Assets/SplintItDemo/Art/Env/Hiking/Models
usage: blender --background --factory-startup --python process_polyhaven.py -- <polyhaven_dl_root> <models_out_dir>"""
import bpy, json, os, sys
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import common as C

src, out = sys.argv[sys.argv.index("--") + 1:][:2]
here = os.path.dirname(os.path.abspath(__file__))
layout = json.load(open(os.path.join(here, "atlas_layout.json")))


def load(asset):
    C.reset()
    bpy.ops.import_scene.gltf(filepath=os.path.join(src, asset, asset + "_1k.gltf"))
    return [o for o in bpy.context.scene.objects if o.type == "MESH"]


def to_atlas(o, asset):
    L = layout[asset]
    uv = o.data.uv_layers.active
    for d in uv.data:
        d.uv.x = min(max(d.uv.x, 0.0), 1.0) * L["scale"] + L["ox"]
        d.uv.y = min(max(d.uv.y, 0.0), 1.0) * L["scale"] + L["oy"]


def finish(o, asset, target, lod1=0.3, angle=50.0, atlas=True):
    C.decimate(o, target)
    if atlas:
        to_atlas(o, asset)
    C.smooth_by_angle(o, angle)
    out_objs = [o]
    if lod1:
        l = C.duplicate(o, o.name + "_LOD1")
        for m in list(l.modifiers):
            C.select_only([l]); bpy.ops.object.modifier_apply(modifier=m.name)
        C.decimate(l, max(60, int(target * lod1)))
        C.smooth_by_angle(l, angle)
        out_objs.append(l)
    return out_objs


def single(asset, name, target, lod1=0.3, angle=50.0, rot=None, scale=1.0):
    objs = load(asset)
    o = C.join(objs, name)
    if rot:
        o.rotation_euler = rot
    o.scale = (scale, scale, scale)
    C.base_pivot(o)
    C.export_fbx(finish(o, asset, target, lod1, angle), os.path.join(out, name + ".fbx"))


# ---- wood / rock singles (atlas A)
single("tree_stump_01", "PH_Stump01", 1400)
single("tree_stump_02", "PH_Stump02", 1400)
single("dead_tree_trunk", "PH_FallenLog", 1600, angle=60)
single("boulder_01", "PH_Boulder", 1100, angle=40)

# ---- moss rock set (atlas B): six rocks, each its own mesh
objs = load("rock_moss_set_01")
export = []
for o in sorted(objs, key=lambda x: x.name):
    n = "PH_MossRock" + o.name[-1]
    o.name = n; o.data.name = n
    C.base_pivot(o)
    o.location.x = len(export) * 4.0         # spread out only for readability in the FBX
    C.apply_all(o)
    export += finish(o, "rock_moss_set_01", 520, 0.3, 40)
for o in export:                             # re-centre after the spread
    C.base_pivot(o)
C.export_fbx(export, os.path.join(out, "PH_MossRocks.fbx"))

# ---- small camp props (atlas B)
single("pot_enamel_01", "PH_CampPot", 700, lod1=0)
single("wooden_axe", "PH_Axe", 600, lod1=0)

# lantern: wood/metal body in the atlas, glass split out
objs = load("wooden_lantern_01")
o = C.join(objs, "PH_Lantern")
C.base_pivot(o)
glass_idx = [i for i, m in enumerate(o.data.materials) if m and "glass" in m.name]
C.select_only([o])
bpy.ops.object.mode_set(mode="EDIT"); bpy.ops.mesh.select_all(action="DESELECT")
bpy.ops.object.mode_set(mode="OBJECT")
for p in o.data.polygons:
    p.select = p.material_index in glass_idx
bpy.ops.object.mode_set(mode="EDIT"); bpy.ops.mesh.separate(type="SELECTED"); bpy.ops.object.mode_set(mode="OBJECT")
glass = [x for x in bpy.context.scene.objects if x.type == "MESH" and x != o][0]
glass.name = "PH_LanternGlass"; glass.data.name = "PH_LanternGlass"
C.decimate(glass, 200)
C.smooth_by_angle(glass, 30)
body = finish(o, "wooden_lantern_01", 1100, lod1=0)
C.export_fbx(body + [glass], os.path.join(out, "PH_Lantern.fbx"))

# ---- fern (own 512 alpha texture, keep source UVs)
objs = load("fern_02")
export = []
for o in sorted(objs, key=lambda x: x.name):
    n = "PH_Fern" + o.name[-1].upper()
    o.name = n; o.data.name = n
    C.base_pivot(o)
    C.decimate(o, 650 if C.tris(o) > 1500 else 420)
    C.smooth_by_angle(o, 89)
    export.append(o)
C.export_fbx(export, os.path.join(out, "PH_Ferns.fbx"))
