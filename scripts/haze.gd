extends RefCounted
## The air around the figure: a card of bent light that stands in front of it (see
## shaders/figure_haze.gdshader). Every figure shares one material, so one choice changes them
## all. H cycles the looks in play, `--haze=N` picks one from the command line; 0 is none.

const SHADER := preload("res://shaders/figure_haze.gdshader")
const NAMES := [
	"none", "lighter", "outline ripple", "plume", "lens", "prism",
	"bad signal", "boiling edge", "drain", "cold", "pulse",
]

static var variant := 1
static var _mat: ShaderMaterial
static var _cards: Array[MeshInstance3D] = []


static func material() -> ShaderMaterial:
	if _mat == null:
		_mat = ShaderMaterial.new()
		_mat.shader = SHADER
		_mat.set_shader_parameter("variant", variant)
	return _mat


## Give a figure its air. The card is drawn by the shader wherever the figure stands.
static func attach(fig: Node3D) -> MeshInstance3D:
	var quad := QuadMesh.new()
	quad.size = Vector2(1, 1)
	var card := MeshInstance3D.new()
	card.name = "Haze"
	card.mesh = quad
	card.material_override = material()
	card.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_OFF
	card.custom_aabb = AABB(Vector3(-1.6, -0.5, -1.6), Vector3(3.2, 4.0, 3.2))   # the shader moves it
	card.visible = variant > 0
	fig.add_child(card)
	_cards.append(card)
	return card


static func pick(v: int) -> void:
	variant = posmod(v, NAMES.size())
	material().set_shader_parameter("variant", variant)
	for c in _cards:
		if is_instance_valid(c):
			c.visible = variant > 0


static func label() -> String:
	return "haze %d: %s" % [variant, NAMES[variant]]
