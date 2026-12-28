# Cold Aisle on Mantis

An experiment: the whole Godot game, ported to [Mantis](https://github.com/TorstenDittmann/mantis),
a headless-first, deterministic C# engine. It is the same night: five acts, the door log that
knows where you will go, the handheld, the consoles, the figure in Zone B and all three endings.

![Zone A, the gas countdown](docs/gas.jpg)

![Under the floor, the torch in your left hand](docs/plenum-torch.jpg)

Every rule runs in `OnCommand` at 60 ticks a second from seeded state, so a night can be
replayed exactly, stopped at any tick and inspected as JSON, and checked without a screen.

## Run it

You need .NET 11 and a checkout of Mantis at `v0.4.0` or later. For an AOT web export, install the `wasm-tools` workload (`dotnet workload install wasm-tools`); without it the export falls back to the interpreter. Point `MANTIS_ROOT` at it:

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
fits and tints, and `tools/font_atlas.py` bakes IBM Plex Mono into `Assets/ui/font.png` for the
signs in the world. The Ogg recordings in `Assets/audio` and the IBM Plex Mono faces in
`Assets/fonts` (for the HUD) are the Godot project's own files, unchanged.

## The shaders

Seven of Godot's shaders are ported as Mantis shader functions in [`tools/shaders/`](tools/shaders):

- `front.glsl`, from `rack_front.gdshader`: every rack front is one quad, and every light on it is
  drawn here. That covers servers, blanking and patch panels, the perforated door and the tags. It
  also covers the fault lights that multiply and redden as the night goes wrong, the racks that go
  dark, and Zone B's teal bar with its pulse.
- `monitor.glsl`, from `cctv.gdshader`: each screen on the camera wall turns its camera's view
  grey-green, with scan lines, noise and full static when the signal goes.
- `haze.glsl`, from `haze_cone.gdshader`: a slab of lit air under every working strip light.
- `mist.glsl`, from `mist.gdshader`: the slices of mist standing in the aisle ahead of you. They
  are faint where a strip is lit, thicken with dread, and glow in the torch beam.
- `steam.glsl`, from `steam.gdshader`: cold air climbing from leaking tiles and the chiller pipes.
- `figurehaze.glsl`, from `figure_haze.gdshader`: the air bending in front of the figure, which
  redraws the scene behind it a little out of place.

The haze, mist and steam are unlit and added to the scene, as Godot's `blend_add` is, and soften
where they meet anything solid (`Batch.SoftDistance`), as Godot's depth reads do.
- `post.glsl`, from `post.gdshader`: the lens. It applies the colour grade towards steel blue and
  emergency red, dithered on 360 rows of big pixels, plus fringing, a vignette and grain that
  deepen with the night, the eyelid, and the lost signal when you are caught.

They are compiled into `Assets/Prepared/` and listed in the hand-written `Assets/manifest.json`.
After changing one, run this with `glslangValidator` and `naga` (`cargo install naga-cli --version 31.0.1 --locked`) on `PATH`:

```sh
tools/shaders/prepare.sh
```

## Publishing the web build and keeping it fast

`tools/web/stage.sh EXPORT_DIR OUT_DIR` readies an export for hosting. It moves every file but
`index.html` into a folder named by its content hash, so a cache never pairs an old `main.js`
with a new runtime, and inlines `tools/web/scale.js`. Since the lens shows 360 rows of big pixels,
that script caps the world's render scale at about 540 rows and lets Mantis's dynamic resolution
go lower when frames run long; the HUD still draws at full size. A link with its own `scale` or
`tick` is left alone.

`dotnet run -c Release --project tools/Playtest -- --profile` steps the route and times every
tick and a draw every 20 ticks. The static building is merged into 28 m pieces (`Art.Chunk`) to
keep draw calls down, and the 2,000 rack fronts are one instanced draw whose instances are only
rebuilt when a hall loses power.

## The title, the pause screen and what is kept

Played in a browser from the page itself, the night opens on Godot's title over the drift down
Zone A, with the brightness check before the first night. O pauses: only you stop, the building
goes on, and the settings are `settings.gd`'s: brightness, look speed, invert, field of view, pixel
size, caption size, and the volume of the whole and of the music, voice, effects and building.
They are kept in the browser's local profile, with the endings you have seen and `story.gd`'s
checkpoint at the start of each act, so the title offers to continue and, after an ending, to
begin at any act. Replays, `--verify` and the playtests have no profile: they start the night at
once with Godot's defaults, as Godot's test mode does.

## Beyond the Godot version

Mantis features the original didn't have, used because they suit the place:

- **Volumetric fog** (`Air.cs`). The halls' fog is marched through the room instead of laid over
  surfaces, with atmos.gd's density and colour, so every strip, red lamp and the torch stand in a
  halo of their own light, and cold mist pools on the floor of the aisle you are in. Under the
  emergency lamps the teal drains out and the air goes red. The camera wall, which the engine draws
  without volumetrics, keeps the flat haze.
- **Ambient occlusion** darkens the stray light where racks meet the floor and trays meet the ceiling.
- **Torch shadows**: the beam casts shadows from the racks and doors it lights.
- **Room acoustics** (`Acoustics.cs`). Every room is an acoustic box and every door a portal that
  opens with its leaf: the halls ring long, the small rooms are dry, the plenum is tight, and a
  noise behind a shut door comes through muffled, then from the doorway once it opens. Your own
  footsteps and hands ring in the room you stand in.

- **Sparks** (`Effects.cs`). A tube that gives out, or every tube the watcher kills as it blinks
  away, spits a shower of sparks from `EffectLibrary.Sparks` that bounce off the floor.
- **Dust** hangs in the air around you (`EffectLibrary.Motes`) and glints in the torch beam.
- **Rooms with air of their own**: box fog volumes fill the plenum with old dust, the UPS room with
  a warm haze and the chiller plant with damp, up to their walls. The fog marches at half resolution.
- **Camera shake** (`CameraShake`): a sting, being caught and a breaker thrown close by are felt.
  "camera shake" in the settings turns it down or off, and it only changes the picture.
- **Smooth view**: the eye blends between ticks, so the view moves smoothly on fast displays.

Screen-space reflections were tried on the floor tiles and left out: in the browser they more than
doubled the frame cost for a sheen the fog all but hides.

## Where it still differs from Godot

Everything the game decides is ported: the story, the figure, the air (`atmos.gd`), the things
that should not be there (`uncanny.gd`) and the hands (`hands.gd`), with the same timings. Every
lamp, strip and red light is its own light. The air has Godot's fog, which thickens with dread and differs by room, with the same ambient and fill light, now drawn as volumetric fog (see above). Bright light blooms, and the
lens is Godot's. The camera wall shows six live views. The beds, the hum, the breath and the score
are loops that fade and bend as in `sound.gd`. What is left:

- Mantis's tone curve is not Godot's ACES, so mid-tones sit a little differently before the grade.
- The touch controls (`touch.gd`) are not ported. Godot's fullscreen button is left to the Mantis
  player, which has its own.
- Pause is O (or START on a controller), since Mantis keeps Escape and P for the player. The
  arrows move through the settings, as a controller's d-pad does in Godot. Godot's mouse sliders
  and number keys for pixel size are not there.
- Mantis now draws through WebGPU, so the web build needs a browser with WebGPU: current Chrome
  and Edge, Safari 26, or Firefox where WebGPU is on.
- Up to 17 loops can want to play in the halls at once, and Mantis plays 16. The steam's hiss
  gives way first.
