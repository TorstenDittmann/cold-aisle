extends RefCounted
## The air around the figure: a card of bent light that stands in front of it, like the shimmer
## over a lighter's flame (see shaders/figure_haze.gdshader). Every figure shares one material.

const SHADER := preload("res://shaders/figure_haze.gdshader")

static var _mat: ShaderMaterial


static func material() -> ShaderMaterial:
	if _mat == null:
		_mat = ShaderMaterial.new()
		_mat.shader = SHADER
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
	fig.add_child(card)
	return card
