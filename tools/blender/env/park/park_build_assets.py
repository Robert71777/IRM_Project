"""Convert the third-party CC0 park kits into Quest-ready single-mesh FBX files.

blender --background --factory-startup --python park_build_assets.py -- <dl_root> <out_dir> [report]

<dl_root>  scratchpad/dl/park (untrusted downloads, read only)
<out_dir>  Assets/SplintItDemo/Art/Env/Park
Every model: one mesh, one material slot ("ParkAtlas" or "ParkCity"), metres, pivot bottom centre.
Writes <out_dir>/Models/<Name>.fbx and prints a STAT line per asset (tris, size).
"""

import os
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import park_common as pc  # noqa: E402

args = sys.argv[sys.argv.index("--") + 1:]
DL, OUT = args[0], args[1]
REPORT = len(args) > 2 and args[2] == "report"
ONLY = set(args[3].split(",")) if len(args) > 3 else None

FP = os.path.join(DL, "tinytreats_fun_playground/x/Tiny_Treats_Fun_Playground_1.0_FREE/Assets/gltf")
PP = os.path.join(DL, "tinytreats_pretty_park/x/Tiny_Treats_Pretty_Park_1.0_FREE/Assets/gltf")
PN = os.path.join(DL, "tinytreats_pleasant_picnic/x/Tiny_Treats_Pleasant_Picnic_1.0_FREE/Assets/gltf")
KK = os.path.join(DL, "kaykit_city_builder_bits/x/KayKit_City_Builder_Bits_1.0_FREE/Assets/gltf")

# Tiny Treats units are chunky toy units: 0.6 brings swings to ~2.4 m, slides to ~2.4 m towers.
TT = 0.6
# (source dir, file, output name, scale xyz, material, decimate ratio)
ASSETS = [
    (FP, "slide_A", "PK_SlideTower", (TT, TT, TT), "ParkAtlas", 1.0),
    (FP, "slide_B", "PK_SlideBig", (TT, TT, TT), "ParkAtlas", 1.0),
    (FP, "swing_A_large", "PK_SwingChain", (TT, TT, TT), "ParkAtlas", 0.55),
    (FP, "swing_B_large", "PK_Swing", (TT, TT, TT), "ParkAtlas", 1.0),
    (FP, "merry_go_round", "PK_Roundabout", (TT, TT, TT), "ParkAtlas", 1.0),
    (FP, "seesaw_large", "PK_Seesaw", (TT, TT, TT), "ParkAtlas", 1.0),
    (FP, "spring_horse_A", "PK_SpringRiderA", (TT, TT, TT), "ParkAtlas", 0.6),
    (FP, "spring_horse_B", "PK_SpringRiderB", (TT, TT, TT), "ParkAtlas", 0.6),
    (FP, "monkeybar_A", "PK_MonkeyBars", (TT, TT, TT), "ParkAtlas", 1.0),
    (FP, "monkeybar_B", "PK_ClimbArch", (TT, TT, TT), "ParkAtlas", 1.0),
    (FP, "sandbox_round_decorated", "PK_Sandpit", (0.75, 0.75, 0.75), "ParkAtlas", 0.7),
    (FP, "picnic_table", "PK_PicnicTable", (0.95, 0.95, 0.78), "ParkAtlas", 1.0),
    (FP, "fence_straight_long", "PK_FenceLong", (TT, TT, 0.45), "ParkAtlas", 1.0),
    (FP, "fence_straight_long_open", "PK_FenceGate", (TT, TT, 0.45), "ParkAtlas", 1.0),
    (FP, "fence_post", "PK_FencePost", (TT, TT, 0.45), "ParkAtlas", 1.0),
    (FP, "stepping_stumps_B", "PK_Stumps", (TT, TT, TT), "ParkAtlas", 1.0),
    (FP, "tire_blue", "PK_TireBlue", (TT, TT, TT), "ParkAtlas", 1.0),
    (PP, "bench", "PK_Bench", (0.82, 0.62, 0.62), "ParkAtlas", 1.0),
    (PP, "trashcan", "PK_Bin", (0.62, 0.62, 0.72), "ParkAtlas", 1.0),
    (PP, "street_lantern", "PK_Lantern", (0.8, 0.8, 0.8), "ParkAtlas", 1.0),
    (PP, "fountain", "PK_Fountain", (1.15, 1.15, 0.85), "ParkAtlas", 1.0),
    (PP, "hedge_straight", "PK_Hedge", (1.0, 0.7, 0.62), "ParkAtlas", 1.0),
    (PP, "hedge_straight_long", "PK_HedgeLong", (1.0, 0.7, 0.62), "ParkAtlas", 1.0),
    (PP, "hedge_corner", "PK_HedgeCorner", (1.0, 1.0, 0.62), "ParkAtlas", 1.0),
    (PP, "bush", "PK_Bush", (0.8, 0.8, 0.8), "ParkAtlas", 1.0),
    (PP, "bush_large", "PK_BushLarge", (0.9, 0.9, 0.9), "ParkAtlas", 1.0),
    (PP, "flower_A", "PK_FlowerA", (0.7, 0.7, 0.7), "ParkAtlas", 0.35),
    (PP, "flower_B", "PK_FlowerB", (0.7, 0.7, 0.7), "ParkAtlas", 0.4),
    (PP, "grass_A", "PK_GrassA", (0.6, 0.6, 0.6), "ParkAtlas", 0.4),
    (PP, "grass_B", "PK_GrassB", (0.6, 0.6, 0.6), "ParkAtlas", 0.45),
    (PP, "tree_large", "PK_TreeConifer", (1.5, 1.5, 1.6), "ParkAtlas", 1.0),
    (PP, "bird", "PK_Bird", (0.35, 0.35, 0.35), "ParkAtlas", 0.5),
    (PN, "picnic_basket_round", "PK_Basket", (0.55, 0.55, 0.55), "ParkAtlas", 1.0),
    (PN, "cooler", "PK_Cooler", (0.55, 0.55, 0.55), "ParkAtlas", 1.0),
]
for letter in "ABCDEFGH":
    ASSETS.append((KK, "building_%s_withoutBase" % letter, "PK_Building%s" % letter, (7.0, 7.0, 7.0), "ParkCity", 1.0))
for car in ("car_sedan", "car_hatchback", "car_taxi", "car_stationwagon"):
    ASSETS.append((KK, car, "PK_" + car.replace("car_", "Car").title().replace("_", ""), (4.4, 4.4, 4.4), "ParkCity", 0.5))

# Pretty Park's atlas is the Fun Playground atlas with blank cells; the merged atlas is Fun Playground's.
# Cells that differ between the two (blank gray in Pretty Park) must not be used by Pretty Park models.
PP_DIFF_CELLS = {(7, 1), (4, 2), (5, 2), (6, 2), (7, 2)}

stats = []
usage = {}
for src, fn, name, scale, mat, dec in ASSETS:
    if ONLY and name not in ONLY:
        continue
    path = os.path.join(src, fn + ".gltf")
    if not os.path.exists(path):
        print("MISSING", path)
        continue
    pc.reset()
    objs = pc.import_gltf(path)
    ob = pc.join_meshes(objs, name)
    pc.transform(ob, scale)
    pc.decimate(ob, dec)
    size = pc.pivot_bottom_centre(ob)
    cells = pc.cells_used(ob)
    if mat == "ParkAtlas":
        for c, n in cells.items():
            usage.setdefault(c, []).append(name)
        if src == PP and any(c in PP_DIFF_CELLS for c in cells):
            print("WARN pretty-park model uses a blank cell:", name, [c for c in cells if c in PP_DIFF_CELLS])
    pc.single_material(ob, mat)
    tris = pc.tri_count(ob)
    stats.append((name, tris, size))
    print("STAT %-22s tris=%5d size=(%.2f, %.2f, %.2f) cells=%s" % (name, tris, size.x, size.y, size.z, sorted(cells)))
    if not REPORT:
        pc.export_fbx(ob, os.path.join(OUT, "Models", name + ".fbx"))

print("CELLUSE", sorted((c, len(v)) for c, v in usage.items()))
print("TOTAL assets=%d tris=%d" % (len(stats), sum(s[1] for s in stats)))
