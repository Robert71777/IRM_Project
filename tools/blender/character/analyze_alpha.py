"""Diagnostic: measure the Mixamo Alpha body around each bone (radii / extents) so the
new hiker body can be proportioned to the same rig.

Usage: blender --background --factory-startup --python analyze_alpha.py -- <Character.fbx>
"""
import bpy, sys
import numpy as np

argv = sys.argv[sys.argv.index("--") + 1:]
bpy.ops.wm.read_factory_settings(use_empty=True)
bpy.ops.import_scene.fbx(filepath=argv[0], automatic_bone_orientation=False)
arm = next(o for o in bpy.data.objects if o.type == 'ARMATURE')
me_o = bpy.data.objects["Alpha_Surface"]
dg = bpy.context.evaluated_depsgraph_get()
ev = me_o.evaluated_get(dg)
m = ev.to_mesh()
mw = me_o.matrix_world
co = np.array([tuple(mw @ v.co) for v in m.vertices])
print("bbox", co.min(0).round(3), co.max(0).round(3))
# dominant bone per vertex
names = [g.name for g in me_o.vertex_groups]
dom = np.full(len(co), -1)
best = np.zeros(len(co))
for v in me_o.data.vertices:
    for g in v.groups:
        if g.weight > best[v.index]:
            best[v.index] = g.weight
            dom[v.index] = g.group
aw = arm.matrix_world
for gi, n in enumerate(names):
    sel = co[dom == gi]
    if len(sel) == 0 or n not in arm.data.bones:
        continue
    b = arm.data.bones[n]
    h = np.array(aw @ b.head_local); t = np.array(aw @ b.tail_local)
    ax = t - h; L = np.linalg.norm(ax); ax /= max(L, 1e-9)
    rel = sel - h
    s = rel @ ax
    perp = rel - np.outer(s, ax)
    r = np.linalg.norm(perp, axis=1)
    # radius in bins along the bone
    bins = np.linspace(s.min(), s.max(), 6)
    prof = []
    for i in range(5):
        mm = (s >= bins[i]) & (s <= bins[i + 1])
        if mm.any():
            prof.append(f"{(bins[i]+bins[i+1])/2:.3f}:{np.median(r[mm]):.3f}/{r[mm].max():.3f}")
    print(f"{n:28s} n={len(sel):5d} L={L:.3f} s=[{s.min():.3f},{s.max():.3f}] " + " ".join(prof))
# head: front-most y and profile by height
for z in np.arange(1.50, 1.82, 0.02):
    mm = (np.abs(co[:, 2] - z) < 0.01) & (np.abs(co[:, 0]) < 0.15)
    if mm.any():
        c = co[mm]
        print(f"head z={z:.2f}  x[{c[:,0].min():.3f},{c[:,0].max():.3f}] y[{c[:,1].min():.3f},{c[:,1].max():.3f}]")
for z in np.arange(0.0, 1.50, 0.05):
    mm = (np.abs(co[:, 2] - z) < 0.01) & (np.abs(co[:, 0]) < 0.3)
    if mm.any():
        c = co[mm]
        print(f"body z={z:.2f}  x[{c[:,0].min():.3f},{c[:,0].max():.3f}] y[{c[:,1].min():.3f},{c[:,1].max():.3f}]")
print("ANALYZE_DONE")
