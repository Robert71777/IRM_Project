"""MPFB stage: generate the realistic base human used for the hiker's head, neck and hands.

Requires the MPFB 2 add-on (v2.0.18, GPL, NOT vendored here) and the CC0 MakeHuman system asset
pack - see README.md in this folder. Run with MPFB loaded as an extension from a private folder:

  set BLENDER_USER_EXTENSIONS=<dir containing user_default/mpfb>
  set BLENDER_USER_RESOURCES=<scratch dir>
  blender --background --factory-startup --python mpfb_stage.py -- --out <mpfb_base.blend>

The system assets (eyes, eyebrows, eyelashes, teeth, tongue, skins) must be copied into MPFB's
user data dir: <BLENDER_USER_EXTENSIONS>/.user/user_default/mpfb/data/<eyes|eyebrows|...>.

Output: a .blend with objects
  MPFB_Body (basemesh, helpers removed, default rig weights as vertex groups, MPFB UVs + skin material)
  MPFB_Eyes, MPFB_Eyebrows, MPFB_Eyelashes, MPFB_Teeth, MPFB_Tongue (fitted proxies, weighted)
  MPFB_Rig  (MakeHuman 'default' rig incl. face bones: jaw, orbicularis, oris, risorius, levator, tongue)
"""
import sys
import os
import importlib
import bpy

argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
OUT = argv[argv.index("--out") + 1] if "--out" in argv else os.path.abspath("mpfb_base.blend")

# Deterministic character recipe ---------------------------------------------------------------
MACROS = {
    "gender": 0.78,        # softly male
    "age": 0.5,            # ~25 years
    "muscle": 0.5,
    "weight": 0.5,
    "proportions": 0.65,   # slightly idealised
    "height": 0.55,
    "cupsize": 0.5,
    "firmness": 0.5,
    "race": {"african": 0.25, "asian": 0.20, "caucasian": 0.55},
}
# small, friendly face shaping (MakeHuman modelling targets, weights 0..1)
FACE_TARGETS = [
    ("nose", "nose-scale-horiz-decr", 0.25),
    ("nose", "nose-volume-decr", 0.20),
    ("chin", "chin-height-decr", 0.15),
    ("head", "head-oval", 0.35),
    ("mouth", "mouth-lowerlip-volume-incr", 0.20),
    ("eyes", "l-eye-scale-incr", 0.28),
    ("eyes", "r-eye-scale-incr", 0.28),
    ("eyes", "l-eye-height2-incr", 0.20),
    ("eyes", "r-eye-height2-incr", 0.20),
]
ASSETS = [
    ("eyes", "low-poly.mhclo", "Eyes"),
    ("eyebrows", "eyebrow001.mhclo", "Eyebrows"),
    ("eyelashes", "eyelashes01.mhclo", "Eyelashes"),
    ("teeth", "teeth_base.mhclo", "Teeth"),
    ("tongue", "tongue01.mhclo", "Tongue"),
]
SKIN = "young_caucasian_male/young_caucasian_male.mhmat"

MOD = "bl_ext.user_default.mpfb"
print("enable", bpy.ops.preferences.addon_enable(module=MOD))


def imp(sub, name):
    return getattr(importlib.import_module(MOD + "." + sub), name)


HumanService = imp("services.humanservice", "HumanService")
TargetService = imp("services.targetservice", "TargetService")
AssetService = imp("services.assetservice", "AssetService")
LocationService = imp("services.locationservice", "LocationService")

for o in list(bpy.data.objects):
    bpy.data.objects.remove(o)

body = HumanService.create_human(mask_helpers=True, macro_detail_dict=MACROS)
troot = LocationService.get_mpfb_data("targets")
for folder, tname, w in FACE_TARGETS:
    p = os.path.join(troot, folder, tname + ".target.gz")
    if os.path.exists(p):
        TargetService.load_target(body, p, weight=w)
    else:
        print("missing target", p)

HumanService.add_builtin_rig(body, "default", import_weights=True)
rig = body.parent
for subdir, fname, atype in ASSETS:
    path = AssetService.find_asset_absolute_path(fname, asset_subdir=subdir)
    if path is None:
        raise RuntimeError(f"asset {subdir}/{fname} not found - copy the CC0 system assets into MPFB user data")
    HumanService.add_mhclo_asset(path, body, asset_type=atype, subdiv_levels=0)
skin = AssetService.find_asset_absolute_path(SKIN, asset_subdir="skins")
if skin:
    try:
        HumanService.set_character_skin(skin, body, skin_type="MAKESKIN")
    except TypeError:
        HumanService.set_character_skin(skin, body)

# Bake shape (targets) into plain meshes so the main build does not need MPFB
dg = bpy.context.evaluated_depsgraph_get()
names = {}
for o in list(bpy.data.objects):
    if o.type != 'MESH':
        continue
    if o.data.shape_keys:
        # keep the evaluated target mix as the mesh, drop the MPFB target keys
        o.shape_key_add(name="__mix__", from_mix=True)
        mix = [v.co.copy() for v in o.data.shape_keys.key_blocks["__mix__"].data]
        o.shape_key_clear()
        for v, c in zip(o.data.vertices, mix):
            v.co = c
    for m in list(o.modifiers):
        if m.type in ('MASK', 'SUBSURF'):
            o.modifiers.remove(m)
    names[o.name] = o
print("objects", [(o.name, o.type, len(o.data.polygons) if o.type == 'MESH' else 0) for o in bpy.data.objects])

# remove helper geometry from the body (keep only the 'body' vertex group)
import bmesh
vg = body.vertex_groups.get("body")
bm = bmesh.new()
bm.from_mesh(body.data)
deform = bm.verts.layers.deform.active
kill = [v for v in bm.verts if vg.index not in v[deform]]
bmesh.ops.delete(bm, geom=kill, context='VERTS')
bm.to_mesh(body.data)
bm.free()

body.name = "MPFB_Body"
rig.name = "MPFB_Rig"
for o in bpy.data.objects:
    if o.type == 'MESH' and o is not body:
        n = o.name.lower()
        for key, nm in (("eyebrow", "MPFB_Eyebrows"), ("eyelash", "MPFB_Eyelashes"), ("low-poly", "MPFB_Eyes"), ("eye", "MPFB_Eyes"),
                        ("teeth", "MPFB_Teeth"), ("tongue", "MPFB_Tongue")):
            if key in n:
                o.name = nm
                break
for o in bpy.data.objects:
    if o.type == 'MESH':
        o.data.calc_loop_triangles()
        print("MESH", o.name, "tris", len(o.data.loop_triangles), "verts", len(o.data.vertices),
              "mats", [m.name for m in o.data.materials if m], "vgroups", len(o.vertex_groups))
print("RIG bones", len(rig.data.bones), "dims", tuple(round(v, 3) for v in body.dimensions))
for img in bpy.data.images:
    if img.filepath:
        img.filepath = bpy.path.abspath(img.filepath)
bpy.ops.wm.save_as_mainfile(filepath=OUT, relative_remap=False)
print("MPFB_STAGE_DONE", OUT)
