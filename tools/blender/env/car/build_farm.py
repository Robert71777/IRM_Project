"""Process the downloaded farm models (Poly Pizza glTF) for the car-breakdown backdrop:
scale to metres, pivot at base centre, decimate under 2k tris, remap flat materials onto the car palette
and textured ones onto the decal atlas (T_CarDecals farmhouse / tractor rects), export SM_CarFarm.fbx.
blender -b --factory-startup --python build_farm.py -- <out.fbx> <barn.glb> <silo.glb> <farmhouse.glb> <tractor.glb>"""
import bpy, bmesh, sys, os, math
from mathutils import Vector, Matrix

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import car_lib as L

MAT_MAP = {"DarkRed": "barn_red_dark", "LightRed": "barn_red", "White": "barn_white", "RoofBlack": "roof_dark",
           "Brown": "silo_brown", "Grey": "silo_grey"}


def load(path, name, scale, max_tris, decal=None):
    before = set(bpy.data.objects)
    bpy.ops.import_scene.gltf(filepath=path)
    objs = [o for o in bpy.data.objects if o not in before and o.type == 'MESH']
    for o in [o for o in bpy.data.objects if o not in before and o.type != 'MESH']:
        bpy.data.objects.remove(o, do_unlink=True)
    for o in objs:   # bake world transforms (glTF parents / scales) into the mesh
        o.data = o.data.copy()
        o.data.transform(o.matrix_world)
        o.parent = None
        o.matrix_world = Matrix.Identity(4)
    ob = L.join(objs, name) if len(objs) > 1 else objs[0]
    ob.name = ob.data.name = name
    me = ob.data
    me.transform(Matrix.Scale(scale, 4))
    lo = Vector((min(v.co.x for v in me.vertices), min(v.co.y for v in me.vertices), min(v.co.z for v in me.vertices)))
    hi = Vector((max(v.co.x for v in me.vertices), max(v.co.y for v in me.vertices), max(v.co.z for v in me.vertices)))
    me.transform(Matrix.Translation(Vector((-(lo.x + hi.x) / 2, -(lo.y + hi.y) / 2, -lo.z))))
    me.update()
    n = L.tris(ob)
    if n > max_tris:
        m = ob.modifiers.new("dec", 'DECIMATE')
        m.ratio = max_tris / n * 0.97
        L.apply_mod(ob, m)
    me = ob.data
    if decal:
        uv = me.uv_layers.active
        for d in uv.data:
            s, t = d.uv
            d.uv = L.decal_uv(decal, min(max(s, 0.0), 1.0), min(max(t, 0.0), 1.0))
        ob["target"] = "decal"
    else:
        names = [m.name.split(".")[0] if m else "" for m in me.materials]
        uv = L._uv_layer(me)
        for poly in me.polygons:
            cls = MAT_MAP.get(names[poly.material_index] if poly.material_index < len(names) else "", "barn_white")
            u = L.flat_uv(cls)
            for li in poly.loop_indices:
                uv.data[li].uv = u
        ob["target"] = "palette"
        # keep only the first UV layer
        while len(me.uv_layers) > 1:
            me.uv_layers.remove(me.uv_layers[-1])
    me.materials.clear()
    print("FARM", name, L.tris(ob), "size", [round(hi[i] - lo[i], 2) for i in range(3)])
    return ob


def main():
    a = sys.argv[sys.argv.index("--") + 1:]
    out, barn, silo, house, tractor = a
    L.reset()
    objs = [load(barn, "Barn", 1.45, 2000), load(silo, "Silo", 1.35, 2000),
            load(house, "FarmHouse", 0.52, 2000, "farmhouse"), load(tractor, "Tractor", 0.28, 1600, "tractor")]
    for o in objs:
        L.shade(o, None if o.name in ("Barn", "Silo") else 35)
    L.export_fbx(objs, out)


if __name__ == "__main__":
    main()
