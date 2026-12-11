using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using Debug = UnityEngine.Debug;

namespace SplintIt.EditorTools
{
    /// <summary>
    /// Builds <see cref="VoiceLipSyncData"/> (Generated/Audio/Voice/VoiceLipSync.asset) for every voice line:
    /// Rhubarb Lip Sync (-f json, extended shapes G/H/X, the line's spoken text as -d dialog) when available,
    /// otherwise <see cref="LipSyncMath.Heuristic"/> (audio envelope + letters). The breath the voice pipeline puts
    /// before a line is given a slightly open mouth instead of whatever the recogniser guessed.
    /// Tracks whose clip, text and source are unchanged are kept.
    /// </summary>
    public static class LipSyncGenerator
    {
        public const string AssetPath = AudioAssetGenerator.VoiceDir + "/VoiceLipSync.asset";

        [Serializable] class RhubarbCue { public float start; public float end; public string value; }
        [Serializable] class RhubarbMeta { public string soundFile; public float duration; }
        [Serializable] class RhubarbFile { public RhubarbMeta metadata; public RhubarbCue[] mouthCues; }

        [MenuItem("SplintIt/Regenerate Lip Sync")]
        public static void RegenerateMenu()
        {
            var lib = AssetDatabase.LoadAssetAtPath<AudioLibrary>(AudioAssetGenerator.LibraryPath);
            if (lib == null) { Debug.LogWarning("[SplintIt] No audio library yet: run SplintIt/Generate Audio."); return; }
            Build(lib, null, true);
            AssetDatabase.SaveAssets();
        }

        /// <summary>Creates/updates the lip-sync asset and assigns it to the library.</summary>
        /// <param name="breathEnds">Breath lengths (s) of lines generated in this run, by key (may be null).</param>
        public static VoiceLipSyncData Build(AudioLibrary lib, Dictionary<string, float> breathEnds, bool force)
        {
            var data = AssetDatabase.LoadAssetAtPath<VoiceLipSyncData>(AssetPath);
            if (data == null)
            {
                data = ScriptableObject.CreateInstance<VoiceLipSyncData>();
                AssetDatabase.CreateAsset(data, AssetPath);
            }
            var old = new Dictionary<string, VoiceLipSyncData.Track>();
            if (data.tracks != null) foreach (var t in data.tracks) if (t != null && !string.IsNullOrEmpty(t.key)) old[t.key] = t;

            bool rhubarb = VoiceTools.RhubarbAvailable;
            string projectRoot = VoiceTools.ProjectRoot;
            string work = Path.Combine(projectRoot, "Temp", "SplintItLipSync");
            Directory.CreateDirectory(work);

            var tracks = new List<VoiceLipSyncData.Track>();
            var todo = new List<KeyValuePair<AudioVoiceLines.Line, VoiceLipSyncData.Track>>();
            foreach (var line in AudioVoiceLines.All)
            {
                string wavAsset = AudioAssetGenerator.VoiceDir + "/" + line.key + ".wav";
                var clip = AssetDatabase.LoadAssetAtPath<AudioClip>(wavAsset);
                if (clip == null) continue;
                string wavFull = Path.Combine(projectRoot, wavAsset);
                int frames = WavFrames(wavFull, out int rate);
                old.TryGetValue(line.key, out var prev);
                bool keep = !force && prev != null && prev.cues != null && prev.cues.Length > 0 && prev.samples == frames
                            && prev.spoken == line.spoken && (prev.source == "rhubarb" || !rhubarb)
                            && (breathEnds == null || !breathEnds.ContainsKey(line.key));
                var track = keep ? prev : new VoiceLipSyncData.Track { key = line.key, spoken = line.spoken, samples = frames };
                track.clip = clip;
                track.duration = rate > 0 ? frames / (float)rate : clip.length;
                if (!keep)
                {
                    float be = breathEnds != null && breathEnds.TryGetValue(line.key, out var b) ? b : (prev != null ? prev.breathEnd : 0f);
                    track.breathEnd = be;
                    todo.Add(new KeyValuePair<AudioVoiceLines.Line, VoiceLipSyncData.Track>(line, track));
                }
                tracks.Add(track);
            }

            int viaRhubarb = 0, viaHeuristic = 0;
            if (todo.Count > 0 && rhubarb)
            {
                var jobs = new List<VoiceTools.Job>();
                foreach (var kv in todo)
                {
                    string dialog = Path.Combine(work, kv.Key.key + ".txt");
                    File.WriteAllText(dialog, kv.Key.spoken.Replace("...", ",").Replace("  ", " "), new UTF8Encoding(false));
                    string json = Path.Combine(work, kv.Key.key + ".json");
                    if (File.Exists(json)) File.Delete(json);
                    jobs.Add(VoiceTools.RhubarbJob(Path.Combine(projectRoot, AudioAssetGenerator.VoiceDir, kv.Key.key + ".wav"), dialog, json, kv.Key.key));
                }
                int parallel = Mathf.Clamp(SystemInfo.processorCount / 2, 1, 6);
                VoiceTools.RunAll(jobs, parallel, "SplintIt: Rhubarb lip sync", 180000);
                foreach (var j in jobs) if (j.err.Length > 0 && j.exitCode != 0) Debug.LogWarning("[SplintIt] Rhubarb " + j.label + ": " + j.err);
            }
            foreach (var kv in todo)
            {
                var line = kv.Key;
                var track = kv.Value;
                List<VoiceLipSyncData.Cue> cues = null;
                string json = Path.Combine(work, line.key + ".json");
                if (rhubarb && File.Exists(json)) cues = ParseRhubarb(File.ReadAllText(json));
                if (cues != null && cues.Count > 0) { track.source = "rhubarb"; viaRhubarb++; }
                else
                {
                    string wavFull = Path.Combine(projectRoot, AudioAssetGenerator.VoiceDir, line.key + ".wav");
                    cues = WavIO.Read(wavFull, out var samples, out int rate) ? LipSyncMath.Heuristic(samples, rate, line.spoken) : new List<VoiceLipSyncData.Cue> { new VoiceLipSyncData.Cue(0f, MouthShape.X) };
                    track.source = "heuristic";
                    viaHeuristic++;
                }
                track.cues = ApplyBreath(cues, track.breathEnd, line.breath).ToArray();
                track.spoken = line.spoken;
            }

            data.tracks = tracks.ToArray();
            data.Invalidate();
            EditorUtility.SetDirty(data);
            lib.lipSync = data;
            EditorUtility.SetDirty(lib);
            Debug.Log("[SplintIt] Lip sync: " + tracks.Count + " tracks (" + viaRhubarb + " new via Rhubarb, " + viaHeuristic + " via heuristic, " + (tracks.Count - todo.Count) + " kept)");
            return data;
        }

        static List<VoiceLipSyncData.Cue> ParseRhubarb(string json)
        {
            RhubarbFile f;
            try { f = JsonUtility.FromJson<RhubarbFile>(json); }
            catch (Exception e) { Debug.LogWarning("[SplintIt] Rhubarb JSON: " + e.Message); return null; }
            if (f == null || f.mouthCues == null) return null;
            var cues = new List<VoiceLipSyncData.Cue>(f.mouthCues.Length);
            foreach (var c in f.mouthCues)
            {
                if (c == null || string.IsNullOrEmpty(c.value)) continue;
                cues.Add(new VoiceLipSyncData.Cue(c.start, ShapeFromLetter(c.value[0])));
            }
            return cues;
        }

        public static MouthShape ShapeFromLetter(char c)
        {
            switch (char.ToUpperInvariant(c))
            {
                case 'A': return MouthShape.A;
                case 'B': return MouthShape.B;
                case 'C': return MouthShape.C;
                case 'D': return MouthShape.D;
                case 'E': return MouthShape.E;
                case 'F': return MouthShape.F;
                case 'G': return MouthShape.G;
                case 'H': return MouthShape.H;
                default: return MouthShape.X;
            }
        }

        /// <summary>Replaces the cues inside the pre-line breath with a breathing mouth (slightly open; open for
        /// a gasp or a relief sigh), then hands over to the speech cue active at the breath's end.</summary>
        public static List<VoiceLipSyncData.Cue> ApplyBreath(List<VoiceLipSyncData.Cue> cues, float breathEnd, AudioVoiceLines.Breath kind)
        {
            if (breathEnd <= 0.02f || kind == AudioVoiceLines.Breath.None || cues == null || cues.Count == 0) return cues;
            var arr = cues.ToArray();
            int at = LipSyncMath.FindCue(arr, breathEnd);
            MouthShape handover = at >= 0 ? arr[at].shape : MouthShape.X;
            MouthShape breathShape = kind == AudioVoiceLines.Breath.Gasp || kind == AudioVoiceLines.Breath.Sigh ? MouthShape.C : MouthShape.B;
            var o = new List<VoiceLipSyncData.Cue>
            {
                new VoiceLipSyncData.Cue(0f, MouthShape.X),
                new VoiceLipSyncData.Cue(0.03f, breathShape),
                new VoiceLipSyncData.Cue(breathEnd, handover == breathShape ? MouthShape.X : handover)
            };
            foreach (var c in arr) if (c.time > breathEnd + 1e-4f) o.Add(c);
            for (int k = o.Count - 1; k >= 1; k--) if (o[k].shape == o[k - 1].shape) o.RemoveAt(k);
            return o;
        }

        static int WavFrames(string path, out int rate)
        {
            rate = 0;
            if (!WavIO.Read(path, out var d, out rate)) return 0;
            return d.Length;
        }
    }

    /// <summary>Minimal 16-bit PCM WAV reader/writer for the voice pipeline.</summary>
    public static class WavIO
    {
        public static bool Read(string path, out float[] data, out int rate)
        {
            data = null;
            rate = 22050;
            if (!File.Exists(path)) return false;
            var bytes = File.ReadAllBytes(path);
            if (bytes.Length < 44 || Encoding.ASCII.GetString(bytes, 0, 4) != "RIFF") return false;
            int pos = 12, channels = 1, bits = 16, format = 1;
            while (pos + 8 <= bytes.Length)
            {
                string id = Encoding.ASCII.GetString(bytes, pos, 4);
                int size = BitConverter.ToInt32(bytes, pos + 4);
                int body = pos + 8;
                if (id == "fmt ")
                {
                    format = BitConverter.ToInt16(bytes, body);
                    channels = Math.Max(1, (int)BitConverter.ToInt16(bytes, body + 2));
                    rate = BitConverter.ToInt32(bytes, body + 4);
                    bits = BitConverter.ToInt16(bytes, body + 14);
                }
                else if (id == "data")
                {
                    if (size < 0 || size > bytes.Length - body) size = bytes.Length - body;   // streamed headers
                    int frames;
                    if (bits == 16)
                    {
                        frames = size / (2 * channels);
                        data = new float[frames];
                        for (int i = 0; i < frames; i++) data[i] = BitConverter.ToInt16(bytes, body + i * 2 * channels) / 32768f;
                        return true;
                    }
                    if (bits == 32 && format == 3)
                    {
                        frames = size / (4 * channels);
                        data = new float[frames];
                        for (int i = 0; i < frames; i++) data[i] = BitConverter.ToSingle(bytes, body + i * 4 * channels);
                        return true;
                    }
                    return false;
                }
                pos = body + size + (size & 1);
            }
            return false;
        }

        public static void Write(string path, float[] data, int rate)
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
                foreach (float v in data) w.Write((short)Mathf.RoundToInt(Mathf.Clamp(v, -1f, 1f) * 32767f));
            }
        }
    }
}
