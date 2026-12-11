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
    /// <summary>
    /// Generates every SFX / ambience loop procedurally and the friend's voice lines (AudioVoiceLines.All):
    /// Piper neural TTS when installed (see VoiceTools / tools/voice/README.md), Windows SAPI otherwise, then the
    /// VoicePostProcess performance pass (breaths, strain, mood pitch/tempo, room, -16 LUFS, 48 kHz) and
    /// LipSyncGenerator mouth cues (Rhubarb, or a heuristic). Voices regenerate when missing, when forced
    /// ("Regenerate Voice Lines"), or when Piper is available and the clips were made with another engine,
    /// model or post-process version (AudioLibrary.voiceEngine).
    /// </summary>
    public static class AudioAssetGenerator
    {
        public const string Root = "Assets/SplintItDemo/Generated/Audio";
        public const string VoiceDir = Root + "/Voice";
        public const string ResourcesDir = Root + "/Resources";
        public const string LibraryPath = ResourcesDir + "/" + AudioLibrary.ResourcePath + ".asset";
        public const string VignetteMaterialPath = Root + "/PanicVignette.mat";

        const int SfxRate = 32000;
        const int LoopRate = 22050;
        const int BirdCount = 4;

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

            // spatial ambience (3D one-shots and loops placed in the scene by AmbientEmitters / NpcBreathing)
            for (int i = 0; i < BirdCount; i++)
                written.Add(new KeyValuePair<string, Kind>(WriteWav(Root + "/amb_bird_" + i + ".wav", Normalize(BirdCall(new System.Random(300 + i * 17), i), 0.6f), LoopRate), Kind.Sfx));
            AddLoop("amb_fire_crackle", FireCrackle(new System.Random(41)), 0.6f);
            AddLoop("amb_car_pass", CarPass(new System.Random(42)), 0.7f);
            AddLoop("amb_traffic_hum", TrafficHum(new System.Random(43)), 0.6f);
            AddLoop("npc_breath", Breath(new System.Random(44)), 0.5f);

            GenerateVoices(forceVoices);
            foreach (var line in AudioVoiceLines.All)
            {
                string p = VoiceDir + "/" + line.key + ".wav";
                if (File.Exists(p)) written.Add(new KeyValuePair<string, Kind>(p, Kind.Voice));
            }

            AssetDatabase.Refresh();
            foreach (var kv in written) ApplyImport(kv.Key, kv.Value);
            var lib = BuildLibrary();
            LipSyncGenerator.Build(lib, breathEnds, false);
            breathEnds = null;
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
                    s.quality = 0.7f;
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

        static AudioLibrary BuildLibrary()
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
            var birds = new List<AudioClip>();
            for (int i = 0; i < BirdCount; i++) { var b = C("amb_bird_" + i); if (b != null) birds.Add(b); }
            lib.birds = birds.ToArray();
            lib.fireCrackle = C("amb_fire_crackle");
            lib.carPass = C("amb_car_pass");
            lib.trafficHum = C("amb_traffic_hum");
            lib.breath = C("npc_breath");
            lib.ambientVolume = 0.3f;   // 2D bed stays quiet: the 3D emitters carry the space

            var voices = new List<AudioLibrary.VoiceEntry>();
            foreach (var line in AudioVoiceLines.All)
            {
                var clip = AssetDatabase.LoadAssetAtPath<AudioClip>(VoiceDir + "/" + line.key + ".wav");
                voices.Add(new AudioLibrary.VoiceEntry { key = line.key, text = line.text, trigger = line.trigger, clip = clip, group = line.group, mood = line.mood });
            }
            lib.voices = voices.ToArray();
            lib.InvalidateVoices();
            if (pendingEngine != null) lib.voiceEngine = pendingEngine;
            pendingEngine = null;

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
                mat.renderQueue = 2999;   // before transparent world UI (3000+) so boards stay readable
                EditorUtility.SetDirty(mat);
            }
            lib.vignetteMaterial = mat;
            EditorUtility.SetDirty(lib);
            return lib;
        }

        static string pendingEngine;
        static Dictionary<string, float> breathEnds;

        /// <summary>Engine id stored in the library: what made the clips, so a better engine/model or a new
        /// post-process version regenerates them.</summary>
        static string EngineId(VoiceTools.Engine e) { return VoiceTools.EngineName(e) + "|" + VoicePostProcess.Version + "|" + ScriptHash(); }

        /// <summary>Hash of every line's words and performance settings: editing the script regenerates the voice.</summary>
        static string ScriptHash()
        {
            var sb = new StringBuilder();
            foreach (var l in AudioVoiceLines.All)
                sb.Append(l.key).Append('|').Append(l.spoken).Append('|').Append((int)l.mood).Append('|').Append(l.strain)
                  .Append('|').Append((int)l.breath).Append('|').Append(l.LengthScale).Append('\n');
            return VoicePostProcess.StableHash(sb.ToString()).ToString("x8");
        }

        static void GenerateVoices(bool force)
        {
            breathEnds = new Dictionary<string, float>();
            var kind = VoiceTools.PreferredEngine;
            bool neural = kind != VoiceTools.Engine.Sapi;
            bool windows = Application.platform == RuntimePlatform.WindowsEditor;
            var existing = AssetDatabase.LoadAssetAtPath<AudioLibrary>(LibraryPath);
            string had = existing != null && existing.voiceEngine != null ? existing.voiceEngine : "";
            string engine = EngineId(kind);
            bool hadNeural = had.StartsWith("piper:") || had.StartsWith("kokoro:");
            pendingEngine = had.Length > 0 ? had : null;

            if (neural && had != engine) force = true;                     // new engine / voice / script / processing
            if (!neural && !hadNeural && had != engine && had.Length > 0) force = true;   // SAPI, older script/processing
            if (!neural && !windows)
            {
                Debug.LogWarning("[SplintIt] Voice lines need Kokoro or Piper (tools/voice/README.md) or Windows SAPI; skipped.");
                return;
            }
            if (!neural && hadNeural)
                Debug.LogWarning("[SplintIt] No neural TTS found: keeping the existing neural voice clips" + (force ? "; forced lines use Windows SAPI." : ".") +
                                 " Install the tools (tools/voice/README.md) before changing the script.");

            var todo = new List<AudioVoiceLines.Line>();
            foreach (var line in AudioVoiceLines.All)
                if (force || !File.Exists(VoiceDir + "/" + line.key + ".wav")) todo.Add(line);
            if (todo.Count == 0) { if (pendingEngine == null) pendingEngine = engine; return; }

            string rawDir = Path.Combine(VoiceTools.ProjectRoot, "Temp", "SplintItVoice");
            Directory.CreateDirectory(rawDir);
            foreach (var line in todo)
            {
                string r = Path.Combine(rawDir, line.key + ".wav");
                if (File.Exists(r)) File.Delete(r);
            }

            var sapi = new List<AudioVoiceLines.Line>();
            if (neural)
            {
                var jobs = new List<VoiceTools.Job>();
                foreach (var line in todo)
                {
                    string outWav = Path.Combine(rawDir, line.key + ".wav");
                    jobs.Add(kind == VoiceTools.Engine.Kokoro ? VoiceTools.KokoroJob(line, outWav) : VoiceTools.PiperJob(line, outWav));
                }
                int parallel = Mathf.Clamp(SystemInfo.processorCount / 2, 1, kind == VoiceTools.Engine.Kokoro ? 4 : 6);
                VoiceTools.RunAll(jobs, parallel, "SplintIt: " + VoiceTools.EngineName(kind) + " voice", 240000);
                for (int i = 0; i < todo.Count; i++)
                    if (!File.Exists(Path.Combine(rawDir, todo[i].key + ".wav")))
                    {
                        Debug.LogWarning("[SplintIt] " + kind + " failed for '" + todo[i].key + "': " + jobs[i].err);
                        if (windows) sapi.Add(todo[i]);
                    }
            }
            else sapi.AddRange(todo);
            if (sapi.Count > 0) VoiceTools.RunSapi(sapi, rawDir);

            int made = 0;
            try
            {
                for (int i = 0; i < todo.Count; i++)
                {
                    var line = todo[i];
                    EditorUtility.DisplayProgressBar("SplintIt: voice performance pass", line.key, i / (float)todo.Count);
                    if (!WavIO.Read(Path.Combine(rawDir, line.key + ".wav"), out var raw, out int rate)) continue;
                    var outData = VoicePostProcess.Process(raw, rate, line, out float be);
                    WavIO.Write(VoiceDir + "/" + line.key + ".wav", outData, VoicePostProcess.OutRate);
                    breathEnds[line.key] = be;
                    made++;
                }
            }
            finally { EditorUtility.ClearProgressBar(); }

            if (made == 0) return;
            if (neural) pendingEngine = sapi.Count == 0 ? engine : engine + "+sapi";
            else if (!hadNeural) pendingEngine = engine;
            Debug.Log("[SplintIt] Voice lines: " + made + "/" + todo.Count + " via " + VoiceTools.EngineName(kind) +
                      (sapi.Count > 0 && neural ? " (" + sapi.Count + " SAPI fallback)" : ""));
        }

        static float[] FadeTail(float[] d, int samples)
        {
            samples = Mathf.Min(samples, d.Length / 3);
            for (int i = 0; i < samples; i++) d[d.Length - 1 - i] *= i / (float)samples;
            return d;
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

        // ------------------------------------------------------------------ spatial ambience

        /// <summary>One short bird phrase (~1-1.6 s) with a little silence around it.</summary>
        static float[] BirdCall(System.Random r, int variant)
        {
            var d = Buf(1.8f, LoopRate);
            AddBird(d, r, 0.05f, 0.5f);
            if (variant % 2 == 1) AddBird(d, r, 0.85f, 0.35f);   // some calls answer themselves
            var hp = Biquad.HighPass(900f, 0.7f, LoopRate);
            for (int i = 0; i < d.Length; i++) d[i] = hp.Run(d[i]);
            return FadeTail(d, LoopRate / 20);
        }

        /// <summary>Campfire: low soft roar + random crackles and the odd bigger pop, seamless 8 s loop.</summary>
        static float[] FireCrackle(System.Random r)
        {
            int n = 8 * LoopRate, fade = LoopRate / 2, total = n + fade;
            var d = new float[total];
            var roar = Biquad.LowPass(380f, 0.7f, LoopRate);
            float brown = 0f;
            for (int i = 0; i < total; i++)
            {
                brown = brown * 0.985f + Noise(r) * 0.12f;
                float flutter = 0.75f + 0.25f * Mathf.PerlinNoise(i / (float)LoopRate * 3f, 0.3f);
                d[i] = roar.Run(brown) * 0.9f * flutter;
            }
            float t = 0.02f;
            while (t < (total / (float)LoopRate) - 0.1f)
            {
                bool big = r.NextDouble() < 0.12;
                float amp = big ? 0.8f + 0.4f * (float)r.NextDouble() : 0.15f + 0.35f * (float)r.NextDouble();
                float decay = big ? 0.012f : 0.003f + 0.004f * (float)r.NextDouble();
                var bp = Biquad.BandPass(big ? 1800f : 2500f + 3000f * (float)r.NextDouble(), 1.2f, LoopRate);
                int s0 = Mathf.RoundToInt(t * LoopRate);
                int len = Mathf.RoundToInt(decay * 8f * LoopRate);
                for (int i = 0; i < len && s0 + i < total; i++)
                {
                    float tt = i / (float)LoopRate;
                    d[s0 + i] += bp.Run(Noise(r)) * Env(tt, 0.0004f, decay) * amp * 3f;
                }
                if (big && r.NextDouble() < 0.6) t += 0.02f + 0.03f * (float)r.NextDouble();   // little bursts
                else t += 0.04f + 0.22f * (float)r.NextDouble();
            }
            var hp = Biquad.HighPass(50f, 0.7f, LoopRate);
            for (int i = 0; i < total; i++) d[i] = hp.Run(d[i]);
            return LoopFold(d, n, fade);
        }

        /// <summary>Steady passing-car texture (engine + tyre roar), seamless 3 s loop. The emitter moves the source
        /// along the road, so distance, panning and a little Doppler do the "pass".</summary>
        static float[] CarPass(System.Random r)
        {
            int n = 3 * LoopRate, fade = LoopRate / 3, total = n + fade;
            var d = new float[total];
            var tyre = Biquad.BandPass(750f, 0.6f, LoopRate);
            var tyre2 = Biquad.LowPass(2600f, 0.7f, LoopRate);
            var rumble = Biquad.LowPass(160f, 0.8f, LoopRate);
            float ph = 0f, brown = 0f;
            for (int i = 0; i < total; i++)
            {
                float t = i / (float)LoopRate;
                float engine = 82f * (1f + 0.015f * Mathf.Sin(2f * Mathf.PI * 0.7f * t));
                ph += 2f * Mathf.PI * engine / LoopRate;
                brown = brown * 0.99f + Noise(r) * 0.1f;
                float tone = Mathf.Sin(ph) * 0.35f + Mathf.Sin(2f * ph) * 0.2f + Mathf.Sin(3f * ph) * 0.08f;
                d[i] = tyre.Run(tyre2.Run(Noise(r))) * 0.9f + rumble.Run(brown) * 1.2f + tone * 0.3f;
            }
            return LoopFold(d, n, fade);
        }

        /// <summary>Distant traffic: low broadband hum with slow swells, seamless 10 s loop.</summary>
        static float[] TrafficHum(System.Random r)
        {
            int n = 10 * LoopRate, fade = LoopRate, total = n + fade;
            var d = new float[total];
            var lp = Biquad.LowPass(420f, 0.7f, LoopRate);
            var lp2 = Biquad.LowPass(120f, 0.8f, LoopRate);
            float loopSec = n / (float)LoopRate, brown = 0f;
            for (int i = 0; i < total; i++)
            {
                float u = (i / (float)LoopRate) / loopSec;
                float swell = 0.75f + 0.25f * Mathf.Sin(2f * Mathf.PI * u + 0.6f) * Mathf.Sin(2f * Mathf.PI * 3f * u);
                brown = brown * 0.995f + Noise(r) * 0.06f;
                d[i] = (lp.Run(Noise(r)) * 0.5f + lp2.Run(brown) * 1.4f) * swell;
            }
            return LoopFold(d, n, fade);
        }

        /// <summary>Pained breathing: AudioLibrary.BreathCycles (2) breaths of 2.4 s. Shaky inhale through the
        /// teeth, a held beat, then a breathy exhale with a faint voiced "mm". Starts and ends silent so it loops.</summary>
        static float[] Breath(System.Random r)
        {
            const float cycle = 2.4f;
            int perCycle = Mathf.RoundToInt(cycle * LoopRate);
            var d = new float[perCycle * AudioLibrary.BreathCycles];
            for (int c = 0; c < AudioLibrary.BreathCycles; c++)
            {
                int s0 = c * perCycle;
                var inBp = Biquad.BandPass(1500f + 200f * c, 1.1f, LoopRate);
                var outBp = Biquad.BandPass(650f, 0.9f, LoopRate);
                var outLp = Biquad.LowPass(1800f, 0.7f, LoopRate);
                float ph = 0f;
                float voiceHz = 135f + 10f * c;
                float shake = 6.5f + (float)r.NextDouble() * 2f;
                for (int i = 0; i < perCycle; i++)
                {
                    float t = i / (float)LoopRate;
                    float v = 0f;
                    // inhale 0.05-0.85 s: rising, trembling hiss
                    if (t >= 0.05f && t < 0.85f)
                    {
                        float u = (t - 0.05f) / 0.8f;
                        float env = Mathf.Sin(Mathf.PI * Mathf.Min(1f, u * 1.15f)) * (0.55f + 0.45f * u);
                        float trem = 0.7f + 0.3f * Mathf.Sin(2f * Mathf.PI * shake * t);
                        v += inBp.Run(Noise(r)) * env * trem * 0.9f;
                    }
                    else inBp.Run(0f);
                    // exhale 1.0-2.05 s: breathy with a faint pained hum
                    if (t >= 1.0f && t < 2.05f)
                    {
                        float u = (t - 1.0f) / 1.05f;
                        float env = Mathf.Pow(Mathf.Sin(Mathf.PI * u), 0.7f) * (1f - 0.35f * u);
                        ph += 2f * Mathf.PI * voiceHz * (1f - 0.08f * u) / LoopRate;
                        float hum = (Mathf.Sin(ph) + 0.4f * Mathf.Sin(2f * ph) + 0.15f * Mathf.Sin(3f * ph)) * 0.12f * Mathf.Sin(Mathf.PI * Mathf.Clamp01(u * 1.6f));
                        v += (outLp.Run(outBp.Run(Noise(r))) * 1.1f + hum) * env;
                    }
                    else { outBp.Run(0f); outLp.Run(0f); }
                    d[s0 + i] = v;
                }
            }
            return d;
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
