extends Node
## All sound. The building is never silent until you make it silent: every room has a bed of
## fan noise, and the beds cross-fade as you walk. Everything is in audio/: recordings cut and
## looped by tools/build_audio.py, and four electronic tones from tools/gen_audio.py.

const BEDS := ["bed_room", "bed_hall_a", "bed_hall_b", "bed_plant", "bed_plenum"]
const BED_DB := {"bed_room": -14.0, "bed_hall_a": -5.0, "bed_hall_b": -4.0, "bed_plant": -2.0, "bed_plenum": -8.0}

var duck := 0.0          # 0..1: the fans stall as the figure comes close
var silenced := false    # true after the emergency power-off
var volume := 0.8        # the player's setting, 0..1
var wrong := 0.0         # 0..1: the hum sags and a note that does not belong comes up under it
var hush := 0.0          # 0..1: standing among racks that have stopped

var _streams := {}
var _beds := {}          # name -> AudioStreamPlayer
var _level := {}         # name -> 0..1 current fade
var _bed := ""
var _pool: Array[AudioStreamPlayer] = []
var _next := 0
var _alarm: AudioStreamPlayer
var _deep: AudioStreamPlayer   # a recorded room tone under the machine halls
var _deep_lv := 0.0
var _far_t := 12.0             # until the next sound from somewhere else in the building
var _static: AudioStreamPlayer
var _wrong: AudioStreamPlayer
var _wrong_lv := 0.0
var _pitch := 1.0
var effort := 0.0     # how out of breath the player is, 0..1
var fear := 0.0       # how near the thing in the hall is, 0..1
var _breath: AudioStreamPlayer
var _breath_lv := 0.0
var _fear := 0.0
var _beat := 0.0
var _t := 0.0
## The score is sparse: two held layers under everything, which rise with the night
## (`dread`) and with the thing in the hall (`fear`), and a few short stings.
var dread := 0.0      # set by atmos.gd
var _music_low: AudioStreamPlayer
var _music_high: AudioStreamPlayer
var _low_lv := 0.0
var _high_lv := 0.0
var _sting_quiet := 0.0   # stings do not pile up
## Volumes the player sets, 0..1. The Master bus is `volume`; the others sit under it.
const BUSES := ["Music", "Voice", "Effects", "Ambience"]
var levels := {"Music": 0.8, "Voice": 1.0, "Effects": 1.0, "Ambience": 1.0}


func _ready() -> void:
	for b: String in BUSES:
		if AudioServer.get_bus_index(b) < 0:
			AudioServer.add_bus()
			var i := AudioServer.bus_count - 1
			AudioServer.set_bus_name(i, b)
			AudioServer.set_bus_send(i, "Master")
	var dir := DirAccess.open("res://audio")
	if dir:
		for f in dir.get_files():
			var n := f.trim_suffix(".import").trim_suffix(".remap")
			if n.ends_with(".ogg"):
				_streams[n.trim_suffix(".ogg")] = load("res://audio/" + n)
	for name: String in BEDS:
		_beds[name] = _looper(name)
		_level[name] = 0.0
	_alarm = _looper("alarm")
	_deep = _looper("bed_deep")
	_static = _looper("static")
	_wrong = _looper("hum_wrong")
	_breath = _looper("breath", "Effects")
	_alarm.bus = "Effects"
	_music_low = _looper("music_low", "Music")
	_music_high = _looper("music_high", "Music")
	for i in 10:
		var p := AudioStreamPlayer.new()
		p.bus = "Effects"
		add_child(p)
		_pool.append(p)
	set_volume(volume)
	for b: String in BUSES:
		set_level(b, levels[b])


func _looper(name: String, bus := "Ambience") -> AudioStreamPlayer:
	var p := AudioStreamPlayer.new()
	p.bus = bus
	if _streams.has(name):
		var s: AudioStreamOggVorbis = _streams[name]
		s.loop = true
		p.stream = s
	p.volume_db = -80.0
	add_child(p)
	return p


func set_volume(v: float) -> void:
	volume = clampf(v, 0.0, 1.0)
	AudioServer.set_bus_volume_db(0, linear_to_db(maxf(volume, 0.0001)))


func set_level(bus: String, v: float) -> void:
	levels[bus] = clampf(v, 0.0, 1.0)
	var i := AudioServer.get_bus_index(bus)
	if i >= 0:
		AudioServer.set_bus_volume_db(i, linear_to_db(maxf(levels[bus], 0.0001)))
		AudioServer.set_bus_mute(i, levels[bus] <= 0.0)


## A short piece of score: `caught`, `reveal` (something seen that should not be there),
## `hunt` (the thing in the hall has noticed you). A second sting soon after the first is
## dropped, unless it is the one for being caught.
func sting(kind: String) -> void:
	if _sting_quiet > 0.0 and kind != "caught":
		return
	_sting_quiet = 9.0
	if not _streams.has("sting_" + kind):
		return
	var p := _pool[_next]
	_next = (_next + 1) % _pool.size()
	p.stream = _streams["sting_" + kind]
	p.volume_db = {"caught": 0.0, "reveal": -7.0, "hunt": -5.0}.get(kind, -6.0)
	p.pitch_scale = 1.0
	p.bus = "Music"
	p.play()
	p.finished.connect(func() -> void: p.bus = "Effects", CONNECT_ONE_SHOT)


func play(name: String, db := 0.0, pitch := 1.0) -> void:
	if not _streams.has(name):
		return
	var p := _pool[_next]
	_next = (_next + 1) % _pool.size()
	p.stream = _streams[name]
	p.volume_db = db
	p.pitch_scale = pitch
	p.bus = "Music" if name in ["swell", "chord"] else "Effects"
	p.play()


## A stream by name, for the sounds atmos.gd places in the hall.
func stream(name: String, loop := false) -> AudioStream:
	if not _streams.has(name):
		return null
	if loop:
		(_streams[name] as AudioStreamOggVorbis).loop = true
	return _streams[name]


func step(perforated: bool, jogging: bool, crouching: bool) -> void:
	var name := "step_p%d" % (randi() % 3) if perforated else "step_s%d" % (randi() % 5)
	play(name, -4.0 if jogging else (-22.0 if crouching else -12.0), randf_range(0.94, 1.06))


func set_bed(name: String) -> void:
	_bed = name


func alarm(on: bool) -> void:
	if on and not _alarm.playing:
		_alarm.volume_db = -4.0
		_alarm.play()
	elif not on:
		_alarm.stop()


func static_noise(on: bool) -> void:
	if on and not _static.playing:
		_static.volume_db = -14.0
		_static.play()
	elif not on:
		_static.stop()


func _process(delta: float) -> void:
	# your own body: breath after a run, and a pulse that quickens when something is near
	_breath_lv = move_toward(_breath_lv, clampf((effort - 0.4) / 0.6, 0.0, 1.0), delta * (0.45 if effort > 0.4 else 0.2))
	if _breath_lv > 0.02:
		if not _breath.playing:
			_breath.play()
		_breath.volume_db = -27.0 + 17.0 * _breath_lv
		_breath.pitch_scale = 0.9 + 0.16 * _breath_lv
	elif _breath.playing:
		_breath.stop()
	_fear = move_toward(_fear, maxf(fear, _breath_lv * 0.35), delta * (0.6 if fear > _fear else 0.15))
	_beat -= delta
	if _fear > 0.06 and _beat <= 0.0:
		_beat = 60.0 / (62.0 + 68.0 * _fear)
		play("heart", -21.0 + 15.0 * _fear, 0.95 + 0.1 * _fear)
	# the score
	_sting_quiet = maxf(0.0, _sting_quiet - delta)
	var low_want := 0.0 if silenced else clampf((dread - 0.08) / 0.6, 0.0, 1.0)
	var high_want := clampf(maxf(_fear, (dread - 0.55) / 0.45 * 0.5), 0.0, 1.0) * (0.4 if silenced else 1.0)
	_low_lv = move_toward(_low_lv, low_want, delta * 0.05)
	_high_lv = move_toward(_high_lv, high_want, delta * (0.35 if high_want > _high_lv else 0.08))
	_music(_music_low, _low_lv, -22.0, 12.0)
	_music(_music_high, _high_lv, -30.0, 16.0)
	# under the fans, the building itself: a low recorded tone in the big rooms, and now
	# and then something metal moving a long way off
	var big := _bed != "bed_room" and _bed != "" and not silenced
	_deep_lv = move_toward(_deep_lv, 1.0 if big else 0.0, delta * 0.4)
	if _deep_lv > 0.001:
		if not _deep.playing:
			_deep.play()
		_deep.volume_db = -15.0 + linear_to_db(_deep_lv * (1.0 - duck * 0.5))
	elif _deep.playing:
		_deep.stop()
	_t += delta
	_wrong_lv = move_toward(_wrong_lv, wrong if big else 0.0, delta * 0.3)
	if _wrong_lv > 0.02:
		if not _wrong.playing:
			_wrong.play()
		_wrong.volume_db = -30.0 + 20.0 * _wrong_lv + linear_to_db(maxf(0.05, 1.0 - duck * 0.5))
	elif _wrong.playing:
		_wrong.stop()
	# the fans sag a little and wander as the night goes on
	var pitch := 1.0 - 0.055 * wrong + 0.012 * wrong * sin(_t * 0.31)
	var retune := absf(pitch - _pitch) > 0.004
	if retune:
		_pitch = pitch
	if _bed != "":
		_far_t -= delta
		if _far_t <= 0.0:
			_far_t = randf_range(16.0, 44.0)
			play("far%d" % (randi() % 6), randf_range(-27.0, -19.0) + (6.0 if silenced else 0.0), randf_range(0.6, 0.95))
	for name: String in BEDS:
		var p: AudioStreamPlayer = _beds[name]
		var want := 1.0 if (name == _bed and not silenced) else 0.0
		_level[name] = move_toward(_level[name], want, delta * (0.5 if silenced else 1.2))
		var lv: float = _level[name] * (1.0 - duck) * (1.0 - 0.6 * hush)
		if retune:
			p.pitch_scale = _pitch
		if lv <= 0.001:
			if p.playing:
				p.stop()
			continue
		if not p.playing:
			p.play()
		p.volume_db = float(BED_DB[name]) + linear_to_db(lv)


func _music(p: AudioStreamPlayer, lv: float, quiet: float, span: float) -> void:
	if lv > 0.01:
		if not p.playing and p.stream:
			p.play(randf() * p.stream.get_length())
		p.volume_db = quiet + span * lv
	elif p.playing:
		p.stop()
