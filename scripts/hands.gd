extends Node3D
## Your hands. They come up into view whenever you work on something: the eye turns to
## the thing, leans in, and a hand reaches, presses, pulls or lifts. They hang off the
## camera, so they are always exactly where you are looking.

const REST := Vector3(0.3, -0.62, -0.3)
const KINDS := {
	"rack_a147": "swap", "rack_b07": "plug", "panel7": "plug",
	"abort_a": "press", "epo_b": "press", "fire_panel_a": "press", "chiller2": "press",
	"damper": "press", "damper_pull": "pull", "breaker_b2": "press", "cage_gate": "pull",
	"console7": "press", "dock_shutter": "pull",
	"handheld": "take", "desk_bin": "drop", "note1": "take", "note2": "take", "note3": "take",
	"handover": "take", "ups_log": "take",
	"hatch_b": "lift", "hatch_mmr": "lift", "hatch_cage": "lift",
	"hatch_m": "climb", "hatch_h_up": "climb", "hatch_c": "climb",
}

var game: Node
var hold := false     # the player is kept still until the hand has reached
var busy := false

var _right: Node3D
var _left: Node3D
var _item: MeshInstance3D
var _items := {}
var _meshes := {}

## The torch is a real thing too: held low in the left fist, lens out of the little-finger
## side, the way a guard carries one. The beam comes from its lens and follows the hand.
const TORCH_AT := Vector3(-0.25, -0.185, -0.42)
var _rig: Node3D
var _lens: Node3D
var _lens_at := Vector3.ZERO
var _tk := 0.0
var _two := false          # both hands are busy: the torch is tucked under the arm
var _sway := Vector2.ZERO
var _last := Basis()

## The handheld is a real thing: a rugged tablet held up in the right hand. Its screen is
## drawn sharp on top by handheld.gd, which asks where the corners are.
const DEV_D := 0.30                       # metres from the eye when raised
const SCREEN := Vector2(0.194, 0.291)
var device: Node3D


func build(g: Node) -> void:
	game = g
	_right = _arm(1.0)
	_left = _arm(-1.0)
	_item = MeshInstance3D.new()
	_item.layers = 0xFFFFF
	_item.visible = false
	(_right.get_meta("hand") as Node3D).add_child(_item)
	_items = {
		"drive": [Vector3(0.11, 0.028, 0.16), _mat(Color(0.5, 0.51, 0.53), 0.5)],
		"cable": [Vector3(0.022, 0.022, 0.5), _mat(Color(0.85, 0.58, 0.04), 0.0)],
		"paper": [Vector3(0.15, 0.004, 0.2), _mat(Color(0.72, 0.7, 0.62), 0.0)],
		"slab": [Vector3(0.075, 0.012, 0.15), _mat(Color(0.05, 0.05, 0.06), 0.4)],
	}
	visible = false
	_build_device()
	_build_torch()


func _build_device() -> void:
	device = Node3D.new()
	get_parent().add_child(device)
	var rubber := _mat(Color(0.12, 0.125, 0.14), 0.0)
	var bumper := _mat(Color(0.2, 0.205, 0.22), 0.0)
	for m: ShaderMaterial in [rubber, bumper]:
		m.set_shader_parameter("glow", 0.3)      # its own screen lights its edges
	var gloss := _mat(Color(0.02, 0.022, 0.026), 0.8)
	var accent := _mat(Color(0.4, 0.3, 0.12), 0.0)
	var metal := _mat(Color(0.32, 0.33, 0.35), 0.6)
	var glass := StandardMaterial3D.new()
	glass.shading_mode = BaseMaterial3D.SHADING_MODE_UNSHADED
	glass.albedo_color = Color(0.03, 0.036, 0.044)
	var bw := SCREEN.x + 0.046
	var bh := SCREEN.y + 0.066
	var mid := Vector3(0, -0.004, -0.011)
	var flat := Basis()                              # a cylinder standing: used for the side rails
	var deep := Basis(Vector3.RIGHT, PI * 0.5)       # and one pointing at the eye: the round corners
	_part(device, mid, Vector3(bw - 0.03, bh, 0.018), rubber)
	_part(device, mid, Vector3(bw, bh - 0.03, 0.018), rubber)
	for sx: float in [-1.0, 1.0]:
		for sy: float in [-1.0, 1.0]:
			# rounded, over-moulded corners: what it lands on when it is dropped
			_round(device, mid + Vector3(sx * (bw * 0.5 - 0.015), sy * (bh * 0.5 - 0.015), 0), 0.019, 0.019, 0.022, bumper, deep)
		_round(device, mid + Vector3(sx * bw * 0.5, 0.0, 0), 0.008, 0.008, bh - 0.09, bumper, flat)   # grip rails
	_part(device, Vector3(0, 0, -0.0025), Vector3(SCREEN.x + 0.012, SCREEN.y + 0.012, 0.003), gloss)   # the glass runs past the screen
	_part(device, Vector3(0, 0, -0.001), Vector3(SCREEN.x, SCREEN.y, 0.004), glass)
	# above the screen: earpiece, camera, and the scanner window on the top edge
	_part(device, Vector3(0, SCREEN.y * 0.5 + 0.016, -0.001), Vector3(0.034, 0.004, 0.003), gloss)
	_round(device, Vector3(0.036, SCREEN.y * 0.5 + 0.016, -0.002), 0.004, 0.004, 0.004, gloss, deep)
	_part(device, Vector3(0, bh * 0.5 - 0.003, -0.011), Vector3(0.07, 0.008, 0.014), _mat(Color(0.1, 0.03, 0.03), 0.8))
	_part(device, Vector3(-0.07, SCREEN.y * 0.5 + 0.016, -0.001), Vector3(0.004, 0.004, 0.003), _mat(Color(0.1, 0.5, 0.2), 0.0)).material_override.set_shader_parameter("glow", 0.5)
	# below it: one thin line of the maker's orange, and a lanyard bar
	_part(device, Vector3(0, -SCREEN.y * 0.5 - 0.02, -0.001), Vector3(0.05, 0.003, 0.003), accent)
	_part(device, Vector3(0, -bh * 0.5 - 0.006, -0.012), Vector3(0.03, 0.006, 0.006), metal)
	# side keys
	_part(device, Vector3(-bw * 0.5 - 0.008, 0.07, -0.011), Vector3(0.004, 0.04, 0.008), metal)
	_part(device, Vector3(-bw * 0.5 - 0.008, 0.02, -0.011), Vector3(0.004, 0.022, 0.008), metal)
	# the hand that holds it: palm flat behind, the forearm running down and out, and the
	# thumb wrapped round the edge on to the bezel
	var arm := _arm(1.0)
	remove_child(arm)
	device.add_child(arm)
	arm.transform = Transform3D(Basis(Vector3(-0.95, -0.31, 0), Vector3(0, 0, -1), Vector3(0.31, -0.95, 0)).orthonormalized(),
		Vector3(SCREEN.x * 0.5 - 0.022, -SCREEN.y * 0.5 + 0.075, -0.04))
	_pose(arm, "open", 0.0)
	((arm.get_meta("thumb") as Array)[0] as Node3D).visible = false
	var glove := _mat(Color(0.46, 0.37, 0.28), 0.0, Color(0.38, 0.31, 0.24))
	var up := Vector3(-0.2, 0.98, 0).normalized()
	var t1 := Node3D.new()
	t1.transform = Transform3D(Basis(Vector3(0, 0, 1).cross(-up), Vector3(0, 0, 1), -up).orthonormalized(),
		Vector3(bw * 0.5 - 0.004, -SCREEN.y * 0.5 + 0.012, 0.009))
	device.add_child(t1)
	_cap(t1, 0.0125, 0.04, glove)
	var t2 := Node3D.new()
	t2.position = Vector3(0, 0, -0.04)
	t2.rotation = Vector3(-0.12, 0.3, 0)
	t1.add_child(t2)
	_cap(t2, 0.0112, 0.03, glove)
	_blob(device, Vector3(bw * 0.5 + 0.006, -SCREEN.y * 0.5 + 0.0, -0.006), Vector3(0.04, 0.06, 0.036), glove)   # the ball of the thumb
	var glow := OmniLight3D.new()
	glow.light_color = Color(0.7, 0.85, 1.0)
	glow.light_energy = 0.25
	glow.omni_range = 1.6
	glow.position = Vector3(0, 0, 0.1)
	device.add_child(glow)
	device.visible = false


func _build_torch() -> void:
	_rig = Node3D.new()
	get_parent().add_child(_rig)
	var arm := _arm(-1.0)
	remove_child(arm)
	_rig.add_child(arm)
	# the forearm comes up from the lower left and across; the wrist turns the fist so the
	# torch looks where you look
	var fore := Vector3(0.86, 0.22, -0.46).normalized()
	arm.transform = Transform3D(Basis.looking_at(fore, Vector3.UP), Vector3.ZERO)
	var want: Vector3 = arm.basis.inverse() * Vector3(0, 0, -1)
	var h: Node3D = arm.get_meta("hand")
	h.rotation = Vector3(0, atan2(want.z, -want.x), -asin(clampf(want.y, -1.0, 1.0)))
	_pose(arm, "torch", 0.0)
	var body := _mat(Color(0.075, 0.08, 0.09), 0.5)
	var ring := _mat(Color(0.3, 0.31, 0.33), 0.7)
	var side := Basis(Vector3.FORWARD, PI * 0.5)     # a cylinder lying across the palm
	var c := Vector3(0, -0.03, -0.05 - WR)
	_round(h, c + Vector3(-0.01, 0, 0), 0.0145, 0.0145, 0.15, body, side)
	_round(h, c + Vector3(0.068, 0, 0), 0.016, 0.0145, 0.014, ring, side)      # tail cap
	_round(h, c + Vector3(-0.1, 0, 0), 0.0145, 0.022, 0.034, body, side)       # the head flares
	_round(h, c + Vector3(-0.123, 0, 0), 0.0225, 0.0225, 0.012, ring, side)    # bezel
	var lens := StandardMaterial3D.new()
	lens.shading_mode = BaseMaterial3D.SHADING_MODE_UNSHADED
	lens.albedo_color = Color(0.86, 0.93, 1.0)
	var disc := _round(h, c + Vector3(-0.1295, 0, 0), 0.019, 0.019, 0.002, lens, side)
	disc.mesh.material = lens
	_lens = disc
	_rig.position = TORCH_AT
	_lens_at = TORCH_AT + _rig.basis * (arm.transform * (h.transform * disc.position))
	_rig.visible = false


func preview_torch() -> void:
	_rig.visible = true


func _process(delta: float) -> void:
	if game == null:
		return
	var cam: Camera3D = get_parent()
	var pl: CharacterBody3D = game.player
	# the hands lag a little behind the eye when it turns, and settle
	var b := cam.global_transform.basis.orthonormalized()
	var e := (_last.inverse() * b).get_euler()
	_last = b
	_sway = (_sway + Vector2(e.y, -e.x) * 0.5).limit_length(0.045)
	_sway = _sway.lerp(Vector2.ZERO, 1.0 - exp(-8.0 * delta))
	var speed := clampf(Vector2(pl.velocity.x, pl.velocity.z).length() / 4.2, 0.0, 1.0)
	var stride: float = pl._bob
	var bob := Vector3(cos(stride) * 0.007, -absf(sin(stride)) * 0.011, 0.0) * speed
	bob.y += sin(Time.get_ticks_msec() * 0.0016) * 0.0025
	position = Vector3(_sway.x, _sway.y, 0.0) * 0.5
	var on: bool = pl.torch.visible and cam.current and not _two and not game.terminal.is_open and not game.cctv.is_open
	_tk = move_toward(_tk, 1.0 if on else 0.0, delta * 4.5)
	_rig.visible = _tk > 0.0 and cam.current
	var k := 1.0 - pow(1.0 - _tk, 3.0)
	var off := Vector3(_sway.x, _sway.y, 0.0) + bob
	_rig.position = TORCH_AT + off + Vector3(-0.05, -0.3, 0.04) * (1.0 - k)
	_rig.rotation = Vector3(-_sway.y * 1.5 + (1.0 - k) * 0.5, _sway.x * 1.5, bob.x * 2.0)
	# the beam leaves the lens, so it bobs and lags with the hand: a little, never enough to swim
	pl.torch.position = _lens_at + off
	pl.torch.rotation = Vector3(-_sway.y * 0.8 + bob.y * 0.6, _sway.x * 0.8 + bob.x * 0.5, 0.0)
	(_lens as MeshInstance3D).visible = pl.torch.visible


## Hold the handheld `k` of the way up (0 put away, 1 raised), leaving `edge` of the
## view's width free on the right for touch buttons.
func hold_device(k: float, edge: float) -> void:
	device.visible = k > 0.0
	if not device.visible:
		return
	var cam: Camera3D = get_parent()
	var vp := cam.get_viewport().get_visible_rect().size
	var half_h := DEV_D * tan(deg_to_rad(cam.fov * 0.5))
	var half_w := half_h * vp.x / maxf(vp.y, 1.0)
	var x := half_w * (1.0 - 2.0 * edge) - SCREEN.x * 0.5 - 0.014
	device.position = Vector3(x + 0.03 * (1.0 - k), 0.012 - (half_h * 2.0 + 0.1) * (1.0 - k), -DEV_D)
	device.rotation = Vector3(0, 0, -0.012 + (1.0 - k) * 0.14)


## Top left and top right of the screen, in the world.
func screen_top() -> Array[Vector3]:
	return [device.to_global(Vector3(-SCREEN.x * 0.5, SCREEN.y * 0.5, 0)), device.to_global(Vector3(SCREEN.x * 0.5, SCREEN.y * 0.5, 0))]


func _mat(c: Color, metal: float, top := Color(-1, 0, 0)) -> ShaderMaterial:
	var m := ShaderMaterial.new()
	m.shader = load("res://shaders/hand.gdshader")
	m.set_shader_parameter("colour", c)
	if top.r >= 0.0:
		m.set_shader_parameter("colour2", top)
		m.set_shader_parameter("split", 1.0)
	m.set_shader_parameter("rough", 0.8 - metal * 0.6)
	return m


func _part(parent: Node3D, pos: Vector3, size: Vector3, m: Material) -> MeshInstance3D:
	var mesh := BoxMesh.new()
	mesh.size = size
	var mi := MeshInstance3D.new()
	mi.mesh = mesh
	mi.material_override = m
	mi.position = pos
	mi.layers = 0xFFFFF
	mi.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_OFF
	parent.add_child(mi)
	return mi


## A forearm in a grey fleece and a work glove, pointing away from the eye. The sleeve
## tapers to a knitted cuff; the hand hangs off a wrist that bends, and every finger is
## three rounded joints that curl: see _pose().
const WR := 0.04      # the wrist, this far back from where the arm is held


func _arm(side: float) -> Node3D:
	var n := Node3D.new()
	var sleeve := _mat(Color(0.22, 0.24, 0.28), 0.0)
	var knit := _mat(Color(0.14, 0.15, 0.17), 0.0)
	var cuff := _mat(Color(0.4, 0.3, 0.1), 0.0)
	var glove := _mat(Color(0.46, 0.37, 0.28), 0.0, Color(0.38, 0.31, 0.24))    # pale palm, weathered back
	var leather := _mat(Color(0.34, 0.28, 0.22), 0.0)
	var along := Basis(Vector3.RIGHT, PI * 0.5)   # a cylinder lying down the arm
	_round(n, Vector3(0, 0, 0.33), 0.036, 0.05, 0.46, sleeve, along)
	_round(n, Vector3(0, 0, 0.26), 0.044, 0.046, 0.014, knit, along)       # folds in the sleeve
	_round(n, Vector3(0, 0, 0.17), 0.0405, 0.042, 0.012, knit, along)
	_round(n, Vector3(0, 0, 0.088), 0.034, 0.038, 0.03, knit, along)       # the knitted cuff
	_round(n, Vector3(0, 0, 0.106), 0.0385, 0.0395, 0.008, cuff, along)    # one hi-vis stitch line
	# the hand, on its wrist: one soft leather work glove, all of a piece
	var h := Node3D.new()
	h.position = Vector3(0, 0, WR)
	n.add_child(h)
	var o := Vector3(0, 0, -WR)
	# the glove's cuff runs back over the wrist and flares a little, as a rigger's glove does
	_round(h, o + Vector3(0, -0.002, 0.058), 0.03, 0.037, 0.062, glove, along).scale = Vector3(1.0, 1.0, 0.76)
	_round(h, o + Vector3(0, -0.002, 0.089), 0.0375, 0.0385, 0.006, leather, along).scale = Vector3(1.0, 1.0, 0.76)   # its hem
	_blob(h, o + Vector3(0, -0.001, -0.008), Vector3(0.096, 0.04, 0.112), glove)                 # the palm
	_blob(h, o + Vector3(0, 0.007, -0.004), Vector3(0.082, 0.032, 0.09), glove)                  # the back of the hand
	_blob(h, o + Vector3(0, 0.005, -0.05), Vector3(0.094, 0.03, 0.036), glove)                   # the knuckles, one soft ridge
	_blob(h, o + Vector3(side * 0.034, -0.004, 0.004), Vector3(0.034, 0.036, 0.08), glove)       # the edge of the hand
	_blob(h, o + Vector3(-side * 0.03, -0.009, 0.012), Vector3(0.05, 0.04, 0.072), glove)        # the ball of the thumb
	var joints: Array = []
	for i in 4:
		var x := -side * (0.0345 - i * 0.0228)    # index first, on the thumb side: the inside
		var lens: Array = [[0.042, 0.047, 0.043, 0.033][i], [0.026, 0.03, 0.027, 0.02][i], [0.023, 0.025, 0.023, 0.02][i]]
		var at: Node3D = h
		var chain: Array = []
		var where := o + Vector3(x, 0.0, -0.058 + absf(float(i) - 1.2) * 0.005)
		if i < 3:
			_blob(h, where + Vector3(side * 0.0114, -0.001, -0.004), Vector3(0.02, 0.022, 0.034), glove)   # the web to the next finger
		for k in 3:
			var j := Node3D.new()
			j.position = where
			at.add_child(j)
			if k == 0:
				j.rotation.y = side * (float(i) - 1.4) * 0.05    # fingers fan from the palm; they are never parallel
			var rad := 0.0122 - k * 0.0008 - (0.0012 if i == 3 else 0.0)
			_cap(j, rad, float(lens[k]), glove)
			chain.append(j)
			at = j
			where = Vector3(0, 0, -float(lens[k]))
		joints.append(chain)
	# the thumb comes off the side of the palm and points forward and in
	var thumb: Array = []
	var tj := Node3D.new()
	tj.position = o + Vector3(-side * 0.042, -0.008, 0.008)
	tj.rotation = Vector3(0, side * 0.5, -side * 0.5)
	h.add_child(tj)
	_cap(tj, 0.0145, 0.033, glove)
	thumb.append(tj)
	var tj2 := Node3D.new()
	tj2.position = Vector3(0, 0, -0.033)
	tj.add_child(tj2)
	_cap(tj2, 0.013, 0.026, glove)
	thumb.append(tj2)
	n.set_meta("fingers", joints)
	n.set_meta("thumb", thumb)
	n.set_meta("side", side)
	n.set_meta("hand", h)
	n.position = Vector3(side * REST.x, REST.y, REST.z)
	add_child(n)
	_pose(n, "relaxed", 0.0)
	return n


func _round(parent: Node3D, pos: Vector3, r_near: float, r_far: float, length: float, m: Material, turn: Basis) -> MeshInstance3D:
	var mesh := CylinderMesh.new()
	mesh.top_radius = r_far
	mesh.bottom_radius = r_near
	mesh.height = length
	mesh.radial_segments = 12
	mesh.rings = 1
	var mi := MeshInstance3D.new()
	mesh.material = m
	mi.mesh = mesh
	mi.transform = Transform3D(turn, pos)
	mi.layers = 0xFFFFF
	mi.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_OFF
	parent.add_child(mi)
	return mi


## A rounded lump: a sphere squashed to `size`.
func _blob(parent: Node3D, pos: Vector3, size: Vector3, m: Material) -> MeshInstance3D:
	if not _meshes.has("blob"):
		var sp := SphereMesh.new()
		sp.radius = 0.5
		sp.height = 1.0
		sp.radial_segments = 12
		sp.rings = 6
		_meshes["blob"] = sp
	var mi := MeshInstance3D.new()
	mi.mesh = _meshes["blob"]
	mi.material_override = m
	mi.position = pos
	mi.scale = size
	mi.layers = 0xFFFFF
	mi.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_OFF
	parent.add_child(mi)
	return mi


## One joint of a finger: a capsule lying from the joint forwards. The mesh itself is
## turned (not the node), so its "up" is still the back of the finger for the shader.
func _cap(parent: Node3D, rad: float, length: float, m: Material) -> void:
	var key := "cap%.4f_%.3f" % [rad, length]
	if not _meshes.has(key):
		var c := CapsuleMesh.new()
		c.radius = rad
		c.height = length + rad * 2.0
		c.radial_segments = 8
		c.rings = 2
		var arr: Array = c.get_mesh_arrays()
		var turn := Basis(Vector3.RIGHT, PI * 0.5)
		var vs: PackedVector3Array = arr[Mesh.ARRAY_VERTEX]
		var ns: PackedVector3Array = arr[Mesh.ARRAY_NORMAL]
		for q in vs.size():
			vs[q] = turn * vs[q] + Vector3(0, 0, -length * 0.5)
			ns[q] = turn * ns[q]
		arr[Mesh.ARRAY_VERTEX] = vs
		arr[Mesh.ARRAY_NORMAL] = ns
		arr[Mesh.ARRAY_TANGENT] = null
		var am := ArrayMesh.new()
		am.add_surface_from_arrays(Mesh.PRIMITIVE_TRIANGLES, arr)
		_meshes[key] = am
	var mi := MeshInstance3D.new()
	mi.mesh = _meshes[key]
	mi.material_override = m
	mi.layers = 0xFFFFF
	mi.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_OFF
	parent.add_child(mi)


## Curl the fingers of one hand: relaxed, open (flat, to lift or push), point (one finger
## out, to press), grip (closed round something). The fingers follow one another by a
## beat, little finger last, which is what makes a hand look alive.
func _pose(arm: Node3D, pose: String, secs := 0.18) -> void:
	var curls: Array = {
		"relaxed": [0.3, 0.38, 0.45, 0.52], "open": [0.06, 0.05, 0.07, 0.1],
		"point": [0.04, 1.15, 1.2, 1.25], "grip": [0.85, 0.95, 1.0, 1.05], "pinch": [0.6, 0.35, 0.3, 0.3],
		"torch": [0.9, 1.0, 1.05, 1.1],
	}[pose]
	var thumb_in: float = {"relaxed": 0.25, "open": 0.05, "point": 0.7, "grip": 0.75, "pinch": 0.6, "torch": 0.9}[pose]
	var fingers: Array = arm.get_meta("fingers")
	var t: Tween = create_tween().set_parallel(true).set_trans(Tween.TRANS_SINE).set_ease(Tween.EASE_OUT) if secs > 0.0 and is_inside_tree() else null
	for i in 4:
		for k in 3:
			var j: Node3D = fingers[i][k]
			var want: float = -float(curls[i]) * float([0.75, 1.0, 0.7][k])
			if t:
				t.tween_property(j, "rotation:x", want, secs).set_delay(i * secs * 0.14)
			else:
				j.rotation.x = want
	var tip: Node3D = (arm.get_meta("thumb") as Array)[1]
	var side: float = arm.get_meta("side")
	if t:
		t.tween_property(tip, "rotation:y", side * thumb_in, secs)
	else:
		tip.rotation.y = side * thumb_in


## Bend one wrist: x nods the hand down (negative) or back (positive), y swings it.
func _wrist(arm: Node3D, bend: Vector3, secs := 0.2) -> void:
	var h: Node3D = arm.get_meta("hand")
	create_tween().set_trans(Tween.TRANS_SINE).set_ease(Tween.EASE_IN_OUT).tween_property(h, "rotation", bend, secs)


func wants(id: String) -> bool:
	return KINDS.has(id) and not busy and not (id == "damper_pull" and not game.story.flags.has("fibre"))


func _hold_item(id: String) -> void:
	if id == "":
		_item.visible = false
		return
	var mesh := BoxMesh.new()
	mesh.size = _items[id][0]
	_item.mesh = mesh
	_item.material_override = _items[id][1]
	_item.position = Vector3(0, -0.026, -0.1 - WR - mesh.size.z * 0.3)
	_item.visible = true


func _move(arm: Node3D, to: Vector3, secs: float, tilt := Vector3.ZERO) -> Tween:
	var t := create_tween().set_parallel(true).set_trans(Tween.TRANS_CUBIC).set_ease(Tween.EASE_OUT if secs > 0.25 else Tween.EASE_IN_OUT)
	t.tween_property(arm, "position", to, secs)
	t.tween_property(arm, "rotation", tilt, secs)
	return t


## Turn to the thing, reach for it, then let the story do what happens, then finish.
func act(id: String, at: Vector3) -> void:
	var kind: String = KINDS[id]
	var pl: CharacterBody3D = game.player
	busy = true
	hold = true
	_two = kind in ["lift", "climb", "swap"]
	if game.handheld.raised:
		game.handheld.toggle()   # it goes back on the belt: this takes both hands
	visible = true
	var side := Vector3(-1, 1, 1)
	_right.position = REST
	_left.position = REST * side
	_right.rotation = Vector3.ZERO
	_left.rotation = Vector3.ZERO
	_hold_item({"plug": "cable", "drop": "drive"}.get(kind, ""))
	# step up to it first: square on, at arm's length
	var flat := Vector3(pl.global_position.x - at.x, 0.0, pl.global_position.z - at.z)
	var reach_d := 0.95 if kind in ["lift", "climb"] else 0.78
	if flat.length() > reach_d + 0.12:
		pl.walk_to = Vector3(at.x, pl.global_position.y, at.z) + flat.normalized() * reach_d
		var waited := 0.0
		while pl.walk_to != Vector3.INF and waited < 1.2:
			await get_tree().physics_frame
			waited += get_physics_process_delta_time()
		pl.walk_to = Vector3.INF
	var first_pose: String = {"press": "point", "lift": "open", "climb": "open", "take": "open", "plug": "pinch", "drop": "grip", "swap": "open", "pull": "open"}[kind]
	_pose(_right, first_pose)
	_pose(_left, "open" if kind in ["lift", "climb", "swap"] else "relaxed")
	pl.face(at, 0.4, 0.0 if kind in ["lift", "climb"] else 0.22)
	game.sound.play("cloth%d" % (randi() % 2), -16.0, randf_range(0.9, 1.1))
	var reach := Vector3(0.1, -0.1, -0.42)
	var tilt := Vector3(0.38, 0.36, 0.0)
	match kind:
		"lift":
			reach = Vector3(0.17, -0.19, -0.48)
			tilt = Vector3(-0.1, 0.22, 0.0)
		"climb":
			reach = Vector3(0.2, 0.12, -0.46)
			tilt = Vector3(0.7, 0.1, 0.0)
	_move(_right, reach, 0.42, tilt)
	_wrist(_right, {"press": Vector3(-0.15, 0, 0), "take": Vector3(-0.35, 0, 0), "pull": Vector3(-0.2, 0, 0), "lift": Vector3(0.2, 0, 0)}.get(kind, Vector3.ZERO), 0.4)
	if _two:
		_wrist(_left, Vector3(0.2, 0, 0) if kind == "lift" else Vector3.ZERO, 0.4)
	if kind in ["lift", "climb", "swap"]:
		_move(_left, reach * side + Vector3(0, 0, 0.04), 0.46, tilt * Vector3(1, -1, 1))
	await get_tree().create_timer(0.45).timeout
	hold = kind == "take"      # a thing being picked up keeps you there until it is in the hand
	var snd: Array = {"press": ["switch", -6.0], "plug": ["click_m", -4.0], "pull": ["latch", -8.0], "take": ["paper", -10.0], "drop": ["click_m", -8.0], "swap": ["click_m", -6.0], "lift": ["hatch", -5.0], "climb": ["cloth0", -10.0]}[kind]
	if not (kind == "take" and id == "handheld"):
		game.sound.play(snd[0], snd[1], randf_range(0.95, 1.05))
	if kind in ["pull", "take", "swap", "lift", "climb"]:
		_pose(_right, "grip", 0.12)
		if kind in ["lift", "climb", "swap"]:
			_pose(_left, "grip", 0.12)
	if kind == "lift" and (id != "hatch_b" or game.story.have_lifter):
		game.kit.open_hatch(id)
		# the tile comes away, and there is a moment to look down the hole
		_move(_right, reach + Vector3(0.16, 0.05, 0.1), 0.5, tilt)
		_move(_left, reach * side + Vector3(0.16, 0.05, 0.14), 0.5, tilt * Vector3(1, -1, 1))
		await get_tree().create_timer(0.8).timeout
	if kind != "take":
		game.story.on_use(id)
	match kind:
		"press":
			_wrist(_right, Vector3(0.12, 0, 0), 0.08)
			await _move(_right, reach + Vector3(0, 0.01, -0.09), 0.09, tilt).finished
			await get_tree().create_timer(0.07).timeout
			_wrist(_right, Vector3.ZERO, 0.2)
			await _move(_right, reach + Vector3(0, 0, 0.02), 0.18, tilt).finished
		"plug":
			await _move(_right, reach + Vector3(0, 0, -0.12), 0.16, tilt).finished
			_item.reparent(self)
			await _move(_right, reach + Vector3(0, -0.02, 0.05), 0.2, tilt).finished
		"pull":
			await _move(_right, reach + Vector3(0, -0.14, 0.12), 0.3, tilt + Vector3(-0.3, 0, 0)).finished
		"take":
			# it comes away in the hand: the thing itself is gone from where it lay, and is
			# lifted to the eye before anything is read
			if game.kit.props.has(id):
				(game.kit.props[id] as Node3D).visible = false
			_hold_item("slab" if id == "handheld" else "paper")
			_wrist(_right, Vector3(0.25, 0.1, 0.0), 0.35)
			await _move(_right, Vector3(0.07, -0.17, -0.34), 0.38, Vector3(0.75, 0.3, 0.0)).finished
			await get_tree().create_timer(0.12).timeout
			hold = false
			game.story.on_use(id)
		"drop":
			await _move(_right, reach + Vector3(0, -0.1, -0.05), 0.2, tilt).finished
			_hold_item("")
		"swap":
			# the dead drive comes out, the spare goes in
			_hold_item("drive")
			await _move(_right, reach + Vector3(0, 0, 0.2), 0.45, tilt).finished
			await _move(_right, Vector3(0.34, -0.3, -0.34), 0.3, tilt).finished
			await _move(_right, reach + Vector3(0, 0, 0.2), 0.3, tilt).finished
			await _move(_right, reach + Vector3(0, 0, -0.04), 0.4, tilt).finished
			_hold_item("")
			await _move(_right, reach + Vector3(0, 0, -0.08), 0.1, tilt).finished
		"lift":
			_move(_left, reach * side + Vector3(0, 0.16, 0.06), 0.4, Vector3(-0.2, -0.15, 0.0))
			await _move(_right, reach + Vector3(0, 0.16, 0.06), 0.4, Vector3(-0.2, 0.15, 0.0)).finished
		"climb":
			_move(_left, reach * side + Vector3(0, -0.2, 0.1), 0.35, tilt * Vector3(1, -1, 1))
			await _move(_right, reach + Vector3(0, 0.08, -0.05), 0.35, tilt).finished
	pl.lean_to(0.0, 0.35)
	_wrist(_right, Vector3.ZERO, 0.25)
	_wrist(_left, Vector3.ZERO, 0.25)
	_pose(_right, "relaxed", 0.25)
	_pose(_left, "relaxed", 0.25)
	_move(_left, REST * side, 0.3)
	await _move(_right, REST, 0.3).finished
	if _item.get_parent() == self:
		_item.reparent(_right.get_meta("hand"))
	_hold_item("")
	visible = false
	_two = false
	busy = false
