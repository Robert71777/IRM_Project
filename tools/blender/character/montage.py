"""Tiny image montage helper (Blender images, no PIL needed)."""
import bpy
import numpy as np


def load_rgba(path):
    img = bpy.data.images.load(path, check_existing=False)
    w, h = img.size
    a = np.empty(w * h * 4, dtype=np.float32)
    img.pixels.foreach_get(a)
    bpy.data.images.remove(img)
    return a.reshape(h, w, 4)


def resize_nn(a, h, w):
    H, W = a.shape[:2]
    yi = (np.arange(h) * H / h).astype(int)
    xi = (np.arange(w) * W / w).astype(int)
    return a[yi][:, xi]


def fit_cell(a, ch, cw, bg=(0.12, 0.12, 0.13, 1.0)):
    H, W = a.shape[:2]
    s = min(ch / H, cw / W)
    h, w = max(1, int(H * s)), max(1, int(W * s))
    r = resize_nn(a, h, w)
    cell = np.empty((ch, cw, 4), dtype=np.float32)
    cell[:] = bg
    y0, x0 = (ch - h) // 2, (cw - w) // 2
    cell[y0:y0 + h, x0:x0 + w] = r
    return cell


def montage(paths, out, cols, cell=(360, 360), labels=None, pad=6):
    ch, cw = cell
    rows = (len(paths) + cols - 1) // cols
    H = rows * (ch + pad) + pad
    W = cols * (cw + pad) + pad
    canvas = np.empty((H, W, 4), dtype=np.float32)
    canvas[:] = (0.06, 0.06, 0.07, 1.0)
    for i, p in enumerate(paths):
        if p is None:
            continue
        r, c = divmod(i, cols)
        a = load_rgba(p)
        cellimg = fit_cell(a, ch, cw)
        # blender images are bottom-up: place rows from the top
        y = H - pad - (r + 1) * (ch + pad) + pad
        x = pad + c * (cw + pad)
        canvas[y:y + ch, x:x + cw] = cellimg
    img = bpy.data.images.new("montage", W, H, alpha=True)
    img.pixels.foreach_set(canvas.ravel())
    img.filepath_raw = out
    img.file_format = 'PNG'
    img.save()
    bpy.data.images.remove(img)
    return out


def crop_rel(a, box):
    """box = (x0, y0, x1, y1) relative, measured from the TOP-left (blender arrays are bottom-up)."""
    H, W = a.shape[:2]
    x0, y0, x1, y1 = box
    r0, r1 = int((1 - y1) * H), int((1 - y0) * H)
    c0, c1 = int(x0 * W), int(x1 * W)
    return a[max(r0, 0):min(r1, H), max(c0, 0):min(c1, W)]


def sheet(rows, out, cell=(320, 320), pad=8, bg=(0.06, 0.06, 0.07, 1.0)):
    """rows: list of lists of (path, crop_box or None)."""
    ch, cw = cell
    cols = max(len(r) for r in rows)
    H = len(rows) * (ch + pad) + pad
    W = cols * (cw + pad) + pad
    canvas = np.empty((H, W, 4), dtype=np.float32)
    canvas[:] = bg
    for ri, row in enumerate(rows):
        for ci, item in enumerate(row):
            if item is None:
                continue
            path, box = item
            a = load_rgba(path)
            if box is not None:
                a = crop_rel(a, box)
            cimg = fit_cell(a, ch, cw)
            y = H - pad - (ri + 1) * (ch + pad) + pad
            x = pad + ci * (cw + pad)
            canvas[y:y + ch, x:x + cw] = cimg
    img = bpy.data.images.new("sheet", W, H, alpha=True)
    img.pixels.foreach_set(canvas.ravel())
    img.filepath_raw = out
    img.file_format = 'PNG'
    img.save()
    bpy.data.images.remove(img)
    return out
