"""Shared helpers for the SplintIt item generators (Blender 5.x, headless).

Modelling convention
--------------------
All geometry is authored directly in *Unity item-local coordinates* (metres,
x = right, y = up, z = forward), using the same numbers as the procedural C#
meshes in Assets/SplintItDemo/Scripts/Editor/HikingDemoSceneBuilder.Items*.cs.
``Item.finalize()`` converts the finished mesh into Blender space with
``UNITY_TO_BLENDER`` so that an FBX export with axis_forward='-Z', axis_up='Y',
bake_space_transform=True lands back on exactly the authored Unity numbers
(Unity's FBX importer negates X when converting to its left-handed space).

Materials
---------
Each item owns an ordered palette of (name, hex, smoothness) tuples copied
from the ItemLit(...) calls of the C# builder.  The Blender material is named
exactly like the ItemLit name argument ("Bark", "Metal", ...) and the mesh's
material slots follow the palette order, so FBX submesh i == C# material i.
Every palette entry must be used by at least one face (checked at finalize).
"""

import math
import os

import bmesh
import bpy
from mathutils import Matrix, Vector, Euler, noise

# Unity (x, y, z)  ->  Blender (-x, -z, y)   (determinant -1: faces get reversed)
UNITY_TO_BLENDER = Matrix(((-1.0, 0.0, 0.0, 0.0),
                           (0.0, 0.0, -1.0, 0.0),
                           (0.0, 1.0, 0.0, 0.0),
                           (0.0, 0.0, 0.0, 1.0)))


def blender_to_unity(v):
    return Vector((-v.x, v.z, -v.y))


# ----------------------------------------------------------------- colours

def hex_rgb(h):
    h = h.lstrip('#')
    return tuple(int(h[i:i + 2], 16) / 255.0 for i in (0, 2, 4))


def srgb_to_linear(c):
    return c / 12.92 if c <= 0.04045 else ((c + 0.055) / 1.055) ** 2.4


def get_material(name, hex_, smooth=0.2, emission=0.0):
    """Flat-colour material named exactly like the C# ItemLit/ItemGlow name."""
    m = bpy.data.materials.get(name)
    if m is None:
        m = bpy.data.materials.new(name)
    lin = [srgb_to_linear(c) for c in hex_rgb(hex_)]
    m.diffuse_color = (lin[0], lin[1], lin[2], 1.0)
    m.roughness = max(0.0, min(1.0, 1.0 - smooth))
    m.metallic = 0.0
    try:
        if m.node_tree is None:
            m.use_nodes = True
    except Exception:
        pass
    nt = getattr(m, "node_tree", None)
    if nt is not None:
        bsdf = next((n for n in nt.nodes if n.type == 'BSDF_PRINCIPLED'), None)
        if bsdf is not None:
            bsdf.inputs["Base Color"].default_value = (lin[0], lin[1], lin[2], 1.0)
            bsdf.inputs["Roughness"].default_value = m.roughness
            bsdf.inputs["Metallic"].default_value = 0.0
    return m


# ----------------------------------------------------------------- transforms

def xf(pos=(0.0, 0.0, 0.0), rot=(0.0, 0.0, 0.0), scale=(1.0, 1.0, 1.0)):
    """TRS matrix; rot in degrees, applied Z then X then Y (Unity's Euler order)."""
    r = Euler([math.radians(a) for a in rot], 'ZXY').to_matrix().to_4x4()
    s = Matrix.Diagonal((scale[0], scale[1], scale[2], 1.0))
    return Matrix.Translation(Vector(pos)) @ r @ s


def lerp(a, b, t):
    return a + (b - a) * t


def smoothstep(e0, e1, x):
    t = max(0.0, min(1.0, (x - e0) / (e1 - e0)))
    return t * t * (3.0 - 2.0 * t)


def n3(x, y, z):
    """Deterministic Perlin noise in [-1, 1]."""
    return noise.noise(Vector((x, y, z)), noise_basis='PERLIN_ORIGINAL')


# ----------------------------------------------------------------- part builders
# Every builder returns a fresh bmesh whose faces carry material indices.

def part_sweep(path, profile, mat=0, mat_fn=None, scales=None, side=None, cap=True,
               cap_mats=None, closed_path=False, twist=0.0, radius_fn=None):
    """Sweep a closed 2D profile [(u, v), ...] along a 3D path.

    u runs along the frame's side vector (``side`` projected onto the normal
    plane, or parallel-transported when None), v along tangent x side.
    scales: per path point float or (su, sv).  mat_fn(i, j) -> material for the
    quad between path points i..i+1 and profile points j..j+1.
    """
    bm = bmesh.new()
    pts = [Vector(p) for p in path]
    n = len(pts)
    tans = []
    for i in range(n):
        if closed_path:
            a, b = pts[(i - 1) % n], pts[(i + 1) % n]
        else:
            a, b = pts[max(i - 1, 0)], pts[min(i + 1, n - 1)]
        tans.append((b - a).normalized())
    sides = []
    if side is not None:
        sv = Vector(side)
        for t in tans:
            s = sv - t * t.dot(sv)
            if s.length < 1e-8:
                s = t.orthogonal()
            sides.append(s.normalized())
    else:
        t0 = tans[0]
        ref = Vector((0.0, 1.0, 0.0)) if abs(t0.y) < 0.9 else Vector((1.0, 0.0, 0.0))
        s = t0.cross(ref).normalized()
        sides.append(s)
        for i in range(1, n):
            q = tans[i - 1].rotation_difference(tans[i])
            s = q @ s
            s = (s - tans[i] * tans[i].dot(s)).normalized()
            sides.append(s)
    m = len(profile)
    rings = []
    for i in range(n):
        t, s = tans[i], sides[i]
        w = t.cross(s)
        sc = scales[i] if scales is not None else 1.0
        if not isinstance(sc, (tuple, list)):
            sc = (sc, sc)
        ca, sa = math.cos(twist * i), math.sin(twist * i)
        ring = []
        for j, (u, v) in enumerate(profile):
            u2, v2 = u * ca - v * sa, u * sa + v * ca
            k = radius_fn(i, j) if radius_fn else 1.0
            ring.append(bm.verts.new(pts[i] + s * (u2 * sc[0] * k) + w * (v2 * sc[1] * k)))
        rings.append(ring)
    segs = n if closed_path else n - 1
    for i in range(segs):
        i1 = (i + 1) % n
        for j in range(m):
            j1 = (j + 1) % m
            f = bm.faces.new((rings[i][j], rings[i][j1], rings[i1][j1], rings[i1][j]))
            f.material_index = mat_fn(i, j) if mat_fn else mat
    if cap and not closed_path:
        c0, c1 = cap_mats if cap_mats is not None else (mat, mat)
        f = bm.faces.new(list(reversed(rings[0])))
        f.material_index = c0
        f = bm.faces.new(rings[-1])
        f.material_index = c1
    bmesh.ops.remove_doubles(bm, verts=bm.verts, dist=1e-7)
    return bm


def part_lathe(profile, seg, mat=0, mat_fn=None, angle0=0.0):
    """Revolve [(r, y), ...] around +Y.  r == 0 collapses to a pole."""
    bm = bmesh.new()
    rings = []
    for (r, y) in profile:
        if r < 1e-9:
            rings.append([bm.verts.new((0.0, y, 0.0))])
        else:
            rings.append([bm.verts.new((math.cos(angle0 + k * 2 * math.pi / seg) * r, y,
                                        math.sin(angle0 + k * 2 * math.pi / seg) * r)) for k in range(seg)])
    for j in range(len(rings) - 1):
        A, B = rings[j], rings[j + 1]
        if len(A) == 1 and len(B) == 1:
            continue
        for k in range(seg):
            k1 = (k + 1) % seg
            mi = mat_fn(k, j) if mat_fn else mat
            if len(A) == 1:
                f = bm.faces.new((A[0], B[k1], B[k]))
            elif len(B) == 1:
                f = bm.faces.new((A[k], A[k1], B[0]))
            else:
                f = bm.faces.new((A[k], A[k1], B[k1], B[k]))
            f.material_index = mi
    return bm


def part_box(size, bevel=0.0, segs=1, mat=0):
    bm = bmesh.new()
    bmesh.ops.create_cube(bm, size=1.0)
    bmesh.ops.scale(bm, vec=Vector(size), verts=bm.verts)
    if bevel > 0.0:
        bmesh.ops.bevel(bm, geom=list(bm.edges) + list(bm.verts), offset=bevel, offset_type='OFFSET',
                        segments=segs, profile=0.5, affect='EDGES', clamp_overlap=True)
    for f in bm.faces:
        f.material_index = mat
    return bm


def _axis_stations(h, r, segs, div):
    inner = h - r
    vals = set()
    for k in range(segs // 2 + 1):
        th = (math.pi / 2.0) * k / segs
        vals.add(round(inner + r * math.tan(th), 9))
        vals.add(round(-(inner + r * math.tan(th)), 9))
    for k in range(div + 1):
        vals.add(round(-inner + 2 * inner * k / div, 9))
    vals.add(round(h, 9))
    vals.add(round(-h, 9))
    return sorted(vals)


def part_rounded_box(size, radius, segs=2, div=(1, 1, 1), mat=0, deform=None):
    """Box with true rounded edges/corners plus interior subdivisions.

    segs: arc segments per 90 deg (even).  div: interior grid cells per axis.
    deform(co: Vector) -> Vector is applied after rounding (cloth bulges etc).
    """
    hs = [s * 0.5 for s in size]
    radius = min(radius, min(hs) * 0.999)
    st = [_axis_stations(hs[a], radius, segs, div[a]) for a in range(3)]
    inner = [hs[a] - radius for a in range(3)]
    bm = bmesh.new()
    vmap = {}

    def V(i, j, k):
        key = (i, j, k)
        if key not in vmap:
            p = Vector((st[0][i], st[1][j], st[2][k]))
            c = Vector((max(-inner[0], min(inner[0], p.x)),
                        max(-inner[1], min(inner[1], p.y)),
                        max(-inner[2], min(inner[2], p.z))))
            d = p - c
            if d.length > 1e-12:
                p = c + d.normalized() * radius
            if deform:
                p = deform(p)
            vmap[key] = bm.verts.new(p)
        return vmap[key]

    nx, ny, nz = len(st[0]) - 1, len(st[1]) - 1, len(st[2]) - 1
    for i in (0, nx):
        for j in range(ny):
            for k in range(nz):
                bm.faces.new((V(i, j, k), V(i, j + 1, k), V(i, j + 1, k + 1), V(i, j, k + 1)))
    for j in (0, ny):
        for i in range(nx):
            for k in range(nz):
                bm.faces.new((V(i, j, k), V(i + 1, j, k), V(i + 1, j, k + 1), V(i, j, k + 1)))
    for k in (0, nz):
        for i in range(nx):
            for j in range(ny):
                bm.faces.new((V(i, j, k), V(i + 1, j, k), V(i + 1, j + 1, k), V(i, j + 1, k)))
    for f in bm.faces:
        f.material_index = mat
    bmesh.ops.remove_doubles(bm, verts=bm.verts, dist=1e-7)
    return bm


def part_slab(points_xz, y0, thick, mat=0):
    """Flat extruded polygon lying in the XZ plane (bottom at y0)."""
    bm = bmesh.new()
    bot = [bm.verts.new((x, y0, z)) for (x, z) in points_xz]
    top = [bm.verts.new((x, y0 + thick, z)) for (x, z) in points_xz]
    bm.faces.new(bot)
    bm.faces.new(list(reversed(top)))
    n = len(points_xz)
    for i in range(n):
        i1 = (i + 1) % n
        bm.faces.new((bot[i], bot[i1], top[i1], top[i]))
    for f in bm.faces:
        f.material_index = mat
    return bm


def circle_pts(r, n, cx=0.0, cz=0.0, rz=None, a0=0.0):
    rz = r if rz is None else rz
    return [(cx + math.cos(a0 + k * 2 * math.pi / n) * r, cz + math.sin(a0 + k * 2 * math.pi / n) * rz) for k in range(n)]


def profile_ellipse(ru, rv, n, a0=0.0):
    return [(math.cos(a0 + k * 2 * math.pi / n) * ru, math.sin(a0 + k * 2 * math.pi / n) * rv) for k in range(n)]


def profile_rrect(us, half_w, half_t, c, top_v=None):
    """Chamfered rectangle (u = width, v = thickness), CCW.

    us: interior u stations of the top/bottom rows, ascending, spanning
    [-(half_w - c), half_w - c].  top_v(k, u) optionally offsets the top row.
    """
    pts = []
    for k, u in enumerate(us):
        pts.append((u, half_t + (top_v(k, u) if top_v else 0.0)))
    pts.append((half_w, half_t - c))
    pts.append((half_w, -half_t + c))
    for u in reversed(us):
        pts.append((u, -half_t))
    pts.append((-half_w, -half_t + c))
    pts.append((-half_w, half_t - c))
    # make it CCW in (u, v): top row runs +u -> must be reversed for CCW
    return list(reversed(pts))


def assign_by_face(bm, fn):
    """fn(center: Vector, normal: Vector, old_index) -> material index."""
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces)
    for f in bm.faces:
        f.material_index = fn(f.calc_center_median(), f.normal, f.material_index)


# ----------------------------------------------------------------- item

class Item:
    """Collects parts for one item, then finalizes into a Blender mesh object."""

    def __init__(self, name, palette, shading='weighted', sharp_angle=40.0):
        self.name = name
        self.palette = palette            # [(material name, hex, smoothness[, emission]), ...]
        self.idx = {p[0]: i for i, p in enumerate(palette)}
        self.shading = shading            # 'weighted' | 'flat' | 'smooth'
        self.sharp_angle = sharp_angle
        self.bm = bmesh.new()
        self.obj = None

    def m(self, name):
        return self.idx[name]

    def add(self, part, matrix=None, flat=None, sharp=None, recalc=True):
        if matrix is not None:
            bmesh.ops.transform(part, matrix=matrix, verts=part.verts)
        if recalc:
            bmesh.ops.recalc_face_normals(part, faces=part.faces)
        flat = (self.shading == 'flat') if flat is None else flat
        ang = math.radians(self.sharp_angle if sharp is None else sharp)
        for f in part.faces:
            f.smooth = not flat
        part.edges.ensure_lookup_table()
        for e in part.edges:
            if len(e.link_faces) == 2:
                try:
                    if e.calc_face_angle(0.0) > ang:
                        e.smooth = False
                except ValueError:
                    pass
            elif len(e.link_faces) != 2:
                e.smooth = False
        self._merge(part)
        part.free()

    def _merge(self, src):
        dst = self.bm
        vmap = {v: dst.verts.new(v.co) for v in src.verts}
        for f in src.faces:
            try:
                nf = dst.faces.new([vmap[v] for v in f.verts])
            except ValueError:
                continue
            nf.material_index = f.material_index
            nf.smooth = f.smooth
        for e in src.edges:
            if not e.smooth:
                de = dst.edges.get((vmap[e.verts[0]], vmap[e.verts[1]]))
                if de is not None:
                    de.smooth = False

    def finalize(self, collection=None):
        bm = self.bm
        bmesh.ops.transform(bm, matrix=UNITY_TO_BLENDER, verts=bm.verts)
        bmesh.ops.reverse_faces(bm, faces=bm.faces)
        used = sorted({f.material_index for f in bm.faces})
        unused = [p[0] for i, p in enumerate(self.palette) if i not in used]
        if unused:
            raise RuntimeError("%s: palette materials unused (slot order would shift): %s" % (self.name, unused))
        me = bpy.data.meshes.new(self.name)
        bm.to_mesh(me)
        bm.free()
        self.bm = None
        for p in self.palette:
            me.materials.append(get_material(p[0], p[1], p[2] if len(p) > 2 else 0.2))
        obj = bpy.data.objects.new(self.name, me)
        (collection or bpy.context.scene.collection).objects.link(obj)
        tri = obj.modifiers.new("Triangulate", 'TRIANGULATE')
        tri.quad_method = 'BEAUTY'
        tri.ngon_method = 'BEAUTY'
        tri.keep_custom_normals = True
        if self.shading == 'weighted':
            wn = obj.modifiers.new("WeightedNormal", 'WEIGHTED_NORMAL')
            wn.mode = 'FACE_AREA'
            wn.weight = 50
            wn.keep_sharp = True
        self.obj = obj
        return obj

    # ---- stats (in Unity space) ----
    def stats(self):
        dg = bpy.context.evaluated_depsgraph_get()
        ev = self.obj.evaluated_get(dg)
        me = ev.to_mesh()
        me.calc_loop_triangles()
        tris = len(me.loop_triangles)
        pts = [blender_to_unity(v.co) for v in me.vertices]
        ev.to_mesh_clear()
        lo = Vector((min(p.x for p in pts), min(p.y for p in pts), min(p.z for p in pts)))
        hi = Vector((max(p.x for p in pts), max(p.y for p in pts), max(p.z for p in pts)))
        return tris, lo, hi


def export_fbx(obj, path):
    os.makedirs(os.path.dirname(path), exist_ok=True)
    for o in bpy.context.scene.objects:
        o.select_set(False)
    hidden = obj.hide_get()
    obj.hide_set(False)
    obj.select_set(True)
    bpy.context.view_layer.objects.active = obj
    bpy.ops.export_scene.fbx(
        filepath=path,
        check_existing=False,
        use_selection=True,
        object_types={'MESH'},
        global_scale=1.0,
        apply_unit_scale=True,
        apply_scale_options='FBX_SCALE_UNITS',
        axis_forward='-Z',
        axis_up='Y',
        use_space_transform=True,
        bake_space_transform=True,
        use_mesh_modifiers=True,
        use_mesh_modifiers_render=True,
        mesh_smooth_type='FACE',
        use_triangles=True,
        use_tspace=False,
        use_custom_props=False,
        add_leaf_bones=False,
        bake_anim=False,
        path_mode='AUTO',
        embed_textures=False,
        use_metadata=False,
    )
    obj.select_set(False)
    obj.hide_set(hidden)
