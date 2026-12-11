"""Kokoro TTS command-line wrapper used by SplintIt's AudioAssetGenerator (editor-only tool).

Reads the text from stdin and writes a 16-bit mono WAV:
    python kokoro_tts.py --model kokoro-v1.0.fp16.onnx --voices voices-v1.0.bin \
        --voice bm_daniel --lang en-gb --speed 1.0 --accent london --out line.wav
Needs:  pip install kokoro-onnx   (https://github.com/thewh1teagle/kokoro-onnx, MIT; model Apache-2.0)
"""
import argparse
import re
import sys
import wave

import numpy as np
import onnxruntime
from kokoro_onnx import Kokoro

onnxruntime.set_default_logger_severity(3)   # hide constant-folding warnings


# --- light London / MLE accent nudges, applied to the espeak en-gb phonemes (kept sparing on purpose) ----------
VOWELS = "aeiouɑɒɔəɛɪʊʌæɐɜː"
WORD_FIXES = [            # espeak's take on slang words -> how a Londoner says them
    ("ɪnnˈɪt", "ˈɪnɪʔ"),  # innit
    ("jˈɛh", "jˈɛː"),     # yeah
    ("sˈʌmat", "sˈʌməʔ"), # summat
    ("bɹˈʌv", "bɹˈʌv"),   # bruv (already fine)
]


def londonise(ph):
    for a, b in WORD_FIXES:
        ph = ph.replace(a, b)
    # glottal T: word-final after a vowel / n ("got a", "it", "don't", "mate"), and between a vowel and an
    # unstressed schwa ("better", "water", "bottle"). Never inside tʃ or before s ("that's").
    ph = re.sub(r"(?<=[" + VOWELS + r"n])t(?=[\s,.!?;:…—]|$)", "ʔ", ph)
    ph = re.sub(r"(?<=[" + VOWELS + r"])t(?=ə)", "ʔ", ph)
    # vowel shifts (FACE, PRICE, GOAT, MOUTH)
    ph = ph.replace("eɪ", "æɪ").replace("aɪ", "ɑɪ").replace("əʊ", "ʌʊ").replace("aʊ", "æʊ")
    return ph


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--model", required=True)
    ap.add_argument("--voices", required=True)
    ap.add_argument("--voice", default="bm_lewis")
    ap.add_argument("--lang", default="en-gb")
    ap.add_argument("--speed", type=float, default=1.0)
    ap.add_argument("--out", required=True)
    ap.add_argument("--accent", default="none", choices=["none", "london"])
    ap.add_argument("--print-phonemes", action="store_true")
    a = ap.parse_args()
    text = sys.stdin.buffer.read().decode("utf-8").strip()
    if not text:
        sys.exit("no text on stdin")
    k = Kokoro(a.model, a.voices)
    voice = a.voice
    if "+" in voice:  # blend two voices, e.g. "bm_lewis+bm_daniel"
        parts = voice.split("+")
        voice = np.mean([k.get_voice_style(p) for p in parts], axis=0)
    speed = max(0.5, min(2.0, a.speed))
    if a.accent == "london":
        ph = londonise(k.tokenizer.phonemize(text, a.lang))
        if a.print_phonemes:
            sys.stderr.buffer.write((ph + "\n").encode("utf-8"))
        samples, rate = k.create(ph, voice=voice, speed=speed, lang=a.lang, is_phonemes=True)
    else:
        samples, rate = k.create(text, voice=voice, speed=speed, lang=a.lang)
    pcm = (np.clip(np.asarray(samples, dtype=np.float32), -1.0, 1.0) * 32767.0).astype("<i2")
    with wave.open(a.out, "wb") as w:
        w.setnchannels(1)
        w.setsampwidth(2)
        w.setframerate(int(rate))
        w.writeframes(pcm.tobytes())


if __name__ == "__main__":
    main()
