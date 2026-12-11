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
    /// Finds and runs the external voice tools used by <see cref="AudioAssetGenerator"/>:
    ///   * Kokoro TTS (preferred; the London voice): a python.exe with "pip install kokoro-onnx", the Kokoro model
    ///     (kokoro-v1.0[.fp16].onnx + voices-v1.0.bin) and tools/voice/kokoro_tts.py, which adds light London accent
    ///     nudges (glottal T, FACE/PRICE/GOAT/MOUTH vowel shifts) on the phonemes. Voice default bm_daniel.
    ///   * Piper TTS (neural voice). Either the standalone piper.exe (github.com/rhasspy/piper releases,
    ///     piper_windows_amd64.zip) or a python.exe that has "pip install piper-tts" (OHF-Voice/piper1-gpl).
    ///   * A Piper voice model (.onnx + .onnx.json), default en_US-ryan-high (huggingface.co/rhasspy/piper-voices).
    ///   * Rhubarb Lip Sync (github.com/DanielSWolf/rhubarb-lip-sync releases, Windows zip) for mouth cues.
    /// Lookup order for each: EditorPrefs (menu SplintIt/Voice Tools/...), environment variable
    /// (SPLINTIT_PIPER, SPLINTIT_PIPER_MODEL, SPLINTIT_RHUBARB), then the project folder tools/voice/
    /// (tools/voice/piper/piper.exe, tools/voice/voices/*.onnx, tools/voice/rhubarb/rhubarb.exe; that folder is
    /// git-ignored, see tools/voice/README.md). Without Piper the generator falls back to Windows SAPI; without
    /// Rhubarb the mouth cues come from an audio-envelope + text heuristic.
    /// </summary>
    public static class VoiceTools
    {
        const string PrefPiper = "SplintIt.Voice.Piper";
        const string PrefModel = "SplintIt.Voice.PiperModel";
        const string PrefRhubarb = "SplintIt.Voice.Rhubarb";
        const string PrefKokoroPython = "SplintIt.Voice.KokoroPython";
        const string PrefKokoroModel = "SplintIt.Voice.KokoroModel";
        const string PrefKokoroVoice = "SplintIt.Voice.KokoroVoice";
        const string PrefKokoroAccent = "SplintIt.Voice.KokoroAccent";
        const string PrefEngine = "SplintIt.Voice.Engine";
        public const string DefaultModel = "en_US-ryan-high";
        public const string DefaultKokoroVoice = "bm_daniel";

        public enum Engine { Kokoro, Piper, Sapi }

        public static string ProjectRoot => Path.GetDirectoryName(Application.dataPath);
        public static string ProjectToolsDir => Path.Combine(ProjectRoot, "tools", "voice");

        static string FirstExisting(params string[] paths)
        {
            foreach (var p in paths)
                if (!string.IsNullOrEmpty(p) && File.Exists(p)) return Path.GetFullPath(p);
            return null;
        }

        public static string PiperPath => FirstExisting(
            EditorPrefs.GetString(PrefPiper, ""),
            Environment.GetEnvironmentVariable("SPLINTIT_PIPER"),
            Path.Combine(ProjectToolsDir, "piper", "piper.exe"));

        public static string ModelPath
        {
            get
            {
                var direct = FirstExisting(
                    EditorPrefs.GetString(PrefModel, ""),
                    Environment.GetEnvironmentVariable("SPLINTIT_PIPER_MODEL"),
                    Path.Combine(ProjectToolsDir, "voices", DefaultModel + ".onnx"));
                if (direct != null) return direct;
                // any model next to the tools
                foreach (var dir in new[] { Path.Combine(ProjectToolsDir, "voices"), PiperPath != null ? Path.Combine(Path.GetDirectoryName(PiperPath), "voices") : null })
                {
                    if (dir == null || !Directory.Exists(dir)) continue;
                    var all = Directory.GetFiles(dir, "*.onnx");
                    if (all.Length > 0) return all[0];
                }
                return null;
            }
        }

        public static string RhubarbPath => FirstExisting(
            EditorPrefs.GetString(PrefRhubarb, ""),
            Environment.GetEnvironmentVariable("SPLINTIT_RHUBARB"),
            Path.Combine(ProjectToolsDir, "rhubarb", "rhubarb.exe"));

        public static bool PiperAvailable => PiperPath != null && ModelPath != null && File.Exists(ModelPath + ".json");

        public static string KokoroScript => FirstExisting(Path.Combine(ProjectToolsDir, "kokoro_tts.py"));
        public static string KokoroPython => FirstExisting(
            EditorPrefs.GetString(PrefKokoroPython, ""),
            Environment.GetEnvironmentVariable("SPLINTIT_KOKORO_PYTHON"),
            Path.Combine(ProjectToolsDir, "kokoro", "venv", "Scripts", "python.exe"));
        public static string KokoroModel => FirstExisting(
            EditorPrefs.GetString(PrefKokoroModel, ""),
            Environment.GetEnvironmentVariable("SPLINTIT_KOKORO_MODEL"),
            Path.Combine(ProjectToolsDir, "kokoro", "kokoro-v1.0.fp16.onnx"),
            Path.Combine(ProjectToolsDir, "kokoro", "kokoro-v1.0.onnx"));
        public static string KokoroVoices => KokoroModel != null ? FirstExisting(Path.Combine(Path.GetDirectoryName(KokoroModel), "voices-v1.0.bin")) : null;
        /// <summary>Kokoro voice id (or "a+b" blend), default bm_daniel.</summary>
        public static string KokoroVoice => EditorPrefs.GetString(PrefKokoroVoice, DefaultKokoroVoice);
        /// <summary>"london" (accent nudges) or "none".</summary>
        public static string KokoroAccent => EditorPrefs.GetString(PrefKokoroAccent, "london");
        public static bool KokoroAvailable => KokoroScript != null && KokoroPython != null && KokoroModel != null && KokoroVoices != null;

        /// <summary>Engine used for new clips: EditorPrefs "SplintIt.Voice.Engine" (auto|kokoro|piper|sapi), auto =
        /// Kokoro, then Piper, then Windows SAPI.</summary>
        public static Engine PreferredEngine
        {
            get
            {
                string want = EditorPrefs.GetString(PrefEngine, "auto");
                if (want == "kokoro" && KokoroAvailable) return Engine.Kokoro;
                if (want == "piper" && PiperAvailable) return Engine.Piper;
                if (want == "sapi") return Engine.Sapi;
                if (KokoroAvailable) return Engine.Kokoro;
                if (PiperAvailable) return Engine.Piper;
                return Engine.Sapi;
            }
        }

        public static string EngineName(Engine e)
        {
            switch (e)
            {
                case Engine.Kokoro: return "kokoro:" + KokoroVoice + ":" + KokoroAccent;
                case Engine.Piper: return "piper:" + ModelName;
                default: return "sapi";
            }
        }
        public static bool RhubarbAvailable => RhubarbPath != null;
        public static string ModelName => ModelPath != null ? Path.GetFileNameWithoutExtension(ModelPath) : "";

        // ------------------------------------------------------------------ menu

        [MenuItem("SplintIt/Voice Tools/Locate Piper (piper.exe or python.exe)...")]
        static void LocatePiper()
        {
            string p = EditorUtility.OpenFilePanel("Piper executable (piper.exe, or python.exe with piper-tts)", "", "exe");
            if (!string.IsNullOrEmpty(p)) EditorPrefs.SetString(PrefPiper, p);
            LogStatus();
        }

        [MenuItem("SplintIt/Voice Tools/Locate Piper Voice Model (.onnx)...")]
        static void LocateModel()
        {
            string p = EditorUtility.OpenFilePanel("Piper voice model", "", "onnx");
            if (!string.IsNullOrEmpty(p)) EditorPrefs.SetString(PrefModel, p);
            LogStatus();
        }

        [MenuItem("SplintIt/Voice Tools/Locate Rhubarb (rhubarb.exe)...")]
        static void LocateRhubarb()
        {
            string p = EditorUtility.OpenFilePanel("Rhubarb Lip Sync executable", "", "exe");
            if (!string.IsNullOrEmpty(p)) EditorPrefs.SetString(PrefRhubarb, p);
            LogStatus();
        }

        [MenuItem("SplintIt/Voice Tools/Locate Kokoro Python (venv with kokoro-onnx)...")]
        static void LocateKokoroPython()
        {
            string p = EditorUtility.OpenFilePanel("python.exe of a venv with kokoro-onnx installed", "", "exe");
            if (!string.IsNullOrEmpty(p)) EditorPrefs.SetString(PrefKokoroPython, p);
            LogStatus();
        }

        [MenuItem("SplintIt/Voice Tools/Locate Kokoro Model (.onnx, voices-v1.0.bin next to it)...")]
        static void LocateKokoroModel()
        {
            string p = EditorUtility.OpenFilePanel("Kokoro model", "", "onnx");
            if (!string.IsNullOrEmpty(p)) EditorPrefs.SetString(PrefKokoroModel, p);
            LogStatus();
        }

        [MenuItem("SplintIt/Voice Tools/Clear Tool Paths")]
        static void ClearPaths()
        {
            EditorPrefs.DeleteKey(PrefPiper);
            EditorPrefs.DeleteKey(PrefModel);
            EditorPrefs.DeleteKey(PrefRhubarb);
            EditorPrefs.DeleteKey(PrefKokoroPython);
            EditorPrefs.DeleteKey(PrefKokoroModel);
            LogStatus();
        }

        [MenuItem("SplintIt/Voice Tools/Show Status")]
        public static void LogStatus()
        {
            Debug.Log("[SplintIt] Voice tools (engine: " + EngineName(PreferredEngine) + "):" +
                      "\n  Kokoro:  " + (KokoroAvailable ? KokoroPython + " | " + KokoroModel + " | voice " + KokoroVoice + " | accent " + KokoroAccent : "(not found)") +
                      "\n  Piper:   " + (PiperPath ?? "(not found)") +
                      "\n  Model:   " + (ModelPath ?? "(not found)") +
                      "\n  Rhubarb: " + (RhubarbPath ?? "(not found -> envelope heuristic lip sync)") +
                      "\n  Install: see tools/voice/README.md");
        }

        /// <summary>Editor-only setter (automation / CI): pass null to leave a path unchanged.</summary>
        public static void SetKokoro(string python, string model, string voice, string accent)
        {
            if (python != null) EditorPrefs.SetString(PrefKokoroPython, python);
            if (model != null) EditorPrefs.SetString(PrefKokoroModel, model);
            if (voice != null) EditorPrefs.SetString(PrefKokoroVoice, voice);
            if (accent != null) EditorPrefs.SetString(PrefKokoroAccent, accent);
        }

        /// <summary>auto | kokoro | piper | sapi</summary>
        public static void SetEngine(string engine) { EditorPrefs.SetString(PrefEngine, engine); }

        public static void SetPaths(string piper, string model, string rhubarb)
        {
            if (piper != null) EditorPrefs.SetString(PrefPiper, piper);
            if (model != null) EditorPrefs.SetString(PrefModel, model);
            if (rhubarb != null) EditorPrefs.SetString(PrefRhubarb, rhubarb);
        }

        // ------------------------------------------------------------------ process helpers

        public class Job
        {
            public string exe, args, stdin, label;
            public Process proc;
            public readonly StringBuilder err = new StringBuilder();
            public int exitCode = -1;
        }

        /// <summary>Runs jobs with at most <paramref name="parallel"/> processes at once (plain arguments, no
        /// shell). Shows a cancelable progress bar. Returns false if cancelled.</summary>
        public static bool RunAll(List<Job> jobs, int parallel, string title, int timeoutMs = 120000)
        {
            var running = new List<Job>();
            int next = 0, done = 0;
            bool cancelled = false;
            try
            {
                while (done < jobs.Count)
                {
                    while (!cancelled && running.Count < parallel && next < jobs.Count)
                    {
                        var j = jobs[next++];
                        Start(j);
                        running.Add(j);
                    }
                    for (int i = running.Count - 1; i >= 0; i--)
                    {
                        var j = running[i];
                        if (j.proc == null || j.proc.WaitForExit(15))
                        {
                            if (j.proc != null) { j.proc.WaitForExit(); j.exitCode = j.proc.ExitCode; j.proc.Dispose(); j.proc = null; }
                            running.RemoveAt(i);
                            done++;
                        }
                        else if ((DateTime.Now - j.proc.StartTime).TotalMilliseconds > timeoutMs)
                        {
                            try { j.proc.Kill(); } catch { }
                        }
                    }
                    if (cancelled && running.Count == 0) break;
                    if (EditorUtility.DisplayCancelableProgressBar(title, done + " / " + jobs.Count + (running.Count > 0 ? "  " + running[0].label : ""), done / (float)Mathf.Max(1, jobs.Count)))
                        cancelled = true;
                }
            }
            finally { EditorUtility.ClearProgressBar(); }
            return !cancelled;
        }

        static void Start(Job j)
        {
            var psi = new ProcessStartInfo(j.exe, j.args)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardInput = j.stdin != null,
                RedirectStandardError = true,
                RedirectStandardOutput = true,
                WorkingDirectory = Path.Combine(ProjectRoot, "Temp")
            };
            try
            {
                var p = new Process { StartInfo = psi };
                p.ErrorDataReceived += (s, e) => { if (e.Data != null) lock (j.err) j.err.AppendLine(e.Data); };
                p.OutputDataReceived += (s, e) => { };
                p.Start();
                p.BeginErrorReadLine();
                p.BeginOutputReadLine();
                if (j.stdin != null)
                {
                    var bytes = new UTF8Encoding(false).GetBytes(j.stdin + "\n");
                    p.StandardInput.BaseStream.Write(bytes, 0, bytes.Length);
                    p.StandardInput.BaseStream.Flush();
                    p.StandardInput.Close();
                }
                j.proc = p;
            }
            catch (Exception e)
            {
                lock (j.err) j.err.AppendLine(e.Message);
                j.proc = null;
            }
        }

        static string Q(string path) { return "\"" + path + "\""; }

        static string Inv(float f) { return f.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture); }

        /// <summary>A Piper job for one line (text via stdin, settings as plain command-line args).</summary>
        public static Job PiperJob(AudioVoiceLines.Line line, string outWav)
        {
            string exe = PiperPath;
            bool python = Path.GetFileNameWithoutExtension(exe).StartsWith("python", StringComparison.OrdinalIgnoreCase);
            var sb = new StringBuilder();
            if (python) sb.Append("-m piper ");
            sb.Append("-m ").Append(Q(ModelPath));
            sb.Append(" --output_file ").Append(Q(outWav));
            sb.Append(" --length_scale ").Append(Inv(line.LengthScale));
            sb.Append(" --noise_scale ").Append(Inv(line.NoiseScale));
            sb.Append(" --noise_w ").Append(Inv(line.NoiseW));
            sb.Append(" --sentence_silence ").Append(Inv(line.mood == NpcReaction.Mood.Relieved ? 0.22f : 0.16f));
            if (!python) sb.Append(" -q");
            return new Job { exe = exe, args = sb.ToString(), stdin = line.spoken, label = line.key };
        }

        /// <summary>A Kokoro job for one line: tools/voice/kokoro_tts.py, text via stdin, speed = 1 / length scale.</summary>
        public static Job KokoroJob(AudioVoiceLines.Line line, string outWav)
        {
            var sb = new StringBuilder();
            sb.Append("-I -X utf8 ").Append(Q(KokoroScript));
            sb.Append(" --model ").Append(Q(KokoroModel));
            sb.Append(" --voices ").Append(Q(KokoroVoices));
            sb.Append(" --voice ").Append(KokoroVoice);
            sb.Append(" --lang en-gb --accent ").Append(KokoroAccent == "london" ? "london" : "none");
            sb.Append(" --speed ").Append(Inv(1f / Mathf.Max(0.5f, line.LengthScale)));
            sb.Append(" --out ").Append(Q(outWav));
            return new Job { exe = KokoroPython, args = sb.ToString(), stdin = line.spoken, label = line.key };
        }

        /// <summary>A Rhubarb job: JSON cues for a WAV, guided by the line's text (-d dialog file).</summary>
        public static Job RhubarbJob(string wav, string dialogFile, string outJson, string label)
        {
            string args = "-f json --extendedShapes GHX -r pocketSphinx --threads 2 --quiet -d " + Q(dialogFile) + " -o " + Q(outJson) + " " + Q(wav);
            return new Job { exe = RhubarbPath, args = args, label = label };
        }

        /// <summary>Windows SAPI fallback: one PowerShell script for all lines (raw 22.05 kHz WAVs).</summary>
        public static void RunSapi(List<AudioVoiceLines.Line> lines, string rawDir)
        {
            string script = Path.Combine(ProjectRoot, "Temp", "SplintItVoices.ps1");
            var sb = new StringBuilder();
            sb.AppendLine("Add-Type -AssemblyName System.Speech");
            sb.AppendLine("$s = New-Object System.Speech.Synthesis.SpeechSynthesizer");
            sb.AppendLine("$names = $s.GetInstalledVoices() | ForEach-Object { $_.VoiceInfo.Name }");
            sb.AppendLine("if ($names -contains 'Microsoft David Desktop') { $s.SelectVoice('Microsoft David Desktop') }");
            sb.AppendLine("$s.Volume = 100");
            sb.AppendLine("$fmt = New-Object System.Speech.AudioFormat.SpeechAudioFormatInfo(22050, [System.Speech.AudioFormat.AudioBitsPerSample]::Sixteen, [System.Speech.AudioFormat.AudioChannel]::Mono)");
            foreach (var line in lines)
            {
                string outPath = Path.Combine(rawDir, line.key + ".wav").Replace('/', '\\');
                int rate = Mathf.Clamp(Mathf.RoundToInt((1f - line.LengthScale) * 10f) - 1, -4, 3);
                sb.AppendLine("$s.Rate = " + rate);
                sb.AppendLine("$s.SetOutputToWaveFile('" + outPath.Replace("'", "''") + "', $fmt)");
                sb.AppendLine("$s.Speak('" + line.spoken.Replace("'", "''") + "')");
            }
            sb.AppendLine("$s.SetOutputToNull()");
            sb.AppendLine("$s.Dispose()");
            File.WriteAllText(script, sb.ToString(), new UTF8Encoding(true));
            var job = new Job { exe = "powershell.exe", args = "-NoProfile -ExecutionPolicy Bypass -File " + Q(script), label = "SAPI" };
            RunAll(new List<Job> { job }, 1, "SplintIt: Windows SAPI voices", 180000);
            if (job.err.Length > 0) Debug.LogWarning("[SplintIt] Voice synthesis (SAPI): " + job.err);
        }
    }
}
