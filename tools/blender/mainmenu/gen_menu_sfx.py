"""Procedural main-menu UI sounds for SplintIt VR (original, CC0 / made for this project).
Soft, low-level sounds so the menu stays calm in a headset:
  MM_Hover.wav    tiny high blip (pointer enters a button)
  MM_Click.wav    soft wooden "tock" (button press)
  MM_Confirm.wav  two-note bell chime (start a scenario)
  MM_Back.wav     short descending chime (back / close a panel)
  MM_Whoosh.wav   airy swell used with the fade-to-black transition
usage: python -I gen_menu_sfx.py <out_dir>"""
import math, os, sys, wave
import numpy as np

SR = 44100
OUT = sys.argv[1] if len(sys.argv) > 1 else "."
rng = np.random.default_rng(7)


def t_axis(seconds):
    return np.arange(int(SR * seconds)) / SR


def env(t, attack, decay):
    a = np.clip(t / max(attack, 1e-4), 0, 1)
    return a * np.exp(-np.maximum(t - attack, 0) / decay)


def lowpass(x, cutoff):
    # one-pole low-pass, run twice for a gentle 12 dB/oct slope
    k = math.exp(-2 * math.pi * cutoff / SR)
    for _ in range(2):
        y = np.empty_like(x)
        acc = 0.0
        for i, v in enumerate(x):
            acc = (1 - k) * v + k * acc
            y[i] = acc
        x = y
    return x


def bell(t, f, decay, partials=((1, 1.0), (2.0, 0.35), (2.76, 0.18), (5.4, 0.05))):
    y = np.zeros_like(t)
    for ratio, amp in partials:
        y += amp * np.sin(2 * math.pi * f * ratio * t) * np.exp(-t / (decay / (0.6 + ratio * 0.4)))
    return y


def save(name, y, peak_db):
    y = y - np.mean(y)
    fade = min(len(y), int(SR * 0.01))
    y[-fade:] *= np.linspace(1, 0, fade)
    y = y / (np.max(np.abs(y)) + 1e-9) * (10 ** (peak_db / 20))
    data = (np.clip(y, -1, 1) * 32767).astype(np.int16)
    path = os.path.join(OUT, name)
    with wave.open(path, "wb") as w:
        w.setnchannels(1); w.setsampwidth(2); w.setframerate(SR)
        w.writeframes(data.tobytes())
    print("wrote", path, "%.3fs" % (len(y) / SR))


def hover():
    t = t_axis(0.07)
    f = 2350 * (1 - 0.06 * t / t[-1])
    ph = 2 * math.pi * np.cumsum(f) / SR
    return np.sin(ph) * env(t, 0.002, 0.014)


def click():
    t = t_axis(0.16)
    body = (np.sin(2 * math.pi * 520 * t) + 0.45 * np.sin(2 * math.pi * 1090 * t) + 0.2 * np.sin(2 * math.pi * 1730 * t)) * env(t, 0.0015, 0.035)
    noise = lowpass(rng.standard_normal(len(t)), 3500) * env(t, 0.0005, 0.004) * 1.2
    return body + noise


def confirm():
    t = t_axis(1.1)
    a = bell(t, 659.25, 0.45)
    d = int(SR * 0.085)
    b = np.zeros_like(t)
    b[d:] = bell(t[:-d], 987.77, 0.55)
    soft = env(t, 0.004, 10.0)
    return (a * 0.8 + b) * soft


def back():
    t = t_axis(0.6)
    a = bell(t, 880.0, 0.22)
    d = int(SR * 0.06)
    b = np.zeros_like(t)
    b[d:] = bell(t[:-d], 659.25, 0.3)
    return a * 0.7 + b


def whoosh():
    t = t_axis(1.2)
    n = rng.standard_normal(len(t))
    lo = lowpass(n, 900)
    hi = lowpass(n, 2600) - lo
    shape = np.sin(np.pi * np.clip(t / t[-1], 0, 1)) ** 2
    return (lo * 0.8 + hi * 0.35 * shape) * shape


if __name__ == "__main__":
    os.makedirs(OUT, exist_ok=True)
    save("MM_Hover.wav", hover(), -22)
    save("MM_Click.wav", click(), -10)
    save("MM_Confirm.wav", confirm(), -9)
    save("MM_Back.wav", back(), -12)
    save("MM_Whoosh.wav", whoosh(), -16)
