#!/usr/bin/env python3
"""Builds the recorded sounds in audio/ from field recordings.

Every source is a lossless original from BigSoundBank (Joseph Sardin, CC0). They are
fetched by number into tools/.audio_src/ (not committed), cut, looped and levelled here,
and written as 48 kHz Ogg Vorbis. The few synthetic interface tones (tone, chime, chord,
swell) still come from gen_audio.py.

    python3 tools/build_audio.py            # build everything, print the quality table
    python3 tools/build_audio.py bed_room   # only the named sounds

Needs numpy and ffmpeg. The table at the end is measured on the encoded files: sample
rate, peak, clipped samples, noise floor, and for loops how well the end meets the start.
"""
import json
import os
import subprocess
import sys
import urllib.request

import numpy as np

SR = 48000
ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
SRC = os.path.join(ROOT, "tools", ".audio_src")
OUT = os.path.join(ROOT, "audio")
BASE = "https://bigsoundbank.com/UPLOAD/"


# ---------------------------------------------------------------- sources

def fetch(num):
    os.makedirs(SRC, exist_ok=True)
    for ext, url in (("flac", f"{BASE}flac/{num}.flac"), ("wav", f"{BASE}bwf-en/{num}.wav")):
        path = os.path.join(SRC, f"{num}.{ext}")
        if os.path.exists(path):
            return path
    for ext, url in (("flac", f"{BASE}flac/{num}.flac"), ("wav", f"{BASE}bwf-en/{num}.wav")):
        path = os.path.join(SRC, f"{num}.{ext}")
        try:
            data = urllib.request.urlopen(urllib.request.Request(url, headers={"User-Agent": "audio-build"}), timeout=120).read()
        except Exception:
            continue
        if data[:4] in (b"fLaC", b"RIFF"):
            with open(path, "wb") as f:
                f.write(data)
            return path
    raise SystemExit(f"could not fetch source {num}")


def decode(path, stereo=False):
    raw = subprocess.check_output(["ffmpeg", "-v", "error", "-i", path, "-f", "f32le", "-ac", "2" if stereo else "1", "-ar", str(SR), "-"])
    x = np.frombuffer(raw, dtype=np.float32).astype(np.float64)
    return x.reshape(-1, 2) if stereo else x


def src(num, stereo=False):
    return decode(fetch(num), stereo)


# ---------------------------------------------------------------- tools

def db(v):
    return 20.0 * np.log10(max(float(v), 1e-9))


def rms(x):
    return float(np.sqrt(np.mean(np.square(x))))


def band(x, lo=0.0, hi=None, soft=0.25):
    """Zero-phase filter in the frequency domain, with raised-cosine edges."""
    if x.ndim == 2:
        return np.stack([band(x[:, c], lo, hi, soft) for c in range(x.shape[1])], axis=1)
    n = len(x)
    f = np.fft.rfftfreq(n, 1.0 / SR)
    g = np.ones_like(f)
    if lo > 0:
        g *= np.clip((f - lo * (1 - soft)) / (lo * soft * 2), 0, 1)
    if hi:
        g *= np.clip((hi * (1 + soft) - f) / (hi * soft * 2), 0, 1)
    g = 0.5 - 0.5 * np.cos(np.pi * g)
    return np.fft.irfft(np.fft.rfft(x) * g, n)


def fade(x, a=0.003, b=0.03):
    x = x.copy()
    na, nb = int(a * SR), int(b * SR)
    ramp_a = np.linspace(0, 1, na) ** 2
    ramp_b = np.linspace(1, 0, nb) ** 2
    if x.ndim == 2:
        ramp_a, ramp_b = ramp_a[:, None], ramp_b[:, None]
    x[:na] *= ramp_a
    x[-nb:] *= ramp_b
    return x


def cut(x, start, length, fade_in=0.003, fade_out=0.04, pre=0.008):
    a = max(0, int((start - pre) * SR))
    return fade(x[a:a + int((length + pre) * SR)], fade_in, fade_out)


def clipped(x):
    hot = np.abs(x.reshape(len(x), -1)).max(axis=1) >= 0.999
    return int((hot[:-2] & hot[1:-1] & hot[2:]).sum())


def loop(x, secs, xfade=1.5, tonal=False):
    """A seamless loop `secs` long (or close): the tail is cross-faded into the head.
    For tonal sounds the length is nudged until the tail lines up with the head in phase."""
    mono = x if x.ndim == 1 else x.mean(axis=1)
    n = int(secs * SR)
    f = int(xfade * SR)
    if tonal:
        w = min(f, 8192)
        head = mono[:w] - mono[:w].mean()
        best, best_c = n, -2.0
        for cand in range(n - int(0.05 * SR), min(n + int(0.05 * SR), len(mono) - f)):
            tail = mono[cand:cand + w]
            c = float(np.dot(head, tail - tail.mean()) / (np.linalg.norm(head) * np.linalg.norm(tail - tail.mean()) + 1e-12))
            if c > best_c:
                best, best_c = cand, c
        n = best
    assert n + f <= len(mono), "source too short for this loop"
    head, tail = x[:f], x[n:n + f]
    hm, tm = mono[:f], mono[n:n + f]
    corr = float(np.dot(hm, tm) / (np.linalg.norm(hm) * np.linalg.norm(tm) + 1e-12))
    t = np.linspace(0, 1, f)
    a, b = t, 1 - t
    # keep the power level through the fade whatever the correlation between the two ends
    norm = 1.0 / np.sqrt(a * a + b * b + 2 * a * b * max(corr, 0.0))
    a, b = a * norm, b * norm
    if x.ndim == 2:
        a, b = a[:, None], b[:, None]
    y = x[:n].copy()
    y[:f] = head * a + tail * b
    return y


def steady(x, win=0.5):
    """Flatten slow level drift so a loop does not breathe once per pass."""
    mono = x if x.ndim == 1 else x.mean(axis=1)
    w = int(win * SR)
    k = np.ones(w) / w
    env = np.sqrt(np.convolve(mono * mono, k, mode="same") + 1e-12)
    env[:w] = env[w]
    env[-w:] = env[-w - 1]
    g = np.clip(np.median(env) / env, 0.7, 1.4)
    return x * (g if x.ndim == 1 else g[:, None])


def stretch(x, rate):
    """Play back at `rate` (a number or an array of one rate per output sample)."""
    if np.isscalar(rate):
        pos = np.arange(0, len(x) - 1, rate)
    else:
        pos = np.cumsum(rate)
        pos = pos[pos < len(x) - 1]
    i = pos.astype(int)
    frac = pos - i
    if x.ndim == 2:
        frac = frac[:, None]
    return x[i] * (1 - frac) + x[i + 1] * frac


def room(x, secs=2.2, wet=0.6, dark=1800.0, seed=3):
    """Put a sound a long way off in a big hard room: a decaying noise tail, low-passed."""
    rng = np.random.default_rng(seed)
    n = int(secs * SR)
    ir = rng.standard_normal(n) * np.exp(-np.arange(n) / (secs * SR / 6.9))
    ir[: int(0.012 * SR)] = 0
    ir = band(ir, 120.0, dark)
    ir /= np.sqrt(np.sum(ir * ir))
    tail = np.convolve(x, ir)
    y = np.zeros(len(tail))
    y[: len(x)] += x * (1 - wet)
    y += tail * wet
    return y


def mix(*parts):
    n = max(len(p) for p in parts)
    y = np.zeros(n)
    for p in parts:
        y[: len(p)] += p
    return y


def at(x, secs):
    return np.concatenate([np.zeros(int(secs * SR)), x])


# ---------------------------------------------------------------- recipes
# name: (function, level, source numbers). Level is ("rms", dB) for loops and ("peak", dB)
# for single sounds, chosen to sit where the sounds they replace sat in the mix.

def spin_down(x, secs, to=0.35, hold=0.25):
    n = int(secs * SR)
    t = np.linspace(0, 1, n)
    k = np.clip((t - hold) / (1 - hold), 0, 1)
    rate = 1.0 - (1.0 - to) * k ** 1.5
    y = stretch(x, rate)
    k = k[: len(y)]
    return fade(y * (1 - k) ** 1.2, 0.02, 0.2)


def far(num, start, length, seed):
    def make():
        dry = cut(src(num), start, length, 0.003, 0.08)
        return fade(room(band(dry, 60.0, 1400.0), 2.4, 0.7, 1500.0, seed), 0.002, 0.4)
    return make


def breaker():
    clack = cut(src("1092"), 4.04, 0.3)
    hall = fade(src("3062")[: int(2.0 * SR)], 0.002, 0.5)
    return mix(clack / np.abs(clack).max() * 0.9, at(hall / np.abs(hall).max() * 0.6, 0.004))


def powerdown():
    clunk = fade(src("3061")[: int(2.4 * SR)], 0.002, 0.6)
    fans = spin_down(steady(src("3598"))[int(8 * SR):], 4.6, 0.3, 0.12)
    return mix(clunk / np.abs(clunk).max() * 0.8, fans / np.abs(fans).max() * 0.8)


def plant():
    # the compressor's whine at 2 kHz is most of the recording: keep a quarter of it over
    # the body of the machine
    x = steady(src("3597", True))
    return band(x, 25.0, 1100.0) + 0.25 * x


def beep():
    x = src("0758")
    env = np.abs(x)
    i = int(np.argmax(env > env.max() * 0.2))
    w = int(0.004 * SR)
    j = i
    quiet = 0
    while j < len(x) - w and quiet < 3:
        quiet = quiet + 1 if np.abs(x[j:j + w]).max() < env.max() * 0.05 else 0
        j += w
    # the recording is a car alarm keypad at 3.9 kHz: slowed to a badge reader's 2.4 kHz
    return fade(stretch(x[max(0, i - 200):j], 0.62), 0.002, 0.012)


def door_close():
    x = src("1704")
    p = int(np.argmax(np.abs(x)))
    return fade(x[max(0, p - int(0.22 * SR)): p + int(0.75 * SR)], 0.05, 0.3)


RECIPES = {
    # rooms: each loops for as long as you stand in it
    "bed_hall_a": (lambda: loop(steady(src("3598", True))[int(4 * SR):], 32.0, 2.5), ("rms", -12.5), ["3598"]),
    "bed_hall_b": (lambda: loop(stretch(steady(src("3598", True))[int(38 * SR):], 0.84), 34.0, 2.5), ("rms", -13.5), ["3598"]),
    "bed_plant": (lambda: loop(plant()[int(4 * SR):], 36.0, 2.5), ("rms", -12.0), ["3597"]),
    "bed_plenum": (lambda: loop(band(steady(src("1032")), 25.0)[int(1 * SR):], 16.0, 2.0), ("rms", -20.0), ["1032"]),
    "bed_room": (lambda: loop(band(steady(src("0957")), 30.0, 700.0)[int(1 * SR):], 15.0, 4.5), ("rms", -16.0), ["0957"]),
    "bed_deep": (lambda: loop(band(steady(src("1157")), 22.0, 900.0)[int(2 * SR):], 28.0, 3.0), ("rms", -13.0), ["1157"]),
    # things in the halls that hum, buzz and blow
    "fan0": (lambda: loop(steady(src("0125")), 7.5, 1.2), ("rms", -19.5), ["0125"]),
    "fan1": (lambda: loop(steady(src("0126")), 7.5, 1.2), ("rms", -20.5), ["0126"]),
    "hum_wrong": (lambda: loop(src("2437"), 10.0, 1.0, True), ("rms", -16.0), ["2437"]),
    "buzz": (lambda: loop(src("2119"), 6.0, 0.8, True), ("rms", -17.0), ["2119"]),
    "hiss": (lambda: loop(steady(src("1486"))[int(1 * SR):], 9.0, 1.5), ("rms", -25.0), ["1486"]),
    "alarm": (lambda: loop(src("3413")[int(1 * SR):], 8.0, 0.25, True), ("peak", -2.0), ["3413"]),
    "static": (lambda: loop(src("2510"), 5.0, 0.6), ("rms", -23.0), ["2510"]),
    # feet
    "step_s0": (lambda: cut(src("0606"), 0.34, 0.30), ("peak", -2.0), ["0606"]),
    "step_s1": (lambda: cut(src("0606"), 2.27, 0.30), ("peak", -2.0), ["0606"]),
    "step_s2": (lambda: cut(src("0606"), 3.77, 0.28), ("peak", -2.0), ["0606"]),
    "step_s3": (lambda: cut(src("0606"), 8.27, 0.30), ("peak", -2.0), ["0606"]),
    "step_s4": (lambda: cut(src("0606"), 15.04, 0.30), ("peak", -2.0), ["0606"]),
    "step_p0": (lambda: band(cut(src("0179"), 1.50, 0.40), 0.0, 3500.0), ("peak", -6.0), ["0179"]),
    "step_p1": (lambda: band(cut(src("0179"), 7.22, 0.38), 0.0, 3500.0), ("peak", -6.0), ["0179"]),
    "step_p2": (lambda: band(cut(src("0179"), 14.89, 0.42), 0.0, 3500.0), ("peak", -6.0), ["0179"]),
    # hands
    "switch": (lambda: cut(src("0026"), 1.85, 0.22), ("peak", -3.0), ["0026"]),
    "click_m": (lambda: cut(src("0025"), 2.07, 0.30), ("peak", -5.0), ["0025"]),
    "tick": (lambda: cut(src("0027"), 2.26, 0.18), ("peak", -5.0), ["0027"]),
    "relay": (lambda: fade(np.concatenate([src("2191"), np.zeros(int(0.05 * SR))]), 0.0005, 0.03), ("peak", -6.0), ["2191"]),
    "latch": (lambda: cut(src("0773"), 16.61, 0.70), ("peak", -2.0), ["0773"]),
    "hatch": (lambda: cut(src("0773"), 0.41, 1.10, 0.003, 0.12), ("peak", -1.5), ["0773"]),
    "tile": (lambda: cut(src("0793"), 1.25, 0.80, 0.003, 0.1), ("peak", -4.5), ["0793"]),
    "swap": (lambda: cut(src("0793"), 13.41, 1.00, 0.003, 0.1), ("peak", -6.0), ["0793"]),
    "paper": (lambda: cut(band(src("0785"), 80.0), 20.88, 0.70, 0.01, 0.08), ("peak", -1.5), ["0785"]),
    "cloth0": (lambda: cut(src("1104"), 0.30, 0.65, 0.06, 0.12), ("peak", -3.0), ["1104"]),
    "cloth1": (lambda: cut(src("1104"), 3.00, 0.45, 0.06, 0.12), ("peak", -7.0), ["1104"]),
    # doors and the building
    "door": (lambda: fade(src("3443"), 0.002, 0.05), ("peak", -3.0), ["3443"]),
    "door_close": (door_close, ("peak", -7.5), ["1704"]),
    "creak": (lambda: cut(src("0322"), 0.95, 0.85, 0.01, 0.1), ("peak", -9.0), ["0322"]),
    "deny": (lambda: fade(stretch(src("1584"), 0.55), 0.002, 0.02), ("peak", -8.0), ["1584"]),
    "beep": (beep, ("peak", -8.0), ["0758"]),
    "breaker": (breaker, ("peak", -2.0), ["1092", "3062"]),
    "powerdown": (powerdown, ("peak", -2.0), ["3061", "3598"]),
    "stall": (lambda: spin_down(steady(src("0125")), 2.6, 0.45, 0.1), ("peak", -4.0), ["0125"]),
    "thump": (lambda: fade(room(band(cut(src("1835"), 0.98, 0.4), 30.0, 2500.0), 1.2, 0.35, 2200.0, 5), 0.002, 0.3), ("peak", -1.5), ["1835"]),
    "heart": (lambda: cut(band(src("0770"), 25.0, 500.0), 3.92, 0.56, 0.004, 0.12), ("peak", -4.0), ["0770"]),
    "breath": (lambda: loop(band(src("1103"), 90.0), 9.8, 1.4), ("rms", -24.0), ["1103"]),
    "far0": (far("1771", 0.04, 0.6, 11), ("peak", -5.0), ["1771"]),
    "far1": (far("1774", 0.10, 1.0, 12), ("peak", -5.0), ["1774"]),
    "far2": (far("1776", 0.06, 0.9, 13), ("peak", -6.0), ["1776"]),
    "far3": (far("2358", 1.39, 1.5, 14), ("peak", -11.0), ["2358"]),
    "far4": (far("1108", 0.15, 0.8, 15), ("peak", -5.0), ["1108"]),
    "far5": (far("0401", 7.46, 0.3, 16), ("peak", -14.0), ["0401"]),
}

LOOPS = {"bed_hall_a", "bed_hall_b", "bed_plant", "bed_plenum", "bed_room", "bed_deep", "fan0", "fan1", "hum_wrong", "buzz", "hiss", "alarm", "static", "breath"}


# ---------------------------------------------------------------- output and checks

def level(x, how, target):
    x = x - np.mean(x, axis=0)
    if how == "rms":
        x = x * (10 ** (target / 20) / rms(x))
        # the rare peak of a noise bed is rounded off above -4.4 dBFS, never past -1.5:
        # this leaves room for the encoder and touches well under 0.1% of samples
        knee, top = 0.6, 0.84
        over = np.abs(x) > knee
        x[over] = np.sign(x[over]) * (knee + (top - knee) * np.tanh((np.abs(x[over]) - knee) / (top - knee)))
    else:
        x = x * (10 ** (min(target, -1.5) / 20) / np.abs(x).max())
    return x


def save(name, x):
    path = os.path.join(OUT, name + ".ogg")
    ch = 1 if x.ndim == 1 else 2
    pcm = (np.clip(x, -1, 1) * 32767.0).astype("<i2").tobytes()
    subprocess.run(["ffmpeg", "-v", "error", "-y", "-f", "s16le", "-ar", str(SR), "-ac", str(ch), "-i", "-", "-c:a", "libvorbis", "-q:a", "6", path], input=pcm, check=True)
    return path


def seam(y):
    """How the end of a loop meets its start, against how the loop meets itself anywhere
    else: (sample jump / typical step, spectrum change across the seam / typical change)."""
    m = y if y.ndim == 1 else y.mean(axis=1)
    step = np.abs(np.diff(m))
    jump = abs(m[0] - m[-1]) / (np.percentile(step, 99) + 1e-12)
    w = int(0.1 * SR)

    def spec(seg):
        return np.log(np.abs(np.fft.rfft(seg * np.hanning(len(seg))))[: w // 8] + 1e-6)
    frames = [spec(m[i:i + w]) for i in range(0, len(m) - w, w)]
    typical = np.median([np.mean(np.abs(frames[i] - frames[i + 1])) for i in range(len(frames) - 1)])
    across = np.mean(np.abs(spec(m[-w:]) - spec(m[:w])))
    return jump, across / typical


def check(name, path):
    info = json.loads(subprocess.check_output(["ffprobe", "-v", "error", "-show_entries", "stream=sample_rate,channels", "-of", "json", path]))["streams"][0]
    y = decode(path, int(info["channels"]) == 2)
    m = y if y.ndim == 1 else y.mean(axis=1)
    w = int(0.02 * SR)
    n = len(m) // w
    env = np.sqrt((m[: n * w].reshape(n, w) ** 2).mean(axis=1) + 1e-12)
    row = {
        "name": name, "sr": int(info["sample_rate"]), "ch": int(info["channels"]), "secs": len(m) / SR,
        "peak": db(np.abs(y).max()), "rms": db(rms(m)), "clipped": clipped(y),
        "floor": db(np.percentile(env, 5)), "dc": abs(float(m.mean())),
    }
    if name in LOOPS:
        row["jump"], row["seam"] = seam(y)
    else:
        row["start"] = db(np.abs(m[:48]).max())   # a click if the file does not start from silence
        row["end"] = db(np.abs(m[-48:]).max())
    return row


def main():
    names = sys.argv[1:] or list(RECIPES)
    rows = []
    for name in names:
        make, (how, target), _ = RECIPES[name]
        rows.append(check(name, save(name, level(make(), how, target))))
    print(f"{'sound':11s} {'rate':>6s} ch {'secs':>6s} {'peak':>6s} {'rms':>6s} {'floor':>6s} clip  loop seam (1 = like any other moment) / edges")
    bad = 0
    for r in rows:
        if "seam" in r:
            tail = f"jump {r['jump']:.2f}  spectrum {r['seam']:.2f}"
            ok = r["jump"] < 1.5 and r["seam"] < 1.6
        else:
            tail = f"starts {r['start']:.0f} dB  ends {r['end']:.0f} dB"
            ok = r["start"] < -30 and r["end"] < -40
        ok = ok and r["clipped"] == 0 and r["sr"] == SR and r["peak"] < -0.5 and r["dc"] < 0.002
        bad += not ok
        print(f"{r['name']:11s} {r['sr']:6d} {r['ch']}  {r['secs']:6.2f} {r['peak']:6.1f} {r['rms']:6.1f} {r['floor']:6.1f} {r['clipped']:4d}  {tail}{'' if ok else '   <-- CHECK'}")
    print(f"{len(rows)} sounds, {bad} to check")
    return 1 if bad else 0


if __name__ == "__main__":
    sys.exit(main())
