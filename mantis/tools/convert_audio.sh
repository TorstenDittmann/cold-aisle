#!/bin/sh
# Re-encode the game's Ogg Vorbis sounds for Mantis: 24 kHz mono IMA ADPCM in a WAV file,
# which the game decodes itself (see Sounds.cs). Run from the repository root.
set -e
out=mantis/Assets/audio
mkdir -p "$out/voice"
for f in audio/*.ogg audio/voice/*.ogg; do
  rel=${f#audio/}
  ffmpeg -v error -y -i "$f" -ar 24000 -ac 1 -c:a adpcm_ima_wav "$out/${rel%.ogg}.wav"
done
du -sh "$out"
