extends Control
## The technician's handheld: tickets, the floor plan, the door log, messages and notes.
## It rises from the corner of the view; the building keeps running while you read it.

const PAGES := ["TICKETS", "PLAN", "DOOR LOG", "MESSAGES", "NOTES"]
const W := 400.0
const H := 600.0
const AMBER := "#ffb347"
const DIM := "#7f8791"

var game: Node
var foot: Label
var raised := false
var page := 0
var unread := {}        # page index -> true

var _panel: Panel
var _head: Label
var _chrome: Control
var _font: Font
var _body: RichTextLabel
var _plan: Control
var _rise := 0.0


func build(g: Node, mono: Font, mono_light: Font) -> void:
	game = g
	_font = mono
	set_anchors_and_offsets_preset(Control.PRESET_FULL_RECT)
	mouse_filter = Control.MOUSE_FILTER_IGNORE
	_panel = Panel.new()
	var sb := StyleBoxFlat.new()
	sb.bg_color = Color(0.03, 0.036, 0.044, 0.985)
	sb.set_corner_radius_all(5)
	_panel.add_theme_stylebox_override("panel", sb)
	_panel.size = Vector2(W, H)
	_panel.clip_contents = true
	_panel.mouse_filter = Control.MOUSE_FILTER_IGNORE
	add_child(_panel)

	# the backlight: an LCD is never one flat black, it is brighter towards the middle
	var lit := TextureRect.new()
	var grad := GradientTexture2D.new()
	grad.gradient = Gradient.new()
	grad.gradient.set_color(0, Color(0.3, 0.42, 0.55, 0.11))
	grad.gradient.set_color(1, Color(0.3, 0.42, 0.55, 0.0))
	grad.fill = GradientTexture2D.FILL_RADIAL
	grad.fill_from = Vector2(0.5, 0.42)
	grad.fill_to = Vector2(1.1, 1.0)
	grad.width = 64
	grad.height = 96
	lit.texture = grad
	lit.stretch_mode = TextureRect.STRETCH_SCALE
	lit.size = Vector2(W, H)
	lit.mouse_filter = Control.MOUSE_FILTER_IGNORE
	_panel.add_child(lit)

	_chrome = Control.new()
	_chrome.size = Vector2(W, H)
	_chrome.mouse_filter = Control.MOUSE_FILTER_IGNORE
	_chrome.draw.connect(_draw_chrome)
	_panel.add_child(_chrome)

	_head = Label.new()
	_head.add_theme_font_override("font", mono)
	_head.add_theme_font_size_override("font_size", 21)
	_head.position = Vector2(20, 34)
	_panel.add_child(_head)

	_body = RichTextLabel.new()
	_body.bbcode_enabled = true
	_body.scroll_active = false
	_body.add_theme_font_override("normal_font", mono_light)
	_body.add_theme_font_override("bold_font", mono)
	_body.add_theme_font_size_override("normal_font_size", 14)
	_body.add_theme_font_size_override("bold_font_size", 14)
	_body.add_theme_color_override("default_color", Color(0.86, 0.88, 0.9))
	_body.position = Vector2(20, 112)
	_body.size = Vector2(W - 40, H - 164)
	_body.mouse_filter = Control.MOUSE_FILTER_IGNORE
	_panel.add_child(_body)

	_plan = Control.new()
	_plan.position = Vector2(20, 122)
	_plan.size = Vector2(W - 40, 330)
	_plan.mouse_filter = Control.MOUSE_FILTER_IGNORE
	_plan.draw.connect(_draw_plan)
	_panel.add_child(_plan)

	foot = Label.new()
	foot.add_theme_font_override("font", mono)
	foot.add_theme_font_size_override("font_size", 11)
	foot.add_theme_color_override("font_color", Color(0.4, 0.42, 0.46))
	foot.text = "TAB or R  next page   ·   Q  put away"
	foot.position = Vector2(20, H - 44)
	_panel.add_child(foot)

	# glass: a soft band of the room caught across the screen, and a darker lower edge
	var glare := Polygon2D.new()
	glare.polygon = PackedVector2Array([Vector2(W * 0.52, 0), Vector2(W, 0), Vector2(W, H * 0.34), Vector2(W * 0.2, H)
		, Vector2(0, H), Vector2(0, H * 0.78)])
	glare.color = Color(0.75, 0.86, 1.0, 0.022)
	_panel.add_child(glare)
	visible = false


## The furniture of a real device: status bar, tabs with the current one underlined, a
## rule under them and the bar you swipe home from.
func _draw_chrome() -> void:
	var c := _chrome
	var dim := Color(0.5, 0.53, 0.57)
	var ink := Color(0.86, 0.88, 0.9)
	var amber := Color(1.0, 0.7, 0.28)
	c.draw_rect(Rect2(0, 0, W, 24), Color(0.0, 0.0, 0.0, 0.35))
	c.draw_string(_font, Vector2(20, 17), game.clock_text(), HORIZONTAL_ALIGNMENT_LEFT, -1, 12, ink)
	# signal: there is none under the floor
	var below: bool = game.player.global_position.y < -0.5
	var bars := 0 if below else (2 if game.story.act >= 4 else 3)
	for i in 4:
		var hgt := 3.0 + i * 2.5
		c.draw_rect(Rect2(W - 150 + i * 5, 18 - hgt, 3, hgt), ink if i < bars else Color(0.3, 0.32, 0.35))
	c.draw_string(_font, Vector2(W - 126, 17), "NO SIGNAL" if below else "HALDEN-OPS", HORIZONTAL_ALIGNMENT_LEFT, -1, 10, amber if below else dim)
	# battery: it was not charged for you, and the night is long
	var charge := clampf(0.46 - game.story.act * 0.05, 0.08, 1.0)
	c.draw_rect(Rect2(W - 44, 8, 22, 10), dim, false, 1.0)
	c.draw_rect(Rect2(W - 22, 11, 2, 4), dim)
	c.draw_rect(Rect2(W - 42, 10, 18.0 * charge, 6), amber if charge < 0.25 else ink)
	# tabs
	var tw := (W - 40.0) / PAGES.size()
	for i in PAGES.size():
		var x := 20.0 + i * tw
		var on := i == page
		var name: String = ["TICKETS", "PLAN", "DOORS", "MSGS", "NOTES"][i]
		c.draw_string(_font, Vector2(x, 88), name, HORIZONTAL_ALIGNMENT_CENTER, tw, 11, ink if on else dim)
		if on:
			c.draw_rect(Rect2(x + 8, 95, tw - 16, 2), amber)
		if unread.has(i):
			c.draw_circle(Vector2(x + tw - 9, 78), 3.0, amber)
	c.draw_rect(Rect2(0, 97, W, 1), Color(0.2, 0.22, 0.25))
	c.draw_rect(Rect2(20, 70, W - 40, 1), Color(0.13, 0.14, 0.16))
	c.draw_string(_font, Vector2(W - 150, 54), "BADGE 0417", HORIZONTAL_ALIGNMENT_RIGHT, 130, 11, dim)
	# home bar
	c.draw_rect(Rect2(W * 0.5 - 46, H - 13, 92, 4), Color(0.36, 0.38, 0.42))


func toggle() -> void:
	raised = not raised
	game.sound.play("cloth%d" % (randi() % 2), -14.0, 1.1)
	if raised:
		foot.visible = not game.touch.active
		# open on whatever is new
		for i in PAGES.size():
			if unread.has(i):
				page = i
				break
		unread.erase(page)
		refresh()


func next_page() -> void:
	page = (page + 1) % PAGES.size()
	unread.erase(page)
	refresh()


func mark(p: int) -> void:
	if raised and page == p:
		refresh()
	else:
		unread[p] = true


func _process(delta: float) -> void:
	_rise = move_toward(_rise, 1.0 if raised else 0.0, delta * 5.0)
	visible = _rise > 0.0
	if not visible:
		game.hands.hold_device(0.0, 0.0)
		return
	var ease_v := 1.0 - pow(1.0 - _rise, 3.0)
	# The device is a real object in the player's hand; this panel is its screen, laid
	# exactly over it at full resolution so the text stays sharp. On a touch screen the
	# round buttons keep the right-hand edge.
	var edge := 150.0 if game.touch.active else 84.0
	game.hands.hold_device(ease_v, edge / maxf(size.x, 1.0))
	var cam: Camera3D = game.player.camera
	var top: Array[Vector3] = game.hands.screen_top()
	var f := size / Vector2(game.view.size)
	var tl := cam.unproject_position(top[0]) * f
	var tr := cam.unproject_position(top[1]) * f
	var k := tl.distance_to(tr) / W
	_panel.scale = Vector2(k, k)
	_panel.rotation = (tr - tl).angle()
	_panel.position = tl
	_panel.modulate.a = clampf(ease_v * 4.0 - 2.4, 0.0, 1.0)
	_head.text = PAGES[page]
	_chrome.queue_redraw()
	if page == 1:
		_plan.queue_redraw()


func refresh() -> void:
	var st: Node = game.story
	_plan.visible = page == 1
	var t := ""
	match page:
		0:
			if st.tickets.is_empty():
				t = "[color=%s]No tickets.[/color]" % DIM
			for i in range(st.tickets.size() - 1, -1, -1):
				var tk: Dictionary = st.tickets[i]
				if tk["open"]:
					t += "[color=%s]● OPEN[/color]  [color=%s]#%s[/color]\n[b]%s[/b]\n%s\n\n" % [AMBER, DIM, tk["id"], tk["title"], tk["body"]]
				else:
					t += "[color=%s]✓ closed  #%s   %s[/color]\n" % [DIM, tk["id"], tk["title"]]
			if st.act >= 2:
				t += "\n[color=%s]WHEN YOU PASS[/color]\n" % DIM
				for id: String in st.JOBS:
					if st.jobs.has(id):
						t += "[color=%s]✓ %s[/color]\n" % [DIM, st.JOBS[id][0]]
					elif st.job_ghost == id:
						t += "[color=%s]✓ %s   closed %s · 0417[/color]\n" % [AMBER, st.JOBS[id][0], game.clock_text(st.job_ghost_t)]
					else:
						t += "○ %s\n[color=%s]%s[/color]\n" % [st.JOBS[id][0], DIM, st.JOBS[id][1]]
		1:
			t = "\n\n\n\n\n\n\n\n\n\n\n\n\n\n\n\n\n\n\n\n\n[color=%s]HALDEN DC-3 · GROUND FLOOR\nZone A rows A to N · Zone B rows A to N[/color]" % DIM
		2:
			if not st.flags.has("log"):
				t = "[color=%s]DOOR LOG\nNo access. Ask the operations desk.[/color]" % DIM
			else:
				var lines: Array = st.log.duplicate()
				lines.sort_custom(func(a: Dictionary, b: Dictionary) -> bool: return a["t"] < b["t"])
				var from := maxi(0, lines.size() - 24)
				t = "[color=%s]BADGE 0417 · ALL DOORS[/color]\n" % DIM
				for i in range(from, lines.size()):
					var e: Dictionary = lines[i]
					var line := "%s  %s" % [game.clock_text(e["t"]), e["text"]]
					match e["kind"]:
						"pred", "true", "ghost":
							t += "[color=%s]%s[/color]\n" % [AMBER, line]
						"void":
							t += "[color=%s][s]%s[/s]  NO RECORD[/color]\n" % [DIM, line]
						_:
							t += line + "\n"
		3:
			if st.messages.is_empty():
				t = "[color=%s]No messages.[/color]" % DIM
			var from := maxi(0, st.messages.size() - 9)
			for i in range(from, st.messages.size()):
				var m: Dictionary = st.messages[i]
				if m["who"] == "you":
					t += "[right][color=%s]%s  you[/color]\n%s[/right]\n\n" % [DIM, game.clock_text(m["t"]), m["text"]]
				else:
					t += "[color=%s]OPS DESK  %s[/color]\n%s\n\n" % [DIM, game.clock_text(m["t"]), m["text"]]
		4:
			if st.notes.is_empty():
				t = "[color=%s]Nothing noted yet.[/color]" % DIM
			for id: String in st.notes:
				t += str(st.NOTES.get(id, st.READS.get(id, ""))) + "\n\n"
	_body.text = t


func _draw_plan() -> void:
	var kit: RefCounted = game.kit
	# fit the whole building on the screen
	var bounds := Rect2()
	for id: String in kit.rooms:
		if id != "plenum":
			bounds = kit.rooms[id].rect if bounds.size == Vector2.ZERO else bounds.merge(kit.rooms[id].rect)
	var s := minf(_plan.size.x / bounds.size.x, (_plan.size.y - 20.0) / bounds.size.y)
	var off := -bounds.position * s + Vector2((_plan.size.x - bounds.size.x * s) * 0.5, 4.0)
	var line := Color(0.5, 0.53, 0.57)
	var font: Font = _head.get_theme_font("font")
	for id: String in kit.rooms:
		if id == "plenum":
			continue
		var r: Rect2 = kit.rooms[id].rect
		var rr := Rect2(off + r.position * s, r.size * s)
		_plan.draw_rect(rr, line, false, 1.0)
		var name: String = {"dock": "DOCK", "mantrap": "", "security": "DESK", "mmr": "MMR", "ups": "UPS",
			"corridor": "", "hall_a": "ZONE A", "hall_b": "ZONE B", "chillers": "CH"}[id]
		_plan.draw_string(font, rr.position + Vector2(3, 11), name, HORIZONTAL_ALIGNMENT_LEFT, -1, 9, line)
	for id: String in kit.doors:
		var d: Node3D = kit.doors[id]
		_plan.draw_rect(Rect2(off + Vector2(d.position.x, d.position.z) * s - Vector2(3, 2), Vector2(6, 4)), Color(0.04, 0.05, 0.06), true)
	var p: Vector3 = game.player.global_position
	if p.y > -10.0:
		var blink := 0.6 + 0.4 * sin(Time.get_ticks_msec() * 0.008)
		_plan.draw_circle(off + Vector2(p.x, p.z) * s, 3.5, Color(1, 1, 1, blink))
	else:
		_plan.draw_string(font, Vector2(0, 322), "NO POSITION FIX", HORIZONTAL_ALIGNMENT_LEFT, -1, 11, Color(1.0, 0.7, 0.28))
	# where the open ticket is
	var goal: Variant = game.story.goal_pos()
	if goal != null:
		var g: Vector2 = off + Vector2(goal.x, goal.z) * s
		var amber := Color(1.0, 0.7, 0.28)
		_plan.draw_line(g - Vector2(5, 5), g + Vector2(5, 5), amber, 1.5)
		_plan.draw_line(g - Vector2(5, -5), g + Vector2(5, -5), amber, 1.5)
