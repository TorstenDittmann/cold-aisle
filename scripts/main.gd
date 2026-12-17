extends Node3D
## Cold Aisle. This file is the frame around the game: the low-resolution 3D view and its
## lens, the HUD, input, loading, the title and pause screens, and the per-frame
## bookkeeping of which room is on screen. The building is built by build.gd, the night is
## run by story.gd, cutscenes by cine.gd, touch controls by touch.gd.
##
## The 3D world is drawn into a small SubViewport and scaled up with hard pixels.
## Text (handheld, consoles, prompts) is drawn at full resolution on top.

const Kit := preload("res://scripts/build.gd")
const PIXEL_ROWS: Array[int] = [180, 240, 300, 360, 540]
const SETTINGS_PATH := "user://settings.cfg"
const AMBER := Color(1.0, 0.7, 0.28)
const INK := Color(0.93, 0.95, 0.97)
const QUIET := Color(0.6, 0.63, 0.69)

var view: SubViewport
var world: Node3D
var kit: RefCounted
var player: CharacterBody3D
var story: Node
var sound: Node
var cine: Node
var figure: Node3D
var double: Node3D          # the technician the cameras show in Act 3
var handheld: Control
var terminal: Control
var cctv: Control
var touch: Control
var hands: Node3D
var atmos: Node3D
var post_mat: ShaderMaterial
var env: Environment

var clock := 1320.0         # minutes since midnight of the day the shift began
var room := ""              # the room the player is in
var started := false
var loading := true
var paused := false
var hold := false           # a scripted moment is keeping the player still
var test_mode := false
var playtest := false       # a test that plays with simulated keys: cutscenes and hints stay on

var _rows_i := 3
var _rows_saved := false
var _show_all := false
var _lid := 0.0
var _fade_id := 0
var _view_room := ""
var _mono: Font
var _mono_light: Font
var _hud: CanvasLayer
var _reticle: ColorRect
var _cells: Array[ColorRect] = []   # the torch battery, five short bars in the corner
var _cells_box: Control
var _cells_t := 0.0                 # seconds left to keep it up after the torch was touched
var _cells_was := false
var _prompt: Label
var _toast: Label
var _toast_t := 0.0
var _notify: Label
var _notify_t := 0.0
var _banner: Label
var _card: Label
var _goal: Label
var _goal_t := 0.0
var _card_t := 0.0
var _fps: Label
var _hint: Label
var _hints: Array = []       # waiting: {id, keys, touch, until}
var _hint_seen := {}
var _hint_t := 0.0
var _title: Control
var _title_info: Label
var _pause: Label
var _pause_bg: ColorRect
var settings: Control
var pad: Node
var pad_paused := false
var _synth := false
var gamma := 1.0
var invert := false
var fov := 66.0
var captions := 1
var calibrated := false
var endings_seen := {}      # comply, defy, stay: kept with the settings, never cleared
var _title_act := 0         # 0 a new night, 1..5 start at that act (after an ending)
var _turn: Label
var _ending: Control
var _ending_text: RichTextLabel
var _ending_ready := false
var _walked := 0.0
var _turned := 0.0
var _last_pos := Vector3.ZERO
var _last_yaw := 0.0


func _ready() -> void:
	_mono = load("res://fonts/IBMPlexMono-Medium.ttf")
	_mono_light = load("res://fonts/IBMPlexMono-Regular.ttf")
	_setup_input()
	_build_view()
	_build_environment()
	sound = Node.new()
	sound.set_script(load("res://scripts/sound.gd"))
	add_child(sound)
	kit = Kit.new()
	kit.build(self, world)
	_build_player()
	_build_lens_and_hud()
	story = Node.new()
	story.set_script(load("res://scripts/story.gd"))
	story.setup(self)
	add_child(story)
	atmos = Node3D.new()
	atmos.set_script(load("res://scripts/atmos.gd"))
	world.add_child(atmos)
	atmos.setup(self)
	_load_settings()
	get_viewport().size_changed.connect(_fit_view)
	_fit_view()
	_set_lid(1.0)
	await _warm_up()
	if not _apply_test_args():
		_show_title()


func clock_text(t := -1.0) -> String:
	var m := int(clock if t < 0.0 else t)
	return "%02d:%02d" % [int(m / 60) % 24, m % 60]


# ---------------------------------------------------------------- every frame

func _process(delta: float) -> void:
	var in_scene: bool = cine.playing
	if touch.active:
		paused = started and touch.paused and not in_scene
	else:
		if not pad.active:
			pad_paused = false
		paused = started and not test_mode and not in_scene and (pad_paused if pad.active else Input.mouse_mode != Input.MOUSE_MODE_CAPTURED)
	player.frozen = paused or hold or hands.hold or in_scene or terminal.is_open or cctv.is_open or not started
	_pause.visible = paused and not touch.active and not _ending.visible
	_pause_bg.visible = _pause.visible
	if _pause.visible != settings.is_open():
		if _pause.visible:
			settings.open()
		else:
			settings.close()
	var win := get_viewport().get_visible_rect().size
	if _pause.visible:
		var controls := "LEFT STICK   walk\nRIGHT STICK  look\nLB           jog\nB            crouch\nA            use, badge a door\nX            torch\nY            handheld\nRB           turn its page" if pad.active else "W A S D  walk\nSHIFT    jog\nCTRL     crouch\nE        use, badge a door\nF        torch\nQ        handheld\nTAB      turn its page\nF3       frame stats"
		_pause.text = "HALDEN DC-3  ·  NIGHT SHIFT  ·  PAUSED\n\n%s\n\n\n%s" % ["press START to go back in" if pad.active else "click the hall to go back in", controls]
		_pause.position = Vector2(maxf(60.0, win.x * 0.5 - _pause.size.x - 60.0), (win.y - _pause.size.y) * 0.5)
	_turn.visible = touch.active and win.y > win.x
	_ending_text.size = Vector2(minf(900.0, win.x - 160.0), win.y - 120.0)
	_ending_text.position = Vector2(minf(120.0, win.x * 0.08), minf(110.0, win.y * 0.12))

	# which room is on screen, what can be seen from it, what it sounds like
	var now: String = kit.room_at(player.global_position)
	if now != "" and now != room:
		var before := room
		room = now
		if started:
			story.on_room(now, before)
	var eye: String = kit.room_at(cine.cam.global_position) if in_scene else room
	if eye != "":
		_view_room = eye
	if _view_room != "":
		sound.set_bed(kit.rooms[_view_room].bed)
	kit.show_rooms(_view_room, _show_all or (in_scene and cine.show_all) or loading)
	kit.light_strips(cine.cam.global_position if in_scene else player.camera.global_position, delta, cctv.is_open)

	# reticle and the words under it
	var target: Object = player.target
	var words := ""
	if target != null and not player.frozen and not hands.busy:
		var key := "" if touch.active else "E   "
		if target.has_meta("door"):
			words = key + "badge reader · " + String((target.get_meta("door") as Node).title)
		else:
			var what := String(story.prompt_for(String(target.get_meta("use_id"))))
			words = key + what if what != "" else ""
	_prompt.text = words
	_prompt.position = Vector2((win.x - _prompt.size.x) * 0.5, win.y * 0.5 + 26.0)
	var want := 10.0 if words != "" else 4.0
	_reticle.size = _reticle.size.lerp(Vector2(want, want), 1.0 - exp(-18.0 * delta))
	_reticle.position = win * 0.5 - _reticle.size * 0.5
	# nothing sits in the middle of the picture until there is something there to use
	_reticle.visible = started and not player.frozen
	_reticle.modulate.a = move_toward(_reticle.modulate.a, 1.0 if words != "" else 0.0, delta * 6.0)

	_toast_t -= delta
	_toast.modulate.a = clampf(_toast_t, 0.0, 1.0) if not in_scene else 0.0
	_notify_t -= delta
	_notify.modulate.a = clampf(_notify_t, 0.0, 1.0) * (0.6 + 0.4 * sin(Time.get_ticks_msec() * 0.01))
	_card_t -= delta
	_card.modulate.a = clampf(_card_t * 0.7, 0.0, 1.0) if not in_scene else 0.0
	# the task is on the handheld. On screen it shows for a few seconds when it changes, and
	# while the game is paused; the rest of the time the picture is left alone
	var task: String = story.objective()
	if task != _goal.text:
		_goal.text = task
		_goal_t = 7.0
	_goal_t -= delta
	var show_goal: bool = paused or (_goal_t > 0.0 and not in_scene and not terminal.is_open and not cctv.is_open)
	_goal.visible = started and not _ending.visible
	_goal.modulate.a = 0.0 if terminal.is_open or cctv.is_open else move_toward(_goal.modulate.a, 1.0 if show_goal else 0.0, delta * 1.5)
	_update_battery(delta)
	_update_hints(delta)
	if _fps.visible:
		_fps.text = "%d fps · %d x %d · %d draws · %s" % [
			Engine.get_frames_per_second(), view.size.x, view.size.y,
			int(RenderingServer.get_rendering_info(RenderingServer.RENDERING_INFO_TOTAL_DRAW_CALLS_IN_FRAME)), room]


## The torch battery: five short bars low in the corner, near where the lamp is held. Up
## while the lamp is on, and for a few seconds after it is switched; while it charges it
## sits there faintly. Amber when it is low; when it has run flat the last bar blinks.
func _update_battery(delta: float) -> void:
	var on: bool = player.torch.visible
	if on != _cells_was:
		_cells_was = on
		_cells_t = 3.0
	if player.battery_dead:
		_cells_t = maxf(_cells_t, 0.5)
	_cells_t -= delta
	var b: float = player.battery
	var low: bool = b < player.BATTERY_LOW
	var want := 0.0
	if on or _cells_t > 0.0:
		want = 0.75 if low or player.battery_dead else 0.5
	elif b < 0.999:
		want = 0.28
	var gone: bool = not started or cine.playing or terminal.is_open or cctv.is_open or _ending.visible or player.endless_battery
	_cells_box.modulate.a = 0.0 if gone else move_toward(_cells_box.modulate.a, want, delta * 2.0)
	var win := get_viewport().get_visible_rect().size
	var w := _cells_box.size.x
	_cells_box.position = Vector2(win.x - 228.0 - w * 0.5, win.y - 44.0) if touch.active else Vector2(win.x - 36.0 - w, win.y - 40.0)
	var lit := AMBER if low or player.battery_dead else INK
	var blink := 0.5 + 0.5 * sin(Time.get_ticks_msec() * 0.009)
	for i in _cells.size():
		var fill := clampf(b * _cells.size() - i, 0.0, 1.0)
		var c := lit
		c.a = lerpf(0.16, 1.0, fill)
		if i == 0 and (player.battery_dead or b < 0.08):
			c = AMBER
			c.a = 0.2 + 0.8 * blink
		_cells[i].color = c


func footstep(jogging: bool, crouching: bool) -> void:
	var perforated := false
	if room == "hall_a" or room == "hall_b":
		var hall := "a" if room == "hall_a" else "b"
		for a in Kit.AISLES:
			if absf(player.global_position.x - kit.aisle_x(hall, a)) < 0.66:
				perforated = true
	sound.step(perforated, jogging, crouching)
	atmos.on_step(perforated)


func show_all_rooms(on: bool) -> void:
	_show_all = on


# ---------------------------------------------------------------- teaching the controls

## Nothing about the controls is shown up front. Each one is taught in play, the first
## time it is useful, and the line stays until you have done the thing.
func hint(id: String, keys: String, touch_words: String, until: Callable, max_secs := 40.0) -> void:
	if _hint_seen.has(id) or (test_mode and not playtest):
		return
	_hint_seen[id] = true
	_hints.append({"id": id, "keys": keys, "touch": touch_words, "until": until, "secs": max_secs})


func _update_hints(delta: float) -> void:
	if started and not player.frozen:
		var p := player.global_position
		var moved := Vector2(p.x - _last_pos.x, p.z - _last_pos.z).length()
		if moved < 0.5:   # further than that in one frame was not walking
			_walked += moved
			_turned += absf(angle_difference(player.rotation.y, _last_yaw))
	_last_pos = player.global_position
	_last_yaw = player.rotation.y
	var show: bool = not _hints.is_empty() and started and not cine.playing and not terminal.is_open and not cctv.is_open and not paused
	if show:
		var h: Dictionary = _hints[0]
		_hint.text = h["touch"] if touch.active else (PAD_HINTS.get(h["id"], h["keys"]) if pad.active else h["keys"])
		_hint_t += delta
		if _hint_t > 1.5 and ((h["until"] as Callable).call() or _hint_t > float(h["secs"])):
			_hints.pop_front()
			_hint_t = 0.0
			show = false
	_hint.modulate.a = move_toward(_hint.modulate.a, 1.0 if show else 0.0, delta * 3.0)


func walked() -> float:
	return _walked


func turned() -> float:
	return _turned


# ---------------------------------------------------------------- input

const PAD_HINTS := {
	"crouch": "B   crouch.  Walk, do not jog.", "jog": "LB   jog", "torch": "X   torch",
	"look": "RIGHT STICK   look around", "walk": "LEFT STICK   walk",
	"use": "A   use what the dot is on.  Badge the reader beside the door.",
	"pda": "Y   raise the handheld", "page": "RB   next page   ·   Y   put it away",
	"pause": "START   pause and settings",
}


func _setup_input() -> void:
	var keys := {
		"move_forward": [KEY_W, KEY_UP], "move_back": [KEY_S, KEY_DOWN],
		"move_left": [KEY_A, KEY_LEFT], "move_right": [KEY_D, KEY_RIGHT],
		"jog": [KEY_SHIFT], "crouch": [KEY_CTRL, KEY_C], "torch": [KEY_F],
		"interact": [KEY_E], "handheld": [KEY_Q], "page": [KEY_TAB, KEY_R],
		"toggle_stats": [KEY_F3],
	}
	for action: String in keys:
		if not InputMap.has_action(action):
			InputMap.add_action(action)
		for code: int in keys[action]:
			var ev := InputEventKey.new()
			ev.physical_keycode = code as Key
			InputMap.action_add_event(action, ev)
	pad = Node.new()
	pad.set_script(load("res://scripts/pad.gd"))
	add_child(pad)
	pad.setup(self)


## A button on the pad. Most of them stand in for a key, so the rest of the game needs to
## know nothing about pads; START, the d-pad in a console and pausing are its own.
func _pad_button(b: int) -> void:
	if loading or settings.calibrating():
		return
	var context := "play"
	if _ending.visible:
		context = "ending"
	elif cine.playing:
		context = "cine"
	elif not started:
		context = "title"
	elif terminal.is_open:
		context = "terminal"
	elif cctv.is_open:
		context = "cctv"
	if context == "play" and (b == JOY_BUTTON_START or (paused and b == JOY_BUTTON_B)):
		pad_paused = not paused
		if pad_paused:
			settings.focus_first.call_deferred()
		return
	if paused:
		return
	if context == "title" and not endings_seen.is_empty() and b in [JOY_BUTTON_DPAD_UP, JOY_BUTTON_DPAD_DOWN, JOY_BUTTON_DPAD_LEFT, JOY_BUTTON_DPAD_RIGHT]:
		_title_act = wrapi(_title_act + (1 if b in [JOY_BUTTON_DPAD_DOWN, JOY_BUTTON_DPAD_RIGHT] else -1), 0, 6)
		sound.play("tick", -12.0, 1.4)
		return
	if context == "title" and b == JOY_BUTTON_A and _title_act > 0:
		begin(false, _title_act)
		return
	if context == "cine" and b == JOY_BUTTON_START:
		cine.skip()
		return
	if context == "terminal":
		match b:
			JOY_BUTTON_DPAD_UP:
				terminal.pad_move(-1)
				return
			JOY_BUTTON_DPAD_DOWN:
				terminal.pad_move(1)
				return
			JOY_BUTTON_A:
				terminal.pad_choose()
				return
	var code: int = pad.key_for(b, context)
	if code == KEY_NONE:
		return
	var ev := InputEventKey.new()
	ev.physical_keycode = code as Key
	ev.keycode = code as Key
	ev.pressed = true
	_synth = true
	_unhandled_input(ev)
	_synth = false


func _unhandled_input(event: InputEvent) -> void:
	if not _synth:
		pad.notice(event)
	var jb := event as InputEventJoypadButton
	if jb != null:
		if jb.pressed:
			_pad_button(jb.button_index)
		return
	if event is InputEventJoypadMotion:
		return
	var key := event as InputEventKey
	var pressed := key != null and key.pressed and not key.echo
	var tap: bool = event is InputEventScreenTouch and event.pressed
	var click: bool = (event is InputEventMouseButton and event.pressed) or tap
	var go: bool = click or (pressed and key.physical_keycode in [KEY_ENTER, KEY_SPACE])

	if loading:
		return
	if _ending.visible:
		if _ending_ready and go:
			get_tree().reload_current_scene()
		return
	if cine.playing:
		if go or (pressed and key.physical_keycode in [KEY_E, KEY_ESCAPE]):
			cine.skip()
		return
	if not started:
		if tap and story.has_save() > 0:
			touch.title_choice = true   # two buttons to choose from; touch.gd takes it from here
			_title_info.visible = false
		elif go:
			begin(false)
		elif pressed and key.physical_keycode == KEY_C and story.has_save() > 0:
			begin(true)
		elif pressed and not endings_seen.is_empty() and key.physical_keycode >= KEY_1 and key.physical_keycode <= KEY_5:
			begin(false, key.physical_keycode - KEY_1 + 1)
		return
	if pressed and terminal.is_open:
		terminal.key(key)
		return
	if pressed and cctv.is_open:
		if key.physical_keycode in [KEY_E, KEY_Q, KEY_ESCAPE]:
			cctv.close()
		return
	if pressed:
		var code := key.physical_keycode
		if event.is_action_pressed("toggle_stats"):
			_fps.visible = not _fps.visible
		elif code >= KEY_1 and code < KEY_1 + PIXEL_ROWS.size():
			# number keys pick the pixel size: 1 is the chunkiest
			_rows_i = code - KEY_1
			_rows_saved = true
			_fit_view()
			_save_settings()
		elif event.is_action_pressed("handheld"):
			toggle_handheld()
		elif event.is_action_pressed("page") and handheld.raised:
			handheld.next_page()
			sound.play("tick", -12.0, 1.5)
		elif code == KEY_ESCAPE:
			Input.mouse_mode = Input.MOUSE_MODE_VISIBLE
		elif paused and code == KEY_F:
			toggle_fullscreen()
		elif paused and code in [KEY_BRACKETLEFT, KEY_BRACKETRIGHT]:
			change_setting("sens", 1 if code == KEY_BRACKETRIGHT else -1)
		elif paused and code in [KEY_MINUS, KEY_EQUAL]:
			change_setting("vol", 1 if code == KEY_EQUAL else -1)
		elif not paused:
			player.handle_input(event)
		return
	if event is InputEventMouseButton and event.pressed and Input.mouse_mode != Input.MOUSE_MODE_CAPTURED:
		Input.mouse_mode = Input.MOUSE_MODE_CAPTURED
	elif not paused:
		player.handle_input(event)


func toggle_handheld() -> void:
	if not story.have_handheld or player.frozen:
		return
	handheld.toggle()
	sound.play("tick", -10.0, 1.2)


func change_setting(what: String, dir: int) -> void:
	match what:
		"sens":
			player.sens = clampf(player.sens + 0.1 * dir, 0.3, 3.0)
		"vol":
			sound.set_volume(sound.volume + 0.1 * dir)
		"rows":
			_rows_i = clampi(_rows_i + dir, 0, PIXEL_ROWS.size() - 1)
			_rows_saved = true
			_fit_view()
	_save_settings()
	settings.refresh()


## Fullscreen is the browser's to give, and only on a touch or a key. The page does it
## on the next lift of the finger or key (see web/shell.html).
func toggle_fullscreen() -> void:
	if OS.has_feature("web"):
		JavaScriptBridge.eval("window.coldAisleFs = 1", true)
	else:
		var full := DisplayServer.window_get_mode() == DisplayServer.WINDOW_MODE_FULLSCREEN
		DisplayServer.window_set_mode(DisplayServer.WINDOW_MODE_WINDOWED if full else DisplayServer.WINDOW_MODE_FULLSCREEN)


func can_fullscreen() -> bool:
	if not OS.has_feature("web"):
		return true
	return bool(JavaScriptBridge.eval("window.coldAisleCanFs ? window.coldAisleCanFs() : true", true))


func is_fullscreen() -> bool:
	if not OS.has_feature("web"):
		return DisplayServer.window_get_mode() == DisplayServer.WINDOW_MODE_FULLSCREEN
	return bool(JavaScriptBridge.eval("window.coldAisleIsFs ? window.coldAisleIsFs() : false", true))


func pixel_setting() -> int:
	return _rows_i + 1


## The first touch: no mouse to capture, and a small screen wants chunkier pixels.
func on_touch_mode() -> void:
	_fit_view()


func ending_ready() -> bool:
	return _ending.visible


func _load_settings() -> void:
	var cf := ConfigFile.new()
	if cf.load(SETTINGS_PATH) == OK:
		player.sens = float(cf.get_value("s", "sens", 1.0))
		sound.set_volume(float(cf.get_value("s", "volume", 0.8)))
		if cf.has_section_key("s", "rows4"):
			_rows_i = clampi(int(cf.get_value("s", "rows4", 3)), 0, PIXEL_ROWS.size() - 1)
			_rows_saved = true
		gamma = float(cf.get_value("s", "gamma", 1.0))
		invert = bool(cf.get_value("s", "invert", false))
		fov = float(cf.get_value("s", "fov", 66.0))
		captions = int(cf.get_value("s", "captions", 1))
		calibrated = bool(cf.get_value("s", "calibrated", false))
		for k: String in ["comply", "defy", "stay"]:
			if bool(cf.get_value("seen", k, false)):
				endings_seen[k] = true
		for b: String in sound.BUSES:
			sound.set_level(b, float(cf.get_value("bus", b, sound.levels[b])))
	_apply_options()


func _apply_options() -> void:
	post_mat.set_shader_parameter("gamma", gamma)
	player.invert = invert
	player._fov0 = fov
	cine.set_caption_scale([0.85, 1.0, 1.25, 1.5][clampi(captions, 0, 3)])
	_toast.add_theme_font_size_override("font_size", int(round(15 * [0.85, 1.0, 1.25, 1.5][clampi(captions, 0, 3)])))


func _save_settings() -> void:
	var cf := ConfigFile.new()
	cf.set_value("s", "sens", player.sens)
	cf.set_value("s", "volume", sound.volume)
	if _rows_saved:
		cf.set_value("s", "rows4", _rows_i)
	cf.set_value("s", "gamma", gamma)
	cf.set_value("s", "invert", invert)
	cf.set_value("s", "fov", fov)
	cf.set_value("s", "captions", captions)
	cf.set_value("s", "calibrated", calibrated)
	for k: String in endings_seen:
		cf.set_value("seen", k, true)
	for b: String in sound.BUSES:
		cf.set_value("bus", b, sound.levels[b])
	cf.save(SETTINGS_PATH)


## The settings screen's values, by name.
func get_option(id: String) -> float:
	match id:
		"gamma": return gamma
		"sens": return player.sens
		"invert": return 1.0 if invert else 0.0
		"fov": return fov
		"rows": return float(_rows_i + 1)
		"captions": return float(captions)
		"volume": return sound.volume
		"calibrated": return 1.0 if calibrated else 0.0
	return float(sound.levels.get(id, 1.0))


func set_option(id: String, v: float) -> void:
	match id:
		"gamma": gamma = v
		"sens": player.sens = v
		"invert": invert = v > 0.5
		"fov": fov = v
		"rows":
			_rows_i = clampi(int(v) - 1, 0, PIXEL_ROWS.size() - 1)
			_rows_saved = true
			_fit_view()
		"captions": captions = int(v)
		"volume": sound.set_volume(v)
		"calibrated": calibrated = v > 0.5
		_:
			sound.set_level(id, v)
	_apply_options()
	_save_settings()


# ---------------------------------------------------------------- loading and the title

func _report(progress: float, text: String) -> void:
	if OS.has_feature("web"):
		JavaScriptBridge.eval("window.coldAisleProgress && window.coldAisleProgress(%f, '%s')" % [progress, text], true)


## Look at every room once behind a closed eyelid, torch on, so that every shader is
## compiled before play starts and not the first time you open a door.
func _warm_up() -> void:
	loading = true
	figure.visible = true
	double.visible = true
	player.torch.visible = true
	var ids: Array = kit.rooms.keys()
	for i in ids.size():
		var r: Rect2 = kit.rooms[ids[i]].rect
		var y := Kit.PLENUM_Y + 0.9 if ids[i] == "plenum" else 1.6
		var mid := Vector3(r.get_center().x, y, r.get_center().y)
		_report(float(i) / ids.size(), "WAKING THE BUILDING  %d / %d" % [i + 1, ids.size()])
		for dir: Vector3 in [Vector3(1, -0.2, 0.3), Vector3(-1, -0.2, -0.3), Vector3(0.2, -0.3, 1), Vector3(-0.2, 0.1, -1)]:
			player.global_position = mid - Vector3(0, 1.6, 0) if ids[i] != "plenum" else mid - Vector3(0, 0.9, 0)
			player.camera.look_at(player.camera.global_position + dir)
			await get_tree().process_frame
	await get_tree().process_frame
	figure.visible = false
	double.visible = false
	player.torch.visible = false
	player.camera.rotation = Vector3.ZERO
	player.place(Vector3(0.0, 0.02, 0.4), PI)
	_report(1.0, "READY")
	loading = false


func _show_title() -> void:
	# the title sits over a slow drift down Zone A
	_title_text()
	_title.visible = true
	if OS.has_feature("web"):
		JavaScriptBridge.eval("window.coldAisleReady && window.coldAisleReady()", true)
	fade(0.0, 1.4)
	var z := 0.4
	while not started and _title.visible:
		z += get_process_delta_time() * 0.22
		if z > 9.0:
			z = 0.4
		player.global_position = Vector3(0.0, 0.02, z)
		if touch.active and not touch.title_choice:
			_title_info.text = "TAP   to begin the night shift"
		elif not touch.active:
			_title_text()
		await get_tree().process_frame


func saw_ending(kind: String) -> void:
	endings_seen[kind] = true
	_save_settings()


## The title's lines: how to begin, Continue when there is a checkpoint, and after the
## first ending which endings you have had and a way to start at any act.
func _title_text() -> void:
	var n: int = story.has_save()
	var t := ""
	if pad.active:
		t = "A       begin the night shift" if _title_act == 0 else "A       begin at Act %d · %s" % [_title_act, story.ACT_NAME[_title_act]]
		if n > 0:
			t += "\nX       continue · Act %d · %s" % [n, story.ACT_NAME[n]]
		if not endings_seen.is_empty():
			t += "\nD-PAD   choose an act"
	else:
		t = "CLICK   begin the night shift"
		if n > 0:
			t += "\nC       continue · Act %d · %s" % [n, story.ACT_NAME[n]]
		if not endings_seen.is_empty():
			t += "\n1 - 5   begin at an act"
	if not endings_seen.is_empty():
		var marks := []
		for k: String in ["comply", "defy", "stay"]:
			marks.append(("● " + k.to_upper()) if endings_seen.has(k) else "○ ?")
		t += "\n\nENDINGS %d / 3   " % endings_seen.size() + "    ".join(marks)
	if _title_info.text != t:
		_title_info.text = t


func begin(resume: bool, at_act := 0) -> void:
	if not _title.visible:
		return
	_title.visible = false
	touch.title_choice = false
	if not calibrated and not test_mode:
		Input.mouse_mode = Input.MOUSE_MODE_VISIBLE
		await settings.calibrate()
	if not touch.active and Input.mouse_mode != Input.MOUSE_MODE_CAPTURED:
		Input.mouse_mode = Input.MOUSE_MODE_CAPTURED
	sound.play("beep", -6.0)
	await fade(1.0, 0.6)
	if resume:
		story.continue_game()
	elif at_act > 0:
		story.start_at(at_act)
	else:
		await cine.play(story.opening_shots())
		story.new_game()
	started = true
	await fade(0.0, 1.6)
	_walked = 0.0
	_turned = 0.0
	story.on_play_begins()


# ---------------------------------------------------------------- things the story asks for

func toast(text: String, secs := 6.0) -> void:
	_toast.text = text
	_toast_t = secs


func notify(text: String) -> void:
	_notify.text = "●  %s" % text
	_notify_t = 7.0
	sound.play("tone", -4.0)


func banner(text: String) -> void:
	_banner.text = text


func act_card(n: int, title: String) -> void:
	_card.text = "ACT %d\n%s\n%s" % [n, title, clock_text()]
	_card_t = 6.0


func dim(exposure: float) -> void:
	env.tonemap_exposure = exposure


func set_noise(amount: float) -> void:
	post_mat.set_shader_parameter("noise", amount)


func _set_lid(v: float) -> void:
	_lid = v
	post_mat.set_shader_parameter("lid", v)


## Close (1) or open (0) the eyelid over `secs` seconds. A newer fade takes over from an
## older one, and the older call returns at once.
func fade(to: float, secs := 0.4) -> void:
	_fade_id += 1
	var mine := _fade_id
	var from := _lid
	var t := 0.0
	while t < secs and mine == _fade_id:
		await get_tree().process_frame
		t += get_process_delta_time()
		if mine == _fade_id:
			_set_lid(lerpf(from, to, clampf(t / secs, 0.0, 1.0)))


## The frame closes like an eyelid, `mid` happens in the dark, and it opens again.
func blink(mid: Callable, dark := 0.3, open_secs := 0.6) -> void:
	await fade(1.0, 0.35)
	mid.call()
	await get_tree().create_timer(dark).timeout
	await fade(0.0, open_secs)


## The last screen. The frame is expected to be closed already.
func show_ending(lines: Array) -> void:
	handheld.raised = false
	terminal.close()
	if _lid < 1.0:
		await fade(1.0, 1.6)
	sound.silenced = true
	sound.play("chord")
	_ending.visible = true
	var text := ""
	for l: String in lines:
		text += l + "\n\n"
		_ending_text.text = text
		await get_tree().create_timer(2.4 if l != "" else 0.6).timeout
	_ending_text.text = text + "[color=#7f8791]%s to return to the title[/color]" % ("tap" if touch.active else "click")
	_ending_ready = true


# ---------------------------------------------------------------- low-resolution view

func _build_view() -> void:
	get_viewport().disable_3d = true
	view = SubViewport.new()
	view.render_target_update_mode = SubViewport.UPDATE_ALWAYS
	view.handle_input_locally = false
	view.audio_listener_enable_3d = true
	view.msaa_3d = Viewport.MSAA_4X   # thin pipes and far rows shimmer badly at this size without it
	add_child(view)
	world = Node3D.new()
	view.add_child(world)

	var screen := CanvasLayer.new()
	screen.layer = 0
	add_child(screen)
	var rect := TextureRect.new()
	rect.texture = view.get_texture()
	rect.texture_filter = CanvasItem.TEXTURE_FILTER_NEAREST
	rect.expand_mode = TextureRect.EXPAND_IGNORE_SIZE
	rect.stretch_mode = TextureRect.STRETCH_SCALE
	rect.set_anchors_preset(Control.PRESET_FULL_RECT)
	rect.mouse_filter = Control.MOUSE_FILTER_IGNORE
	screen.add_child(rect)


## Size the 3D view to a fixed number of pixel rows, whatever the window size.
func _fit_view() -> void:
	if touch != null and touch.active:
		# a phone is a small window with a lot of pixels: draw the text and buttons larger
		var physical := Vector2(DisplayServer.window_get_size())
		var css_h: float = minf(physical.x, physical.y) / maxf(1.0, DisplayServer.screen_get_scale())
		var factor := clampf(720.0 / (css_h * 1.37), 1.0, 1.4)
		if absf(get_tree().root.content_scale_factor - factor) > 0.01:
			get_tree().root.content_scale_factor = factor
	var win := get_viewport().get_visible_rect().size
	var rows := PIXEL_ROWS[_rows_i]
	view.size = Vector2i(maxi(16, int(round(rows * win.x / maxf(win.y, 1.0)))), rows)
	if post_mat:
		post_mat.set_shader_parameter("pixel_rows", float(rows))


func _build_environment() -> void:
	env = Environment.new()
	env.background_mode = Environment.BG_COLOR
	env.background_color = Color(0.012, 0.016, 0.02)
	env.ambient_light_source = Environment.AMBIENT_SOURCE_COLOR
	env.ambient_light_color = Color(0.55, 0.62, 0.8)
	env.ambient_light_energy = 0.06
	env.reflected_light_source = Environment.REFLECTION_SOURCE_BG
	env.tonemap_mode = Environment.TONE_MAPPER_ACES
	env.tonemap_exposure = 1.0
	env.tonemap_white = 6.0
	env.glow_enabled = true
	env.glow_intensity = 0.9
	env.glow_strength = 1.0
	env.glow_bloom = 0.06
	env.glow_hdr_threshold = 1.0
	env.glow_blend_mode = Environment.GLOW_BLEND_MODE_ADDITIVE
	env.fog_enabled = true
	env.fog_light_color = Color(0.045, 0.058, 0.07)
	env.fog_light_energy = 1.0
	env.fog_density = 0.03
	var we := WorldEnvironment.new()
	we.environment = env
	world.add_child(we)


func _build_player() -> void:
	player = CharacterBody3D.new()
	player.set_script(load("res://scripts/player.gd"))
	player.game = self
	world.add_child(player)
	player.place(Vector3(0.0, 0.02, 0.4), PI)
	hands = Node3D.new()
	hands.set_script(load("res://scripts/hands.gd"))
	player.camera.add_child(hands)
	hands.build(self)

	figure = Node3D.new()
	figure.set_script(load("res://scripts/figure.gd"))
	figure.game = self
	world.add_child(figure)

	# the technician on camera 4: lit, carrying a torch, wearing your badge number
	double = Node3D.new()
	var body := CapsuleMesh.new()
	body.radius = 0.2
	body.height = 1.75
	var b := MeshInstance3D.new()
	b.mesh = body
	b.material_override = kit.mat(Color(0.12, 0.13, 0.15), 0.8)
	b.position.y = 0.88
	b.layers = 1 << 5
	double.add_child(b)
	var beam := SpotLight3D.new()
	beam.light_color = Color(0.86, 0.93, 1.0)
	beam.light_energy = 30.0
	beam.spot_range = 14.0
	beam.spot_angle = 30.0
	beam.position = Vector3(0.18, 1.45, -0.2)
	double.add_child(beam)
	double.visible = false
	world.add_child(double)


# ---------------------------------------------------------------- lens and HUD

func _build_lens_and_hud() -> void:
	var lens := CanvasLayer.new()
	lens.layer = 1
	add_child(lens)
	var rect := ColorRect.new()
	rect.set_anchors_preset(Control.PRESET_FULL_RECT)
	rect.mouse_filter = Control.MOUSE_FILTER_IGNORE
	post_mat = ShaderMaterial.new()
	post_mat.shader = load("res://shaders/post.gdshader")
	rect.material = post_mat
	lens.add_child(rect)

	_hud = CanvasLayer.new()
	_hud.layer = 2
	add_child(_hud)

	cine = Node.new()
	cine.set_script(load("res://scripts/cine.gd"))
	add_child(cine)

	_reticle = ColorRect.new()
	_reticle.color = Color(0.93, 0.95, 0.97, 0.55)
	_reticle.size = Vector2(4, 4)
	_reticle.mouse_filter = Control.MOUSE_FILTER_IGNORE
	_hud.add_child(_reticle)

	_cells_box = Control.new()
	_cells_box.mouse_filter = Control.MOUSE_FILTER_IGNORE
	_cells_box.size = Vector2(5 * 12 + 4 * 3, 4)
	_cells_box.modulate.a = 0.0
	_hud.add_child(_cells_box)
	for i in 5:
		var cell := ColorRect.new()
		cell.size = Vector2(12, 4)
		cell.position = Vector2(i * 15, 0)
		cell.mouse_filter = Control.MOUSE_FILTER_IGNORE
		_cells_box.add_child(cell)
		_cells.append(cell)

	_prompt = _label(13, INK, HORIZONTAL_ALIGNMENT_CENTER)
	_toast = _label(15, INK, HORIZONTAL_ALIGNMENT_CENTER)
	_toast.autowrap_mode = TextServer.AUTOWRAP_WORD_SMART
	_toast.custom_minimum_size = Vector2(760, 0)
	_anchor(_toast, Control.PRESET_CENTER_BOTTOM, Vector2(0, -150))
	_hint = _label(15, AMBER, HORIZONTAL_ALIGNMENT_CENTER)
	_anchor(_hint, Control.PRESET_CENTER_BOTTOM, Vector2(0, -96))
	_hint.modulate.a = 0.0
	_notify = _label(13, AMBER, HORIZONTAL_ALIGNMENT_LEFT)
	_anchor(_notify, Control.PRESET_BOTTOM_LEFT, Vector2(36, -34))
	_banner = _label(22, AMBER, HORIZONTAL_ALIGNMENT_CENTER)
	_anchor(_banner, Control.PRESET_CENTER_TOP, Vector2(0, 40))
	_card = _label(15, INK, HORIZONTAL_ALIGNMENT_LEFT)
	_card.position = Vector2(36, 62)
	_goal = _label(13, QUIET, HORIZONTAL_ALIGNMENT_LEFT)
	_goal.position = Vector2(36, 28)
	_goal.z_index = 5
	_fps = _label(12, AMBER, HORIZONTAL_ALIGNMENT_LEFT)
	_anchor(_fps, Control.PRESET_BOTTOM_LEFT, Vector2(36, -62))
	_fps.visible = false

	cine.build(self, _hud, _mono)

	handheld = Control.new()
	handheld.set_script(load("res://scripts/handheld.gd"))
	_hud.add_child(handheld)
	handheld.build(self, _mono, _mono_light)
	terminal = Control.new()
	terminal.set_script(load("res://scripts/terminal.gd"))
	_hud.add_child(terminal)
	terminal.build(self, _mono, _mono_light)
	cctv = Control.new()
	cctv.set_script(load("res://scripts/cctv.gd"))
	_hud.add_child(cctv)
	cctv.build(self, _mono)

	# paused: the hall goes dark behind the settings, so they can be read
	_pause_bg = ColorRect.new()
	_pause_bg.color = Color(0.008, 0.012, 0.016, 0.78)
	_pause_bg.set_anchors_preset(Control.PRESET_FULL_RECT)
	_pause_bg.mouse_filter = Control.MOUSE_FILTER_IGNORE
	_pause_bg.visible = false
	_hud.add_child(_pause_bg)
	_pause = _label(15, INK, HORIZONTAL_ALIGNMENT_LEFT)
	_pause.visible = false
	settings = Control.new()
	settings.set_script(load("res://scripts/settings.gd"))
	_hud.add_child(settings)
	settings.build(self, _mono)

	# title: the name and one line. The controls are taught in play.
	_title = Control.new()
	_title.set_anchors_preset(Control.PRESET_FULL_RECT)
	_title.mouse_filter = Control.MOUSE_FILTER_IGNORE
	_title.visible = false
	_hud.add_child(_title)
	var shade := ColorRect.new()
	shade.color = Color(0, 0, 0, 0.35)
	shade.set_anchors_preset(Control.PRESET_FULL_RECT)
	shade.mouse_filter = Control.MOUSE_FILTER_IGNORE
	_title.add_child(shade)
	# darker on the side the words sit on, so they read over any frame of the hall
	var grad := Gradient.new()
	grad.set_color(0, Color(0, 0, 0, 0.72))
	grad.set_color(1, Color(0, 0, 0, 0.0))
	var gt := GradientTexture2D.new()
	gt.gradient = grad
	gt.width = 64
	gt.height = 4
	var side := TextureRect.new()
	side.texture = gt
	side.set_anchors_preset(Control.PRESET_FULL_RECT)
	side.anchor_right = 0.62
	side.stretch_mode = TextureRect.STRETCH_SCALE
	side.mouse_filter = Control.MOUSE_FILTER_IGNORE
	_title.add_child(side)
	var rule := ColorRect.new()
	rule.color = Color(AMBER.r, AMBER.g, AMBER.b, 0.85)
	rule.position = Vector2(84, 276)
	rule.size = Vector2(56, 2)
	rule.mouse_filter = Control.MOUSE_FILTER_IGNORE
	_title.add_child(rule)
	var name_l := _label(64, INK, HORIZONTAL_ALIGNMENT_LEFT, _title)
	name_l.text = "COLD AISLE"
	name_l.position = Vector2(80, 150)
	var sub := _label(14, QUIET, HORIZONTAL_ALIGNMENT_LEFT, _title)
	sub.text = "HALDEN DC-3  ·  NIGHT SHIFT  ·  22:00"
	sub.position = Vector2(84, 240)
	_title_info = _label(18, AMBER, HORIZONTAL_ALIGNMENT_LEFT, _title)
	_title_info.position = Vector2(84, 330)

	# ending
	_ending = Control.new()
	_ending.set_anchors_preset(Control.PRESET_FULL_RECT)
	_ending.mouse_filter = Control.MOUSE_FILTER_IGNORE
	_ending.visible = false
	_hud.add_child(_ending)
	var black := ColorRect.new()
	black.color = Color(0.012, 0.016, 0.02)
	black.set_anchors_preset(Control.PRESET_FULL_RECT)
	black.mouse_filter = Control.MOUSE_FILTER_IGNORE
	_ending.add_child(black)
	_ending_text = RichTextLabel.new()
	_ending_text.bbcode_enabled = true
	_ending_text.scroll_active = false
	_ending_text.add_theme_font_override("normal_font", _mono_light)
	_ending_text.add_theme_font_size_override("normal_font_size", 17)
	_ending_text.add_theme_color_override("default_color", INK)
	_ending_text.position = Vector2(120, 110)
	_ending_text.size = Vector2(900, 560)
	_ending_text.mouse_filter = Control.MOUSE_FILTER_IGNORE
	_ending.add_child(_ending_text)

	touch = Control.new()
	touch.set_script(load("res://scripts/touch.gd"))
	_hud.add_child(touch)
	touch.build(self, _mono)

	_turn = _label(18, AMBER, HORIZONTAL_ALIGNMENT_CENTER)
	_turn.text = "TURN YOUR PHONE SIDEWAYS"
	_anchor(_turn, Control.PRESET_CENTER_TOP, Vector2(0, 90))
	_turn.visible = false


func _label(size: int, colour: Color, align: HorizontalAlignment, parent: Node = null) -> Label:
	var l := Label.new()
	l.add_theme_font_override("font", _mono)
	l.add_theme_font_size_override("font_size", size)
	l.add_theme_color_override("font_color", colour)
	l.add_theme_color_override("font_shadow_color", Color(0, 0, 0, 0.8))
	l.add_theme_constant_override("shadow_offset_x", 1)
	l.add_theme_constant_override("shadow_offset_y", 1)
	l.horizontal_alignment = align
	l.mouse_filter = Control.MOUSE_FILTER_IGNORE
	(parent if parent else _hud).add_child(l)
	return l


func _anchor(l: Label, preset: Control.LayoutPreset, offset: Vector2) -> void:
	l.set_anchors_and_offsets_preset(preset)
	l.grow_horizontal = Control.GROW_DIRECTION_BOTH
	l.grow_vertical = Control.GROW_DIRECTION_BOTH
	if preset in [Control.PRESET_BOTTOM_RIGHT, Control.PRESET_TOP_RIGHT]:
		l.grow_horizontal = Control.GROW_DIRECTION_BEGIN
	if preset in [Control.PRESET_BOTTOM_LEFT, Control.PRESET_TOP_LEFT]:
		l.grow_horizontal = Control.GROW_DIRECTION_END
	if preset in [Control.PRESET_BOTTOM_RIGHT, Control.PRESET_BOTTOM_LEFT, Control.PRESET_CENTER_BOTTOM]:
		l.grow_vertical = Control.GROW_DIRECTION_BEGIN
	if preset == Control.PRESET_CENTER_TOP:
		l.grow_vertical = Control.GROW_DIRECTION_END
	l.position += offset


# ---------------------------------------------------------------- tests

## Helpers for development. On the command line they go after `--`; in a browser they
## go in the address, as in `?autotest=defy`.
##   autotest=comply|defy|stay   play the whole night through the story's own calls
##   playtest=comply|defy|stay   play it with simulated keys and mouse, walking every step
##   walktest                    walk through every door and the crawl space
##   speed=N                     run the clock N times faster, for the tests
##   act=N                       start at act N
##   battery=F                   start the torch battery at F (0..1); without it the tests never drain it
##   act=N at=x,y,z,yaw out=f.png [torch] [handheld=PAGE] [all] [use=ID] [ending=KIND] [title]
func _apply_test_args() -> bool:
	var args := {}
	var raw: Array = Array(OS.get_cmdline_user_args())
	if OS.has_feature("web"):
		var q: Variant = JavaScriptBridge.eval("window.location.search.substring(1)", true)
		if q is String and q != "":
			raw = Array((q as String).split("&"))
	for a: String in raw:
		var kv := a.trim_prefix("--").split("=")
		args[kv[0]] = kv[1] if kv.size() > 1 else "1"
	if args.has("dread"):
		atmos.force_dread = float(args["dread"])
	if args.has("calm"):
		atmos.calm = true
	if args.has("speed"):
		Engine.time_scale = float(args["speed"])
	# the tests play the night without minding the torch; `battery=F` runs it from F instead
	if (args.has("walktest") or args.has("autotest") or args.has("playtest") or args.has("out")) and not args.has("battery"):
		player.endless_battery = true
	if args.has("walktest"):
		test_mode = true
		fade(0.0, 0.3)
		story.walktest()
		return true
	if args.has("autotest"):
		test_mode = true
		fade(0.0, 0.3)
		story.autotest(args["autotest"], false)
		return true
	if args.has("playtest"):
		test_mode = true
		playtest = true
		fade(0.0, 0.3)
		story.autotest(args["playtest"], true)
		return true
	if args.has("out"):
		_shot(args)
		return true
	if args.has("act"):
		started = true
		fade(0.0, 1.0)
		story.begin_act(int(args["act"]), true)
		return true
	return false


func _shot(args: Dictionary) -> void:
	test_mode = true
	if args.has("title"):
		test_mode = false
		if args.has("seen"):
			for k: String in String(args["seen"]).split(","):
				endings_seen[k] = true
		_show_title()
		await get_tree().create_timer(3.0).timeout
		get_viewport().get_texture().get_image().save_png(args["out"])
		get_tree().quit()
		return
	if args.has("cine"):
		playtest = true
		if args.has("act"):
			story.begin_act(int(args["act"]), true)
		fade(1.0, 0.01)
		var shots: Array = story.call(args["cine"]) if not args.has("n") else story.call(args["cine"], args["n"])
		cine.play(shots)
		await get_tree().create_timer(float(args.get("wait", "3"))).timeout
		get_viewport().get_texture().get_image().save_png(args["out"])
		get_tree().quit()
		return
	started = true
	fade(0.0, 0.05)
	story.begin_act(int(args.get("act", "1")), true)
	_card_t = 0.0
	_toast_t = 0.0
	if args.has("at"):
		var v: PackedStringArray = args["at"].split(",")
		player.place(Vector3(float(v[0]), float(v[1]), float(v[2])), float(v[3]) if v.size() > 3 else 0.0)
	player.torch.visible = args.has("torch")
	if args.has("battery"):
		player.battery = float(args["battery"])
	if args.has("pitch"):
		player._pitch = float(args["pitch"])
	if args.has("all"):
		_show_all = true
	if args.has("touch"):
		touch.active = true
	if args.has("handheld"):
		story.have_handheld = true
		handheld.page = int(args["handheld"])
		handheld.toggle()
		handheld.page = int(args["handheld"])
		handheld.refresh()
	if args.has("figure"):
		var v2: PackedStringArray = args["figure"].split(",")
		figure.active = true
		figure.set_physics_process(false)
		figure.visible = true
		figure.position = Vector3(float(v2[0]), 0, float(v2[1]))
	if args.has("swipe"):
		await get_tree().create_timer(0.5).timeout
		hands.swipe(kit.doors[args["swipe"]])
	if args.has("use"):
		await get_tree().create_timer(0.5).timeout
		if args.has("hands"):
			hands.act(args["use"], kit.uses[args["use"]].global_position)
		else:
			story.on_use(args["use"])
	if args.has("ending"):
		story._ending(args["ending"])
	if args.has("wake"):
		player.wake()
	if args.has("watcher"):
		var v3: PackedStringArray = args["watcher"].split(",")
		atmos.show_watcher(Vector3(float(v3[0]), 0, float(v3[1])))
	if args.has("uncanny"):
		atmos.uncanny.force = args["uncanny"]
	if args.has("spot"):
		atmos.uncanny.force_spot = int(args["spot"])
	if args.has("paused"):
		# the pause screen and its settings, as a player sees them
		test_mode = false
		Input.mouse_mode = Input.MOUSE_MODE_VISIBLE
	if args.has("calibrate"):
		settings.calibrate()
	if args.has("caught"):
		# the figure has you: the whole moment, as in play
		await get_tree().create_timer(0.5).timeout
		figure.active = true
		figure.set_physics_process(true)
		story.caught("figure")
	if args.has("frames") and args.has("every"):
		# a run of frames spaced out in time, standing still: to watch a hand move through a swipe
		await get_tree().create_timer(float(args.get("wait", "0.5"))).timeout
		for i in int(args["frames"]):
			await RenderingServer.frame_post_draw
			get_viewport().get_texture().get_image().save_png(String(args["out"]).replace(".png", "_%02d.png" % i))
			await get_tree().create_timer(float(args["every"])).timeout
		get_tree().quit()
		return
	if args.has("frames"):
		# walk forward and save a run of frames, to look for shimmer in motion
		player.auto_dir = -player.global_transform.basis.z
		await get_tree().create_timer(float(args.get("wait", "1.5"))).timeout
		for i in int(args["frames"]):
			await RenderingServer.frame_post_draw
			get_viewport().get_texture().get_image().save_png(String(args["out"]).replace(".png", "_%02d.png" % i))
		get_tree().quit()
		return
	await get_tree().create_timer(float(args.get("wait", "1.5"))).timeout
	print("draw calls: ", RenderingServer.get_rendering_info(RenderingServer.RENDERING_INFO_TOTAL_DRAW_CALLS_IN_FRAME),
		"  primitives: ", RenderingServer.get_rendering_info(RenderingServer.RENDERING_INFO_TOTAL_PRIMITIVES_IN_FRAME),
		"  view: ", view.size, "  room: ", room)
	get_viewport().get_texture().get_image().save_png(args["out"])
	get_tree().quit()
