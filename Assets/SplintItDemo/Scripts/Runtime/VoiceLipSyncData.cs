using System;
using System.Collections.Generic;
using UnityEngine;

namespace SplintIt
{
    /// <summary>Rhubarb Lip Sync mouth shapes. X = rest (all viseme keys at zero); A..H map to the
    /// "Viseme_A".."Viseme_H" blendshapes on the hiker's head.</summary>
    public enum MouthShape : byte
    {
        X = 0,  // rest / idle
        A = 1,  // closed lips: M, B, P
        B = 2,  // slightly open, clenched teeth: most consonants (K, S, T), EE
        C = 3,  // open: EH, AE
        D = 4,  // wide open: AA
        E = 5,  // slightly rounded: AO, ER
        F = 6,  // puckered: UW, OW, W
        G = 7,  // upper teeth on lower lip: F, V
        H = 8   // tongue up: long L
    }

    /// <summary>Mouth cues for every generated voice clip (written by the editor's AudioAssetGenerator from
    /// Rhubarb Lip Sync output, or from an audio-envelope heuristic when Rhubarb is not installed).
    /// Looked up by clip at runtime by <see cref="NpcLipSync"/>.</summary>
    public class VoiceLipSyncData : ScriptableObject
    {
        [Serializable]
        public struct Cue
        {
            [Tooltip("Start time of this mouth shape in clip seconds; it lasts until the next cue.")]
            public float time;
            public MouthShape shape;

            public Cue(float time, MouthShape shape) { this.time = time; this.shape = shape; }
        }

        [Serializable]
        public class Track
        {
            public string key;
            public AudioClip clip;
            [Tooltip("Clip length in seconds (end of the last cue).")]
            public float duration;
            public Cue[] cues = new Cue[0];
            [Tooltip("rhubarb | heuristic")]
            public string source;
            [Tooltip("Spoken text and sample count the cues were made for (regeneration check).")]
            public string spoken;
            public int samples;
            [Tooltip("Seconds of synthetic breath before the speech (0 = none).")]
            public float breathEnd;
        }

        public Track[] tracks = new Track[0];

        Dictionary<AudioClip, Track> index;

        public Track Find(AudioClip clip)
        {
            if (clip == null || tracks == null) return null;
            if (index == null)
            {
                index = new Dictionary<AudioClip, Track>();
                foreach (var t in tracks)
                    if (t != null && t.clip != null && t.cues != null && t.cues.Length > 0) index[t.clip] = t;
            }
            index.TryGetValue(clip, out var hit);
            return hit;
        }

        public Track FindKey(string key)
        {
            if (tracks == null || string.IsNullOrEmpty(key)) return null;
            foreach (var t in tracks) if (t != null && t.key == key) return t;
            return null;
        }

        /// <summary>Drop the lookup cache (after the editor rewrites <see cref="tracks"/>).</summary>
        public void Invalidate() { index = null; }

        void OnValidate() { index = null; }
    }

    /// <summary>Cue lookup and co-articulated blending. Pure functions, allocation-free.</summary>
    public static class LipSyncMath
    {
        public const int ShapeCount = 9;

        /// <summary>How far each shape opens the jaw (0..1), used to drive "JawOpen" and as a fallback
        /// when the mesh has no visemes.</summary>
        public static readonly float[] ShapeJaw = { 0f, 0f, 0.18f, 0.5f, 0.85f, 0.42f, 0.2f, 0.12f, 0.32f };

        /// <summary>Index of the cue active at time t (last cue with time &lt;= t), or -1 before the first.</summary>
        public static int FindCue(VoiceLipSyncData.Cue[] cues, float t)
        {
            if (cues == null || cues.Length == 0 || t < cues[0].time) return -1;
            int lo = 0, hi = cues.Length - 1;
            while (lo < hi)
            {
                int mid = (lo + hi + 1) >> 1;
                if (cues[mid].time <= t) lo = mid; else hi = mid - 1;
            }
            return lo;
        }

        static float Smooth01(float x)
        {
            if (x <= 0f) return 0f;
            if (x >= 1f) return 1f;
            return x * x * (3f - 2f * x);
        }

        /// <summary>Writes the target weight (0..1) of each <see cref="MouthShape"/> at time t into weights
        /// (length &gt;= <see cref="ShapeCount"/>). Each cue fades in over [start - blend/2, start + blend/2] and out
        /// over [end - blend/2, end + blend/2]; with smoothstep ramps neighbouring cues sum to 1, and cues shorter
        /// than the blend never reach full weight (natural co-articulation). Returns the jaw opening implied by the
        /// blend (0..1).</summary>
        public static float Evaluate(VoiceLipSyncData.Cue[] cues, float duration, float t, float blend, float[] weights)
        {
            for (int s = 0; s < ShapeCount; s++) weights[s] = 0f;
            if (cues == null || cues.Length == 0) { weights[0] = 1f; return 0f; }
            float h = Mathf.Max(0.001f, blend * 0.5f);
            int i = FindCue(cues, t + h);
            if (i < 0) { weights[0] = 1f; return 0f; }
            float end = i + 1 < cues.Length ? cues[i + 1].time : Mathf.Max(duration, cues[i].time);
            float jaw = 0f;
            for (int k = i; k >= 0; k--)
            {
                float s0 = cues[k].time;
                float e0 = k + 1 < cues.Length ? cues[k + 1].time : end;
                if (e0 + h <= t) break;
                float w = Smooth01((t - (s0 - h)) / (2f * h)) * (1f - Smooth01((t - (e0 - h)) / (2f * h)));
                if (k == cues.Length - 1 && e0 <= s0) w = Smooth01((t - (s0 - h)) / (2f * h));
                if (w <= 0f) continue;
                int shape = (int)cues[k].shape;
                if (shape < 0 || shape >= ShapeCount) shape = 0;
                weights[shape] = Mathf.Min(1f, weights[shape] + w);
                jaw += w * ShapeJaw[shape];
            }
            return Mathf.Clamp01(jaw);
        }

        /// <summary>The shape a letter group most likely shows (used by the text heuristic).</summary>
        public static MouthShape ShapeFor(string word, int i, out int consumed)
        {
            consumed = 1;
            char c = word[i];
            char n = i + 1 < word.Length ? word[i + 1] : '\0';
            switch (c)
            {
                case 'm': case 'b': case 'p': return MouthShape.A;
                case 'f': case 'v': return MouthShape.G;
                case 'l': return MouthShape.H;
                case 'w': return MouthShape.F;
                case 'o':
                    if (n == 'o' || n == 'u' || n == 'w') { consumed = 2; return MouthShape.F; }
                    return MouthShape.E;
                case 'u': return MouthShape.F;
                case 'a':
                    if (n == 'h' || n == 'r' || n == 'a') { consumed = 2; return MouthShape.D; }
                    if (n == 'y' || n == 'i') { consumed = 2; return MouthShape.C; }
                    return MouthShape.C;
                case 'e':
                    if (n == 'e' || n == 'a') { consumed = 2; return MouthShape.B; }
                    if (n == 'r') { consumed = 2; return MouthShape.E; }
                    return MouthShape.C;
                case 'i': return n == 'g' ? MouthShape.C : MouthShape.B;
                case 'y': return MouthShape.B;
                case 't': case 's': case 'c':
                    if (n == 'h') consumed = 2;
                    return MouthShape.B;
                default: return MouthShape.B;
            }
        }

        static bool IsVowelShape(MouthShape s) { return s == MouthShape.C || s == MouthShape.D || s == MouthShape.E || s == MouthShape.F; }

        /// <summary>Approximate cues from the audio envelope + the spoken text, for machines without Rhubarb.
        /// Voiced segments come from a 10 ms RMS envelope; the words' letters are spread over them (vowels get
        /// twice the time of consonants) and silences become X. Editor-time only (allocates).</summary>
        public static List<VoiceLipSyncData.Cue> Heuristic(float[] samples, int rate, string text)
        {
            var cues = new List<VoiceLipSyncData.Cue>();
            if (samples == null || samples.Length == 0 || rate <= 0) { cues.Add(new VoiceLipSyncData.Cue(0f, MouthShape.X)); return cues; }
            int hop = Mathf.Max(1, rate / 100);
            int frames = samples.Length / hop;
            var env = new float[Mathf.Max(1, frames)];
            float peak = 0f;
            for (int f = 0; f < frames; f++)
            {
                double acc = 0;
                for (int j = 0; j < hop; j++) { float v = samples[f * hop + j]; acc += v * v; }
                env[f] = (float)Math.Sqrt(acc / hop);
                peak = Mathf.Max(peak, env[f]);
            }
            float thr = Mathf.Max(0.004f, peak * 0.12f);

            // voiced segments (frame ranges), closing gaps < 60 ms and dropping blips < 40 ms
            var seg = new List<Vector2Int>();
            int start = -1;
            for (int f = 0; f <= frames; f++)
            {
                bool on = f < frames && env[f] > thr;
                if (on && start < 0) start = f;
                if (!on && start >= 0) { seg.Add(new Vector2Int(start, f)); start = -1; }
            }
            for (int k = seg.Count - 1; k > 0; k--)
                if (seg[k].x - seg[k - 1].y < 6) { seg[k - 1] = new Vector2Int(seg[k - 1].x, seg[k].y); seg.RemoveAt(k); }
            seg.RemoveAll(s => s.y - s.x < 4);

            // tokens from the text
            var shapes = new List<MouthShape>();
            var weightsList = new List<float>();
            string lower = (text ?? "").ToLowerInvariant();
            foreach (var raw in lower.Split(new[] { ' ', ',', '.', '!', '?', ';', ':', '-', '\'', '"' }, StringSplitOptions.RemoveEmptyEntries))
            {
                string w = raw;
                if (w.Length > 2 && w[w.Length - 1] == 'e' && "aeiou".IndexOf(w[w.Length - 2]) < 0) w = w.Substring(0, w.Length - 1); // silent e
                for (int i = 0; i < w.Length;)
                {
                    if (!char.IsLetter(w[i])) { i++; continue; }
                    var s = ShapeFor(w, i, out int used);
                    i += used;
                    if (w[i - used] == 'h' && used == 1) continue;   // lone h: breath, no own shape
                    shapes.Add(s);
                    weightsList.Add(IsVowelShape(s) ? 2f : 1f);
                }
            }

            float secPerFrame = hop / (float)rate;
            cues.Add(new VoiceLipSyncData.Cue(0f, MouthShape.X));
            if (seg.Count == 0) return cues;
            if (shapes.Count == 0) { shapes.Add(MouthShape.C); weightsList.Add(2f); }

            int voicedFrames = 0;
            foreach (var s in seg) voicedFrames += s.y - s.x;
            float totalW = 0f;
            foreach (var w in weightsList) totalW += w;

            int tok = 0;
            float consumedW = 0f, framesBefore = 0f;
            foreach (var s in seg)
            {
                float segFrames = s.y - s.x;
                float wEnd = (framesBefore + segFrames) / voicedFrames * totalW;   // weight budget up to this segment's end
                float t = s.x * secPerFrame;
                float tEnd = s.y * secPerFrame;
                // tokens whose weight midpoint falls in this segment
                int first = tok;
                float segW = 0f;
                while (tok < shapes.Count && (consumedW + weightsList[tok] * 0.5f <= wEnd || seg[seg.Count - 1] == s))
                {
                    segW += weightsList[tok];
                    consumedW += weightsList[tok];
                    tok++;
                }
                if (tok == first) { AddCue(cues, t, MouthShape.C); }
                else
                {
                    float span = tEnd - t;
                    for (int k = first; k < tok; k++)
                    {
                        AddCue(cues, t, shapes[k]);
                        t += span * weightsList[k] / segW;
                    }
                }
                AddCue(cues, tEnd, MouthShape.X);
                framesBefore += segFrames;
            }
            // merge cues shorter than 35 ms into their predecessor
            for (int k = cues.Count - 2; k >= 1; k--)
                if (cues[k + 1].time - cues[k].time < 0.035f) cues.RemoveAt(k);
            for (int k = cues.Count - 1; k >= 1; k--)
                if (cues[k].shape == cues[k - 1].shape) cues.RemoveAt(k);
            return cues;
        }

        static void AddCue(List<VoiceLipSyncData.Cue> cues, float t, MouthShape s)
        {
            if (cues.Count > 0 && Mathf.Abs(cues[cues.Count - 1].time - t) < 1e-4f) { cues[cues.Count - 1] = new VoiceLipSyncData.Cue(t, s); return; }
            cues.Add(new VoiceLipSyncData.Cue(t, s));
        }
    }
}
