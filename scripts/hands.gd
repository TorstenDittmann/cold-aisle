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
	"job_ups": "press", "job_mmr": "plug", "job_plant": "pull",
	"hatch_b": "lift", "hatch_mmr": "lift", "hatch_cage": "lift",
	"hatch_m": "climb", "hatch_h_up": "climb", "hatch_c": "climb",
}

var game: Node
var hold := false     # the player is kept still until the hand has reached
var busy := false

var _right: Node3D
var _left: Node3D
var _item: MeshInstance3D
## The badge card, and where it sits in the closed right hand (from the arm's grip point):
## level with the crease between thumb and first finger, its back third inside the fist.
const CARD := Vector3(0.056, 0.003, 0.088)
const CARD_AT := Vector3(-0.042, -0.04, -0.115)
const CARD_TURN := Vector3(0.0, -0.175, -0.14)     # turned 10° in across the knuckles, rolled 8° with the thumb
var _items := {}
var _meshes := {}

## The torch is a real thing too: held low in the left fist, lens out of the little-finger
## side, the way a guard carries one. The beam comes from its lens and follows the hand.
const TORCH_AT := Vector3(-0.2, -0.185, -0.58)    # where the lens is held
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
		"card": [CARD, _mat(Color(0.8, 0.8, 0.76), 0.2)],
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
	var glove := _mat(Color(0.6, 0.47, 0.29), 0.0)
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
	# one sculpted piece: a left hand closed round the barrel, thumb along the top, the
	# forearm running back and down to the left. It is sized by the torch's own head and
	# hung from its lens, because the lens is where the light comes from.
	var scene: PackedScene = load("res://models/hand_torch.glb")
	var src: MeshInstance3D = scene.instantiate().find_children("*", "MeshInstance3D", true, false)[0]
	# the model came out as a right hand; mirrored it is a left one, and rolled so the back
	# of the hand is up and the forearm comes from below and a little to the left
	var turn := Basis(Vector3.BACK, deg_to_rad(-104.0)) * Basis.from_scale(Vector3(-1, 1, 1)) * Basis.from_euler(Vector3(0, deg_to_rad(-115.0), 0))
	var lo := Vector3.INF
	var hi := -Vector3.INF
	var pts: PackedVector3Array = src.mesh.get_faces()
	for q in range(0, pts.size(), 3):
		var v := turn * pts[q]
		lo = lo.min(v)
		hi = hi.max(v)
	var cut := lo.z + (hi.z - lo.z) * 0.03
	var a := Vector3.INF
	var b := -Vector3.INF
	for q in range(0, pts.size(), 3):
		var v := turn * pts[q]
		if v.z < cut:
			a = a.min(v)
			b = b.max(v)
	var k := 0.039 / maxf(b.x - a.x, 0.001)
	var lens_at := Vector3((a.x + b.x) * 0.5, (a.y + b.y) * 0.5, lo.z)
	# where the sleeve was cut, and which way the forearm runs: it is carried on from there
	var far := 0.0
	for q in range(0, pts.size(), 3):
		far = maxf(far, (turn * pts[q]).distance_to(lens_at))
	var elbow := Vector3.ZERO
	var mid := Vector3.ZERO
	var en := 0
	var mn := 0
	for q in range(0, pts.size(), 3):
		var v := turn * pts[q]
		var dd := v.distance_to(lens_at) / far
		if dd > 0.9:
			elbow += v
			en += 1
		elif dd > 0.6 and dd < 0.72:
			mid += v
			mn += 1
	elbow = (elbow / maxf(en, 1) - lens_at) * k
	mid = (mid / maxf(mn, 1) - lens_at) * k
	var m := ShaderMaterial.new()
	m.shader = load("res://shaders/hand.gdshader")
	m.set_shader_parameter("tex", (src.mesh.surface_get_material(0) as BaseMaterial3D).albedo_texture)
	m.set_shader_parameter("use_tex", 1.0)
	m.set_shader_parameter("colour", Color(1.25, 1.2, 1.15))
	m.set_shader_parameter("glow", 0.07)
	var mi := MeshInstance3D.new()
	mi.mesh = src.mesh
	mi.material_override = m
	mi.transform = Transform3D(turn.scaled(Vector3.ONE * k), -lens_at * k)
	mi.layers = 0xFFFFF
	mi.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_OFF
	_rig.add_child(mi)
	_sleeve_on(_rig, elbow, (elbow - mid).normalized(), 0.05)
	var lens := StandardMaterial3D.new()
	lens.shading_mode = BaseMaterial3D.SHADING_MODE_UNSHADED
	lens.albedo_color = Color(0.86, 0.93, 1.0)
	var disc := _round(_rig, Vector3(0, 0, -0.001), 0.017, 0.017, 0.002, lens, Basis(Vector3.RIGHT, PI * 0.5))
	disc.mesh.material = lens
	_lens = disc
	_rig.position = TORCH_AT
	_lens_at = TORCH_AT
	_rig.visible = false


## Carry a sleeve on past where its model was cut, back towards the shoulder, so that no
## reach or turn can ever bring the end of an arm into view.
func _sleeve_on(parent: Node3D, from: Vector3, along: Vector3, radius: float) -> void:
	var cloth := _mat(Color(0.085, 0.088, 0.098), 0.0)
	var up := Vector3.UP if absf(along.y) < 0.9 else Vector3.RIGHT
	var turn := Basis.looking_at(along, up) * Basis(Vector3.RIGHT, -PI * 0.5)     # the cylinder's length along the arm
	_round(parent, from + along * 0.38, radius * 0.97, radius * 1.25, 0.86, cloth, turn)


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


## A forearm in a fleece sleeve and a leather work glove, pointing away from the eye.
## The hands are sculpted models, one for each thing a hand does (open, relaxed, pointing,
## closed); _pose() changes between them. They are all right hands: the left is mirrored.
## Each entry: how to turn the model so fingers point away, palm down, thumb inside; how
## far in front of the grip point its foremost tip reaches, so the wrist sits at the same
## place in every pose; a size trim; and whether the model came out as a left hand.
const WR := 0.04      # the wrist, this far back from where the arm is held
const HAND_FIX := {
	"open": [Vector3(0, 180, 90), -0.15, 1.0, false],
	"relaxed": [Vector3(0, 180, 0), -0.13, 1.0, true],
	"point": [Vector3(0, -90, 0), -0.15, 1.0, true],
	"fist": [Vector3(90, -90, 0), -0.075, 1.0, false],
}
const SLEEVE_W := 0.1   # every model is sized so its sleeve is this wide at the elbow end


func _hand_shape(pose: String) -> Node3D:
	if not _meshes.has(pose):
		var scene: PackedScene = load("res://models/hand_%s.glb" % pose)
		var src: MeshInstance3D = scene.instantiate().find_children("*", "MeshInstance3D", true, false)[0]
		var fix: Array = HAND_FIX[pose]
		var e: Vector3 = fix[0]
		var turn := Basis.from_euler(Vector3(deg_to_rad(e.x), deg_to_rad(e.y), deg_to_rad(e.z)))
		if fix[3]:
			turn = Basis.from_scale(Vector3(-1, 1, 1)) * turn
		# measure it once turned: the far end is the elbow, and the sleeve there sets the size
		var lo := Vector3.INF
		var hi := -Vector3.INF
		var pts: PackedVector3Array = src.mesh.get_faces()
		for q in range(0, pts.size(), 3):
			var v := turn * pts[q]
			lo = lo.min(v)
			hi = hi.max(v)
		var cut := hi.z - (hi.z - lo.z) * 0.12
		var x0 := INF
		var x1 := -INF
		var y0 := INF
		var y1 := -INF
		for q in range(0, pts.size(), 3):
			var v := turn * pts[q]
			if v.z > cut:
				x0 = minf(x0, v.x)
				x1 = maxf(x1, v.x)
				y0 = minf(y0, v.y)
				y1 = maxf(y1, v.y)
		var k: float = SLEEVE_W / maxf(x1 - x0, 0.001) * float(fix[2])
		# the middle of the sleeve runs down the z axis, and the fingertips start at a known place
		var at := Vector3(-(x0 + x1) * 0.5, -(y0 + y1) * 0.5, -lo.z) * k + Vector3(0, 0, float(fix[1]))
		var m := ShaderMaterial.new()
		m.shader = load("res://shaders/hand.gdshader")
		var from: BaseMaterial3D = src.mesh.surface_get_material(0)
		m.set_shader_parameter("tex", from.albedo_texture)
		m.set_shader_parameter("use_tex", 1.0)
		m.set_shader_parameter("colour", Color(1.25, 1.2, 1.15))
		m.set_shader_parameter("glow", 0.07)
		_meshes[pose] = [src.mesh, Transform3D(turn.scaled(Vector3.ONE * k), at), m, (hi.z - lo.z) * k + float(fix[1])]
	var got: Array = _meshes[pose]
	var mi := MeshInstance3D.new()
	mi.mesh = got[0]
	mi.transform = got[1]
	mi.material_override = got[2]
	mi.layers = 0xFFFFF
	mi.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_OFF
	var whole := Node3D.new()
	whole.add_child(mi)
	_sleeve_on(whole, Vector3(0, 0, float(got[3])), Vector3(0, -0.12, 1).normalized(), SLEEVE_W * 0.5)
	return whole


func _arm(side: float) -> Node3D:
	var n := Node3D.new()
	var skin := Node3D.new()
	skin.scale = Vector3(side, 1, 1)
	skin.position = Vector3(0, 0.025, -0.045)     # a sculpted arm is longer than it looks: bring the hand up into view
	n.add_child(skin)
	var shapes := {}
	for pose: String in HAND_FIX:
		var mi := _hand_shape(pose)
		mi.visible = false
		skin.add_child(mi)
		shapes[pose] = mi
	var h := Node3D.new()            # where a held thing sits
	h.position = Vector3(0, 0, WR)
	n.add_child(h)
	n.set_meta("shapes", shapes)
	n.set_meta("skin", skin)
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


## Change what a hand is doing: relaxed, open (flat, to lift or push), point (one finger
## out, to press), grip (closed round something). The change lands part-way through the
## move, when the hand is travelling fastest and the eye does not catch it.
func _pose(arm: Node3D, pose: String, secs := 0.18) -> void:
	var which: String = {"relaxed": "relaxed", "open": "open", "point": "point", "grip": "fist", "pinch": "fist", "torch": "fist"}[pose]
	arm.set_meta("pose", which)
	if secs > 0.0 and is_inside_tree():
		await get_tree().create_timer(secs * 0.45).timeout
		if arm.get_meta("pose") != which:
			return
	var shapes: Dictionary = arm.get_meta("shapes")
	for id: String in shapes:
		(shapes[id] as Node3D).visible = id == which


## Roll the hand about its wrist: x nods it down (negative) or back (positive), y swings it.
func _wrist(arm: Node3D, bend: Vector3, secs := 0.2) -> void:
	var skin: Node3D = arm.get_meta("skin")
	create_tween().set_trans(Tween.TRANS_SINE).set_ease(Tween.EASE_IN_OUT).tween_property(skin, "rotation", bend * 0.6, secs)


## Badge a door. You step up to the reader and the card goes into its slot: once started
## it is carried through, and the door answers when the card is home.
func swipe(door: Node) -> void:
	if busy:
		return
	if door.is_open():
		door.badge()
		return
	var pl: CharacterBody3D = game.player
	var cam: Camera3D = get_parent()
	busy = true
	hold = true
	if game.handheld.raised:
		game.handheld.toggle()
	var slot: Array = door.reader_slot(pl.global_position)
	var at: Vector3 = slot[0]
	var n: Vector3 = slot[1]
	# square on to the reader, at arm's length
	pl.walk_to = Vector3(at.x, pl.global_position.y, at.z) + n * 0.72
	var waited := 0.0
	while pl.walk_to != Vector3.INF and waited < 1.0:
		await get_tree().physics_frame
		waited += get_physics_process_delta_time()
	pl.walk_to = Vector3.INF
	pl.face(at + Vector3(0, 0.16, 0), 0.3)
	visible = true
	_right.position = REST + Vector3(-0.1, 0.25, 0.0)
	_right.rotation = Vector3.ZERO
	_left.position = REST * Vector3(-1, 1, 1)
	_pose(_right, "grip", 0.0)
	_hold_item("card")
	game.sound.play("cloth%d" % (randi() % 2), -16.0, 1.1)
	await get_tree().create_timer(0.32).timeout
	# the card goes in level and square to the slot, and the hand follows from how it holds
	# the card: the forearm ends up angled a little in from the right, the wrist rolled a touch
	var into := Basis.looking_at(-n, Vector3.UP) * _item.basis.inverse()
	var tip := Vector3(0, 0, WR) + _item.position + _item.basis * Vector3(0, 0, -CARD.z * 0.5)
	var home := Transform3D(into, at - n * 0.03 - into * tip)
	var before := Transform3D(into, at + n * 0.07 - into * tip)
	var inv := cam.global_transform.affine_inverse()
	var a := inv * before
	var b := inv * home
	await _move(_right, a.origin, 0.3, a.basis.get_euler()).finished
	await _move(_right, b.origin, 0.16, b.basis.get_euler()).finished
	game.sound.play("click_m", -10.0, 1.3)
	await get_tree().create_timer(0.16).timeout
	door.badge()
	await get_tree().create_timer(0.3).timeout
	await _move(_right, a.origin, 0.14, a.basis.get_euler()).finished
	hold = false
	pl.lean_to(0.0, 0.3)
	await _move(_right, REST, 0.3).finished
	_hold_item("")
	_pose(_right, "relaxed", 0.0)
	visible = false
	busy = false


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
	_item.basis = Basis()
	if id == "card":
		# a key grip: the back of the card is clamped between the pad of the thumb and the
		# side of the curled first finger, and the rest sticks out forward from that gap
		_item.position = CARD_AT - Vector3(0, 0, WR)
		_item.basis = Basis.from_euler(CARD_TURN)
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
