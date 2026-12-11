using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace SplintIt.EditorTools
{
    /// <summary>Hiking scenario art pipeline: loads the Blender-processed assets under Art/Env/Hiking
    /// (tools/blender/env/hiking/*.py), sets their import options, builds the hiking materials and offers
    /// chunk-batching helpers so the forest / camp render in a few draw calls on Quest.
    ///  - Gen_*.fbx: procedural stylised meshes on the 256 px palette atlas (SplintIt/HikingPalette, wind in vertex alpha)
    ///  - PH_*.fbx: decimated Poly Haven CC0 scans on two 1024 atlases (URP Lit + normal map)
    /// Every loader degrades gracefully (warning + skip) when an asset is missing.</summary>
    public static partial class HikingDemoSceneBuilder
    {
        const string HikeArt = Root + "/Art/Env/Hiking";
        const string HikeModels = HikeArt + "/Models";
        const string HikeTex = HikeArt + "/Textures";
        const string HikeMatDir = HikeArt + "/Materials";
        const string HikeGenDir = HikeArt + "/Generated";

        static readonly Dictionary<string, Mesh> hikeMeshes = new Dictionary<string, Mesh>();
        static readonly Dictionary<string, Material> hikeMats = new Dictionary<string, Material>();
        static readonly HashSet<string> hikePrepared = new HashSet<string>();

        static void ResetHikeArtCache()
        {
            hikeMeshes.Clear();
            hikeMats.Clear();
            hikePrepared.Clear();
        }

        // ------------------------------------------------------------------ import settings

        static void PrepareHikeModel(string path)
        {
            if (!hikePrepared.Add(path)) return;
            var imp = AssetImporter.GetAtPath(path) as ModelImporter;
            if (imp == null) return;
            bool dirty = false;
            if (imp.materialImportMode != ModelImporterMaterialImportMode.None) { imp.materialImportMode = ModelImporterMaterialImportMode.None; dirty = true; }
            if (!imp.isReadable) { imp.isReadable = true; dirty = true; }
            if (imp.importAnimation) { imp.importAnimation = false; dirty = true; }
            if (imp.animationType != ModelImporterAnimationType.None) { imp.animationType = ModelImporterAnimationType.None; dirty = true; }
            if (imp.importBlendShapes) { imp.importBlendShapes = false; dirty = true; }
            if (imp.importCameras || imp.importLights) { imp.importCameras = false; imp.importLights = false; dirty = true; }
            if (imp.importNormals != ModelImporterNormals.Import) { imp.importNormals = ModelImporterNormals.Import; dirty = true; }
            var tangents = (path.Contains("/PH_") || path.Contains("SeatLog")) ? ModelImporterTangents.CalculateMikk : ModelImporterTangents.None;
            if (imp.importTangents != tangents) { imp.importTangents = tangents; dirty = true; }
            if (!imp.bakeAxisConversion) { imp.bakeAxisConversion = true; dirty = true; }
            if (imp.addCollider) { imp.addCollider = false; dirty = true; }
            if (imp.meshCompression != ModelImporterMeshCompression.Off) { imp.meshCompression = ModelImporterMeshCompression.Off; dirty = true; }
            if (dirty) imp.SaveAndReimport();
        }

        /// <summary>Mesh by name from Art/Env/Hiking/Models/&lt;fbx&gt;.fbx (null + warning when missing).</summary>
        static Mesh HikeMesh(string fbx, string name)
        {
            string key = fbx + "/" + name;
            Mesh m;
            if (hikeMeshes.TryGetValue(key, out m) && m != null) return m;
            string path = HikeModels + "/" + fbx + ".fbx";
            PrepareHikeModel(path);
            foreach (var o in AssetDatabase.LoadAllAssetsAtPath(path))
            {
                var mesh = o as Mesh;
                if (mesh != null) hikeMeshes[fbx + "/" + mesh.name] = mesh;
            }
            if (!hikeMeshes.TryGetValue(key, out m) || m == null)
            {
                Debug.LogWarning("[SplintIt] Hiking art mesh missing: " + key + " (run tools/blender/env/hiking scripts)");
                hikeMeshes[key] = null;
                return null;
            }
            return m;
        }

        static Texture2D HikeTexture(string file, int maxSize, bool repeat = false, bool normalMap = false, bool alpha = false, float alphaRef = 0f)
        {
            string path = HikeTex + "/" + file;
            var imp = AssetImporter.GetAtPath(path) as TextureImporter;
            if (imp == null) { Debug.LogWarning("[SplintIt] Hiking texture missing: " + path); return null; }
            bool dirty = false;
            var type = normalMap ? TextureImporterType.NormalMap : TextureImporterType.Default;
            if (imp.textureType != type) { imp.textureType = type; dirty = true; }
            if (!normalMap && !imp.sRGBTexture) { imp.sRGBTexture = true; dirty = true; }
            if (imp.maxTextureSize != maxSize) { imp.maxTextureSize = maxSize; dirty = true; }
            if (!imp.mipmapEnabled) { imp.mipmapEnabled = true; dirty = true; }
            var wrap = repeat ? TextureWrapMode.Repeat : TextureWrapMode.Clamp;
            if (imp.wrapMode != wrap) { imp.wrapMode = wrap; dirty = true; }
            if (imp.filterMode != FilterMode.Trilinear) { imp.filterMode = FilterMode.Trilinear; dirty = true; }
            if (imp.anisoLevel != 4) { imp.anisoLevel = 4; dirty = true; }
            var src = alpha ? TextureImporterAlphaSource.FromInput : TextureImporterAlphaSource.None;
            if (imp.alphaSource != src) { imp.alphaSource = src; dirty = true; }
            if (imp.alphaIsTransparency != (alpha && alphaRef > 0f)) { imp.alphaIsTransparency = alpha && alphaRef > 0f; dirty = true; }
            if (alphaRef > 0f && (!imp.mipMapsPreserveCoverage || Mathf.Abs(imp.alphaTestReferenceValue - alphaRef) > 1e-3f))
            {
                imp.mipMapsPreserveCoverage = true;
                imp.alphaTestReferenceValue = alphaRef;
                dirty = true;
            }
            if (imp.textureCompression != TextureImporterCompression.CompressedHQ) { imp.textureCompression = TextureImporterCompression.CompressedHQ; dirty = true; }
            if (dirty) imp.SaveAndReimport();
            return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
        }

        /// <summary>Palette atlas: 16 px gradient cells, so no mips / no block compression (they would bleed
        /// neighbouring cells); 256x256 RGBA32 = 256 KB.</summary>
        static Texture2D HikePaletteTexture()
        {
            string path = HikeTex + "/T_HikingPalette.png";
            var imp = AssetImporter.GetAtPath(path) as TextureImporter;
            if (imp == null) { Debug.LogWarning("[SplintIt] Hiking texture missing: " + path); return null; }
            if (imp.mipmapEnabled || imp.filterMode != FilterMode.Bilinear || imp.textureCompression != TextureImporterCompression.Uncompressed
                || imp.wrapMode != TextureWrapMode.Clamp || !imp.sRGBTexture || imp.maxTextureSize != 256)
            {
                imp.textureType = TextureImporterType.Default;
                imp.sRGBTexture = true;
                imp.mipmapEnabled = false;
                imp.filterMode = FilterMode.Bilinear;
                imp.wrapMode = TextureWrapMode.Clamp;
                imp.maxTextureSize = 256;
                imp.textureCompression = TextureImporterCompression.Uncompressed;
                imp.SaveAndReimport();
            }
            return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
        }

        // ------------------------------------------------------------------ materials

        static Material HikeMaterial(string name, Shader shader)
        {
            Material m;
            if (hikeMats.TryGetValue(name, out m) && m != null) return m;
            Folder(HikeMatDir);
            string path = HikeMatDir + "/" + name + ".mat";
            m = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (m == null) { m = new Material(shader); AssetDatabase.CreateAsset(m, path); }
            if (m.shader != shader) m.shader = shader;
            m.enableInstancing = true;
            hikeMats[name] = m;
            EditorUtility.SetDirty(m);
            return m;
        }

        static void HikeSetBaseMap(Material m, Texture tex, Color tint)
        {
            foreach (var p in new[] { "_BaseMap", "_MainTex" })
                if (m.HasProperty(p)) { m.SetTexture(p, tex); m.SetTextureScale(p, Vector2.one); m.SetTextureOffset(p, Vector2.zero); }
            if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", tint);
            if (m.HasProperty("_Color")) m.SetColor("_Color", tint);
        }

        /// <summary>URP Lit tuned for Quest: no specular highlights / environment reflections.</summary>
        static void HikeCheapLit(Material m, float smooth)
        {
            if (m.HasProperty("_Smoothness")) m.SetFloat("_Smoothness", smooth);
            if (m.HasProperty("_Glossiness")) m.SetFloat("_Glossiness", smooth);
            if (m.HasProperty("_Metallic")) m.SetFloat("_Metallic", 0f);
            if (m.HasProperty("_SpecularHighlights")) { m.SetFloat("_SpecularHighlights", 0f); m.EnableKeyword("_SPECULARHIGHLIGHTS_OFF"); }
            if (m.HasProperty("_EnvironmentReflections")) { m.SetFloat("_EnvironmentReflections", 0f); m.EnableKeyword("_ENVIRONMENTREFLECTIONS_OFF"); }
        }

        static Shader HikeShader(string name)
        {
            return UsingSrp ? Shader.Find(name) : null;
        }

        static Material HikePaletteMat()
        {
            var sh = HikeShader("SplintIt/HikingPalette");
            var m = HikeMaterial("M_HikePalette", sh ?? LitShader);
            HikeSetBaseMap(m, HikePaletteTexture(), Color.white);
            if (sh != null)
            {
                m.SetFloat("_Wrap", 0.4f);
                m.SetColor("_ShadowTint", H("#C2D2F2"));
                m.SetFloat("_WindStrength", 0.11f);
                m.SetFloat("_WindSpeed", 0.9f);
                m.SetFloat("_WindScale", 0.07f);
                m.SetVector("_WindDirection", new Vector4(1f, 0f, 0.35f, 0f));
            }
            else HikeCheapLit(m, 0.05f);
            return m;
        }

        static Material HikeAtlasMat(string name, string albedo, string normal)
        {
            var m = HikeMaterial(name, LitShader);
            HikeSetBaseMap(m, HikeTexture(albedo, 1024), Color.white);
            var n = HikeTexture(normal, 1024, false, true);
            if (n != null && m.HasProperty("_BumpMap"))
            {
                m.SetTexture("_BumpMap", n);
                if (m.HasProperty("_BumpScale")) m.SetFloat("_BumpScale", 0.9f);
                m.EnableKeyword("_NORMALMAP");
            }
            HikeCheapLit(m, 0.12f);
            return m;
        }

        static Material HikePropsA() { return HikeAtlasMat("M_HikePropsA", "T_HikingPropsA.png", "T_HikingPropsA_N.png"); }
        static Material HikePropsB() { return HikeAtlasMat("M_HikePropsB", "T_HikingPropsB.png", "T_HikingPropsB_N.png"); }

        static Material HikeFernMat()
        {
            var m = HikeMaterial("M_HikeFern", LitShader);
            HikeSetBaseMap(m, HikeTexture("T_Fern.png", 512, false, false, true, 0.45f), H("#D8F0B8"));
            HikeCheapLit(m, 0.05f);
            if (m.HasProperty("_AlphaClip")) m.SetFloat("_AlphaClip", 1f);
            if (m.HasProperty("_Cutoff")) m.SetFloat("_Cutoff", 0.45f);
            if (m.HasProperty("_Cull")) m.SetFloat("_Cull", 0f);
            m.EnableKeyword("_ALPHATEST_ON");
            m.SetOverrideTag("RenderType", "TransparentCutout");
            m.renderQueue = (int)RenderQueue.AlphaTest;
            m.doubleSidedGI = true;
            return m;
        }

        static Material HikeUnlit(string name, string hex, Texture tex = null)
        {
            var m = HikeMaterial(name, UnlitShader);
            HikeSetBaseMap(m, tex, H(hex));
            return m;
        }

        // ------------------------------------------------------------------ batching helpers

        /// <summary>PropBatch.Add that silently skips missing meshes.</summary>
        static void HikePut(PropBatch b, Material mat, Mesh mesh, Vector3 pos, Quaternion rot, Vector3 scale)
        {
            if (mesh == null || mat == null) return;
            b.Add(mat, mesh, pos, rot, scale);
        }

        static void HikePut(PropBatch b, Material mat, Mesh mesh, Vector3 pos, Quaternion rot, float scale)
        {
            HikePut(b, mat, mesh, pos, rot, Vector3.one * scale);
        }

        /// <summary>One chunk with a LODGroup: LOD0 / LOD1 batches (same materials) baked into two combined meshes per material.</summary>
        static GameObject HikeBakeLodChunk(string key, Transform parent, PropBatch lod0, PropBatch lod1, bool shadows, float lod0Height, float cullHeight)
        {
            var root = new GameObject(key);
            root.transform.SetParent(parent, false);
            var r0 = new List<Renderer>();
            var r1 = new List<Renderer>();
            foreach (var m in lod0.order)
            {
                var go = Bake(key + "_LOD0_" + m.name, root.transform, lod0.map[m], m, shadows);
                if (go != null) r0.Add(go.GetComponent<Renderer>());
            }
            foreach (var m in lod1.order)
            {
                var go = Bake(key + "_LOD1_" + m.name, root.transform, lod1.map[m], m, false);
                if (go != null) r1.Add(go.GetComponent<Renderer>());
            }
            if (r0.Count == 0) return root;
            var lg = root.AddComponent<LODGroup>();
            lg.SetLODs(new[] { new LOD(lod0Height, r0.ToArray()), new LOD(cullHeight, r1.ToArray()) });
            lg.RecalculateBounds();
            return root;
        }

        /// <summary>Angular sectors around the origin: each sector bakes into its own combined meshes, so the
        /// GPU frustum-culls the parts of a scatter that are behind the player.</summary>
        class HikeSectors
        {
            public readonly PropBatch[] b;
            public HikeSectors(int n)
            {
                b = new PropBatch[n];
                for (int i = 0; i < n; i++) b[i] = new PropBatch();
            }
            public int Index(Vector3 p)
            {
                float a = Mathf.Atan2(p.z, p.x);
                return Mathf.Clamp((int)((a + Mathf.PI) / (2f * Mathf.PI) * b.Length), 0, b.Length - 1);
            }
            public PropBatch At(Vector3 p) { return b[Index(p)]; }
            public void Bake(Transform parent, string name, string key, bool shadows)
            {
                var root = new GameObject(name).transform;
                root.SetParent(parent, false);
                for (int i = 0; i < b.Length; i++)
                    if (b[i].order.Count > 0) BakeProps(b[i], root, name + i, key + i, shadows);
            }
        }

        /// <summary>Yaw that turns the FRONT of a Blender-exported asset toward a point. Measured import mapping:
        /// Blender (x, y, z) -> Unity mesh (x, z, y), so the Blender front (-Y) ends up on local -Z.</summary>
        static Quaternion HikeFace(Vector3 from, Vector3 to)
        {
            return HikeYawTo(from, to) * Quaternion.Euler(0f, 180f, 0f);
        }

        static Quaternion HikeYawTo(Vector3 from, Vector3 to)
        {
            Vector3 d = to - from; d.y = 0f;
            return d.sqrMagnitude < 1e-6f ? Quaternion.identity : Quaternion.LookRotation(d.normalized, Vector3.up);
        }

    }
}
