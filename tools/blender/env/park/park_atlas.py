"""Build the park textures from the downloaded CC0 sources (run with: python -I park_atlas.py <dl_root> <out_dir>).

T_ParkAtlas.png      Tiny Treats Fun Playground gradient atlas (CC0) + custom cells (3,3) warm canopy,
                     (4,3) deep canopy, (5,3) bark, (7,3) concrete, (6,3) lawn.
T_ParkCityAtlas.png  KayKit City Builder Bits atlas (CC0), 512.
T_ParkPavers.png     ambientCG PavingStones128 (CC0) stylised: warm tint, low contrast, 512.
T_ParkSlabs.png      ambientCG PavingStones136 (CC0) stylised light slabs, 512.
T_ParkRubber.png     ambientCG Rubber004 (CC0) as a light grey EPDM grain to be tinted by the material, 512.
T_ParkGrassDetail.png ambientCG Grass005 (CC0) luminance detail (x2 multiply detail map), 512.
T_ParkFacade.png     procedural window/facade tile for the skyline towers, 256.
T_ParkBlob.png       soft radial contact-shadow blob, 128.
"""
import os
import sys
from PIL import Image, ImageFilter, ImageEnhance, ImageDraw, ImageOps

DL, OUT = sys.argv[1], sys.argv[2]
TEX = os.path.join(OUT, "Textures")
os.makedirs(TEX, exist_ok=True)


def hexc(h):
    h = h.lstrip('#')
    return tuple(int(h[i:i + 2], 16) for i in (0, 2, 4))


def paint_cell(im, col, row, top, bottom):
    W, H = im.size
    cw, ch = W // 8, H // 4
    t, b = hexc(top), hexc(bottom)
    d = ImageDraw.Draw(im)
    for y in range(ch):
        k = y / (ch - 1)
        c = tuple(int(t[i] + (b[i] - t[i]) * k) for i in range(3))
        d.line([(col * cw, row * ch + y), (col * cw + cw - 1, row * ch + y)], fill=c)


atlas = Image.open(os.path.join(DL, "tinytreats_fun_playground/x/Tiny_Treats_Fun_Playground_1.0_FREE/Assets/gltf/tiny_treats_texture_1.png")).convert("RGB")
paint_cell(atlas, 3, 3, "#A8D16A", "#3F7D3A")   # warm canopy (sunlit top -> shaded underside)
paint_cell(atlas, 4, 3, "#86C062", "#2C6343")   # deep canopy
paint_cell(atlas, 5, 3, "#8E7058", "#5A4334")   # bark
paint_cell(atlas, 6, 3, "#8CC063", "#5E9A48")   # lawn
paint_cell(atlas, 7, 3, "#E4E0D8", "#ABA69C")   # concrete kerb
atlas.save(os.path.join(TEX, "T_ParkAtlas.png"))

city = Image.open(os.path.join(DL, "kaykit_city_builder_bits/x/KayKit_City_Builder_Bits_1.0_FREE/Assets/gltf/citybits_texture.png")).convert("RGB")
city.resize((512, 512), Image.LANCZOS).save(os.path.join(TEX, "T_ParkCityAtlas.png"))


def stylise(src, size, tint, contrast, blur, bright=1.0, sat=None):
    im = Image.open(src).convert("RGB").resize((size, size), Image.LANCZOS)
    if blur:
        im = im.filter(ImageFilter.GaussianBlur(blur))
    g = ImageOps.grayscale(im)
    g = ImageEnhance.Contrast(g).enhance(contrast)
    g = ImageEnhance.Brightness(g).enhance(bright)
    t = hexc(tint)
    return Image.merge("RGB", [g.point(lambda v, c=c: min(255, int(v * c / 200))) for c in t])


acg = lambda a, m: os.path.join(DL, "ambientcg_%s/x/%s_1K-JPG_%s.jpg" % (a, a, m))
stylise(acg("PavingStones128", "Color"), 512, "#EAD8BE", 0.5, 0.9, 1.12).save(os.path.join(TEX, "T_ParkPavers.png"))
stylise(acg("PavingStones136", "Color"), 512, "#EDE6DA", 0.7, 0.8, 1.05).save(os.path.join(TEX, "T_ParkSlabs.png"))
r = ImageOps.grayscale(Image.open(acg("Rubber004", "Color")).resize((512, 512), Image.LANCZOS))
r = ImageOps.autocontrast(r, cutoff=1)
r = r.point(lambda v: int(170 + (v / 255.0) * 70))
Image.merge("RGB", [r, r, r]).save(os.path.join(TEX, "T_ParkRubber.png"))
g = ImageOps.grayscale(Image.open(acg("Grass005", "Color")).resize((512, 512), Image.LANCZOS))
g = ImageOps.autocontrast(g, cutoff=1).point(lambda v: int(104 + (v / 255.0) * 48))   # ~128 mean for x2 detail
Image.merge("RGB", [g, g, g]).save(os.path.join(TEX, "T_ParkGrassDetail.png"))

# facade tile: one bay x one storey (wraps), white-ish wall with a blue window and a sill
F = 256
fac = Image.new("RGB", (F, F), (236, 232, 224))
d = ImageDraw.Draw(fac)
d.rectangle([40, 56, 216, 206], fill=(92, 120, 150))
d.rectangle([40, 56, 216, 92], fill=(150, 178, 204))      # sky reflection band
d.rectangle([124, 56, 132, 206], fill=(220, 216, 208))     # mullion
d.rectangle([32, 206, 224, 218], fill=(205, 200, 192))     # sill
d.rectangle([0, 0, F, 10], fill=(214, 209, 200))           # floor slab line
fac.save(os.path.join(TEX, "T_ParkFacade.png"))

B = 128
blob = Image.new("RGBA", (B, B), (0, 0, 0, 0))
px = blob.load()
for y in range(B):
    for x in range(B):
        dx, dy = (x + 0.5) / B * 2 - 1, (y + 0.5) / B * 2 - 1
        rr = (dx * dx + dy * dy) ** 0.5
        a = min(1.0, max(0.0, 1.0 - rr) ** 1.25 * 1.15)
        px[x, y] = (255, 255, 255, int(255 * a))
blob.save(os.path.join(TEX, "T_ParkBlob.png"))
print("textures ->", TEX, sorted(os.listdir(TEX)))
