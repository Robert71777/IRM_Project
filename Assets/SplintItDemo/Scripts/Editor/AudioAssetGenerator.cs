using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using Debug = UnityEngine.Debug;

namespace SplintIt.EditorTools
{
    public static class AudioAssetGenerator
    {
        public const string Root = "Assets/SplintItDemo/Generated/Audio";
        public const string VoiceDir = Root + "/Voice";
        public const string ResourcesDir = Root + "/Resources";
        public const string LibraryPath = ResourcesDir + "/" + AudioLibrary.ResourcePath + ".asset";
        public const string VignetteMaterialPath = Root + "/PanicVignette.mat";

        const int SfxRate = 32000;
        const int LoopRate = 22050;

        enum Kind { Sfx, Loop, Voice }

        [MenuItem("SplintIt/Generate Audio")]
        public static void GenerateAll()
        {
            Generate(false);
        }

        [MenuItem("SplintIt/Regenerate Voice Lines")]
        public static void RegenerateVoices()
        {
            Generate(true);
        }

        public static void Generate(bool forceVoices)
        {
            Directory.CreateDirectory(Root);
            Directory.CreateDirectory(VoiceDir);
            Directory.CreateDirectory(ResourcesDir);

            var written = new List<KeyValuePair<string, Kind>>();
            void AddSfx(string name, float[] data) { written.Add(new KeyValuePair<string, Kind>(WriteWav(Root + "/sfx_" + name + ".wav", Normalize(FadeTail(data, SfxRate / 60), 0.7f), SfxRate), Kind.Sfx)); }
            void AddLoop(string name, float[] data, float peak) { written.Add(new KeyValuePair<string, Kind>(WriteWav(Root + "/" + name + ".wav", Normalize(data, peak), LoopRate), Kind.Loop)); }

            AddSfx("click", Click());
            AddSfx("confirm", Confirm());
            AddSfx("grab", Thump(190f, 0.09f, 0.5f));
            AddSfx("release", Thump(140f, 0.12f, 0.35f));
            AddSfx("cloth", Cloth(new System.Random(11)));
            AddSfx("strap", StrapTighten(new System.Random(12)));
            AddSfx("buckle", Buckle());
            AddSfx("good", Bell(new[] { 1318.5f, 1975.5f }, 0.07f, 0.5f));
            AddSfx("bad", Bad());
            AddSfx("success", Bell(new[] { 523.25f, 659.25f, 783.99f, 1046.5f }, 0.13f, 1.0f));
            AddSfx("fail", Fail());
            AddSfx("tick", Tick());

            AddLoop("heartbeat", Heartbeat(), 0.8f);
            AddLoop("amb_forest", Forest(new System.Random(21)), 0.6f);
            AddLoop("amb_park", Park(new System.Random(22)), 0.6f);
            AddLoop("amb_road", Road(new System.Random(23)), 0.6f);
            AddLoop("music_menu", MenuMusic(), 0.55f);

            GenerateVoices(forceVoices);
            foreach (var line in AudioVoiceLines.All)
            {
                string p = VoiceDir + "/" + line.key + ".wav";
                if (File.Exists(p)) written.Add(new KeyValuePair<string, Kind>(p, Kind.Voice));
            }

            AssetDatabase.Refresh();
            foreach (var kv in written) ApplyImport(kv.Key, kv.Value);
            BuildLibrary();
            AssetDatabase.SaveAssets();
            Debug.Log("[SplintIt] Audio generated: " + written.Count + " clips in " + Root);
        }

        static void ApplyImport(string path, Kind kind)
        {
            var imp = AssetImporter.GetAtPath(path) as AudioImporter;
            if (imp == null) return;
            imp.forceToMono = true;
            imp.loadInBackground = false;
            var s = imp.defaultSampleSettings;
            s.sampleRateSetting = AudioSampleRateSetting.PreserveSampleRate;
            s.preloadAudioData = true;
            switch (kind)
            {
                case Kind.Loop:
                    s.loadType = AudioClipLoadType.CompressedInMemory;
                    s.compressionFormat = AudioCompressionFormat.Vorbis;
                    s.quality = 0.45f;
                    break;
                case Kind.Voice:
                    s.loadType = AudioClipLoadType.DecompressOnLoad;
                    s.compressionFormat = AudioCompressionFormat.Vorbis;
                    s.quality = 0.6f;
                    break;
                default:
                    s.loadType = AudioClipLoadType.DecompressOnLoad;
                    s.compressionFormat = AudioCompressionFormat.Vorbis;
                    s.quality = 0.7f;
                    break;
            }
            imp.defaultSampleSettings = s;
            imp.SaveAndReimport();
        }

        static void BuildLibrary()
        {
            var lib = AssetDatabase.LoadAssetAtPath<AudioLibrary>(LibraryPath);
            if (lib == null)
            {
                lib = ScriptableObject.CreateInstance<AudioLibrary>();
                AssetDatabase.CreateAsset(lib, LibraryPath);
            }
            AudioClip C(string file) { return AssetDatabase.LoadAssetAtPath<AudioClip>(Root + "/" + file + ".wav"); }
            AudioLibrary.SfxEntry E(SplintIt.Sfx id, string file, float vol) { return new AudioLibrary.SfxEntry { id = id, clip = C("sfx_" + file), volume = vol }; }

            lib.sfx = new[]
            {
                E(SplintIt.Sfx.Click, "click", 0.35f),
                E(SplintIt.Sfx.Confirm, "confirm", 0.45f),
                E(SplintIt.Sfx.Good, "good", 0.42f),
                E(SplintIt.Sfx.Bad, "bad", 0.4f),
                E(SplintIt.Sfx.Success, "success", 0.5f),
                E(SplintIt.Sfx.Fail, "fail", 0.42f),
                E(SplintIt.Sfx.Tick, "tick", 0.22f),
                E(SplintIt.Sfx.Grab, "grab", 0.4f),
                E(SplintIt.Sfx.Release, "release", 0.32f),
                E(SplintIt.Sfx.Cloth, "cloth", 0.45f),
                E(SplintIt.Sfx.StrapTighten, "strap", 0.45f),
                E(SplintIt.Sfx.Buckle, "buckle", 0.45f)
            };
            lib.forest = C("amb_forest");
            lib.park = C("amb_park");
            lib.road = C("amb_road");
            lib.menuMusic = C("music_menu");
            lib.heartbeat = C("heartbeat");

            var voices = new List<AudioLibrary.VoiceEntry>();
            foreach (var line in AudioVoiceLines.All)
            {
                var clip = AssetDatabase.LoadAssetAtPath<AudioClip>(VoiceDir + "/" + line.key + ".wav");
                voices.Add(new AudioLibrary.VoiceEntry { key = line.key, text = line.text, clip = clip });
            }
            lib.voices = voices.ToArray();

            var sh = Shader.Find("SplintIt/PanicVignette");
            if (sh == null) sh = Shader.Find("Sprites/Default");
            var mat = AssetDatabase.LoadAssetAtPath<Material>(VignetteMaterialPath);
            if (mat == null && sh != null)
            {
                mat = new Material(sh) { name = "PanicVignette" };
                AssetDatabase.CreateAsset(mat, VignetteMaterialPath);
            }
            if (mat != null)
            {
                if (sh != null && mat.shader != sh) mat.shader = sh;
                mat.color = Color.white;
                mat.renderQueue = 4000;
                EditorUtility.SetDirty(mat);
            }
            lib.vignetteMaterial = mat;
            EditorUtility.SetDirty(lib);
        }

        static void GenerateVoices(bool force)
        {
            if (Application.platform != RuntimePlatform.WindowsEditor)
            {
                Debug.LogWarning("[SplintIt] Voice lines need Windows SAPI; skipped.");
                return;
            }
            var todo = new List<AudioVoiceLines.Line>();
            foreach (var line in AudioVoiceLines.All)
                if (force || !File.Exists(VoiceDir + "/" + line.key + ".wav")) todo.Add(line);
            if (todo.Count == 0) return;

            string projectRoot = Path.GetDirectoryName(Application.dataPath);
            string script = Path.Combine(projectRoot, "Temp", "SplintItVoices.ps1");
            var sb = new StringBuilder();
            sb.AppendLine("Add-Type -AssemblyName System.Speech");
            sb.AppendLine("$s = New-Object System.Speech.Synthesis.SpeechSynthesizer");
            sb.AppendLine("$names = $s.GetInstalledVoices() | ForEach-Object { $_.VoiceInfo.Name }");
            sb.AppendLine("if ($names -contains 'Microsoft David Desktop') { $s.SelectVoice('Microsoft David Desktop') }");
            sb.AppendLine("$s.Rate = -1");
            sb.AppendLine("$s.Volume = 100");
            sb.AppendLine("$fmt = New-Object System.Speech.AudioFormat.SpeechAudioFormatInfo(22050, [System.Speech.AudioFormat.AudioBitsPerSample]::Sixteen, [System.Speech.AudioFormat.AudioChannel]::Mono)");
            foreach (var line in todo)
            {
                string outPath = Path.Combine(projectRoot, VoiceDir, line.key + ".wav").Replace('/', '\\');
                sb.AppendLine("$s.SetOutputToWaveFile('" + outPath.Replace("'", "''") + "', $fmt)");
                sb.AppendLine("$s.Speak('" + line.spoken.Replace("'", "''") + "')");
            }
            sb.AppendLine("$s.SetOutputToNull()");
            sb.AppendLine("$s.Dispose()");
            File.WriteAllText(script, sb.ToString(), new UTF8Encoding(true));

            var psi = new ProcessStartInfo("powershell.exe", "-NoProfile -ExecutionPolicy Bypass -File \"" + script + "\"")
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardError = true,
                RedirectStandardOutput = true
            };
            using (var p = Process.Start(psi))
            {
                string err = p.StandardError.ReadToEnd();
                p.WaitForExit(120000);
                if (!string.IsNullOrEmpty(err)) Debug.LogWarning("[SplintIt] Voice synthesis: " + err);
            }

            foreach (var line in todo)
            {
                string path = VoiceDir + "/" + line.key + ".wav";
                if (!File.Exists(path)) continue;
                if (!ReadWav(path, out var data, out int rate)) continue;
                data = TrimAndFade(data, rate);
                WriteWav(path, Normalize(data, 0.8f), rate);
            }
        }

        static float[] FadeTail(float[] d, int samples)
        {
            samples = Mathf.Min(samples, d.Length / 3);
            for (int i = 0; i < samples; i++) d[d.Length - 1 - i] *= i / (float)samples;
            return d;
        }

        static float[] TrimAndFade(float[] d, int rate)
        {
            float thr = 0.012f;
            int a = 0, b = d.Length - 1;
            while (a < d.Length && Mathf.Abs(d[a]) < thr) a++;
            while (b > a && Mathf.Abs(d[b]) < thr) b--;
            a = Mathf.Max(0, a - rate / 50);
            b = Mathf.Min(d.Length - 1, b + rate / 12);
            var o = new float[Mathf.Max(1, b - a + 1)];
            Array.Copy(d, a, o, 0, o.Length);
            int f = Mathf.Min(o.Length / 4, rate / 100);
            for (int i = 0; i < f; i++)
            {
                float g = i / (float)f;
                o[i] *= g;
                o[o.Length - 1 - i] *= g;
            }
            return o;
        }

        static string WriteWav(string path, float[] data, int rate)
        {
            using (var fs = new FileStream(path, FileMode.Create, FileAccess.Write))
            using (var w = new BinaryWriter(fs))
            {
                int bytes = data.Length * 2;
                w.Write(Encoding.ASCII.GetBytes("RIFF"));
                w.Write(36 + bytes);
                w.Write(Encoding.ASCII.GetBytes("WAVE"));
                w.Write(Encoding.ASCII.GetBytes("fmt "));
                w.Write(16);
                w.Write((short)1);
                w.Write((short)1);
                w.Write(rate);
                w.Write(rate * 2);
                w.Write((short)2);
                w.Write((short)16);
                w.Write(Encoding.ASCII.GetBytes("data"));
                w.Write(bytes);
                foreach (float v in data) w.Write((short)Mathf.RoundToInt(Mathf.Clamp(v, -1f, 1f) * 32000f));
            }
            return path;
        }

        static bool ReadWav(string path, out float[] data, out int rate)
        {
            data = null;
            rate = 22050;
            var bytes = File.ReadAllBytes(path);
            if (bytes.Length < 44 || Encoding.ASCII.GetString(bytes, 0, 4) != "RIFF") return false;
            int pos = 12, channels = 1, bits = 16;
            while (pos + 8 <= bytes.Length)
            {
                string id = Encoding.ASCII.GetString(bytes, pos, 4);
                int size = BitConverter.ToInt32(bytes, pos + 4);
                int body = pos + 8;
                if (id == "fmt ")
                {
                    channels = BitConverter.ToInt16(bytes, body + 2);
                    rate = BitConverter.ToInt32(bytes, body + 4);
                    bits = BitConverter.ToInt16(bytes, body + 14);
                }
                else if (id == "data")
                {
                    if (bits != 16) return false;
                    size = Mathf.Min(size, bytes.Length - body);
                    int frames = size / (2 * channels);
                    data = new float[frames];
                    for (int i = 0; i < frames; i++) data[i] = BitConverter.ToInt16(bytes, body + i * 2 * channels) / 32768f;
                    return true;
                }
                pos = body + size + (size & 1);
            }
            return false;
        }

        static float[] Normalize(float[] d, float peak)
        {
            float m = 0f;
            foreach (float v in d) m = Mathf.Max(m, Mathf.Abs(v));
            if (m < 1e-6f) return d;
            float g = peak / m;
            for (int i = 0; i < d.Length; i++) d[i] *= g;
            return d;
        }

        static float[] Buf(float seconds, int rate) { return new float[Mathf.CeilToInt(seconds * rate)]; }

        static float Env(float t, float attack, float decay)
        {
            if (t < 0f) return 0f;
            float a = attack > 0f ? Mathf.Clamp01(t / attack) : 1f;
            return a * Mathf.Exp(-t / Mathf.Max(1e-4f, decay));
        }

        static float Noise(System.Random r) { return (float)(r.NextDouble() * 2.0 - 1.0); }

        class Biquad
        {
            float b0, b1, b2, a1, a2, x1, x2, y1, y2;

            public static Biquad LowPass(float f, float q, int rate) { var b = new Biquad(); b.SetLowPass(f, q, rate); return b; }
            public static Biquad HighPass(float f, float q, int rate) { var b = new Biquad(); b.SetHighPass(f, q, rate); return b; }
            public static Biquad BandPass(float f, float q, int rate) { var b = new Biquad(); b.SetBandPass(f, q, rate); return b; }

            public void SetLowPass(float f, float q, int rate)
            {
                Prep(f, q, rate, out float cw, out float alpha);
                Set((1 - cw) / 2, 1 - cw, (1 - cw) / 2, 1 + alpha, -2 * cw, 1 - alpha);
            }

            public void SetHighPass(float f, float q, int rate)
            {
                Prep(f, q, rate, out float cw, out float alpha);
                Set((1 + cw) / 2, -(1 + cw), (1 + cw) / 2, 1 + alpha, -2 * cw, 1 - alpha);
            }

            public void SetBandPass(float f, float q, int rate)
            {
                Prep(f, q, rate, out float cw, out float alpha);
                Set(alpha, 0, -alpha, 1 + alpha, -2 * cw, 1 - alpha);
            }

            static void Prep(float f, float q, int rate, out float cw, out float alpha)
            {
                f = Mathf.Clamp(f, 10f, rate * 0.45f);
                float w = 2f * Mathf.PI * f / rate;
                cw = Mathf.Cos(w);
                alpha = Mathf.Sin(w) / (2f * Mathf.Max(0.1f, q));
            }

            void Set(float nb0, float nb1, float nb2, float na0, float na1, float na2)
            {
                b0 = nb0 / na0; b1 = nb1 / na0; b2 = nb2 / na0; a1 = na1 / na0; a2 = na2 / na0;
            }

            public float Run(float x)
            {
                float y = b0 * x + b1 * x1 + b2 * x2 - a1 * y1 - a2 * y2;
                x2 = x1; x1 = x; y2 = y1; y1 = y;
                return y;
            }
        }

        static float[] Click()
        {
            var d = Buf(0.06f, SfxRate);
            var r = new System.Random(1);
            var hp = Biquad.HighPass(1500f, 0.7f, SfxRate);
            for (int i = 0; i < d.Length; i++)
            {
                float t = i / (float)SfxRate;
                d[i] = Mathf.Sin(2f * Mathf.PI * 1850f * t) * Env(t, 0.001f, 0.012f) * 0.8f + hp.Run(Noise(r)) * Env(t, 0.0005f, 0.004f) * 0.3f;
            }
            return d;
        }

        static float[] Confirm()
        {
            var d = Buf(0.42f, SfxRate);
            AddTone(d, SfxRate, 0f, 1046.5f, 0.12f, 0.7f);
            AddTone(d, SfxRate, 0.09f, 1568f, 0.18f, 0.6f);
            return d;
        }

        static void AddTone(float[] d, int rate, float start, float freq, float decay, float amp)
        {
            int s0 = Mathf.RoundToInt(start * rate);
            for (int i = s0; i < d.Length; i++)
            {
                float t = (i - s0) / (float)rate;
                float e = Env(t, 0.004f, decay);
                if (e < 1e-4f && t > 0.05f) break;
                float ph = 2f * Mathf.PI * freq * t;
                d[i] += (Mathf.Sin(ph) + 0.25f * Mathf.Sin(2f * ph) + 0.08f * Mathf.Sin(3.01f * ph)) * e * amp;
            }
        }

        static float[] Thump(float freq, float len, float noiseAmt)
        {
            var d = Buf(len + 0.05f, SfxRate);
            var r = new System.Random((int)freq);
            var lp = Biquad.LowPass(1400f, 0.7f, SfxRate);
            float ph = 0f;
            for (int i = 0; i < d.Length; i++)
            {
                float t = i / (float)SfxRate;
                float f = freq * (1f + 0.6f * Mathf.Exp(-t / 0.015f));
                ph += 2f * Mathf.PI * f / SfxRate;
                d[i] = Mathf.Sin(ph) * Env(t, 0.002f, len * 0.35f) + lp.Run(Noise(r)) * Env(t, 0.001f, 0.02f) * noiseAmt;
            }
            return d;
        }

        static float[] Cloth(System.Random r)
        {
            var d = Buf(0.55f, SfxRate);
            var bp = Biquad.BandPass(2600f, 0.8f, SfxRate);
            var hp = Biquad.HighPass(600f, 0.7f, SfxRate);
            var bursts = new List<Vector2>();
            float tt = 0.01f;
            while (tt < 0.42f) { bursts.Add(new Vector2(tt, 0.4f + 0.6f * (float)r.NextDouble())); tt += 0.025f + 0.06f * (float)r.NextDouble(); }
            for (int i = 0; i < d.Length; i++)
            {
                float t = i / (float)SfxRate;
                float e = 0f;
                foreach (var b in bursts) e += b.y * Env(t - b.x, 0.006f, 0.03f);
                float shape = Mathf.Sin(Mathf.Clamp01(t / 0.5f) * Mathf.PI);
                d[i] = hp.Run(bp.Run(Noise(r))) * e * shape;
            }
            return d;
        }

        static float[] StrapTighten(System.Random r)
        {
            var d = Buf(0.55f, SfxRate);
            var bp = new Biquad();
            for (int i = 0; i < d.Length; i++)
            {
                float t = i / (float)SfxRate;
                if (i % 32 == 0) bp.SetBandPass(Mathf.Lerp(700f, 2400f, t / 0.5f), 2.2f, SfxRate);
                float am = 0.55f + 0.45f * Mathf.Sin(2f * Mathf.PI * Mathf.Lerp(18f, 42f, t / 0.5f) * t);
                float shape = Mathf.Clamp01(t / 0.05f) * Mathf.Clamp01((0.5f - t) / 0.08f);
                d[i] = bp.Run(Noise(r)) * am * shape;
            }
            return d;
        }

        static float[] Buckle()
        {
            var d = Buf(0.25f, SfxRate);
            float[] partials = { 2350f, 3920f, 5480f };
            float[] starts = { 0f, 0.075f };
            var r = new System.Random(5);
            for (int k = 0; k < starts.Length; k++)
            {
                int s0 = Mathf.RoundToInt(starts[k] * SfxRate);
                float amp = k == 0 ? 0.6f : 1f;
                for (int i = s0; i < d.Length; i++)
                {
                    float t = (i - s0) / (float)SfxRate;
                    float v = 0f;
                    for (int p = 0; p < partials.Length; p++) v += Mathf.Sin(2f * Mathf.PI * partials[p] * (1f + 0.01f * k) * t) * Env(t, 0.0005f, 0.025f / (p + 1)) / (p + 1);
                    v += Noise(r) * Env(t, 0.0002f, 0.003f) * 0.5f;
                    d[i] += v * amp;
                }
            }
            return d;
        }

        static float[] Bell(float[] notes, float step, float tail)
        {
            var d = Buf(step * notes.Length + tail, SfxRate);
            for (int n = 0; n < notes.Length; n++)
            {
                bool last = n == notes.Length - 1;
                AddTone(d, SfxRate, n * step, notes[n], last ? tail * 0.45f : 0.22f, last ? 0.8f : 0.6f);
            }
            return d;
        }

        static float[] Bad()
        {
            var d = Buf(0.5f, SfxRate);
            var lp = Biquad.LowPass(900f, 0.7f, SfxRate);
            float[] f = { 233f, 185f };
            float[] st = { 0f, 0.14f };
            for (int k = 0; k < 2; k++)
            {
                int s0 = Mathf.RoundToInt(st[k] * SfxRate);
                for (int i = s0; i < d.Length; i++)
                {
                    float t = (i - s0) / (float)SfxRate;
                    float ph = Mathf.Repeat(f[k] * t, 1f);
                    float tri = 4f * Mathf.Abs(ph - 0.5f) - 1f;
                    d[i] += tri * Env(t, 0.008f, 0.12f) * 0.6f;
                }
            }
            for (int i = 0; i < d.Length; i++) d[i] = lp.Run(d[i]);
            return d;
        }

        static float[] Fail()
        {
            var d = Buf(1.1f, SfxRate);
            float[] f = { 329.6f, 261.6f, 220f };
            for (int k = 0; k < f.Length; k++) AddTone(d, SfxRate, k * 0.2f, f[k], k == 2 ? 0.35f : 0.18f, 0.6f);
            var lp = Biquad.LowPass(2200f, 0.7f, SfxRate);
            for (int i = 0; i < d.Length; i++) d[i] = lp.Run(d[i]);
            return d;
        }

        static float[] Tick()
        {
            var d = Buf(0.05f, SfxRate);
            for (int i = 0; i < d.Length; i++)
            {
                float t = i / (float)SfxRate;
                d[i] = (Mathf.Sin(2f * Mathf.PI * 1250f * t) + 0.4f * Mathf.Sin(2f * Mathf.PI * 2710f * t)) * Env(t, 0.0008f, 0.009f);
            }
            return d;
        }

        static float[] Heartbeat()
        {
            int n = Mathf.RoundToInt(0.92f * LoopRate);
            var d = new float[n];
            AddBeat(d, 0f, 58f, 1f);
            AddBeat(d, 0.29f, 72f, 0.62f);
            var lp = Biquad.LowPass(320f, 0.7f, LoopRate);
            for (int pass = 0; pass < 2; pass++)
                for (int i = 0; i < n; i++) { float v = lp.Run(d[i]); if (pass == 1) d[i] = v; }
            return d;
        }

        static void AddBeat(float[] d, float start, float freq, float amp)
        {
            int s0 = Mathf.RoundToInt(start * LoopRate);
            float ph = 0f;
            for (int i = 0; i < d.Length - s0; i++)
            {
                float t = i / (float)LoopRate;
                float f = freq * (1f + 0.5f * Mathf.Exp(-t / 0.02f));
                ph += 2f * Mathf.PI * f / LoopRate;
                d[s0 + i] += (Mathf.Sin(ph) + 0.3f * Mathf.Sin(2f * ph)) * Env(t, 0.006f, 0.05f) * amp;
            }
        }

        static float[] LoopFold(float[] x, int n, int fade)
        {
            var o = new float[n];
            Array.Copy(x, o, n);
            for (int i = 0; i < fade; i++)
            {
                float g = i / (float)fade;
                float a = Mathf.Sqrt(g);
                float b = Mathf.Sqrt(1f - g);
                o[i] = x[i] * a + x[n + i] * b;
            }
            return o;
        }

        static float[] Wind(System.Random r, int total, int n, float baseCut, float amount)
        {
            var d = new float[total];
            var lp = new Biquad();
            var lp2 = Biquad.LowPass(1800f, 0.6f, LoopRate);
            float loopSec = n / (float)LoopRate;
            float brown = 0f;
            for (int i = 0; i < total; i++)
            {
                float t = i / (float)LoopRate;
                float u = t / loopSec;
                float gust = 0.55f + 0.25f * Mathf.Sin(2f * Mathf.PI * u + 1.3f) + 0.15f * Mathf.Sin(2f * Mathf.PI * 2f * u + 0.4f) + 0.08f * Mathf.Sin(2f * Mathf.PI * 3f * u + 2.1f);
                if (i % 64 == 0) lp.SetLowPass(baseCut * (0.6f + gust), 0.9f, LoopRate);
                brown = brown * 0.985f + Noise(r) * 0.15f;
                d[i] = (lp.Run(Noise(r)) * 0.7f + lp2.Run(brown) * 0.6f) * gust * amount;
            }
            return d;
        }

        static void AddBird(float[] d, System.Random r, float start, float amp)
        {
            int chirps = 2 + r.Next(5);
            float f0 = 2600f + 1800f * (float)r.NextDouble();
            float sweep = (r.NextDouble() < 0.5 ? -1f : 1f) * (500f + 900f * (float)r.NextDouble());
            float gap = 0.07f + 0.1f * (float)r.NextDouble();
            float len = 0.05f + 0.09f * (float)r.NextDouble();
            float t0 = start;
            var lp = Biquad.LowPass(5200f, 0.7f, LoopRate);
            for (int c = 0; c < chirps; c++)
            {
                int s0 = Mathf.RoundToInt(t0 * LoopRate);
                int ln = Mathf.RoundToInt(len * LoopRate);
                float ph = 0f;
                float cf = f0 * (1f + 0.04f * (float)(r.NextDouble() - 0.5));
                for (int i = 0; i < ln && s0 + i < d.Length; i++)
                {
                    float u = i / (float)ln;
                    float f = cf + sweep * u + 120f * Mathf.Sin(2f * Mathf.PI * 38f * u * len);
                    ph += 2f * Mathf.PI * f / LoopRate;
                    float e = Mathf.Sin(Mathf.PI * u);
                    d[s0 + i] += lp.Run((Mathf.Sin(ph) + 0.15f * Mathf.Sin(2f * ph)) * e * e * amp);
                }
                t0 += len + gap;
            }
        }

        static float[] Forest(System.Random r)
        {
            int n = 20 * LoopRate, fade = (int)(1.5f * LoopRate), total = n + fade;
            var d = Wind(r, total, n, 520f, 0.5f);
            float t = 0.6f;
            while (t < 17.5f)
            {
                AddBird(d, r, t, 0.05f + 0.07f * (float)r.NextDouble());
                t += 1.2f + 2.6f * (float)r.NextDouble();
            }
            var hp = Biquad.HighPass(40f, 0.7f, LoopRate);
            for (int i = 0; i < total; i++) d[i] = hp.Run(d[i]);
            return LoopFold(d, n, fade);
        }

        static float[] Park(System.Random r)
        {
            int n = 20 * LoopRate, fade = (int)(1.5f * LoopRate), total = n + fade;
            var d = Wind(r, total, n, 380f, 0.22f);
            int voices = 7;
            for (int v = 0; v < voices; v++)
            {
                var f1 = Biquad.BandPass(420f + 260f * (float)r.NextDouble(), 3f, LoopRate);
                var f2 = Biquad.BandPass(1100f + 700f * (float)r.NextDouble(), 4f, LoopRate);
                float pitch = 110f + 120f * (float)r.NextDouble();
                float rate = 3.2f + 2.2f * (float)r.NextDouble();
                float amp = 0.08f + 0.06f * (float)r.NextDouble();
                float env = 0f, target = 0f, ph = 0f;
                int nextChange = 0;
                bool talking = r.NextDouble() < 0.6;
                int phraseEnd = r.Next(LoopRate * 2, LoopRate * 5);
                for (int i = 0; i < total; i++)
                {
                    if (i >= phraseEnd)
                    {
                        talking = !talking;
                        phraseEnd = i + (talking ? r.Next(LoopRate * 2, LoopRate * 6) : r.Next(LoopRate, LoopRate * 4));
                    }
                    if (i >= nextChange)
                    {
                        target = talking ? (0.3f + 0.7f * (float)r.NextDouble()) : 0f;
                        nextChange = i + (int)(LoopRate / rate * (0.6f + 0.8f * (float)r.NextDouble()));
                    }
                    env += (target - env) * 0.0016f;
                    ph += 2f * Mathf.PI * pitch * (1f + 0.08f * Mathf.Sin(i * 0.0003f * (v + 1))) / LoopRate;
                    float buzz = Mathf.Sin(ph) * 0.4f + Noise(r) * 0.6f;
                    d[i] += (f1.Run(buzz) + 0.5f * f2.Run(buzz)) * env * amp;
                }
            }
            float t = 1.0f;
            while (t < 17.5f)
            {
                AddBird(d, r, t, 0.03f + 0.04f * (float)r.NextDouble());
                t += 2.4f + 3.5f * (float)r.NextDouble();
            }
            var lp = Biquad.LowPass(3800f, 0.7f, LoopRate);
            var hp = Biquad.HighPass(60f, 0.7f, LoopRate);
            for (int i = 0; i < total; i++) d[i] = hp.Run(lp.Run(d[i]));
            return LoopFold(d, n, fade);
        }

        static float[] Road(System.Random r)
        {
            int n = 24 * LoopRate, fade = (int)(1.5f * LoopRate), total = n + fade;
            var d = new float[total];
            var rumble = Biquad.LowPass(140f, 0.8f, LoopRate);
            var hiss = Biquad.BandPass(550f, 0.6f, LoopRate);
            float loopSec = n / (float)LoopRate;
            float brown = 0f;
            for (int i = 0; i < total; i++)
            {
                float t = i / (float)LoopRate;
                float u = t / loopSec;
                brown = brown * 0.99f + Noise(r) * 0.1f;
                float slow = 0.8f + 0.2f * Mathf.Sin(2f * Mathf.PI * 2f * u);
                d[i] = rumble.Run(brown) * 1.6f * slow + hiss.Run(Noise(r)) * 0.12f * slow;
            }
            float[] passes = { 4.5f, 12.5f, 18.5f };
            for (int k = 0; k < passes.Length; k++)
            {
                float center = passes[k];
                float width = 1.4f + 0.8f * (float)r.NextDouble();
                float engine = 70f + 40f * (float)r.NextDouble();
                float amp = k == 1 ? 0.55f : 0.4f;
                var bp = new Biquad();
                float ph = 0f;
                int s0 = Mathf.Max(0, Mathf.RoundToInt((center - 3.5f * width) * LoopRate));
                int s1 = Mathf.Min(total, Mathf.RoundToInt((center + 3.5f * width) * LoopRate));
                for (int i = s0; i < s1; i++)
                {
                    float t = i / (float)LoopRate;
                    float x = (t - center) / width;
                    float env = Mathf.Exp(-x * x);
                    float doppler = 1f + 0.06f * (float)Math.Tanh(-x * 2f);
                    if (i % 64 == 0) bp.SetBandPass(300f + 1500f * env, 0.8f, LoopRate);
                    ph += 2f * Mathf.PI * engine * doppler / LoopRate;
                    float tone = Mathf.Sin(ph) * 0.5f + Mathf.Sin(2f * ph) * 0.25f;
                    d[i] += (bp.Run(Noise(r)) * 0.9f + tone * 0.35f) * env * amp;
                }
            }
            var hp = Biquad.HighPass(30f, 0.7f, LoopRate);
            for (int i = 0; i < total; i++) d[i] = hp.Run(d[i]);
            return LoopFold(d, n, fade);
        }

        static float[] MenuMusic()
        {
            int n = 16 * LoopRate;
            var d = new float[n];
            float[][] chords =
            {
                new[] { 261.63f, 329.63f, 392.00f, 493.88f },
                new[] { 220.00f, 261.63f, 329.63f, 392.00f },
                new[] { 174.61f, 220.00f, 261.63f, 329.63f },
                new[] { 196.00f, 246.94f, 293.66f, 329.63f }
            };
            float[] bass = { 65.41f, 55.00f, 87.31f, 98.00f };
            int[] arp = { 0, 2, 1, 3, 2, 1, 3, 2 };
            for (int c = 0; c < 4; c++)
            {
                float start = c * 4f;
                foreach (var f in chords[c]) AddPad(d, start, 4.0f, f, 0.09f);
                AddPad(d, start, 4.0f, bass[c] * 2f, 0.07f);
                for (int k = 0; k < 8; k++)
                {
                    float f = chords[c][arp[k]] * 2f;
                    AddPluck(d, start + k * 0.5f, f, k % 4 == 0 ? 0.12f : 0.08f);
                }
            }
            var lp = Biquad.LowPass(3000f, 0.7f, LoopRate);
            var tmp = new float[n * 2];
            for (int i = 0; i < tmp.Length; i++) tmp[i] = lp.Run(d[i % n]);
            Array.Copy(tmp, n, d, 0, n);
            return d;
        }

        static void AddPad(float[] d, float start, float dur, float freq, float amp)
        {
            int n = d.Length;
            int s0 = Mathf.RoundToInt(start * LoopRate);
            int len = Mathf.RoundToInt((dur + 1.6f) * LoopRate);
            for (int i = 0; i < len; i++)
            {
                float t = i / (float)LoopRate;
                float a = Mathf.Clamp01(t / 0.9f);
                float rel = t > dur ? Mathf.Exp(-(t - dur) / 0.45f) : 1f;
                float ph = 2f * Mathf.PI * freq * t;
                float v = Mathf.Sin(ph) + 0.5f * Mathf.Sin(ph * 1.003f + 0.5f) + 0.18f * Mathf.Sin(2f * ph);
                d[(s0 + i) % n] += v * a * a * rel * amp;
            }
        }

        static void AddPluck(float[] d, float start, float freq, float amp)
        {
            int n = d.Length;
            int s0 = Mathf.RoundToInt(start * LoopRate);
            int len = Mathf.RoundToInt(1.4f * LoopRate);
            for (int i = 0; i < len; i++)
            {
                float t = i / (float)LoopRate;
                float ph = 2f * Mathf.PI * freq * t;
                float v = Mathf.Sin(ph) + 0.2f * Mathf.Sin(2f * ph) * Mathf.Exp(-t / 0.08f);
                d[(s0 + i) % n] += v * Env(t, 0.005f, 0.35f) * amp;
            }
        }
    }
}
