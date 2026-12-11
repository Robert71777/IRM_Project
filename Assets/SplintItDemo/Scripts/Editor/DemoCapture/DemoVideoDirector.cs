using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Recorder;
using UnityEditor.Recorder.Encoder;
using UnityEditor.Recorder.Input;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;

namespace SplintIt.DemoCapture
{
    [InitializeOnLoad]
    public static class DemoVideoDirector
    {
        const string PendingKey = "SplintIt.DemoVideo.Pending";
        const string StartScene = "Assets/SplintItDemo/Scenes/HikingDemo.unity";
        static readonly Vector3 HikingCamp = new Vector3(0.1f, 0.7f, 0.7f);

        class Flight
        {
            public SplintItem item;
            public PlacementZone zone;
            public Vector3 p0;
            public Quaternion r0, r1;
            public float t0, dur;
        }

        struct Refs
        {
            public DemoFlow flow;
            public SplintBuildController build;
            public RagdollController npc;
            public SplintItem support, padding, strapA, strapB, distractor;
        }

        static RecorderController recorder;
        static IEnumerator sequence;
        static float waitUntil;
        static Func<bool> waitFor;
        static Func<float, (Vector3 pos, Vector3 look)> shot;
        static float shotStart;
        static Camera cam;
        static int lastFrame = -1;
        static bool running;
        static Vector3 lastLook;
        static readonly List<Flight> flights = new List<Flight>();

        public static string LastOutput { get; private set; }
        public static bool Running => running;

        static DemoVideoDirector()
        {
            EditorApplication.playModeStateChanged += OnPlayModeChanged;
        }

        const string WrapOnlyKey = "SplintIt.DemoVideo.WrapOnly";
        static bool wrapOnly;

        /// <summary>Close-up recording of the padding/straps wrapping around the forearm in each scenario.</summary>
        [MenuItem("SplintIt/Record Wrap Close-ups")]
        static void RecordWrapMenu()
        {
            SessionState.SetBool(WrapOnlyKey, true);
            RecordMenu();
        }

        [MenuItem("SplintIt/Record Demo Video")]
        static void RecordFullMenu()
        {
            SessionState.SetBool(WrapOnlyKey, false);
            RecordMenu();
        }

        static void RecordMenu()
        {
            if (EditorApplication.isPlaying) { Begin(); return; }
            if (!UnityEditor.SceneManagement.EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            UnityEditor.SceneManagement.EditorSceneManager.OpenScene(StartScene);
            SessionState.SetBool(PendingKey, true);
            EditorApplication.isPlaying = true;
        }

        static void OnPlayModeChanged(PlayModeStateChange change)
        {
            if (change == PlayModeStateChange.EnteredPlayMode && SessionState.GetBool(PendingKey, false))
            {
                SessionState.SetBool(PendingKey, false);
                Begin();
            }
            if (change == PlayModeStateChange.ExitingPlayMode) Cleanup();
        }

        public static void Begin()
        {
            if (running || !Application.isPlaying) return;
            running = true;
            Application.runInBackground = true;
            PlayerPrefs.SetInt("splintit.tutorialSeen", 1);
            flights.Clear();
            waitFor = null;
            waitUntil = 0f;
            shot = null;
            wrapOnly = SessionState.GetBool(WrapOnlyKey, false);
            sequence = wrapOnly ? WrapScript() : Script();
            RenderPipelineManager.beginContextRendering += OnRender;
        }

        static void Cleanup()
        {
            RenderPipelineManager.beginContextRendering -= OnRender;
            if (recorder != null && recorder.IsRecording()) recorder.StopRecording();
            recorder = null;
            sequence = null;
            running = false;
            flights.Clear();
        }

        static void StartRecorder()
        {
            var settings = ScriptableObject.CreateInstance<RecorderControllerSettings>();
            var movie = ScriptableObject.CreateInstance<MovieRecorderSettings>();
            movie.name = "SplintIt Demo";
            movie.Enabled = true;
            movie.EncoderSettings = new CoreEncoderSettings
            {
                Codec = CoreEncoderSettings.OutputCodec.MP4,
                EncodingQuality = CoreEncoderSettings.VideoEncodingQuality.High
            };
            movie.CaptureAudio = true;
            movie.ImageInputSettings = new GameViewInputSettings { OutputWidth = 1920, OutputHeight = 1080 };
            string dir = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Recordings"));
            Directory.CreateDirectory(dir);
            LastOutput = Path.Combine(dir, (wrapOnly ? "SplintIt_WrapCloseups_" : "SplintIt_Demo_") + DateTime.Now.ToString("yyyyMMdd_HHmmss"));
            movie.OutputFile = LastOutput;
            settings.AddRecorderSettings(movie);
            settings.SetRecordModeToManual();
            settings.FrameRatePlayback = FrameRatePlayback.Constant;
            settings.FrameRate = 30f;
            settings.CapFrameRate = true;
            recorder = new RecorderController(settings);
            recorder.PrepareRecording();
            recorder.StartRecording();
        }

        static void OnRender(ScriptableRenderContext context, List<Camera> cameras)
        {
            if (!running || !Application.isPlaying) return;
            if (Time.frameCount == lastFrame) return;
            lastFrame = Time.frameCount;
            try { Step(); }
            catch (Exception e) { Debug.LogException(e); Finish(); }
        }

        static void Step()
        {
            EnsureCamera();
            float now = Time.time;
            UpdateFlights(now);
            while (sequence != null)
            {
                if (waitFor != null) { if (!waitFor()) break; waitFor = null; }
                if (now < waitUntil) break;
                if (!sequence.MoveNext()) { Finish(); return; }
                object y = sequence.Current;
                if (y is float f) waitUntil = now + f;
                else if (y is Func<bool> c) waitFor = c;
            }
            if (shot != null && cam != null)
            {
                var s = shot(Time.time - shotStart);
                cam.transform.position = s.pos;
                lastLook = s.look;
                Vector3 d = s.look - s.pos;
                if (d.sqrMagnitude > 1e-6f) cam.transform.rotation = Quaternion.LookRotation(d, Vector3.up);
            }
        }

        static void Finish()
        {
            sequence = null;
            if (recorder != null && recorder.IsRecording()) recorder.StopRecording();
            recorder = null;
            running = false;
            RenderPipelineManager.beginContextRendering -= OnRender;
            EditorApplication.delayCall += () => { if (EditorApplication.isPlaying) EditorApplication.isPlaying = false; };
        }

        static void EnsureCamera()
        {
            if (cam == null)
            {
                var go = new GameObject("DemoVideoCamera");
                UnityEngine.Object.DontDestroyOnLoad(go);
                cam = go.AddComponent<Camera>();
                cam.fieldOfView = 50f;
                cam.nearClipPlane = 0.03f;
                cam.farClipPlane = 1000f;
                cam.depth = 60f;
                var data = go.AddComponent<UniversalAdditionalCameraData>();
                data.renderPostProcessing = true;
                data.antialiasing = AntialiasingMode.SubpixelMorphologicalAntiAliasing;
            }
            foreach (var c in Camera.allCameras)
                if (c != cam) c.enabled = false;
            if (Time.frameCount % 15 == 0) HideOverlays();
        }

        /// <summary>Hides the XR Interaction Simulator's screen overlay (editor-only debug UI) and, for the
        /// wrap close-ups, the world-space canvases around the arm (injury badge, speech bubble, result panel)
        /// that would otherwise sit between the camera and the splint.</summary>
        static void HideOverlays()
        {
            Vector3? arm = null;
            if (wrapOnly)
            {
                var build = UnityEngine.Object.FindAnyObjectByType<SplintBuildController>();
                if (build != null && build.supportZone != null) arm = build.supportZone.transform.position;
            }
            foreach (var canvas in UnityEngine.Object.FindObjectsByType<Canvas>(FindObjectsInactive.Exclude))
            {
                if (!canvas.enabled || !canvas.isRootCanvas) continue;
                if (canvas.renderMode == RenderMode.ScreenSpaceOverlay)
                {
                    if (canvas.transform.root.name.IndexOf("Simulator", StringComparison.OrdinalIgnoreCase) >= 0) canvas.enabled = false;
                }
                else if (arm.HasValue && canvas.renderMode == RenderMode.WorldSpace
                         && Vector3.Distance(canvas.transform.position, arm.Value) < 2.2f)
                    canvas.enabled = false;
            }
        }

        static float Ease(float x) { x = Mathf.Clamp01(x); return x * x * (3f - 2f * x); }

        static void Dolly(Vector3 p0, Vector3 p1, Vector3 l0, Vector3 l1, float dur)
        {
            shotStart = Time.time;
            shot = u => { float k = Ease(u / dur); return (Vector3.Lerp(p0, p1, k), Vector3.Lerp(l0, l1, k)); };
        }

        static void Orbit(Func<Vector3> center, float r0, float r1, float h0, float h1, float a0, float a1, float dur, float lookUp = 0f)
        {
            shotStart = Time.time;
            shot = u =>
            {
                float t = Mathf.Clamp01(u / dur);
                float k = Mathf.Lerp(t, Ease(t), 0.5f);
                float a = Mathf.Lerp(a0, a1, k) * Mathf.Deg2Rad;
                float r = Mathf.Lerp(r0, r1, k);
                Vector3 c = center();
                Vector3 p = c + new Vector3(Mathf.Sin(a) * r, Mathf.Lerp(h0, h1, k), Mathf.Cos(a) * r);
                return (p, c + Vector3.up * lookUp);
            };
        }

        static void Fly(SplintItem item, PlacementZone zone, float dur)
        {
            if (item == null || zone == null) return;
            item.PickedUp?.Invoke(item);
            var rb = item.GetComponent<Rigidbody>();
            if (rb != null) rb.isKinematic = true;
            Quaternion r1 = item.transform.rotation;
            if (zone.kind == ZoneKind.Support)
            {
                Vector3 cur = item.transform.TransformDirection(item.lengthAxis);
                Vector3 tgt = zone.transform.forward;
                if (Vector3.Dot(cur, tgt) < 0f) tgt = -tgt;
                r1 = Quaternion.FromToRotation(cur, tgt) * item.transform.rotation;
            }
            flights.Add(new Flight { item = item, zone = zone, p0 = item.transform.position, r0 = item.transform.rotation, r1 = r1, t0 = Time.time, dur = dur });
        }

        static void UpdateFlights(float now)
        {
            for (int i = flights.Count - 1; i >= 0; i--)
            {
                var f = flights[i];
                if (f.item == null) { flights.RemoveAt(i); continue; }
                float k = Ease((now - f.t0) / f.dur);
                Vector3 target = f.zone.transform.position;
                Vector3 p = Vector3.Lerp(f.p0, target, k) + Vector3.up * Mathf.Sin(k * Mathf.PI) * 0.22f;
                f.item.transform.SetPositionAndRotation(p, Quaternion.Slerp(f.r0, f.r1, k));
                if (now - f.t0 >= f.dur)
                {
                    f.item.transform.SetPositionAndRotation(target, f.r1);
                    flights.RemoveAt(i);
                    f.item.Released?.Invoke(f.item);
                }
            }
        }

        static Refs Find()
        {
            var r = new Refs
            {
                flow = UnityEngine.Object.FindAnyObjectByType<DemoFlow>(),
                build = UnityEngine.Object.FindAnyObjectByType<SplintBuildController>(),
                npc = UnityEngine.Object.FindAnyObjectByType<RagdollController>()
            };
            if (r.build != null && r.build.items != null)
            {
                var items = r.build.items.Where(i => i != null).ToList();
                r.support = items.FirstOrDefault(i => i.role == ItemRole.RigidSupport);
                r.padding = items.FirstOrDefault(i => i.role == ItemRole.Padding);
                var straps = items.Where(i => i.role == ItemRole.Strap).ToList();
                r.strapA = straps.Count > 0 ? straps[0] : null;
                r.strapB = straps.Count > 1 ? straps[1] : null;
                r.distractor = items.FirstOrDefault(i => i.role == ItemRole.Distractor);
            }
            return r;
        }

        static Vector3 NpcCenter(Refs r)
        {
            if (r.npc != null && r.npc.animator != null)
            {
                var hips = r.npc.animator.GetBoneTransform(HumanBodyBones.Hips);
                if (hips != null) return hips.position;
            }
            return r.npc != null ? r.npc.transform.position + Vector3.up * 0.8f : new Vector3(0.26f, 0.8f, 0.85f);
        }

        static Vector3 SupplyCenter(Refs r)
        {
            var items = r.build.items.Where(i => i != null).ToList();
            Vector3 sum = Vector3.zero;
            foreach (var i in items) sum += i.transform.position;
            return items.Count > 0 ? sum / items.Count : new Vector3(-0.84f, 0.8f, 0.2f);
        }

        static Func<bool> Until(Func<bool> c) { return c; }

        static IEnumerator LoadScene(string name)
        {
            SceneManager.LoadScene(name);
            yield return Until(() => SceneManager.GetActiveScene().name == name && UnityEngine.Object.FindAnyObjectByType<DemoFlow>() != null);
            yield return 0.3f;
        }

        static IEnumerator Script()
        {
            if (SceneManager.GetActiveScene().name != "HikingDemo")
            {
                var load = LoadScene("HikingDemo");
                while (load.MoveNext()) yield return load.Current;
            }
            Vector3 camp = HikingCamp;
            Orbit(() => camp, 7.5f, 7.5f, 3.6f, 3.6f, 145f, 145f, 1f, 0.2f);
            yield return 1.0f;
            StartRecorder();
            yield return 0.1f;

            var e = Hiking();
            while (e.MoveNext()) yield return e.Current;

            e = LoadScene("Park");
            while (e.MoveNext()) yield return e.Current;
            e = Park();
            while (e.MoveNext()) yield return e.Current;

            e = LoadScene("CarBreakdown");
            while (e.MoveNext()) yield return e.Current;
            e = Car();
            while (e.MoveNext()) yield return e.Current;

            SceneManager.LoadScene("Tutorial");
            yield return Until(() => SceneManager.GetActiveScene().name == "Tutorial");
            yield return 0.3f;
            e = Tutorial();
            while (e.MoveNext()) yield return e.Current;
        }

        // ---- Wrap close-ups: one short, arm-focused segment per scenario -------------------------

        static IEnumerator WrapScript()
        {
            string[] scenes = { "HikingDemo", "Park", "CarBreakdown" };
            for (int s = 0; s < scenes.Length; s++)
            {
                if (SceneManager.GetActiveScene().name != scenes[s])
                {
                    shot = null;   // the previous shot follows objects of the scene being unloaded
                    SceneManager.LoadScene(scenes[s]);
                    string name = scenes[s];
                    yield return Until(() => SceneManager.GetActiveScene().name == name && UnityEngine.Object.FindAnyObjectByType<DemoFlow>() != null);
                    Establish();   // same frame the scene appears: wide shot of the friend collapsing / sitting up
                    yield return 0.3f;
                }
                var e = WrapCloseup(s == 0);
                while (e.MoveNext()) yield return e.Current;
            }
        }

        /// <summary>Wide shot of the friend from the player's side, used while a scenario loads and the friend
        /// collapses and is sat up (the close-up would otherwise show odd mid-fall poses).</summary>
        static void Establish()
        {
            var npc = UnityEngine.Object.FindAnyObjectByType<RagdollController>();
            if (npc == null) { shot = null; return; }
            Vector3 root = npc.transform.position;
            Vector3 dir = npc.transform.forward;
            foreach (var c in UnityEngine.Object.FindObjectsByType<Camera>())
                if (c != cam && c.CompareTag("MainCamera"))
                {
                    Vector3 d = c.transform.position - root; d.y = 0f;
                    if (d.magnitude > 0.5f && d.magnitude < 6f) dir = d;
                    break;
                }
            dir.y = 0f;
            if (dir.sqrMagnitude < 1e-4f) dir = Vector3.forward;
            dir.Normalize();
            float a = Mathf.Atan2(dir.x, dir.z) * Mathf.Rad2Deg;
            Vector3 center = root + Vector3.up * 0.55f;
            Orbit(() => center, 2.4f, 2.1f, 0.8f, 0.6f, a - 25f, a - 10f, 4f, 0f);
            Debug.Log($"[SplintIt] WrapCloseup establishing shot at {a:0}° around {root} ({SceneManager.GetActiveScene().name})");
        }

        static IEnumerator WrapCloseup(bool first)
        {
            var r = Find();
            if (r.build == null || r.flow == null) yield break;

            if (first) Establish();
            // Start a guided round (ghosts visible, no timer pressure) and frame the forearm.
            r.flow.guidedButton.onClick.Invoke();
            yield return Until(() => r.flow.State == FlowState.Playing && r.build.Active);
            yield return 0.4f;

            Vector3 z = r.build.supportZone.transform.position;
            Vector3 lastArm = z;
            Func<Vector3> armCenter = () =>
            {
                if (r.build != null && r.build.supportZone != null) lastArm = r.build.supportZone.transform.position;
                return lastArm;
            };

            // Pick the clearest viewing direction around the arm (not through the friend's head/torso or the
            // table, roughly across the forearm so the wraps' full width reads, biased toward the player's side).
            float best = BestArmView(r, z, out float lo, out float hi);
            float a0 = Mathf.Max(lo, best - 25f), a1 = Mathf.Min(hi, best + 25f);
            Vector3 Dir(float deg) => new Vector3(Mathf.Sin(deg * Mathf.Deg2Rad), 0f, Mathf.Cos(deg * Mathf.Deg2Rad));
            Vector3 cam0 = z + Dir(a0) * 0.78f + Vector3.up * 0.42f;
            Vector3 cam1 = z + Dir(best) * 0.6f + Vector3.up * 0.32f;
            if (cam != null && shot != null)
            {
                if (first) { yield return 0.2f; StartRecorder(); yield return 0.8f; }
                // push in from the establishing shot to the arm
                Dolly(cam.transform.position, cam0, lastLook, z + Vector3.up * 0.02f, 2.4f);
                yield return 2.4f;
            }
            else if (first) { Dolly(cam0, cam0, z, z, 1f); yield return 0.3f; StartRecorder(); }
            Dolly(cam0, cam1, z + Vector3.up * 0.02f, z, 6f);
            yield return 0.8f;

            Fly(r.support, r.build.supportZone, 1.1f);
            yield return 2.3f;
            Fly(r.padding, r.build.paddingZone, 1.1f);
            yield return 3.2f;                       // drape settles
            Fly(r.strapA, r.build.strapUpperZone, 1.1f);
            yield return 3.0f;                       // strap winds on, knot tails swing
            Fly(r.strapB, r.build.strapLowerZone, 1.1f);
            yield return 3.2f;

            // Slow orbit around the finished splint, staying on the clear side of the arm.
            Orbit(armCenter, 0.6f, 0.55f, 0.32f, 0.22f, a0, a1, 6f, 0f);
            yield return 6f;

            // Check the splint: the friend relaxes and the wraps follow the arm.
            r.flow.checkButton.onClick.Invoke();
            Orbit(armCenter, 0.55f, 0.75f, 0.22f, 0.38f, a1, best, 5f, 0.02f);
            yield return 5f;
        }

        /// <summary>Scores horizontal view angles (Orbit convention: offset = (sin a, 0, cos a)) around the arm
        /// and returns the best one plus the contiguous range of clear angles around it.</summary>
        static float BestArmView(Refs r, Vector3 z, out float lo, out float hi)
        {
            Vector3 fwd = r.build.supportZone.transform.forward; fwd.y = 0f; fwd.Normalize();
            Vector3 body = NpcCenter(r);
            Vector3 head = body + Vector3.up * 0.5f;
            if (r.npc != null && r.npc.animator != null && r.npc.animator.isHuman)
            {
                var h = r.npc.animator.GetBoneTransform(HumanBodyBones.Head);
                if (h != null) head = h.position;
            }
            // the player's head (XR camera) as a soft preference
            Vector3 player = z + Vector3.back;
            foreach (var c in UnityEngine.Object.FindObjectsByType<Camera>())
                if (c != cam && c.CompareTag("MainCamera")) { player = c.transform.position; break; }
            Vector3 toPlayer = player - z; toPlayer.y = 0f; toPlayer.Normalize();

            var ignore = new HashSet<Transform>();
            foreach (var it in new[] { r.support, r.padding, r.strapA, r.strapB, r.distractor })
                if (it != null) ignore.Add(it.transform);

            const int N = 72;
            var score = new float[N];
            var clear = new bool[N];
            for (int i = 0; i < N; i++)
            {
                float a = i * 360f / N;
                Vector3 d = new Vector3(Mathf.Sin(a * Mathf.Deg2Rad), 0f, Mathf.Cos(a * Mathf.Deg2Rad));
                Vector3 p = z + d * 0.6f + Vector3.up * 0.32f;
                bool blocked = false;
                foreach (var hit in Physics.SphereCastAll(p, 0.04f, (z - p).normalized, Vector3.Distance(p, z), ~0, QueryTriggerInteraction.Ignore))
                {
                    if (Vector3.Distance(hit.point, z) < 0.14f || hit.distance <= 0f) continue;     // the arm itself
                    bool ours = false;
                    foreach (var t in ignore) if (hit.transform.IsChildOf(t)) { ours = true; break; }
                    if (!ours) { blocked = true; break; }
                }
                float headClear = DistanceToSegment(head, p, z);
                float bodyClear = DistanceToSegment(body + Vector3.up * 0.25f, p, z);
                clear[i] = !blocked && headClear > 0.2f && bodyClear > 0.22f;
                score[i] = (1f - Mathf.Abs(Vector3.Dot(d, fwd))) * 1.0f
                         + Vector3.Dot(d, toPlayer) * 0.6f
                         + Mathf.Min(headClear, 0.6f) + Mathf.Min(bodyClear, 0.6f) * 0.5f
                         - (clear[i] ? 0f : 3f);
            }
            int bi = 0;
            for (int i = 1; i < N; i++) if (score[i] > score[bi]) bi = i;
            int l = 0, h2 = 0;
            while (l < N / 4 && clear[(bi - l - 1 + N) % N]) l++;
            while (h2 < N / 4 && clear[(bi + h2 + 1) % N]) h2++;
            float step = 360f / N;
            float bestA = bi * step;
            lo = bestA - l * step; hi = bestA + h2 * step;
            Debug.Log($"[SplintIt] WrapCloseup view: best {bestA:0}° clear range [{lo:0}°, {hi:0}°] ({SceneManager.GetActiveScene().name})");
            return bestA;
        }

        static float DistanceToSegment(Vector3 q, Vector3 a, Vector3 b)
        {
            Vector3 ab = b - a;
            float t = Mathf.Clamp01(Vector3.Dot(q - a, ab) / Mathf.Max(ab.sqrMagnitude, 1e-6f));
            return Vector3.Distance(q, a + ab * t);
        }

        static IEnumerator Hiking()
        {
            var r = Find();
            Vector3 zone = r.build.supportZone.transform.position;
            Vector3 camp = HikingCamp;
            Orbit(() => camp, 7.5f, 5.2f, 3.6f, 2.2f, 145f, 215f, 8f, 0.2f);
            yield return 8f;

            Dolly(new Vector3(-0.05f, 1.55f, -0.55f), new Vector3(0.05f, 1.55f, -0.3f), new Vector3(0.1f, 1.3f, 1.2f), new Vector3(0.45f, 1.45f, 1.0f), 5f);
            yield return 5f;

            r.flow.evaluationButton.onClick.Invoke();
            Vector3 p = NpcCenter(r);
            Dolly(p + new Vector3(2.3f, 0.6f, -1.1f), p + new Vector3(1.8f, 0.35f, -0.8f), p + new Vector3(0f, 0.1f, 0f), zone + new Vector3(0f, -0.2f, 0.1f), 7f);
            yield return 2f;
            yield return Until(() => r.flow.State == FlowState.Playing && r.build.Active);
            yield return 0.6f;

            Vector3 supply = SupplyCenter(r);
            Dolly(new Vector3(0.05f, 1.6f, -0.45f), new Vector3(0f, 1.55f, -0.3f), supply + new Vector3(0.2f, 0.1f, 0.2f), zone, 4.2f);
            yield return 0.8f;
            Fly(r.support, r.build.supportZone, 1.6f);
            yield return 3.4f;

            zone = r.build.supportZone.transform.position;
            Vector3 z = zone;
            Dolly(z + new Vector3(0.85f, 0.5f, -0.6f), z + new Vector3(0.55f, 0.32f, -0.42f), z + new Vector3(-0.15f, -0.05f, 0.05f), z, 10f);
            yield return 0.4f;
            Fly(r.padding, r.build.paddingZone, 1.4f);
            yield return 3f;
            Fly(r.strapA, r.build.strapUpperZone, 1.4f);
            yield return 3f;
            Fly(r.strapB, r.build.strapLowerZone, 1.4f);
            yield return 3.2f;

            Orbit(() => z, 0.9f, 0.75f, 0.45f, 0.3f, 130f, 225f, 5f, -0.02f);
            yield return 4.2f;
            r.flow.checkButton.onClick.Invoke();
            yield return 0.8f;

            Dolly(new Vector3(-0.15f, 1.5f, -0.6f), new Vector3(-0.05f, 1.55f, -0.4f), new Vector3(0.3f, 1.2f, 0.9f), new Vector3(0.38f, 1.32f, 0.9f), 6.5f);
            yield return 6.5f;
        }

        static IEnumerator Park()
        {
            var r = Find();
            Vector3 zone = r.build.supportZone.transform.position;
            Vector3 c = zone + new Vector3(0f, -0.3f, 0.3f);
            Orbit(() => c, 9f, 6f, 4.5f, 2.6f, 230f, 160f, 7f, 0.3f);
            yield return 7f;

            r.flow.guidedButton.onClick.Invoke();
            Vector3 p = NpcCenter(r);
            Dolly(p + new Vector3(-2.2f, 0.7f, -1.0f), p + new Vector3(-1.7f, 0.4f, -0.75f), p, zone, 7f);
            yield return 2f;
            yield return Until(() => r.flow.State == FlowState.Playing && r.build.Active);
            yield return 0.6f;

            Vector3 supply = SupplyCenter(r);
            Dolly(new Vector3(0.1f, 1.62f, -0.5f), new Vector3(0f, 1.58f, -0.35f), supply + new Vector3(0.3f, 0.05f, 0.25f), supply + new Vector3(0.55f, 0.1f, 0.35f), 4.5f);
            yield return 0.8f;
            Fly(r.distractor, r.build.prepZone, 1.3f);
            yield return 3.7f;

            zone = r.build.supportZone.transform.position;
            Vector3 z = zone;
            Dolly(z + new Vector3(-0.55f, 0.55f, -0.75f), z + new Vector3(-0.35f, 0.42f, -0.55f), z, z + new Vector3(0.05f, -0.03f, 0f), 9.5f);
            yield return 0.3f;
            Fly(r.support, r.build.supportZone, 1.3f);
            yield return 2.2f;
            Fly(r.padding, r.build.paddingZone, 1.2f);
            yield return 2.2f;
            Fly(r.strapA, r.build.strapUpperZone, 1.2f);
            yield return 2.1f;
            Fly(r.strapB, r.build.strapLowerZone, 1.2f);
            yield return 2.7f;
            r.flow.checkButton.onClick.Invoke();
            yield return 0.6f;

            Dolly(new Vector3(0f, 1.6f, -0.5f), new Vector3(0.2f, 7.5f, -7.5f), new Vector3(0.3f, 1.2f, 0.9f), z, 7f);
            yield return 7f;
        }

        static IEnumerator Car()
        {
            var r = Find();
            Vector3 zone = r.build.supportZone.transform.position;
            Vector3 c = zone + new Vector3(0f, -0.3f, 0.6f);
            Orbit(() => c, 8f, 5.5f, 3.4f, 2.0f, 110f, 185f, 7f, 0.4f);
            yield return 7f;

            r.flow.evaluationButton.onClick.Invoke();
            Vector3 p = NpcCenter(r);
            Dolly(p + new Vector3(2.4f, 0.5f, -0.4f), p + new Vector3(1.9f, 0.3f, -0.6f), p, zone, 7f);
            yield return 2f;
            yield return Until(() => r.flow.State == FlowState.Playing && r.build.Active);
            yield return 0.6f;

            zone = r.build.supportZone.transform.position;
            Vector3 z = zone;
            Dolly(new Vector3(0.25f, 1.55f, -0.35f), new Vector3(0.1f, 1.5f, -0.15f), (SupplyCenter(r) + z) * 0.5f, z, 10f);
            yield return 0.6f;
            Fly(r.support, r.build.supportZone, 1.3f);
            yield return 2.2f;
            Fly(r.padding, r.build.paddingZone, 1.2f);
            yield return 2.2f;
            Fly(r.strapA, r.build.strapUpperZone, 1.2f);
            yield return 2.1f;
            Fly(r.strapB, r.build.strapLowerZone, 1.2f);
            yield return 2.7f;
            r.flow.checkButton.onClick.Invoke();
            yield return 0.6f;

            Dolly(new Vector3(-0.15f, 1.5f, -0.6f), new Vector3(-0.05f, 1.55f, -0.4f), new Vector3(0.3f, 1.2f, 0.9f), new Vector3(0.38f, 1.32f, 0.9f), 5f);
            yield return 5f;
            Orbit(() => c, 4.5f, 9f, 2.0f, 5.5f, 185f, 250f, 6f, 0.4f);
            yield return 6f;
        }

        static IEnumerator Tutorial()
        {
            var zoneObj = UnityEngine.Object.FindAnyObjectByType<PlacementZone>();
            Vector3 z = zoneObj != null ? zoneObj.transform.position : new Vector3(0f, 1f, 0.7f);
            Orbit(() => z, 2.4f, 1.4f, 1.3f, 0.8f, 215f, 165f, 7f, 0.1f);
            yield return 7f;
            Dolly(new Vector3(0f, 1.6f, -0.4f), new Vector3(0f, 1.6f, -0.1f), z, z + new Vector3(0f, 0.35f, 0.4f), 5f);
            yield return 5.5f;
        }
    }
}
