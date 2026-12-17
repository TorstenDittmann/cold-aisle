# Cold Aisle on Mantis

An experiment: the whole Godot game, ported to [Mantis](https://github.com/TorstenDittmann/mantis),
a headless-first, deterministic C# engine. It is the same night: five acts, the door log that
knows where you will go, the handheld, the consoles, the figure in Zone B and all three endings.

![Zone A, the gas countdown](docs/gas.jpg)

Every rule runs in `OnCommand` at 60 ticks a second from seeded state, so a night can be
replayed exactly, stopped at any tick and inspected as JSON, and checked without a screen.

## Run it

You need .NET 10 and a checkout of Mantis. Point `MANTIS_ROOT` at it:

```sh
export MANTIS_ROOT=~/src/mantis
M="dotnet run --project $MANTIS_ROOT/src/Mantis.Cli --"

$M play --project .                                 # play it on the desktop
$M run --project . --verify --expect-complete       # replay the recorded night to its end, headless
$M run --project . --until 6400 --json              # the state at any tick
$M export web --project . --out ../web              # a static web build
```

`--seed 1` to `--seed 5` (or `?seed=N` on the web build) starts the night at that act.

## Controls

| | |
| --- | --- |
| WASD, mouse | walk, look |
| Shift | jog |
| Ctrl or C | crouch |
| F | torch |
| E or click | use what the dot is on, badge a reader |
| Q | raise or put away the handheld |
| R or Tab | next handheld page |
| W / S, E | pick a line at a console and run it |
| Space | skip a cutscene |

## The test player

`tools/Playtest` plays the night to an ending the way a person would, ported from
`scripts/bot.gd`: it holds the walk key, turns the view, badges readers, presses E and picks
console lines. Nothing is teleported, so a wall in the wrong place or a prompt out of reach
stops it.

```sh
dotnet run --project tools/Playtest -- all            # comply, defy and stay
dotnet run --project tools/Playtest -- comply --write # record the shipped route again
```

The comply run is the recorded route in `Assets/route.txt.gz` (about 10 minutes of play),
which is what `mantis run` and the web build's replay play back. Record it again after any
change to the rules, or the replay will drift.

## How it maps

| Godot | Here |
| --- | --- |
| `build.gd` | `Building.cs`, `Kit.cs`: the same plan, built once in code |
| `player.gd`, `door.gd` | `Game.cs`: a 0.28 m capsule in plan, sliding round corners |
| `story.gd` (await) | `Story.cs`: coroutines (`Co.cs`) that wait on game time, not wall time |
| `figure.gd` | `Figure.cs`, drawn as a black silhouette |
| `sound.gd`, `atmos.gd` | `Sounds.cs`: beds, score, pulse, breath, far noises, voice lines |
| `handheld.gd`, `terminal.gd`, `cctv.gd`, `cine.gd` | `Ui.cs`, `Hud.cs`, `Glass.cs` |
| `bot.gd` | `Route.cs`, `tools/Playtest` |

Assets come from the Godot project: `tools/convert_models.py` bakes the GLB models with their
fits and tints, `tools/convert_audio.sh` turns the Ogg files into 24 kHz IMA ADPCM WAV, and
`tools/font_atlas.py` bakes IBM Plex Mono into `Assets/ui/font.png`.

## What is simpler than in Godot

- Surfaces are painted in code (`Textures.cs`) rather than shaded: no fog, haze, steam,
  reflections or the pixel lens.
- Mantis lights four local sources at a time: the torch, a fill light in the big rooms, and the
  nearest few fittings or strips. Far parts of the halls are lit only by rack LEDs.
- Sound is one-shot voices: beds and score are replayed as each pass ends, and nothing is
  pitched.
- The hands and the badge are not drawn; the handheld is a panel on the glass.
- The security cameras show the camera's view full screen instead of a monitor wall.
