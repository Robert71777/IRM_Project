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
        static readonly List<Flight> flights = new List<Flight>();

        public static string LastOutput { get; private set; }
        public static bool Running => running;

        static DemoVideoDirector()
        {
            EditorApplication.playModeStateChanged += OnPlayModeChanged;
        }

        [MenuItem("SplintIt/Record Demo Video")]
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
            sequence = Script();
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
            LastOutput = Path.Combine(dir, "SplintIt_Demo_" + DateTime.Now.ToString("yyyyMMdd_HHmmss"));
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
