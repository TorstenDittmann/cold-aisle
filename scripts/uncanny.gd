extends Node3D
## Things that should not be there. Never a jump: nothing moves at you and nothing makes a
## noise. Something is in the view that was not a moment ago, and when the lights catch, or
## when you look away and back, it is not. One at a time, minutes apart, more often and
## nearer as the night goes on.
##
##   chair     an office chair standing in the cold aisle ahead, turned to face you
##   below     someone standing in the reflection in the floor, and nobody above it
##   corridor  a figure at the far end of the corridor, between two flickers of the lamps
##   prints    bare wet footprints that cross the aisle in front of you and stop at a rack
##   screen    on the camera wall, one feed has someone standing in it until it next redraws
##   desk      the chair at the security desk has turned to face the door while you were out

const Kit := preload("res://scripts/build.gd")
const Haze := preload("res://scripts/haze.gd")
const MOMENTS := ["chair", "below", "corridor", "prints"]
## Where someone can stand in front of a camera: CAM 02 corridor, 05 UPS room, 01 dock.
const ON_CAMERA := [Vector3(-2.5, 0, -4.3), Vector3(22.6, 0, -8.6), Vector3(-5.4, 0, -8.6)]

var atmos: Node3D
var game: Node
var kit: RefCounted
var force := ""           # tests: start this one as soon as it can

var _wait := 70.0
var _now := ""
var _age := 0.0
var _seen := 0.0
var _going := false
var _count := {}
var _last := ""
var _hall := ""
var _chair: Node3D
var _figure: Node3D
var _below: Node3D
var _prints: Node3D
var _print_mat: ShaderMaterial
var _away_t := 0.0
var _screen_t := 0.0
var _screened := false
var force_spot := -1   # tests


func setup(a: Node3D) -> void:
	atmos = a
	game = a.game
	kit = a.kit
	_chair = _build_chair()
	_figure = atmos._watcher.duplicate()
	_figure.get_node("Haze").free()   # a copy of the card would not be in the shared list
	Haze.attach(_figure)
	add_child(_figure)
	_below = atmos._watcher.duplicate()
	_below.get_node("Haze").free()   # a reflection does not bend the air
	# a reflection is as bright as the person it is of: grey, where the watcher is black
	var pale := StandardMaterial3D.new()
	pale.shading_mode = BaseMaterial3D.SHADING_MODE_UNSHADED
	pale.albedo_color = Color(0.4, 0.5, 0.53)
	for c in _below.get_children():
		(c as MeshInstance3D).material_override = pale
	_below.scale = Vector3(1, -1, 1)   # it stands on the other side of the floor
	add_child(_below)
	_build_prints()
	for n: Node3D in [_chair, _figure, _below, _prints]:
		n.visible = false


func _box(parent: Node3D, pos: Vector3, size: Vector3, m: Material) -> MeshInstance3D:
	var mesh := BoxMesh.new()
	mesh.size = size
	var mi := MeshInstance3D.new()
	mi.mesh = mesh
	mi.material_override = m
	mi.position = pos
	parent.add_child(mi)
	return mi


func _build_chair() -> Node3D:
	var n := Node3D.new()
	var seat := StandardMaterial3D.new()
	seat.albedo_color = Color(0.05, 0.052, 0.06)
	seat.roughness = 0.85
	var steel := StandardMaterial3D.new()
	steel.albedo_color = Color(0.3, 0.31, 0.33)
	steel.roughness = 0.4
	steel.metallic = 0.7
	_box(n, Vector3(0, 0.47, 0), Vector3(0.48, 0.08, 0.46), seat)
	_box(n, Vector3(0, 0.82, -0.24), Vector3(0.44, 0.52, 0.06), seat).rotation.x = -0.12
	_box(n, Vector3(0, 0.6, -0.235), Vector3(0.05, 0.2, 0.03), steel)
	_box(n, Vector3(0, 0.24, 0), Vector3(0.06, 0.42, 0.06), steel)
	for s: float in [-1.0, 1.0]:
		_box(n, Vector3(s * 0.27, 0.66, 0.02), Vector3(0.05, 0.03, 0.3), seat)
		_box(n, Vector3(s * 0.27, 0.57, -0.08), Vector3(0.03, 0.18, 0.03), steel)
	for i in 5:
		var leg := _box(n, Vector3.ZERO, Vector3(0.05, 0.035, 0.3), steel)
		leg.rotation.y = TAU * i / 5.0
		leg.position = Vector3(sin(leg.rotation.y) * 0.15, 0.06, cos(leg.rotation.y) * 0.15)
		_box(n, Vector3(sin(leg.rotation.y) * 0.29, 0.025, cos(leg.rotation.y) * 0.29), Vector3(0.04, 0.05, 0.05), seat)
	add_child(n)
	return n


func _build_prints() -> void:
	_prints = Node3D.new()
	add_child(_prints)
	_print_mat = ShaderMaterial.new()
	_print_mat.shader = load("res://shaders/footprint.gdshader")
	_print_mat.render_priority = 2   # over the floor, which is itself see-through
	var quad := PlaneMesh.new()
	quad.size = Vector2(0.13, 0.28)
	for i in 9:
		var mi := MeshInstance3D.new()
		mi.mesh = quad
		mi.material_override = _print_mat
		mi.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_OFF
		_prints.add_child(mi)


func _layers(n: Node, layers: int) -> void:
	for c in n.get_children():
		if c is VisualInstance3D:
			(c as VisualInstance3D).layers = layers
		_layers(c, layers)


# ---------------------------------------------------------------- when

func run(delta: float) -> void:
	_run_desk(delta)
	if _now != "":
		_age += delta
		call("_run_" + _now, delta)
		return
	_wait -= delta
	if game.cctv.is_open and force in ["", "screen"]:
		# at the camera wall: a few seconds in, never twice in one sitting
		_screen_t += delta
		if _screen_t > 3.5 and _act() >= 2 and int(_count.get("screen", 0)) < 3 and not _screened:
			_screened = true
			force = "screen"
		elif _screened and _now == "":
			force = ""
	else:
		_screen_t = 0.0
		_screened = false
		if force == "screen":
			force = ""
	if _wait > 0.0 and force == "":
		return
	var order: Array = MOMENTS.duplicate()
	order.shuffle()
	if force != "":
		order = [force]
	for m: String in order:
		if m == _last and force == "":
			continue
		if call("_start_" + m):
			_now = m
			_last = m
			_age = 0.0
			_seen = 0.0
			_going = false
			_count[m] = int(_count.get(m, 0)) + 1
			force = ""
			return
	_wait = 4.0


func _end() -> void:
	for n: Node3D in [_chair, _figure, _below, _prints]:
		n.visible = false
	_now = ""
	_wait = randf_range(75.0, 150.0) / (0.55 + 1.3 * atmos.dread)


func _act() -> int:
	return int(game.story.act)


## The spot `ahead` metres down the aisle the player is standing in, the way they face, or
## INF if that is past the end of the row or in the cross aisle.
func _down_aisle(ahead: float) -> Vector3:
	if not atmos._in_aisle():
		return Vector3.INF
	var a: Dictionary = atmos._aisle
	var dir := signf(atmos._fwd.z)
	if absf(atmos._fwd.z) < 0.75:
		return Vector3.INF
	var z: float = atmos._eye.z + dir * ahead
	if z < 1.5 or z > float(a["len"]) - 1.5 or (z > Kit.GAP_Z0 - 1.0 and z < Kit.GAP_Z1 + 1.0):
		return Vector3.INF
	_hall = a["hall"]
	return Vector3(a["x"], 0.0, z)


## A spot between `near` and `far` metres down the aisle that has a working tube over it,
## so that what stands there can be seen. INF if there is none.
func _lit_spot(near: float, far: float) -> Vector3:
	if _down_aisle(near) == Vector3.INF:
		return Vector3.INF
	var a: Dictionary = atmos._aisle
	var dir := signf(atmos._fwd.z)
	var found: Array = []
	for s: Dictionary in kit.halls[_hall]["strips"][int(a["a"])]:
		var ahead: float = (float(s["z"]) - atmos._eye.z) * dir
		if s["on"] and not s["out"] and not s.has("busy") and ahead >= near and ahead <= far:
			found.append(ahead)
	if found.is_empty():
		return Vector3.INF
	return _down_aisle(found[randi() % found.size()] + randf_range(-0.6, 0.6))


## The tubes over `at` go out together, stutter, and catch again a second or so later.
func _flick(at: Vector3, secs := 0.9) -> void:
	atmos.play_at("tick", at + Vector3(0, 2.8, 0), -6.0, 0.8, 6.0)
	for s: Dictionary in atmos._strips:
		if s["on"] and not s["out"] and not s.has("busy") and absf(float(s["x"]) - at.x) < 3.0 and absf(float(s["z"]) - at.z) < 8.0:
			s["zone_t"] = atmos._t + secs
			kit.strip_out(s["hall"], s, true)


## Swap what is there while the lights are down.
func _in_the_dark(at: Vector3, change: Callable) -> void:
	_going = true
	_flick(at)
	await get_tree().create_timer(0.14).timeout
	change.call()


# ---------------------------------------------------------------- the chair in the aisle

func _start_chair() -> bool:
	if _act() < 2 or int(_count.get("chair", 0)) >= 3:
		return false
	var at := _lit_spot(9.0, 17.0)
	var relit := false
	if at == Vector3.INF:
		# nothing is lit down there: then one tube comes back on, and the chair is under it
		at = _down_aisle(randf_range(10.0, 15.0))
		if at == Vector3.INF:
			return false
		var best: Dictionary = {}
		for s: Dictionary in kit.halls[_hall]["strips"][int(atmos._aisle["a"])]:
			if s["on"] and not s.has("busy") and not s.has("dead") and absf(float(s["z"]) - at.z) < 1.6:
				best = s
		if best.is_empty():
			return false
		best["life"] = 1.0
		best["zone_t"] = 0.0
		at.z = float(best["z"])
		relit = true
	_chair.position = at + Vector3(randf_range(-0.2, 0.2), 0, 0)
	_chair.rotation.y = atan2(atmos._eye.x - at.x, atmos._eye.z - at.z) + randf_range(-0.15, 0.15)
	_layers(_chair, atmos._layers(_hall, int(atmos._aisle["a"])))
	if relit:
		_chair.visible = true
	else:
		_in_the_dark(at, func() -> void:
			_chair.visible = true
			_going = false)
	return true


func _run_chair(delta: float) -> void:
	if _going:
		return
	var at := _chair.position + Vector3(0, 0.7, 0)
	var d := at.distance_to(atmos._eye)
	if atmos._sees(at, 0.9, 30.0):
		_seen += delta
	elif _seen > 0.5 and not atmos._sees(at, 0.2, 60.0):
		_end()   # you looked away
		return
	if d < 7.0 or _seen > 4.0 or _age > 45.0 or not atmos._in_hall:
		if atmos._sees(at, 0.3, 60.0):
			_in_the_dark(_chair.position, _end)
		else:
			_end()


# ---------------------------------------------------------------- someone in the floor

func _start_below() -> bool:
	if _act() < 2 or atmos.dread < 0.2:
		return false
	var at := _lit_spot(3.5, 8.0)   # a reflection needs light to be seen in
	if at == Vector3.INF:
		return false
	_below.position = at + Vector3(0.55 * (1.0 if randf() < 0.5 else -1.0), -0.02, 0)
	_below.rotation.y = atan2(atmos._eye.x - at.x, atmos._eye.z - at.z)
	_below.visible = true
	return true


func _run_below(delta: float) -> void:
	if _going:
		return
	var feet := _below.position
	var d := feet.distance_to(Vector3(atmos._eye.x, 0, atmos._eye.z))
	if atmos._sees(feet, 0.86, 14.0):
		_seen += delta
	elif _seen > 0.3 and not atmos._sees(feet, 0.3, 60.0):
		_end()
		return
	if _seen > 1.6 or d < 2.2 or d > 16.0 or _age > 30.0 or not atmos._in_hall:
		if _seen > 0.2:
			_in_the_dark(feet, _end)
		else:
			_end()


# ---------------------------------------------------------------- the far end of the corridor

func _start_corridor() -> bool:
	var r = kit.rooms["corridor"]
	if atmos._room != "corridor" or not r.lit or _act() < 2 or int(_count.get("corridor", 0)) >= 2:
		return false
	if absf(atmos._fwd.x) < 0.8:
		return false
	var x: float = atmos._eye.x + signf(atmos._fwd.x) * randf_range(19.0, 26.0)
	if x < Kit.CORR_X0 + 1.0 or x > Kit.CORR_X1 - 1.0:
		return false
	var at := Vector3(x, 0.0, (Kit.CORR_Z0 + Kit.CORR_Z1) * 0.5 + randf_range(-0.5, 0.5))
	if not atmos._clear_to(at + Vector3(0, 1.4, 0)):
		return false
	_figure.position = at
	_figure.rotation.y = atan2(atmos._eye.x - at.x, atmos._eye.z - at.z)
	_lamps([0.12, 0.07, 0.1], func() -> void:
		_figure.visible = true
		_going = false)
	return true


func _run_corridor(delta: float) -> void:
	if _going:
		return
	var at := _figure.position + Vector3(0, 1.4, 0)
	if atmos._sees(at, 0.9, 40.0):
		_seen += delta
	elif _seen > 0.3 and not atmos._sees(at, 0.3, 60.0):
		_end()
		return
	if _seen > 1.4 or at.distance_to(atmos._eye) < 12.0 or _age > 20.0 or atmos._room != "corridor":
		if atmos._room == "corridor" and atmos._sees(at, 0.3, 60.0):
			_lamps([0.1, 0.06, 0.22], _end)
		else:
			_end()


## The corridor's lamps drop, catch, and drop again; `change` happens in the second dark.
func _lamps(pattern: Array, change: Callable) -> void:
	_going = true
	var r = kit.rooms["corridor"]
	var on := false
	for i in pattern.size():
		for k in r.lamps.size():
			kit.set_lamp("corridor", k, on and r.lit)
		if i == pattern.size() - 1:
			change.call()
		await get_tree().create_timer(float(pattern[i])).timeout
		on = not on
	for k in r.lamps.size():
		kit.set_lamp("corridor", k, r.lit)


# ---------------------------------------------------------------- on the camera wall

func _start_screen() -> bool:
	if not game.cctv.is_open:
		return false
	var at: Vector3 = ON_CAMERA[int(force_spot) if force_spot >= 0 else randi() % ON_CAMERA.size()]
	_figure.position = at
	_figure.visible = true
	return true


func _run_screen(_delta: float) -> void:
	if _age > 3.2 or not game.cctv.is_open:
		_end()
		_wait = minf(_wait, 60.0)


# ---------------------------------------------------------------- footprints

func _start_prints() -> bool:
	if atmos.dread < 0.1:
		return false
	var at := _lit_spot(2.2, 5.0)
	if at == Vector3.INF:
		return false
	# they come out from under one row, cross, and stop facing the other
	var side := 1.0 if randf() < 0.5 else -1.0
	var n := _prints.get_child_count()
	var from := at + Vector3(-side * 0.95, 0.004, 0)
	var to := at + Vector3(side * 0.92, 0.004, signf(atmos._fwd.z) * 0.9)
	var dir := (to - from).normalized()
	var across := Vector3(dir.z, 0, -dir.x)
	for i in n:
		var p := _prints.get_child(i) as MeshInstance3D
		var k := float(i) / float(n - 1)
		var foot := 1.0 if i % 2 == 0 else -1.0
		p.position = from.lerp(to, k) + across * foot * 0.085
		p.rotation.y = atan2(-dir.x, -dir.z) + foot * 0.1 + randf_range(-0.05, 0.05)
		p.scale.x = -foot
		p.layers = atmos._layers(_hall, int(atmos._aisle["a"]))
	_print_mat.set_shader_parameter("fade", 1.0)
	_prints.set_meta("at", at)
	_prints.visible = true
	return true


func _run_prints(delta: float) -> void:
	var at: Vector3 = _prints.get_meta("at")
	if _going:
		_seen -= delta * 1.6
		_print_mat.set_shader_parameter("fade", clampf(_seen, 0.0, 1.0))
		if _seen <= 0.0:
			_end()
		return
	if atmos._sees(at, 0.8, 9.0):
		_seen += delta
	# looked at, then not: they dry while your back is turned. Or they have been there too long.
	if (_seen > 0.6 and not atmos._sees(at, 0.35, 60.0)) or not atmos._in_hall:
		_end()
	elif _age > 40.0 or _seen > 6.0:
		_going = true
		_seen = 1.0


# ---------------------------------------------------------------- the desk chair

## Not a moment of its own: every time you have been out of the security office a while,
## the chair is facing the door you will come back through.
func _run_desk(delta: float) -> void:
	if not kit.props.has("desk_chair"):
		return
	if game._view_room == "security" or atmos._room == "security":
		_away_t = 0.0
		return
	_away_t += delta
	if _away_t > 25.0 and _act() >= 1 and game.story.have_handheld:
		_away_t = -1.0e9   # once per absence
		var chair: Vector3 = (kit.props["desk_chair"] as Node3D).position
		var door := Vector3(5.0, 0, Kit.ROOM_Z1)
		kit.turn_desk_chair(atan2(door.x - chair.x, door.z - chair.z) + PI)
