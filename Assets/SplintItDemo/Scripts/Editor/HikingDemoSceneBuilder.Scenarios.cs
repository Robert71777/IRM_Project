using System;
using System.Collections.Generic;
using TMPro;
using Unity.XR.CoreUtils;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace SplintIt.EditorTools
{
    public static partial class HikingDemoSceneBuilder
    {
        enum ScenarioKind { Hiking, Park, Car }

        class ScenarioDef
        {
            public ScenarioKind kind;
            public string id, displayName, subtitle, briefing, scenePath, meshFolder, notice, postProfile = "HikingDemoPost";
            public float postTemperature = 6f, postSaturation = 6f;
            public string[] buildAfter = new string[0];
            public Action<Transform> environment;
            public Action<Transform> seat;
            public Func<Transform, SplintItem[]> items;
            public bool overridePose;
            public Vector3 standingOffset;
            public bool fallForward = true;
        }

        const string HikingScenePath = Root + "/Scenes/HikingDemo.unity";
        const string ParkScenePath = Root + "/Scenes/Park.unity";
        const string CarScenePath = Root + "/Scenes/CarBreakdown.unity";

        static string meshDir = "Meshes";

        static ScenarioDef HikingScenario()
        {
            return new ScenarioDef
            {
                kind = ScenarioKind.Hiking,
                id = "hiking",
                displayName = "Hiking",
                subtitle = "Hiking trail  ·  improvised arm splint",
                briefing = "Your friend slipped on the trail and hurt their forearm.",
                scenePath = HikingScenePath,
                meshFolder = "Meshes",
                notice = "Hiking demo scene built",
                environment = env => { BuildLighting(env); BuildLandscape(env); BuildCamp(env); },
                seat = BuildLog,
                items = BuildItems
            };
        }

        static ScenarioDef ParkScenario()
        {
            return new ScenarioDef
            {
                kind = ScenarioKind.Park,
                id = "park",
                displayName = "Park",
                subtitle = "City park  ·  improvised arm splint",
                briefing = "Your friend tripped on the park path and hurt their forearm.",
                scenePath = ParkScenePath,
                meshFolder = "Meshes/Park",
                notice = "Park scene built",
                postProfile = "ParkPost",
                postTemperature = 4f,
                postSaturation = 8f,
                buildAfter = new[] { HikingScenePath },
                environment = BuildParkEnvironment,
                seat = BuildParkBench,
                items = BuildParkItems
            };
        }

        static ScenarioDef CarScenario()
        {
            return new ScenarioDef
            {
                kind = ScenarioKind.Car,
                id = "car",
                displayName = "Car breakdown",
                subtitle = "Roadside breakdown  ·  improvised arm splint",
                briefing = "Your friend hurt their forearm while changing a flat tyre by the road.",
                scenePath = CarScenePath,
                meshFolder = "Meshes/Car",
                notice = "Car breakdown scene built",
                postProfile = "CarBreakdownPost",
                postTemperature = 2f,
                postSaturation = 3f,
                buildAfter = new[] { HikingScenePath, ParkScenePath },
                environment = BuildCarEnvironment,
                seat = BuildCarSeat,
                items = BuildCarItems,
                overridePose = true,
                standingOffset = new Vector3(0.35f, 0f, 0.24f),
                fallForward = false
            };
        }

        [MenuItem("SplintIt/Build Park Scene")]
        public static void BuildPark()
        {
            BuildScenario(ParkScenario());
        }

        [MenuItem("SplintIt/Build Car Breakdown Scene")]
        public static void BuildCarBreakdown()
        {
            BuildScenario(CarScenario());
        }

        [MenuItem("SplintIt/Build All Scenes")]
        public static void BuildAllScenes()
        {
            if (!BuildScenario(HikingScenario())) return;
            BuildScenario(ParkScenario());
            BuildScenario(CarScenario());
            EditorSceneManager.OpenScene(HikingScenePath, OpenSceneMode.Single);
        }

        static bool BuildScenario(ScenarioDef def)
        {
            if (TMP_Settings.instance == null)
            {
                EditorUtility.DisplayDialog("SplintIt",
                    "TextMeshPro Essential Resources are missing.\n\nOpen Window > TextMeshPro > Import TMP Essential Resources, then run this menu item again.", "OK");
                return false;
            }

            rng = new System.Random(7);
            mats.Clear();
            meshes.Clear();
            meshDir = def.meshFolder;
            try
            {
                Folder(Root + "/Scenes"); Folder(Root + "/Materials"); Folder(Root + "/" + meshDir);

                var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

                var env = new GameObject("Environment").transform;
                def.environment(env);
                foreach (var t in env.GetComponentsInChildren<Transform>())
                    GameObjectUtility.SetStaticEditorFlags(t.gameObject, StaticEditorFlags.BatchingStatic);
                PolishEnvironment(env);
                if (def.postProfile == "HikingDemoPost") BuildPostVolume(env);
                else BuildPostVolume(env, def.postProfile, def.postTemperature, def.postSaturation);

                var props = new GameObject("Props").transform;
                BuildTables(props);
                def.seat(props);
                var npc = BuildNpc(props);
                ApplyScenarioPose(npc, def);
                var zones = BuildZones(props, npc.root);
                WireNpcZones(npc, zones);
                var items = def.items(props);

                var rig = EnsureRig();
                EnableCameraPost();
                KeepEnvironmentName(env);
                var ui = BuildUi(rig);
                WireSystems(npc, zones, items, ui);
                WireScenario(ui, BuildScenarioInfo(def));
                AddRuntimeExtras(def, env, npc);

                EditorSceneManager.SaveScene(scene, def.scenePath);
                if (def.buildAfter.Length == 0) AddToBuildSettings(def.scenePath);
                else AddToBuildSettings(def.scenePath, def.buildAfter);
                AssetDatabase.SaveAssets();
                AssetDatabase.Refresh();

                Debug.Log("[SplintIt] Scene built: " + def.scenePath + (rig == null ? "  (NO XR ORIGIN FOUND: add one via GameObject > XR > XR Origin (VR), see SETUP.md)" : ""));
                if (SceneView.lastActiveSceneView != null)
                    SceneView.lastActiveSceneView.ShowNotification(new GUIContent(def.notice), 4f);
                return true;
            }
            finally
            {
                meshDir = "Meshes";
            }
        }

        // ------------------------------------------------------------------ post-build polish (perf + life)

        /// <summary>Shadow budget + motion, applied to the finished environment:
        ///  - only renderers near the play area (within ~8 m) and smaller than ~20 m keep casting shadows
        ///    (scene-wide combined meshes, hills, forest belts and the ground stop casting);
        ///  - clouds leave the static batch and drift slowly; flames and the fire light flicker.</summary>
        static void PolishEnvironment(Transform env)
        {
            var playArea = new Vector3(0f, 1f, 0.4f);
            const float MaxCasterDistance = 8f, MaxCasterSize = 20f;
            int kept = 0, culled = 0;
            foreach (var r in env.GetComponentsInChildren<Renderer>(true))
            {
                if (r.shadowCastingMode == UnityEngine.Rendering.ShadowCastingMode.Off) continue;
                Bounds b = r.bounds;
                float size = Mathf.Max(b.size.x, Mathf.Max(b.size.y, b.size.z));
                float dist = Mathf.Sqrt(b.SqrDistance(playArea));
                if (dist > MaxCasterDistance || size > MaxCasterSize)
                {
                    r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                    culled++;
                }
                else kept++;
            }
            Debug.Log("[SplintIt] Shadow casters: kept " + kept + ", disabled " + culled + " (far or scene-sized).");

            var r01 = new System.Random(19);
            foreach (Transform child in env)
            {
                if (child.name != "Cloud" && child.name != "Clouds") continue;
                ClearStatic(child);
                var drift = child.gameObject.AddComponent<CloudDrift>();
                drift.degreesPerSecond = 0.18f + 0.12f * (float)r01.NextDouble();
            }
            foreach (Transform child in env)
            {
                if (child.name != "Flame" && child.name != "FireLight") continue;
                ClearStatic(child);
                child.gameObject.AddComponent<FireFlicker>();
            }
        }

        static void ClearStatic(Transform root)
        {
            foreach (var t in root.GetComponentsInChildren<Transform>(true))
                GameObjectUtility.SetStaticEditorFlags(t.gameObject, 0);
        }

        /// <summary>Runtime components that need the finished scene: render tuning on the XR camera, breathing on
        /// the NPC, the wrist timer on the left hand, and spatial ambience emitters.</summary>
        static void AddRuntimeExtras(ScenarioDef def, Transform env, NpcRefs npc)
        {
            var origin = UnityEngine.Object.FindAnyObjectByType<XROrigin>();
            Camera cam = origin != null && origin.Camera != null ? origin.Camera : Camera.main;
            if (cam == null) cam = UnityEngine.Object.FindAnyObjectByType<Camera>();
            if (cam != null && cam.GetComponent<QuestRenderTuning>() == null) cam.gameObject.AddComponent<QuestRenderTuning>();

            if (npc != null && npc.animator != null && npc.animator.avatar != null && npc.animator.avatar.isHuman
                && npc.animator.GetComponent<NpcBreathing>() == null)
            {
                var breathing = npc.animator.gameObject.AddComponent<NpcBreathing>();
                breathing.animator = npc.animator;
                breathing.reaction = npc.reaction;
            }

            var wrist = GameObject.Find("WristTimer");
            if (wrist != null && wrist.GetComponent<WristAttach>() == null) wrist.AddComponent<WristAttach>();

            var amb = new GameObject("AmbientEmitters").AddComponent<AmbientEmitters>();
            switch (def.kind)
            {
                case ScenarioKind.Park:
                    amb.mode = AmbientEmitters.Mode.Park;
                    amb.birdInterval = new Vector2(4f, 11f);
                    break;
                case ScenarioKind.Car:
                    amb.mode = AmbientEmitters.Mode.Car;
                    float roadMid = (RoadLeft + RoadEdge) * 0.5f, lane = (RoadEdge - RoadLeft) * 0.25f;
                    amb.laneX = new[] { roadMid - lane, roadMid + lane };
                    amb.trafficHumPosition = new Vector3(roadMid, 0.6f, 14f);
                    break;
                default:
                    amb.mode = AmbientEmitters.Mode.Hiking;
                    amb.fire = env != null ? env.Find("FireLight") : null;
                    break;
            }
        }

        static ScenarioInfo BuildScenarioInfo(ScenarioDef def)
        {
            var go = new GameObject("ScenarioInfo");
            var info = go.AddComponent<ScenarioInfo>();
            info.id = def.id;
            info.displayName = def.displayName;
            info.subtitle = def.subtitle;
            info.briefing = def.briefing;
            return info;
        }

        static void ApplyScenarioPose(NpcRefs npc, ScenarioDef def)
        {
            if (npc == null || npc.ragdoll == null || !def.overridePose) return;
            npc.ragdoll.standingOffset = def.standingOffset;
            npc.ragdoll.fallForward = def.fallForward;
        }

        class PropBatch
        {
            public readonly Dictionary<Material, EnvBatch> map = new Dictionary<Material, EnvBatch>();
            public readonly List<Material> order = new List<Material>();
            public Matrix4x4 frame = Matrix4x4.identity;

            public void Frame(Vector3 pos, float yaw)
            {
                frame = Matrix4x4.TRS(pos, Quaternion.Euler(0f, yaw, 0f), Vector3.one);
            }

            public void Add(Material m, Mesh mesh, Vector3 pos, Quaternion rot, Vector3 scale)
            {
                EnvBatch b;
                if (!map.TryGetValue(m, out b)) { b = new EnvBatch(); map[m] = b; order.Add(m); }
                b.Parts.Add(new CombineInstance { mesh = mesh, transform = frame * Matrix4x4.TRS(pos, rot, scale) });
            }

            public void Box(Material m, Vector3 pos, Vector3 size) { Add(m, CubeMesh, pos, Quaternion.identity, size); }
            public void Box(Material m, Vector3 pos, Vector3 size, Quaternion rot) { Add(m, CubeMesh, pos, rot, size); }
            public void Cyl(Material m, Vector3 pos, float radius, float height) { Add(m, CylMesh, pos, Quaternion.identity, new Vector3(radius * 2f, height * 0.5f, radius * 2f)); }
            public void Cyl(Material m, Vector3 pos, float radius, float height, Quaternion rot) { Add(m, CylMesh, pos, rot, new Vector3(radius * 2f, height * 0.5f, radius * 2f)); }

            public void Bar(Material m, Vector3 a, Vector3 b, float radius)
            {
                Vector3 d = b - a;
                Add(m, CylMesh, (a + b) * 0.5f, Quaternion.FromToRotation(Vector3.up, d), new Vector3(radius * 2f, d.magnitude * 0.5f, radius * 2f));
            }

            public void Beam(Material m, Vector3 a, Vector3 b, Vector2 section)
            {
                Vector3 d = b - a;
                Add(m, CubeMesh, (a + b) * 0.5f, Quaternion.LookRotation(d, Mathf.Abs(d.normalized.y) > 0.95f ? Vector3.forward : Vector3.up), new Vector3(section.x, section.y, d.magnitude));
            }
        }

        static Mesh CubeMesh { get { return Resources.GetBuiltinResource<Mesh>("Cube.fbx"); } }
        static Mesh CylMesh { get { return Resources.GetBuiltinResource<Mesh>("Cylinder.fbx"); } }

        static Transform BakeProps(PropBatch batch, Transform parent, string name, string key, bool shadows)
        {
            var root = new GameObject(name).transform;
            root.SetParent(parent, false);
            foreach (var m in batch.order)
                Bake(key + "_" + m.name, root, batch.map[m], m, shadows);
            return root;
        }

        static Mesh FlatQuad(string key, float half, float uvScale)
        {
            var m = new Mesh();
            m.SetVertices(new List<Vector3> { new Vector3(-half, 0, -half), new Vector3(-half, 0, half), new Vector3(half, 0, half), new Vector3(half, 0, -half) });
            m.SetUVs(0, new List<Vector2> { new Vector2(-half, -half) / uvScale, new Vector2(-half, half) / uvScale, new Vector2(half, half) / uvScale, new Vector2(half, -half) / uvScale });
            m.SetNormals(new List<Vector3> { Vector3.up, Vector3.up, Vector3.up, Vector3.up });
            m.SetTriangles(new[] { 0, 1, 2, 0, 2, 3 }, 0);
            m.RecalculateBounds();
            return Save(key, m);
        }

        static Mesh Ribbon(string key, Vector2[] pts, float width, float uvScale)
        {
            var v = new List<Vector3>();
            var uv = new List<Vector2>();
            var n = new List<Vector3>();
            var t = new List<int>();
            for (int i = 0; i < pts.Length; i++)
            {
                Vector2 dirA = i > 0 ? (pts[i] - pts[i - 1]).normalized : (pts[1] - pts[0]).normalized;
                Vector2 dirB = i < pts.Length - 1 ? (pts[i + 1] - pts[i]).normalized : dirA;
                Vector2 dir = (dirA + dirB).normalized;
                Vector2 side = new Vector2(-dir.y, dir.x);
                float k = 1f / Mathf.Max(0.35f, Vector2.Dot(side, new Vector2(-dirA.y, dirA.x)));
                Vector2 l = pts[i] + side * width * 0.5f * k, r = pts[i] - side * width * 0.5f * k;
                v.Add(new Vector3(l.x, 0f, l.y)); v.Add(new Vector3(r.x, 0f, r.y));
                uv.Add(l / uvScale); uv.Add(r / uvScale);
                n.Add(Vector3.up); n.Add(Vector3.up);
                if (i > 0)
                {
                    int a = (i - 1) * 2;
                    t.AddRange(new[] { a, a + 2, a + 1, a + 1, a + 2, a + 3 });
                }
            }
            var m = new Mesh();
            m.SetVertices(v); m.SetUVs(0, uv); m.SetNormals(n); m.SetTriangles(t, 0);
            m.RecalculateBounds();
            for (int i = 0; i < t.Count; i += 3)
            {
                Vector3 a = v[t[i]], b = v[t[i + 1]], c = v[t[i + 2]];
                if (Vector3.Cross(b - a, c - a).y < 0f) { int tmp = t[i + 1]; t[i + 1] = t[i + 2]; t[i + 2] = tmp; }
            }
            m.SetTriangles(t, 0);
            return Save(key, m);
        }

        static Material DetailMat(string name, string hex, float smooth, float detailTiling)
        {
            var m = LE(name, hex, smooth);
            var detail = AssetDatabase.LoadAssetAtPath<Texture2D>(EnvRenderDir + "/T_GroundDetail.png");
            if (detail == null) { Folder(EnvRenderDir); detail = DetailTexture(); }
            if (m.HasProperty("_DetailAlbedoMap") && detail != null)
            {
                m.SetTexture("_DetailAlbedoMap", detail);
                m.SetTextureScale("_DetailAlbedoMap", Vector2.one * detailTiling);
                if (m.HasProperty("_UVSec")) m.SetFloat("_UVSec", 0f);
                m.EnableKeyword("_DETAIL_MULX2");
            }
            EditorUtility.SetDirty(m);
            return m;
        }

        static GameObject FlatGround(Transform env, string key, Material mat, float half, float uvScale)
        {
            var go = MeshObj("Ground", FlatQuad(key, half, uvScale), env, Vector3.zero, Vector3.one, mat, Quaternion.identity, false);
            var col = go.AddComponent<BoxCollider>();
            col.center = new Vector3(0f, -0.1f, 0f);
            col.size = new Vector3(half * 2f, 0.2f, half * 2f);
            return go;
        }

        static void HillRing(Transform env, string prefix, string[] cols, int count, float rMin, float rMax, Vector2 heights)
        {
            var b = new PropBatch();
            var r = new System.Random(prefix.Length * 97 + count);
            Func<float, float, float> R = (a, c) => a + (float)r.NextDouble() * (c - a);
            for (int i = 0; i < count; i++)
            {
                float ang = i * Mathf.PI * 2f / count + R(-0.12f, 0.12f), d = R(rMin, rMax);
                var mat = LE(prefix + "Hill" + (i % cols.Length), cols[i % cols.Length], 0.03f);
                b.Add(mat, Ico(1 + i % 3), new Vector3(Mathf.Cos(ang) * d, -3f, Mathf.Sin(ang) * d), Quaternion.Euler(0, R(0, 360), 0), new Vector3(R(24, 40), R(heights.x, heights.y), R(18, 30)));
            }
            BakeProps(b, env, "Hills", prefix + "Hills", false);
        }

        static void CloudRing(Transform env, int count, int seed)
        {
            var r = new System.Random(seed);
            Func<float, float, float> R = (a, c) => a + (float)r.NextDouble() * (c - a);
            var b = new PropBatch();
            var cloudMat = CloudMat();
            for (int i = 0; i < count; i++)
            {
                float ang = R(0f, Mathf.PI * 2f), d = R(95f, 170f);
                Vector3 c = new Vector3(Mathf.Cos(ang) * d, R(55f, 80f), Mathf.Sin(ang) * d);
                Quaternion face = Quaternion.Euler(0, Mathf.Atan2(c.x, c.z) * Mathf.Rad2Deg, 0);
                int puffs = 3 + i % 3;
                for (int k = 0; k < puffs; k++)
                {
                    float x = (k - (puffs - 1) * 0.5f) * R(6f, 8f);
                    float s = R(9f, 13f) * (1f - Mathf.Abs(x) * 0.03f);
                    b.Add(cloudMat, Ico(0), c + face * new Vector3(x, R(0f, 1.5f) + s * 0.1f, R(-2.5f, 2.5f)), face * Quaternion.Euler(R(-8f, 8f), R(0, 360), 0), new Vector3(s, s * 0.5f, s * 0.75f));
                }
            }
            BakeProps(b, env, "Clouds", "EnvClouds", false);
        }

        static void TreeInto(PropBatch b, Material trunk, Material canopy, Vector3 p, float s, int variant, float yaw)
        {
            Quaternion q = Quaternion.Euler(0, yaw, 0);
            b.Cyl(trunk, p + new Vector3(0, 0.9f * s, 0), 0.12f * s, 1.8f * s);
            b.Add(canopy, Ico(1 + variant % 3), p + new Vector3(0, 2.3f * s, 0), q, new Vector3(1.5f * s, 1.25f * s, 1.5f * s));
            b.Add(canopy, Ico(1 + (variant + 1) % 3), p + q * new Vector3(0.25f * s, 2.95f * s, -0.15f * s), q, new Vector3(0.95f * s, 0.8f * s, 0.95f * s));
        }

        static void PineInto(PropBatch b, Material trunk, Material needles, Vector3 p, float s, float yaw)
        {
            Mesh cone = Cone("PineCone", 7, 1f, 1.6f, 0.05f);
            Quaternion q = Quaternion.Euler(0, yaw, 0);
            b.Cyl(trunk, p + new Vector3(0, 0.6f * s, 0), 0.1f * s, 1.2f * s);
            b.Add(needles, cone, p + new Vector3(0, 0.9f * s, 0), q, Vector3.one * 1.15f * s);
            b.Add(needles, cone, p + new Vector3(0, 1.7f * s, 0), q * Quaternion.Euler(0, 25, 0), Vector3.one * 0.85f * s);
            b.Add(needles, cone, p + new Vector3(0, 2.4f * s, 0), q * Quaternion.Euler(0, 50, 0), Vector3.one * 0.6f * s);
        }

        static GameObject StaticCollider(Transform parent, string name, Vector3 center, Vector3 size)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            var c = go.AddComponent<BoxCollider>();
            c.center = center;
            c.size = size;
            return go;
        }
    }
}
