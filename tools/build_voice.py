#!/usr/bin/env python3
"""Speaks the cutscene captions: one voice file for every "text" in story.gd's shots.

The lines are read straight out of scripts/story.gd (opening_shots, act_shots,
ending_shots), so a caption that is reworded simply goes quiet until this is run again.
Each line is written to audio/voice/<first ten hex of md5(text)>.ogg, which is the name
cine.gd looks for; nothing else maps a caption to its file.

The voice is Kokoro-82M (Apache 2.0, hexgrad/Kokoro-82M) run locally through kokoro-onnx,
so it needs no account or key. The model files are fetched once into tools/.voice_src/
(not committed). After synthesis every line is darkened, given a little of a cold, hard
room and levelled, then written as 48 kHz mono Ogg Vorbis.

    python3 -m venv /tmp/tts && /tmp/tts/bin/pip install kokoro-onnx soundfile
    /tmp/tts/bin/python3 tools/build_voice.py                 # every line
    /tmp/tts/bin/python3 tools/build_voice.py --voice bf_emma # another narrator
    /tmp/tts/bin/python3 tools/build_voice.py --list          # the lines and their files

Needs ffmpeg. Prints each file's length next to the length of its shot: cine.gd holds a
shot until its line has finished, so a long line makes its shot longer, never cut off.
"""
import argparse
import hashlib
import os
import re
import subprocess
import sys
import urllib.request

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
STORY = os.path.join(ROOT, "scripts", "story.gd")
OUT = os.path.join(ROOT, "audio", "voice")
SRC = os.path.join(ROOT, "tools", ".voice_src")
MODEL_URL = "https://github.com/thewh1teagle/kokoro-onnx/releases/download/model-files-v1.0/"
FILES = ("kokoro-v1.0.onnx", "voices-v1.0.bin")
SR = 48000

VOICE = "af_heart"   # the narrator: low, even, in no hurry
SPEED = 0.86         # a little slower than speech, the way someone reads a report at 3 am

# Spoken differently from how they are written. The caption on screen is untouched.
SAY = {
    "Badge 0417.": "Badge... oh four one seven.",
    "23:10.": "Twenty-three ten.",
    "01:20.": "Oh one twenty.",
    "02:10.": "Oh two ten.",
    "02:31.": "Oh two thirty-one.",
    "CH-2": "C H two",
    "DC-3": "D C three",
}

# darker and drier than the model's own sound, then a small hard room around it
CHAIN = ",".join([
    "highpass=f=90",
    "lowpass=f=7200",
    "equalizer=f=220:t=q:w=1.0:g=2.5",
    "equalizer=f=3200:t=q:w=1.4:g=-2.0",
    "acompressor=threshold=-22dB:ratio=3:attack=8:release=160:makeup=2",
    "aecho=0.85:0.35:37|71|113:0.22|0.14|0.08",
    "apad=pad_dur=0.25",
    "loudnorm=I=-17:TP=-2:LRA=7",
    f"aresample={SR}",
])


def lines():
    """(text, secs) for every shot in the three cutscene functions, in story order."""
    src = open(STORY, encoding="utf-8").read()
    start = src.index("func opening_shots")
    end = src.index("func _shot_first_reader")
    body = src[start:end]
    out = []
    for m in re.finditer(r'"secs":\s*([0-9.]+)\s*,\s*"text":\s*"((?:[^"\\]|\\.)*)"', body, re.S):
        out.append((m.group(2).replace('\\"', '"'), float(m.group(1))))
    return out


def key(text):
    return hashlib.md5(text.encode("utf-8")).hexdigest()[:10]


def spoken(text):
    for a, b in SAY.items():
        text = text.replace(a, b)
    return text


def fetch():
    os.makedirs(SRC, exist_ok=True)
    for f in FILES:
        path = os.path.join(SRC, f)
        if not os.path.exists(path):
            print("fetching", f)
            urllib.request.urlretrieve(MODEL_URL + f, path)
    return [os.path.join(SRC, f) for f in FILES]


def length(path):
    return float(subprocess.check_output(["ffprobe", "-v", "error", "-show_entries", "format=duration", "-of", "csv=p=0", path]))


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--voice", default=VOICE)
    ap.add_argument("--speed", type=float, default=SPEED)
    ap.add_argument("--list", action="store_true")
    ap.add_argument("--out", default=OUT)
    a = ap.parse_args()
    todo = lines()
    if a.list:
        for text, secs in todo:
            print(key(text), f"{secs:4.1f}s", text)
        return
    import numpy as np
    import soundfile as sf
    from kokoro_onnx import Kokoro
    tts = Kokoro(*fetch())
    os.makedirs(a.out, exist_ok=True)
    keep = set()
    print(f"{'file':14} {'shot':>5} {'line':>5}  text")
    for text, secs in todo:
        name = key(text) + ".ogg"
        keep.add(name)
        samples, rate = tts.create(spoken(text), voice=a.voice, speed=a.speed, lang="en-us")
        samples = np.asarray(samples, dtype=np.float32)
        # trim the model's leading and trailing air, keep a breath of it
        loud = np.flatnonzero(np.abs(samples) > 0.01)
        if loud.size:
            samples = samples[max(0, loud[0] - int(0.04 * rate)): loud[-1] + int(0.12 * rate)]
        tmp = os.path.join(a.out, ".tmp.wav")
        sf.write(tmp, samples, rate)
        path = os.path.join(a.out, name)
        subprocess.run(["ffmpeg", "-v", "error", "-y", "-i", tmp, "-af", CHAIN, "-ac", "1",
                        "-c:a", "libvorbis", "-q:a", "5", path], check=True)
        os.remove(tmp)
        n = length(path)
        flag = "  longer than its shot" if n + 0.4 > secs else ""
        print(f"{name:14} {secs:5.1f} {n:5.1f}  {text[:60]}{flag}")
    for f in os.listdir(a.out):
        if f.endswith(".ogg") and f not in keep:
            os.remove(os.path.join(a.out, f))
            imp = os.path.join(a.out, f + ".import")
            if os.path.exists(imp):
                os.remove(imp)
            print("removed", f, "(its caption is gone)")


if __name__ == "__main__":
    sys.exit(main())
