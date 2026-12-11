"""Build the hiking texture set from downloaded Poly Haven CC0 maps + the palette (run with system Python + Pillow, -I).
usage: python -I process_textures.py <polyhaven_dl_root> <unity Art/Env/Hiking/Textures dir> <palette.json>"""
import json, os, sys
from PIL import Image, ImageOps, ImageStat, ImageFilter

src, out, palpath = sys.argv[1:4]
os.makedirs(out, exist_ok=True)

def tex(asset, kind):
    for root in (os.path.join(src, asset, "textures"), os.path.join(src, asset)):
        if os.path.isdir(root):
            for f in os.listdir(root):
                if kind in f and f.endswith((".jpg", ".png")):
                    return Image.open(os.path.join(root, f))
    raise FileNotFoundError(asset + " " + kind)

def rock_grade(im):
    """Stylise scanned rock: browns -> cool light grey, mossy greens kept and brightened."""
    hsv = im.convert("HSV")
    h, s_, v = hsv.split()
    H, S, V = h.load(), s_.load(), v.load()
    w, hh = im.size
    for y in range(hh):
        for x in range(w):
            hue = H[x, y]          # 0..255
            green = 40 <= hue <= 110
            if green:
                S[x, y] = min(255, int(S[x, y] * 1.25)); V[x, y] = min(255, int(V[x, y] * 1.12 + 8))
            else:
                S[x, y] = int(S[x, y] * 0.35); V[x, y] = min(255, int(V[x, y] * 1.06 + 8))
    rgb = Image.merge("HSV", (h, s_, v)).convert("RGB")
    tint = Image.new("RGB", rgb.size, (150, 156, 166))
    return Image.blend(rgb, tint, 0.12)


# ---------------------------------------------------------------- 1. prop atlases (2x2 cells of 512 in 1024, 6 px gutter)
CELL, PAD = 512, 6
ATLASES = {
    "T_HikingPropsA": ["tree_stump_01", "tree_stump_02", "dead_tree_trunk", "boulder_01"],
    "T_HikingPropsB": ["rock_moss_set_01", "wooden_lantern_01", "pot_enamel_01", "wooden_axe"],
}
layout = {}
for name, assets in ATLASES.items():
    for kind, suffix, mode in (("diff", "", "RGB"), ("nor_gl", "_N", "RGB")):
        atlas = Image.new(mode, (CELL * 2, CELL * 2))
        for i, a in enumerate(assets):
            cx, cy = i % 2, i // 2                    # cell (0,0) = top-left of the image
            im = tex(a, kind).convert(mode)
            bg = im.resize((CELL, CELL), Image.LANCZOS)   # gutter = edge colours of the same map
            fg = im.resize((CELL - 2 * PAD, CELL - 2 * PAD), Image.LANCZOS)
            if kind == "diff":
                # gentle stylised grade: a bit more saturation + warmth, lifted shadows
                from PIL import ImageEnhance
                fg = ImageEnhance.Color(fg).enhance(1.18); bg = ImageEnhance.Color(bg).enhance(1.18)
                fg = ImageEnhance.Brightness(fg).enhance(1.06); bg = ImageEnhance.Brightness(bg).enhance(1.06)
            if kind == "diff" and a in ("rock_moss_set_01", "boulder_01"):
                fg, bg = rock_grade(fg), rock_grade(bg)
            atlas.paste(bg, (cx * CELL, cy * CELL))
            atlas.paste(fg, (cx * CELL + PAD, cy * CELL + PAD))
            # UV transform for Blender (v up): u' = u*s + ox, v' = v*s + oy
            s = (CELL - 2 * PAD) / (2 * CELL)
            layout[a] = {"atlas": name, "scale": s, "ox": (cx * CELL + PAD) / (2 * CELL), "oy": 1 - (cy * CELL + CELL - PAD) / (2 * CELL)}
        atlas.save(os.path.join(out, name + suffix + ".png"))
json.dump(layout, open(os.path.join(os.path.dirname(os.path.abspath(palpath)), "atlas_layout.json"), "w"), indent=1)

# ---------------------------------------------------------------- 2. fern (alpha in A), 512
d = tex("fern_02", "diff").convert("RGB").resize((512, 512), Image.LANCZOS)
from PIL import ImageEnhance
d = ImageEnhance.Color(d).enhance(1.25)
a = tex("fern_02", "alpha").convert("L").resize((512, 512), Image.LANCZOS)
rgba = d.copy(); rgba.putalpha(a)
rgba.save(os.path.join(out, "T_Fern.png"))

# ---------------------------------------------------------------- 3. ground detail (neutral-mean, mostly greyscale, tileable 512)
def detail(asset, keep_colour, name):
    im = tex(asset, "diff").convert("RGB").resize((512, 512), Image.LANCZOS)
    grey = ImageOps.grayscale(im).convert("RGB")
    im = Image.blend(grey, im, keep_colour)
    st = ImageStat.Stat(im)
    k = [127.5 / max(1, m) for m in st.mean]
    im = Image.merge("RGB", [ch.point(lambda v, kk=kk: max(0, min(255, int(127.5 + (v * kk - 127.5) * 1.15)))) for ch, kk in zip(im.split(), k)])
    im.save(os.path.join(out, name))
detail("leafy_grass", 0.35, "T_GroundDetail_Grass.png")
detail("forest_ground_04", 0.25, "T_GroundDetail_Dirt.png")
detail("forest_floor", 0.6, "T_GroundDetail_Leaves.png")

# ---------------------------------------------------------------- 3b. seat log atlas (1024): bark top 3/4, end grain bottom-left
import math, random
from PIL import ImageEnhance, ImageDraw
bark = tex("bark_brown_02", "diff").convert("RGB").resize((1024, 768), Image.LANCZOS)
bark = ImageEnhance.Color(bark).enhance(1.15); bark = ImageEnhance.Brightness(bark).enhance(1.12)
barkN = tex("bark_brown_02", "nor_gl").convert("RGB").resize((1024, 768), Image.LANCZOS)
log = Image.new("RGB", (1024, 1024), (120, 84, 52)); logN = Image.new("RGB", (1024, 1024), (128, 128, 255))
log.paste(bark, (0, 0)); logN.paste(barkN, (0, 0))
rnd = random.Random(4)
for k, ox in enumerate((0, 256)):
    end = Image.new("RGB", (256, 256)); px = end.load()
    for y in range(256):
        for x in range(256):
            dx, dy = (x - 128) / 118.0, (y - 128) / 118.0
            r = math.hypot(dx, dy)
            a = math.atan2(dy, dx)
            ring = 0.5 + 0.5 * math.sin((r + 0.025 * math.sin(a * 5 + k)) * 46)
            base = (226, 190, 136) if r < 0.93 else (110, 76, 48)
            dark = 0.82 + 0.18 * ring - 0.12 * max(0, r - 0.75)
            crack = 0.75 if (abs(math.sin(a * 1.5 + k)) < 0.03 and r < 0.8) else 1.0
            px[x, y] = tuple(int(c * dark * crack) for c in base)
    log.paste(end, (ox, 768))
log.save(os.path.join(out, "T_SeatLog.png")); logN.save(os.path.join(out, "T_SeatLog_N.png"))

# ---------------------------------------------------------------- 4. palette 256x256 (vertical gradient per cell)
pal = json.load(open(palpath))
G, C = pal["grid"], pal["cell"]
img = Image.new("RGB", (G * C, G * C), (255, 0, 255))
px = img.load()
names = list(pal["colors"].keys())
for idx, n in enumerate(names):
    h = pal["colors"][n].lstrip("#"); base = [int(h[i:i + 2], 16) for i in (0, 2, 4)]
    col, row = idx % G, idx // G
    for y in range(C):
        t = 1 - (y + 0.5) / C              # image y=0 is the top -> v=1 (light)
        k = pal["dark"] + (pal["light"] - pal["dark"]) * t
        # warm the lights / cool the darks a touch (stylised shading)
        c = [base[0] * k * (1.03 if t > 0.5 else 0.97), base[1] * k, base[2] * k * (0.97 if t > 0.5 else 1.04)]
        c = tuple(max(0, min(255, int(v))) for v in c)
        for x in range(C):
            px[col * C + x, row * C + y] = c
img.save(os.path.join(out, "T_HikingPalette.png"))
json.dump({n: i for i, n in enumerate(names)}, open(os.path.join(os.path.dirname(os.path.abspath(palpath)), "palette_index.json"), "w"), indent=1)

# ---------------------------------------------------------------- 5. flame + mountain gradients
fl = Image.new("RGBA", (16, 128)); p = fl.load()
for y in range(128):
    t = 1 - y / 127.0      # v: 0 bottom .. 1 top
    stops = [(0.0, (255, 246, 196)), (0.35, (255, 196, 70)), (0.7, (255, 120, 32)), (1.0, (220, 62, 22))]
    for i in range(len(stops) - 1):
        if stops[i][0] <= t <= stops[i + 1][0]:
            f = (t - stops[i][0]) / (stops[i + 1][0] - stops[i][0]); c = [int(stops[i][1][j] + (stops[i + 1][1][j] - stops[i][1][j]) * f) for j in range(3)]
    for x in range(16): p[x, y] = (*c, 255)
fl.save(os.path.join(out, "T_FlameGradient.png"))
print(json.dumps(layout, indent=0))
