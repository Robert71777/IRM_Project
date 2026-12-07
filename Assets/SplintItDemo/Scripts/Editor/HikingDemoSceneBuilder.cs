using System.Collections.Generic;
using System.IO;
using TMPro;
using Unity.XR.CoreUtils;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.XR.Interaction.Toolkit;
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

        static void BuildLandscape(Transform env)
        {
            BuildGround(env);

            var water = MeshObj("Pond", BlobDisc("EnvPondDisc", 30, 0.06f, 91), env, new Vector3(PondCenter.x, 0.03f, PondCenter.y), new Vector3(4.55f, 1f, 4.55f), WaterMat("Water", "#6FB6CF", 0.62f, 0.93f), Quaternion.Euler(0, 17, 0), false);
            water.GetComponent<MeshRenderer>().receiveShadows = true;
            var lily = LE("Lily", "#5E9A55", 0.2f);
            for (int i = 0; i < 7; i++)
            {
                Vector2 o = new Vector2(Rf(-3f, 3f), Rf(-3f, 3f));
                if (o.magnitude > 3.4f || o.magnitude < 1.2f) continue;
                MeshObj("LilyPad", BlobDisc("EnvLilyDisc", 9, 0.12f, 92), env, new Vector3(PondCenter.x + o.x, 0.04f, PondCenter.y + o.y), Vector3.one * Rf(0.22f, 0.34f), lily, Quaternion.Euler(0, Rf(0, 360), 0), false);
            }

            string[] hillCols = { "#7BA862", "#5F9668", "#8BB26C", "#6D9F63" };
            for (int i = 0; i < 18; i++)
            {
                Vector2 p = RandomRing(52f, 92f);
                MeshObj("Hill", Ico(1 + i % 3), env, OnGround(p, -3f), new Vector3(Rf(20, 38), Rf(7, 16), Rf(16, 30)), LE("Hill" + (i % 4), hillCols[i % 4], 0.03f), Quaternion.Euler(0, Rf(0, 360), 0), false);
            }

            string[] mtCols = { "#8299C2", "#8E92C0", "#7A9CC4" };
            Mesh cone = Cone("MountainCone", 6, 1f, 1.6f, 0.08f);
            for (int i = 0; i < 14; i++)
            {
                float a = i * Mathf.PI * 2f / 14f + Rf(-0.1f, 0.1f), d = Rf(215f, 265f);
                float hgt = Rf(48f, 85f), rad = Rf(34f, 50f);
                var pos = new Vector3(Mathf.Cos(a) * d, -4f, Mathf.Sin(a) * d);
                pos.y += GroundHeight(pos.x, pos.z);
                var mt = new GameObject("Mountain").transform;
                mt.SetParent(env, false); mt.position = pos;
                MeshObj("Rock", cone, mt, Vector3.zero, new Vector3(rad, hgt / 1.6f, rad), LE("Mt" + (i % 3), mtCols[i % 3], 0.03f), Quaternion.Euler(0, Rf(0, 360), 0), false);
                float f = 0.3f;
                MeshObj("Snow", cone, mt, new Vector3(0, hgt * (1f - f) + 0.3f, 0), new Vector3(rad * f * 1.04f, hgt / 1.6f * f * 1.04f, rad * f * 1.04f), LE("Snow", "#F2F5FA", 0.15f), Quaternion.Euler(0, Rf(0, 360), 0), false);
            }

            var cloudMat = CloudMat();
            for (int i = 0; i < 10; i++)
            {
                Vector2 p = RandomRing(95f, 170f);
                var c = new GameObject("Cloud").transform;
                c.SetParent(env, false); c.position = new Vector3(p.x, Rf(55f, 80f), p.y);
                c.rotation = Quaternion.Euler(0, Mathf.Atan2(p.x, p.y) * Mathf.Rad2Deg, 0);
                int puffs = 3 + i % 3;
                for (int k = 0; k < puffs; k++)
                {
                    float x = (k - (puffs - 1) * 0.5f) * Rf(6f, 8f);
                    float s = Rf(9f, 13f) * (1f - Mathf.Abs(x) * 0.03f);
                    MeshObj("Puff", Ico(0), c, new Vector3(x, Rf(0f, 1.5f) + s * 0.1f, Rf(-2.5f, 2.5f)), new Vector3(s, s * 0.5f, s * 0.75f), cloudMat, Quaternion.Euler(Rf(-8f, 8f), Rf(0, 360), 0), false);
                }
            }

            string[] canopy = { "#7FAE4E", "#6AA25A", "#8DB85A", "#D3B65A", "#CF8C57", "#5F9A55" };
            int placed = 0, guard = 0;
            while (placed < 70 && guard++ < 1000)
            {
                Vector2 p = RandomRing(8f, 42f);
                if (!FreeSpot(p, 2.6f)) continue;
                float s = Rf(0.8f, 1.7f);
                if (rng.NextDouble() < 0.55) Pine(env, OnGround(p, -0.05f), s, rng.Next(2));
                else RoundTree(env, OnGround(p, -0.05f), s, canopy[rng.Next(canopy.Length)]);
                placed++;
            }

            string[] rockHex = { "#A29D95", "#8E8A84", "#B3AEA4" };
            for (int i = 0; i < 26; i++)
            {
                Vector2 p = RandomRing(6f, 38f);
                if (!FreeSpot(p, 1.8f) && p.magnitude > 8f) continue;
                if (!GroundCoverSpot(p, 0f)) continue;
                float s = Rf(0.3f, 1.2f);
                int tone = rng.Next(3);
                Rock(env, "Rock", OnGround(p, s * 0.2f), new Vector3(s, s * 0.7f, s), 1 + i % 4, LE("Rock" + tone, rockHex[tone], 0.1f), rng.NextDouble() < 0.35, Rf(0, 360));
            }
            Rock(env, "Boulder", new Vector3(-4.8f, 0.4f, 3.9f), new Vector3(1.1f, 0.8f, 1.0f), 1, LE("Rock1", rockHex[1], 0.1f), true, 0f);
            Rock(env, "Boulder", new Vector3(-4.1f, 0.28f, 4.7f), new Vector3(0.75f, 0.55f, 0.8f), 2, LE("Rock0", rockHex[0], 0.1f), false, 40f);
            Rock(env, "Boulder", new Vector3(-3.7f, 0.18f, 3.5f), new Vector3(0.45f, 0.35f, 0.5f), 3, LE("Rock2", rockHex[2], 0.1f), true, 80f);

            var stemMat = LE("MushStem", "#F1E6CF");
            var capMat = LE("MushCap", "#C8553D");
            for (int i = 0; i < 14; i++)
            {
                Vector2 p = RandomRing(7f, 30f);
                if (!FreeSpot(p, 1.5f)) continue;
                Vector3 g = OnGround(p);
                Prim(PrimitiveType.Cylinder, "MushroomStem", env, g + new Vector3(0, 0.07f, 0), new Vector3(0.05f, 0.07f, 0.05f), stemMat, false);
                MeshObj("MushroomCap", Ico(1), env, g + new Vector3(0, 0.16f, 0), new Vector3(0.14f, 0.08f, 0.14f), capMat, Quaternion.identity);
            }

            BuildGroundCover(env);
            BuildForestBelt(env);
        }

        static void Rock(Transform parent, string name, Vector3 pos, Vector3 scale, int variant, Material mat, bool moss, float yaw)
        {
            var go = MeshObj(name, Ico(variant), parent, pos, scale, mat, Quaternion.Euler(0, yaw, 0));
            if (moss)
                MeshObj("Moss", Ico(1 + (variant + 1) % 3), go.transform, new Vector3(0.05f, 0.42f, -0.03f), new Vector3(0.82f, 0.45f, 0.82f), LE("RockMoss", "#7C9A5E", 0.05f), Quaternion.Euler(0, yaw * 0.5f, 0), false);
        }

        static void Pine(Transform parent, Vector3 pos, float s, int shade)
        {
            var t = new GameObject("Pine").transform;
            t.SetParent(parent, false); t.position = pos;
            Prim(PrimitiveType.Cylinder, "Trunk", t, new Vector3(0, 0.6f * s, 0), new Vector3(0.2f * s, 0.6f * s, 0.2f * s), LE("Trunk", "#7A5638"), false);
            Mesh cone = Cone("PineCone", 7, 1f, 1.6f, 0.05f);
            Material low = LE(shade == 0 ? "Pine1" : "Pine2", shade == 0 ? "#3D7A4F" : "#4A8A57", 0.05f);
            Material high = LE(shade == 0 ? "Pine1Top" : "Pine2Top", shade == 0 ? "#4F8C58" : "#5E9C5F", 0.05f);
            Quaternion yaw = Quaternion.Euler(0, Rf(0, 360), 0);
            MeshObj("Tier1", cone, t, new Vector3(0, 0.9f * s, 0), Vector3.one * 1.15f * s, low, yaw);
            MeshObj("Tier2", cone, t, new Vector3(0, 1.7f * s, 0), Vector3.one * 0.85f * s, low, yaw * Quaternion.Euler(0, 25, 0));
            MeshObj("Tier3", cone, t, new Vector3(0, 2.4f * s, 0), Vector3.one * 0.6f * s, high, yaw * Quaternion.Euler(0, 50, 0));
        }

        static void RoundTree(Transform parent, Vector3 pos, float s, string canopyHex)
        {
            var t = new GameObject("RoundTree").transform;
            t.SetParent(parent, false); t.position = pos;
            Prim(PrimitiveType.Cylinder, "Trunk", t, new Vector3(0, 0.9f * s, 0), new Vector3(0.25f * s, 0.9f * s, 0.25f * s), LE("Trunk", "#7A5638"), false);
            var mat = LE("Canopy" + canopyHex, canopyHex, 0.06f);
            MeshObj("Canopy", Ico(1 + rng.Next(3)), t, new Vector3(0, 2.3f * s, 0), new Vector3(1.5f * s, 1.25f * s, 1.5f * s), mat, Quaternion.Euler(0, Rf(0, 360), 0));
            MeshObj("CanopyTop", Ico(1 + rng.Next(3)), t, new Vector3(0.25f * s, 2.95f * s, -0.15f * s), new Vector3(0.95f * s, 0.8f * s, 0.95f * s), mat, Quaternion.Euler(0, Rf(0, 360), 0), false);
        }

        static void BuildCamp(Transform env)
        {
            Tent(env, "Tent", Tent1Pos, 200f, 1.25f, LE("TentOrange", "#C9774F"), LE("TentOrangeDoor", "#7E4330"));
            Tent(env, "Tent2", Tent2Pos, 145f, 1.1f, LE("TentTeal", "#4C9A92"), LE("TentTealDoor", "#2C5E59"));

            Vector3 fire = OnGround(FirePos);
            var stone = LE("Rock1", "#8E8A84", 0.1f);
            for (int i = 0; i < 9; i++)
            {
                float a = i * Mathf.PI * 2f / 9f;
                MeshObj("FireStone", Ico(1 + i % 3), env, fire + new Vector3(Mathf.Cos(a) * 0.55f, 0.08f, Mathf.Sin(a) * 0.55f), new Vector3(0.17f, 0.12f, 0.17f), stone, Quaternion.Euler(0, i * 40, 0));
            }
            var logMat = LE("Log", "#6E4A2E");
            var log1 = Prim(PrimitiveType.Cylinder, "FireLog", env, fire + new Vector3(0, 0.1f, 0), new Vector3(0.1f, 0.36f, 0.1f), logMat, false);
            log1.transform.rotation = Quaternion.Euler(0, 30, 90);
            var log2 = Prim(PrimitiveType.Cylinder, "FireLog", env, fire + new Vector3(0, 0.17f, 0), new Vector3(0.1f, 0.36f, 0.1f), logMat, false);
            log2.transform.rotation = Quaternion.Euler(0, -40, 90);
            Mesh flame = Cone("FlameCone", 5, 1f, 1.6f, 0.1f);
            MeshObj("Flame", flame, env, fire + new Vector3(0, 0.18f, 0), new Vector3(0.2f, 0.28f, 0.2f), U("FlameOrange", "#FF7A2A"), Quaternion.identity, false);
            MeshObj("Flame", flame, env, fire + new Vector3(0.04f, 0.18f, 0.03f), new Vector3(0.12f, 0.2f, 0.12f), U("FlameYellow", "#FFD45C"), Quaternion.identity, false);
            var lightGo = new GameObject("FireLight");
            lightGo.transform.SetParent(env, false); lightGo.transform.position = fire + new Vector3(0, 0.6f, 0);
            var pl = lightGo.AddComponent<Light>();
            pl.type = LightType.Point; pl.color = H("#FFA54F"); pl.intensity = 1.6f; pl.range = 3.2f;
            pl.shadows = LightShadows.None;
            pl.renderMode = LightRenderMode.ForceVertex;

            var stump = LE("Stump", "#9A6B45");
            var stumpTop = LE("StumpTop", "#D8B98A");
            for (int i = 0; i < 3; i++)
            {
                Vector3 p = fire + new Vector3(-1.2f + i * 1.3f, 0, -1.3f - (i % 2) * 0.4f);
                Prim(PrimitiveType.Cylinder, "Stump", env, p + new Vector3(0, 0.2f, 0), new Vector3(0.5f, 0.2f, 0.5f), stump, false);
                Prim(PrimitiveType.Cylinder, "StumpTop", env, p + new Vector3(0, 0.401f, 0), new Vector3(0.44f, 0.002f, 0.44f), stumpTop, false);
            }

            var wood = LE("EnvWood", "#8F6442");
            Prim(PrimitiveType.Cylinder, "SignPost", env, new Vector3(SignPos.x, 0.85f, SignPos.y), new Vector3(0.09f, 0.85f, 0.09f), wood, false);
            Prim(PrimitiveType.Cylinder, "SignCap", env, new Vector3(SignPos.x, 1.72f, SignPos.y), new Vector3(0.11f, 0.02f, 0.11f), LE("EnvWoodDark", "#6B4A31"), false);
            var b1 = Prim(PrimitiveType.Cube, "SignBoard", env, new Vector3(SignPos.x, 1.5f, SignPos.y), new Vector3(0.75f, 0.2f, 0.04f), LE("SignRed", "#C25B45"), false);
            b1.transform.rotation = Quaternion.Euler(0, 20, 0);
            var b2 = Prim(PrimitiveType.Cube, "SignBoard", env, new Vector3(SignPos.x, 1.2f, SignPos.y), new Vector3(0.65f, 0.2f, 0.04f), LE("SignBlue", "#4A7FB0"), false);
            b2.transform.rotation = Quaternion.Euler(0, -15, 0);
        }

        // ------------------------------------------------------------------ XR rig

        static XROrigin EnsureRig()
        {
            var rig = Object.FindAnyObjectByType<XROrigin>();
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

                // Safety net for the editor / XR Device Simulator (no real floor): if the camera sits on the
                // floor, raise the floor-offset object so the eyes start at a sensible standing height.
                if (Mathf.Approximately(rig.CameraYOffset, 0f))
                    rig.CameraYOffset = 1.6f;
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
    }
}