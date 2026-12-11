"""Builds the Car-breakdown texture atlases (run with system Python + Pillow, -I):
  T_CarPalette.png    256x256  flat colour cells + gradient strips (see car_palette.json)
  T_CarPaletteMS.png  256x256  metallic (R) / smoothness (A) for the same cells (linear)
  T_CarDecals.png     1024x1024 sign faces, number plate, km post, farm-shop sign,
                      farmhouse + tractor colour maps (downscaled from the CC-BY Poly models)
usage: python -I make_car_atlas.py <outDir> [<farmhouseTex> <tractorTex>]
Decal atlas layout (pixels, origin top-left) is mirrored in car_lib.DECAL_RECTS.
"""
import json, math, os, sys
from PIL import Image, ImageDraw, ImageFont

HERE = os.path.dirname(os.path.abspath(__file__))
PAL = json.load(open(os.path.join(HERE, "car_palette.json")))
FONT_B = "C:/Windows/Fonts/arialbd.ttf"
FONT_R = "C:/Windows/Fonts/arial.ttf"


def hexc(h):
    h = h.lstrip("#")
    return tuple(int(h[i:i + 2], 16) for i in (0, 2, 4))


def palette(out):
    col = Image.new("RGBA", (256, 256), (255, 0, 255, 255))
    ms = Image.new("RGBA", (256, 256), (0, 0, 0, 30))
    dc, dm = ImageDraw.Draw(col), ImageDraw.Draw(ms)
    for i, (name, hx, met, sm) in enumerate(PAL["flat"]):
        cx, cy = (i % 16) * 16, (i // 16) * 16
        dc.rectangle([cx, cy, cx + 15, cy + 15], fill=hexc(hx) + (255,))
        dm.rectangle([cx, cy, cx + 15, cy + 15], fill=(int(met * 255), 0, 0, int(sm * 255)))
    for j, (name, lo, hi, sm) in enumerate(PAL["grad"]):
        x0 = j * 16
        a, b = hexc(lo), hexc(hi)
        for k in range(64):
            t = (63 - k) / 63.0          # bottom row (y=255) = lo, top (y=192) = hi
            t = t * t * (3 - 2 * t) * 0.85 + t * 0.15
            c = tuple(int(a[n] + (b[n] - a[n]) * t) for n in range(3))
            y = 192 + k
            dc.line([(x0, y), (x0 + 15, y)], fill=c + (255,))
            dm.line([(x0, y), (x0 + 15, y)], fill=(0, 0, 0, int(sm * 255)))
    col.convert("RGB").save(os.path.join(out, "T_CarPalette.png"))
    ms.save(os.path.join(out, "T_CarPaletteMS.png"))


def font(path, size):
    return ImageFont.truetype(path, size)


def ctext(d, cx, cy, s, f, fill):
    l, t, r, b = d.textbbox((0, 0), s, font=f)
    d.text((cx - (r - l) / 2 - l, cy - (b - t) / 2 - t), s, font=f, fill=fill)


def speed_sign(im, x, y, n=256):
    d = ImageDraw.Draw(im)
    d.rectangle([x, y, x + n - 1, y + n - 1], fill=(154, 161, 168))
    d.ellipse([x + 2, y + 2, x + n - 3, y + n - 3], fill=(250, 250, 246))
    d.ellipse([x + 2, y + 2, x + n - 3, y + n - 3], outline=(208, 32, 45), width=int(n * 0.11))
    ctext(d, x + n / 2, y + n / 2 + 2, "100", font(FONT_B, int(n * 0.36)), (20, 20, 24))


def deer_sign(im, x, y, n=256):
    d = ImageDraw.Draw(im)
    d.rectangle([x, y, x + n - 1, y + n - 1], fill=(154, 161, 168))
    pad = 6
    tri = [(x + n / 2, y + pad), (x + n - pad, y + n - pad - 18), (x + pad, y + n - pad - 18)]
    d.polygon(tri, fill=(208, 32, 45))
    k = 34
    inner = [(x + n / 2, y + pad + k * 1.2), (x + n - pad - k, y + n - pad - 18 - k * 0.55), (x + pad + k, y + n - pad - 18 - k * 0.55)]
    d.polygon(inner, fill=(250, 250, 246))
    # leaping deer (stylised): body, neck, head, antlers, legs
    ink = (20, 20, 24)
    ox, oy, s = x + n * 0.5, y + n * 0.64, n / 256.0
    def P(px, py): return (ox + px * s, oy + py * s)
    d.ellipse([P(-38, -14), P(26, 12)], fill=ink)                       # body
    d.polygon([P(14, -10), P(26, -40), P(36, -38), P(26, 4)], fill=ink)   # neck
    d.ellipse([P(24, -50), P(46, -36)], fill=ink)                       # head
    d.polygon([P(42, -46), P(56, -40), P(44, -38)], fill=ink)            # muzzle
    for a, b in (((30, -48), (24, -66)), ((24, -66), (16, -72)), ((24, -66), (30, -76)), ((36, -48), (42, -66)), ((42, -66), (50, -72))):
        d.line([P(*a), P(*b)], fill=ink, width=max(2, int(4 * s)))      # antlers
    for a, b in (((18, 4), (44, 22)), ((10, 6), (36, 28)), ((-30, 4), (-52, 22)), ((-24, 6), (-48, 30))):
        d.line([P(*a), P(*b)], fill=ink, width=max(3, int(7 * s)))      # legs (leaping)
    d.polygon([P(-38, -8), P(-50, -16), P(-40, -2)], fill=ink)           # tail


def priority_sign(im, x, y, n=256):
    d = ImageDraw.Draw(im)
    d.rectangle([x, y, x + n - 1, y + n - 1], fill=(250, 250, 246))
    c = n / 2
    d.polygon([(x + c, y + 4), (x + n - 4, y + c), (x + c, y + n - 4), (x + 4, y + c)], outline=(30, 30, 30), fill=(250, 250, 246))
    k = n * 0.2
    d.polygon([(x + c, y + k), (x + n - k, y + c), (x + c, y + n - k), (x + k, y + c)], fill=(246, 196, 32), outline=(30, 30, 30))


def km_plate(im, x, y, n=256):
    d = ImageDraw.Draw(im)
    d.rectangle([x, y, x + n - 1, y + n - 1], fill=(236, 232, 223))
    d.rectangle([x, y, x + n - 1, y + int(n * 0.22)], fill=(42, 42, 42))
    ctext(d, x + n / 2, y + n * 0.48, "12,4", font(FONT_B, int(n * 0.24)), (30, 30, 30))
    ctext(d, x + n / 2, y + n * 0.75, "km", font(FONT_R, int(n * 0.14)), (30, 30, 30))


def number_plate(im, x, y, w=512, h=128):
    d = ImageDraw.Draw(im)
    d.rounded_rectangle([x, y, x + w - 1, y + h - 1], radius=10, fill=(246, 246, 240), outline=(30, 30, 30), width=5)
    d.rounded_rectangle([x + 5, y + 5, x + 58, y + h - 6], radius=6, fill=(32, 64, 168))
    for k in range(12):   # ring of stars
        a = k / 12 * math.tau
        sx, sy = x + 31 + math.cos(a) * 15, y + 40 + math.sin(a) * 15
        d.ellipse([sx - 2.5, sy - 2.5, sx + 2.5, sy + 2.5], fill=(250, 210, 40))
    ctext(d, x + w / 2 + 28, y + h / 2 + 2, "SPL\u00b7IT 112", font(FONT_B, 82), (24, 24, 26))


def direction_sign(im, x, y, w=512, h=128):
    d = ImageDraw.Draw(im)
    d.rectangle([x, y, x + w - 1, y + h - 1], fill=(246, 196, 32))
    d.rectangle([x + 6, y + 6, x + w - 7, y + h - 7], outline=(24, 24, 24), width=5)
    ctext(d, x + w * 0.40, y + h / 2, "Millbrook 3 km", font(FONT_B, 50), (24, 24, 24))
    ax, ay = x + w - 70, y + h / 2
    d.polygon([(ax + 50, ay), (ax + 18, ay - 30), (ax + 18, ay - 12), (ax - 18, ay - 12), (ax - 18, ay + 12), (ax + 18, ay + 12), (ax + 18, ay + 30)], fill=(24, 24, 24))


def farm_sign(im, x, y, w=512, h=128):
    d = ImageDraw.Draw(im)
    d.rectangle([x, y, x + w - 1, y + h - 1], fill=(140, 104, 72))
    for k in range(3):   # planks
        yy = y + k * h / 3
        d.line([(x, yy), (x + w, yy)], fill=(104, 76, 52), width=4)
    d.rounded_rectangle([x + 12, y + 10, x + w - 13, y + h - 11], radius=12, fill=(244, 238, 222))
    ctext(d, x + w / 2, y + h * 0.38, "FARM SHOP", font(FONT_B, 50), (150, 52, 38))
    ctext(d, x + w / 2, y + h * 0.72, "eggs \u00b7 honey \u00b7 apples", font(FONT_R, 28), (60, 60, 60))


def decals(out, farm_tex, tractor_tex):
    im = Image.new("RGB", (1024, 1024), (128, 128, 128))
    speed_sign(im, 0, 0)
    deer_sign(im, 256, 0)
    priority_sign(im, 512, 0)
    km_plate(im, 768, 0)
    number_plate(im, 0, 256)
    direction_sign(im, 512, 256)
    farm_sign(im, 512, 384)
    # 0..512 x 384..512: spare (grey)
    for path, ox in ((farm_tex, 0), (tractor_tex, 512)):
        if path and os.path.exists(path):
            t = Image.open(path).convert("RGB").resize((512, 512), Image.LANCZOS)
            im.paste(t, (ox, 512))
    im.save(os.path.join(out, "T_CarDecals.png"))


if __name__ == "__main__":
    out = sys.argv[1]
    os.makedirs(out, exist_ok=True)
    palette(out)
    decals(out, sys.argv[2] if len(sys.argv) > 2 else None, sys.argv[3] if len(sys.argv) > 3 else None)
    print("atlases written to", out)
