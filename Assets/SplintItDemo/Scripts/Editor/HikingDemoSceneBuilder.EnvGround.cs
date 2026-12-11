using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace SplintIt.EditorTools
{
    public static partial class HikingDemoSceneBuilder
    {
        const float PaintExtent = 90f;
        const int PaintRes = 2048;
        const float TerrainExtent = 320f;
        const int TerrainCells = 112;
        static readonly Vector2 ClearingCenter = new Vector2(0f, 0.45f);
        const float ClearingRadius = 2.65f;
        static readonly Vector2 FirePos = new Vector2(-3.4f, 5.2f);
        static readonly Vector2 Tent1Pos = new Vector2(5.5f, 6.5f);
        static readonly Vector2 Tent2Pos = new Vector2(-6f, 9f);
        static readonly Vector2 SignPos = new Vector2(3f, 3.4f);

        static Color gA, gB, gDry, gLush, gEdge, dirtA, dirtB, sandC, bedShallow, bedDeep, ashC;

        static Material LE(string name, string hex, float smooth = 0.08f)
        {
            var m = L(name, hex, smooth);
            m.enableInstancing = true;
            return m;
        }

        /// <summary>Lit foliage material with vertex wind sway (SplintIt/FoliageWind). The sway weight comes from
        /// the mesh's vertex colour alpha (SpikeMesh writes 0 at the root, 1 at the tip); vertexWeight = false uses a
        /// constant weight of 1 for parts that ride on a stem tip (flower heads). Falls back to the plain lit
        /// material when the shader or URP is unavailable.</summary>
        static Material WindLE(string name, string hex, float strength, bool vertexWeight = true)
        {
            var sh = UsingSrp ? Shader.Find("SplintIt/FoliageWind") : null;
            if (sh == null) return LE(name, hex, 0.05f);
            var m = Mat("W_" + name, sh, H(hex), 0f);
            m.enableInstancing = true;
            m.SetFloat("_WindStrength", strength);
            m.SetFloat("_UseVertexWeight", vertexWeight ? 1f : 0f);
            m.SetFloat("_Weight", 1f);
            m.SetFloat("_RootShade", vertexWeight ? 0.85f : 1f);
            EditorUtility.SetDirty(m);
            return m;
        }

        static Material CloudMat()
        {
            var m = LE("Cloud", "#FFFFFF", 0f);
            if (m.HasProperty("_EmissionColor"))
            {
                m.SetColor("_EmissionColor", H("#7F8A96"));
                m.EnableKeyword("_EMISSION");
                m.globalIlluminationFlags = MaterialGlobalIlluminationFlags.None;
            }
            EditorUtility.SetDirty(m);
            return m;
        }

        static Material WaterMat(string name, string hex, float alpha, float smooth)
        {
            Color c = H(hex); c.a = alpha;
            var m = Mat("L_" + name, LitShader, c, smooth);
            m.enableInstancing = true;
            if (m.HasProperty("_Mode"))
            {
                m.SetFloat("_Mode", 3f);
                m.SetOverrideTag("RenderType", "Transparent");
                m.SetInt("_SrcBlend", (int)BlendMode.One);
                m.SetInt("_DstBlend", (int)BlendMode.OneMinusSrcAlpha);
                m.SetInt("_ZWrite", 0);
                m.DisableKeyword("_ALPHATEST_ON");
                m.DisableKeyword("_ALPHABLEND_ON");
                m.EnableKeyword("_ALPHAPREMULTIPLY_ON");
            }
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
            if (m.HasProperty("_GlossyReflections")) m.SetFloat("_GlossyReflections", 1f);
            m.renderQueue = (int)RenderQueue.Transparent;
            EditorUtility.SetDirty(m);
            return m;
        }

        static float Smooth(float a, float b, float x)
        {
            float t = Mathf.Clamp01((x - a) / (b - a));
            return t * t * (3f - 2f * t);
        }

        static float Fbm(float x, float z)
        {
            float v = Mathf.PerlinNoise(x, z) * 0.57f + Mathf.PerlinNoise(x * 2.03f + 17.1f, z * 2.03f + 3.3f) * 0.29f + Mathf.PerlinNoise(x * 4.1f + 41.7f, z * 4.1f + 29.9f) * 0.14f;
            return Mathf.Clamp01((v - 0.5f) * 1.6f + 0.5f);
        }

        static float GroundHeight(float x, float z)
        {
            float r = Mathf.Sqrt(x * x + z * z);
            float w = Smooth(13f, 45f, r);
            if (w <= 0f) return 0f;
            float pond = Smooth(8f, 14f, (new Vector2(x, z) - PondCenter).magnitude);
            float trail = Smooth(2.5f, 7f, DistToTrail(new Vector2(x, z)));
            float h = (Fbm(x * 0.022f + 5.3f, z * 0.022f + 1.7f) - 0.35f) * 5.5f + Smooth(60f, 200f, r) * 6f;
            return h * w * pond * Mathf.Lerp(0.35f, 1f, trail);
        }

        static Vector3 OnGround(Vector2 p, float lift = 0f)
        {
            return new Vector3(p.x, GroundHeight(p.x, p.y) + lift, p.y);
        }

        static float DirtMask(Vector2 p, float jag)
        {
            float dClear = (p - ClearingCenter).magnitude + jag * 0.55f;
            float dirt = Smooth(ClearingRadius + 0.35f, ClearingRadius - 0.25f, dClear);
            float dTrail = DistToTrail(p) + jag * 0.35f;
            dirt = Mathf.Max(dirt, Smooth(0.98f, 0.62f, dTrail));
            dirt = Mathf.Max(dirt, Smooth(1.6f, 1.05f, (p - FirePos).magnitude + jag * 0.4f));
            dirt = Mathf.Max(dirt, 0.55f * Smooth(2.2f, 1.4f, (p - Tent1Pos).magnitude + jag * 0.5f));
            dirt = Mathf.Max(dirt, 0.55f * Smooth(2.0f, 1.3f, (p - Tent2Pos).magnitude + jag * 0.5f));
            return dirt;
        }

        static Color GroundPaint(float x, float z)
        {
            Vector2 p = new Vector2(x, z);
            float n1 = Fbm(x * 0.045f + 11.3f, z * 0.045f + 7.1f);
            float n2 = Fbm(x * 0.13f + 3.7f, z * 0.13f + 19.2f);
            Color c = Color.Lerp(gA, gB, n1);
            c = Color.Lerp(c, gDry, Smooth(0.58f, 0.85f, n2) * 0.6f);
            c = Color.Lerp(c, gLush, Smooth(0.42f, 0.15f, n2) * 0.55f);

            float jag = Mathf.PerlinNoise(x * 0.9f + 70f, z * 0.9f + 70f) - 0.5f;
            float dirt = DirtMask(p, jag);
            float rim = Smooth(0.05f, 0.45f, DirtMask(p, jag - 0.6f)) * (1f - dirt);
            c = Color.Lerp(c, gLush, rim * 0.35f);
            Color d = Color.Lerp(dirtA, dirtB, Fbm(x * 0.55f + 5f, z * 0.55f + 9f));
            c = Color.Lerp(c, d, dirt);
            float ash = Smooth(0.7f, 0.35f, (p - FirePos).magnitude + jag * 0.2f);
            c = Color.Lerp(c, ashC, ash * 0.85f);

            float dp = (p - PondCenter).magnitude + jag * 0.5f;
            c = Color.Lerp(c, sandC, Smooth(6.0f, 5.0f, dp));
            Color bed = Color.Lerp(bedShallow, bedDeep, Smooth(4.3f, 1.2f, dp));
            c = Color.Lerp(c, bed, Smooth(4.8f, 4.3f, dp));

            float r = Mathf.Max(Mathf.Abs(x), Mathf.Abs(z));
            c = Color.Lerp(c, gEdge, Smooth(PaintExtent - 24f, PaintExtent - 3f, r));
            return c;
        }

        static Texture2D GroundTexture()
        {
            gA = H("#6F9B48"); gB = H("#88AD55"); gDry = H("#A7B867"); gLush = H("#5B8743");
            gEdge = Color.Lerp(gA, gB, 0.5f);
            dirtA = H("#C9AA7C"); dirtB = H("#B3916A"); sandC = H("#D9C99B");
            bedShallow = H("#A4A27C"); bedDeep = H("#3D6E72"); ashC = H("#5E5550");

            Folder(EnvRenderDir);
            string path = EnvRenderDir + "/T_GroundPaint.png";
            var px = new Color32[PaintRes * PaintRes];
            float step = PaintExtent * 2f / PaintRes;
            for (int y = 0; y < PaintRes; y++)
            {
                float z = -PaintExtent + (y + 0.5f) * step;
                for (int x = 0; x < PaintRes; x++)
                    px[y * PaintRes + x] = GroundPaint(-PaintExtent + (x + 0.5f) * step, z);
            }
            var tex = new Texture2D(PaintRes, PaintRes, TextureFormat.RGB24, false);
            tex.SetPixels32(px);
            File.WriteAllBytes(path, tex.EncodeToPNG());
            Object.DestroyImmediate(tex);
            return ImportEnvTexture(path, TextureWrapMode.Clamp, 2048);
        }

        static Texture2D DetailTexture()
        {
            const int N = 256;
            string path = EnvRenderDir + "/T_GroundDetail.png";
            var px = new Color32[N * N];
            for (int y = 0; y < N; y++)
                for (int x = 0; x < N; x++)
                {
                    float v = PeriodicNoise(x, y, N, 16, 3) * 0.6f + PeriodicNoise(x, y, N, 64, 9) * 0.4f;
                    byte b = (byte)Mathf.Clamp(Mathf.RoundToInt(Mathf.Lerp(112f, 146f, v)), 0, 255);
                    px[y * N + x] = new Color32(b, b, b, 255);
                }
            var tex = new Texture2D(N, N, TextureFormat.RGB24, false);
            tex.SetPixels32(px);
            File.WriteAllBytes(path, tex.EncodeToPNG());
            Object.DestroyImmediate(tex);
            return ImportEnvTexture(path, TextureWrapMode.Repeat, 256);
        }

        static float PeriodicNoise(int x, int y, int size, int cells, int seed)
        {
            float fx = x * (float)cells / size, fy = y * (float)cells / size;
            int x0 = Mathf.FloorToInt(fx), y0 = Mathf.FloorToInt(fy);
            float tx = fx - x0, ty = fy - y0;
            tx = tx * tx * (3f - 2f * tx); ty = ty * ty * (3f - 2f * ty);
            float a = Lattice(x0, y0, cells, seed), b = Lattice(x0 + 1, y0, cells, seed);
            float c = Lattice(x0, y0 + 1, cells, seed), d = Lattice(x0 + 1, y0 + 1, cells, seed);
            return Mathf.Lerp(Mathf.Lerp(a, b, tx), Mathf.Lerp(c, d, tx), ty);
        }

        static float Lattice(int x, int y, int cells, int seed)
        {
            x = ((x % cells) + cells) % cells; y = ((y % cells) + cells) % cells;
            uint h = (uint)(x * 374761393 + y * 668265263 + seed * 1274126177);
            h = (h ^ (h >> 13)) * 1274126177u;
            h ^= h >> 16;
            return (h & 0xFFFF) / 65535f;
        }

        static Texture2D ImportEnvTexture(string path, TextureWrapMode wrap, int maxSize)
        {
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);
            var imp = AssetImporter.GetAtPath(path) as TextureImporter;
            if (imp != null)
            {
                imp.textureType = TextureImporterType.Default;
                imp.sRGBTexture = true;
                imp.mipmapEnabled = true;
                imp.wrapMode = wrap;
                imp.filterMode = FilterMode.Trilinear;
                imp.anisoLevel = 8;
                imp.maxTextureSize = maxSize;
                imp.textureCompression = TextureImporterCompression.CompressedHQ;
                imp.SaveAndReimport();
            }
            return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
        }

        static void BuildGround(Transform env)
        {
            var paint = GroundTexture();
            var detail = DetailTexture();
            var m = LE("GroundPaint", "#FFFFFF", 0.04f);
            foreach (var prop in new[] { "_MainTex", "_BaseMap" })
                if (m.HasProperty(prop)) { m.SetTexture(prop, paint); m.SetTextureScale(prop, Vector2.one); m.SetTextureOffset(prop, Vector2.zero); }
            if (m.HasProperty("_DetailAlbedoMap") && detail != null)
            {
                m.SetTexture("_DetailAlbedoMap", detail);
                m.SetTextureScale("_DetailAlbedoMap", Vector2.one * (PaintExtent * 2f / 2.2f));
                if (m.HasProperty("_DetailAlbedoMapScale")) m.SetFloat("_DetailAlbedoMapScale", 1f);
                if (m.HasProperty("_UVSec")) m.SetFloat("_UVSec", 0f);
                m.EnableKeyword("_DETAIL_MULX2");
            }
            EditorUtility.SetDirty(m);

            int n = TerrainCells + 1;
            var verts = new Vector3[n * n];
            var uvs = new Vector2[n * n];
            for (int j = 0; j < n; j++)
                for (int i = 0; i < n; i++)
                {
                    float u = i / (float)TerrainCells, v = j / (float)TerrainCells;
                    float x = Warp(u) * TerrainExtent, z = Warp(v) * TerrainExtent;
                    verts[j * n + i] = new Vector3(x, GroundHeight(x, z), z);
                    uvs[j * n + i] = new Vector2((x + PaintExtent) / (2f * PaintExtent), (z + PaintExtent) / (2f * PaintExtent));
                }
            var tris = new int[TerrainCells * TerrainCells * 6];
            int k = 0;
            for (int j = 0; j < TerrainCells; j++)
                for (int i = 0; i < TerrainCells; i++)
                {
                    int a = j * n + i, b = a + 1, c = a + n, d = c + 1;
                    tris[k++] = a; tris[k++] = c; tris[k++] = b;
                    tris[k++] = b; tris[k++] = c; tris[k++] = d;
                }
            var mesh = new Mesh { indexFormat = IndexFormat.UInt32 };
            mesh.vertices = verts;
            mesh.uv = uvs;
            mesh.triangles = tris;
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            Save("EnvTerrain", mesh);

            var go = MeshObj("Ground", mesh, env, Vector3.zero, Vector3.one, m, Quaternion.identity, false);
            var col = go.AddComponent<BoxCollider>();
            col.center = new Vector3(0f, -0.1f, 0f);
            col.size = new Vector3(300f, 0.2f, 300f);
        }

        // ------------------------------------------------------------------ hiking ground v2 (SplintIt/HikingGround)

        const int HikePaintRes = 1024;

        /// <summary>Painted colour (RGB) + "dirt" mask (A, selects the trail-dirt detail map in SplintIt/HikingGround).
        /// Sunny stylised meadow greens, worn trail centre with patchy trodden edges, clearing, fire ash, pond shore.</summary>
        static Color HikePaint(float x, float z)
        {
            Vector2 p = new Vector2(x, z);
            float n1 = Fbm(x * 0.035f + 11.3f, z * 0.035f + 7.1f);
            float n2 = Fbm(x * 0.11f + 3.7f, z * 0.11f + 19.2f);
            float n3 = Fbm(x * 0.6f + 31.7f, z * 0.6f + 5.9f);
            Color c = Color.Lerp(H("#6E9A3E"), H("#8FB04A"), n1);
            c = Color.Lerp(c, H("#B6B258"), Smooth(0.6f, 0.86f, n2) * 0.55f);        // sun-dried meadow patches
            c = Color.Lerp(c, H("#557F38"), Smooth(0.42f, 0.14f, n2) * 0.6f);        // lush hollows
            c = Color.Lerp(c, H("#7C9446"), Smooth(0.55f, 0.75f, n3) * 0.18f);      // small-scale mottling

            // forest floor (needles) in the tree ring, fading out toward the clearing
            float r = p.magnitude;
            float forest = Smooth(10f, 18f, r) * Smooth(0.35f, 0.65f, Fbm(x * 0.05f + 71f, z * 0.05f + 13f)) * 0.45f;
            c = Color.Lerp(c, H("#7A7A44"), forest);

            float jag = Mathf.PerlinNoise(x * 0.9f + 70f, z * 0.9f + 70f) - 0.5f;
            float jag2 = Mathf.PerlinNoise(x * 2.7f + 13f, z * 2.7f + 41f) - 0.5f;
            float dTrail = DistToTrail(p);
            float trail = Smooth(0.95f, 0.5f, dTrail + jag * 0.4f + jag2 * 0.18f);
            float worn = Smooth(1.75f, 0.85f, dTrail + jag * 0.9f) * Smooth(0.35f, 0.62f, n3);     // trodden, patchy edge
            float clear = Smooth(ClearingRadius + 0.45f, ClearingRadius - 0.35f, (p - ClearingCenter).magnitude + jag * 0.7f + jag2 * 0.25f);
            float clearWorn = Smooth(ClearingRadius + 1.4f, ClearingRadius + 0.2f, (p - ClearingCenter).magnitude + jag * 1.2f) * Smooth(0.3f, 0.6f, n3);
            float fire = Smooth(1.7f, 1.05f, (p - FirePos).magnitude + jag * 0.4f);
            float tents = Mathf.Max(0.6f * Smooth(2.3f, 1.4f, (p - Tent1Pos).magnitude + jag * 0.6f), 0.6f * Smooth(2.1f, 1.3f, (p - Tent2Pos).magnitude + jag * 0.6f));
            float dirt = Mathf.Max(Mathf.Max(trail, clear), Mathf.Max(fire, tents));
            float wear = Mathf.Max(worn, clearWorn) * (1f - dirt);

            Color dirtC = Color.Lerp(H("#B8946A"), H("#9C7A57"), Fbm(x * 0.5f + 5f, z * 0.5f + 9f));
            dirtC = Color.Lerp(dirtC, H("#CBB088"), Smooth(0.25f, 0.0f, dTrail) * 0.35f);   // packed trail centre is paler
            c = Color.Lerp(c, H("#A3A066"), wear * 0.75f);
            c = Color.Lerp(c, dirtC, dirt);
            float ash = Smooth(0.75f, 0.35f, (p - FirePos).magnitude + jag * 0.2f);
            c = Color.Lerp(c, H("#5A524C"), ash * 0.85f);

            float dp = (p - PondCenter).magnitude + jag * 0.5f;
            float shore = Smooth(6.1f, 5.0f, dp);
            c = Color.Lerp(c, H("#D3C394"), shore);
            c = Color.Lerp(c, Color.Lerp(H("#A4A27C"), H("#3D6E72"), Smooth(4.3f, 1.2f, dp)), Smooth(4.8f, 4.3f, dp));

            float edge = Mathf.Max(Mathf.Abs(x), Mathf.Abs(z));
            c = Color.Lerp(c, H("#7DA445"), Smooth(PaintExtent - 24f, PaintExtent - 3f, edge));
            c.a = Mathf.Clamp01(Mathf.Max(dirt, Mathf.Max(wear * 0.55f, shore * 0.8f)) * (1f - Smooth(PaintExtent - 24f, PaintExtent - 3f, edge)));
            return c;
        }

        static Texture2D HikeGroundPaintTexture()
        {
            Folder(HikeTex);
            string path = HikeTex + "/T_HikeGroundPaint.png";
            int N = HikePaintRes;
            var px = new Color32[N * N];
            float step = PaintExtent * 2f / N;
            for (int y = 0; y < N; y++)
            {
                float z = -PaintExtent + (y + 0.5f) * step;
                for (int x = 0; x < N; x++)
                    px[y * N + x] = HikePaint(-PaintExtent + (x + 0.5f) * step, z);
            }
            var tex = new Texture2D(N, N, TextureFormat.RGBA32, false);
            tex.SetPixels32(px);
            File.WriteAllBytes(path, tex.EncodeToPNG());
            Object.DestroyImmediate(tex);
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);
            return HikeTexture("T_HikeGroundPaint.png", 1024, false, false, true);
        }

        static Mesh HikeTerrainMesh()
        {
            int n = TerrainCells + 1;
            var verts = new Vector3[n * n];
            var uvs = new Vector2[n * n];
            for (int j = 0; j < n; j++)
                for (int i = 0; i < n; i++)
                {
                    float u = i / (float)TerrainCells, v = j / (float)TerrainCells;
                    float x = Warp(u) * TerrainExtent, z = Warp(v) * TerrainExtent;
                    verts[j * n + i] = new Vector3(x, GroundHeight(x, z), z);
                    uvs[j * n + i] = new Vector2((x + PaintExtent) / (2f * PaintExtent), (z + PaintExtent) / (2f * PaintExtent));
                }
            var tris = new int[TerrainCells * TerrainCells * 6];
            int k = 0;
            for (int j = 0; j < TerrainCells; j++)
                for (int i = 0; i < TerrainCells; i++)
                {
                    int a = j * n + i, b = a + 1, c = a + n, d = c + 1;
                    tris[k++] = a; tris[k++] = c; tris[k++] = b;
                    tris[k++] = b; tris[k++] = c; tris[k++] = d;
                }
            var mesh = new Mesh { indexFormat = IndexFormat.UInt32 };
            mesh.vertices = verts;
            mesh.uv = uvs;
            mesh.triangles = tris;
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return Save("EnvTerrain", mesh);
        }

        /// <summary>Hiking terrain on SplintIt/HikingGround (paint + grass / trail detail maps). Falls back to the
        /// original lit ground when the shader or the detail textures are unavailable.</summary>
        static void BuildHikingGround(Transform env)
        {
            var sh = HikeShader("SplintIt/HikingGround");
            var grass = HikeTexture("T_GroundDetail_Grass.png", 512, true);
            var dirt = HikeTexture("T_GroundDetail_Dirt.png", 512, true);
            if (sh == null || grass == null || dirt == null) { BuildGround(env); return; }
            var paint = HikeGroundPaintTexture();
            var m = HikeMaterial("M_HikeGround", sh);
            HikeSetBaseMap(m, paint, Color.white);
            m.SetTexture("_GrassDetail", grass);
            m.SetTexture("_DirtDetail", dirt);
            m.SetFloat("_GrassTiling", 1.7f);
            m.SetFloat("_DirtTiling", 1.4f);
            m.SetFloat("_DetailStrength", 0.85f);
            m.SetFloat("_DetailFade", 40f);
            m.SetFloat("_Wrap", 0.1f);
            m.SetColor("_ShadowTint", H("#C7D3EE"));

            var go = MeshObj("Ground", HikeTerrainMesh(), env, Vector3.zero, Vector3.one, m, Quaternion.identity, false);
            var col = go.AddComponent<BoxCollider>();
            col.center = new Vector3(0f, -0.1f, 0f);
            col.size = new Vector3(300f, 0.2f, 300f);
        }

        static float Warp(float u)
        {
            float s = u * 2f - 1f;
            return Mathf.Sign(s) * Mathf.Pow(Mathf.Abs(s), 1.6f);
        }

        static Mesh SpikeMesh(string key, int blades, float minH, float maxH, float width, float spread, int seed, float leanMax = 0.45f)
        {
            Mesh cached;
            if (meshes.TryGetValue(key, out cached)) return cached;
            var r = new System.Random(seed);
            var v = new List<Vector3>();
            var nrm = new List<Vector3>();
            var col = new List<Color>();
            var t = new List<int>();
            for (int b = 0; b < blades; b++)
            {
                float ang = (float)r.NextDouble() * Mathf.PI * 2f;
                float off = (float)r.NextDouble() * spread;
                Vector3 c = new Vector3(Mathf.Cos(ang) * off, 0f, Mathf.Sin(ang) * off);
                float h = Mathf.Lerp(minH, maxH, (float)r.NextDouble());
                Vector3 lean = new Vector3(Mathf.Cos(ang), 0f, Mathf.Sin(ang)) * h * Mathf.Lerp(leanMax * 0.2f, leanMax, (float)r.NextDouble());
                float rot = (float)r.NextDouble() * Mathf.PI * 2f;
                int s = v.Count;
                for (int q = 0; q < 3; q++)
                {
                    float a = rot + q * Mathf.PI * 2f / 3f;
                    v.Add(c + new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a)) * width);
                    nrm.Add(Vector3.up);
                    col.Add(new Color(1f, 1f, 1f, 0f));      // root: no sway
                }
                v.Add(c + lean + Vector3.up * h);
                nrm.Add(Vector3.up);
                col.Add(new Color(1f, 1f, 1f, h / Mathf.Max(1e-4f, maxH)));   // tip: full sway for the tallest blade
                t.AddRange(new[] { s, s + 3, s + 1, s + 1, s + 3, s + 2, s + 2, s + 3, s });
            }
            var m = new Mesh();
            m.SetVertices(v);
            m.SetNormals(nrm);
            m.SetColors(col);
            m.SetTriangles(t, 0);
            m.RecalculateBounds();
            return Save(key, m);
        }

        class EnvBatch
        {
            public readonly List<CombineInstance> Parts = new List<CombineInstance>();
            public void Add(Mesh mesh, Vector3 pos, Quaternion rot, Vector3 scale)
            {
                Parts.Add(new CombineInstance { mesh = mesh, transform = Matrix4x4.TRS(pos, rot, scale) });
            }
        }

        static GameObject Bake(string key, Transform parent, EnvBatch batch, Material mat, bool shadows)
        {
            if (batch.Parts.Count == 0) return null;
            var mesh = new Mesh { indexFormat = IndexFormat.UInt32 };
            mesh.CombineMeshes(batch.Parts.ToArray(), true, true);
            mesh.RecalculateBounds();
            Save(key, mesh);
            var go = MeshObj(key, mesh, parent, Vector3.zero, Vector3.one, mat, Quaternion.identity, shadows);
            return go;
        }

        static bool GroundCoverSpot(Vector2 p, float pad)
        {
            if (DirtMask(p, 0f) > 0.05f) return false;
            if ((p - ClearingCenter).magnitude < ClearingRadius + 0.25f + pad) return false;
            if ((p - PondCenter).magnitude < 5.4f + pad) return false;
            if ((p - FirePos).magnitude < 1.9f + pad) return false;
            if ((p - Tent1Pos).magnitude < 2.2f + pad) return false;
            if ((p - Tent2Pos).magnitude < 2.0f + pad) return false;
            if ((p - SignPos).magnitude < 0.35f) return false;
            return true;
        }

        static void BuildGroundCover(Transform env)
        {
            var r = new System.Random(4242);
            System.Func<float, float, float> R = (a, b) => a + (float)r.NextDouble() * (b - a);
            var root = new GameObject("GroundCover").transform;
            root.SetParent(env, false);

            Mesh[] tufts = { SpikeMesh("EnvTuft0", 6, 0.1f, 0.2f, 0.016f, 0.07f, 11), SpikeMesh("EnvTuft1", 8, 0.08f, 0.16f, 0.014f, 0.09f, 12), SpikeMesh("EnvTuft2", 5, 0.14f, 0.26f, 0.018f, 0.05f, 13) };
            Mesh reed = SpikeMesh("EnvReed", 7, 0.45f, 0.85f, 0.02f, 0.12f, 21);
            Mesh stem = SpikeMesh("EnvStem", 1, 1f, 1f, 0.006f, 0f, 31, 0f);
            Mesh head = Cone("EnvFlowerHead", 5, 1f, 0.35f, 0f);
            Mesh pebble = Ico(2);

            // grass split into 4 quadrants so the off-screen half is culled
            var grassA = new[] { new EnvBatch(), new EnvBatch(), new EnvBatch(), new EnvBatch() };
            var grassB = new[] { new EnvBatch(), new EnvBatch(), new EnvBatch(), new EnvBatch() };
            var reeds = new EnvBatch();
            var stems = new EnvBatch(); var centers = new EnvBatch();
            var petals = new[] { new EnvBatch(), new EnvBatch(), new EnvBatch(), new EnvBatch() };
            var pebA = new EnvBatch(); var pebB = new EnvBatch();

            int placed = 0, guard = 0;
            while (placed < 1100 && guard++ < 16000)
            {
                Vector2 p = new Vector2(R(-34f, 34f), R(-30f, 38f));
                float edge = Mathf.Min((p - ClearingCenter).magnitude - ClearingRadius, DistToTrail(p) - 0.9f);
                float keep = edge < 2.5f ? 0.95f : Mathf.Lerp(0.6f, 0.18f, Mathf.Clamp01(p.magnitude / 34f));
                if (r.NextDouble() > keep) continue;
                if (!GroundCoverSpot(p, 0f)) continue;
                float s = R(0.8f, 1.5f);
                int quad = (p.x >= 0f ? 1 : 0) + (p.y >= 0f ? 2 : 0);
                var b = r.NextDouble() < 0.55 ? grassA[quad] : grassB[quad];
                b.Add(tufts[r.Next(tufts.Length)], OnGround(p, -0.01f), Quaternion.Euler(0, R(0, 360), 0), new Vector3(s, s * R(0.85f, 1.25f), s));
                placed++;
            }

            for (int i = 0; i < 40; i++)
            {
                float a = R(0f, Mathf.PI * 2f), d = R(4.6f, 5.6f);
                Vector2 p = PondCenter + new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * d;
                if (p.magnitude < 6f) continue;
                float s = R(0.8f, 1.3f);
                reeds.Add(reed, OnGround(p, -0.02f), Quaternion.Euler(0, R(0, 360), 0), Vector3.one * s);
            }

            int clusters = 0; guard = 0;
            while (clusters < 34 && guard++ < 600)
            {
                Vector2 c = new Vector2(R(-28f, 28f), R(-24f, 34f));
                if (!GroundCoverSpot(c, 0.6f)) continue;
                int colIdx = r.Next(petals.Length);
                int count = r.Next(4, 10);
                for (int f = 0; f < count; f++)
                {
                    Vector2 p = c + new Vector2(R(-0.8f, 0.8f), R(-0.8f, 0.8f));
                    if (!GroundCoverSpot(p, 0f)) continue;
                    float h = R(0.12f, 0.24f);
                    Vector3 basePos = OnGround(p, -0.01f);
                    stems.Add(stem, basePos, Quaternion.identity, new Vector3(1f, h, 1f));
                    float hs = R(0.035f, 0.055f);
                    Quaternion tilt = Quaternion.Euler(R(-12f, 12f), R(0, 360), R(-12f, 12f));
                    petals[colIdx].Add(head, basePos + Vector3.up * h, tilt, new Vector3(hs, hs, hs));
                    centers.Add(pebble, basePos + Vector3.up * (h + hs * 0.3f), Quaternion.identity, Vector3.one * hs * 0.32f);
                }
                clusters++;
            }

            for (int i = 0; i < Trail.Length - 1; i++)
            {
                Vector2 a = Trail[i], b = Trail[i + 1], dir = (b - a).normalized, side = new Vector2(dir.y, -dir.x);
                float len = (b - a).magnitude;
                for (float t = 0f; t < len; t += 0.55f)
                {
                    if (r.NextDouble() < 0.45) continue;
                    float sgn = r.NextDouble() < 0.5 ? -1f : 1f;
                    Vector2 p = a + dir * t + side * sgn * R(0.85f, 1.25f);
                    if (p.magnitude < 5f) continue;
                    if (p.magnitude > 45f) continue;
                    float s = R(0.07f, 0.17f);
                    var batch = r.NextDouble() < 0.6 ? pebA : pebB;
                    batch.Add(pebble, OnGround(p, s * 0.05f), Quaternion.Euler(R(0, 360), R(0, 360), R(0, 360)), new Vector3(s, s * R(0.5f, 0.8f), s * R(0.8f, 1.2f)));
                }
            }
            // wind: grass/reeds/stems sway by their tip vertex colours; flower heads and centres sit on stem tips
            // (weight 1) with the stems' strength, so heads stay attached to the stems while they move
            const float StemWind = 0.02f;
            for (int qd = 0; qd < 4; qd++)
            {
                Bake("EnvGrassA" + qd, root, grassA[qd], WindLE("EnvGrassA", "#6E9A46", 0.025f), false);
                Bake("EnvGrassB" + qd, root, grassB[qd], WindLE("EnvGrassB", "#84AC52", 0.025f), false);
            }
            Bake("EnvReeds", root, reeds, WindLE("EnvReeds", "#6C8F46", 0.06f), false);
            Bake("EnvStems", root, stems, WindLE("EnvStem", "#5E8C42", StemWind), false);
            Bake("EnvFlowerCenters", root, centers, WindLE("EnvFlowerCenter", "#EDB23A", StemWind, false), false);
            string[] petalHex = { "#F3EFE4", "#F0D366", "#E7A3BB", "#B8A3DE" };
            for (int i = 0; i < petals.Length; i++)
                Bake("EnvPetals" + i, root, petals[i], WindLE("EnvPetal" + i, petalHex[i], StemWind, false), false);
            Bake("EnvPebblesA", root, pebA, LE("EnvPebbleA", "#958F85", 0.1f), false);
            Bake("EnvPebblesB", root, pebB, LE("EnvPebbleB", "#7C776F", 0.1f), false);
        }

        static void BuildForestBelt(Transform env)
        {
            var r = new System.Random(777);
            System.Func<float, float, float> R = (a, b) => a + (float)r.NextDouble() * (b - a);
            var root = new GameObject("ForestBelt").transform;
            root.SetParent(env, false);
            Mesh cone = Cone("PineCone", 7, 1f, 1.6f, 0.05f);
            var dark = new EnvBatch(); var mid = new EnvBatch(); var round = new EnvBatch(); var trunks = new EnvBatch();
            Mesh trunk = Cone("EnvTrunkCone", 5, 1f, 1f, 0f);
            int placed = 0, guard = 0;
            while (placed < 190 && guard++ < 4000)
            {
                float a = R(0f, Mathf.PI * 2f), d = R(40f, 74f);
                Vector2 p = new Vector2(Mathf.Cos(a) * d, Mathf.Sin(a) * d);
                if (DistToTrail(p) < 4.5f) continue;
                if ((p - PondCenter).magnitude < 9f) continue;
                Vector3 g = OnGround(p, -0.1f);
                float s = R(1.6f, 3.2f);
                Quaternion yaw = Quaternion.Euler(0, R(0, 360), 0);
                if (r.NextDouble() < 0.78)
                {
                    var b = r.NextDouble() < 0.5 ? dark : mid;
                    trunks.Add(trunk, g, yaw, new Vector3(0.22f * s, 1.2f * s, 0.22f * s));
                    b.Add(cone, g + Vector3.up * 0.7f * s, yaw, Vector3.one * 1.15f * s);
                    b.Add(cone, g + Vector3.up * 1.55f * s, yaw, Vector3.one * 0.85f * s);
                    b.Add(cone, g + Vector3.up * 2.25f * s, yaw, Vector3.one * 0.6f * s);
                }
                else
                {
                    trunks.Add(trunk, g, yaw, new Vector3(0.25f * s, 1.9f * s, 0.25f * s));
                    round.Add(Ico(1 + r.Next(3)), g + Vector3.up * 2.2f * s, yaw, new Vector3(1.5f * s, 1.3f * s, 1.5f * s));
                }
                placed++;
            }
            Bake("EnvForestDark", root, dark, LE("EnvForestDark", "#3F6E50", 0.04f), false);
            Bake("EnvForestMid", root, mid, LE("EnvForestMid", "#4F7F58", 0.04f), false);
            Bake("EnvForestRound", root, round, LE("EnvForestRound", "#6D9A58", 0.04f), false);
            Bake("EnvForestTrunks", root, trunks, LE("EnvForestTrunk", "#6E513C", 0.04f), false);
        }

        static Mesh BlobDisc(string key, int seg, float wobble, int seed)
        {
            Mesh cached;
            if (meshes.TryGetValue(key, out cached)) return cached;
            var r = new System.Random(seed);
            var v = new List<Vector3> { Vector3.zero };
            var t = new List<int>();
            for (int i = 0; i < seg; i++)
            {
                float a = i * Mathf.PI * 2f / seg;
                float rad = 1f + ((float)r.NextDouble() * 2f - 1f) * wobble;
                v.Add(new Vector3(Mathf.Cos(a) * rad, 0f, Mathf.Sin(a) * rad));
            }
            for (int i = 0; i < seg; i++) t.AddRange(new[] { 0, 1 + (i + 1) % seg, 1 + i });
            var m = new Mesh();
            m.SetVertices(v);
            var n = new List<Vector3>();
            for (int i = 0; i < v.Count; i++) n.Add(Vector3.up);
            m.SetNormals(n);
            m.SetTriangles(t, 0);
            m.RecalculateBounds();
            return Save(key, m);
        }

        static Mesh TentMesh()
        {
            Mesh cached;
            if (meshes.TryGetValue("EnvTent", out cached)) return cached;
            float w = 0.85f, h = 1.15f, l = 1.05f;
            var v = new[]
            {
                new Vector3(-w, 0, -l), new Vector3(w, 0, -l), new Vector3(0, h, -l * 0.9f),
                new Vector3(-w, 0, l), new Vector3(w, 0, l), new Vector3(0, h, l * 0.9f)
            };
            int[] f = { 0, 2, 1, 3, 4, 5, 0, 3, 5, 0, 5, 2, 1, 2, 5, 1, 5, 4 };
            return Save("EnvTent", Flat(v, f, new Vector3(0, h * 0.35f, 0), 0f, 5));
        }

        static void Tent(Transform env, string name, Vector2 p, float yaw, float scale, Material body, Material door)
        {
            var t = new GameObject(name).transform;
            t.SetParent(env, false);
            t.position = OnGround(p);
            t.rotation = Quaternion.Euler(0, yaw, 0);
            t.localScale = Vector3.one * scale;
            MeshObj("Body", TentMesh(), t, Vector3.zero, Vector3.one, body, Quaternion.identity);
            var dv = new[] { new Vector3(-0.38f, 0f, 0f), new Vector3(0.38f, 0f, 0f), new Vector3(0f, 0.78f, 0f) };
            Mesh doorMesh;
            if (!meshes.TryGetValue("EnvTentDoor", out doorMesh))
            {
                doorMesh = new Mesh();
                doorMesh.SetVertices(new List<Vector3>(dv));
                doorMesh.SetTriangles(new[] { 0, 2, 1 }, 0);
                doorMesh.RecalculateNormals();
                doorMesh.RecalculateBounds();
                Save("EnvTentDoor", doorMesh);
            }
            MeshObj("Door", doorMesh, t, new Vector3(0f, 0.01f, -1.06f), Vector3.one, door, Quaternion.Euler(5f, 0f, 0f), false);
            Prim(PrimitiveType.Cylinder, "Pole", t, new Vector3(0f, 0.62f, -1.02f), new Vector3(0.025f, 0.62f, 0.025f), LE("EnvTentPole", "#5C4636"), false);
        }
    }
}
