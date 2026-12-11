using System.Collections;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace SplintIt.Tests
{
    public class NpcLipSyncTests
    {
        readonly List<Object> trash = new List<Object>();

        [SetUp]
        public void SetUp()
        {
            // the voice tests play audio: keep Unity from logging "no audio listeners" every frame
            if (Object.FindAnyObjectByType<AudioListener>() == null)
            {
                var ears = new GameObject("TestListener");
                ears.AddComponent<AudioListener>();
                trash.Add(ears);
            }
        }

        [TearDown]
        public void TearDown()
        {
            foreach (var o in trash) if (o != null) Object.Destroy(o);
            trash.Clear();
        }

        SkinnedMeshRenderer MakeFace(params string[] shapes)
        {
            var mesh = new Mesh { name = "TestFace" };
            mesh.vertices = new[] { Vector3.zero, Vector3.right, Vector3.up };
            mesh.triangles = new[] { 0, 1, 2 };
            var delta = new[] { Vector3.forward * 0.01f, Vector3.zero, Vector3.zero };
            foreach (var s in shapes) mesh.AddBlendShapeFrame(s, 100f, delta, null, null);
            var go = new GameObject("TestNpc");
            var face = new GameObject("Face");
            face.transform.SetParent(go.transform, false);
            var smr = face.AddComponent<SkinnedMeshRenderer>();
            smr.sharedMesh = mesh;
            trash.Add(go);
            trash.Add(mesh);
            return smr;
        }

        static float W(SkinnedMeshRenderer smr, string shape) { return smr.GetBlendShapeWeight(smr.sharedMesh.GetBlendShapeIndex(shape)); }

        static VoiceLipSyncData.Track Track(AudioClip clip)
        {
            return new VoiceLipSyncData.Track
            {
                key = "test",
                clip = clip,
                duration = 1f,
                cues = new[]
                {
                    new VoiceLipSyncData.Cue(0f, MouthShape.X), new VoiceLipSyncData.Cue(0.1f, MouthShape.A),
                    new VoiceLipSyncData.Cue(0.3f, MouthShape.D), new VoiceLipSyncData.Cue(0.7f, MouthShape.X)
                }
            };
        }

        [UnityTest]
        public IEnumerator NoVisemes_IsNoOp()
        {
            var smr = MakeFace("Pain", "Relief", "Blink");
            var root = smr.transform.parent.gameObject;
            var face = root.AddComponent<NpcFaceExpression>();
            Assert.IsNull(root.GetComponent<NpcLipSync>(), "no mouth keys -> no lip sync added");

            var lip = root.AddComponent<NpcLipSync>();   // added by hand anyway: must disable itself, never throw
            Assert.IsFalse(lip.enabled);
            Assert.IsFalse(lip.HasVisemes);
            Assert.IsFalse(lip.HasJaw);
            lip.Drive(0.4f, true, 1f, 0.02f);
            for (int i = 0; i < 5; i++) yield return null;
            Assert.AreEqual(0f, lip.TalkingWeight);
            Assert.IsNotNull(face);
        }

        [UnityTest]
        public IEnumerator EmptyMesh_IsNoOp()
        {
            var go = new GameObject("NoFace");
            trash.Add(go);
            var lip = go.AddComponent<NpcLipSync>();
            Assert.IsFalse(lip.enabled);
            lip.Drive(0.1f, true, 1f, 0.02f);
            yield return null;
        }

        [UnityTest]
        public IEnumerator Visemes_AutoAddedAndDrivenByCues()
        {
            var shapes = new List<string>();
            for (int i = 1; i < NpcLipSync.VisemeNames.Length; i++) shapes.Add(NpcLipSync.VisemeNames[i]);
            shapes.Add(NpcLipSync.JawName);
            shapes.Add("Pain");
            var smr = MakeFace(shapes.ToArray());
            var root = smr.transform.parent.gameObject;
            root.AddComponent<NpcFaceExpression>();
            var lip = root.GetComponent<NpcLipSync>();
            Assert.IsNotNull(lip, "mesh with visemes -> NpcLipSync auto-added");
            Assert.IsTrue(lip.HasVisemes);
            Assert.IsTrue(lip.HasJaw);
            yield return null;

            lip.enabled = false;   // drive by hand (no audio in tests)
            var clip = AudioClip.Create("lip", 48000, 1, 48000, false);
            trash.Add(clip);
            lip.UseTrack(Track(clip));
            const float dt = 1f / 72f;
            for (float t = 0f; t < 0.2f; t += dt) lip.Drive(t, true, 0.6f, dt);
            Assert.Greater(W(smr, "Viseme_A"), 50f, "closed lips during the A cue");
            Assert.Less(W(smr, "Viseme_D"), 5f);
            for (float t = 0.2f; t < 0.5f; t += dt) lip.Drive(t, true, 0.6f, dt);
            Assert.Greater(W(smr, "Viseme_D"), 50f, "wide open during the D cue");
            Assert.Less(W(smr, "Viseme_A"), 5f);
            Assert.Greater(W(smr, "JawOpen"), 5f);
            Assert.Greater(lip.TalkingWeight, 0.9f);

            for (int i = 0; i < 120; i++) lip.Drive(0f, false, 0f, dt);
            for (int i = 1; i < NpcLipSync.VisemeNames.Length; i++) Assert.Less(W(smr, NpcLipSync.VisemeNames[i]), 0.5f, NpcLipSync.VisemeNames[i]);
            Assert.Less(W(smr, "JawOpen"), 0.5f);
            Assert.Less(lip.TalkingWeight, 0.05f);
        }

        [UnityTest]
        public IEnumerator JawOnlyMesh_UsesLoudnessWithoutCues()
        {
            var smr = MakeFace("JawOpen");
            var lip = smr.transform.parent.gameObject.AddComponent<NpcLipSync>();
            Assert.IsTrue(lip.enabled);
            Assert.IsFalse(lip.HasVisemes);
            lip.enabled = false;
            yield return null;
            lip.UseTrack(null);
            for (int i = 0; i < 20; i++) lip.Drive(0.1f * i, true, 0.8f, 1f / 72f);
            Assert.Greater(W(smr, "JawOpen"), 20f);
            for (int i = 0; i < 20; i++) lip.Drive(0.1f * i, true, 0f, 1f / 72f);
            Assert.Less(W(smr, "JawOpen"), 5f);
        }

        // Simulated playback clock: advances a fixed step per rendered frame, so the result never depends on an audio
        // device, editor focus or real time (only on the frame count, which is bounded).
        sealed class FakePlayback
        {
            public AudioClip clip;
            public float time, level = 0.7f;
            public bool playing;
            public bool Probe(out AudioClip c, out float t, out float l) { c = clip; t = time; l = level; return playing; }
        }

        const float SimStep = 1f / 60f;

        [UnityTest]
        public IEnumerator PlayingClip_FollowsSourceTime()
        {
            var smr = MakeFace("Viseme_A", "Viseme_D", "JawOpen");
            var root = smr.transform.parent.gameObject;
            var clip = AudioClip.Create("tone", 48000, 1, 48000, false);
            trash.Add(clip);
            var lib = ScriptableObject.CreateInstance<VoiceLipSyncData>();
            lib.tracks = new[] { Track(clip) };
            trash.Add(lib);
            var play = new FakePlayback { clip = clip, playing = true };
            var lip = root.AddComponent<NpcLipSync>();
            lip.data = lib;
            lip.playbackOverride = play.Probe;
            lip.deltaTimeOverride = SimStep;
            yield return null;

            float maxA = 0f, maxD = 0f, dAtStart = 0f, dAfterEnd = 0f;
            for (int frame = 0; frame < 90; frame++)   // 1.5 s of simulated time, hard-bounded by frame count
            {
                play.time = frame * SimStep;
                yield return null;
                float a = W(smr, "Viseme_A"), d = W(smr, "Viseme_D");
                if (play.time < 0.08f) dAtStart = Mathf.Max(dAtStart, d);
                if (play.time > 0.1f && play.time < 0.25f) maxA = Mathf.Max(maxA, a);
                if (play.time > 0.35f && play.time < 0.65f) maxD = Mathf.Max(maxD, d);
                if (play.time > 1.0f) dAfterEnd = Mathf.Max(dAfterEnd, d);
            }
            Assert.AreSame(clip, lip.CurrentTrack != null ? lip.CurrentTrack.clip : null, "track found via the data asset");
            Assert.Greater(maxA, 30f, "A cue (0.1-0.3 s) closed the lips at the source time");
            Assert.Greater(maxD, 30f, "D cue (0.3-0.7 s) opened the mouth at the source time");
            Assert.Less(dAtStart, 5f, "mouth at rest before the first open cue");
            Assert.Less(dAfterEnd, 5f, "mouth back at rest after the last cue");

            // seeking back must move the mouth back (it follows the source time, not elapsed time)
            play.time = 0.5f;
            for (int i = 0; i < 30; i++) yield return null;
            Assert.Greater(W(smr, "Viseme_D"), 30f, "held at 0.5 s: D cue");
            play.time = 0.2f;
            for (int i = 0; i < 30; i++) yield return null;
            Assert.Greater(W(smr, "Viseme_A"), 30f, "seek to 0.2 s: A cue");
            Assert.Less(W(smr, "Viseme_D"), 5f);
        }

        [UnityTest]
        public IEnumerator GeneratedVoiceLine_HasCuesAndAnimatesSeveralVisemes()
        {
            var audio = AudioLibrary.Get();
            if (audio == null || audio.lipSync == null) Assert.Ignore("Audio library / lip-sync data not generated.");

            // every generated voice line must have cues; pick the line with the most varied mouth shapes
            AudioLibrary.VoiceEntry entry = null;
            int bestShapes = 0, voiced = 0;
            foreach (var v in audio.voices)
            {
                if (v == null || v.clip == null) continue;
                voiced++;
                var tr = audio.lipSync.Find(v.clip);
                Assert.IsNotNull(tr, "cues for " + v.key);
                var seen = new HashSet<MouthShape>();
                foreach (var c in tr.cues) seen.Add(c.shape);
                if (seen.Count > bestShapes) { bestShapes = seen.Count; entry = v; }
            }
            Assert.Greater(voiced, 0, "generated voice lines exist");
            Assert.IsNotNull(entry);
            Assert.GreaterOrEqual(bestShapes, 4, "generated cues use several mouth shapes");
            var track = audio.lipSync.Find(entry.clip);
            float length = Mathf.Max(track.duration, entry.clip.length);

            var shapes = new List<string>();
            for (int i = 1; i < NpcLipSync.VisemeNames.Length; i++) shapes.Add(NpcLipSync.VisemeNames[i]);
            shapes.Add(NpcLipSync.JawName);
            var smr = MakeFace(shapes.ToArray());
            var root = smr.transform.parent.gameObject;
            var play = new FakePlayback { clip = entry.clip, playing = true };
            var lip = root.AddComponent<NpcLipSync>();
            lip.playbackOverride = play.Probe;
            lip.deltaTimeOverride = SimStep;
            yield return null;

            var dominant = new HashSet<int>();
            float maxJaw = 0f;
            int frames = Mathf.CeilToInt(length / SimStep) + 1;   // bounded by clip length in simulated time
            for (int f = 0; f < frames; f++)
            {
                play.time = f * SimStep;
                yield return null;
                int best = -1;
                float bw = 15f;
                for (int i = 1; i < NpcLipSync.VisemeNames.Length; i++)
                {
                    float w = W(smr, NpcLipSync.VisemeNames[i]);
                    if (w > bw) { bw = w; best = i; }
                }
                if (best > 0) dominant.Add(best);
                maxJaw = Mathf.Max(maxJaw, W(smr, NpcLipSync.JawName));
            }
            Assert.AreSame(entry.clip, lip.CurrentTrack != null ? lip.CurrentTrack.clip : null);
            Assert.GreaterOrEqual(dominant.Count, 3, "several different mouth shapes during the line (" + entry.key + ")");
            Assert.Greater(maxJaw, 5f);

            play.playing = false;   // the line ended: the mouth settles
            for (int i = 0; i < 180; i++) yield return null;
            Assert.Less(lip.TalkingWeight, 0.2f, "settles after the line");
            for (int i = 1; i < NpcLipSync.VisemeNames.Length; i++) Assert.Less(W(smr, NpcLipSync.VisemeNames[i]), 1f);
        }
    }
}
