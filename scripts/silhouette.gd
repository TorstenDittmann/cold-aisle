extends Node3D
## The body of the thing in the hall, and of everything that looks like it. It is drawn in one
## flat colour, so only its outline counts, and the outline is a person's gone wrong: a head a
## little too small on a neck a little too long, shoulders narrower than the hips should
## allow, and arms that hang past the knees and end in long fingers.
##
## Every joint is a pivot, so it can be posed. Whoever owns it sets the four numbers below
## every frame (figure.gd does, while it walks); left alone it stands and breathes, and now
## and then its head moves when nothing else does.

const HIP_Y := 1.08

var walk_phase := 0.0   # radians: one full turn is two steps
var walk := 0.0         # 0 standing, 1 full stride
var hunch := 0.0        # 0 upright, 1 bent forward from the chest, as when it hunts
var reach := 0.0        # 0 arms hang, 1 both arms come up towards whatever is in front of it
var look_yaw := 0.0     # radians the head is turned, on top of its own idle movement

var _mat: Material
var _j := {}            # joint name -> Node3D
var _t := 0.0
var _twitch := 0.0      # current extra tilt of the head
var _twitch_to := 0.0
var _twitch_t := 2.0


## Make a body in `mat`. Call once, before it is added anywhere.
func build(mat: Material) -> void:
	_mat = mat
	name = "Body"
	var hips := _joint(self, "hips", Vector3(0, HIP_Y, 0))
	_limb(hips, Vector3(0, 0.02, 0), 0.1, 0.12, 0.16, true)                 # pelvis
	var spine := _joint(hips, "spine", Vector3(0, 0.05, 0))
	_taper(spine, 0.62, 0.105, 0.155, Vector3(0, 0.31, 0))                  # torso, wider at the top
	var chest := _joint(spine, "chest", Vector3(0, 0.6, 0.01))
	_limb(chest, Vector3.ZERO, 0.055, 0.4, 0.0, false, Vector3(0, 0, PI * 0.5))   # the line of the shoulders
	var neck := _joint(chest, "neck", Vector3(0, 0.02, 0.02))
	_taper(neck, 0.24, 0.036, 0.03, Vector3(0, 0.12, 0))
	var head := _joint(neck, "head", Vector3(0, 0.24, 0))
	var skull := SphereMesh.new()
	skull.radius = 0.088
	skull.height = 0.25
	skull.radial_segments = 12
	skull.rings = 6
	_mesh(head, skull, Vector3(0, 0.1, 0.012))
	for s: float in [-1.0, 1.0]:
		var side := "l" if s < 0.0 else "r"
		var sh := _joint(chest, "shoulder_" + side, Vector3(s * 0.2, -0.01, 0))
		_taper(sh, 0.44, 0.04, 0.032, Vector3(0, -0.22, 0))
		var el := _joint(sh, "elbow_" + side, Vector3(0, -0.44, 0))
		_taper(el, 0.48, 0.03, 0.022, Vector3(0, -0.24, 0))
		var wr := _joint(el, "wrist_" + side, Vector3(0, -0.48, 0))
		var palm := BoxMesh.new()
		palm.size = Vector3(0.016, 0.1, 0.06)
		_mesh(wr, palm, Vector3(0, -0.05, 0))
		for f in 4:
			var fg := _joint(wr, "finger_%s%d" % [side, f], Vector3(0, -0.095, -0.024 + f * 0.016))
			_taper(fg, 0.17 - absf(f - 1.5) * 0.025, 0.007, 0.004, Vector3(0, -0.08, 0))
		var hp := _joint(hips, "hip_" + side, Vector3(s * 0.085, -0.02, 0))
		_taper(hp, 0.53, 0.05, 0.038, Vector3(0, -0.265, 0))
		var kn := _joint(hp, "knee_" + side, Vector3(0, -0.53, 0))
		_taper(kn, 0.5, 0.036, 0.026, Vector3(0, -0.25, 0))
		var an := _joint(kn, "ankle_" + side, Vector3(0, -0.5, 0))
		var foot := BoxMesh.new()
		foot.size = Vector3(0.06, 0.035, 0.2)
		_mesh(an, foot, Vector3(0, -0.012, 0.05))
	_pose(0.0)


## Paint every part in `mat`: a reflection is grey where the thing itself is black.
func paint(mat: Material) -> void:
	_mat = mat
	for m in find_children("*", "MeshInstance3D", true, false):
		(m as MeshInstance3D).material_override = mat


func _joint(parent: Node3D, id: String, at: Vector3) -> Node3D:
	var n := Node3D.new()
	n.name = id
	n.position = at
	parent.add_child(n)
	_j[id] = n
	return n


func _mesh(parent: Node3D, mesh: Mesh, at: Vector3, rot := Vector3.ZERO) -> MeshInstance3D:
	var m := MeshInstance3D.new()
	m.mesh = mesh
	m.material_override = _mat
	m.position = at
	m.rotation = rot
	m.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_OFF
	parent.add_child(m)
	return m


func _taper(parent: Node3D, length: float, top: float, bottom: float, at: Vector3) -> void:
	var c := CylinderMesh.new()
	c.height = length
	c.top_radius = top
	c.bottom_radius = bottom
	c.radial_segments = 8
	c.rings = 1
	_mesh(parent, c, at)


func _limb(parent: Node3D, at: Vector3, radius: float, length: float, depth: float, box: bool, rot := Vector3.ZERO) -> void:
	if box:
		var b := BoxMesh.new()
		b.size = Vector3(length * 1.6, radius, depth)
		_mesh(parent, b, at, rot)
	else:
		var c := CapsuleMesh.new()
		c.radius = radius
		c.height = length
		c.radial_segments = 8
		c.rings = 2
		_mesh(parent, c, at, rot)


## The joints of a copy made with duplicate() are found again by name.
func _joint_of(id: String) -> Node3D:
	if _j.is_empty():
		for n in find_children("*", "Node3D", true, false):
			if not (n is MeshInstance3D):
				_j[String(n.name)] = n
	return _j.get(id)


func _process(delta: float) -> void:
	if not is_visible_in_tree():
		return
	_t += delta
	# the head: still for a long while, then it moves, quickly, a little too far
	_twitch_t -= delta
	if _twitch_t <= 0.0:
		_twitch_t = randf_range(1.6, 5.5) if walk < 0.2 else randf_range(3.0, 8.0)
		_twitch_to = randf_range(-0.5, 0.5) if _twitch_to == 0.0 or randf() < 0.6 else 0.0
	_twitch = lerpf(_twitch, _twitch_to, 1.0 - exp(-14.0 * delta))
	_pose(delta)


func _pose(_delta: float) -> void:
	var hips := _joint_of("hips")
	if hips == null:
		return
	var w := walk
	var p := walk_phase
	var breathe := sin(_t * 1.1) * 0.012 * (1.0 - w)
	# it does not bob like a person: the hips dip on each step and catch late
	hips.position.y = HIP_Y - absf(sin(p)) * 0.045 * w - 0.06 * hunch - 0.03 * reach
	hips.rotation = Vector3(0, sin(p) * 0.09 * w, sin(p) * 0.05 * w)
	_joint_of("spine").rotation = Vector3(0.12 + 0.35 * hunch + breathe, -sin(p) * 0.07 * w, 0)
	_joint_of("chest").rotation = Vector3(0.1 + 0.3 * hunch + 0.25 * reach, 0, 0)
	_joint_of("neck").rotation = Vector3(0.35 - 0.3 * hunch - 0.3 * reach, 0, 0)
	_joint_of("head").rotation = Vector3(-0.05 + 0.15 * hunch, look_yaw + _twitch * 0.6, 0.32 + _twitch * 0.5)
	for s: float in [-1.0, 1.0]:
		var side := "l" if s < 0.0 else "r"
		var ph := p + (0.0 if s < 0.0 else PI)
		# legs: a long stride, the knee folding through the swing
		var swing := sin(ph)
		_joint_of("hip_" + side).rotation = Vector3(-swing * 0.42 * w + 0.2 * hunch, 0, s * 0.02)
		_joint_of("knee_" + side).rotation = Vector3(maxf(0.0, cos(ph + 0.4)) * 0.7 * w + 0.15 * hunch, 0, 0)
		_joint_of("ankle_" + side).rotation = Vector3(-maxf(0.0, -cos(ph)) * 0.3 * w, 0, 0)
		# arms: they do not swing with the walk. They hang, and come up only to take hold
		var hang := 0.06 + sin(_t * 0.7 + s) * 0.015
		_joint_of("shoulder_" + side).rotation = Vector3(-(hang + reach * 1.7) - 0.25 * hunch, 0, s * (0.06 + 0.05 * reach))
		_joint_of("elbow_" + side).rotation = Vector3(-0.08 - reach * 0.25, 0, 0)
		_joint_of("wrist_" + side).rotation = Vector3(0, 0, s * 0.1)
		for f in 4:
			var fg := _joint_of("finger_%s%d" % [side, f])
			if fg:
				fg.rotation = Vector3(-0.15 - 0.25 * reach + sin(_t * 3.0 + f) * 0.03 * reach, 0, 0)
