extends Node3D
## The figure in Zone B. It is never lit: it is drawn in flat black, so all you see of it
## is the rack LEDs it blocks. It walks the cold aisles and the two cross corridors, and is
## drawn to torchlight and to jogging footsteps. It cannot follow you into a hot aisle.

const Kit := preload("res://scripts/build.gd")
const Haze := preload("res://scripts/haze.gd")
const Silhouette := preload("res://scripts/silhouette.gd")
const Z_N := -1.3
const Z_S := Kit.AISLE_LEN + 1.3
const N := Kit.AISLES
const LAST := Kit.AISLES - 1
const AISLE2_END := Kit.CAGE_Z0 - 1.6     # the east aisle stops short at Cage 7

var game: Node
var active := false
var _rest := 0.0     # after it has had you, it leaves you alone for a little while
var hunting := 0.0
var _goal := Vector3.ZERO
var _patrol := Vector3.ZERO
var _last_seen := Vector3.ZERO
var _sway := 0.0
var body: Node3D          # silhouette.gd
var _stop := 0.0         # seconds left standing still, mid-patrol
var _go := 2.0           # seconds left walking before the next stop
var _lurch := 0.0
var seizing := false     # holding you: the story has the rest of the moment


func _ready() -> void:
	var black := StandardMaterial3D.new()
	black.shading_mode = BaseMaterial3D.SHADING_MODE_UNSHADED
	black.albedo_color = Color(0, 0, 0)
	black.disable_fog = true
	body = Silhouette.new()
	body.build(black)
	add_child(body)
	Haze.attach(self)
	visible = false
	reset()


func _ax(a: int) -> float:
	return Kit.HALL_B_X + (a - Kit.MID) * Kit.AISLE_PITCH


func reset() -> void:
	position = Vector3(_ax(Kit.MID), 0, Z_S)
	_patrol = position
	_goal = position
	hunting = 0.0


## Move away from the doors, so that walking in is never an instant catch.
func back_off() -> void:
	if position.z < 8.0:
		position = Vector3(_ax(Kit.MID - 1 + randi() % 2), 0, Kit.AISLE_LEN * 0.5 if position.z < 8.0 and randf() < 0.5 else Z_S)
		_patrol = position
		hunting = 0.0


func _nearest_aisle(x: float, limit := LAST) -> int:
	var best := 0
	for a in limit + 1:
		if absf(x - _ax(a)) < absf(x - _ax(best)):
			best = a
	return best


func _aisle_end(a: int) -> float:
	return AISLE2_END if a == LAST else Z_S


## The next straight leg toward `t`, keeping to aisles and cross corridors.
func _route(t: Vector3) -> Vector3:
	var p := position
	var ta := _nearest_aisle(t.x)
	var t_north := t.z <= 0.0
	var t_south := t.z >= Kit.AISLE_LEN and ta < LAST
	var on_n := absf(p.z - Z_N) < 0.06
	var on_s := absf(p.z - Z_S) < 0.06
	if on_n or on_s:
		var zc := Z_N if on_n else Z_S
		if (on_n and t_north) or (on_s and t_south):
			return Vector3(clampf(t.x, _ax(0), _ax(LAST if on_n else LAST - 1)), 0, zc)
		var via := ta
		if on_s and (ta == LAST or t_north):
			via = _nearest_aisle(p.x, LAST - 1)
		elif on_n and t_south:
			via = _nearest_aisle(p.x, LAST - 1)
		if absf(p.x - _ax(via)) > 0.06:
			return Vector3(_ax(via), 0, zc)
		if t_north:
			return Vector3(p.x, 0, Z_N)
		if t_south:
			return Vector3(p.x, 0, Z_S)
		return Vector3(p.x, 0, clampf(t.z, Z_N, _aisle_end(via)))
	# in an aisle
	var a := _nearest_aisle(p.x)
	if ta == a and not t_north and not t_south:
		return Vector3(_ax(a), 0, clampf(t.z, Z_N, _aisle_end(a)))
	if t_south and a < LAST:
		return Vector3(_ax(a), 0, Z_S)
	if t_north or a == LAST or ta == LAST:
		return Vector3(_ax(a), 0, Z_N)
	# another aisle: leave by whichever end is nearer to both of us
	var by_s := (Z_S - p.z) + (Z_S - t.z)
	var by_n := (p.z - Z_N) + (t.z - Z_N)
	return Vector3(_ax(a), 0, Z_S if by_s < by_n else Z_N)


func _physics_process(delta: float) -> void:
	visible = active and game.room == "hall_b"
	if not active:
		game.sound.fear = 0.0
		return
	if seizing:
		game.sound.fear = 1.0
		game.sound.duck = 0.85
		return
	var pl: CharacterBody3D = game.player
	var pp := pl.global_position
	var here: bool = game.room == "hall_b" and not game.kit.in_cage(pp)
	var k: float = 1.0 + 0.15 * game.story.defy
	var flat := Vector2(pp.x - position.x, pp.z - position.z)
	var dist := flat.length()
	_rest = maxf(0.0, _rest - delta)
	if here and _rest <= 0.0:
		var same_lane := absf(pp.x - position.x) < 1.4 or (pp.z < 0.0 and position.z < 0.0) or (pp.z > Kit.AISLE_LEN and position.z > Kit.AISLE_LEN)
		var heard: bool = (pl.jogging and dist < 16.0 * k) or (pl.winded and dist < 7.0 * k)   # running, or out of breath
		var seen: bool = pl.torch.visible and (dist < 6.0 or (same_lane and dist < 14.0 * k))
		var close: bool = dist < (1.6 if pl.crouching else 2.7)
		if heard or seen or close:
			if hunting <= 0.0:
				game.sound.play("stall", -4.0)
				game.sound.sting("hunt")
			hunting = 5.0
			_last_seen = pp
		if dist < 1.0:
			_rest = 15.0
			hunting = 0.0
			game.story.caught("figure")
			return
	hunting = maxf(0.0, hunting - delta)
	var speed: float = (2.5 + 0.15 * game.story.defy) if hunting > 0.0 else 1.0
	# it does not walk like a person. On patrol it goes a few steps and stops dead, for no
	# reason you can see; hunting, it does not stop, but the pace comes in surges
	if hunting > 0.0:
		_stop = 0.0
		_lurch += delta * 3.1
		speed *= 0.8 + 0.4 * maxf(0.0, sin(_lurch)) + 0.15 * sin(_lurch * 2.7)
	elif _stop > 0.0:
		_stop -= delta
		speed = 0.0
	else:
		_go -= delta
		if _go <= 0.0:
			_go = randf_range(1.2, 4.0)
			_stop = randf_range(0.6, 2.4)
	var want := _last_seen if hunting > 0.0 else _patrol
	_goal = _route(want)
	var step := _goal - position
	step.y = 0.0
	var moved := 0.0
	if step.length() < 0.05:
		if hunting <= 0.0:
			# it keeps to the part of the hall you have business in
			var a := Kit.MID - 2 + randi() % 4
			_patrol = Vector3(_ax(a), 0, [Z_N, _aisle_end(a), Kit.AISLE_LEN * 0.5][randi() % 3])
	elif speed > 0.0:
		moved = minf(step.length(), speed * delta)
		position += step.normalized() * moved
		rotation.y = lerp_angle(rotation.y, atan2(step.x, step.z), 1.0 - exp(-(9.0 if hunting > 0.0 else 4.0) * delta))
	_sway += delta * speed * 2.2
	rotation.z = sin(_sway) * 0.03 * (1.0 if speed > 0.0 else 0.2)
	_animate(delta, moved, pp, here)
	# your own pulse knows it is near before you do
	game.sound.fear = (clampf(1.0 - dist / 15.0, 0.0, 1.0) * (1.0 if hunting > 0.0 else 0.6)) if here else 0.0
	# the fans stall around it
	game.sound.duck = clampf(1.0 - dist / 9.0, 0.0, 0.85) if here else 0.0


## Feed the body: a stride that follows the ground it covers, so the feet never slide, the
## chest bent forward while it hunts, and the head turned towards you when it stands still.
func _animate(delta: float, moved: float, pp: Vector3, here: bool) -> void:
	if body == null:
		return
	var s: Node3D = body
	var pace := moved / maxf(delta, 0.0001)
	s.walk = move_toward(s.walk, clampf(pace / 1.2, 0.0, 1.0), delta * 4.0)
	s.walk_phase += moved / 0.62 * PI
	s.hunch = move_toward(s.hunch, 1.0 if hunting > 0.0 else 0.0, delta * 1.5)
	s.reach = move_toward(s.reach, 0.0, delta * 2.0)
	var turn := 0.0
	if here and moved < 0.001:
		var to := pp - position
		turn = clampf(wrapf(atan2(to.x, to.z) - rotation.y, -PI, PI), -1.3, 1.3)
	s.look_yaw = lerp_angle(s.look_yaw, turn, 1.0 - exp(-3.0 * delta))


## The moment it has you: it stands in front of your face, close enough to fill the frame,
## and its arms come up. The story turns your eye to it, kills the lamp and closes the lid.
func grab(pl: Node3D) -> void:
	seizing = true
	var eye: Vector3 = pl.camera.global_position
	var fwd: Vector3 = -pl.global_transform.basis.z
	fwd.y = 0.0
	var to := position - Vector3(eye.x, 0, eye.z)
	to.y = 0.0
	# it stands where it was, a little nearer; if it was behind you it is in front of you now
	var dir := to.normalized() if to.length() > 0.2 and to.normalized().dot(fwd) > -0.2 else fwd.normalized()
	position = Vector3(eye.x, 0, eye.z) + dir * 0.85
	rotation = Vector3(0, atan2(-dir.x, -dir.z), 0)
	var s: Node3D = body
	s.walk = 0.0
	s.hunch = 0.6
	s.look_yaw = 0.0
	var t := create_tween().set_parallel(true)
	t.tween_property(s, "reach", 1.0, 0.9).set_trans(Tween.TRANS_EXPO).set_ease(Tween.EASE_OUT)
	t.tween_property(s, "hunch", 1.0, 1.4)
	t.tween_property(self, "position", position - dir * 0.15, 1.4).set_trans(Tween.TRANS_SINE)


## After: it does not wait where it found you, so the way back in is clear.
func release() -> void:
	seizing = false
	position = Vector3(_ax(0), 0, Kit.AISLE_LEN * 0.5)
	_patrol = position
	hunting = 0.0
	_rest = 15.0
	if body:
		body.reach = 0.0
		body.hunch = 0.0
