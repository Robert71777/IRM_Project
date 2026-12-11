"""Build every SplintIt splint item, export FBX for Unity, optionally render a preview sheet.

Usage (headless):
  "C:/Program Files/Blender Foundation/Blender 5.2/blender.exe" --background --factory-startup \
      --python tools/blender/build_all_items.py -- [--out DIR] [--preview PNG] [--only Item_Belt,Item_Scarf]
      [--tile 480x360] [--cols 4] [--no-export]

Defaults: --out = <repo>/Assets/SplintItDemo/Art/Items.  Output is deterministic
(seeded random, no time-based input).  Prints a table of triangle counts and
Unity-space bounds for every item.
"""

import argparse
import os
import sys

sys.dont_write_bytecode = True   # keep tools/blender free of __pycache__
HERE = os.path.dirname(os.path.abspath(__file__))
if HERE not in sys.path:
    sys.path.insert(0, HERE)

import bpy  # noqa: E402

import item_lib  # noqa: E402
import items_supports  # noqa: E402
import items_padding  # noqa: E402
import items_straps  # noqa: E402

REPO = os.path.abspath(os.path.join(HERE, "..", ".."))
DEFAULT_OUT = os.path.join(REPO, "Assets", "SplintItDemo", "Art", "Items")

# name -> builder.  The FBX file name is the C# procedural mesh key, which is
# what HikingDemoSceneBuilder.ItemPart uses to look up the override.
ITEMS = [
    ("Item_Branch", items_supports.build_branch),
    ("Item_Plank", items_supports.build_plank),
    ("Item_Magazine", items_supports.build_magazine),
    ("Item_Jacket", items_padding.build_jacket),
    ("Item_TShirt", items_padding.build_tshirt),
    ("Item_Towel", items_padding.build_towel),
    ("Item_Scarf", items_straps.build_scarf),
    ("Item_Belt", items_straps.build_belt),
    ("Item_TowStrap", items_straps.build_towstrap),
    ("Item_Shoelace", items_straps.build_shoelace),
]

TRI_BUDGET = 1500


def parse_args():
    argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
    ap = argparse.ArgumentParser(prog="build_all_items.py")
    ap.add_argument("--out", default=DEFAULT_OUT)
    ap.add_argument("--preview", default=None, help="write a PNG contact sheet here")
    ap.add_argument("--only", default=None, help="comma-separated item names")
    ap.add_argument("--tile", default="480x360")
    ap.add_argument("--cols", type=int, default=4)
    ap.add_argument("--no-export", action="store_true")
    return ap.parse_args(argv)


def reset_scene():
    bpy.ops.wm.read_factory_settings(use_empty=True)
    sc = bpy.context.scene
    sc.unit_settings.system = 'METRIC'
    sc.unit_settings.scale_length = 1.0


def main():
    args = parse_args()
    only = set(args.only.split(",")) if args.only else None
    reset_scene()
    built = []
    rows = []
    for name, fn in ITEMS:
        if only and name not in only:
            continue
        item = fn()
        assert item.name == name, (item.name, name)
        obj = item.finalize()
        tris, lo, hi = item.stats()
        size = hi - lo
        rows.append((name, tris, size, lo, hi, [p[0] for p in item.palette]))
        if not args.no_export:
            item_lib.export_fbx(obj, os.path.join(args.out, name + ".fbx"))
        built.append((obj, "%s  %d tris" % (name.replace("Item_", ""), tris)))

    print("\n%-15s %6s  %-26s %s" % ("item", "tris", "size x/y/z (m)", "material slots"))
    for name, tris, size, lo, hi, slots in rows:
        flag = "" if tris <= TRI_BUDGET else "  << over budget"
        print("%-15s %6d  %.3f/%.3f/%.3f   y[%.3f,%.3f] %s%s" % (
            name, tris, size.x, size.y, size.z, lo.y, hi.y, ", ".join(slots), flag))
        print("%-15s         x[%.3f,%.3f] z[%.3f,%.3f]" % ("", lo.x, hi.x, lo.z, hi.z))

    if args.preview:
        import item_preview
        tw, th = (int(v) for v in args.tile.lower().split("x"))
        objs = [b[0] for b in built]
        labels = [b[1] for b in built]
        item_preview.render_contact_sheet(objs, labels, os.path.abspath(args.preview), tile=(tw, th), cols=args.cols)
        print("preview:", os.path.abspath(args.preview))


if __name__ == "__main__":
    main()
