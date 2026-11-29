#!/usr/bin/env python3
"""Synthesise the four sounds in Cold Aisle that are meant to be electronic: the handheld's
tones and the two pieces of score. Everything else is a recording: see build_audio.py.

    python3 tools/gen_audio.py        # writes audio/*.ogg (needs numpy and ffmpeg)
"""
import os, subprocess, tempfile, wave
import numpy as np

SR = 48000
OUT = os.path.join(os.path.dirname(__file__), "..", "audio")
rng = np.random.default_rng(7)


def noise_loop(secs, shape):
    """Periodic noise whose spectrum is shape(freq_hz)."""
    n = int(SR * secs)
    f = np.fft.rfftfreq(n, 1 / SR)
    spec = (rng.normal(size=f.size) + 1j * rng.normal(size=f.size)) * shape(np.maximum(f, 1.0))
    spec[0] = 0
    return np.fft.irfft(spec, n)


def band(f, lo, hi, slope=2.0):
    return 1.0 / (1.0 + (lo / f) ** (2 * slope)) / (1.0 + (f / hi) ** (2 * slope))


def tone_loop(secs, freqs_amps):
    """Sines snapped to whole cycles per loop, so they also repeat cleanly."""
    n = int(SR * secs)
    t = np.arange(n) / SR
    out = np.zeros(n)
    for hz, amp in freqs_amps:
        hz = round(hz * secs) / secs
        out += amp * np.sin(2 * np.pi * hz * t + rng.uniform(0, 6.28))
    return out


def norm(x, peak=0.7):
    return x / (np.max(np.abs(x)) + 1e-9) * peak


def env(n, attack, decay):
    t = np.arange(n) / SR
    return np.minimum(1.0, t / max(attack, 1e-4)) * np.exp(-t / decay)


def shot(secs, fn):
    n = int(SR * secs)
    t = np.arange(n) / SR
    return fn(t, n)


def filt(x, lo, hi):
    f = np.fft.rfftfreq(x.size, 1 / SR)
    return np.fft.irfft(np.fft.rfft(x) * band(np.maximum(f, 1.0), lo, hi), x.size)


def save(name, x, peak=0.7):
    x = norm(np.asarray(x, dtype=np.float64), peak)
    pcm = (x * 32767).astype("<i2")
    with tempfile.NamedTemporaryFile(suffix=".wav", delete=False) as tmp:
        path = tmp.name
    with wave.open(path, "wb") as w:
        w.setnchannels(1)
        w.setsampwidth(2)
        w.setframerate(SR)
        w.writeframes(pcm.tobytes())
    subprocess.run(["ffmpeg", "-y", "-loglevel", "error", "-i", path, "-c:a", "libvorbis", "-q:a", "6",
                    os.path.join(OUT, name + ".ogg")], check=True)
    os.unlink(path)


def main():
    os.makedirs(OUT, exist_ok=True)
    # the handheld's two notification tones
    save("tone", shot(0.9, lambda t, n: np.sin(2 * np.pi * 880 * t) * env(n, 0.004, 0.18)
                      + np.roll(np.sin(2 * np.pi * 659 * t) * env(n, 0.004, 0.3), int(SR * 0.16))), 0.45)
    save("chime", shot(2.2, lambda t, n: np.sin(2 * np.pi * 587 * t) * env(n, 0.005, 0.6)
                       + np.roll(np.sin(2 * np.pi * 440 * t) * env(n, 0.005, 0.8), int(SR * 0.5))), 0.35)
    # and the two pieces of score
    save("swell", shot(5.0, lambda t, n: (np.sin(2 * np.pi * 41 * t) + 0.5 * np.sin(2 * np.pi * 61.5 * t))
                       * np.sin(np.pi * t / 5.0) ** 2), 0.8)
    save("chord", shot(12.0, lambda t, n: sum(a * np.sin(2 * np.pi * hz * t + ph) for hz, a, ph in
                       [(55, 1, 0), (82.4, .7, 1), (110, .5, 2), (164.8, .35, 3), (196, .25, 4), (329.6, .12, 5)])
                       * np.minimum(t / 3.0, 1.0) * np.minimum((12.0 - t) / 4.0, 1.0)), 0.6)
    print("wrote tone, chime, swell, chord")


if __name__ == "__main__":
    main()
