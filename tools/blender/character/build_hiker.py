"""SplintIt hiker NPC - deterministic Blender build (entry point).

Run (from anywhere):
  blender --background --factory-startup --python tools/blender/character/build_hiker.py -- [options]

Options:
  --project DIR        Unity project root (default: three levels above this file)
  --stage shape|hp|full   shape = quick low-res volume + previews; hp = high-poly check; full = everything
  --previews DIR       where preview PNGs go (default: <project>/Temp/HikerPreviews)
  --cache DIR          intermediate .blend cache (default: same as previews)
  --resume             full stage: reuse the cached baked .blend and redo skinning/shape keys/export
  --no-previews        skip preview renders
  --bake-size N        normal/base-colour map size (default 2048); AO uses N/2

Outputs (full):
  Assets/SplintItDemo/Art/NPC/HikerCharacter.fbx
  Assets/SplintItDemo/Art/NPC/Hiker/HikerCharacter_{BaseColor,Normal,AO}.png
"""
import os
import sys
import time
import math

HERE = os.path.dirname(os.path.abspath(__file__))
if HERE not in sys.path:
    sys.path.insert(0, HERE)

import bpy
import numpy as np

import sdf_core as sdf
import hiker_design as hd
import blender_util as bu
from blender_util import log


def parse_args():
    argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
    a = {"project": os.path.abspath(os.path.join(HERE, "..", "..", "..")), "stage": "full",
         "previews": None, "cache": None, "resume": False, "no_previews": False, "bake_size": 2048, "mpfb": None}
    i = 0
    while i < len(argv):
        k = argv[i]
        if k == "--project":
            a["project"] = argv[i + 1]; i += 1
        elif k == "--stage":
            a["stage"] = argv[i + 1]; i += 1
        elif k == "--previews":
            a["previews"] = argv[i + 1]; i += 1
        elif k == "--cache":
            a["cache"] = argv[i + 1]; i += 1
        elif k == "--bake-size":
            a["bake_size"] = int(argv[i + 1]); i += 1
        elif k == "--mpfb":
            a["mpfb"] = argv[i + 1]; i += 1
        elif k == "--resume":
            a["resume"] = True
        elif k == "--no-previews":
            a["no_previews"] = True
        i += 1
    if a["previews"] is None:
        a["previews"] = os.path.join(a["project"], "Temp", "HikerPreviews")
    if a["cache"] is None:
        a["cache"] = a["previews"]
    os.makedirs(a["previews"], exist_ok=True)
    os.makedirs(a["cache"], exist_ok=True)
    return a


ARGS = parse_args()
PROJECT = ARGS["project"]
NPC_DIR = os.path.join(PROJECT, "Assets", "SplintItDemo", "Art", "NPC")
SRC_FBX = os.path.join(NPC_DIR, "Character.fbx")
SEATED_FBX = os.path.join(NPC_DIR, "Animations", "Seated.fbx")
FINAL_FBX = os.path.join(NPC_DIR, "HikerCharacter.fbx")
FINAL_TEX_DIR = os.path.join(NPC_DIR, "Hiker")
# Build into a staging folder; publish() copies into Assets under the shared Unity lock so an
# editor refresh never imports half-written files.
STAGING = os.path.join(ARGS["cache"], "staging")
OUT_FBX = os.path.join(STAGING, "HikerCharacter.fbx")
TEX_DIR = os.path.join(STAGING, "Hiker")
LOCK_DIR = os.environ.get("HIKER_UNITY_LOCK", os.path.join(os.path.dirname(os.path.abspath(ARGS["cache"])), "unity.lock"))
PREV = ARGS["previews"]

LOW_VOXEL = 0.0030
TARGET_TRIS = 16800

T0 = time.time()


def stamp(msg):
    log(f"[{time.time() - T0:7.1f}s] {msg}")


# ====================================================================== geometry
def polygonize(ops, lo, hi, h, name, project=False, slab=40):
    v, q = sdf.surface_nets(ops, lo, hi, h, slab=slab, log=log)
    stamp(f"{name}: {len(v)} verts {len(q)} quads")
    if project:  # off by default: projection reveals spurious zeros in wide smooth-union blends (ridges)
        # sub-voxel clean-up only: larger steps can jump into weak-gradient blend valleys (ridges)
        v = sdf.project_to_surface(ops, v, iters=2, max_step=0.5 * h)
        stamp(f"{name}: projected")
    return bu.mesh_from_arrays(name, v, q)


BODY_BOX = ((-1.03, -0.27, -0.012), (1.03, 0.20, 1.815))
HEAD_BOX = ((-0.125, -0.135, 1.536), (0.125, 0.135, 1.812))


def build_low_base(design, h=LOW_VOXEL):
    ops = design.base_ops()
    ob = polygonize(ops, BODY_BOX[0], BODY_BOX[1], h, "HikerLowBase")
    return ob


def shape_previews(ob, design, tag):
    co = bu.mesh_verts(ob)
    bu.set_vertex_colors(ob, design.color(co))
    ob.data.materials.clear()
    ob.data.materials.append(bu.vcol_material())
    bu.smooth_shading(ob)
    eng = bu.setup_render((800, 1100), samples=24)
    stamp(f"render engine {eng}")
    bu.ground_plane()
    views = {
        "front": ((0, -1, 0.05), (0, 0, 0.9), 1.95),
        "three_quarter": ((-0.75, -1, 0.15), (0, 0, 0.9), 1.95),
        "side": ((-1, 0, 0.05), (0, 0, 0.9), 1.95),
    }
    for k, (d, tgt, hgt) in views.items():
        if k == "front":
            bpy.context.scene.render.resolution_x = 1400
            bpy.context.scene.render.resolution_y = 900
            bu.camera_look("Cam", (0, -6, 0.92), (0, 0, 0.92), ortho_scale=2.2)
        else:
            bpy.context.scene.render.resolution_x = 800
            bpy.context.scene.render.resolution_y = 1100
            bu.frame_camera("Cam", tgt, hgt, d)
            bpy.data.objects["Cam"].data.type = 'PERSP'
        bu.render_to(os.path.join(PREV, f"{tag}_{k}.png"))
    bpy.context.scene.render.resolution_x = 900
    bpy.context.scene.render.resolution_y = 900
    bu.frame_camera("Cam", (0, -0.02, 1.672), 0.30, (-0.35, -1, 0.08), lens=85)
    bu.render_to(os.path.join(PREV, f"{tag}_face.png"))
    bu.frame_camera("Cam", (0, -0.02, 1.672), 0.30, (-1, -0.12, 0.05), lens=85)
    bu.render_to(os.path.join(PREV, f"{tag}_face_side.png"))
    bu.frame_camera("Cam", (0, -0.02, 1.672), 0.30, (0, -1, 0.03), lens=85)
    bu.render_to(os.path.join(PREV, f"{tag}_face_front.png"))
    gray = bpy.data.materials.new("Gray")
    gray.diffuse_color = (0.6, 0.6, 0.6, 1)
    gray.use_nodes = True
    gray.node_tree.nodes["Principled BSDF"].inputs["Base Color"].default_value = (0.55, 0.55, 0.55, 1)
    for o in bpy.data.objects:
        if o.type == 'MESH' and o.name != "PreviewGround":
            o.data.materials.clear()
            o.data.materials.append(gray)
    bu.frame_camera("Cam", (0, -0.02, 1.665), 0.26, (-1, -0.35, 0.05), lens=85)
    bu.render_to(os.path.join(PREV, f"{tag}_face_gray_side.png"))
    bu.frame_camera("Cam", (0, -0.02, 1.672), 0.28, (-0.35, -1, 0.08), lens=85)
    bu.render_to(os.path.join(PREV, f"{tag}_face_gray.png"))
    if os.environ.get("HIKER_SHAPE_FAST", "1") == "1":
        return
    bu.frame_camera("Cam", (-0.80, 0.05, 1.43), 0.30, (0.0, -0.5, 1.0), lens=60)
    bu.render_to(os.path.join(PREV, f"{tag}_hand.png"))
    bu.frame_camera("Cam", (0.09, -0.05, 0.12), 0.32, (-0.8, -1, 0.5), lens=60)
    bu.render_to(os.path.join(PREV, f"{tag}_boot.png"))


# ====================================================================== main
def main():
    stage = ARGS["stage"]
    bu.reset_scene()
    arm = bu.import_character(SRC_FBX)
    for o in list(bpy.data.objects):
        if o.type == 'MESH':
            bpy.data.objects.remove(o)
    bones = bu.bone_dict(arm)
    use_mpfb = ARGS["mpfb"] is not None and os.path.exists(ARGS["mpfb"])
    design = hd.HikerDesign(bones, mpfb=use_mpfb and stage != "shape")
    stamp("character imported, Alpha meshes removed")

    if stage == "shape":
        h = float(os.environ.get("HIKER_SHAPE_VOXEL", "0.004"))
        ob = polygonize(design.base_ops(), BODY_BOX[0], BODY_BOX[1], h, "ShapeCheck")
        if os.environ.get("HIKER_SHAPE_HEAD", "1") == "1":
            lo, hi = HEAD_BOX
            bu.delete_faces_where(ob, lambda c: np.all((c > np.array(lo) + 0.004) & (c < np.array(hi)), axis=1))
            hob = polygonize(design.base_ops() + design.detail_ops(), lo, hi, 0.0012, "ShapeHead")
            co = bu.mesh_verts(hob)
            bu.set_vertex_colors(hob, design.color(co))
            hob.data.materials.append(bu.vcol_material())
            bu.smooth_shading(hob)
        shape_previews(ob, design, "shape")
        return
    if use_mpfb:
        import build_mpfb
        globals()["MPFB_BLEND"] = ARGS["mpfb"]
        build_mpfb.run(ARGS, arm, design, globals())
        return
    import build_pipeline
    build_pipeline.run(ARGS, arm, design, globals())


def publish():
    import shutil, datetime
    files = [(OUT_FBX, FINAL_FBX)] + [(os.path.join(TEX_DIR, n), os.path.join(FINAL_TEX_DIR, n)) for n in
                                      ("HikerCharacter_BaseColor.png", "HikerCharacter_Normal.png", "HikerCharacter_AO.png")]
    if not all(os.path.exists(a) for a, _ in files):
        log("publish skipped: staging incomplete")
        return
    t0 = time.time()
    while True:
        try:
            os.makedirs(LOCK_DIR)
            break
        except FileExistsError:
            if time.time() - t0 > 900:
                raise RuntimeError("Unity lock busy for 15 min: " + LOCK_DIR)
            time.sleep(3)
    try:
        with open(os.path.join(LOCK_DIR, "owner.txt"), "w") as f:
            f.write("hiker character build (tools/blender/character/build_hiker.py) " + datetime.datetime.now().isoformat())
        os.makedirs(FINAL_TEX_DIR, exist_ok=True)
        for a, b in files:
            shutil.copyfile(a, b + ".tmp")
            os.replace(b + ".tmp", b)
        log("published", [b for _, b in files])
    finally:
        shutil.rmtree(LOCK_DIR, ignore_errors=True)


if __name__ == "__main__":
    main()
    if "--no-publish" not in sys.argv:
        publish()
    stamp("done")
