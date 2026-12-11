using System;
using UnityEngine;

namespace SplintIt.EditorTools
{
    /// <summary>
    /// Offline "performance" pass for a synthesised voice line (Piper or SAPI, any rate) -> 48 kHz mono:
    ///   1. trim silence, 2. breathiness (band-passed noise riding the speech envelope) and a pained tremor
    ///   (5.3 Hz amplitude + tiny pitch wobble) scaled by the line's strain, 3. soft saturation for strain,
    ///   4. mood pitch/tempo (Hurt slightly higher/tenser, Relieved slightly lower/slower, +/-0.8 % per line) while
    ///   resampling to 48 kHz (Lanczos), 5. a synthetic breath before the line (shaky inhale, sharp gasp, shaky
    ///   exhale or relief sigh), 6. small-room early reflections, 7. EBU R128 / BS.1770 loudness normalisation to
    ///   -16 LUFS with a -1 dBFS look-ahead peak limiter, 8. a very low room-tone bed (-62 dBFS) and edge fades.
    /// Deterministic per line key. Bump <see cref="Version"/> when the sound changes so clips regenerate.
    /// </summary>
    public static class VoicePostProcess
    {
        public const int OutRate = 48000;
        public const string Version = "pp5";
        public const float TargetLufs = -16f;
        const float Ceiling = 0.89f;   // ~ -1 dBFS

        public struct Mood
        {
            public float pitch, tremolo, vibratoMs, breathiness, drive;
        }

        public static Mood MoodFor(AudioVoiceLines.Line line)
        {
            float s = Mathf.Clamp01(line.strain);
            switch (line.mood)
            {
                case NpcReaction.Mood.Relieved:
                    return new Mood { pitch = 0.982f, tremolo = 0.01f * s, vibratoMs = 0f, breathiness = 0.07f + 0.05f * s, drive = 1f };
                case NpcReaction.Mood.Steadier:
                    return new Mood { pitch = 1.006f, tremolo = 0.035f * s, vibratoMs = 0.12f * s, breathiness = 0.08f + 0.1f * s, drive = 1f + 0.6f * s };
                default:
                    return new Mood { pitch = 1.022f, tremolo = 0.06f * s, vibratoMs = 0.22f * s, breathiness = 0.09f + 0.15f * s, drive = 1f + 1.3f * s };
            }
        }

        /// <summary>Processes one line. <paramref name="breathEnd"/> = seconds of breath before the speech (0 if none).</summary>
        public static float[] Process(float[] raw, int rate, AudioVoiceLines.Line line, out float breathEnd)
        {
            var rng = new System.Random(StableHash(line.key));
            var m = MoodFor(line);
            float[] x = Trim(raw, rate, 0.015f, 0.12f);
            Scale(x, 0.5f / Mathf.Max(1e-6f, Peak(x)));
            float maxPause = line.mood == NpcReaction.Mood.Hurt ? 0.26f : line.mood == NpcReaction.Mood.Steadier ? 0.32f : 0.4f;
            x = CapPauses(x, rate, maxPause);

            AddBreathiness(x, rate, m.breathiness, rng);
            if (m.tremolo > 0f || m.vibratoMs > 0f) x = Tremor(x, rate, m.tremolo, m.vibratoMs, (float)rng.NextDouble() * 6.28f);
            if (m.drive > 1.01f) Saturate(x, m.drive);

            float pitch = m.pitch * (1f + ((float)rng.NextDouble() - 0.5f) * 0.016f);
            float[] y = Resample(x, rate, OutRate, pitch);

            float[] breath = BreathFor(line, rng, out float gap);
            breathEnd = 0f;
            int lead = OutRate / 100;   // 10 ms
            int pre = breath != null ? breath.Length + Mathf.RoundToInt(gap * OutRate) : 0;
            int tail = OutRate * 45 / 1000;
            var z = new float[lead + pre + y.Length + tail];
            if (breath != null)
            {
                float rel = 0.5f * (line.breath == AudioVoiceLines.Breath.Sigh ? 0.3f : 0.22f);   // breath peak vs speech peak
                Scale(breath, rel / Mathf.Max(1e-6f, Peak(breath)));
                Array.Copy(breath, 0, z, lead, breath.Length);
                breathEnd = (lead + breath.Length) / (float)OutRate;
            }
            Array.Copy(y, 0, z, lead + pre, y.Length);

            z = EarlyReflections(z, OutRate);
            float lufs = IntegratedLoudness(z, OutRate);
            if (!float.IsNegativeInfinity(lufs)) Scale(z, Mathf.Pow(10f, (TargetLufs - lufs) / 20f));
            Limit(z, OutRate, Ceiling);
            AddRoomTone(z, OutRate, rng);
            Fade(z, OutRate / 250);
            for (int i = 0; i < z.Length; i++) if (float.IsNaN(z[i]) || float.IsInfinity(z[i])) z[i] = 0f;   // never write garbage
            return z;
        }

        public static int StableHash(string s)
        {
            unchecked
            {
                int h = 23;
                foreach (char c in s ?? "") h = h * 31 + c;
                return h & 0x7fffffff;
            }
        }

        // ------------------------------------------------------------------ basics

        static float Peak(float[] d)
        {
            float m = 0f;
            foreach (float v in d) m = Mathf.Max(m, Mathf.Abs(v));
            return m;
        }

        static void Scale(float[] d, float g) { for (int i = 0; i < d.Length; i++) d[i] *= g; }

        static void Fade(float[] d, int n)
        {
            n = Mathf.Min(n, d.Length / 2);
            for (int i = 0; i < n; i++)
            {
                float g = i / (float)n;
                d[i] *= g;
                d[d.Length - 1 - i] *= g;
            }
        }

        public static float[] Trim(float[] d, int rate, float pre, float post)
        {
            float thr = Mathf.Max(0.003f, Peak(d) * 0.02f);
            int a = 0, b = d.Length - 1;
            while (a < d.Length && Mathf.Abs(d[a]) < thr) a++;
            while (b > a && Mathf.Abs(d[b]) < thr) b--;
            if (a >= d.Length) return new float[1];
            a = Mathf.Max(0, a - Mathf.RoundToInt(pre * rate));
            b = Mathf.Min(d.Length - 1, b + Mathf.RoundToInt(post * rate));
            var o = new float[b - a + 1];
            Array.Copy(d, a, o, 0, o.Length);
            Fade(o, rate / 200);
            return o;
        }

        /// <summary>Shortens silences longer than <paramref name="maxPause"/> (TTS sentence gaps are too long for
        /// someone in pain), with 8 ms crossfades.</summary>
        public static float[] CapPauses(float[] d, int rate, float maxPause)
        {
            int hop = Mathf.Max(1, rate / 100);
            float thr = Peak(d) * 0.006f;   // ~ -45 dB below peak
            int maxLen = Mathf.RoundToInt(maxPause * rate);
            int xf = rate / 125;
            var o = new System.Collections.Generic.List<float>(d.Length);
            int i = 0;
            while (i < d.Length)
            {
                // find a quiet run starting at i
                int j = i;
                while (j + hop <= d.Length && FrameRms(d, j, hop) < thr) j += hop;
                int run = j - i;
                if (run > maxLen && i > 0 && j < d.Length)
                {
                    int keep = maxLen / 2;
                    for (int k = 0; k < keep; k++) o.Add(d[i + k]);
                    int resume = j - keep;
                    // crossfade the end of the kept head into the tail (both quiet, so this is just a safety)
                    for (int k = 0; k < xf && o.Count > 0 && resume + k < d.Length; k++)
                    {
                        int idx = o.Count - xf + k;
                        if (idx < 0) continue;
                        float g = k / (float)xf;
                        o[idx] = o[idx] * (1f - g) + d[resume - xf + k] * g;
                    }
                    for (int k = resume; k < j; k++) o.Add(d[k]);
                    i = j;
                }
                else if (run > 0) { for (int k = i; k < j; k++) o.Add(d[k]); i = j; }
                else { int e = Mathf.Min(d.Length, i + hop); for (int k = i; k < e; k++) o.Add(d[k]); i = e; }
            }
            return o.ToArray();
        }

        static float FrameRms(float[] d, int start, int n)
        {
            double acc = 0;
            for (int k = start; k < start + n; k++) acc += d[k] * d[k];
            return (float)Math.Sqrt(acc / n);
        }

        static float Noise(System.Random r) { return (float)(r.NextDouble() * 2.0 - 1.0); }

        /// <summary>RBJ biquad (direct form I).</summary>
        struct Biquad
        {
            float b0, b1, b2, a1, a2, x1, x2, y1, y2;

            public static Biquad Make(double b0, double b1, double b2, double a0, double a1, double a2)
            {
                return new Biquad { b0 = (float)(b0 / a0), b1 = (float)(b1 / a0), b2 = (float)(b2 / a0), a1 = (float)(a1 / a0), a2 = (float)(a2 / a0) };
            }

            public static Biquad BandPass(float f, float q, int rate)
            {
                double w = 2 * Math.PI * f / rate, al = Math.Sin(w) / (2 * q), c = Math.Cos(w);
                return Make(al, 0, -al, 1 + al, -2 * c, 1 - al);
            }

            public static Biquad LowPass(float f, float q, int rate)
            {
                double w = 2 * Math.PI * f / rate, al = Math.Sin(w) / (2 * q), c = Math.Cos(w);
                return Make((1 - c) / 2, 1 - c, (1 - c) / 2, 1 + al, -2 * c, 1 - al);
            }

            public static Biquad HighPass(float f, float q, int rate)
            {
                double w = 2 * Math.PI * f / rate, al = Math.Sin(w) / (2 * q), c = Math.Cos(w);
                return Make((1 + c) / 2, -(1 + c), (1 + c) / 2, 1 + al, -2 * c, 1 - al);
            }

            /// <summary>BS.1770 K-weighting stage 1 (pre-filter shelf), any sample rate.</summary>
            public static Biquad KShelf(int rate)
            {
                double K = Math.Tan(Math.PI * 1681.974450955533 / rate), Q = 0.7071752369554196;
                double Vh = Math.Pow(10, 3.999843853973347 / 20), Vb = Math.Pow(Vh, 0.4996667741545416);
                return Make(Vh + Vb * K / Q + K * K, 2 * (K * K - Vh), Vh - Vb * K / Q + K * K, 1 + K / Q + K * K, 2 * (K * K - 1), 1 - K / Q + K * K);
            }

            /// <summary>BS.1770 K-weighting stage 2 (RLB high-pass), any sample rate.</summary>
            public static Biquad KHighPass(int rate)
            {
                double K = Math.Tan(Math.PI * 38.13547087602444 / rate), Q = 0.5003270373238773;
                double a0 = 1 + K / Q + K * K;
                return Make(a0, -2 * a0, a0, a0, 2 * (K * K - 1), 1 - K / Q + K * K);
            }

            public float Run(float x)
            {
                float y = b0 * x + b1 * x1 + b2 * x2 - a1 * y1 - a2 * y2;
                x2 = x1; x1 = x; y2 = y1; y1 = y;
                return y;
            }
        }

        // ------------------------------------------------------------------ performance

        static void AddBreathiness(float[] x, int rate, float amount, System.Random rng)
        {
            if (amount <= 0f) return;
            var bp = Biquad.BandPass(2600f, 0.55f, rate);
            var hp = Biquad.HighPass(900f, 0.7f, rate);
            float env = 0f;
            float att = 1f - Mathf.Exp(-1f / (0.004f * rate));
            float rel = 1f - Mathf.Exp(-1f / (0.035f * rate));
            for (int i = 0; i < x.Length; i++)
            {
                float a = Mathf.Abs(x[i]);
                env += (a - env) * (a > env ? att : rel);
                float n = hp.Run(bp.Run(Noise(rng)));
                x[i] += n * env * amount * 2.2f;
            }
        }

        static float[] Tremor(float[] x, int rate, float tremolo, float vibratoMs, float phase)
        {
            float depth = vibratoMs * 0.001f * rate;
            var o = new float[x.Length];
            for (int i = 0; i < x.Length; i++)
            {
                float t = i / (float)rate;
                float wob = Mathf.Sin(2f * Mathf.PI * 5.3f * t + phase + 0.8f * Mathf.Sin(2f * Mathf.PI * 0.7f * t));
                float pos = i - depth * wob;   // centred fractional delay (no net shift)
                int k = Mathf.FloorToInt(pos);
                float f = pos - k;
                float a = k >= 0 && k < x.Length ? x[k] : 0f;
                float b = k + 1 >= 0 && k + 1 < x.Length ? x[k + 1] : 0f;
                o[i] = (a + (b - a) * f) * (1f + tremolo * wob);
            }
            return o;
        }

        static void Saturate(float[] x, float drive)
        {
            float norm = 1f / (float)Math.Tanh(drive * 0.5f) * 0.5f;
            for (int i = 0; i < x.Length; i++) x[i] = (float)Math.Tanh(x[i] * drive) * norm;
        }

        /// <summary>Lanczos (a=4) resampling; pitch &gt; 1 plays the line faster and higher (tape-style).</summary>
        public static float[] Resample(float[] x, int inRate, int outRate, float pitch)
        {
            double step = pitch * inRate / (double)outRate;
            int n = Math.Max(1, (int)((x.Length - 1) / step));
            var o = new float[n];
            const int A = 4;
            double fc = Math.Min(1.0, 1.0 / step);   // anti-alias when decimating
            for (int i = 0; i < n; i++)
            {
                double pos = i * step;
                int c = (int)Math.Floor(pos);
                double sum = 0, wsum = 0;
                for (int k = c - A + 1; k <= c + A; k++)
                {
                    double d = (pos - k) * fc;
                    double w = Lanczos(d, A);
                    if (k >= 0 && k < x.Length) sum += x[k] * w;
                    wsum += w;
                }
                o[i] = (float)(wsum != 0 ? sum / wsum : 0);
            }
            return o;
        }

        static double Lanczos(double x, int a)
        {
            if (Math.Abs(x) < 1e-9) return 1;
            if (Math.Abs(x) >= a) return 0;
            double px = Math.PI * x;
            return a * Math.Sin(px) * Math.Sin(px / a) / (px * px);
        }

        // ------------------------------------------------------------------ breaths

        static float[] BreathFor(AudioVoiceLines.Line line, System.Random rng, out float gap)
        {
            gap = 0f;
            switch (line.breath)
            {
                case AudioVoiceLines.Breath.Inhale: gap = 0.07f + (float)rng.NextDouble() * 0.05f; return Inhale(rng, 0.36f + (float)rng.NextDouble() * 0.1f, 1700f, 7.5f);
                case AudioVoiceLines.Breath.Gasp: gap = 0.035f; return Inhale(rng, 0.17f + (float)rng.NextDouble() * 0.04f, 2700f, 0f);
                case AudioVoiceLines.Breath.Exhale: gap = 0.12f; return Exhale(rng, 0.42f, false);
                case AudioVoiceLines.Breath.Sigh: gap = 0.16f; return Exhale(rng, 0.62f, true);
                default: return null;
            }
        }

        static float[] Inhale(System.Random rng, float len, float centre, float shake)
        {
            int n = Mathf.RoundToInt(len * OutRate);
            var d = new float[n];
            var bp = Biquad.BandPass(centre, 1.1f, OutRate);
            var bp2 = Biquad.BandPass(centre * 1.9f, 1.6f, OutRate);
            float sharp = shake <= 0f ? 1f : 0f;
            for (int i = 0; i < n; i++)
            {
                float u = i / (float)n;
                // gasp: fast attack, quick cut; inhale: rising swell with a trembling hiss
                float env = sharp > 0f ? Mathf.Min(1f, u * 12f) * Mathf.Pow(Mathf.Max(0f, 1f - u), 0.6f)
                                       : Mathf.Max(0f, Mathf.Sin(Mathf.PI * Mathf.Min(1f, u * 1.1f))) * (0.55f + 0.45f * u);
                float trem = shake > 0f ? 0.72f + 0.28f * Mathf.Sin(2f * Mathf.PI * shake * u * len) : 1f;
                float nz = Noise(rng);
                d[i] = (bp.Run(nz) + 0.45f * bp2.Run(nz)) * env * trem;
            }
            return d;
        }

        static float[] Exhale(System.Random rng, float len, bool relief)
        {
            int n = Mathf.RoundToInt(len * OutRate);
            var d = new float[n];
            var bp = Biquad.BandPass(relief ? 750f : 1100f, 0.8f, OutRate);
            var lp = Biquad.LowPass(relief ? 1800f : 2600f, 0.7f, OutRate);
            double ph = 0;
            float hz = relief ? 118f : 135f;
            for (int i = 0; i < n; i++)
            {
                float u = i / (float)n;
                float env = Mathf.Pow(Mathf.Max(0f, Mathf.Sin(Mathf.PI * Mathf.Min(1f, u * 1.05f))), 0.7f) * (1f - 0.45f * u);
                float shake = relief ? 1f : 0.8f + 0.2f * Mathf.Sin(2f * Mathf.PI * 6.2f * u * len);
                ph += 2 * Math.PI * hz * (1f - 0.1f * u) / OutRate;
                // relief sigh: a faint voiced "hhhaah" hum under the air
                float hum = relief ? (float)(Math.Sin(ph) + 0.35 * Math.Sin(2 * ph) + 0.12 * Math.Sin(3 * ph)) * 0.16f * Mathf.Sin(Mathf.PI * Mathf.Clamp01(u * 1.4f)) : 0f;
                d[i] = (lp.Run(bp.Run(Noise(rng))) * 1.2f + hum) * env * shake;
            }
            return d;
        }

        // ------------------------------------------------------------------ space + level

        static float[] EarlyReflections(float[] x, int rate)
        {
            float[] ms = { 6.1f, 9.7f, 13.9f, 19.3f, 26.8f, 34.2f };
            float[] g = { 0.13f, 0.1f, 0.08f, 0.06f, 0.045f, 0.03f };
            var lp = Biquad.LowPass(3800f, 0.7f, rate);
            var dark = new float[x.Length];
            for (int i = 0; i < x.Length; i++) dark[i] = lp.Run(x[i]);
            var o = new float[x.Length];
            Array.Copy(x, o, x.Length);
            for (int k = 0; k < ms.Length; k++)
            {
                int d = Mathf.RoundToInt(ms[k] * 0.001f * rate);
                float s = (k & 1) == 0 ? g[k] : -g[k];
                for (int i = d; i < o.Length; i++) o[i] += dark[i - d] * s;
            }
            return o;
        }

        /// <summary>ITU-R BS.1770-4 integrated loudness (LUFS) of a mono signal, gated (-70 LUFS absolute,
        /// -10 LU relative) over 400 ms blocks with 75 % overlap (the whole clip if shorter).</summary>
        public static float IntegratedLoudness(float[] x, int rate)
        {
            // K-weighting: +4 dB high shelf at ~1.68 kHz, then a ~38 Hz high-pass
            var shelf = Biquad.KShelf(rate);
            var hp = Biquad.KHighPass(rate);
            var k = new float[x.Length];
            for (int i = 0; i < x.Length; i++) k[i] = hp.Run(shelf.Run(x[i]));
            int block = Mathf.Min(k.Length, Mathf.RoundToInt(0.4f * rate));
            int hop = Mathf.Max(1, block / 4);
            if (block <= 0) return float.NegativeInfinity;
            var ms = new System.Collections.Generic.List<double>();
            for (int s = 0; s + block <= k.Length; s += hop)
            {
                double acc = 0;
                for (int i = s; i < s + block; i++) acc += k[i] * k[i];
                ms.Add(acc / block);
            }
            double absGate = Math.Pow(10, (-70 + 0.691) / 10);
            double sum = 0; int cnt = 0;
            foreach (var v in ms) if (v > absGate) { sum += v; cnt++; }
            if (cnt == 0) return float.NegativeInfinity;
            double relGate = sum / cnt * Math.Pow(10, -10 / 10.0);
            sum = 0; cnt = 0;
            foreach (var v in ms) if (v > absGate && v > relGate) { sum += v; cnt++; }
            if (cnt == 0) return float.NegativeInfinity;
            return (float)(-0.691 + 10 * Math.Log10(sum / cnt));
        }

        /// <summary>Look-ahead (2 ms) peak limiter with an 80 ms release.</summary>
        static void Limit(float[] x, int rate, float ceiling)
        {
            int look = rate / 500;
            var need = new float[x.Length];
            for (int i = 0; i < x.Length; i++) { float a = Mathf.Abs(x[i]); need[i] = a > ceiling ? ceiling / a : 1f; }
            // running minimum over the look-ahead window (window is tiny, brute force is fine offline)
            var g = new float[x.Length];
            for (int i = 0; i < x.Length; i++)
            {
                float m = 1f;
                int end = Mathf.Min(x.Length - 1, i + look);
                for (int j = i; j <= end; j++) if (need[j] < m) m = need[j];
                g[i] = m;
            }
            float rel = 1f - Mathf.Exp(-1f / (0.08f * rate));
            float cur = 1f;
            for (int i = 0; i < x.Length; i++)
            {
                cur = g[i] < cur ? g[i] : cur + (g[i] - cur) * rel;
                x[i] = Mathf.Clamp(x[i] * cur, -ceiling, ceiling);
            }
        }

        static void AddRoomTone(float[] x, int rate, System.Random rng)
        {
            float target = Mathf.Pow(10f, -62f / 20f);
            var lp = Biquad.LowPass(2200f, 0.6f, rate);
            var hp = Biquad.HighPass(60f, 0.7f, rate);
            int fade = rate / 40;
            var tone = new float[x.Length];
            double acc = 0;
            for (int i = 0; i < x.Length; i++) { tone[i] = hp.Run(lp.Run(Noise(rng))); acc += tone[i] * tone[i]; }
            float rms = (float)Math.Sqrt(acc / Math.Max(1, x.Length));
            float g = rms > 1e-9f ? target / rms : 0f;
            for (int i = 0; i < x.Length; i++)
            {
                float e = Mathf.Min(1f, Mathf.Min(i, x.Length - 1 - i) / (float)fade);
                x[i] += tone[i] * g * e;
            }
        }
    }
}
