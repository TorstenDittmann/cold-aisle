#!/usr/bin/env python3
"""Synthesise the score: two held layers that the game fades up with the night, and three
short stings. Like the handheld's tones these are meant to be electronic; the building
itself is recordings (build_audio.py).

    python3 tools/gen_score.py        # writes audio/music_*.ogg and audio/sting_*.ogg

music_low    48 s loop. A low D that beats slowly against itself, a breath of filtered
             noise that swells and falls twice a loop, and a fifth that comes and goes.
music_high   32 s loop. A cluster of close high tones with a slow tremolo, and two narrow
             bands of noise like a bowed metal edge. Comes up when the thing is near.
sting_caught 1.8 s. A riser that ends dead, for the thump that follows it.
sting_reveal 3.5 s. A soft low knock and a glassy cluster that hangs and fades.
sting_hunt   2.6 s. A pitch dropping out from under you, and a scrape.
"""
import os, sys
import numpy as np

sys.path.insert(0, os.path.dirname(__file__))
from gen_audio import SR, noise_loop, band, tone_loop, save, filt, rng  # noqa: E402


def periodic(secs, cycles, phase=0.0):
    """0..1, `cycles` whole cycles per loop, so a loop's end meets its start."""
    t = np.arange(int(SR * secs)) / SR
    return 0.5 + 0.5 * np.sin(2 * np.pi * cycles * t / secs + phase)


def music_low():
    L = 48.0
    drone = tone_loop(L, [(36.71, 1.0), (36.96, 0.8), (73.42, 0.35), (73.9, 0.2), (110.0, 0.12)])
    fifth = tone_loop(L, [(55.0, 0.5), (55.2, 0.3)]) * periodic(L, 1, 1.0) ** 2
    breath = noise_loop(L, lambda f: band(f, 180, 520, 1.5)) * 0.9
    breath *= 0.25 + 0.75 * periodic(L, 2, -1.2) ** 3
    air = noise_loop(L, lambda f: band(f, 30, 90, 2.0)) * 0.6
    x = drone * (0.8 + 0.2 * periodic(L, 3)) + fifth + breath / (np.std(breath) + 1e-9) * 0.12 + air / (np.std(air) + 1e-9) * 0.25
    save("music_low", x, 0.6)


def music_high():
    L = 32.0
    cluster = tone_loop(L, [(932.3, 0.5), (987.8, 0.45), (1046.5, 0.3), (1108.7, 0.18)])
    cluster *= 0.6 + 0.4 * periodic(L, 40)          # tremolo, 1.25 Hz
    cluster *= 0.5 + 0.5 * periodic(L, 2, 2.0)
    edge = noise_loop(L, lambda f: band(f, 1560, 1640, 6) + 0.7 * band(f, 2280, 2360, 6))
    edge = edge / (np.std(edge) + 1e-9) * 0.25 * (0.3 + 0.7 * periodic(L, 3, 0.5) ** 2)
    low = tone_loop(L, [(73.42, 0.4), (77.78, 0.3)])  # a minor second at the bottom
    save("music_high", cluster * 0.6 + edge + low, 0.5)


def sting_caught():
    secs = 1.8
    n = int(SR * secs)
    t = np.arange(n) / SR
    k = np.clip(t / 1.7, 0, 1)
    rise = np.zeros(n)
    for i, base in enumerate([310.0, 329.6, 349.2, 466.2, 622.3]):
        f = base * (1 + 0.6 * k ** 2)
        rise += np.sin(2 * np.pi * np.cumsum(f) / SR + i) * (0.6 if i < 3 else 0.35)
    rise *= np.sin(2 * np.pi * 37 * t) * 0.5 + 0.5          # ring it, so it is not a chord
    noise = filt(rng.normal(size=n), 600, 7000)
    noise = noise / np.std(noise)
    x = (rise * 0.6 + noise * 0.35) * k ** 3
    x[t > 1.72] *= np.exp(-(t[t > 1.72] - 1.72) / 0.012)   # cut dead
    save("sting_caught", x, 0.8)


def sting_reveal():
    secs = 3.5
    n = int(SR * secs)
    t = np.arange(n) / SR
    knock = np.sin(2 * np.pi * (48 + 30 * np.exp(-t / 0.05)) * t) * np.exp(-t / 0.35)
    glass = sum(a * np.sin(2 * np.pi * hz * t + i) for i, (hz, a) in enumerate([(1396.9, .5), (1480.0, .45), (2093.0, .2), (2217.5, .15)]))
    glass *= np.minimum(t / 0.4, 1.0) * np.exp(-t / 1.3)
    x = knock * 0.9 + glass * 0.35
    x *= np.minimum((secs - t) / 0.3, 1.0)
    save("sting_reveal", x, 0.6)


def sting_hunt():
    secs = 2.6
    n = int(SR * secs)
    t = np.arange(n) / SR
    f = 98.0 * np.exp(-t / 1.1) + 31.0
    drop = np.sin(2 * np.pi * np.cumsum(f) / SR) * np.minimum(t / 0.03, 1.0) * np.exp(-t / 1.4)
    scrape = filt(rng.normal(size=n), 2200, 4200)
    scrape = scrape / np.std(scrape) * (0.5 + 0.5 * np.sin(2 * np.pi * 23 * t)) * np.minimum(t / 0.5, 1.0) * np.exp(-t / 0.7)
    x = drop + scrape * 0.18
    x *= np.minimum((secs - t) / 0.2, 1.0)
    save("sting_hunt", x, 0.75)


def main():
    music_low()
    music_high()
    sting_caught()
    sting_reveal()
    sting_hunt()
    print("wrote music_low, music_high, sting_caught, sting_reveal, sting_hunt")


if __name__ == "__main__":
    main()
