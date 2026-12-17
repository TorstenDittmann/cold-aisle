extends CharacterBody3D
## First-person technician: walk, jog, crouch, torch, and one key to use things. No jump.

const WALK_SPEED := 1.9
const JOG_SPEED := 3.7
const CROUCH_SPEED := 1.0
const EYE_STAND := 1.64
const EYE_CROUCH := 0.92
const MOUSE_SENS := 0.0022
const REACH := 2.3

var game: Node
var camera: Camera3D
var torch: SpotLight3D
var frozen := false          # true while a console or the cameras hold your attention
var sens := 1.0
var invert := false          # look: pushing up looks down
var target: Object = null    # the usable thing under the reticle, if any
var jogging := false
var crouching := false
var stamina := 1.0            # a jog spends it; walking and standing give it back
var winded := false          # spent: no jogging until some of it is back, and you can be heard breathing
var torch_flicker := 0.0     # 0..1, set by the story near Cage 7 equipment
## The torch runs on a battery. It drains while the lamp is on and charges itself again
## once the lamp has been off for a little while. Low, the beam browns out and stutters;
## empty, it dies, and will not come back on until it has some charge again.
const BATTERY_LIFE := 150.0        # seconds of light from full to empty
const BATTERY_CHARGE := 50.0       # seconds from empty to full
const CHARGE_DELAY := 5.0          # seconds of dark before it starts to charge
const CHARGE_DELAY_EMPTY := 8.0    # longer when it has been run flat
const BATTERY_LOW := 0.2           # below this the beam dims and starts to stutter
const BATTERY_RESTART := 0.12      # an empty battery needs this much before the lamp lights
var battery := 1.0           # 0..1
var battery_dead := false    # run flat: stays off until it is back over BATTERY_RESTART
var endless_battery := false # tests: the battery neither drains nor dies
var _rest := 0.0             # seconds the lamp has been off
var _cut := 0.0              # a dying lamp drops out for this long
var touch_move := Vector2.ZERO  # the on-screen stick
var touch_jog := false
var touch_crouch := false
var auto_dir := Vector3.ZERO  # tests only: walk this way as if a key were held
var walk_to := Vector3.INF
var _breath := 0.0
var _roll := 0.0
var _iris := 1.0     # how far the torch is turned down for what it is pointed at
var _fov0 := 66.0    # the hands ask for this: step to here, then stand still

var _shape: CapsuleShape3D
var _col: CollisionShape3D
var _pitch := 0.0
var _eye := EYE_STAND
var _bob := 0.0
var _stride := 0.0
var _wake := 0.0     # 1 = lying on the floor, 0 = up
var _lean := 0.0     # metres the eye is pushed forward while the hands work


func _ready() -> void:
	collision_mask = 1
	_shape = CapsuleShape3D.new()
	_shape.radius = 0.28
	_shape.height = 1.8
	_col = CollisionShape3D.new()
	_col.shape = _shape
	_col.position.y = 0.9
	add_child(_col)

	camera = Camera3D.new()
	camera.fov = 66.0
	camera.near = 0.05
	camera.far = 80.0
	camera.position.y = EYE_STAND
	add_child(camera)
	camera.make_current()

	torch = SpotLight3D.new()
	torch.light_color = Color(0.86, 0.93, 1.0)
	torch.light_energy = 40.0
	torch.spot_range = 16.0
	torch.spot_angle = 34.0
	torch.spot_angle_attenuation = 1.6
	torch.spot_attenuation = 0.7
	# no shadow: the lamp sits at the eye, so its shadows hide behind what casts them, and
	# a browser's coarse shadow depth draws black bands across far walls instead
	torch.shadow_enabled = false
	torch.position = Vector3(0.18, -0.16, -0.1)
	torch.visible = false
	camera.add_child(torch)


## Called by main.gd: the player lives inside a SubViewport, which does not receive input itself.
func handle_input(event: InputEvent) -> void:
	if event is InputEventMouseMotion and Input.mouse_mode == Input.MOUSE_MODE_CAPTURED:
		look(event.relative)
	elif event.is_action_pressed("torch") and not frozen:
		toggle_torch()
	elif event.is_action_pressed("interact") and not frozen:
		use_target()


func look(rel: Vector2) -> void:
	if frozen:
		return
	rotate_y(-rel.x * MOUSE_SENS * sens)
	_pitch = clampf(_pitch - rel.y * MOUSE_SENS * sens * (-1.0 if invert else 1.0), -1.45, 1.45)


func toggle_torch() -> void:
	if not torch.visible and battery_dead:
		# the switch clicks, and nothing: a weak flash would give away a light that is not there
		game.sound.play("tick", -9.0, 1.15)
		return
	torch.visible = not torch.visible
	game.sound.play("tick", -6.0, 1.6)


func _drain(delta: float) -> void:
	if endless_battery:
		battery = 1.0
		battery_dead = false
		return
	var running: bool = not game.paused and not game.cine.playing
	if torch.visible and running:
		_rest = 0.0
		battery = maxf(0.0, battery - delta / BATTERY_LIFE)
		if battery <= 0.0:
			# out: one last stutter of the switch and it is gone
			torch.visible = false
			battery_dead = true
			game.sound.play("tick", -8.0, 1.25)
	elif running:
		_rest += delta
		if _rest > (CHARGE_DELAY_EMPTY if battery_dead else CHARGE_DELAY):
			battery = minf(1.0, battery + delta / BATTERY_CHARGE)
	if battery_dead and battery >= BATTERY_RESTART:
		battery_dead = false


## How much of the lamp a tired battery still gives: full above BATTERY_LOW, then it browns
## out, and near the end it drops out for a moment now and then, more often as it fails.
func _battery_light(delta: float) -> float:
	if battery >= BATTERY_LOW:
		_cut = 0.0
		return 1.0
	var low := 1.0 - battery / BATTERY_LOW          # 0 at the threshold, 1 when empty
	var k := lerpf(1.0, 0.45, low)
	var t := Time.get_ticks_msec()
	k *= 1.0 - 0.18 * low * (0.5 + 0.5 * sin(t * 0.0061) * sin(t * 0.0234))
	_cut -= delta
	if _cut <= 0.0 and randf() < delta * (0.15 + 2.6 * low * low):
		_cut = randf_range(0.04, 0.09 + 0.25 * low)
	if _cut > 0.0:
		k *= 0.04 if low > 0.6 else 0.25
	return k


## Come round on the floor and get up. Used after being caught.
func wake() -> void:
	_wake = 1.0


func use_target() -> void:
	if target == null:
		return
	if target.has_meta("door"):
		game.hands.swipe(target.get_meta("door"))
	elif target.has_meta("use_id"):
		var id := String(target.get_meta("use_id"))
		if game.hands.busy:
			return
		if game.hands.wants(id):
			game.hands.act(id, (target as Node3D).global_position)
		else:
			game.story.on_use(id)


## Turn the eye to a point over `secs`, and lean in towards it.
func face(at: Vector3, secs: float, lean := 0.0) -> void:
	var eye := camera.global_position
	var to := at - eye
	var yaw := atan2(-to.x, -to.z)
	var pitch := clampf(atan2(to.y, Vector2(to.x, to.z).length()), -1.3, 1.3)
	var t := create_tween().set_parallel(true).set_trans(Tween.TRANS_SINE).set_ease(Tween.EASE_IN_OUT)
	t.tween_property(self, "rotation:y", rotation.y + wrapf(yaw - rotation.y, -PI, PI), secs)
	t.tween_property(self, "_pitch", pitch, secs)
	t.tween_property(self, "_lean", lean, secs)


func lean_to(lean: float, secs: float) -> void:
	create_tween().tween_property(self, "_lean", lean, secs)


func place(pos: Vector3, yaw: float) -> void:
	global_position = pos
	rotation.y = yaw
	velocity = Vector3.ZERO
	stamina = 1.0
	winded = false
	_pitch = 0.0
	_lean = 0.0
	if pos.y < -10.0:
		# arriving under the floor: already on hands and knees
		_shape.height = 1.05
		_col.position.y = 0.525
		_eye = EYE_CROUCH


func _physics_process(delta: float) -> void:
	var space := get_world_3d().direct_space_state
	# a low ceiling keeps you down
	var up := PhysicsRayQueryParameters3D.create(global_position + Vector3(0, 0.3, 0), global_position + Vector3(0, 1.9, 0), 1)
	up.exclude = [get_rid()]
	var low := not space.intersect_ray(up).is_empty()
	crouching = low or ((Input.is_action_pressed("crouch") or touch_crouch) and not frozen)
	if winded and stamina > 0.4:
		winded = false
	jogging = (Input.is_action_pressed("jog") or touch_jog) and not crouching and not frozen and not winded
	var speed := CROUCH_SPEED if crouching else (lerpf(3.0, JOG_SPEED, clampf(stamina / 0.3, 0.0, 1.0)) if jogging else WALK_SPEED)

	var input := Vector2.ZERO if frozen else Input.get_vector("move_left", "move_right", "move_forward", "move_back") + touch_move
	var dir := (global_transform.basis * Vector3(input.x, 0.0, input.y))
	dir.y = 0.0
	if dir.length() > 1.0:
		dir = dir.normalized()
	if auto_dir != Vector3.ZERO:
		dir = auto_dir.normalized()
	if walk_to != Vector3.INF:
		var gap := Vector3(walk_to.x - global_position.x, 0.0, walk_to.z - global_position.z)
		if gap.length() < 0.06:
			walk_to = Vector3.INF
			dir = Vector3.ZERO
		else:
			dir = gap.normalized() * minf(1.0, gap.length() / 0.25 + 0.25)
			speed = minf(speed, WALK_SPEED)
	var want := dir * speed
	velocity.x = move_toward(velocity.x, want.x, 14.0 * delta)
	velocity.z = move_toward(velocity.z, want.z, 14.0 * delta)
	if is_on_floor():
		velocity.y = 0.0
	else:
		velocity.y -= 9.8 * delta
	move_and_slide()

	# crouch: lower the eye and shrink the capsule
	_eye = lerpf(_eye, EYE_CROUCH if crouching else EYE_STAND, 1.0 - exp(-10.0 * delta))
	_shape.height = lerpf(_shape.height, 1.05 if crouching else 1.8, 1.0 - exp(-10.0 * delta))
	_col.position.y = _shape.height * 0.5

	# a small head bob tied to ground speed, and a footstep every stride
	var ground_speed := Vector2(velocity.x, velocity.z).length()
	_bob += delta * ground_speed * 3.4
	var bob_amt := clampf(ground_speed / JOG_SPEED, 0.0, 1.0) * 0.022
	_wake = maxf(0.0, _wake - delta / 4.5)
	var down := smoothstep(0.0, 1.0, clampf(_wake * 1.4, 0.0, 1.0))
	# standing still you still breathe; turning into a sidestep the head tips a little; and
	# a jog opens the view up
	_breath += delta * (1.5 + 1.2 * clampf(ground_speed / JOG_SPEED, 0.0, 1.0))
	var breath := sin(_breath) * 0.0035
	var side_speed := velocity.dot(global_transform.basis.x)
	_roll = lerpf(_roll, -side_speed / JOG_SPEED * 0.022, 1.0 - exp(-7.0 * delta))
	camera.fov = lerpf(camera.fov, _fov0 + (5.0 if jogging and ground_speed > 2.4 else 0.0), 1.0 - exp(-4.0 * delta))
	camera.position.y = lerpf(_eye + sin(_bob * 2.0) * bob_amt + breath, 0.24, down)
	camera.position.x = cos(_bob) * bob_amt * 0.6
	camera.position.z = -_lean
	camera.rotation = Vector3(_pitch + breath * 0.6 + down * 0.5, down * 0.35, _roll + down * 1.25)
	_stride += delta * ground_speed
	if _stride > (0.62 if crouching else 0.78):
		_stride = 0.0
		game.footstep(jogging, crouching)
	jogging = jogging and ground_speed > 2.4
	if jogging:
		stamina -= delta / 15.0
	else:
		stamina += delta / (10.0 if ground_speed > 0.5 else 6.5)
	stamina = clampf(stamina, 0.0, 1.0)
	if stamina <= 0.0:
		winded = true
	game.sound.effort = 1.0 - stamina

	# what is under the reticle
	var from := camera.global_position
	var ray := PhysicsRayQueryParameters3D.create(from, from - camera.global_transform.basis.z * REACH, 3)
	ray.exclude = [get_rid()]
	ray.hit_from_inside = true
	var hit := space.intersect_ray(ray)
	target = null
	if not hit.is_empty() and not frozen:
		var c: Object = hit["collider"]
		if c.has_meta("door") or (c.has_meta("use_id") and game.story.prompt_for(String(c.get_meta("use_id"))) != ""):
			target = c

	# the eye closes down when the lamp is on something near, so a wall at arm's length is lit
	# and not bleached, and the beam still reaches the end of an aisle
	if torch.visible:
		var eye := camera.global_position
		var beam := PhysicsRayQueryParameters3D.create(eye, eye - camera.global_transform.basis.z * 14.0, 1)
		var lit_at := space.intersect_ray(beam)
		var reach := 14.0 if lit_at.is_empty() else eye.distance_to(lit_at["position"])
		var open_to := clampf(pow(reach / 5.5, 1.1), 0.1, 1.0)
		_iris = lerpf(_iris, open_to, 1.0 - exp(-delta * (9.0 if open_to < _iris else 3.5)))
	_drain(delta)
	var lamp := 40.0 * _iris * _battery_light(delta)
	if torch.visible and torch_flicker > 0.0:
		var n := sin(Time.get_ticks_msec() * 0.031) * sin(Time.get_ticks_msec() * 0.0173)
		torch.light_energy = lamp * (1.0 - torch_flicker * (0.5 + 0.5 * n) * (1.0 if randf() > 0.08 else 1.6))
	else:
		torch.light_energy = lamp
