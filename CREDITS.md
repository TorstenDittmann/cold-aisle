# Credits and licences

Cold Aisle's code, shaders and level are original to this repository.

## Voice

The narrator in the cutscenes is synthetic: [Kokoro-82M](https://huggingface.co/hexgrad/Kokoro-82M) by hexgrad,
Apache 2.0, voice `af_heart`, run locally through [kokoro-onnx](https://github.com/thewh1teagle/kokoro-onnx) (MIT)
by `tools/build_voice.py`, then made mechanical (ring modulation, a metal comb, lower pitch,
fewer bits) and levelled with numpy and ffmpeg.

## Score

The music and stings are synthesised by `tools/gen_score.py` (numpy and ffmpeg): sine clusters, filtered noise, nothing sampled.

## Sound

Every sound of the building is a recording: the fans and plant, footsteps, doors, switches,
metal, the alarm. All of them come from [BigSoundBank](https://bigsoundbank.com) by
**Joseph Sardin**, who releases his recordings under
[CC0 1.0](https://creativecommons.org/publicdomain/zero/1.0/)
([licence page](https://bigsoundbank.com/licenses.html)). No attribution is required, and
it is given here gladly.

`tools/build_audio.py` fetches the lossless originals (FLAC or WAV, 44.1 or 48 kHz), cuts
and loops them and writes 48 kHz Ogg Vorbis. It also measures every result: no file has a
clipped sample, every loop's end meets its start, every single sound starts and ends in
silence. What was done to each recording is in that script; in short, loops are
cross-faded, the `far*` sounds are low-passed and given a room, `stall` and `powerdown`
are fan recordings slowed to a stop, `beep` and `deny` are slowed to a lower pitch.

| Files in `audio/` | Recording | No. |
| --- | --- | --- |
| `click_m` | [Electronic switch](https://bigsoundbank.com/electronic-switch-s0025.html) | 25 |
| `switch` | [Electric switch](https://bigsoundbank.com/electric-switch-s0026.html) | 26 |
| `tick` | [Switch on a power strip](https://bigsoundbank.com/switch-on-a-power-strip-s0027.html) | 27 |
| `fan0`, `stall` | [Computer 1 ventilation](https://bigsoundbank.com/computer-1-ventilation-s0125.html) | 125 |
| `fan1` | [Computer 2 ventilation](https://bigsoundbank.com/computer-2-ventilation-s0126.html) | 126 |
| `step_p0`, `step_p1`, `step_p2` | [Steps slipper on tiling](https://bigsoundbank.com/steps-slipper-on-tiling-s0179.html) | 179 |
| `creak` | [Petit grincement metal 1](https://bigsoundbank.com/petit-grincement-metal-1-s0322.html) | 322 |
| `far5` | [Knock knock on a tiled wall](https://bigsoundbank.com/knock-knock-on-a-tiled-wall-s0401.html) | 401 |
| `step_s0`, `step_s1`, `step_s2`, `step_s3`, `step_s4` | [Step shoe on stone staircase](https://bigsoundbank.com/step-shoe-on-stone-staircase-s0606.html) | 606 |
| `beep` | [Beeps of digital code](https://bigsoundbank.com/beeps-of-digital-code-s0758.html) | 758 |
| `latch`, `hatch` | [Metal filing cabinet](https://bigsoundbank.com/metal-filing-cabinet-s0773.html) | 773 |
| `paper` | [Paper](https://bigsoundbank.com/paper-s0785.html) | 785 |
| `tile`, `swap` | [Metal drawers 2](https://bigsoundbank.com/metal-drawers-2-s0793.html) | 793 |
| `bed_room` | [Vmc engine](https://bigsoundbank.com/vmc-engine-s0957.html) | 957 |
| `bed_plenum` | [Air extractor](https://bigsoundbank.com/air-extractor-s1032.html) | 1032 |
| `breaker` | [Electric circuit breaker](https://bigsoundbank.com/electric-circuit-breaker-s1092.html) | 1092 |
| `cloth0`, `cloth1` | [Synthetic coat rubbed](https://bigsoundbank.com/synthetic-coat-rubbed-s1104.html) | 1104 |
| `far4` | [Hammer fall on concrete](https://bigsoundbank.com/hammer-fall-on-concrete-s1108.html) | 1108 |
| `bed_deep` | [Fridge](https://bigsoundbank.com/fridge-s1157.html) | 1157 |
| `hiss` | [Air leak](https://bigsoundbank.com/air-leak-s1486.html) | 1486 |
| `deny` | [Buzzer 2](https://bigsoundbank.com/buzzer-2-s1584.html) | 1584 |
| `heart` | [Heartbeat 3](https://bigsoundbank.com/detail-0770-heartbeat-3.html) | 770 |
| `breath` | [Breathless man](https://bigsoundbank.com/detail-1103-breathless-man.html) | 1103 |
| `door_close` | [Apartment door closing 1](https://bigsoundbank.com/apartment-door-closing-1-s1704.html) | 1704 |
| `far0` | [Falling sheet steel bar 1](https://bigsoundbank.com/falling-sheet-steel-bar-1-s1771.html) | 1771 |
| `far1` | [Falling sheet steel bar 4](https://bigsoundbank.com/falling-sheet-steel-bar-4-s1774.html) | 1774 |
| `far2` | [Fall 2 sheet steel bars 1](https://bigsoundbank.com/fall-2-sheet-steel-bars-1-s1776.html) | 1776 |
| `thump` | [Jumping on concrete 1](https://bigsoundbank.com/jumping-on-concrete-1-s1835.html) | 1835 |
| `buzz` | [Neon or transformer 2](https://bigsoundbank.com/neon-or-transformer-2-s2119.html) | 2119 |
| `relay` | [Thermostat 1](https://bigsoundbank.com/thermostat-1-s2191.html) | 2191 |
| `far3` | [Grinding metal barrier closure 1](https://bigsoundbank.com/grinding-metal-barrier-closure-1-s2358.html) | 2358 |
| `hum_wrong` | [Electric transformer 4](https://bigsoundbank.com/electric-transformer-4-s2437.html) | 2437 |
| `static` | [Radio interference 1](https://bigsoundbank.com/radio-interference-1-s2510.html) | 2510 |
| `powerdown` | [Industrial switch 1](https://bigsoundbank.com/industrial-switch-1-s3061.html) | 3061 |
| `breaker` | [Industrial switch 2](https://bigsoundbank.com/industrial-switch-2-s3062.html) | 3062 |
| `alarm` | [Evacuation alarm 3](https://bigsoundbank.com/evacuation-alarm-3-s3413.html) | 3413 |
| `door` | [Electric strike 2](https://bigsoundbank.com/electric-strike-2-s3443.html) | 3443 |
| `bed_plant` | [Refrigeration unit](https://bigsoundbank.com/refrigeration-unit-s3597.html) | 3597 |
| `bed_hall_a`, `bed_hall_b`, `powerdown` | [Ventilation 5](https://bigsoundbank.com/ventilation-5-s3598.html) | 3598 |

Four sounds are meant to be electronic and are synthesised by `tools/gen_audio.py`: the
handheld's `tone` and `chime`, and the two pieces of score, `swell` and `chord`.

## Models

The props in `models/` (your own arms and gloves, extinguishers, the desk chair, the pallet truck, pumps, crates, carts,
lockers, the vending machine and the rest) were generated for this game with
[Meshy](https://www.meshy.ai) from the prompts in `tools/models.txt`, then reduced for the web
build. How they were made is in `tools/build_models.md`.

## Font

IBM Plex Mono, © IBM Corp., SIL Open Font License 1.1.

## Engine

Godot Engine, MIT licence.
