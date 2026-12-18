# Cold Aisle on Mantis

An experiment: the whole Godot game, ported to [Mantis](https://github.com/TorstenDittmann/mantis),
a headless-first, deterministic C# engine. It is the same night: five acts, the door log that
knows where you will go, the handheld, the consoles, the figure in Zone B and all three endings.

![Zone A, the gas countdown](docs/gas.jpg)

![Under the floor, the torch in your left hand](docs/plenum-torch.jpg)

Every rule runs in `OnCommand` at 60 ticks a second from seeded state, so a night can be
replayed exactly, stopped at any tick and inspected as JSON, and checked without a screen.

## Run it

You need .NET 10 and a checkout of Mantis at `v0.4.0-beta.3` or later. Point `MANTIS_ROOT` at it:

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
dotnet run --project tools/Playtest -- comply --air   # print what the air and the uncanny do, and when
```

The comply run is the recorded route in `Assets/route.txt.gz` (about 13 minutes of play),
which is what `mantis run` and the web build's replay play back. Record it again after any
change to the rules, or the replay will drift.

## How it maps

| Godot | Here |
| --- | --- |
| `build.gd` | `Building.cs`, `Kit.cs`: the same plan, built once in code |
| `player.gd`, `door.gd` | `Game.cs`: a 0.28 m capsule in plan, sliding round corners |
| `story.gd` (await) | `Story.cs`: coroutines (`Co.cs`) that wait on game time, not wall time |
| `figure.gd` | `Figure.cs`, drawn as a black silhouette |
| `sound.gd` | `Sounds.cs`: beds, score, pulse, breath, far noises, voice lines |
| `atmos.gd` | `Haunt.cs`, `HauntDraw.cs`: failing and sick tubes, cascades, dead racks, mist, cold air, cables, red lamps, rack doors, relays, fan hums, the pacer, echoes, the watcher |
| `uncanny.gd` | `Uncanny.cs`: the chair, the reflection, the corridor, the prints, the camera feed, the desk chair |
| `hands.gd` | `Hands.cs`, `HandsDraw.cs`: the sculpted hands, the badge card, the torch in the left fist, the handheld tablet |
| `handheld.gd`, `terminal.gd`, `cctv.gd`, `cine.gd` | `Ui.cs`, `Hud.cs`, `Glass.cs` |
| `bot.gd` | `Route.cs`, `tools/Playtest` |

Assets come from the Godot project: `tools/convert_models.py` bakes the GLB models with their
fits and tints, `tools/convert_audio.sh` turns the Ogg files into 24 kHz IMA ADPCM WAV, and
`tools/font_atlas.py` bakes IBM Plex Mono into `Assets/ui/font.png`.

## The rack fronts

Every rack front is one quad, and every light on it is drawn by
[`tools/front/front.glsl`](tools/front/front.glsl), a Mantis surface shader ported from
`shaders/rack_front.gdshader`: servers, blanking panels, patch panels, the perforated door, the tags,
the fault lights that multiply and redden as the night goes wrong, the racks that go dark and the
teal bar with its pulse in Zone B. It is compiled into `Assets/Prepared/` and listed in the
hand-written `Assets/manifest.json`. After changing it, run (with `glslangValidator` and
`spirv-cross` on `PATH`):

```sh
tools/front/prepare.sh
```

## Where it still differs from Godot

Everything the game decides is ported: the story, the figure, the air (`atmos.gd`), the things
that should not be there (`uncanny.gd`) and the hands (`hands.gd`), with the same timings. Every
lamp, strip and red light is its own light, the air has Godot's fog, the camera wall shows six live
views, and the beds, the hum, the breath and the score are loops that fade and bend as in
`sound.gd`. What is left:

- No colour grade. Godot's lens pulls the picture towards two ramps, steel blue and emergency
  red, dithered on the big pixels, with fringing. The engine's lens gives the big pixels and the
  vignette; film grain is drawn on the glass, and a dim teal fill at the eye in the halls and under
  the floor stands in for the grade. The lens draws three screen pixels a block, which is Godot's
  360 rows on a 1080p screen, whatever the window.
- No bloom, so lit strips and LEDs do not glow past their edges.
- The camera wall is tinted grey-green rather than turned to grey first, and its noise is drawn
  over the screens on the glass.
- The music layers start at the top of their loop rather than at a random point.
