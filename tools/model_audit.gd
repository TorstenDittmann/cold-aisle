extends SceneTree
## Geometry audit of every model in models/: prints per-model stats.
##   godot --headless --path . -s tools/model_audit.gd

func _init() -> void:
	var dir := DirAccess.open("res://models")
	var ids: Array = []
	for f in dir.get_files():
		if f.ends_with(".glb"):
			ids.append(f.get_basename())
	ids.sort()
	print("%-18s %6s %6s %5s %5s %6s %6s %6s %6s %6s %6s" % ["model", "tris", "verts", "nodes", "skin", "degen", "flipN", "badN", "border", "nonman", "uvmax"])
	for id: String in ids:
		var scene: PackedScene = load("res://models/%s.glb" % id)
		var root: Node3D = scene.instantiate()
		var mis := root.find_children("*", "MeshInstance3D", true, false)
		var skins := root.find_children("*", "Skeleton3D", true, false).size()
		var mi: MeshInstance3D = mis[0]
		var xf := Transform3D()
		var n: Node3D = mi
		while n != null:
			xf = n.transform * xf
			n = n.get_parent() as Node3D
		var mesh: Mesh = mi.mesh
		var arr := mesh.surface_get_arrays(0)
		var vs: PackedVector3Array = arr[Mesh.ARRAY_VERTEX]
		var ns: PackedVector3Array = arr[Mesh.ARRAY_NORMAL]
		var uv: PackedVector2Array = arr[Mesh.ARRAY_TEX_UV] if arr[Mesh.ARRAY_TEX_UV] != null else PackedVector2Array()
		var ix: PackedInt32Array = arr[Mesh.ARRAY_INDEX] if arr[Mesh.ARRAY_INDEX] != null else PackedInt32Array()
		if ix.is_empty():
			for q in vs.size():
				ix.append(q)
		var aabb := mesh.get_aabb()
		var diag := aabb.size.length()
		var degen := 0
		var flip := 0
		var badn := 0
		var edges := {}
		var ratios: Array = []
		# position-welded edges, so UV seams do not count as holes
		var key := {}
		var pid := PackedInt32Array()
		pid.resize(vs.size())
		for q in vs.size():
			var k := Vector3i((vs[q] / diag * 100000.0).round())
			if not key.has(k):
				key[k] = key.size()
			pid[q] = key[k]
		for t in range(0, ix.size(), 3):
			var a := vs[ix[t]]
			var b := vs[ix[t + 1]]
			var c := vs[ix[t + 2]]
			var fn := (b - a).cross(c - a)
			var area := fn.length() * 0.5
			if area < diag * diag * 1e-9:
				degen += 1
				continue
			fn = fn.normalized()
			var vn := (ns[ix[t]] + ns[ix[t + 1]] + ns[ix[t + 2]])
			# Godot winds front faces clockwise, so this face normal points inwards; a vertex
			# normal that agrees with it means the face is turned inside out
			if vn.length() > 0.0 and vn.normalized().dot(fn) > 0.2:
				flip += 1
			for j in 3:
				var nn := ns[ix[t + j]]
				if not nn.is_finite() or absf(nn.length() - 1.0) > 0.05:
					badn += 1
			for j in 3:
				var p0 := pid[ix[t + j]]
				var p1 := pid[ix[t + (j + 1) % 3]]
				var e := Vector2i(mini(p0, p1), maxi(p0, p1))
				edges[e] = int(edges.get(e, 0)) + 1
			if not uv.is_empty():
				var ua := uv[ix[t]]
				var ub := uv[ix[t + 1]]
				var uc := uv[ix[t + 2]]
				var uarea := absf((ub - ua).cross(uc - ua)) * 0.5
				if uarea > 0.0:
					ratios.append(area / uarea)
		var border := 0
		var nonman := 0
		for e in edges:
			if edges[e] == 1:
				border += 1
			elif edges[e] > 2:
				nonman += 1
		var uvmax := 0.0
		if ratios.size() > 0:
			ratios.sort()
			var med: float = ratios[ratios.size() / 2]
			uvmax = float(ratios[int(ratios.size() * 0.995)]) / med
		var s := xf.basis.get_scale()
		print("%-18s %6d %6d %5d %5d %6d %6d %6d %6d %6d %6.1f  scale=(%.2f %.2f %.2f) size=(%.2f %.2f %.2f)'" % [id, ix.size() / 3, vs.size(), mis.size(), skins, degen, flip, badn, border, nonman, uvmax, s.x, s.y, s.z, aabb.size.x, aabb.size.y, aabb.size.z])
		root.free()
	quit()
