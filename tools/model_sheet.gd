extends SceneTree
## Renders every model in models/ as the game builds it (top row) and as it was made,
## scaled evenly (bottom row), from the front, three-quarter, side and above.
##   xvfb-run -a godot --rendering-driver opengl3 --path . -s tools/model_sheet.gd -- --out=DIR [--only=a,b]

const Build := preload("res://scripts/build.gd")
const W := 320
const VIEWS := [Vector2(0, 8), Vector2(40, 18), Vector2(90, 8), Vector2(200, 30), Vector2(30, 70)]

var out := "user://sheet"
var only: PackedStringArray = []


func _initialize() -> void:
	for a in OS.get_cmdline_user_args():
		if a.begins_with("--out="):
			out = a.substr(6)
		elif a.begins_with("--only="):
			only = a.substr(7).split(",")
	DirAccess.make_dir_recursive_absolute(out)
	_run.call_deferred()


func _run() -> void:
	root.size = Vector2i(W, W)
	var b := Build.new()
	var env := WorldEnvironment.new()
	env.environment = Environment.new()
	env.environment.background_mode = Environment.BG_COLOR
	env.environment.background_color = Color(0.32, 0.34, 0.36)
	env.environment.ambient_light_source = Environment.AMBIENT_SOURCE_COLOR
	env.environment.ambient_light_color = Color(0.5, 0.5, 0.52)
	env.environment.ambient_light_energy = 0.7
	root.add_child(env)
	var sun := DirectionalLight3D.new()
	sun.rotation_degrees = Vector3(-50, 35, 0)
	sun.light_energy = 1.3
	root.add_child(sun)
	var fill := DirectionalLight3D.new()
	fill.rotation_degrees = Vector3(-20, 200, 0)
	fill.light_energy = 0.5
	root.add_child(fill)
	var cam := Camera3D.new()
	cam.fov = 35
	root.add_child(cam)
	var dir := DirAccess.open("res://models")
	var ids: Array = []
	for f in dir.get_files():
		if f.ends_with(".glb") and (only.is_empty() or f.get_basename() in only):
			ids.append(f.get_basename())
	ids.sort()
	for id: String in ids:
		var holder := Node3D.new()
		root.add_child(holder)
		var game := MeshInstance3D.new()
		var raw: Node3D = (load("res://models/%s.glb" % id) as PackedScene).instantiate()
		var size: Vector3
		if id.begins_with("hand_"):
			game = null
		else:
			var d: Dictionary = b._model(id)
			game.mesh = d["mesh"]
			game.transform = d["base"]
			size = d["size"]
		# the raw model, scaled evenly to the game's height and stood on the floor
		var rmi: MeshInstance3D = raw.find_children("*", "MeshInstance3D", true, false)[0]
		var rx := Transform3D()
		var n: Node3D = rmi
		while n != null:
			rx = n.transform * rx
			n = n.get_parent() as Node3D
		var rb: AABB = rx * rmi.mesh.get_aabb()
		var turn := Basis(Vector3.UP, float(Build.MODEL_TURN.get(id, 0.0)))
		rb = Transform3D(turn, Vector3.ZERO) * rb
		var h := size.y if game else rb.size.y
		var rk := h / rb.size.y
		var rmesh := MeshInstance3D.new()
		rmesh.mesh = rmi.mesh
		rmesh.transform = Transform3D(Basis.from_scale(Vector3.ONE * rk), -Vector3(rb.get_center().x, rb.position.y, rb.get_center().z) * rk) * Transform3D(turn, Vector3.ZERO) * rx
		raw.free()
		var rsize := rb.size * rk
		var span := maxf(size.length() if game else 0.0, rsize.length())
		var sheet := Image.create(W * VIEWS.size(), W * 2, false, Image.FORMAT_RGB8)
		for row in 2:
			var node: MeshInstance3D = game if row == 0 else rmesh
			if node == null:
				continue
			holder.add_child(node)
			var hh := (size.y if row == 0 else rsize.y)
			for v in VIEWS.size():
				var yaw := deg_to_rad(VIEWS[v].x)
				var pitch := deg_to_rad(VIEWS[v].y)
				var target := Vector3(0, hh * 0.5, 0)
				var dist := span * 0.5 / tan(deg_to_rad(cam.fov * 0.5)) * 1.12
				cam.position = target + Vector3(sin(yaw) * cos(pitch), sin(pitch), cos(yaw) * cos(pitch)) * dist
				cam.look_at(target)
				cam.near = dist * 0.02
				cam.far = dist * 4.0
				await process_frame
				await process_frame
				await RenderingServer.frame_post_draw
				var img := root.get_texture().get_image()
				img.convert(Image.FORMAT_RGB8)
				sheet.blit_rect(img, Rect2i(0, 0, W, W), Vector2i(v * W, row * W))
			holder.remove_child(node)
		sheet.save_png("%s/%s.png" % [out, id])
		print("SHEET %s game=%s raw=%s" % [id, size, rsize])
		holder.queue_free()
	quit()
