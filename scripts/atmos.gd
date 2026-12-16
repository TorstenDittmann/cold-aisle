extends Node3D
## The air of the building, and what it does to your nerves. Nothing here changes what you
## can do or where the story goes; it only changes what the hall looks and sounds like.
##
##   dread     one number, 0 at badge-in and 1 at the end of the night. Everything else leans on it.
##   light     most strips are out, a few are sick and stutter, and now and then a run of
##             them fails one after another along the aisle you are in
##   haze      the fog thickens; slices of mist stand in the aisle and catch the torch
##   racks     patches of the hall where the LEDs have died and the fans have stopped
##   life      cold air rising from floor tiles, cables that sway, rack doors that are not
##             where you left them, someone at the end of the aisle until you look away
##   sound     fans you can place, relays a long way off, footsteps that are not yours
##
## It is all pooled: a handful of nodes that follow you round a hall far too big to fill.

const Kit := preload("res://scripts/build.gd")
const Haze := preload("res://scripts/haze.gd")
const ACT_CLOCK := [0.0, 1320.0, 1390.0, 1470.0, 1520.0, 1570.0]
const ACT_CAP := [0.0, 1385.0, 1465.0, 1516.0, 1566.0, 1620.0]
const MIST_N := 8
const STEAM_N := 3
const CABLE_N := 6
const DOOR_N := 2
const HUM_N := 4
const SHOT_N := 4
const RED_N := 3
const MIST_COL := Color(0.45, 0.78, 0.8)

var game: Node
var kit: RefCounted
var dread := 0.0
var force_dread := -1.0     # tests: hold the night at one point
var calm := false           # tests: no chance events, so two screenshots match

var _t := 0.0
var _eye := Vector3.ZERO
var _fwd := Vector3.FORWARD
var _room := ""
var _in_hall := false
var _aisle := {}            # the aisle the eye is nearest: {hall, a, x, dx, len}
var _slow_t := 0.0
var _plan_t := 0.0

var _fronts: Array = []     # every rack-front material
var _strips: Array = []     # every strip, with its hall id
var _dying: Array = []      # strips in the middle of failing or coming back
var _cascade: Array = []
var _cascade_t := 0.0
var _cascade_wait := 50.0
var _zones: Array = []      # patches of dead racks: {p, r, onset}
var _dyn := Vector4(0, 0, 1, 0)   # the one that moves
var _dead_sent: Array = [Vector4(), Vector4(), Vector4()]

var _mist: Array = []
var _steam: Array = []
var _steam_slots: Array = []
var _cables: Array = []
var _doors: Array = []
var _door_state := {}
var _door_t := 6.0
var _reds: Array = []
var _red_mat: StandardMaterial3D
var _red_slots: Array = []

var _hums: Array = []
var _shots: Array[AudioStreamPlayer3D] = []
var _shot_i := 0
var _buzz: AudioStreamPlayer3D
var _hiss: AudioStreamPlayer3D
var _relay_t := 9.0

var uncanny: Node3D       # the other things that should not be there: see uncanny.gd
var _watcher: Node3D
var _watch := 0             # 0 away, 1 standing there unseen, 2 seen
var _watch_t := 70.0
var _watch_seen := 0.0
var _pacer := {}
var _pacer_wait := 80.0
var _walk_t := 0.0
var _still_t := 0.0
var _echo_wait := 30.0
var _last_eye := Vector3.ZERO
var _move_dir := Vector3.FORWARD
var _fog_d := 0.03
var _fog_e := 1.0
var _fill: OmniLight3D     # the little you can see by once your eyes are used to it


func setup(g: Node) -> void:
	game = g
	kit = g.kit
	var rng := RandomNumberGenerator.new()
	rng.seed = 7719
	for id: String in kit.halls:
		var h: Dictionary = kit.halls[id]
		for m: ShaderMaterial in h["fronts"]:
			_fronts.append(m)
		for a in Kit.AISLES:
			var story_aisle := absi(a - Kit.MID) <= 1
			var patch := 0.0
			for s: Dictionary in h["strips"][a]:
				if int(s["i"]) % 3 == 0:
					patch = rng.randf()
				s["hall"] = id
				# tubes fail in runs, so the hall is islands of light with dark between them
				s["life"] = 0.62 * patch + 0.38 * rng.randf()
				if story_aisle and float(s["z"]) < 13.0:
					s["life"] = 0.93 + 0.07 * rng.randf()
				s["sick"] = rng.randf() < 0.12
				s["ph"] = rng.randf() * 100.0
				s["zone_t"] = 0.0
				_strips.append(s)
		# patches where the racks have stopped. The first is there from the start.
		for k in 8:
			var a := rng.randi_range(0, Kit.AISLES - 1)
			var z := rng.randf_range(16.0, Kit.AISLE_LEN - 5.0)
			if h["b"] and a == Kit.AISLES - 1:
				z = minf(z, 36.0)
			var side := -1.0 if rng.randf() < 0.5 else 1.0
			_zones.append({"p": Vector2(kit.aisle_x(id, a) + side * 1.09, z), "r": rng.randf_range(1.5, 3.6), "onset": 0.02 + 0.1 * k})
	_fill = OmniLight3D.new()
	_fill.light_color = Color(0.5, 0.9, 0.85)
	_fill.light_energy = 0.0
	_fill.omni_range = 6.5
	_fill.omni_attenuation = 1.6
	_fill.light_specular = 0.0
	_fill.shadow_enabled = false
	add_child(_fill)
	_build_mist()
	_build_steam(rng)
	_build_cables()
	_build_doors()
	_build_reds()
	_build_sound()
	_build_watcher()
	uncanny = Node3D.new()
	uncanny.set_script(load("res://scripts/uncanny.gd"))
	add_child(uncanny)
	uncanny.setup(self)


# ---------------------------------------------------------------- every frame

func _process(delta: float) -> void:
	_t += delta
	var cam := game.view.get_camera_3d() as Camera3D
	if cam == null:
		return
	_eye = cam.global_position
	_fwd = -cam.global_transform.basis.z
	_room = game._view_room
	_in_hall = _room.begins_with("hall_")
	var step := _eye - _last_eye
	step.y = 0.0
	if step.length() > 0.004 and step.length() < 0.5:
		_move_dir = step.normalized()
		_walk_t += delta
		_still_t = 0.0
	else:
		_still_t += delta
		if _still_t > 1.2:
			_walk_t = 0.0
	_last_eye = _eye

	_feel(delta)
	_slow_t -= delta
	if _slow_t <= 0.0:
		_slow_t = 0.2
		_aisle = _nearest_aisle(_eye.x)
		_send_dead()
		_place_mist()
		_place_steam()
		_place_cables()
		_place_doors()
		_place_reds()
		_place_hums()
	_plan_t -= delta
	if _plan_t <= 0.0:
		_plan_t = 0.5
		_plan_lights()
	_stutter(delta)
	_run_cascade(delta)
	_run_hums(delta)
	var live: bool = game.started and not game.cine.playing and not game.paused and not calm and not game.loading
	if live:
		_run_doors(delta)
		_run_relays(delta)
		_run_pacer(delta)
		_run_watcher(delta)
		_run_echo(delta)
		uncanny.run(delta)
	for c: Dictionary in _cables:
		if c["amp"] > 0.0121:
			c["amp"] = lerpf(c["amp"], 0.012, 1.0 - exp(-0.35 * delta))
			(c["mat"] as ShaderMaterial).set_shader_parameter("amp", c["amp"])


## How far gone the night is, and what that does to the fog, the lens and the hum.
func _feel(delta: float) -> void:
	var s: Node = game.story
	var want := 0.1
	if force_dread >= 0.0:
		want = force_dread
		dread = want
	elif s != null and s.act > 0:
		var n: int = s.act
		var frac := clampf((game.clock - ACT_CLOCK[n]) / (ACT_CAP[n] - ACT_CLOCK[n]), 0.0, 1.0)
		want = clampf((n - 1 + frac) / 5.0 + 0.03 * s.defy + 0.02 * s.caught_n, 0.0, 1.0)
	dread = move_toward(dread, want, delta * 0.04)

	var lit := 1.0
	var dens := 0.022 + 0.02 * dread
	if _room != "" and kit.rooms.has(_room):
		lit = 1.0 if kit.rooms[_room].lit else 0.4
	if _in_hall:
		dens = 0.034 + 0.03 * dread
	elif _room == "plenum":
		dens = 0.1
		lit = 0.5
	elif _room == "chillers":
		dens = 0.04 + 0.02 * dread
	_fog_d = lerpf(_fog_d, dens, 1.0 - exp(-0.8 * delta))
	_fog_e = lerpf(_fog_e, lit, 1.0 - exp(-1.5 * delta))
	var env: Environment = game.env
	env.fog_density = _fog_d
	env.fog_light_color = Color(0.062, 0.125, 0.135) * (0.42 + 0.78 * _fog_e)
	# enough stray light in the halls to find your feet by, and no more
	env.ambient_light_energy = lerpf(env.ambient_light_energy, 0.15 if _in_hall else 0.06, 1.0 - exp(-1.5 * delta))
	_fill.global_position = _eye + Vector3(0, 0.3, 0)
	_fill.light_energy = lerpf(_fill.light_energy, 1.6 if (_in_hall or _room == "plenum") else 0.0, 1.0 - exp(-1.5 * delta))
	_fill.visible = _fill.light_energy > 0.01
	game.post_mat.set_shader_parameter("dread", dread)
	for m: ShaderMaterial in _fronts:
		m.set_shader_parameter("unrest", smoothstep(0.15, 0.9, dread))
	game.sound.wrong = smoothstep(0.2, 0.95, dread)
	game.sound.hush = deadness(Vector2(_eye.x, _eye.z)) if _in_hall else 0.0
	var red := _red_level()
	_red_mat.emission_energy_multiplier = red * 3.0
	_red_mat.albedo_color = Color(1.0, 0.1, 0.05) * (0.1 + 0.9 * red)


func _red_level() -> float:
	if not _in_hall:
		return 0.0
	var dark: bool = not kit.rooms[_room].lit
	var k := 1.0 if dark else smoothstep(0.5, 0.8, dread) * 0.6
	return k * (0.55 + 0.45 * sin(_t * 1.6))


func _nearest_aisle(x: float) -> Dictionary:
	var best := {"dx": 1000.0}
	for id: String in kit.halls:
		for a in Kit.AISLES:
			var cx: float = kit.aisle_x(id, a)
			if absf(x - cx) < float(best["dx"]):
				best = {"hall": id, "a": a, "x": cx, "dx": absf(x - cx), "len": int(kit.halls[id]["racks"][a]) * Kit.RACK_W}
	return best


func _in_aisle() -> bool:
	return _in_hall and not _aisle.is_empty() and float(_aisle["dx"]) < 1.15 and _eye.z > 0.5 and _eye.z < float(_aisle["len"]) - 0.5 \
		and (_eye.z < Kit.GAP_Z0 or _eye.z > Kit.GAP_Z1)


func _sees(p: Vector3, cone := 0.5, far := 34.0) -> bool:
	var to := p - _eye
	var d := to.length()
	return d < far and (d < 0.5 or to.normalized().dot(_fwd) > cone)


func _layers(hall: String, a: int) -> int:
	return (1 << (int(kit.halls[hall]["bit0"]) + a % 3)) | int(kit.halls[hall]["shell"])


func _h(n: float) -> float:
	return fposmod(sin(n * 127.1) * 43758.5453, 1.0)


# ---------------------------------------------------------------- strip lights

## Which tubes are out. More of them as the night goes on, in runs.
func _plan_lights() -> void:
	var dark := lerpf(0.42, 0.86, smoothstep(0.0, 0.85, dread))
	for s: Dictionary in _strips:
		if s.has("dead") or s.has("busy"):
			continue
		var want: bool = float(s["life"]) < dark or float(s["zone_t"]) > _t
		if want == bool(s["out"]):
			continue
		if s["on"] and float(s["k"]) > 0.05 and game.started:
			# near enough to see: it does not just go, it dies
			s["busy"] = true
			_dying.append({"s": s, "t": randf_range(0.5, 1.3), "out": want})
		else:
			kit.strip_out(s["hall"], s, want)


## Failing tubes stutter on their way out, and sick ones never quite settle.
func _stutter(delta: float) -> void:
	for i in range(_dying.size() - 1, -1, -1):
		var d: Dictionary = _dying[i]
		var s: Dictionary = d["s"]
		d["t"] = float(d["t"]) - delta
		if float(d["t"]) <= 0.0:
			s.erase("busy")
			s["gain"] = 1.0
			kit.strip_glow(s["hall"], s, true)
			kit.strip_out(s["hall"], s, d["out"])
			if d["out"]:
				play_at("tick", Vector3(s["x"], 3.1, s["z"]), -3.0, randf_range(0.75, 0.95), 5.0)
			_dying.remove_at(i)
			continue
		if d["out"] == false and s["out"]:
			kit.strip_out(s["hall"], s, false)   # coming back: lit first, then it catches
		_set_gain(s, 1.0 if randf() < 0.45 else 0.08)
	var nearest: Dictionary = {}
	var nd := 14.0
	for s: Dictionary in _strips:
		if not s["sick"] or s.has("busy") or s["out"] or not s["on"]:
			continue
		if float(s["k"]) <= 0.01:
			continue
		# steady for a while, then a fit of flicker
		var fit := _h(floor(_t * 0.4 + float(s["ph"])) + float(s["ph"])) > 0.62 - 0.25 * dread
		var g := 1.0
		if fit:
			g = 1.0 if _h(floor(_t * 17.0) * 0.731 + float(s["ph"])) > 0.42 else 0.12
		_set_gain(s, g)
		var dd := Vector3(s["x"], 3.2, s["z"]).distance_to(_eye)
		if dd < nd:
			nd = dd
			nearest = s
	if nearest.is_empty() or game.sound.silenced:
		if _buzz.playing:
			_buzz.stop()
	else:
		_buzz.global_position = Vector3(nearest["x"], 3.1, nearest["z"])
		_buzz.volume_db = -11.0 if float(nearest["gain"]) > 0.5 else -30.0
		if not _buzz.playing:
			_buzz.play()


func _set_gain(s: Dictionary, g: float) -> void:
	if is_equal_approx(float(s["gain"]), g):
		return
	s["gain"] = g
	var l: OmniLight3D = s["light"]
	l.light_energy = float(s["full"]) * float(s["k"]) * g
	kit.strip_glow(s["hall"], s, g > 0.5)
	(s["haze"] as Node3D).visible = g > 0.5


## A run of lights failing one after another along the aisle you are walking.
func _run_cascade(delta: float) -> void:
	if not _cascade.is_empty():
		_cascade_t -= delta
		if _cascade_t <= 0.0:
			_cascade_t = randf_range(0.26, 0.42)
			var s: Dictionary = _cascade.pop_front()
			if s["on"] and not s["out"]:
				s["zone_t"] = _t + randf_range(30.0, 80.0)
				kit.strip_out(s["hall"], s, true)
				play_at("tick", Vector3(s["x"], 3.1, s["z"]), 0.0, randf_range(0.7, 0.85), 6.0)
		return
	if calm or not game.started or game.cine.playing or not _in_aisle() or _walk_t < 1.5:
		return
	_cascade_wait -= delta * (0.6 + 1.2 * dread)
	if _cascade_wait > 0.0:
		return
	var strips: Array = kit.halls[_aisle["hall"]]["strips"][_aisle["a"]]
	var ahead: Array = []
	var behind: Array = []
	var dir := signf(_fwd.z)
	for s: Dictionary in strips:
		if not s["on"] or s["out"] or s.has("busy"):
			continue
		var dz := (float(s["z"]) - _eye.z) * dir
		if dz > 4.0 and dz < 30.0:
			ahead.append(s)
		elif dz < -1.5 and dz > -26.0:
			behind.append(s)
	var run: Array = ahead if (ahead.size() >= behind.size() and randf() < 0.65) else behind
	if run.size() < 2:
		_cascade_wait = 8.0
		return
	# the far end goes first and the dark walks towards you
	run.sort_custom(func(p: Dictionary, q: Dictionary) -> bool: return absf(float(p["z"]) - _eye.z) > absf(float(q["z"]) - _eye.z))
	_cascade = run
	_cascade_t = 0.0
	_cascade_wait = randf_range(55.0, 120.0)


# ---------------------------------------------------------------- dead racks

func _zone_strength(z: Dictionary) -> float:
	return smoothstep(float(z["onset"]), float(z["onset"]) + 0.06, dread + 0.03)


## 0..1: how much of the hum is missing where you stand.
func deadness(p: Vector2) -> float:
	var v := 0.0
	for z: Dictionary in _zones:
		var k := _zone_strength(z)
		if k > 0.0:
			var r: float = z["r"]
			v = maxf(v, k * smoothstep(r + 2.5, r * 0.5, (z["p"] as Vector2).distance_to(p)))
	v = maxf(v, _dyn.w * smoothstep(_dyn.z + 2.0, _dyn.z * 0.5, Vector2(_dyn.x, _dyn.y).distance_to(p)))
	return v


func _send_dead() -> void:
	var here := Vector2(_eye.x, _eye.z)
	var live: Array = []
	for z: Dictionary in _zones:
		if _zone_strength(z) > 0.0:
			live.append(z)
	live.sort_custom(func(p: Dictionary, q: Dictionary) -> bool: return (p["p"] as Vector2).distance_to(here) < (q["p"] as Vector2).distance_to(here))
	var out: Array = [Vector4(0, 0, 1, 0), Vector4(0, 0, 1, 0), _dyn]
	for i in mini(2, live.size()):
		var z: Dictionary = live[i]
		out[i] = Vector4(z["p"].x, z["p"].y, z["r"], _zone_strength(z))
	for i in 3:
		if out[i] != _dead_sent[i]:
			_dead_sent[i] = out[i]
			for m: ShaderMaterial in _fronts:
				m.set_shader_parameter("dead%d" % i, out[i])


# ---------------------------------------------------------------- mist

func _build_mist() -> void:
	var shader: Shader = load("res://shaders/mist.gdshader")
	for i in MIST_N:
		var q := QuadMesh.new()
		var m := ShaderMaterial.new()
		m.shader = shader
		m.set_shader_parameter("seed", float(i) * 3.7 + 1.0)
		var mi := MeshInstance3D.new()
		mi.mesh = q
		mi.material_override = m
		mi.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_OFF
		add_child(mi)
		_mist.append({"n": mi, "m": m, "key": ""})


func _place_mist() -> void:
	var torch: bool = game.player.torch.visible and not game.cine.playing
	var amount := 0.6 + 0.6 * dread
	if not _in_hall:
		for e: Dictionary in _mist:
			(e["n"] as Node3D).visible = false
			e["key"] = ""
		return
	# every place a slice could stand near here, nearest first
	var cands: Array = []
	for id: String in kit.halls:
		for a in Kit.AISLES:
			var cx: float = kit.aisle_x(id, a)
			if absf(cx - _eye.x) > 3.2:
				continue
			var top: float = int(kit.halls[id]["racks"][a]) * Kit.RACK_W
			var k0 := int(floor((_eye.z - 16.0) / 3.1))
			for k in range(k0, k0 + 11):
				var z := 1.55 + k * 3.1
				if z < 0.3 or z > top - 0.3 or (z > Kit.GAP_Z0 - 0.4 and z < Kit.GAP_Z1 + 0.4):
					continue
				cands.append({"key": "%s%d:%d" % [id, a, k], "p": Vector3(cx, 1.3, z), "size": Vector2(2.24, 2.6), "turn": 0.0, "edge": 0.0, "hall": id, "a": a})
	for cz: Array in [[-Kit.END_PAD * 0.5, Kit.END_PAD], [(Kit.GAP_Z0 + Kit.GAP_Z1) * 0.5, Kit.GAP_Z1 - Kit.GAP_Z0], [Kit.AISLE_LEN + Kit.SOUTH_PAD * 0.5, Kit.SOUTH_PAD]]:
		if absf(_eye.z - float(cz[0])) > float(cz[1]) * 0.5 + 2.5:
			continue
		var j0 := int(floor((_eye.x - 15.0) / 2.72))
		for j in range(j0, j0 + 12):
			var x := j * 2.72 + 1.36
			if not (kit.rooms["hall_a"].rect.grow(-0.3).has_point(Vector2(x, cz[0])) or kit.rooms["hall_b"].rect.grow(-0.3).has_point(Vector2(x, cz[0]))):
				continue
			cands.append({"key": "x%d:%d" % [int(cz[0]), j], "p": Vector3(x, 1.3, cz[0]), "size": Vector2(cz[1], 2.6), "turn": PI * 0.5, "edge": 1.0, "hall": "", "a": 0})
	for c: Dictionary in cands:
		var to: Vector3 = (c["p"] as Vector3) - _eye
		c["score"] = to.length() + (5.0 if to.dot(_fwd) < 0.0 else 0.0)
	cands.sort_custom(func(p: Dictionary, q: Dictionary) -> bool: return float(p["score"]) < float(q["score"]))
	var want := {}
	for i in mini(MIST_N, cands.size()):
		want[cands[i]["key"]] = cands[i]
	var free: Array = []
	for e: Dictionary in _mist:
		if want.has(e["key"]):
			want.erase(e["key"])
		else:
			free.append(e)
	for key: String in want:
		if free.is_empty():
			break
		var e: Dictionary = free.pop_back()
		var c: Dictionary = want[key]
		e["key"] = key
		e["hall"] = c["hall"]
		e["a"] = c["a"]
		var n: MeshInstance3D = e["n"]
		(n.mesh as QuadMesh).size = c["size"]
		n.global_transform = Transform3D(Basis(Vector3.UP, c["turn"]), c["p"])
		(e["m"] as ShaderMaterial).set_shader_parameter("size", c["size"])
		(e["m"] as ShaderMaterial).set_shader_parameter("edge", c["edge"])
	for e: Dictionary in free:
		e["key"] = ""
	for e: Dictionary in _mist:
		var n: MeshInstance3D = e["n"]
		n.visible = e["key"] != ""
		if not n.visible:
			continue
		var m: ShaderMaterial = e["m"]
		m.set_shader_parameter("torch", 1.0 if torch else 0.0)
		m.set_shader_parameter("amount", amount)
		m.set_shader_parameter("lit", _light_at(String(e["hall"]), int(e["a"]), n.global_position))


## Roughly how much strip light reaches a point: 1 under a working tube, a little in the dark.
func _light_at(hall: String, a: int, p: Vector3) -> float:
	if hall == "":
		return 0.75 if kit.rooms[_room].lit else 0.22
	var best := 0.16
	for s: Dictionary in kit.halls[hall]["strips"][a]:
		if s["on"] and not s["out"]:
			best = maxf(best, float(s["gain"]) * clampf(1.25 - absf(float(s["z"]) - p.z) / 4.5, 0.0, 1.0))
	return best


# ---------------------------------------------------------------- cold air from the floor

func _build_steam(rng: RandomNumberGenerator) -> void:
	var shader: Shader = load("res://shaders/steam.gdshader")
	for i in STEAM_N:
		var q := QuadMesh.new()
		q.size = Vector2(0.7, 1.7)
		q.center_offset = Vector3(0, 0.85, 0)
		var m := ShaderMaterial.new()
		m.shader = shader
		var mi := MeshInstance3D.new()
		mi.mesh = q
		mi.material_override = m
		mi.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_OFF
		add_child(mi)
		_steam.append({"n": mi, "m": m, "slot": -1})
	# perforated tiles that leak, a few to an aisle, and the pipework in the chiller plant
	for id: String in kit.halls:
		for a in Kit.AISLES:
			var top: float = int(kit.halls[id]["racks"][a]) * Kit.RACK_W
			var z := rng.randf_range(4.0, 9.0)
			while z < top - 2.0:
				if z < Kit.GAP_Z0 - 1.0 or z > Kit.GAP_Z1 + 1.0:
					_steam_slots.append({"p": Vector3(kit.aisle_x(id, a) + rng.randf_range(-0.2, 0.2), 0.0, z), "hall": id, "a": a, "seed": rng.randf() * 20.0})
				z += rng.randf_range(14.0, 24.0)
	var dx := Kit.CH_DX
	for p: Vector3 in [Vector3(28.5 + dx, 2.5, 1.2), Vector3(28.5 + dx, 2.5, 6.6), Vector3(32.4 + dx, 2.6, 8.9), Vector3(33.0 + dx, 0.05, 2.0)]:
		_steam_slots.append({"p": p, "hall": "", "a": 0, "seed": rng.randf() * 20.0})


func _place_steam() -> void:
	var torch: bool = game.player.torch.visible and not game.cine.playing
	var idx: Array = []
	for i in _steam_slots.size():
		var d: float = (_steam_slots[i]["p"] as Vector3).distance_to(_eye)
		if d < 24.0 and (_in_hall or _room == "chillers" or game.loading):
			idx.append([d, i])
	idx.sort_custom(func(p: Array, q: Array) -> bool: return p[0] < q[0])
	var want := {}
	for k in mini(STEAM_N, idx.size()):
		want[idx[k][1]] = true
	var free: Array = []
	for e: Dictionary in _steam:
		if want.has(e["slot"]):
			want.erase(e["slot"])
		else:
			e["slot"] = -1
			free.append(e)
	for i: int in want:
		if free.is_empty():
			break
		var e: Dictionary = free.pop_back()
		e["slot"] = i
		(e["n"] as Node3D).global_position = _steam_slots[i]["p"]
		(e["m"] as ShaderMaterial).set_shader_parameter("seed", _steam_slots[i]["seed"])
	var hiss_at := Vector3.ZERO
	var hiss_d := 9.0
	for e: Dictionary in _steam:
		var n: Node3D = e["n"]
		n.visible = int(e["slot"]) >= 0
		if not n.visible:
			continue
		var sl: Dictionary = _steam_slots[e["slot"]]
		var m: ShaderMaterial = e["m"]
		m.set_shader_parameter("torch", 1.0 if torch else 0.0)
		m.set_shader_parameter("amount", 0.6 + 0.5 * dread)
		var lit := 0.8 if sl["hall"] == "" else _light_at(sl["hall"], sl["a"], sl["p"])
		if sl["hall"] == "" and _room != "" and not kit.rooms[_room].lit:
			lit = 0.2
		m.set_shader_parameter("lit", lit)
		var d: float = (sl["p"] as Vector3).distance_to(_eye)
		if d < hiss_d:
			hiss_d = d
			hiss_at = sl["p"]
	if hiss_d < 9.0 and not game.sound.silenced:
		_hiss.global_position = hiss_at + Vector3(0, 0.2, 0)
		if not _hiss.playing:
			_hiss.play()
	elif _hiss.playing:
		_hiss.stop()


# ---------------------------------------------------------------- hanging cables

func _build_cables() -> void:
	var shader: Shader = load("res://shaders/cable.gdshader")
	for i in CABLE_N:
		var root := Node3D.new()
		add_child(root)
		var m := ShaderMaterial.new()
		m.shader = shader
		var parts: Array = []
		for k in 2:
			var b := BoxMesh.new()
			b.size = Vector3(0.07, 1.0, 0.07)
			b.subdivide_height = 5
			var mi := MeshInstance3D.new()
			mi.mesh = b
			mi.material_override = m
			root.add_child(mi)
			parts.append(mi)
		_cables.append({"n": root, "mat": m, "parts": parts, "key": -1, "amp": 0.012})


## Where cable hangs: fixed places worked out from the aisle and how far along it you are.
func _cable_slot(hall: String, a: int, k: int) -> Dictionary:
	var n := float(k) * 13.7 + float(a) * 5.3 + (100.0 if hall == "b" else 0.0)
	if _h(n) < 0.45:
		return {}
	var z := 3.0 + k * 4.6 + _h(n + 1.0) * 2.0
	var top: float = int(kit.halls[hall]["racks"][a]) * Kit.RACK_W
	if z > top - 1.0 or (z > Kit.GAP_Z0 - 0.5 and z < Kit.GAP_Z1 + 0.5) or (absi(a - Kit.MID) <= 1 and z < 9.0):
		return {}
	var side := -1.0 if _h(n + 2.0) < 0.5 else 1.0
	return {"p": Vector3(kit.aisle_x(hall, a) + side * 0.26, 2.86, z), "drop": 0.45 + 0.6 * _h(n + 3.0), "ph": _h(n + 4.0) * 30.0}


func _place_cables() -> void:
	if not _in_hall or _aisle.is_empty() or float(_aisle["dx"]) > 3.0:
		for c: Dictionary in _cables:
			(c["n"] as Node3D).visible = false
			c["key"] = -1
		return
	var hall: String = _aisle["hall"]
	var a: int = _aisle["a"]
	var k0 := int(floor((_eye.z - 3.0) / 4.6))
	var want := {}
	var order: Array = []
	for k in range(k0 - 4, k0 + 6):
		if k < 0:
			continue
		var sl := _cable_slot(hall, a, k)
		if not sl.is_empty():
			order.append([absf((sl["p"] as Vector3).z - _eye.z), k, sl])
	order.sort_custom(func(p: Array, q: Array) -> bool: return p[0] < q[0])
	for i in mini(CABLE_N, order.size()):
		want[a * 1000 + int(order[i][1]) + (100000 if hall == "b" else 0)] = order[i][2]
	var free: Array = []
	for c: Dictionary in _cables:
		if want.has(c["key"]):
			want.erase(c["key"])
		else:
			c["key"] = -1
			free.append(c)
	for key: int in want:
		if free.is_empty():
			break
		var c: Dictionary = free.pop_back()
		var sl: Dictionary = want[key]
		c["key"] = key
		c["amp"] = 0.012
		var root: Node3D = c["n"]
		root.global_position = sl["p"]
		var m: ShaderMaterial = c["mat"]
		m.set_shader_parameter("phase", sl["ph"])
		m.set_shader_parameter("amp", 0.012)
		for i in 2:
			var mi: MeshInstance3D = c["parts"][i]
			var drop: float = float(sl["drop"]) * (1.0 if i == 0 else 0.62)
			(mi.mesh as BoxMesh).size = Vector3(0.07, drop, 0.07)
			mi.position = Vector3(0.0 if i == 0 else 0.09, -drop * 0.5, 0.0 if i == 0 else 0.05)
			mi.layers = _layers(hall, a)
		m.set_shader_parameter("drop", sl["drop"])
	for c: Dictionary in _cables:
		(c["n"] as Node3D).visible = int(c["key"]) >= 0


## Something went past: the cables near `p` swing.
func stir(p: Vector3, reach := 6.0) -> void:
	for c: Dictionary in _cables:
		if int(c["key"]) >= 0 and (c["n"] as Node3D).global_position.distance_to(p) < reach:
			c["amp"] = 0.22
			(c["mat"] as ShaderMaterial).set_shader_parameter("amp", 0.22)


# ---------------------------------------------------------------- rack doors

func _build_doors() -> void:
	for i in DOOR_N:
		var hinge := Node3D.new()
		add_child(hinge)
		var b := BoxMesh.new()
		b.size = Vector3(0.03, Kit.RACK_H - 0.06, 0.6)
		var mi := MeshInstance3D.new()
		mi.mesh = b
		mi.material_override = kit._m("panel")
		mi.position = Vector3(0, Kit.RACK_H * 0.5, -0.3)
		hinge.add_child(mi)
		_doors.append({"n": hinge, "mesh": mi, "key": -1, "side": 1.0})


func _door_slot(hall: String, a: int, k: int) -> Dictionary:
	var n := float(k) * 7.9 + float(a) * 3.1 + (50.0 if hall == "b" else 0.0)
	var i := 15 + k * 17 + int(_h(n) * 6.0)
	if i >= int(kit.halls[hall]["racks"][a]) - 2 or (i >= Kit.GAP0 - 2 and i <= Kit.GAP1 + 2):
		return {}
	var side := -1.0 if _h(n + 1.0) < 0.5 else 1.0
	return {"p": Vector3(kit.aisle_x(hall, a) + side * (Kit.FRONT_X - 0.012), 0.0, (i + 1.0) * Kit.RACK_W), "side": side}


func _place_doors() -> void:
	if not _in_hall or _aisle.is_empty() or float(_aisle["dx"]) > 3.0:
		for d: Dictionary in _doors:
			(d["n"] as Node3D).visible = false
			d["key"] = -1
		return
	var hall: String = _aisle["hall"]
	var a: int = _aisle["a"]
	var order: Array = []
	for k in 4:
		var sl := _door_slot(hall, a, k)
		if not sl.is_empty():
			order.append([absf((sl["p"] as Vector3).z - _eye.z), k, sl])
	order.sort_custom(func(p: Array, q: Array) -> bool: return p[0] < q[0])
	var want := {}
	for i in mini(DOOR_N, order.size()):
		want[a * 100 + int(order[i][1]) + (10000 if hall == "b" else 0)] = order[i][2]
	var free: Array = []
	for d: Dictionary in _doors:
		if want.has(d["key"]):
			want.erase(d["key"])
		else:
			d["key"] = -1
			free.append(d)
	for key: int in want:
		if free.is_empty():
			break
		var d: Dictionary = free.pop_back()
		var sl: Dictionary = want[key]
		# only ever swapped in where you are not looking
		if _sees(sl["p"] + Vector3(0, 1.2, 0), 0.3, 22.0) and game.started:
			free.append(d)
			continue
		d["key"] = key
		d["side"] = sl["side"]
		(d["n"] as Node3D).global_position = sl["p"]
		(d["mesh"] as MeshInstance3D).layers = _layers(hall, a)
		if not _door_state.has(key):
			_door_state[key] = 0.12 + 0.3 * _h(float(key))
		(d["n"] as Node3D).rotation.y = float(_door_state[key]) * float(sl["side"])
	for d: Dictionary in _doors:
		(d["n"] as Node3D).visible = int(d["key"]) >= 0


## A door you are not looking at is somewhere else when you look again.
func _run_doors(delta: float) -> void:
	_door_t -= delta * (0.5 + dread)
	if _door_t > 0.0:
		return
	_door_t = randf_range(5.0, 14.0)
	for d: Dictionary in _doors:
		if int(d["key"]) < 0:
			continue
		var n: Node3D = d["n"]
		var at := n.global_position + Vector3(0, 1.2, 0)
		if _sees(at, 0.2, 40.0) or at.distance_to(_eye) < 1.6:
			continue
		var ang := randf_range(0.1, 1.45)
		if absf(ang - float(_door_state[d["key"]])) < 0.3:
			continue
		_door_state[d["key"]] = ang
		n.rotation.y = ang * float(d["side"])
		if at.distance_to(_eye) < 12.0:
			play_at("creak", at, -9.0, randf_range(0.8, 1.1), 3.0)
		return


# ---------------------------------------------------------------- emergency red

func _build_reds() -> void:
	_red_mat = kit.glow_mat(Color(1.0, 0.1, 0.05), 0.0)
	var box := BoxMesh.new()
	box.size = Vector3(0.22, 0.09, 0.07)
	box.material = _red_mat
	var ts: Array[Transform3D] = []
	for id: String in kit.halls:
		for a in Kit.AISLES:
			var cx: float = kit.aisle_x(id, a)
			var top: float = int(kit.halls[id]["racks"][a]) * Kit.RACK_W
			for p: Vector3 in [Vector3(cx, 2.22, -0.14), Vector3(cx, 2.78, (Kit.GAP_Z0 + Kit.GAP_Z1) * 0.5), Vector3(cx, 2.22, top + 0.14)]:
				if id == "b" and a == Kit.AISLES - 1 and p.z > 30.0:
					continue
				ts.append(Transform3D(Basis(), p))
				_red_slots.append(p)
	var mm := MultiMesh.new()
	mm.transform_format = MultiMesh.TRANSFORM_3D
	mm.mesh = box
	mm.instance_count = ts.size()
	for i in ts.size():
		mm.set_instance_transform(i, ts[i])
	var mmi := MultiMeshInstance3D.new()
	mmi.multimesh = mm
	add_child(mmi)
	for i in RED_N:
		var l := OmniLight3D.new()
		l.light_color = Color(1.0, 0.09, 0.04)
		l.omni_range = 6.5
		l.omni_attenuation = 1.2
		l.light_specular = 0.4
		l.light_cull_mask = 0xFF
		l.visible = false
		add_child(l)
		_reds.append({"l": l, "slot": -1})


func _place_reds() -> void:
	var level := _red_level()
	if level <= 0.01:
		for r: Dictionary in _reds:
			(r["l"] as Node3D).visible = false
			r["slot"] = -1
		return
	var idx: Array = []
	for i in _red_slots.size():
		var d: float = (_red_slots[i] as Vector3).distance_to(_eye)
		if d < 30.0:
			idx.append([d, i])
	idx.sort_custom(func(p: Array, q: Array) -> bool: return p[0] < q[0])
	var want := {}
	for k in mini(RED_N, idx.size()):
		want[idx[k][1]] = true
	var free: Array = []
	for r: Dictionary in _reds:
		if want.has(r["slot"]):
			want.erase(r["slot"])
		else:
			r["slot"] = -1
			free.append(r)
	for i: int in want:
		if free.is_empty():
			break
		var r: Dictionary = free.pop_back()
		r["slot"] = i
		(r["l"] as Node3D).global_position = (_red_slots[i] as Vector3) + Vector3(0, -0.25, 0)
	for r: Dictionary in _reds:
		var l: OmniLight3D = r["l"]
		l.visible = int(r["slot"]) >= 0
		if l.visible:
			var d := l.global_position.distance_to(_eye)
			l.light_energy = 2.4 * level * clampf((26.0 - d) / 6.0, 0.0, 1.0)


# ---------------------------------------------------------------- sound with a place

func _build_sound() -> void:
	for i in HUM_N:
		var p := _player3d(2.6, 15.0)
		p.stream = game.sound.stream("fan%d" % (i % 2), true)
		p.volume_db = -60.0
		_hums.append({"p": p, "key": -1, "lv": 0.0, "at": Vector3.ZERO})
	for i in SHOT_N:
		_shots.append(_player3d(5.0, 60.0))
	_buzz = _player3d(2.0, 14.0)
	_buzz.stream = game.sound.stream("buzz", true)
	_hiss = _player3d(1.6, 9.0)
	_hiss.stream = game.sound.stream("hiss", true)
	_hiss.volume_db = -15.0


func _player3d(unit: float, far: float) -> AudioStreamPlayer3D:
	var p := AudioStreamPlayer3D.new()
	p.unit_size = unit
	p.max_distance = far
	p.attenuation_model = AudioStreamPlayer3D.ATTENUATION_INVERSE_DISTANCE
	p.panning_strength = 1.4
	add_child(p)
	return p


## A one-off sound at a place in the building.
func play_at(name: String, at: Vector3, db := 0.0, pitch := 1.0, unit := 5.0) -> void:
	var st: AudioStream = game.sound.stream(name)
	if st == null:
		return
	var p := _shots[_shot_i]
	_shot_i = (_shot_i + 1) % SHOT_N
	p.stream = st
	p.unit_size = unit
	p.volume_db = db
	p.pitch_scale = pitch
	p.global_position = at
	p.play()


## The four banks of fans nearest you. One that stands among dead racks is silent.
func _place_hums() -> void:
	if not _in_hall or _aisle.is_empty():
		for e: Dictionary in _hums:
			e["key"] = -1
		return
	var order: Array = []
	for id: String in kit.halls:
		for a in Kit.AISLES:
			var cx: float = kit.aisle_x(id, a)
			if absf(cx - _eye.x) > 7.0:
				continue
			for side: float in [-1.0, 1.0]:
				for k in 8:
					var z := 3.1 + k * 6.2
					if z > int(kit.halls[id]["racks"][a]) * Kit.RACK_W or (z > Kit.GAP_Z0 and z < Kit.GAP_Z1):
						continue
					var p := Vector3(cx + side * Kit.ROW_X, 1.3, z)
					order.append([p.distance_to(_eye), (a * 2 + (1 if side > 0.0 else 0)) * 10 + k + (1000 if id == "b" else 0), p])
	order.sort_custom(func(p: Array, q: Array) -> bool: return p[0] < q[0])
	var want := {}
	for i in mini(HUM_N, order.size()):
		want[order[i][1]] = order[i][2]
	var free: Array = []
	for e: Dictionary in _hums:
		if want.has(e["key"]):
			want.erase(e["key"])
		else:
			free.append(e)
	for key: int in want:
		if free.is_empty():
			break
		var e: Dictionary = free.pop_back()
		e["key"] = key
		e["at"] = want[key]
		e["lv"] = 0.0
		var p: AudioStreamPlayer3D = e["p"]
		p.stop()
		p.global_position = want[key]
		p.pitch_scale = 0.9 + 0.2 * _h(float(key))


func _run_hums(delta: float) -> void:
	var power: float = 0.0 if game.sound.silenced else (1.0 - float(game.sound.duck))
	for e: Dictionary in _hums:
		var p: AudioStreamPlayer3D = e["p"]
		var want := 0.0
		if int(e["key"]) >= 0 and _in_hall:
			var at: Vector3 = e["at"]
			want = power * (1.0 - deadness(Vector2(at.x, at.z)))
		e["lv"] = move_toward(float(e["lv"]), want, delta * 1.5)
		if float(e["lv"]) <= 0.002:
			if p.playing:
				p.stop()
			continue
		if not p.playing:
			p.play(_h(float(e["key"])) * 4.0)
		p.volume_db = -8.0 + linear_to_db(float(e["lv"]))


## Relays, a long way off, in ones and threes.
func _run_relays(delta: float) -> void:
	if not _in_hall or game.sound.silenced:
		return
	_relay_t -= delta
	if _relay_t > 0.0:
		return
	_relay_t = randf_range(5.0, 16.0) / (0.7 + dread)
	var ang := randf() * TAU
	var at := _eye + Vector3(cos(ang), 0.0, sin(ang)) * randf_range(11.0, 32.0)
	var r: Rect2 = kit.rooms["hall_a"].rect.merge(kit.rooms["hall_b"].rect)
	at.x = clampf(at.x, r.position.x + 1.0, r.end.x - 1.0)
	at.z = clampf(at.z, r.position.y + 1.0, r.end.y - 1.0)
	at.y = randf_range(0.4, 2.2)
	var n := 1 + randi() % 4
	for i in n:
		play_at("relay", at, -5.0, randf_range(0.85, 1.15), 9.0)
		await get_tree().create_timer(randf_range(0.07, 0.22)).timeout


# ---------------------------------------------------------------- footsteps that are not yours

## Called on each of your footsteps.
func on_step(_perforated: bool) -> void:
	if _pacer.is_empty():
		return
	_pacer["owed"] = int(_pacer["owed"]) + 1
	_pacer["quiet"] = 0.0


## Someone keeps pace with you behind the racks. The LEDs go out where it is.
func _run_pacer(delta: float) -> void:
	if _pacer.is_empty():
		_pacer_wait -= delta * (0.4 + 1.3 * dread)
		if _pacer_wait <= 0.0 and _in_aisle() and _walk_t > 3.0 and _watch == 0:
			var dir := signf(_move_dir.z) if absf(_move_dir.z) > 0.5 else 0.0
			if dir != 0.0:
				var side := -1.0 if randf() < 0.5 else 1.0
				_pacer = {"x": float(_aisle["x"]) + side * 1.09, "sx": float(_aisle["x"]) + side * Kit.AISLE_PITCH * 0.5,
					"z": _eye.z - dir * 8.0, "dir": dir, "owed": 0, "quiet": 0.0, "wait": 0.0, "extra": 1 + randi() % 2, "fade": 1.0}
				_pacer_wait = randf_range(70.0, 150.0)
		return
	var pc: Dictionary = _pacer
	pc["quiet"] = float(pc["quiet"]) + delta
	pc["wait"] = float(pc["wait"]) - delta
	var gone: bool = not _in_hall or absf(_eye.x - float(pc["sx"])) > 4.5
	if float(pc["quiet"]) > 0.95 and int(pc["extra"]) > 0 and int(pc["owed"]) == 0 and not gone:
		# you stopped. It takes one more.
		pc["owed"] = 1
		pc["extra"] = int(pc["extra"]) - 1
		pc["wait"] = randf_range(0.0, 0.25)
		pc["quiet"] = 0.3
	if int(pc["owed"]) > 0 and float(pc["wait"]) <= 0.0:
		pc["owed"] = int(pc["owed"]) - 1
		pc["wait"] = 0.16
		var ahead := (float(pc["z"]) - _eye.z) * float(pc["dir"])
		if ahead < 0.4:
			pc["z"] = float(pc["z"]) + float(pc["dir"]) * 0.92
		play_at("step_p%d" % (randi() % 3), Vector3(pc["sx"], 0.1, pc["z"]), -7.0, randf_range(0.78, 0.86), 3.5)
	if gone or (float(pc["quiet"]) > 2.6 and int(pc["extra"]) <= 0):
		pc["fade"] = float(pc["fade"]) - delta * 0.7
	_dyn = Vector4(pc["x"], pc["z"], 1.25, clampf(float(pc["fade"]), 0.0, 1.0))
	if float(pc["fade"]) <= 0.0:
		_dyn = Vector4(0, 0, 1, 0)
		_pacer = {}


## You stop, and there is one step more from where you came.
func _run_echo(delta: float) -> void:
	_echo_wait -= delta
	if _echo_wait > 0.0 or not _pacer.is_empty() or _room == "" or _room in ["security", "mantrap", "dock"]:
		return
	if _walk_t > 5.0 and _still_t > 0.0 and _still_t < 0.1:
		_echo_wait = randf_range(35.0, 90.0)
		if randf() < 0.15 + 0.45 * dread:
			var at := _eye - _move_dir * randf_range(5.0, 7.5)
			at.y = _eye.y - 1.5
			await get_tree().create_timer(0.42).timeout
			play_at("step_s%d" % (randi() % 5), at, -9.0, 0.9, 3.5)
			if randf() < 0.4:
				await get_tree().create_timer(0.5).timeout
				play_at("step_s%d" % (randi() % 5), at + _move_dir * 0.7, -12.0, 0.92, 3.5)


# ---------------------------------------------------------------- someone at the end of the aisle

func _build_watcher() -> void:
	_watcher = Node3D.new()
	var black := StandardMaterial3D.new()
	black.shading_mode = BaseMaterial3D.SHADING_MODE_UNSHADED
	black.albedo_color = Color(0, 0, 0)
	black.disable_fog = true
	var body := CapsuleMesh.new()
	body.radius = 0.19
	body.height = 1.85
	var b := MeshInstance3D.new()
	b.mesh = body
	b.material_override = black
	b.position.y = 0.93
	_watcher.add_child(b)
	var head := SphereMesh.new()
	head.radius = 0.13
	head.height = 0.3
	var hd := MeshInstance3D.new()
	hd.mesh = head
	hd.material_override = black
	hd.position.y = 2.0
	_watcher.add_child(hd)
	for s: float in [-1.0, 1.0]:
		var arm := CapsuleMesh.new()
		arm.radius = 0.055
		arm.height = 1.0
		var am := MeshInstance3D.new()
		am.mesh = arm
		am.material_override = black
		am.position = Vector3(s * 0.26, 1.2, 0)
		_watcher.add_child(am)
	Haze.attach(_watcher)
	_watcher.visible = false
	add_child(_watcher)


func show_watcher(at: Vector3) -> void:
	_watcher.global_position = at
	_watcher.visible = true
	_watch = 1
	_watch_seen = 0.0
	_watch_t = 30.0


func _hide_watcher(noticed: bool) -> void:
	if noticed:
		stir(_watcher.global_position + Vector3(0, 2.5, 0), 9.0)
	_watcher.visible = false
	_watch = 0
	_watch_t = randf_range(80.0, 200.0) / (0.5 + 1.2 * dread)


## It stands where you are not looking. Once you have seen it, looking away is enough.
func _run_watcher(delta: float) -> void:
	var s: Node = game.story
	var allowed: bool = _in_hall and s.act >= 1 and dread > 0.12 and not (s.act >= 4 and _room == "hall_b")
	if _watch == 0:
		_watch_t -= delta
		if _watch_t > 0.0 or not allowed or not _pacer.is_empty():
			return
		# the far mouth of this aisle, or the cross aisle, whichever is behind you
		var spots: Array = []
		if _in_aisle():
			var x: float = _aisle["x"]
			for z: float in [-1.2, (Kit.GAP_Z0 + Kit.GAP_Z1) * 0.5, float(_aisle["len"]) + 1.2]:
				spots.append(Vector3(x, 0.0, z))
		else:
			for k: float in [-4.0, -3.0, 3.0, 4.0]:
				spots.append(Vector3(_eye.x + k * Kit.AISLE_PITCH, 0.0, _eye.z))
		spots.shuffle()
		var hall_rect: Rect2 = kit.rooms["hall_a"].rect.merge(kit.rooms["hall_b"].rect).grow(-1.0)
		for p: Vector3 in spots:
			var d := p.distance_to(Vector3(_eye.x, 0.0, _eye.z))
			if d < 13.0 or d > 30.0 or _sees(p + Vector3(0, 1.4, 0), 0.15, 60.0) or not hall_rect.has_point(Vector2(p.x, p.z)):
				continue
			if s.act >= 4 and kit.rooms["hall_b"].rect.has_point(Vector2(p.x, p.z)):
				continue
			show_watcher(p)
			return
		_watch_t = 6.0
		return
	var at := _watcher.global_position + Vector3(0, 1.4, 0)
	var d := at.distance_to(_eye)
	_watcher.rotation.y = atan2(_eye.x - at.x, _eye.z - at.z)
	_watch_t -= delta
	var in_view := _sees(at, 0.72, 40.0)
	if _watch == 1:
		if in_view and _clear_to(at):
			_watch_seen += delta
			if _watch_seen > 0.3:
				_watch = 2
				game.sound.play("stall", -16.0, 0.7)
		if _watch_t <= 0.0 and not _sees(at, 0.3, 60.0):
			_hide_watcher(false)
		elif d < 8.0 or not allowed:
			if in_view:
				_blink_away()
			else:
				_hide_watcher(false)
	elif not _sees(at, 0.45, 60.0) or not allowed:
		_hide_watcher(true)
	elif d < 9.5:
		_blink_away()


## Too close to stay: every light near it drops for a moment, and it is not there after.
func _blink_away() -> void:
	var at := _watcher.global_position
	_hide_watcher(true)
	_dyn = Vector4(at.x, at.z, 4.0, 1.0)
	play_at("tick", at + Vector3(0, 2.8, 0), -2.0, 0.7, 6.0)
	for s: Dictionary in _strips:
		if s["on"] and not s["out"] and not s.has("busy") and absf(float(s["x"]) - at.x) < 3.0 and absf(float(s["z"]) - at.z) < 7.0:
			s["zone_t"] = _t + randf_range(4.0, 9.0)
			kit.strip_out(s["hall"], s, true)
	await get_tree().create_timer(2.5).timeout
	if _pacer.is_empty():
		_dyn = Vector4(0, 0, 1, 0)


func _clear_to(at: Vector3) -> bool:
	var q := PhysicsRayQueryParameters3D.create(_eye, at, 1)
	q.exclude = [game.player.get_rid()]
	return get_world_3d().direct_space_state.intersect_ray(q).is_empty()
