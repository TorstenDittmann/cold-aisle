# Cold Aisle

A first-person horror game set in a data centre at night. You are the only technician on the night shift at Halden DC-3, and the door log starts recording what you do before you do it. About twenty minutes, five acts, three endings. Godot 4.7, Compatibility renderer, exported for the web.

## Play

Open the folder in Godot 4.7 and press Play, or from a terminal:

    godot --path .

Nothing about the controls is shown on the title. Each one is taught in play the first time it is useful, and the pause screen lists them all. For reference: click to capture the mouse, WASD to move, Shift to jog, Ctrl to crouch, F for the torch, E to use things and badge doors, Q for the handheld, Tab (or R) to turn its page, 1 to 5 to set the pixel size, F3 for frame stats, Esc to pause. Esc also opens the settings: brightness, look speed, invert look, field of view, pixel size, caption size, and separate volumes for music, voice, effects and the building. Space skips a cutscene. Before the first night a brightness check asks you to set the dark end of the picture.

A game controller works too: left stick to walk, right stick to look, A to use, B to crouch (and to back out of a console), X for the torch, Y for the handheld, LB or a stick click to jog, RB to turn the page, Start to pause. In a console the d-pad picks a command and A runs it. The hints and the pause screen follow whichever you touched last.

On a phone or tablet the first touch switches to touch controls and asks the browser for fullscreen and landscape: drag on the left to walk, drag on the right to look, and use the round buttons for everything else. An iPhone does not let a web page go fullscreen; add the page to the home screen to get rid of the browser bars there.

Progress is saved at the start of each act. Once you have seen an ending, the title shows which of the three you have had, and lets you begin the night at any act (1 to 5 on the keyboard, the d-pad on a controller).

## Web build

    godot --headless --export-release "Web" build/web/index.html

The build is single-threaded, so it needs no special server headers. Zip the contents of `build/web` to upload to itch.io.

## Layout

- `scripts/main.gd` is the frame: the low-resolution SubViewport and its lens, the HUD, input, loading, title, pause, the control hints, endings.
- `scripts/cine.gd` plays cutscenes: a list of camera moves with a caption each. The shots themselves are in `story.gd`.
- `scripts/touch.gd` is the touch screen: a floating stick, look by dragging, and buttons.
- `web/shell.html` is the page the web build loads in: the loading screen, and fullscreen on the first touch.
- `scripts/build.gd` assembles the whole building in code: corridor, five small rooms, one data hall in two zones, Cage 7, the chiller plant and the crawl space under the floor. The hall is fourteen aisles of eighty racks, about eighty by fifty-eight metres under a nine metre roof that is never lit, with a cross aisle through the middle and open floor along the far wall. Furniture and services are batched per bay by `_dress_bay` and `_dress_corridor`. Aisles are built in bays of twenty racks that are hidden when you cannot see them, and the strip lights are a small pool that follows the player, which is what keeps a building this size cheap to draw. Each room is drawn a second time upside down under a partly transparent floor, which is where the reflections come from.
- `scripts/story.gd` runs the night: tickets, the door log and its predictions, which doors the badge opens, the events, the cutscenes, the three endings, checkpoints.
- `scripts/bot.gd` is a test player that plays the night with simulated keys.
- `scripts/atmos.gd` is the air: one number, dread, that climbs through the night and drives the fog, which strip lights are out, the patches of dead racks, mist, cold air from the floor, swaying cable, rack doors that move unseen, the figure at the end of the aisle, and every sound that has a place in the hall. It changes nothing you can do.
- `scripts/silhouette.gd` is the body of the figure and of everything shaped like it: a jointed outline that walks, stops dead, turns its head and reaches. `settings.gd` is the settings panel and the brightness check, `pad.gd` the controller.
- `scripts/door.gd`, `player.gd`, `figure.gd`, `handheld.gd`, `terminal.gd`, `cctv.gd`, `sound.gd` are what their names say.
- `shaders/rack_front.gdshader` draws every rack LED procedurally. `floor.gdshader` is the tile floor, `surface.gdshader` the panelled walls and tiled ceilings, `rack_body.gdshader` the sides and louvred backs of the racks, `door_leaf.gdshader` the badge doors, `cabinet.gdshader` the steel cabinets (UPS, chillers, lockers, desk), `crate.gdshader` the boarded crates, `post.gdshader` the lens and its teal and red grade, `mist.gdshader`, `steam.gdshader` and `cable.gdshader` the air and what moves in it, `cage_mesh.gdshader` the wire of Cage 7, `figure_haze.gdshader` the bent air around the figure, `cctv.gdshader` the security monitors.
- `audio/voice/` is the narrator reading the cutscene captions, one file per caption named after the md5 of its text. `tools/build_voice.py` reads the captions out of `story.gd` and speaks them with Kokoro (runs locally, no account) and makes the voice mechanical; `--style human` or `--style facility` gives a person or a ceiling PA instead; run it again after rewording a caption, or a caption without a file simply plays silent. `cine.gd` holds a shot until its line has been said.
- `audio/` is built from CC0 field recordings by `tools/build_audio.py` (numpy and ffmpeg), which also prints a quality table; four electronic tones come from `tools/gen_audio.py`, and the score (two held layers that rise with the night and the figure, and three short stings) from `tools/gen_score.py`. Music, voice, effects and the building each play on their own bus, so each has its own volume. Sources are in `CREDITS.md`.

## Tests

Everything after `--` goes to the game:

    godot --path . -- --playtest=comply --speed=3   # a bot plays the whole night with real key presses and real walking
    godot --path . -- --autotest=comply             # the same night through the story's own calls, in about a minute
    godot --path . -- --walktest                    # walks through every door and the crawl space with real collision
    godot --path . -- --act=4 --at=18.4,0.02,3,3.14 --torch --out=still.png
    godot --path . -- --act=2 --at=0,0.02,30,0 --dread=0.5 --calm --watcher=0,12 --out=still.png   # hold the night at one point, no chance events
    godot --path . -- --act=2 --at=0,0,6,3.14 --dread=0.3 --uncanny=chair --wait=3.5 --out=still.png   # start one of the moments in scripts/uncanny.gd: chair, below, corridor, prints
    godot --path . -- --act=1 --at=0,0.02,3,3.14 --frames=10 --out=walk.png                         # a run of frames while walking, to look for shimmer
    godot --path . -- --act=4 --at=39.76,0.02,20,0 --torch --caught --wait=0.05 --frames=8 --every=0.2 --out=caught.png   # the figure has you: frames through the whole moment
    godot --path . -- --act=2 --at=0,0.02,22.5,0 --paused --out=pause.png   # the pause screen and settings; --calibrate shows the brightness check, --title --seen=comply,stay the title after two endings
    godot --path . -- --act=1 --at=5.6,0.02,-4.9,0 --swipe=security --wait=0.5 --frames=8 --every=0.06 --out=swipe.png   # standing still, a frame every 0.06 s through a badge swipe

The endings are `comply`, `defy` and `stay`. The same switches work in the web build as the page address, as in `index.html?playtest=defy&speed=3`; the result is printed to the console and left in `window.coldAisleTest`.

On a machine with no display, put `xvfb-run -a` in front and add `--rendering-driver opengl3`.

Fonts: IBM Plex Mono, SIL Open Font License (see `fonts/LICENSE-IBM-Plex.txt`).
