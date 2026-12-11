using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;

namespace SplintIt.Tests
{
    public class LipSyncTests
    {
        static VoiceLipSyncData.Cue C(float t, MouthShape s) { return new VoiceLipSyncData.Cue(t, s); }

        static readonly VoiceLipSyncData.Cue[] Cues =
        {
            C(0f, MouthShape.X), C(0.1f, MouthShape.A), C(0.25f, MouthShape.D), C(0.5f, MouthShape.F), C(0.52f, MouthShape.B), C(0.7f, MouthShape.X)
        };

        [Test]
        public void FindCue_ReturnsLastCueAtOrBeforeTime()
        {
            Assert.AreEqual(-1, LipSyncMath.FindCue(Cues, -0.01f));
            Assert.AreEqual(0, LipSyncMath.FindCue(Cues, 0f));
            Assert.AreEqual(0, LipSyncMath.FindCue(Cues, 0.099f));
            Assert.AreEqual(1, LipSyncMath.FindCue(Cues, 0.1f));
            Assert.AreEqual(2, LipSyncMath.FindCue(Cues, 0.3f));
            Assert.AreEqual(5, LipSyncMath.FindCue(Cues, 9f));
            Assert.AreEqual(-1, LipSyncMath.FindCue(new VoiceLipSyncData.Cue[0], 1f));
            Assert.AreEqual(-1, LipSyncMath.FindCue(null, 1f));
        }

        [Test]
        public void Evaluate_MidCue_IsFullyThatShape()
        {
            var w = new float[LipSyncMath.ShapeCount];
            float jaw = LipSyncMath.Evaluate(Cues, 1f, 0.375f, 0.08f, w);
            Assert.AreEqual(1f, w[(int)MouthShape.D], 1e-4f);
            for (int s = 0; s < w.Length; s++) if (s != (int)MouthShape.D) Assert.AreEqual(0f, w[s], 1e-4f, "shape " + s);
            Assert.AreEqual(LipSyncMath.ShapeJaw[(int)MouthShape.D], jaw, 1e-4f);
        }

        [Test]
        public void Evaluate_AtBoundary_CrossFadesHalfAndHalf()
        {
            var w = new float[LipSyncMath.ShapeCount];
            LipSyncMath.Evaluate(Cues, 1f, 0.25f, 0.08f, w);
            Assert.AreEqual(0.5f, w[(int)MouthShape.A], 1e-3f);
            Assert.AreEqual(0.5f, w[(int)MouthShape.D], 1e-3f);
            // a little before the boundary the old shape still dominates, a little after the new one
            LipSyncMath.Evaluate(Cues, 1f, 0.23f, 0.08f, w);
            Assert.Greater(w[(int)MouthShape.A], w[(int)MouthShape.D]);
            LipSyncMath.Evaluate(Cues, 1f, 0.27f, 0.08f, w);
            Assert.Greater(w[(int)MouthShape.D], w[(int)MouthShape.A]);
        }

        [Test]
        public void Evaluate_WeightsSumToOneAcrossLongCues()
        {
            var w = new float[LipSyncMath.ShapeCount];
            for (float t = 0.05f; t < 0.45f; t += 0.01f)
            {
                LipSyncMath.Evaluate(Cues, 1f, t, 0.08f, w);
                float sum = 0f;
                foreach (var v in w) sum += v;
                Assert.AreEqual(1f, sum, 1e-3f, "t=" + t);
            }
        }

        [Test]
        public void Evaluate_ShortCue_NeverReachesFullWeight()
        {
            // F lasts only 20 ms, much shorter than the 80 ms blend: co-articulation keeps it partial
            var w = new float[LipSyncMath.ShapeCount];
            float best = 0f;
            for (float t = 0.48f; t < 0.54f; t += 0.002f)
            {
                LipSyncMath.Evaluate(Cues, 1f, t, 0.08f, w);
                best = Mathf.Max(best, w[(int)MouthShape.F]);
            }
            Assert.Greater(best, 0.05f);
            Assert.Less(best, 0.6f);
        }

        [Test]
        public void Evaluate_EmptyOrBeforeStart_IsRest()
        {
            var w = new float[LipSyncMath.ShapeCount];
            Assert.AreEqual(0f, LipSyncMath.Evaluate(null, 1f, 0.2f, 0.08f, w));
            Assert.AreEqual(1f, w[0]);
            var late = new[] { C(0.5f, MouthShape.D) };
            LipSyncMath.Evaluate(late, 1f, 0.1f, 0.08f, w);
            Assert.AreEqual(1f, w[0]);
            Assert.AreEqual(0f, w[(int)MouthShape.D]);
        }

        [Test]
        public void Heuristic_FollowsVoicedSegments()
        {
            const int rate = 16000;
            var s = new float[rate];   // 1 s: voiced 0.1-0.4, silence, voiced 0.6-0.9
            for (int i = 0; i < s.Length; i++)
            {
                float t = i / (float)rate;
                bool on = (t > 0.1f && t < 0.4f) || (t > 0.6f && t < 0.9f);
                s[i] = on ? 0.5f * Mathf.Sin(2f * Mathf.PI * 180f * t) : 0f;
            }
            List<VoiceLipSyncData.Cue> cues = LipSyncMath.Heuristic(s, rate, "Ow, my arm");
            Assert.Greater(cues.Count, 3);
            Assert.AreEqual(0f, cues[0].time);
            Assert.AreEqual(MouthShape.X, cues[0].shape);
            for (int i = 1; i < cues.Count; i++) Assert.Greater(cues[i].time, cues[i - 1].time);
            var arr = cues.ToArray();
            Assert.AreEqual(MouthShape.X, arr[LipSyncMath.FindCue(arr, 0.5f)].shape, "silence gap is rest");
            Assert.AreNotEqual(MouthShape.X, arr[LipSyncMath.FindCue(arr, 0.25f)].shape, "voiced part moves the mouth");
            Assert.AreNotEqual(MouthShape.X, arr[LipSyncMath.FindCue(arr, 0.75f)].shape);
            Assert.AreEqual(MouthShape.X, arr[LipSyncMath.FindCue(arr, 0.97f)].shape);
            bool hasClosed = false;
            foreach (var c in cues) hasClosed |= c.shape == MouthShape.A;   // the "m" of "my"/"arm"
            Assert.IsTrue(hasClosed);
        }

        [Test]
        public void LipSyncData_FindsTrackByClip()
        {
            var data = ScriptableObject.CreateInstance<VoiceLipSyncData>();
            var clip = AudioClip.Create("t", 4800, 1, 48000, false);
            var other = AudioClip.Create("u", 4800, 1, 48000, false);
            data.tracks = new[] { new VoiceLipSyncData.Track { key = "k", clip = clip, duration = 0.1f, cues = new[] { C(0f, MouthShape.B) } } };
            Assert.AreEqual("k", data.Find(clip).key);
            Assert.IsNull(data.Find(other));
            Assert.IsNull(data.Find(null));
            Assert.AreEqual("k", data.FindKey("k").key);
            Object.DestroyImmediate(data);
            Object.DestroyImmediate(clip);
            Object.DestroyImmediate(other);
        }

        [Test]
        public void VoiceLines_KeysUniqueAndAlternatesHaveABase()
        {
            var keys = new HashSet<string>();
            foreach (var l in AudioVoiceLines.All) Assert.IsTrue(keys.Add(l.key), "duplicate key " + l.key);
            foreach (var l in AudioVoiceLines.All) Assert.IsTrue(keys.Contains(l.group), l.key + " -> missing group base " + l.group);
            var texts = new HashSet<string>();
            foreach (var l in AudioVoiceLines.All) texts.Add(AudioVoiceLines.Normalize(l.text));
            foreach (var p in AudioVoiceLines.Pain) Assert.IsTrue(texts.Contains(AudioVoiceLines.Normalize(p)), p);
            foreach (var h in AudioVoiceLines.Hints) Assert.IsTrue(texts.Contains(AudioVoiceLines.Normalize(h)), h);
            Assert.IsTrue(texts.Contains(AudioVoiceLines.Normalize(AudioVoiceLines.Briefing)));
            // the lines DemoFlow asks for must still find a voice (they are kept as triggers)
            var triggers = new HashSet<string>();
            foreach (var l in AudioVoiceLines.All) triggers.Add(AudioVoiceLines.Normalize(l.trigger));
            foreach (var demo in new[] { "Ow... my arm! Can you help me?", "Whoa-!", "Aah! My arm...", "Thanks for helping. Take your time.",
                     "It really hurts... please hurry!", "Okay, that gives my arm something firm.", "That's softer. Better!",
                     "Almost there... hold it snug.", "That feels steady. Can you check it?", "Thank you! That feels so much better.",
                     "It still hurts... let's try again." })
                Assert.IsTrue(triggers.Contains(AudioVoiceLines.Normalize(demo)), demo);
        }

        [Test]
        public void PickVoice_AlternatesNeverRepeatBackToBack()
        {
            var lib = ScriptableObject.CreateInstance<AudioLibrary>();
            var clips = new List<AudioClip>();
            AudioLibrary.VoiceEntry E(string key, string text, string group)
            {
                var c = AudioClip.Create(key, 100, 1, 48000, false);
                clips.Add(c);
                return new AudioLibrary.VoiceEntry { key = key, text = text, clip = c, group = group };
            }
            lib.voices = new[] { E("a", "Hello there.", "a"), E("a_b", "Hi there.", "a"), E("a_c", "Hey.", "a"), E("solo", "Only me.", "solo") };
            var seen = new HashSet<string>();
            AudioLibrary.VoiceEntry last = null;
            for (int i = 0; i < 200; i++)
            {
                var v = lib.PickVoice("Hello there.", last);
                Assert.IsNotNull(v);
                Assert.AreNotSame(last, v);
                Assert.AreEqual("a", v.group);
                seen.Add(v.key);
                last = v;
            }
            Assert.AreEqual(3, seen.Count);
            // the group also remembers its own last take, even when other lines played in between
            AudioLibrary.VoiceEntry prevInGroup = lib.PickVoice("Hello there.", null);
            for (int i = 0; i < 100; i++)
            {
                lib.PickVoice("Only me.", null);
                var v = lib.PickVoice("Hello there.", lib.voices[3]);
                Assert.AreNotSame(prevInGroup, v);
                prevInGroup = v;
            }
            Assert.AreEqual("solo", lib.PickVoice("only me", null).key);
            Assert.AreEqual("solo", lib.PickVoice("Only me.", lib.voices[3]).key, "a single take may repeat");
            Assert.IsNull(lib.PickVoice("unknown line", null));
            Object.DestroyImmediate(lib);
            foreach (var c in clips) Object.DestroyImmediate(c);
        }
    }
}
