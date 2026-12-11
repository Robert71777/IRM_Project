# Audio credits

## Voice

The injured friend is a young Londoner. His lines (`Voice/*.wav`, text in `Scripts/Runtime/AudioVoiceLines.cs`) are
synthesised offline by `SplintIt/Generate Audio` (`Scripts/Editor/AudioAssetGenerator.cs`, `VoiceTools.cs`), then
post-processed in the editor (`VoicePostProcess.cs`: breaths, strain, mood pitch/tempo, small-room reflections,
-16 LUFS, 48 kHz mono). Generation-time tools only: nothing below is shipped in the build or the repository.

- **TTS model:** Kokoro-82M v1.0 (https://huggingface.co/hexgrad/Kokoro-82M), **Apache-2.0**, ONNX export from
  https://github.com/thewh1teagle/kokoro-onnx (`kokoro-v1.0.fp16.onnx`, `voices-v1.0.bin`).
  Voice: **`bm_daniel`** (British English male), with light London accent nudges applied to the phonemes by
  `tools/voice/kokoro_tts.py` (glottal T, FACE/PRICE/GOAT/MOUTH vowel shifts).
- **Runtime library:** kokoro-onnx (MIT), onnxruntime (MIT), espeak-ng via espeakng-loader / phonemizer
  (GPL-3.0, phonemisation at generation time only).
- **Fallbacks (machines without Kokoro):** Piper TTS (https://github.com/rhasspy/piper, MIT) with a Piper voice model
  (see `tools/voice/README.md`; check that model's MODEL_CARD licence), then Microsoft Windows SAPI.
- Earlier builds of this project used Piper `en_US-ryan-high` (CC BY-NC-SA 4.0); those clips have been replaced.

## Lip sync

Mouth cues (`Voice/VoiceLipSync.asset`) are generated with Rhubarb Lip Sync 1.14.0
(https://github.com/DanielSWolf/rhubarb-lip-sync), MIT licence (bundled PocketSphinx models: BSD-style).
Generation-time tool only; not shipped. Without it, cues come from a built-in envelope + text heuristic.

## Everything else

All SFX, ambience loops, breathing and menu music in this folder are generated procedurally by
`AudioAssetGenerator.cs` (no third-party audio).
