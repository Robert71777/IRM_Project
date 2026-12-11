# Voice tools (optional, editor-only)

`SplintIt/Generate Audio` and `SplintIt/Regenerate Voice Lines` synthesise the injured friend's voice lines.
They work out of the box on Windows (SAPI fallback), but sound far better with these free tools installed.
Nothing here ships in the build or the repo (this folder is git-ignored apart from this README).

The friend is a young Londoner. The default (and best) engine is **Kokoro** with the `bm_daniel` British voice plus
light London accent nudges from `kokoro_tts.py` (glottal T in "innit"/"got a"/"better", FACE/PRICE/GOAT/MOUTH vowel
shifts); Piper and SAPI are fallbacks. Engine order: Kokoro -> Piper -> Windows SAPI (override with the EditorPrefs key
`SplintIt.Voice.Engine` = auto|kokoro|piper|sapi, or `VoiceTools.SetEngine`).

| Tool | Get it | Put it at |
|---|---|---|
| Kokoro TTS (London voice) | `py -m venv tools/voice/kokoro/venv` then `tools/voice/kokoro/venv/Scripts/pip install kokoro-onnx` (https://github.com/thewh1teagle/kokoro-onnx, MIT) | python at `tools/voice/kokoro/venv/Scripts/python.exe` |
| Kokoro model (Apache-2.0) | https://github.com/thewh1teagle/kokoro-onnx/releases/tag/model-files-v1.1 -> `kokoro-v1.0.fp16.onnx` and `voices-v1.0.bin` | `tools/voice/kokoro/` (both files side by side) |
| Piper TTS (neural voice) | https://github.com/rhasspy/piper/releases/tag/2023.11.14-2 -> `piper_windows_amd64.zip` (MIT) | `tools/voice/piper/piper.exe` (keep the zip's `espeak-ng-data` + DLLs next to it) |
| Voice model | https://huggingface.co/rhasspy/piper-voices/tree/main/en/en_US/ryan/high -> `en_US-ryan-high.onnx` **and** `en_US-ryan-high.onnx.json` | `tools/voice/voices/` |
| Rhubarb Lip Sync | https://github.com/DanielSWolf/rhubarb-lip-sync/releases/tag/v1.14.0 -> `Rhubarb-Lip-Sync-1.14.0-Windows.zip` (MIT) | `tools/voice/rhubarb/rhubarb.exe` (keep its `res` folder next to it) |

Alternatives:
* Paths elsewhere: menu `SplintIt/Voice Tools/Locate ...` (stored in EditorPrefs), or the environment variables
  `SPLINTIT_KOKORO_PYTHON`, `SPLINTIT_KOKORO_MODEL`, `SPLINTIT_PIPER`, `SPLINTIT_PIPER_MODEL`, `SPLINTIT_RHUBARB`.
  Kokoro voice / accent: EditorPrefs `SplintIt.Voice.KokoroVoice` (default `bm_daniel`; `bm_lewis`, `bm_george`,
  `bm_fable`, or a blend like `bm_daniel+bm_lewis`) and `SplintIt.Voice.KokoroAccent` (`london` | `none`).
* Editing the lines in `AudioVoiceLines.cs` regenerates every clip on the next `SplintIt/Generate Audio`
  (the library stores a hash of the script). Do that only on a machine with the neural TTS installed, otherwise
  the forced lines fall back to Windows SAPI. `SplintIt/Voice Tools/Show Status` logs what is found.
* Newer Piper voices (model card says "Requires Piper 1.5") need the maintained Python build:
  `python -m venv venv && venv\Scripts\pip install piper-tts` (https://github.com/OHF-Voice/piper1-gpl), then point
  "Locate Piper" at `venv\Scripts\python.exe` (the generator calls `python -m piper` with the same arguments).
* Piper fallback model: any Piper `.onnx` (+ `.onnx.json`). Single-speaker models only (the generator does not pass a
  speaker id); a British one such as `en_GB-northern_english_male-medium` (CC BY-SA 4.0, Python piper build) is the
  closest Piper fallback, though not a London accent. `en_US-ryan-high` (CC BY-NC-SA 4.0, US accent) was the
  previous voice. Changing the model regenerates all lines automatically.

Without Piper the lines come from Windows SAPI (same post-processing); without Rhubarb the mouth cues come from an
audio-envelope + text heuristic (cruder, but the lip sync still works). Generated clips and cues are committed
under `Assets/SplintItDemo/Generated/Audio/`, so teammates only need the tools to *re*generate.
