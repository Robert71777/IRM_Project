using System.Collections.Generic;
using System.IO;
using TMPro;
using Unity.XR.CoreUtils;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.XR.Interaction.Toolkit;
using UnityEngine.XR.Interaction.Toolkit.Locomotion;
using UnityEngine.XR.Interaction.Toolkit.Locomotion.Comfort;
using UnityEngine.XR.Interaction.Toolkit.Locomotion.Movement;
using UnityEngine.XR.Interaction.Toolkit.Locomotion.Turning;
using UnityEngine.XR.Interaction.Toolkit.UI;

namespace SplintIt.EditorTools
{
    /// <summary>
    /// Menu: SplintIt > Build Hiking Demo Scene
    /// Builds the whole demo scene from code: colourful low-poly landscape, GRAY placeholder NPC, items,
    /// placement zones, VR UI boards and all component wiring. Re-run any time to regenerate the scene.
    /// Layout numbers are constants below (1 unit = 1 m): tune them after testing reach in the headset.
    /// </summary>
    public static partial class HikingDemoSceneBuilder
    {
        const string Root = "Assets/SplintItDemo";
        static readonly Vector3 PlayerHead = new Vector3(0f, 1.5f, 0f);

        // ---- layout (world metres; the player stands at the origin facing +Z) ----
        const float TableTop = 0.85f;
        static readonly Vector3 NpcPos = new Vector3(0.26f, 0f, 0.85f);        // NPC faces the player (root is rotated 180 deg)
        static readonly Vector3 ArmLocal = new Vector3(0.26f, 1.0f, 0.15f);    // forearm centre in NPC space
        static readonly Vector2 SuppliesCenter = new Vector2(-0.84f, 0.175f);  // x,z
        static readonly Vector2 SuppliesSize = new Vector2(0.92f, 0.55f);
        static readonly Vector2 PrepCenter = new Vector2(0.62f, 0.30f);
        static readonly Vector2 PrepSize = new Vector2(0.70f, 0.50f);

        static System.Random rng;
        static readonly Dictionary<string, Material> mats = new Dictionary<string, Material>();
        static readonly Dictionary<string, Mesh> meshes = new Dictionary<string, Mesh>();

        // ------------------------------------------------------------------ entry point

        [MenuItem("SplintIt/Build Hiking Demo Scene")]
        public static void Build()
        {
            BuildScenario(HikingScenario());
        }

        // ------------------------------------------------------------------ helpers

        static void Folder(string path)
        {
            if (AssetDatabase.IsValidFolder(path)) return;
            string parent = System.IO.Path.GetDirectoryName(path).Replace('\\', '/');
            Folder(parent);
            AssetDatabase.CreateFolder(parent, System.IO.Path.GetFileName(path));
        }

        static float Rf(float a, float b) { return a + (float)rng.NextDouble() * (b - a); }
        static Color H(string hex) { Color c; ColorUtility.TryParseHtmlString(hex, out c); return c; }

        // URP shaders render magenta when no URP pipeline asset is active, so pick by the ACTIVE pipeline.
        static bool UsingSrp { get { return UnityEngine.Rendering.GraphicsSettings.currentRenderPipeline != null; } }
        static Shader LitShader { get { return (UsingSrp ? Shader.Find("Universal Render Pipeline/Lit") : null) ?? Shader.Find("Standard"); } }
        static Shader UnlitShader { get { return (UsingSrp ? Shader.Find("Universal Render Pipeline/Unlit") : null) ?? Shader.Find("Unlit/Color"); } }
        

        static Material Mat(string name, Shader shader, Color c, float smooth)
        {
            Material m;
            if (mats.TryGetValue(name, out m)) return m;
            string path = Root + "/Materials/" + name + ".mat";
            m = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (m == null) { m = new Material(shader); AssetDatabase.CreateAsset(m, path); }
            m.shader = shader;
            if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", c);
            if (m.HasProperty("_Color")) m.SetColor("_Color", c);
            if (m.HasProperty("_Smoothness")) m.SetFloat("_Smoothness", smooth);
            if (m.HasProperty("_Glossiness")) m.SetFloat("_Glossiness", smooth);
            if (m.HasProperty("_Metallic")) m.SetFloat("_Metallic", 0f);
            EditorUtility.SetDirty(m);
            mats[name] = m;
            return m;
        }

        /// <summary>Lit material (soft, matte, colourful).</summary>
        static Material L(string name, string hex, float smooth = 0.12f) { return Mat("L_" + name, LitShader, H(hex), smooth); }
        /// <summary>Unlit material for guidance outlines, flames, markers.</summary>
        static Material U(string name, string hex) { return Mat("U_" + name, UnlitShader, H(hex), 0f); }

        static GameObject Prim(PrimitiveType type, string name, Transform parent, Vector3 localPos, Vector3 scale, Material mat, bool collider = true)
        {
            var go = GameObject.CreatePrimitive(type);
            go.name = name;
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            go.transform.localScale = scale;
            go.GetComponent<Renderer>().sharedMaterial = mat;
            if (!collider) Object.DestroyImmediate(go.GetComponent<Collider>());
            return go;
        }

        static GameObject MeshObj(string name, Mesh mesh, Transform parent, Vector3 localPos, Vector3 scale, Material mat, Quaternion rot, bool shadows = true)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            go.transform.localRotation = rot;
            go.transform.localScale = scale;
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var r = go.AddComponent<MeshRenderer>();
            r.sharedMaterial = mat;
            if (!shadows) r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            return go;
        }

        // ---- low-poly meshes: flat-shaded icosahedron blobs and cones ----

        static Mesh Flat(Vector3[] src, int[] tris, Vector3 center, float jitter, int seed)
        {
            var r = new System.Random(seed);
            var v = (Vector3[])src.Clone();
            if (jitter > 0f)
                for (int i = 0; i < v.Length; i++)
                    v[i] += new Vector3((float)r.NextDouble() * 2 - 1, (float)r.NextDouble() * 2 - 1, (float)r.NextDouble() * 2 - 1) * jitter;

            var verts = new List<Vector3>();
            var idx = new List<int>();
            for (int t = 0; t < tris.Length; t += 3)
            {
                Vector3 a = v[tris[t]], b = v[tris[t + 1]], c = v[tris[t + 2]];
                Vector3 n = Vector3.Cross(b - a, c - a);
                if (Vector3.Dot(n, (a + b + c) / 3f - center) < 0f) { Vector3 tmp = b; b = c; c = tmp; }   // make faces point outward
                int s = verts.Count;
                verts.Add(a); verts.Add(b); verts.Add(c);
                idx.Add(s); idx.Add(s + 1); idx.Add(s + 2);
            }
            var m = new Mesh();
            m.SetVertices(verts);
            m.SetTriangles(idx, 0);
            m.RecalculateNormals();
            m.RecalculateBounds();
            return m;
        }

        static Mesh Save(string key, Mesh m)
        {
            m.name = key;
            Folder(Root + "/" + meshDir);
            string path = Root + "/" + meshDir + "/" + key + ".asset";
            AssetDatabase.DeleteAsset(path);
            AssetDatabase.CreateAsset(m, path);
            meshes[key] = m;
            return m;
        }

        static Mesh Ico(int variant)
        {
            string key = "Ico" + variant;
            Mesh m;
            if (meshes.TryGetValue(key, out m)) return m;
            float t = (1f + Mathf.Sqrt(5f)) / 2f;
            var v = new[]
            {
                new Vector3(-1, t, 0), new Vector3(1, t, 0), new Vector3(-1, -t, 0), new Vector3(1, -t, 0),
                new Vector3(0, -1, t), new Vector3(0, 1, t), new Vector3(0, -1, -t), new Vector3(0, 1, -t),
                new Vector3(t, 0, -1), new Vector3(t, 0, 1), new Vector3(-t, 0, -1), new Vector3(-t, 0, 1)
            };
            for (int i = 0; i < v.Length; i++) v[i] = v[i].normalized;
            int[] f =
            {
                0,11,5, 0,5,1, 0,1,7, 0,7,10, 0,10,11, 1,5,9, 5,11,4, 11,10,2, 10,7,6, 7,1,8,
                3,9,4, 3,4,2, 3,2,6, 3,6,8, 3,8,9, 4,9,5, 2,4,11, 6,2,10, 8,6,7, 9,8,1
            };
            return Save(key, Flat(v, f, Vector3.zero, variant == 0 ? 0f : 0.12f, 100 + variant));
        }

        /// <summary>Cone with base on y=0 and apex at y=h. segments=4 gives a pyramid (tent).</summary>
        static Mesh Cone(string key, int seg, float r, float h, float jitter)
        {
            Mesh m;
            if (meshes.TryGetValue(key, out m)) return m;
            var v = new Vector3[seg + 2];
            v[0] = new Vector3(0, h, 0);
            v[1] = Vector3.zero;
            for (int i = 0; i < seg; i++)
            {
                float a = i * Mathf.PI * 2f / seg;
                v[2 + i] = new Vector3(Mathf.Cos(a) * r, 0f, Mathf.Sin(a) * r);
            }
            var tris = new List<int>();
            for (int i = 0; i < seg; i++)
            {
                int a = 2 + i, b = 2 + (i + 1) % seg;
                tris.AddRange(new[] { 0, a, b });
                tris.AddRange(new[] { 1, b, a });
            }
            return Save(key, Flat(v, tris.ToArray(), new Vector3(0, h * 0.3f, 0), jitter, key.GetHashCode()));
        }

        static void AddToBuildSettings(string path, string[] after)
        {
            var list = new List<EditorBuildSettingsScene>(EditorBuildSettings.scenes);
            if (list.Exists(s => s.path == path)) return;
            int at = -1;
            foreach (var a in after)
            {
                int i = list.FindIndex(s => s.path == a);
                if (i > at) at = i;
            }
            list.Insert(at < 0 ? list.Count : at + 1, new EditorBuildSettingsScene(path, true));
            EditorBuildSettings.scenes = list.ToArray();
        }

        static void AddToBuildSettings(string path)
        {
            var list = new List<EditorBuildSettingsScene>(EditorBuildSettings.scenes);
            if (list.Exists(s => s.path == path)) return;
            list.Insert(0, new EditorBuildSettingsScene(path, true));
            EditorBuildSettings.scenes = list.ToArray();
        }

        static void BuildLighting(Transform parent)
        {
            var go = new GameObject("Sun");
            go.transform.SetParent(parent, false);
            go.transform.rotation = Quaternion.Euler(SunPitch, SunYaw, 0f);
            var l = go.AddComponent<Light>();
            l.type = LightType.Directional;
            l.color = H(SunHex);
            l.intensity = 1.2f;
            l.shadows = LightShadows.Soft;
            l.shadowStrength = 0.7f;
            l.shadowBias = 0.03f;
            l.shadowNormalBias = 0.25f;
            RenderSettings.sun = l;

            RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = H("#A9C2DC");
            RenderSettings.ambientEquatorColor = H("#C9CDB4");
            RenderSettings.ambientGroundColor = H("#7C8461");
            RenderSettings.fog = true;
            RenderSettings.fogMode = FogMode.Linear;
            RenderSettings.fogColor = H(SkyHorizonHex);
            RenderSettings.fogStartDistance = 22f;
            RenderSettings.fogEndDistance = 430f;
            RenderSettings.defaultReflectionMode = UnityEngine.Rendering.DefaultReflectionMode.Skybox;
            RenderSettings.reflectionIntensity = 0.7f;

            var sky = BuildSkyMaterial(go.transform.forward);
            if (sky != null) RenderSettings.skybox = sky;
        }

        static readonly Vector2[] Trail =
        {
            new Vector2(0f, 2.5f), new Vector2(1.2f, 8f), new Vector2(-2.5f, 15f), new Vector2(-6f, 23f),
            new Vector2(-3.5f, 31f), new Vector2(3f, 39f), new Vector2(9f, 48f), new Vector2(16f, 60f)
        };
        static readonly Vector2 PondCenter = new Vector2(10f, 10f);

        static float DistToTrail(Vector2 p)
        {
            float best = float.MaxValue;
            for (int i = 0; i < Trail.Length - 1; i++)
            {
                Vector2 a = Trail[i], b = Trail[i + 1], ab = b - a;
                float t = Mathf.Clamp01(Vector2.Dot(p - a, ab) / ab.sqrMagnitude);
                best = Mathf.Min(best, (p - (a + ab * t)).magnitude);
            }
            return best;
        }

        static bool FreeSpot(Vector2 p, float trailClear)
        {
            if (p.magnitude < 8f) return false;
            if (DistToTrail(p) < trailClear) return false;
            if ((p - PondCenter).magnitude < 7f) return false;
            if ((p - FirePos).magnitude < 3f) return false;
            if ((p - Tent1Pos).magnitude < 3.5f) return false;
            if ((p - Tent2Pos).magnitude < 3f) return false;
            return true;
        }

        static Vector2 RandomRing(float rMin, float rMax)
        {
            float a = Rf(0f, Mathf.PI * 2f), d = Rf(rMin, rMax);
            return new Vector2(Mathf.Cos(a) * d, Mathf.Sin(a) * d);
        }

        // ------------------------------------------------------------------ hiking landscape (v2: Blender / Poly Haven art)

        static readonly string[] HikePines = { "Gen_Pine0", "Gen_Pine1", "Gen_Pine2" };
        static readonly string[] HikeBroads = { "Gen_Broad0", "Gen_Broad1", "Gen_Broad2" };
        static readonly List<Vector2> hikeTreeSpots = new List<Vector2>();
        static readonly List<Vector2> hikeFernSeeds = new List<Vector2>();

        // camp layout (x, z). The fire / tents / sign constants live in EnvGround (they also shape the ground paint).
        static readonly Vector2[] HikeSeatStumps = { new Vector2(-3.15f, 3.95f), new Vector2(-4.7f, 4.6f) };
        static readonly Vector2 HikeChopStumpPos = new Vector2(-6.4f, 5.4f);
        static readonly Vector2 HikeCoolerPos = new Vector2(-1.35f, 6.45f);
        static readonly Vector2[] HikeCampBoulders = { new Vector2(-6.9f, 2.5f), new Vector2(-6.0f, 1.8f), new Vector2(-7.6f, 3.5f) };
        static readonly Vector2[] HikeFallenLogs = { new Vector2(-9.0f, 6.2f), new Vector2(3.8f, 16.8f), new Vector2(10.8f, 2.2f), new Vector2(-5.2f, 19.5f) };
        static readonly float[] HikeFallenLogYaw = { 78f, 32f, -24f, 105f };

        static void BuildLandscape(Transform env)
        {
            ResetHikeArtCache();
            ApplyHikingLook(env);
            BuildHikingGround(env);
            BuildHikingMountains(env);

            var water = MeshObj("Pond", BlobDisc("EnvPondDisc", 30, 0.06f, 91), env, new Vector3(PondCenter.x, 0.03f, PondCenter.y), new Vector3(4.55f, 1f, 4.55f), WaterMat("Water", "#5FA9C4", 0.66f, 0.93f), Quaternion.Euler(0, 17, 0), false);
            water.GetComponent<MeshRenderer>().receiveShadows = true;
            var lilies = new PropBatch();
            var lily = LE("Lily", "#5E9A55", 0.2f);
            for (int i = 0; i < 9; i++)
            {
                Vector2 o = new Vector2(Rf(-3f, 3f), Rf(-3f, 3f));
                if (o.magnitude > 3.4f || o.magnitude < 1.2f) continue;
                lilies.Add(lily, BlobDisc("EnvLilyDisc", 9, 0.12f, 92), new Vector3(PondCenter.x + o.x, 0.04f, PondCenter.y + o.y), Quaternion.Euler(0, Rf(0, 360), 0), Vector3.one * Rf(0.22f, 0.34f));
            }
            BakeProps(lilies, env, "LilyPads", "HikeLilies", false);

            CloudRing(env, 11, 4711);          // "Clouds": baked into one mesh, drifts (PolishEnvironment)
            BuildHikingTrees(env);
            BuildHikingRocksAndLogs(env);
            BuildHikingPlants(env);
            BuildGroundCover(env);
        }

        static bool HikeTreeSpacingOk(Vector2 p, float min)
        {
            float m2 = min * min;
            foreach (var q in hikeTreeSpots) if ((q - p).sqrMagnitude < m2) return false;
            return true;
        }

        /// <summary>Near forest (8-44 m): ~105 stylised pines / broadleaves in clumps and glades, batched into 2 x 12
        /// sector chunks: inner ring (&lt;20 m) LOD0 -> LOD1, outer ring LOD1 -> LOD2. Forest belt (44-90 m): ~340 LOD2
        /// trees in 8 sector chunks. All on the one palette material.</summary>
        static void BuildHikingTrees(Transform env)
        {
            var r = new System.Random(311);
            System.Func<float, float, float> R = (a, b) => a + (float)r.NextDouble() * (b - a);
            var pal = HikePaletteMat();
            var root = new GameObject("Forest").transform;
            root.SetParent(env, false);
            hikeTreeSpots.Clear();
            hikeFernSeeds.Clear();

            const int Sectors = 12;
            var lod0 = new PropBatch[Sectors * 2];
            var lod1 = new PropBatch[Sectors * 2];
            for (int i = 0; i < lod0.Length; i++) { lod0[i] = new PropBatch(); lod1[i] = new PropBatch(); }
            System.Action<Vector2, bool, float, int> plant = (p, pine, s, variant) =>
            {
                string name = pine ? HikePines[variant % 3] : HikeBroads[variant % 3];
                float ang = Mathf.Atan2(p.y, p.x);
                int sector = Mathf.Clamp((int)((ang + Mathf.PI) / (2f * Mathf.PI) * Sectors), 0, Sectors - 1);
                bool inner = p.magnitude < 20f;
                int idx = (inner ? 0 : Sectors) + sector;
                Quaternion q = Quaternion.Euler(R(-2.5f, 2.5f), R(0f, 360f), R(-2.5f, 2.5f));
                Vector3 pos = OnGround(p, -0.08f);
                HikePut(lod0[idx], pal, HikeMesh("Gen_Trees", inner ? name : name + "_LOD1"), pos, q, s);
                HikePut(lod1[idx], pal, HikeMesh("Gen_Trees", inner ? name + "_LOD1" : name + "_LOD2"), pos, q, s);
                hikeTreeSpots.Add(p);
                if (p.magnitude < 26f) hikeFernSeeds.Add(p);
            };

            // framing trees around the camp
            Vector2[] hero = { new Vector2(-9.0f, 2.2f), new Vector2(9.2f, 4.4f), new Vector2(-6.2f, 13.2f), new Vector2(3.6f, 20.5f), new Vector2(-11.5f, 9.8f),
                               new Vector2(13.0f, 13.5f), new Vector2(-7.5f, -6.5f), new Vector2(6.8f, -7.2f), new Vector2(-12.5f, -1.5f), new Vector2(12.8f, -2.5f) };
            for (int i = 0; i < hero.Length; i++)
                if (FreeSpot(hero[i], 2.0f)) plant(hero[i], i % 3 != 1, i % 3 != 1 ? R(0.95f, 1.2f) : R(0.95f, 1.1f), i);

            int placed = 0, guard = 0;
            while (placed < 105 && guard++ < 8000)
            {
                float a = R(0f, Mathf.PI * 2f), d = Mathf.Sqrt(R(8.5f * 8.5f, 44f * 44f));
                var p = new Vector2(Mathf.Cos(a) * d, Mathf.Sin(a) * d);
                if (!FreeSpot(p, 2.4f)) continue;
                float dens = Mathf.PerlinNoise(p.x * 0.07f + 3.1f, p.y * 0.07f + 8.3f);
                if (r.NextDouble() > Mathf.Lerp(0.12f, 1f, Smooth(0.3f, 0.62f, dens))) continue;     // clumps and glades
                if (!HikeTreeSpacingOk(p, 2.3f)) continue;
                bool pine = r.NextDouble() < 0.64;
                plant(p, pine, pine ? R(0.8f, 1.22f) : R(0.85f, 1.15f), r.Next(3));
                placed++;
            }
            for (int i = 0; i < lod0.Length; i++)
                if (lod0[i].order.Count > 0) HikeBakeLodChunk("HikeTrees" + i, root, lod0[i], lod1[i], false, 0.1f, 0.008f);   // trees are >= 8.5 m away: no realtime shadows

            var belt = new HikeSectors(8);
            placed = 0; guard = 0;
            while (placed < 340 && guard++ < 7000)
            {
                float a = R(0f, Mathf.PI * 2f), d = R(44f, 90f);
                var p = new Vector2(Mathf.Cos(a) * d, Mathf.Sin(a) * d);
                if (DistToTrail(p) < 4f || (p - PondCenter).magnitude < 9f) continue;
                if (!HikeTreeSpacingOk(p, 2.7f)) continue;
                bool pine = r.NextDouble() < 0.74;
                float s = R(1.0f, 1.45f) * (d > 66f ? 1.15f : 1f);
                Vector3 g = OnGround(p, -0.1f);
                HikePut(belt.At(g), pal, HikeMesh("Gen_Trees", (pine ? HikePines : HikeBroads)[r.Next(3)] + "_LOD2"), g, Quaternion.Euler(0f, R(0f, 360f), 0f), s);
                hikeTreeSpots.Add(p);
                placed++;
            }
            belt.Bake(root, "ForestBelt", "HikeBelt", false);
        }

        /// <summary>Scanned (Poly Haven CC0) moss rocks, fallen logs and forest stumps away from the camp.</summary>
        static void BuildHikingRocksAndLogs(Transform env)
        {
            var r = new System.Random(733);
            System.Func<float, float, float> R = (a, b) => a + (float)r.NextDouble() * (b - a);
            var A = HikePropsA();
            var B = HikePropsB();
            var pal = HikePaletteMat();
            var near = new PropBatch();
            var farS = new HikeSectors(8);

            int placed = 0, guard = 0;
            while (placed < 38 && guard++ < 4000)
            {
                float a = R(0f, Mathf.PI * 2f), d = R(6f, 44f);
                var p = new Vector2(Mathf.Cos(a) * d, Mathf.Sin(a) * d);
                if (!FreeSpot(p, 1.6f) && p.magnitude > 8f) continue;
                if (p.magnitude < 4.5f || !GroundCoverSpot(p, 0.3f)) continue;
                if ((p - FirePos).magnitude < 2.5f || (p - Tent1Pos).magnitude < 3f || (p - Tent2Pos).magnitude < 3f || (p - SignPos).magnitude < 1.5f) continue;
                float s = R(0.12f, 0.34f) * (r.NextDouble() < 0.15 ? 1.9f : 1f);
                bool isNear = d < 18f;
                string n = "PH_MossRock" + (1 + r.Next(6));
                Vector3 g = OnGround(p, -0.12f * s);
                HikePut(isNear ? near : farS.At(g), B, HikeMesh("PH_MossRocks", n + (isNear ? "" : "_LOD1")), g, Quaternion.Euler(R(-6f, 6f), R(0f, 360f), R(-6f, 6f)), s);
                if (isNear && r.NextDouble() < 0.5) hikeFernSeeds.Add(p);
                placed++;
            }
            for (int i = 0; i < 10; i++)          // pond shore stones
            {
                float a = i * Mathf.PI * 2f / 10f + R(-0.2f, 0.2f);
                Vector2 p = PondCenter + new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * R(4.5f, 5.3f);
                if (p.magnitude < 6f) continue;
                float s = R(0.08f, 0.2f);
                Vector3 g = OnGround(p, -0.1f * s);
                HikePut(farS.At(g), B, HikeMesh("PH_MossRocks", "PH_MossRock" + (1 + r.Next(6))), g, Quaternion.Euler(0f, R(0f, 360f), 0f), s);
            }
            for (int i = 0; i < HikeFallenLogs.Length; i++)
            {
                bool isNear = HikeFallenLogs[i].magnitude < 18f;
                Vector3 g = OnGround(HikeFallenLogs[i], -0.04f);
                HikePut(isNear ? near : farS.At(g), A, HikeMesh("PH_FallenLog", "PH_FallenLog" + (isNear ? "" : "_LOD1")), g, Quaternion.Euler(0f, HikeFallenLogYaw[i], 0f), 1.05f);
                hikeFernSeeds.Add(HikeFallenLogs[i]);
            }
            placed = 0; guard = 0;
            while (placed < 7 && guard++ < 600)
            {
                float a = R(0f, Mathf.PI * 2f), d = R(9f, 32f);
                var p = new Vector2(Mathf.Cos(a) * d, Mathf.Sin(a) * d);
                if (!FreeSpot(p, 1.8f) || !GroundCoverSpot(p, 0.3f)) continue;
                Vector3 g = OnGround(p, -0.03f);
                HikePut(d < 18f ? near : farS.At(g), pal, HikeMesh("Gen_Plants", "Gen_Stump" + r.Next(3)), g, Quaternion.Euler(0f, R(0f, 360f), 0f), R(0.8f, 1.2f));
                placed++;
            }
            BakeProps(near, env, "RocksNear", "HikeRocksNear", false);
            farS.Bake(env, "RocksFar", "HikeRocksFar", false);
        }

        /// <summary>Ferns (alpha-tested, kept small), bushes and mushroom clusters.</summary>
        static void BuildHikingPlants(Transform env)
        {
            var r = new System.Random(919);
            System.Func<float, float, float> R = (a, b) => a + (float)r.NextDouble() * (b - a);
            var pal = HikePaletteMat();
            var fernMat = HikeFernMat();
            var ferns = new HikeSectors(8);
            var plants = new HikeSectors(8);
            string[] fernNames = { "PH_FernA", "PH_FernB", "PH_FernC", "PH_FernD" };

            int ferned = 0;
            foreach (var seed in hikeFernSeeds)
            {
                if (ferned >= 42) break;
                int n = r.NextDouble() < 0.55 ? 1 : 2;
                for (int k = 0; k < n; k++)
                {
                    float a = R(0f, Mathf.PI * 2f), d = R(0.7f, 1.6f);
                    var p = seed + new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * d;
                    if (p.magnitude < 6.5f || !GroundCoverSpot(p, 0.2f) || DistToTrail(p) < 1.4f) continue;
                    Vector3 g = OnGround(p, -0.03f);
                    string fern = r.NextDouble() < 0.7 ? (r.NextDouble() < 0.5 ? "PH_FernA" : "PH_FernD") : fernNames[r.Next(4)];   // mostly the 420-tri fronds
                    HikePut(ferns.At(g), fernMat, HikeMesh("PH_Ferns", fern), g, Quaternion.Euler(R(-4f, 4f), R(0f, 360f), R(-4f, 4f)), R(0.9f, 1.5f));
                    ferned++;
                }
            }

            string[] bushNames = { "Gen_Bush0", "Gen_Bush1", "Gen_Bush2" };
            int placed = 0, guard = 0;
            while (placed < 40 && guard++ < 3000)
            {
                float a = R(0f, Mathf.PI * 2f), d = R(7f, 38f);
                var p = new Vector2(Mathf.Cos(a) * d, Mathf.Sin(a) * d);
                if (!FreeSpot(p, 1.9f) || !GroundCoverSpot(p, 0.5f)) continue;
                Vector3 g = OnGround(p, -0.06f);
                HikePut(plants.At(g), pal, HikeMesh("Gen_Plants", bushNames[r.Next(3)]), g, Quaternion.Euler(0f, R(0f, 360f), 0f), R(0.65f, 1.25f));
                placed++;
            }

            // mushroom clusters at log ends, stumps and a few tree roots
            var mushSpots = new List<Vector2>();
            for (int i = 0; i < HikeFallenLogs.Length; i++)
            {
                float yaw = HikeFallenLogYaw[i] * Mathf.Deg2Rad;
                mushSpots.Add(HikeFallenLogs[i] + new Vector2(Mathf.Cos(yaw), -Mathf.Sin(yaw)) * 1.2f + new Vector2(0.25f, 0.2f));
            }
            for (int i = 0; i < hikeTreeSpots.Count && mushSpots.Count < 14; i += 7)
                if (hikeTreeSpots[i].magnitude < 24f) mushSpots.Add(hikeTreeSpots[i] + new Vector2(R(-0.6f, 0.6f), R(-0.6f, 0.6f)));
            foreach (var p in mushSpots)
            {
                if (p.magnitude < 6f || DistToTrail(p) < 1.1f) continue;
                Vector3 g = OnGround(p, -0.01f);
                HikePut(plants.At(g), pal, HikeMesh("Gen_Plants", r.NextDouble() < 0.5 ? "Gen_MushroomsRed" : "Gen_MushroomsBrown"), g, Quaternion.Euler(0f, R(0f, 360f), 0f), R(0.9f, 1.5f));
            }
            ferns.Bake(env, "Ferns", "HikeFerns", false);
            plants.Bake(env, "Plants", "HikePlants", false);
        }

        static void BuildCamp(Transform env)
        {
            var pal = HikePaletteMat();
            var A = HikePropsA();
            var B = HikePropsB();
            var camp = new PropBatch();
            Vector3 fire = OnGround(FirePos);

            Vector3 t1 = OnGround(Tent1Pos), t2 = OnGround(Tent2Pos);
            HikePut(camp, pal, HikeMesh("Gen_Camp", "Gen_TentOrange"), t1, HikeFace(t1, new Vector3(1.2f, 0f, 3.6f)), 1.15f);
            HikePut(camp, pal, HikeMesh("Gen_Camp", "Gen_TentTeal"), t2, HikeFace(t2, fire), 1.05f);
            HikePut(camp, pal, HikeMesh("Gen_Camp", "Gen_Campfire"), fire, Quaternion.Euler(0f, 15f, 0f), 1f);

            // seating: two scanned stumps + two folding chairs around the fire
            for (int i = 0; i < HikeSeatStumps.Length; i++)
            {
                HikePut(camp, pal, HikeMesh("Gen_Plants", i == 0 ? "Gen_Stump0" : "Gen_Stump2"), OnGround(HikeSeatStumps[i], -0.02f), Quaternion.Euler(0f, 40f + i * 110f, 0f), i == 0 ? 1f : 1.1f);
            }
            Vector3 c1 = OnGround(FirePos + new Vector2(1.25f, 0.55f)), c2 = OnGround(FirePos + new Vector2(-0.35f, 1.35f));
            HikePut(camp, pal, HikeMesh("Gen_Camp", "Gen_ChairBlue"), c1, HikeFace(c1, fire) * Quaternion.Euler(0f, 12f, 0f), 1f);
            HikePut(camp, pal, HikeMesh("Gen_Camp", "Gen_ChairRed"), c2, HikeFace(c2, fire) * Quaternion.Euler(0f, -8f, 0f), 1f);

            // cooler with the lantern on top, cooking pot by the fire ring
            Vector3 cooler = OnGround(HikeCoolerPos);
            Quaternion coolerRot = Quaternion.Euler(0f, 18f, 0f);
            HikePut(camp, pal, HikeMesh("Gen_Camp", "Gen_Cooler"), cooler, coolerRot, 1f);
            Vector3 lantern = cooler + coolerRot * new Vector3(0.14f, 0.38f, 0.02f);
            HikePut(camp, B, HikeMesh("PH_Lantern", "PH_Lantern"), lantern, Quaternion.Euler(0f, 30f, 0f), 1.1f);
            HikePut(camp, B, HikeMesh("PH_CampPot", "PH_CampPot"), OnGround(FirePos + new Vector2(0.78f, -0.55f)), Quaternion.Euler(0f, 60f, 0f), 1.15f);

            // wood corner: chopping stump with the axe, split firewood
            Vector3 chop = OnGround(HikeChopStumpPos, -0.03f);
            HikePut(camp, pal, HikeMesh("Gen_Plants", "Gen_Stump1"), chop, Quaternion.Euler(0f, 200f, 0f), 1.15f);
            HikePut(camp, B, HikeMesh("PH_Axe", "PH_Axe"), chop + new Vector3(0.36f, -0.02f, 0.05f), Quaternion.Euler(0f, 0f, 24f) * Quaternion.Euler(0f, 80f, 0f), 1.05f);
            HikePut(camp, pal, HikeMesh("Gen_Camp", "Gen_Firewood"), OnGround(HikeChopStumpPos + new Vector2(0.85f, 0.75f)), Quaternion.Euler(0f, 25f, 0f), 1.1f);
            HikePut(camp, pal, HikeMesh("Gen_Camp", "Gen_Firewood"), OnGround(FirePos + new Vector2(-1.15f, 0.55f)), Quaternion.Euler(0f, -50f, 0f), 0.8f);

            // packs: one by the orange tent, the injured friend's pack dropped near the log (outside the 1.2 m work zone)
            Vector3 pk1 = OnGround(Tent1Pos + new Vector2(-1.35f, -1.2f));
            HikePut(camp, pal, HikeMesh("Gen_Camp", "Gen_BackpackOrange"), pk1, HikeFace(pk1, Vector3.zero) * Quaternion.Euler(10f, 0f, 0f), 1f);
            Vector3 pk2 = OnGround(new Vector2(2.05f, 2.55f));
            HikePut(camp, pal, HikeMesh("Gen_Camp", "Gen_BackpackGreen"), pk2, HikeFace(pk2, Vector3.zero) * Quaternion.Euler(14f, 25f, 6f), 1f);

            // boulders at the camp edge
            for (int i = 0; i < HikeCampBoulders.Length; i++)
                HikePut(camp, A, HikeMesh("PH_Boulder", "PH_Boulder"), OnGround(HikeCampBoulders[i], -0.1f), Quaternion.Euler(0f, 40f + i * 95f, 0f), new[] { 0.95f, 0.6f, 0.42f }[i]);

            // trail signpost (boards face the player)
            Vector3 sign = OnGround(SignPos);
            Quaternion signRot = HikeFace(sign, Vector3.zero);
            HikePut(camp, pal, HikeMesh("Gen_Camp", "Gen_Signpost"), sign, signRot, 1f);
            BakeProps(camp, env, "Camp", "HikeCamp", true);
            HikeBuildSignLabels(sign, signRot);

            // fire: glowing embers, three flickering flames (direct "Flame" children -> FireFlicker), warm point light
            var emberMesh = HikeMesh("Gen_Fire", "Gen_Embers");
            if (emberMesh != null) MeshObj("Embers", emberMesh, env, fire + new Vector3(0f, 0.01f, 0f), Vector3.one, HikeUnlit("M_HikeEmber", "#FF6A2C"), Quaternion.identity, false);
            var flameMat = HikeUnlit("M_HikeFlame", "#FFFFFF", HikeTexture("T_FlameGradient.png", 128));
            Vector3[] flameOffsets = { new Vector3(0f, 0.04f, 0f), new Vector3(0.09f, 0.04f, 0.05f), new Vector3(-0.07f, 0.04f, -0.06f) };
            for (int i = 0; i < 3; i++)
            {
                var fm = HikeMesh("Gen_Fire", "Gen_Flame" + i);
                if (fm != null) MeshObj("Flame", fm, env, fire + flameOffsets[i], Vector3.one, flameMat, Quaternion.Euler(0f, i * 120f, 0f), false);
            }
            var glass = HikeMesh("PH_Lantern", "PH_LanternGlass");
            if (glass != null) MeshObj("LanternGlass", glass, env, lantern, Vector3.one * 1.1f, HikeUnlit("M_HikeLanternGlow", "#FFD27A"), Quaternion.Euler(0f, 30f, 0f), false);

            var lightGo = new GameObject("FireLight");
            lightGo.transform.SetParent(env, false);
            lightGo.transform.position = fire + new Vector3(0, 0.6f, 0);
            var pl = lightGo.AddComponent<Light>();
            pl.type = LightType.Point; pl.color = H("#FFA04A"); pl.intensity = 1.9f; pl.range = 4.2f;
            pl.shadows = LightShadows.None;
            pl.renderMode = LightRenderMode.ForceVertex;
        }

        /// <summary>Trail names on the signpost boards. Kept OUTSIDE the environment root so the text renderers are
        /// not static-batched. Board offsets mirror gen_stylised.py signpost() (measured: Blender (x,y,z) -> Unity mesh (x,z,y); fronts face -Z).</summary>
        static void HikeBuildSignLabels(Vector3 signPos, Quaternion signRot)
        {
            if (TMPro.TMP_Settings.defaultFontAsset == null) return;
            var root = new GameObject("TrailSignLabels").transform;
            root.position = signPos;
            root.rotation = signRot;
            HikeSignLabel(root, 12f, 0.78f, false, 1.72f, "SUMMIT  2.4 km");
            HikeSignLabel(root, -14f, 0.66f, true, 1.44f, "LAKE  0.8 km");
        }

        static void HikeSignLabel(Transform sign, float yawDeg, float length, bool flip, float height, string text)
        {
            float th = yawDeg * Mathf.Deg2Rad;
            Vector2 o = new Vector2(length * 0.38f * (flip ? -1f : 1f), -0.075f);
            Vector2 off = new Vector2(o.x * Mathf.Cos(th) - o.y * Mathf.Sin(th), o.x * Mathf.Sin(th) + o.y * Mathf.Cos(th));
            var frame = new GameObject("Board").transform;
            frame.SetParent(sign, false);
            frame.localPosition = new Vector3(off.x, height, off.y);
            frame.localRotation = Quaternion.Euler(0f, -yawDeg, 0f);
            var go = new GameObject("Label");
            go.transform.SetParent(frame, false);
            go.transform.localPosition = new Vector3((flip ? 1f : -1f) * 0.045f, 0f, -0.0215f);
            go.transform.localRotation = Quaternion.identity;
            var tmp = go.AddComponent<TMPro.TextMeshPro>();
            tmp.text = text;
            tmp.alignment = TMPro.TextAlignmentOptions.Center;
            tmp.fontStyle = TMPro.FontStyles.Bold;
            tmp.color = H("#FFF1CF");
            tmp.enableAutoSizing = true;
            tmp.fontSizeMin = 0.05f;
            tmp.fontSizeMax = 1.2f;
            tmp.textWrappingMode = TMPro.TextWrappingModes.NoWrap;
            tmp.rectTransform.sizeDelta = new Vector2(length - 0.26f, 0.1f);
            var mr = go.GetComponent<MeshRenderer>();
            if (mr != null) mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        }

        // ------------------------------------------------------------------ XR rig

        const string StarterRigPrefabName = "XR Origin (XR Rig)";
        const string TunnelingVignettePrefabName = "TunnelingVignette";
        const float StandingEyeHeight = 1.6f;
        const float ComfortSnapTurnDegrees = 45f;
        const float ComfortMoveSpeed = 1.5f;

        static XROrigin EnsureRig()
        {
            var rig = Object.FindAnyObjectByType<XROrigin>();

            // Preferred: the XRI Starter Assets rig (left/right controllers with Near-Far + Poke interactors,
            // teleport / snap turn / continuous move locomotion, Input Action Manager with XRI Default Input
            // Actions). Imported by SplintIt > Setup > Configure XR Project.
            if (rig == null)
            {
                var prefab = FindStarterRigPrefab();
                if (prefab != null)
                {
                    var go = PrefabUtility.InstantiatePrefab(prefab) as GameObject;
                    if (go != null)
                    {
                        go.name = StarterRigPrefabName;
                        rig = go.GetComponent<XROrigin>();
                        if (rig != null) ApplyComfortDefaults(rig);
                    }
                }
                else
                {
                    Debug.LogWarning("[SplintIt] XRI Starter Assets rig ('" + StarterRigPrefabName + "') not found under Assets/Samples. " +
                                     "Run SplintIt > Setup > Configure XR Project first, then rebuild the scene. Falling back to a bare " +
                                     "XR Origin WITHOUT controllers/interactors (nothing can be grabbed).");
                }
            }

            // Fallback: bare XR Origin from the XRI GameObject menu (camera only).
            if (rig == null) { EditorApplication.ExecuteMenuItem("GameObject/XR/XR Origin (VR)"); rig = Object.FindAnyObjectByType<XROrigin>(); }
            if (rig == null) { EditorApplication.ExecuteMenuItem("GameObject/XR/XR Origin (Action-based)"); rig = Object.FindAnyObjectByType<XROrigin>(); }

            if (rig != null)
            {
                rig.transform.position = Vector3.zero;

                // The scene is authored with the ground surface at y = 0 and the player standing at the
                // origin, so the headset must report a FLOOR-relative pose (eyes ~1.6 m up). Without this
                // the default Device-relative mode starts the head near y = 0 and the camera ends up at or
                // below floor level -> "camera under the map".
                rig.RequestedTrackingOriginMode = XROrigin.TrackingOriginMode.Floor;

                // Safety net for the editor / XR Interaction Simulator (no real floor): raise the floor-offset
                // object so the eyes start at a sensible standing height. In Floor mode on a real headset XROrigin
                // resets the offset to 0 and the runtime supplies the real height. (CameraYOffset alone does not
                // move the offset object in edit mode, so the transform is set too.)
                if (rig.CameraYOffset < StandingEyeHeight - 0.01f)
                    rig.CameraYOffset = StandingEyeHeight;
                if (rig.CameraFloorOffsetObject != null)
                {
                    var offset = rig.CameraFloorOffsetObject.transform;
                    var lp = offset.localPosition;
                    offset.localPosition = new Vector3(lp.x, rig.CameraYOffset, lp.z);
                }
                EditorUtility.SetDirty(rig);
            }
            else
            {
                Debug.LogWarning("[SplintIt] Could not create an XR Origin automatically. A fallback camera was added; add GameObject > XR > XR Origin (VR) yourself (see SETUP.md).");
                var cam = new GameObject("Fallback Camera", typeof(Camera), typeof(AudioListener));
                cam.tag = "MainCamera";
                cam.transform.position = new Vector3(0, 1.6f, 0);
            }

            if (Object.FindAnyObjectByType<XRInteractionManager>() == null)
                new GameObject("XR Interaction Manager").AddComponent<XRInteractionManager>();

            if (Object.FindAnyObjectByType<EventSystem>() == null) EditorApplication.ExecuteMenuItem("GameObject/XR/UI Event System");
            if (Object.FindAnyObjectByType<EventSystem>() == null)
            {
                var es = new GameObject("EventSystem");
                es.AddComponent<EventSystem>();
                es.AddComponent<XRUIInputModule>();
            }
            return rig;
        }

        /// <summary>Starter Assets "XR Origin (XR Rig)" prefab under Assets/Samples/XR Interaction Toolkit/&lt;ver&gt;/Starter Assets
        /// (highest imported version wins), or null if the sample is not imported.</summary>
        static GameObject FindStarterRigPrefab()
        {
            string path = FindXriSamplePrefabPath(StarterRigPrefabName);
            return path != null ? AssetDatabase.LoadAssetAtPath<GameObject>(path) : null;
        }

        static string FindXriSamplePrefabPath(string prefabName)
        {
            const string samplesRoot = "Assets/Samples";
            if (!AssetDatabase.IsValidFolder(samplesRoot)) return null;
            string best = null;
            System.Version bestVersion = null;
            // Search all prefabs and filter by exact file name: names such as "XR Origin (XR Rig)" contain
            // characters the FindAssets name filter does not match reliably.
            foreach (var guid in AssetDatabase.FindAssets("t:Prefab", new[] { samplesRoot }))
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                if (!string.Equals(Path.GetFileNameWithoutExtension(path), prefabName, System.StringComparison.OrdinalIgnoreCase)) continue;
                if (!path.Contains("/XR Interaction Toolkit/") || !path.Contains("/Starter Assets/")) continue;
                var v = XriSampleVersion(path);
                if (best == null || v > bestVersion) { best = path; bestVersion = v; }
            }
            return best;
        }

        static System.Version XriSampleVersion(string path)
        {
            const string marker = "/XR Interaction Toolkit/";
            int i = path.IndexOf(marker, System.StringComparison.Ordinal);
            if (i < 0) return new System.Version(0, 0);
            string rest = path.Substring(i + marker.Length);
            int slash = rest.IndexOf('/');
            string ver = slash >= 0 ? rest.Substring(0, slash) : rest;
            int dash = ver.IndexOf('-');
            if (dash >= 0) ver = ver.Substring(0, dash);
            System.Version v;
            return System.Version.TryParse(ver, out v) ? v : new System.Version(0, 0);
        }

        /// <summary>Comfort defaults for the Starter Assets rig: 45 degree snap turn, slower continuous move,
        /// and a tunneling vignette on continuous move/turn.</summary>
        static void ApplyComfortDefaults(XROrigin rig)
        {
            foreach (var snap in rig.GetComponentsInChildren<SnapTurnProvider>(true))
            {
                snap.turnAmount = ComfortSnapTurnDegrees;
                EditorUtility.SetDirty(snap);
            }
            foreach (var move in rig.GetComponentsInChildren<ContinuousMoveProvider>(true))
            {
                move.moveSpeed = ComfortMoveSpeed;
                EditorUtility.SetDirty(move);
            }
            AddTunnelingVignette(rig);
        }

        static void AddTunnelingVignette(XROrigin rig)
        {
            var vignette = rig.GetComponentInChildren<TunnelingVignetteController>(true);
            if (vignette == null)
            {
                var cam = rig.Camera;
                string path = FindXriSamplePrefabPath(TunnelingVignettePrefabName);
                var prefab = path != null ? AssetDatabase.LoadAssetAtPath<GameObject>(path) : null;
                if (cam == null || prefab == null) return;   // optional: the Starter Assets rig works without it
                var go = PrefabUtility.InstantiatePrefab(prefab, cam.transform) as GameObject;
                if (go == null) return;
                go.transform.localPosition = Vector3.zero;
                go.transform.localRotation = Quaternion.identity;
                vignette = go.GetComponent<TunnelingVignetteController>();
                if (vignette == null) return;
            }

            // Vignette only for smooth (continuous) motion; snap turn and teleport are instantaneous.
            var providers = new List<LocomotionVignetteProvider>();
            foreach (var p in rig.GetComponentsInChildren<LocomotionProvider>(true))
            {
                if (p is ContinuousMoveProvider || p is ContinuousTurnProvider)
                    providers.Add(new LocomotionVignetteProvider { locomotionProvider = p, enabled = true });
            }
            vignette.locomotionVignetteProviders = providers;
            EditorUtility.SetDirty(vignette);
        }
    }
}