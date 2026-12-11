using System.Collections.Generic;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace SplintIt.EditorTools
{
    /// <summary>
    /// Asset helpers for the car-breakdown environment art in Art/Env/Car (built by tools/blender/env/car/*.py):
    /// importer setup for the FBX models and atlases, the shared palette / decal / road materials, palette-UV
    /// procedural meshes, and a chunked scatter that combines props per 32 m cell with LODGroups.
    /// Everything is prefixed CarArt to stay clear of the other scenario partials.
    /// </summary>
    public static partial class HikingDemoSceneBuilder
    {
        const string CarArtDir = Root + "/Art/Env/Car";
        const string CarArtModelCar = CarArtDir + "/Models/SM_CarHatchback.fbx";
        const string CarArtModelProps = CarArtDir + "/Models/SM_CarProps.fbx";
        const string CarArtModelFarm = CarArtDir + "/Models/SM_CarFarm.fbx";
        const float CarArtLodFov = 90f;   // vertical FOV used to convert LOD distances to screen heights (Quest ~ 90-100 deg)
        const float CarArtLodBias = 0.7f; // QualitySettings lodBias of the Android default level (Medium): distances shrink by this

        static Dictionary<string, int> carArtFlat, carArtGrad;
        static readonly Dictionary<string, Dictionary<string, Mesh>> carArtModels = new Dictionary<string, Dictionary<string, Mesh>>();

        // ------------------------------------------------------------------ palette

        static void CarArtLoadPalette()
        {
            if (carArtFlat != null) return;
            carArtFlat = new Dictionary<string, int>();
            carArtGrad = new Dictionary<string, int>();
            var ta = AssetDatabase.LoadAssetAtPath<TextAsset>(CarArtDir + "/Data/car_palette.json");
            if (ta == null) { Debug.LogWarning("[SplintIt] car_palette.json missing in " + CarArtDir + "/Data"); return; }
            string txt = ta.text;
            int g = txt.IndexOf("\"grad\"");
            string flat = g > 0 ? txt.Substring(0, g) : txt, grad = g > 0 ? txt.Substring(g) : "";
            var re = new Regex("\\[\\s*\"([A-Za-z0-9_]+)\"\\s*,\\s*\"#");
            int i = 0;
            foreach (Match m in re.Matches(flat)) carArtFlat[m.Groups[1].Value] = i++;
            i = 0;
            foreach (Match m in re.Matches(grad)) carArtGrad[m.Groups[1].Value] = i++;
        }

        static Vector2 CarArtFlatUV(string cell)
        {
            CarArtLoadPalette();
            int i;
            if (!carArtFlat.TryGetValue(cell, out i)) { Debug.LogWarning("[SplintIt] unknown palette cell " + cell); i = 0; }
            return new Vector2(((i % 16) * 16 + 8) / 256f, 1f - ((i / 16) * 16 + 8) / 256f);
        }

        static Vector2 CarArtGradUV(string strip, float t)
        {
            CarArtLoadPalette();
            int j;
            if (!carArtGrad.TryGetValue(strip, out j)) { Debug.LogWarning("[SplintIt] unknown palette gradient " + strip); j = 0; }
            float py = 255.5f - Mathf.Clamp01(t) * 63f;
            return new Vector2((j * 16 + 8) / 256f, 1f - py / 256f);
        }

        // ------------------------------------------------------------------ textures / materials

        static Texture2D CarArtTexture(string file, bool srgb, bool mips, bool normal, TextureWrapMode wrap, int maxSize, FilterMode filter)
        {
            string path = CarArtDir + "/Textures/" + file;
            var imp = AssetImporter.GetAtPath(path) as TextureImporter;
            if (imp == null) { Debug.LogWarning("[SplintIt] missing texture " + path); return null; }
            bool dirty = false;
            var type = normal ? TextureImporterType.NormalMap : TextureImporterType.Default;
            if (imp.textureType != type) { imp.textureType = type; dirty = true; }
            if (!normal && imp.sRGBTexture != srgb) { imp.sRGBTexture = srgb; dirty = true; }
            if (imp.mipmapEnabled != mips) { imp.mipmapEnabled = mips; dirty = true; }
            if (imp.wrapMode != wrap) { imp.wrapMode = wrap; dirty = true; }
            if (imp.filterMode != filter) { imp.filterMode = filter; dirty = true; }
            if (imp.maxTextureSize != maxSize) { imp.maxTextureSize = maxSize; dirty = true; }
            if (imp.anisoLevel != (mips ? 4 : 1)) { imp.anisoLevel = mips ? 4 : 1; dirty = true; }
            var comp = maxSize <= 256 ? TextureImporterCompression.Uncompressed : TextureImporterCompression.Compressed;
            if (imp.textureCompression != comp) { imp.textureCompression = comp; dirty = true; }
            if (imp.alphaSource != (file.Contains("MS") ? TextureImporterAlphaSource.FromInput : TextureImporterAlphaSource.None))
            { imp.alphaSource = file.Contains("MS") ? TextureImporterAlphaSource.FromInput : TextureImporterAlphaSource.None; dirty = true; }
            if (dirty) imp.SaveAndReimport();
            return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
        }

        static void CarArtSetBase(Material m, Texture2D tex, Vector2 tiling)
        {
            foreach (var prop in new[] { "_BaseMap", "_MainTex" })
                if (m.HasProperty(prop)) { m.SetTexture(prop, tex); m.SetTextureScale(prop, tiling); m.SetTextureOffset(prop, Vector2.zero); }
        }

        /// <summary>The shared flat-colour palette material (T_CarPalette + metallic/smoothness map).</summary>
        static Material CarArtPaletteMat()
        {
            var m = LE("CarPalette", "#FFFFFF", 1f);
            var tex = CarArtTexture("T_CarPalette.png", true, false, false, TextureWrapMode.Clamp, 256, FilterMode.Bilinear);
            var ms = CarArtTexture("T_CarPaletteMS.png", false, false, false, TextureWrapMode.Clamp, 256, FilterMode.Bilinear);
            CarArtSetBase(m, tex, Vector2.one);
            if (ms != null && m.HasProperty("_MetallicGlossMap"))
            {
                m.SetTexture("_MetallicGlossMap", ms);
                m.EnableKeyword("_METALLICSPECGLOSSMAP");
                if (m.HasProperty("_SmoothnessTextureChannel")) m.SetFloat("_SmoothnessTextureChannel", 0f);
                if (m.HasProperty("_Metallic")) m.SetFloat("_Metallic", 1f);
                if (m.HasProperty("_Smoothness")) m.SetFloat("_Smoothness", 1f);
            }
            EditorUtility.SetDirty(m);
            return m;
        }

        static Material CarArtDecalMat()
        {
            var m = LE("CarDecals", "#FFFFFF", 0.25f);
            CarArtSetBase(m, CarArtTexture("T_CarDecals.png", true, true, false, TextureWrapMode.Clamp, 1024, FilterMode.Trilinear), Vector2.one);
            EditorUtility.SetDirty(m);
            return m;
        }

        static Material CarArtTiledMat(string name, string hex, string tex, string normalTex, float smooth, float bump)
        {
            var m = LE(name, hex, smooth);
            CarArtSetBase(m, CarArtTexture(tex, true, true, false, TextureWrapMode.Repeat, 1024, FilterMode.Trilinear), Vector2.one);
            var n = normalTex != null ? CarArtTexture(normalTex, false, true, true, TextureWrapMode.Repeat, 512, FilterMode.Trilinear) : null;
            if (n != null && m.HasProperty("_BumpMap"))
            {
                m.SetTexture("_BumpMap", n);
                if (m.HasProperty("_BumpScale")) m.SetFloat("_BumpScale", bump);
                m.EnableKeyword("_NORMALMAP");
            }
            EditorUtility.SetDirty(m);
            return m;
        }

        // ------------------------------------------------------------------ FBX models

        static Dictionary<string, Mesh> CarArtLoadModel(string path)
        {
            Dictionary<string, Mesh> d;
            if (carArtModels.TryGetValue(path, out d) && d.Count > 0)
            {
                bool alive = true;
                foreach (var kv in d) if (kv.Value == null) { alive = false; break; }
                if (alive) return d;
            }
            d = new Dictionary<string, Mesh>();
            var mi = AssetImporter.GetAtPath(path) as ModelImporter;
            if (mi == null) { Debug.LogWarning("[SplintIt] missing model " + path + " (run tools/blender/env/car/build_car_env.py)"); return d; }
            bool dirty = false;
            if (mi.materialImportMode != ModelImporterMaterialImportMode.None) { mi.materialImportMode = ModelImporterMaterialImportMode.None; dirty = true; }
            if (mi.importAnimation) { mi.importAnimation = false; dirty = true; }
            if (mi.animationType != ModelImporterAnimationType.None) { mi.animationType = ModelImporterAnimationType.None; dirty = true; }
            if (mi.importCameras || mi.importLights) { mi.importCameras = false; mi.importLights = false; dirty = true; }
            if (mi.importBlendShapes) { mi.importBlendShapes = false; dirty = true; }
            if (!mi.isReadable) { mi.isReadable = true; dirty = true; }
            if (mi.importNormals != ModelImporterNormals.Import) { mi.importNormals = ModelImporterNormals.Import; dirty = true; }
            if (mi.importTangents != ModelImporterTangents.CalculateMikk) { mi.importTangents = ModelImporterTangents.CalculateMikk; dirty = true; }
            if (mi.meshCompression != ModelImporterMeshCompression.Off) { mi.meshCompression = ModelImporterMeshCompression.Off; dirty = true; }
            if (mi.generateSecondaryUV) { mi.generateSecondaryUV = false; dirty = true; }
            if (Mathf.Abs(mi.globalScale - 1f) > 1e-4f || !mi.useFileScale) { mi.globalScale = 1f; mi.useFileScale = true; dirty = true; }
            if (dirty) mi.SaveAndReimport();
            foreach (var o in AssetDatabase.LoadAllAssetsAtPath(path))
            {
                var mesh = o as Mesh;
                if (mesh != null) d[mesh.name] = mesh;
            }
            carArtModels[path] = d;
            return d;
        }

        static Mesh CarArtMesh(string path, string name)
        {
            Mesh m;
            if (CarArtLoadModel(path).TryGetValue(name, out m)) return m;
            Debug.LogWarning("[SplintIt] mesh '" + name + "' not found in " + path);
            return null;
        }

        static Mesh CarArtProp(string name) { return CarArtMesh(CarArtModelProps, name); }

        // ------------------------------------------------------------------ palette-UV procedural meshes

        static Mesh CarArtFinish(string key, List<Vector3> v, List<Vector2> uv, List<int> t, bool tangents)
        {
            var m = new Mesh { indexFormat = v.Count > 65000 ? IndexFormat.UInt32 : IndexFormat.UInt16 };
            m.SetVertices(v); m.SetUVs(0, uv); m.SetTriangles(t, 0);
            m.RecalculateNormals();
            if (tangents) m.RecalculateTangents();
            m.RecalculateBounds();
            return Save(key, m);
        }

        /// <summary>Unit cube (centred) whose UVs all point at one palette cell.</summary>
        static Mesh CarArtBox(string cell)
        {
            string key = "CarArtBox_" + cell;
            Mesh cached;
            if (meshes.TryGetValue(key, out cached)) return cached;
            var v = new List<Vector3>(); var uv = new List<Vector2>(); var t = new List<int>();
            Vector2 c = CarArtFlatUV(cell);
            Vector3[] n = { Vector3.right, Vector3.left, Vector3.up, Vector3.down, Vector3.forward, Vector3.back };
            foreach (var f in n)
            {
                Vector3 a = f.y != 0 ? Vector3.right : Vector3.up;
                Vector3 b = Vector3.Cross(f, a);
                int s = v.Count;
                v.Add((f - a - b) * 0.5f); v.Add((f + a - b) * 0.5f); v.Add((f + a + b) * 0.5f); v.Add((f - a + b) * 0.5f);
                for (int k = 0; k < 4; k++) uv.Add(c);
                t.AddRange(new[] { s, s + 2, s + 1, s, s + 3, s + 2 });
            }
            // make every face wind outward
            for (int i = 0; i < t.Count; i += 3)
            {
                Vector3 p0 = v[t[i]], p1 = v[t[i + 1]], p2 = v[t[i + 2]];
                if (Vector3.Dot(Vector3.Cross(p1 - p0, p2 - p0), (p0 + p1 + p2)) < 0f) { int tmp = t[i + 1]; t[i + 1] = t[i + 2]; t[i + 2] = tmp; }
            }
            return CarArtFinish(key, v, uv, t, false);
        }

        /// <summary>Flat strip on the ground along z (x0..x1, z0..z1) with world-space UV tiling (metres per tile).</summary>
        static Mesh CarArtStrip(string key, float x0, float x1, float z0, float z1, float tile, int segZ)
        {
            var v = new List<Vector3>(); var uv = new List<Vector2>(); var t = new List<int>();
            for (int i = 0; i <= segZ; i++)
            {
                float z = Mathf.Lerp(z0, z1, i / (float)segZ);
                v.Add(new Vector3(x0, 0f, z)); v.Add(new Vector3(x1, 0f, z));
                uv.Add(new Vector2(x0 / tile, z / tile)); uv.Add(new Vector2(x1 / tile, z / tile));
                if (i > 0) { int a = (i - 1) * 2; t.AddRange(new[] { a, a + 2, a + 1, a + 1, a + 2, a + 3 }); }
            }
            return CarArtFinish(key, v, uv, t, true);
        }

        /// <summary>Crop field: parallel ridges (along local z when alongZ) with gradient UVs (furrow dark -> crest light);
        /// raised crops (baseHeight > 0) get a block with side walls. Pivot at the field centre on the ground.</summary>
        static Mesh CarArtField(string key, float sizeX, float sizeZ, float spacing, float ridge, float baseHeight, string grad, bool alongZ)
        {
            var v = new List<Vector3>(); var uv = new List<Vector2>(); var t = new List<int>();
            float across = alongZ ? sizeX : sizeZ, along = alongZ ? sizeZ : sizeX;
            int n = Mathf.Max(1, Mathf.RoundToInt(across / spacing));
            float sp = across / n, top = baseHeight + ridge;
            System.Func<float, float, float, Vector3> P = (a, y, l) => alongZ ? new Vector3(a - across * 0.5f, y, l - along * 0.5f) : new Vector3(l - along * 0.5f, y, a - across * 0.5f);
            for (int i = 0; i < n; i++)
            {
                float a0 = i * sp, a1 = a0 + sp * 0.5f, a2 = a0 + sp;
                float[] xs = { a0, a1, a2 };
                float[] ys = { baseHeight, top, baseHeight };
                for (int s = 0; s < 2; s++)
                {
                    int b = v.Count;
                    v.Add(P(xs[s], ys[s], 0f)); v.Add(P(xs[s + 1], ys[s + 1], 0f)); v.Add(P(xs[s + 1], ys[s + 1], along)); v.Add(P(xs[s], ys[s], along));
                    uv.Add(CarArtGradUV(grad, ys[s] / top)); uv.Add(CarArtGradUV(grad, ys[s + 1] / top));
                    uv.Add(CarArtGradUV(grad, ys[s + 1] / top)); uv.Add(CarArtGradUV(grad, ys[s] / top));
                    t.AddRange(new[] { b, b + 2, b + 1, b, b + 3, b + 2 });
                }
            }
            if (baseHeight > 0.01f)
            {
                Vector3[] c = { P(0, 0, 0), P(across, 0, 0), P(across, 0, along), P(0, 0, along) };
                for (int k = 0; k < 4; k++)
                {
                    Vector3 p0 = c[k], p1 = c[(k + 1) % 4];
                    int b = v.Count;
                    v.Add(p0); v.Add(p1); v.Add(p1 + Vector3.up * baseHeight); v.Add(p0 + Vector3.up * baseHeight);
                    uv.Add(CarArtGradUV(grad, 0f)); uv.Add(CarArtGradUV(grad, 0f)); uv.Add(CarArtGradUV(grad, baseHeight / top * 0.85f)); uv.Add(CarArtGradUV(grad, baseHeight / top * 0.85f));
                    t.AddRange(new[] { b, b + 1, b + 2, b, b + 2, b + 3 });
                }
            }
            // wind every face upward / outward
            Vector3 centre = new Vector3(0f, -10f, 0f);
            for (int i = 0; i < t.Count; i += 3)
            {
                Vector3 p0 = v[t[i]], p1 = v[t[i + 1]], p2 = v[t[i + 2]];
                Vector3 nrm = Vector3.Cross(p1 - p0, p2 - p0);
                Vector3 mid = (p0 + p1 + p2) / 3f;
                Vector3 outDir = Mathf.Abs(nrm.y) > 1e-4f * nrm.magnitude ? Vector3.up : new Vector3(mid.x, 0f, mid.z);
                if (Vector3.Dot(nrm, outDir) < 0f) { int tmp = t[i + 1]; t[i + 1] = t[i + 2]; t[i + 2] = tmp; }
            }
            return CarArtFinish(key, v, uv, t, false);
        }

        /// <summary>Sagging wire between two points as a thin cross-shaped tube (two crossed ribbons).</summary>
        static void CarArtWire(List<Vector3> v, List<Vector2> uv, List<int> t, Vector3 a, Vector3 b, float sag, float width, int seg, Vector2 cell)
        {
            Vector3 dir = (b - a).normalized;
            Vector3 side = Vector3.Cross(dir, Vector3.up).normalized;
            for (int pass = 0; pass < 2; pass++)
            {
                Vector3 off = (pass == 0 ? side : Vector3.up) * width * 0.5f;
                int s = v.Count;
                for (int i = 0; i <= seg; i++)
                {
                    float f = i / (float)seg;
                    Vector3 p = Vector3.Lerp(a, b, f) + Vector3.down * sag * 4f * f * (1f - f);
                    v.Add(p - off); v.Add(p + off); uv.Add(cell); uv.Add(cell);
                    if (i > 0)
                    {
                        int q = s + (i - 1) * 2;
                        t.AddRange(new[] { q, q + 2, q + 1, q + 1, q + 2, q + 3, q, q + 1, q + 2, q + 1, q + 3, q + 2 });
                    }
                }
            }
        }

        // ------------------------------------------------------------------ chunked scatter with LODs

        class CarArtScatter
        {
            class Bucket { public readonly List<CombineInstance> lod0 = new List<CombineInstance>(), lod1 = new List<CombineInstance>(); }
            readonly float cell;
            readonly Dictionary<string, Bucket> buckets = new Dictionary<string, Bucket>();
            readonly Dictionary<string, Material> bucketMat = new Dictionary<string, Material>();
            readonly Dictionary<string, Vector2Int> bucketCell = new Dictionary<string, Vector2Int>();
            public int instances;

            public CarArtScatter(float cellSize) { cell = cellSize; }

            public void Add(Material mat, Mesh lod0, Mesh lod1, Vector3 pos, Quaternion rot, Vector3 scale)
            {
                if (mat == null || lod0 == null) return;
                var c = new Vector2Int(Mathf.FloorToInt(pos.x / cell), Mathf.FloorToInt(pos.z / cell));
                string k = c.x + "_" + c.y + "_" + mat.name;
                Bucket b;
                if (!buckets.TryGetValue(k, out b)) { b = new Bucket(); buckets[k] = b; bucketMat[k] = mat; bucketCell[k] = c; }
                var m = Matrix4x4.TRS(pos, rot, scale);
                b.lod0.Add(new CombineInstance { mesh = lod0, transform = m });
                if (lod1 != null) b.lod1.Add(new CombineInstance { mesh = lod1, transform = m });
                instances++;
            }

            public void Add(Material mat, Mesh lod0, Mesh lod1, Vector3 pos, float yaw, float scale)
            {
                Add(mat, lod0, lod1, pos, Quaternion.Euler(0f, yaw, 0f), Vector3.one * scale);
            }

            /// <summary>One child per cell; LOD0 until lod0Dist, LOD1 until cullDist (or LOD0 until cullDist when an
            /// instance has no LOD1 mesh). Distances in metres for a ~90 deg vertical FOV.</summary>
            public Transform Bake(Transform parent, string name, float lod0Dist, float cullDist, bool shadows)
            {
                var root = new GameObject(name).transform;
                root.SetParent(parent, false);
                var cells = new Dictionary<Vector2Int, Transform>();
                foreach (var kv in buckets)
                {
                    Transform ct;
                    Vector2Int c = bucketCell[kv.Key];
                    if (!cells.TryGetValue(c, out ct))
                    {
                        ct = new GameObject(name + "_" + c.x + "_" + c.y).transform;
                        ct.SetParent(root, false);
                        cells[c] = ct;
                    }
                    var mat = bucketMat[kv.Key];
                    string key = name + "_" + kv.Key;
                    var b = kv.Value;
                    var r0 = CarArtCombine(key + "_L0", ct, b.lod0, mat, shadows);
                    var r1 = b.lod1.Count > 0 ? CarArtCombine(key + "_L1", ct, b.lod1, mat, false) : null;
                    // instances without a LOD1 mesh keep their LOD0 geometry through the LOD1 band
                    if (r1 != null && b.lod1.Count < b.lod0.Count)
                    {
                        var rest = new List<CombineInstance>();
                        foreach (var ci in b.lod0) { bool has = false; foreach (var cj in b.lod1) if (cj.transform == ci.transform) { has = true; break; } if (!has) rest.Add(ci); }
                        var r2 = CarArtCombine(key + "_L1b", ct, rest, mat, false);
                        CarArtLod(ct.gameObject, new[] { r0 }, new[] { r1, r2 }, lod0Dist, cullDist);
                        continue;
                    }
                    CarArtLod(ct.gameObject, new[] { r0 }, r1 != null ? new[] { r1 } : null, lod0Dist, cullDist);
                }
                // merge LODGroups of the same cell (several materials)
                foreach (var ct in cells.Values) CarArtMergeLods(ct);
                return root;
            }
        }

        static Renderer CarArtCombine(string key, Transform parent, List<CombineInstance> parts, Material mat, bool shadows)
        {
            if (parts.Count == 0) return null;
            int verts = 0;
            foreach (var ci in parts) verts += ci.mesh.vertexCount;
            var mesh = new Mesh { indexFormat = verts > 65000 ? IndexFormat.UInt32 : IndexFormat.UInt16 };
            mesh.CombineMeshes(parts.ToArray(), true, true);
            mesh.RecalculateBounds();
            Save(key, mesh);
            var go = MeshObj(key, mesh, parent, Vector3.zero, Vector3.one, mat, Quaternion.identity, shadows);
            return go.GetComponent<Renderer>();
        }

        /// <summary>Stores the LOD renderers on a temporary component-free list; CarArtMergeLods builds the LODGroup.</summary>
        static readonly Dictionary<GameObject, List<Renderer>[]> carArtLodPending = new Dictionary<GameObject, List<Renderer>[]>();
        static readonly Dictionary<GameObject, Vector2> carArtLodDist = new Dictionary<GameObject, Vector2>();

        static void CarArtLod(GameObject host, Renderer[] lod0, Renderer[] lod1, float lod0Dist, float cullDist)
        {
            List<Renderer>[] l;
            if (!carArtLodPending.TryGetValue(host, out l)) { l = new[] { new List<Renderer>(), new List<Renderer>() }; carArtLodPending[host] = l; }
            foreach (var r in lod0) { if (r != null) l[0].Add(r); }
            var src = lod1 ?? lod0;      // no LOD1 mesh -> LOD0 renders until the cull distance
            foreach (var r in src) { if (r != null) l[1].Add(r); }
            Vector2 d;
            carArtLodDist[host] = carArtLodDist.TryGetValue(host, out d) ? new Vector2(Mathf.Min(d.x, lod0Dist), Mathf.Max(d.y, cullDist)) : new Vector2(lod0Dist, cullDist);
        }

        static void CarArtMergeLods(Transform host)
        {
            List<Renderer>[] l;
            if (!carArtLodPending.TryGetValue(host.gameObject, out l)) return;
            carArtLodPending.Remove(host.gameObject);
            Vector2 d = carArtLodDist[host.gameObject];
            carArtLodDist.Remove(host.gameObject);
            CarArtLodGroup(host.gameObject, l[0].ToArray(), l[1].ToArray(), d.x, d.y);
        }

        /// <summary>LODGroup from distances: screen height = size / (2 * d * tan(fov/2)).</summary>
        static LODGroup CarArtLodGroup(GameObject host, Renderer[] lod0, Renderer[] lod1, float lod0Dist, float cullDist)
        {
            var lg = host.GetComponent<LODGroup>();
            if (lg == null) lg = host.AddComponent<LODGroup>();
            var all = new List<Renderer>(lod0);
            foreach (var r in lod1) if (!all.Contains(r)) all.Add(r);
            lg.SetLODs(new[] { new LOD(0.5f, all.ToArray()) });
            lg.RecalculateBounds();
            float k = 2f * Mathf.Tan(CarArtLodFov * 0.5f * Mathf.Deg2Rad);
            float size = Mathf.Max(1f, lg.size);
            float h0 = Mathf.Clamp(size * CarArtLodBias / (k * Mathf.Max(1f, lod0Dist)), 0.002f, 0.99f);
            float h1 = Mathf.Clamp(size * CarArtLodBias / (k * Mathf.Max(1f, cullDist)), 0.001f, h0 * 0.99f);
            if (lod1.Length == 0 || CarArtSameSet(lod0, lod1)) lg.SetLODs(new[] { new LOD(h1, lod0) });
            else lg.SetLODs(new[] { new LOD(h0, lod0), new LOD(h1, lod1) });
            lg.fadeMode = LODFadeMode.None;
            return lg;
        }

        static bool CarArtSameSet(Renderer[] a, Renderer[] b)
        {
            if (a.Length != b.Length) return false;
            foreach (var r in a) if (System.Array.IndexOf(b, r) < 0) return false;
            return true;
        }
    }
}
