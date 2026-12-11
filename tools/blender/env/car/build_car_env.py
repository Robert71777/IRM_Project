"""One-shot pipeline for the car-breakdown environment art (system Python 3 + Pillow; run with -I).
  python -I build_car_env.py <downloadsDir> [<projectRoot>]
<downloadsDir> holds the per-source download folders (pp_barn_q, pp_silo_q, pp_farmhouse_g, pp_tractor,
acg_Asphalt025C, acg_Gravel040).  Writes into Assets/SplintItDemo/Art/Env/Car/{Models,Textures,Data}.
Steps: extract farmhouse/tractor colour maps -> atlases (make_car_atlas.py) -> road/gravel textures ->
build_car.py, build_props.py, build_farm.py (Blender, headless)."""
import os, shutil, subprocess, sys
from PIL import Image, ImageOps, ImageStat

HERE = os.path.dirname(os.path.abspath(__file__))
BLENDER = r"C:\Program Files\Blender Foundation\Blender 5.2\blender.exe"


def run(args):
    print(">>", " ".join(os.path.basename(a) if os.path.isabs(a) else a for a in args))
    r = subprocess.run(args, capture_output=True, text=True)
    for line in (r.stdout + r.stderr).splitlines():
        if line.startswith(("OBJ", "EXPORT", "FARM", "IMG", "UV", "atlases", "Traceback", "Error")) or "Error" in line:
            print("   ", line)
    if r.returncode != 0:
        raise SystemExit("step failed: %s" % args)


def blender(script, *args):
    run([BLENDER, "--background", "--factory-startup", "--python", os.path.join(HERE, script), "--"] + list(args))


def tile_texture(src, dst, size, mean, contrast, sat=0.35):
    """Re-level a photo texture for the stylised look: target mean luminance, softened contrast, desaturated."""
    im = Image.open(src).convert("RGB").resize((size, size), Image.LANCZOS)
    grey = ImageOps.grayscale(im)
    m = ImageStat.Stat(grey).mean[0] / 255.0
    px = im.load()
    for y in range(size):
        for x in range(size):
            r, g, b = [c / 255.0 for c in px[x, y]]
            l = 0.299 * r + 0.587 * g + 0.114 * b
            nl = mean + (l - m) * contrast
            k = nl / max(l, 1e-3)
            r, g, b = r * k, g * k, b * k
            r, g, b = [nl + (c - nl) * sat for c in (r, g, b)]
            px[x, y] = tuple(max(0, min(255, int(c * 255))) for c in (r, g, b))
    im.save(dst)


def main():
    dl = os.path.abspath(sys.argv[1])
    root = os.path.abspath(sys.argv[2]) if len(sys.argv) > 2 else os.path.abspath(os.path.join(HERE, "..", "..", "..", ".."))
    art = os.path.join(root, "Assets", "SplintItDemo", "Art", "Env", "Car")
    models, tex, data = (os.path.join(art, d) for d in ("Models", "Textures", "Data"))
    for d in (models, tex, data):
        os.makedirs(d, exist_ok=True)
    work = os.path.join(dl, "_car_work")
    os.makedirs(work, exist_ok=True)

    farm, tractor = os.path.join(dl, "pp_farmhouse_g", "farmhouse_g.glb"), os.path.join(dl, "pp_tractor", "tractor.glb")
    blender("car_uvcheck.py", work, farm, tractor)
    run([sys.executable, "-I", os.path.join(HERE, "make_car_atlas.py"), tex,
         os.path.join(work, "farmhouse_g_FarmHouse_BaseColor.png"), os.path.join(work, "tractor_Tractor_BaseColor.png")])
    shutil.copy(os.path.join(HERE, "car_palette.json"), os.path.join(data, "car_palette.json"))

    a = os.path.join(dl, "acg_Asphalt025C"); g = os.path.join(dl, "acg_Gravel040")
    tile_texture(os.path.join(a, "Asphalt025C_1K-JPG_Color.jpg"), os.path.join(tex, "T_CarAsphalt.png"), 1024, 0.42, 0.8, 0.25)
    shutil.copy(os.path.join(a, "Asphalt025C_1K-JPG_NormalGL.jpg"), os.path.join(tex, "T_CarAsphalt_N.jpg"))
    tile_texture(os.path.join(g, "Gravel040_1K-JPG_Color.jpg"), os.path.join(tex, "T_CarGravel.png"), 1024, 0.55, 0.9, 0.45)
    shutil.copy(os.path.join(g, "Gravel040_1K-JPG_NormalGL.jpg"), os.path.join(tex, "T_CarGravel_N.jpg"))

    blender("build_car.py", os.path.join(models, "SM_CarHatchback.fbx"))
    blender("build_props.py", os.path.join(models, "SM_CarProps.fbx"))
    blender("build_farm.py", os.path.join(models, "SM_CarFarm.fbx"),
            os.path.join(dl, "pp_barn_q", "barn_q.glb"), os.path.join(dl, "pp_silo_q", "silo_q.glb"), farm, tractor)
    print("done ->", art)


if __name__ == "__main__":
    main()
