"""Procedural park trees (layered deciduous canopies) + bike rack + park sign, UV-mapped into the shared
park gradient atlas (T_ParkAtlas, 8x4 cells) so they batch with the Tiny Treats props.

blender --background --factory-startup --python park_trees_props.py -- <out_dir>

Trees come in two LODs: _LOD0 (near, 600-1100 tris) and _LOD1 (far belt / distance, 150-300 tris).
Custom atlas cells painted by park_atlas.py: (3,3) warm canopy, (4,3) deep canopy, (5,3) bark,
(7,3) concrete. Existing Tiny Treats cells reused: (0,1) lime->green, (3,2) blossom pink,
(6,2) pale green->olive, (3,0) white (birch bark), (2,0) light metal, (1,1) park green, (6,0) wood.
"""

import math
import os
import random
import sys

import bmesh
import bpy
from mathutils import Matrix, Vector, noise

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import park_common as pc  # noqa: E402

OUT = sys.argv[sys.argv.index("--") + 1:][0]
MODELS = os.path.join(OUT, "Models")

CANOPY_WARM, CANOPY_DEEP, BARK, CONCRETE = (3, 3), (4, 3), (5, 3), (7, 3)
LIME, BLOSSOM, OLIVE, WHITE, METAL, GREEN, WOOD = (0, 1), (3, 2), (6, 2), (3, 0), (2, 0), (1, 1), (6, 0)


# ------------------------------------------------------------------ geometry helpers (bmesh, Z-up)

def add_blob(bm, uvl, centre, radii, lod, seed, cell, canopy_z, flat=0.45, wobble=0.12):
    """Lumpy ellipsoid with a flattened underside; UV gradient by canopy height + local height."""
    if lod == 0:
        geom = bmesh.ops.create_uvsphere(bm, u_segments=11, v_segments=7, radius=1.0)
    else:
        geom = bmesh.ops.create_icosphere(bm, subdivisions=2, radius=1.0)
    verts = geom["verts"]
    rnd = random.Random(seed)
    off = Vector((rnd.random() * 50, rnd.random() * 50, rnd.random() * 50))
    ujit = rnd.uniform(-0.25, 0.25)
    for v in verts:
        d = v.co.normalized()
        n = noise.noise(d * 1.7 + off)
        r = 1.0 + wobble * n
        p = Vector((d.x * radii[0] * r, d.y * radii[1] * r, d.z * radii[2] * r))
        p.z = max(p.z, -radii[2] * flat)        # flat underside -> layered "cloud" tiers
        v.co = p + Vector(centre)
    faces = {f for v in verts for f in v.link_faces}
    z0, z1 = canopy_z
    for f in faces:
        f.smooth = True
        for loop in f.loops:
            z = loop.vert.co.z
            tg = (z - z0) / max(1e-3, z1 - z0)
            tl = (z - (centre[2] - radii[2] * flat)) / max(1e-3, radii[2] * (1 + flat))
            loop[uvl].uv = pc.cell_uv(cell[0], cell[1], 0.5 * tg + 0.5 * tl, ujit)
    return verts


def add_tube(bm, uvl, a, b, r0, r1, sides, cell, cap=True):
    a, b = Vector(a), Vector(b)
    d = (b - a)
    q = d.normalized().to_track_quat('Z', 'Y').to_matrix().to_4x4()
    ring0, ring1 = [], []
    for i in range(sides):
        ang = i * 2 * math.pi / sides
        c = Vector((math.cos(ang), math.sin(ang), 0))
        ring0.append(bm.verts.new(a + (q @ (c * r0))))
        ring1.append(bm.verts.new(b + (q @ (c * r1))))
    faces = []
    for i in range(sides):
        j = (i + 1) % sides
        faces.append(bm.faces.new((ring0[i], ring0[j], ring1[j], ring1[i])))
    if cap:
        faces.append(bm.faces.new(list(reversed(ring0))))
        faces.append(bm.faces.new(ring1))
    zmin, zmax = min(a.z, b.z), max(a.z, b.z) + 1e-3
    for f in faces:
        f.smooth = True
        for loop in f.loops:
            loop[uvl].uv = pc.cell_uv(cell[0], cell[1], 0.2 + 0.6 * (loop.vert.co.z - zmin) / (zmax - zmin))
    return faces


def add_box(bm, uvl, centre, size, cell, t=0.5, rot_z=0.0):
    geom = bmesh.ops.create_cube(bm, size=1.0)
    m = Matrix.Translation(Vector(centre)) @ Matrix.Rotation(rot_z, 4, 'Z') @ Matrix.Diagonal((size[0], size[1], size[2], 1))
    bmesh.ops.transform(bm, matrix=m, verts=geom["verts"])
    for f in {f for v in geom["verts"] for f in v.link_faces}:
        f.smooth = False
        for loop in f.loops:
            tt = t + 0.25 * (loop.vert.co.z - centre[2]) / max(1e-3, size[2])
            loop[uvl].uv = pc.cell_uv(cell[0], cell[1], tt)


def finish(bm, name):
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces)
    ob = pc.new_mesh_object(name, bm)
    pc.single_material(ob, "ParkAtlas")
    return ob


def export(ob, centre=True):
    tris = pc.tri_count(ob)
    if centre:
        size = pc.pivot_bottom_centre(ob)
    else:   # trees keep the trunk base at the origin
        vs = [v.co for v in ob.data.vertices]
        size = Vector((max(v.x for v in vs) - min(v.x for v in vs), max(v.y for v in vs) - min(v.y for v in vs), max(v.z for v in vs) - min(v.z for v in vs)))
    print("STAT %-22s tris=%5d size=(%.2f, %.2f, %.2f)" % (ob.name, tris, size.x, size.y, size.z))
    pc.export_fbx(ob, os.path.join(MODELS, ob.name + ".fbx"))


# ------------------------------------------------------------------ trees

TREES = {
    # name: trunk height, trunk radius, canopy blobs [(x,y,z, rx,ry,rz)], canopy cell, bark cell
    "PK_TreeOak": (2.3, 0.2, [(0, 0, 4.2, 2.6, 2.4, 1.7), (1.6, 0.6, 3.6, 1.6, 1.5, 1.2), (-1.5, -0.4, 3.7, 1.7, 1.6, 1.2),
                              (0.4, -1.4, 3.5, 1.5, 1.4, 1.1), (-0.3, 1.3, 5.3, 1.7, 1.6, 1.2), (0.5, -0.2, 6.0, 1.3, 1.3, 1.0)], CANOPY_WARM, BARK),
    "PK_TreeLinden": (2.6, 0.17, [(0, 0, 4.0, 1.9, 1.9, 1.5), (0.2, 0.1, 5.5, 1.7, 1.6, 1.4), (-0.1, -0.2, 6.9, 1.3, 1.3, 1.1),
                                  (0.9, -0.5, 4.6, 1.2, 1.1, 1.0), (-0.9, 0.6, 5.0, 1.2, 1.2, 1.0), (0, 0, 7.9, 0.8, 0.8, 0.7)], CANOPY_DEEP, BARK),
    "PK_TreePlane": (3.0, 0.24, [(0, 0, 5.4, 3.2, 3.0, 1.8), (2.1, 0.8, 4.6, 1.9, 1.8, 1.3), (-2.0, -0.6, 4.7, 2.0, 1.8, 1.3),
                                 (0.6, -2.0, 4.5, 1.8, 1.7, 1.2), (-0.6, 2.0, 4.8, 1.8, 1.7, 1.2), (0.2, 0.3, 7.0, 2.2, 2.0, 1.4),
                                 (-0.8, -0.6, 8.1, 1.3, 1.3, 1.0)], LIME, BARK),
    "PK_TreeBirch": (3.0, 0.11, [(0, 0, 4.6, 1.3, 1.2, 1.5), (0.5, 0.3, 5.9, 1.0, 1.0, 1.2), (-0.4, -0.3, 3.9, 1.0, 0.9, 0.9),
                                 (0.1, -0.1, 7.0, 0.7, 0.7, 0.8)], OLIVE, WHITE),
    "PK_TreeBlossom": (1.6, 0.15, [(0, 0, 2.9, 1.9, 1.8, 1.1), (1.1, 0.4, 2.6, 1.1, 1.0, 0.8), (-1.0, -0.3, 2.7, 1.2, 1.1, 0.8),
                                   (0.2, -0.2, 3.7, 1.2, 1.2, 0.8)], BLOSSOM, BARK),
}


def build_tree(name, spec, lod, seed):
    th, tr, blobs, cell, bark = spec
    bm = bmesh.new()
    uvl = bm.loops.layers.uv.new("UVMap")
    rnd = random.Random(seed)
    z0 = min(b[2] - b[5] * 0.45 for b in blobs)
    z1 = max(b[2] + b[5] for b in blobs)
    sides = 7 if lod == 0 else 5
    top = Vector((0.0, 0.0, th + 0.5 * (blobs[0][2] - th)))
    add_tube(bm, uvl, (0, 0, -0.05), top, tr, tr * 0.6, sides, bark)
    if lod == 0:
        add_tube(bm, uvl, (0, 0, -0.05), (0, 0, 0.25), tr * 1.45, tr, sides, bark, cap=False)   # root flare
        for b in blobs[1:4]:
            a = Vector((0, 0, th * 0.85))
            e = Vector((b[0] * 0.7, b[1] * 0.7, b[2] - b[5] * 0.2))
            add_tube(bm, uvl, a, e, tr * 0.45, tr * 0.22, 5, bark)
        use = blobs
    else:
        # far LOD: the three largest blobs, slightly inflated to keep the silhouette
        use = sorted(blobs, key=lambda b: -(b[3] * b[4] * b[5]))[:3]
        use = [(b[0], b[1], b[2], b[3] * 1.15, b[4] * 1.15, b[5] * 1.12) for b in use]
    for i, b in enumerate(use):
        add_blob(bm, uvl, b[:3], b[3:], lod, seed * 31 + i, cell, (z0, z1))
    return finish(bm, "%s_LOD%d" % (name, lod))


# ------------------------------------------------------------------ props

def build_bike_rack():
    bm = bmesh.new()
    uvl = bm.loops.layers.uv.new("UVMap")
    hoops, spacing, w, h, r = 5, 0.75, 0.62, 0.82, 0.03
    for i in range(hoops):
        x = (i - (hoops - 1) / 2) * spacing
        pts = []
        for k in range(9):
            a = math.pi * k / 8
            pts.append(Vector((x, -math.cos(a) * w / 2, h - w / 2 + math.sin(a) * w / 2)))
        pts = [Vector((x, -w / 2, 0.0))] + pts + [Vector((x, w / 2, 0.0))]
        for k in range(len(pts) - 1):
            add_tube(bm, uvl, pts[k], pts[k + 1], r, r, 6, METAL, cap=False)
    for s in (-1, 1):
        add_box(bm, uvl, (0, s * w / 2, 0.02), (hoops * spacing, 0.08, 0.04), METAL, 0.3)
    return finish(bm, "PK_BikeRack")


def build_sign():
    bm = bmesh.new()
    uvl = bm.loops.layers.uv.new("UVMap")
    for s in (-1, 1):
        add_box(bm, uvl, (s * 0.85, 0, 0.75), (0.12, 0.12, 1.5), WOOD, 0.5)
        add_box(bm, uvl, (s * 0.85, 0, 1.52), (0.16, 0.16, 0.05), WOOD, 0.8)
    add_box(bm, uvl, (0, 0, 1.05), (1.62, 0.07, 0.82), WOOD, 0.4)              # frame
    add_box(bm, uvl, (0, -0.04, 1.05), (1.46, 0.02, 0.68), GREEN, 0.75)       # panel (text added in Unity)
    add_box(bm, uvl, (0, 0, 1.53), (1.9, 0.28, 0.05), WOOD, 0.9)               # little roof
    return finish(bm, "PK_Sign")


def build_kerb_bed():
    """Round raised flower bed ring (concrete kerb) 2.4 m diameter."""
    bm = bmesh.new()
    uvl = bm.loops.layers.uv.new("UVMap")
    seg = 20
    for i in range(seg):
        a0, a1 = i * 2 * math.pi / seg, (i + 1) * 2 * math.pi / seg
        am = (a0 + a1) * 0.5
        L = 2 * 1.2 * math.sin(math.pi / seg) + 0.02
        add_box(bm, uvl, (math.cos(am) * 1.2, math.sin(am) * 1.2, 0.09), (0.16, L, 0.18), CONCRETE, 0.6, am)
    return finish(bm, "PK_BedRing")


def main():
    for i, (name, spec) in enumerate(TREES.items()):
        for lod in (0, 1):
            pc.reset()
            export(build_tree(name, spec, lod, 11 + i), centre=False)
    for fn in (build_bike_rack, build_sign, build_kerb_bed):
        pc.reset()
        export(fn())


main()
