using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace SplintIt.EditorTools
{
    /// <summary>
    /// PARK scenario art helpers: loads the processed third-party models (Art/Env/Park/Models, made by
    /// tools/blender/env/park/*.py), their atlas materials and textures, and batches placed instances into a
    /// handful of combined meshes per material and region (Quest: few draw calls, frustum-cullable chunks).
    /// Model convention (from the Blender pipeline): metres, Y up, pivot at the bottom centre of the footprint
    /// (trees: trunk base), the model's front faces +Z, so yaw = atan2(dir.x, dir.z) turns it to face dir.
    /// </summary>
    public static partial class HikingDemoSceneBuilder
    {
        const string ParkArtDir = Root + "/Art/Env/Park";

        static readonly Dictionary<string, Mesh> parkArtMeshes = new Dictionary<string, Mesh>();
        static readonly Dictionary<string, Material> parkArtMats = new Dictionary<string, Material>();
        static readonly Dictionary<string, ParkCell> parkArtCells = new Dictionary<string, ParkCell>();
        static readonly List<string> parkArtChunkOrder = new List<string>();
        static readonly List<Vector4> parkArtBlobs = new List<Vector4>();   // x, z, radius, strength
        static int parkArtInstances;
        static long parkArtTris;

        static void ParkArtReset()
        {
            parkArtMeshes.Clear();
            parkArtMats.Clear();
            parkArtCells.Clear();
            parkArtChunkOrder.Clear();
            parkArtBlobs.Clear();
            parkArtInstances = 0;
            parkArtTris = 0;
        }

        // ------------------------------------------------------------------ assets

        static Mesh ParkArtMesh(string name)
        {
            Mesh m;
            if (parkArtMeshes.TryGetValue(name, out m)) return m;
            string path = ParkArtDir + "/Models/" + name + ".fbx";
            var imp = AssetImporter.GetAtPath(path) as ModelImporter;
            if (imp == null)
            {
                AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);
                imp = AssetImporter.GetAtPath(path) as ModelImporter;
            }
            if (imp == null) throw new System.Exception("[SplintIt] Park art model missing: " + path + " (run tools/blender/env/park/park_build_assets.py)");
            if (!imp.isReadable || imp.materialImportMode != ModelImporterMaterialImportMode.None || imp.importAnimation
                || imp.animationType != ModelImporterAnimationType.None || !imp.bakeAxisConversion || imp.importBlendShapes
                || imp.importCameras || imp.importLights || imp.addCollider || Mathf.Abs(imp.globalScale - 1f) > 1e-4f
                || imp.importNormals != ModelImporterNormals.Import || imp.meshCompression != ModelImporterMeshCompression.Off)
            {
                imp.isReadable = true;                    // CombineMeshes reads the vertex data
                imp.materialImportMode = ModelImporterMaterialImportMode.None;
                imp.importAnimation = false;
                imp.animationType = ModelImporterAnimationType.None;
                imp.bakeAxisConversion = true;
                imp.importBlendShapes = false;
                imp.importCameras = false;
                imp.importLights = false;
                imp.addCollider = false;
                imp.globalScale = 1f;
                imp.useFileScale = true;
                imp.importNormals = ModelImporterNormals.Import;
                imp.meshCompression = ModelImporterMeshCompression.Off;
                imp.SaveAndReimport();
            }
            foreach (var o in AssetDatabase.LoadAllAssetsAtPath(path))
            {
                var mm = o as Mesh;
                if (mm != null) { m = mm; break; }
            }
            if (m == null) throw new System.Exception("[SplintIt] No mesh in " + path);
            parkArtMeshes[name] = m;
            return m;
        }

        static Texture2D ParkArtTex(string name, int maxSize, TextureWrapMode wrap, bool alpha = false, bool mips = true)
        {
            string path = ParkArtDir + "/Textures/" + name + ".png";
            var imp = AssetImporter.GetAtPath(path) as TextureImporter;
            if (imp == null)
            {
                AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);
                imp = AssetImporter.GetAtPath(path) as TextureImporter;
            }
            if (imp == null) throw new System.Exception("[SplintIt] Park texture missing: " + path + " (run tools/blender/env/park/park_atlas.py)");
            var android = imp.GetPlatformTextureSettings("Android");
            var want = alpha ? TextureImporterFormat.ASTC_4x4 : (maxSize >= 1024 ? TextureImporterFormat.ASTC_4x4 : TextureImporterFormat.ASTC_6x6);
            if (imp.maxTextureSize != maxSize || imp.wrapMode != wrap || imp.mipmapEnabled != mips || imp.alphaIsTransparency != alpha
                || !android.overridden || android.format != want || android.maxTextureSize != maxSize)
            {
                imp.textureType = TextureImporterType.Default;
                imp.sRGBTexture = true;
                imp.alphaSource = alpha ? TextureImporterAlphaSource.FromInput : TextureImporterAlphaSource.None;
                imp.alphaIsTransparency = alpha;
                imp.mipmapEnabled = mips;
                imp.wrapMode = wrap;
                imp.filterMode = FilterMode.Trilinear;
                imp.anisoLevel = wrap == TextureWrapMode.Repeat ? 4 : 1;
                imp.maxTextureSize = maxSize;
                imp.textureCompression = TextureImporterCompression.CompressedHQ;
                android.overridden = true;
                android.maxTextureSize = maxSize;
                android.format = want;
                imp.SetPlatformTextureSettings(android);
                imp.SaveAndReimport();
            }
            return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
        }

        /// <summary>URP Lit material in Art/Env/Park/Materials (stylised: no specular highlights or reflections).</summary>
        static Material ParkArtMat(string name, Texture2D tex, string hex, float smooth)
        {
            Material m;
            if (parkArtMats.TryGetValue(name, out m)) return m;
            Folder(ParkArtDir + "/Materials");
            string path = ParkArtDir + "/Materials/M_" + name + ".mat";
            m = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (m == null) { m = new Material(LitShader); AssetDatabase.CreateAsset(m, path); }
            m.shader = LitShader;
            Color c = H(hex);
            if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", c);
            if (m.HasProperty("_Color")) m.SetColor("_Color", c);
            foreach (var prop in new[] { "_BaseMap", "_MainTex" })
                if (m.HasProperty(prop)) { m.SetTexture(prop, tex); m.SetTextureScale(prop, Vector2.one); m.SetTextureOffset(prop, Vector2.zero); }
            if (m.HasProperty("_Smoothness")) m.SetFloat("_Smoothness", smooth);
            if (m.HasProperty("_Glossiness")) m.SetFloat("_Glossiness", smooth);
            if (m.HasProperty("_Metallic")) m.SetFloat("_Metallic", 0f);
            if (m.HasProperty("_SpecularHighlights")) { m.SetFloat("_SpecularHighlights", 0f); m.EnableKeyword("_SPECULARHIGHLIGHTS_OFF"); }
            if (m.HasProperty("_EnvironmentReflections")) { m.SetFloat("_EnvironmentReflections", 0f); m.EnableKeyword("_ENVIRONMENTREFLECTIONS_OFF"); }
            m.enableInstancing = true;
            EditorUtility.SetDirty(m);
            parkArtMats[name] = m;
            return m;
        }

        static Material ParkAtlasMat()
        {
            return ParkArtMat("ParkAtlas", ParkArtTex("T_ParkAtlas", 1024, TextureWrapMode.Clamp), "#FFFFFF", 0.18f);
        }

        static Material ParkCityMat()
        {
            return ParkArtMat("ParkCity", ParkArtTex("T_ParkCityAtlas", 512, TextureWrapMode.Clamp), "#F2F2F2", 0.1f);
        }

        /// <summary>Transparent unlit contact-shadow material (soft radial blob texture).</summary>
        static Material ParkBlobMat()
        {
            Material m;
            if (parkArtMats.TryGetValue("ParkBlob", out m)) return m;
            var sh = (UsingSrp ? Shader.Find("Universal Render Pipeline/Unlit") : null) ?? Shader.Find("Unlit/Transparent");
            Folder(ParkArtDir + "/Materials");
            string path = ParkArtDir + "/Materials/M_ParkBlob.mat";
            m = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (m == null) { m = new Material(sh); AssetDatabase.CreateAsset(m, path); }
            m.shader = sh;
            var tex = ParkArtTex("T_ParkBlob", 128, TextureWrapMode.Clamp, true);
            Color c = new Color(0.09f, 0.14f, 0.05f, 0.62f);
            if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", c);
            if (m.HasProperty("_Color")) m.SetColor("_Color", c);
            foreach (var prop in new[] { "_BaseMap", "_MainTex" })
                if (m.HasProperty(prop)) m.SetTexture(prop, tex);
            if (m.HasProperty("_Surface"))
            {
                m.SetFloat("_Surface", 1f);
                m.SetFloat("_Blend", 0f);
                m.SetOverrideTag("RenderType", "Transparent");
                m.SetInt("_SrcBlend", (int)BlendMode.SrcAlpha);
                m.SetInt("_DstBlend", (int)BlendMode.OneMinusSrcAlpha);
                if (m.HasProperty("_SrcBlendAlpha")) m.SetInt("_SrcBlendAlpha", (int)BlendMode.One);
                if (m.HasProperty("_DstBlendAlpha")) m.SetInt("_DstBlendAlpha", (int)BlendMode.OneMinusSrcAlpha);
                m.SetInt("_ZWrite", 0);
                m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            }
            m.renderQueue = (int)RenderQueue.Transparent - 50;
            m.enableInstancing = true;
            EditorUtility.SetDirty(m);
            parkArtMats["ParkBlob"] = m;
            return m;
        }

        // ------------------------------------------------------------------ placement + batching

        static float ParkYawTo(Vector3 from, Vector3 to)
        {
            Vector3 d = to - from;
            return Mathf.Atan2(d.x, d.z) * Mathf.Rad2Deg;
        }

        // Chunking: "Near" (within 9 m of the play area) and "Play" (playground equipment) cast shadows and never
        // switch LOD. The rest of the park is bucketed into ParkCellSize grid cells; each cell bakes an LOD0 mesh
        // (full detail) and an LOD1 mesh (far trees, no small dressing) under a LODGroup with a cull distance.
        // The far tree belt and the city are low-poly by construction and only split into 4 sectors.
        const float ParkCellSize = 14f;
        const float ParkLod0Dist = 24f, ParkCullDist = 110f, ParkLodBias = 0.7f, ParkLodFov = 90f;

        class ParkCell { public readonly PropBatch l0 = new PropBatch(), l1 = new PropBatch(); public bool lod; }

        static string ParkChunkFor(Vector3 p, string ring)
        {
            float a = Mathf.Atan2(p.z, p.x) * Mathf.Rad2Deg;   // -180..180, 90 = ahead (+Z)
            string sector = a >= 45f && a < 135f ? "N" : (a >= -45f && a < 45f ? "E" : (a >= -135f && a < -45f ? "S" : "W"));
            if (ring != "Park") return ring + sector;
            if (new Vector2(p.x, p.z - 0.5f).magnitude < 9f) return "Near";
            return "Cell_" + Mathf.FloorToInt(p.x / ParkCellSize) + "_" + Mathf.FloorToInt(p.z / ParkCellSize);
        }

        static ParkCell ParkCellOf(string key)
        {
            ParkCell c;
            if (!parkArtCells.TryGetValue(key, out c)) { c = new ParkCell { lod = key.StartsWith("Cell_") }; parkArtCells[key] = c; parkArtChunkOrder.Add(key); }
            return c;
        }

        /// <summary>Places a model. detail = true: LOD0 only (flowers, grass clumps, small dressing). Tree models
        /// named *_LOD0 get their *_LOD1 twin in the cell's LOD1 mesh. ring "Play" forces the playground chunk.</summary>
        static void ParkPut(string model, Vector3 pos, float yaw, Vector3 scale, string ring = "Park", Material mat = null, bool detail = false)
        {
            var mesh = ParkArtMesh(model);
            if (mat == null) mat = ParkAtlasMat();
            string key = ring == "Play" ? "Play" : ParkChunkFor(pos, ring);
            var cell = ParkCellOf(key);
            var rot = Quaternion.Euler(0f, yaw, 0f);
            cell.l0.frame = Matrix4x4.identity;
            cell.l0.Add(mat, mesh, pos, rot, scale);
            if (cell.lod && !detail)
            {
                var far = model.EndsWith("_LOD0") ? ParkArtMesh(model.Substring(0, model.Length - 5) + "_LOD1") : mesh;
                cell.l1.frame = Matrix4x4.identity;
                cell.l1.Add(mat, far, pos, rot, scale);
            }
            parkArtInstances++;
            parkArtTris += mesh.GetIndexCount(0) / 3;
        }

        static void ParkPut(string model, Vector3 pos, float yaw, float scale = 1f, string ring = "Park")
        {
            ParkPut(model, pos, yaw, Vector3.one * scale, ring);
        }

        static void ParkPutDetail(string model, Vector3 pos, float yaw, float scale)
        {
            ParkPut(model, pos, yaw, Vector3.one * scale, "Park", null, true);
        }

        static void ParkBlob(Vector3 p, float radius, float strength = 1f)
        {
            parkArtBlobs.Add(new Vector4(p.x, p.z, radius, strength));
        }

        /// <summary>Bakes every chunk into one combined mesh per material (+ LOD1 and a LODGroup for grid cells).
        /// Only "Near" and "Play" cast shadows (PolishEnvironment keeps casters within 8 m / under 20 m).</summary>
        static void ParkArtBakeChunks(Transform env)
        {
            var root = new GameObject("ParkArt").transform;
            root.SetParent(env, false);
            int lodGroups = 0;
            foreach (var key in parkArtChunkOrder)
            {
                var cell = parkArtCells[key];
                bool shadows = key == "Near" || key == "Play";
                if (!cell.lod) { BakeProps(cell.l0, root, key, "ParkArt" + key, shadows); continue; }
                var host = new GameObject(key).transform;
                host.SetParent(root, false);
                var l0 = BakeProps(cell.l0, host, "LOD0", "ParkArt" + key + "L0", false).GetComponentsInChildren<Renderer>();
                var l1 = cell.l1.order.Count > 0 ? BakeProps(cell.l1, host, "LOD1", "ParkArt" + key + "L1", false).GetComponentsInChildren<Renderer>() : new Renderer[0];
                var lg = host.gameObject.AddComponent<LODGroup>();
                var all = new List<Renderer>(l0); all.AddRange(l1);
                lg.SetLODs(new[] { new LOD(0.5f, all.ToArray()) });
                lg.RecalculateBounds();
                float k = 2f * Mathf.Tan(ParkLodFov * 0.5f * Mathf.Deg2Rad), size = Mathf.Max(1f, lg.size);
                // distances are measured to the cell centre: add half the cell so LOD0 holds at its near edge
                float h0 = Mathf.Clamp(size * ParkLodBias / (k * (ParkLod0Dist + size * 0.5f)), 0.002f, 0.95f);
                float h1 = Mathf.Clamp(size * ParkLodBias / (k * (ParkCullDist + size * 0.5f)), 0.001f, h0 * 0.95f);
                if (l1.Length > 0) lg.SetLODs(new[] { new LOD(h0, l0), new LOD(h1, l1) });
                else lg.SetLODs(new[] { new LOD(h1, l0) });
                lg.fadeMode = LODFadeMode.None;
                lodGroups++;
            }
            Debug.Log("[SplintIt] Park art: " + parkArtInstances + " instances, " + parkArtTris + " LOD0 tris in " + parkArtChunkOrder.Count + " chunks (" + lodGroups + " LODGroups).");
        }

        static void ParkArtBakeBlobs(Transform env)
        {
            if (parkArtBlobs.Count == 0) return;
            var v = new List<Vector3>(); var uv = new List<Vector2>(); var n = new List<Vector3>(); var c = new List<Color>(); var t = new List<int>();
            var r = new System.Random(77);
            foreach (var b in parkArtBlobs)
            {
                int s = v.Count;
                float rot = (float)r.NextDouble() * Mathf.PI;
                float y = 0.018f + (s % 7) * 0.0006f;
                for (int k = 0; k < 4; k++)
                {
                    float a = rot + k * Mathf.PI * 0.5f;
                    Vector2 o = new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * b.z * 1.4142f;
                    v.Add(new Vector3(b.x + o.x, y, b.y + o.y));
                    n.Add(Vector3.up);
                    uv.Add(new Vector2(k == 0 || k == 3 ? 1f : 0f, k < 2 ? 1f : 0f));
                    c.Add(new Color(1f, 1f, 1f, b.w));
                }
                t.AddRange(new[] { s, s + 2, s + 1, s, s + 3, s + 2 });
            }
            // ensure upward winding
            for (int i = 0; i < t.Count; i += 3)
                if (Vector3.Cross(v[t[i + 1]] - v[t[i]], v[t[i + 2]] - v[t[i]]).y < 0f) { int tmp = t[i + 1]; t[i + 1] = t[i + 2]; t[i + 2] = tmp; }
            var m = new Mesh { indexFormat = IndexFormat.UInt32 };
            m.SetVertices(v); m.SetUVs(0, uv); m.SetNormals(n); m.SetColors(c); m.SetTriangles(t, 0);
            m.RecalculateBounds();
            Save("ParkContactShadows", m);
            MeshObj("ContactShadows", m, env, Vector3.zero, Vector3.one, ParkBlobMat(), Quaternion.identity, false);
        }

        // ------------------------------------------------------------------ procedural flat meshes (world-UV'd)

        static Mesh ParkArtDisc(string key, Vector2 c, float radius, int seg, float uvTile, float y)
        {
            var v = new List<Vector3> { new Vector3(c.x, y, c.y) };
            var uv = new List<Vector2> { c / uvTile };
            var t = new List<int>();
            for (int i = 0; i < seg; i++)
            {
                float a = -i * Mathf.PI * 2f / seg;
                Vector2 p = c + new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * radius;
                v.Add(new Vector3(p.x, y, p.y)); uv.Add(p / uvTile);
                t.AddRange(new[] { 0, 1 + i, 1 + (i + 1) % seg });
            }
            return ParkArtFlatMesh(key, v, uv, t);
        }

        static Mesh ParkArtAnnulus(string key, float r0, float r1, int seg, float uvTile, float y)
        {
            var v = new List<Vector3>(); var uv = new List<Vector2>(); var t = new List<int>();
            for (int i = 0; i <= seg; i++)
            {
                float a = -i * Mathf.PI * 2f / seg;
                Vector2 d = new Vector2(Mathf.Cos(a), Mathf.Sin(a));
                v.Add(new Vector3(d.x * r0, y, d.y * r0)); uv.Add(d * r0 / uvTile);
                v.Add(new Vector3(d.x * r1, y, d.y * r1)); uv.Add(d * r1 / uvTile);
                if (i > 0) { int s = (i - 1) * 2; t.AddRange(new[] { s, s + 1, s + 2, s + 2, s + 1, s + 3 }); }
            }
            return ParkArtFlatMesh(key, v, uv, t);
        }

        static Mesh ParkArtFlatMesh(string key, List<Vector3> v, List<Vector2> uv, List<int> t)
        {
            for (int i = 0; i < t.Count; i += 3)
                if (Vector3.Cross(v[t[i + 1]] - v[t[i]], v[t[i + 2]] - v[t[i]]).y < 0f) { int tmp = t[i + 1]; t[i + 1] = t[i + 2]; t[i + 2] = tmp; }
            var n = new List<Vector3>();
            for (int i = 0; i < v.Count; i++) n.Add(Vector3.up);
            var m = new Mesh { indexFormat = IndexFormat.UInt32 };
            m.SetVertices(v); m.SetUVs(0, uv); m.SetNormals(n); m.SetTriangles(t, 0);
            m.RecalculateBounds();
            return Save(key, m);
        }

        /// <summary>Atlas UV of a gradient cell (col 0..7, row 0..3 from the top), t = 0 bottom/dark .. 1 top/light.</summary>
        static Vector2 ParkArtCellUv(int col, int row, float t)
        {
            t = Mathf.Clamp01(t);
            return new Vector2((col + 0.5f) / 8f, 1f - (row + 1) / 4f + (0.12f + t * 0.76f) / 4f);
        }

        /// <summary>Raised kerb strip (top + both sides) following a polyline in the concrete atlas cell.</summary>
        static void ParkArtKerbSegment(List<Vector3> v, List<Vector2> uv, List<Vector3> n, List<int> t, Vector2 a, Vector2 b, float width, float height)
        {
            Vector2 d = (b - a).normalized, side = new Vector2(-d.y, d.x) * width * 0.5f;
            Vector2[] q = { a + side, b + side, b - side, a - side };
            Vector2 top = ParkArtCellUv(7, 3, 0.85f), low = ParkArtCellUv(7, 3, 0.25f);
            int s = v.Count;
            for (int i = 0; i < 4; i++) { v.Add(new Vector3(q[i].x, height, q[i].y)); uv.Add(top); n.Add(Vector3.up); }
            t.AddRange(new[] { s, s + 1, s + 2, s, s + 2, s + 3 });
            ParkArtFixUpWinding(v, t, t.Count - 6, 6);
            for (int e = 0; e < 2; e++)
            {
                Vector2 p0 = e == 0 ? q[0] : q[2], p1 = e == 0 ? q[1] : q[3];
                Vector3 nn = e == 0 ? new Vector3(side.x, 0, side.y).normalized : -new Vector3(side.x, 0, side.y).normalized;
                int k = v.Count;
                v.Add(new Vector3(p0.x, height, p0.y)); v.Add(new Vector3(p1.x, height, p1.y));
                v.Add(new Vector3(p1.x, -0.02f, p1.y)); v.Add(new Vector3(p0.x, -0.02f, p0.y));
                uv.Add(top); uv.Add(top); uv.Add(low); uv.Add(low);
                for (int i = 0; i < 4; i++) n.Add(nn);
                // wind so the face points along nn
                Vector3 fn = Vector3.Cross(v[k + 1] - v[k], v[k + 2] - v[k]);
                if (Vector3.Dot(fn, nn) >= 0f) t.AddRange(new[] { k, k + 1, k + 2, k, k + 2, k + 3 });
                else t.AddRange(new[] { k, k + 2, k + 1, k, k + 3, k + 2 });
            }
        }

        static void ParkArtFixUpWinding(List<Vector3> v, List<int> t, int start, int count)
        {
            for (int i = start; i < start + count; i += 3)
                if (Vector3.Cross(v[t[i + 1]] - v[t[i]], v[t[i + 2]] - v[t[i]]).y < 0f) { int tmp = t[i + 1]; t[i + 1] = t[i + 2]; t[i + 2] = tmp; }
        }

        // ------------------------------------------------------------------ painted lawn

        /// <summary>1024 painted lawn texture over +-extent metres (mowing stripes, tonal noise, darker under
        /// tree canopies, worn edges along the paths). Written to Art/Env/Park/Textures/T_ParkGroundPaint.png.</summary>
        static Texture2D ParkArtGroundPaint(float extent, int res, System.Func<float, float, Color> paint)
        {
            Folder(ParkArtDir + "/Textures");
            string path = ParkArtDir + "/Textures/T_ParkGroundPaint.png";
            var px = new Color32[res * res];
            float step = extent * 2f / res;
            for (int y = 0; y < res; y++)
            {
                float z = -extent + (y + 0.5f) * step;
                for (int x = 0; x < res; x++)
                    px[y * res + x] = paint(-extent + (x + 0.5f) * step, z);
            }
            var tex = new Texture2D(res, res, TextureFormat.RGB24, false);
            tex.SetPixels32(px);
            File.WriteAllBytes(path, tex.EncodeToPNG());
            Object.DestroyImmediate(tex);
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);
            return ParkArtTex("T_ParkGroundPaint", res, TextureWrapMode.Clamp);
        }
    }
}
