"""Contact-sheet preview renderer for the generated SplintIt items (Workbench)."""

import math
import os

import bpy
from mathutils import Vector

from item_lib import UNITY_TO_BLENDER, get_material


def _unity_dir(x, y, z):
    v = UNITY_TO_BLENDER.to_3x3() @ Vector((x, y, z))
    return v.normalized()


def _setup_scene(tile_w, tile_h):
    sc = bpy.context.scene
    try:
        sc.render.engine = 'BLENDER_WORKBENCH'
    except TypeError:
        sc.render.engine = 'BLENDER_EEVEE'
    sc.render.resolution_x = tile_w
    sc.render.resolution_y = tile_h
    sc.render.resolution_percentage = 100
    sc.render.film_transparent = False
    sc.render.image_settings.file_format = 'PNG'
    sc.render.image_settings.color_mode = 'RGB'
    try:
        sc.view_settings.view_transform = 'Standard'
    except TypeError:
        pass
    sh = sc.display.shading
    sh.light = 'STUDIO'
    sh.color_type = 'MATERIAL'
    sh.show_cavity = True
    sh.cavity_type = 'BOTH'
    sh.cavity_ridge_factor = 0.6
    sh.cavity_valley_factor = 1.0
    sh.show_object_outline = True
    sh.object_outline_color = (0.08, 0.08, 0.1)
    sh.show_shadows = True
    sh.shadow_intensity = 0.35
    sc.display.shadow_focus = 0.4
    if sc.world is None:
        sc.world = bpy.data.worlds.new("PreviewWorld")
    sc.world.color = (0.62, 0.70, 0.78)
    sc.render.dither_intensity = 0.0
    return sc


def render_contact_sheet(objs, labels, out_png, tile=(480, 360), cols=4, tmp_dir=None):
    """objs: finished item objects; labels: one string per object."""
    import numpy as np
    tw, th = tile
    sc = _setup_scene(tw, th)
    tmp_dir = tmp_dir or os.path.dirname(out_png)
    os.makedirs(tmp_dir, exist_ok=True)

    cam_data = bpy.data.cameras.new("PreviewCam")
    cam_data.type = 'ORTHO'
    cam_data.clip_start = 0.001
    cam_data.clip_end = 10.0
    cam = bpy.data.objects.new("PreviewCam", cam_data)
    sc.collection.objects.link(cam)
    sc.camera = cam

    txt_data = bpy.data.curves.new("PreviewLabel", 'FONT')
    txt = bpy.data.objects.new("PreviewLabel", txt_data)
    sc.collection.objects.link(txt)
    txt.parent = cam
    txt_data.align_x = 'LEFT'
    txt_data.align_y = 'TOP'
    txt_mat = get_material("_PreviewLabel", "#1A1D24", 0.0)
    txt_data.materials.append(txt_mat)

    # ground plane catching the shadow
    me = bpy.data.meshes.new("PreviewGround")
    me.from_pydata([(-5, -5, 0), (5, -5, 0), (5, 5, 0), (-5, 5, 0)], [], [(0, 1, 2, 3)])
    ground = bpy.data.objects.new("PreviewGround", me)
    me.materials.append(get_material("_PreviewGround", "#DCE3EA", 0.0))
    sc.collection.objects.link(ground)

    for o in objs:
        o.hide_render = True
    paths = []
    for idx, (o, label) in enumerate(zip(objs, labels)):
        o.hide_render = False
        bb = [o.matrix_world @ Vector(c) for c in o.bound_box]
        lo = Vector((min(p.x for p in bb), min(p.y for p in bb), min(p.z for p in bb)))
        hi = Vector((max(p.x for p in bb), max(p.y for p in bb), max(p.z for p in bb)))
        ground.location = (0.0, 0.0, lo.z - 0.0005)
        centre = (lo + hi) * 0.5
        # view direction chosen in Unity terms: across the long axis, from above-front
        size_u = Vector((hi.x - lo.x, hi.z - lo.z, hi.y - lo.y))   # (unity x, y, z) extents
        if size_u.z >= size_u.x * 1.4:
            d = _unity_dir(1.0, 1.05, -0.45)
        elif size_u.x >= size_u.z * 1.4:
            d = _unity_dir(0.45, 1.05, -1.0)
        else:
            d = _unity_dir(0.75, 1.15, -0.95)
        cam.location = centre + d * 2.0
        cam.rotation_euler = (-d).to_track_quat('-Z', 'Y').to_euler()
        bpy.context.view_layer.update()
        inv = cam.matrix_world.inverted()
        pts = [inv @ Vector((x, y, z)) for x in (lo.x, hi.x) for y in (lo.y, hi.y) for z in (lo.z, hi.z)]
        w = max(p.x for p in pts) - min(p.x for p in pts)
        h = max(p.y for p in pts) - min(p.y for p in pts)
        aspect = tw / th
        os_ = max(w, h * aspect) * 1.18
        cam_data.ortho_scale = os_
        cx = (max(p.x for p in pts) + min(p.x for p in pts)) * 0.5
        cy = (max(p.y for p in pts) + min(p.y for p in pts)) * 0.5
        cam_data.shift_x = cx / os_
        cam_data.shift_y = cy / os_ - 0.03
        txt_data.body = label
        txt_data.size = os_ * 0.05
        txt.location = (cx - os_ * 0.48, cy + os_ / aspect * 0.5 - os_ * 0.02 - os_ * 0.03, -0.01)
        txt.rotation_euler = (0.0, 0.0, 0.0)
        path = os.path.join(tmp_dir, "_tile_%02d.png" % idx)
        sc.render.filepath = path
        bpy.ops.render.render(write_still=True)
        paths.append(path)
        o.hide_render = True

    rows = int(math.ceil(len(paths) / float(cols)))
    W, H = cols * tw, rows * th
    sheet = np.ones((H, W, 4), dtype=np.float32)
    sheet[:, :, :3] = 0.15
    for idx, p in enumerate(paths):
        img = bpy.data.images.load(p)
        px = np.empty(tw * th * 4, dtype=np.float32)
        img.pixels.foreach_get(px)
        px = px.reshape(th, tw, 4)
        r, c = idx // cols, idx % cols
        y0 = H - (r + 1) * th            # blender images are bottom-up
        sheet[y0:y0 + th, c * tw:(c + 1) * tw, :] = px
        # thin separator lines
        sheet[y0:y0 + th, c * tw, :3] = 0.15
        sheet[y0, c * tw:(c + 1) * tw, :3] = 0.15
        bpy.data.images.remove(img)
        os.remove(p)
    out = bpy.data.images.new("ItemContactSheet", W, H, alpha=False)
    out.pixels.foreach_set(sheet.ravel())
    out.filepath_raw = out_png
    out.file_format = 'PNG'
    out.save()
    for o in objs:
        o.hide_render = False
    for ob in (cam, txt, ground):
        bpy.data.objects.remove(ob, do_unlink=True)
    return out_png
