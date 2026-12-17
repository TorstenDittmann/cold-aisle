extends Control
## The settings, on the pause screen: sliders you can click, drag, or move through with the
## arrow keys or a controller. And the brightness check that comes before the first night:
## one slider, and three marks of which the darkest should only just be there.
##
## Everything is kept in user://settings.cfg by main.gd, which owns the values; this file
## only shows them and hands changes back through game.set_option().

signal calibrated

const INK := Color(0.93, 0.95, 0.97)
const QUIET := Color(0.6, 0.63, 0.69)
const AMBER := Color(1.0, 0.7, 0.28)
const CAPTION_NAMES := ["small", "medium", "large", "largest"]

var game: Node
var _theme: Theme
var _panel: VBoxContainer
var _rows := {}          # id -> {slider, value}
var _cal: Control
var _cal_marks: Array[ColorRect] = []
var _cal_slider: HSlider
var _cal_done: Button


func build(g: Node, mono: Font) -> void:
	game = g
	set_anchors_and_offsets_preset(Control.PRESET_FULL_RECT)
	mouse_filter = Control.MOUSE_FILTER_IGNORE
	_theme = _make_theme(mono)
	theme = _theme
	_panel = VBoxContainer.new()
	_panel.add_theme_constant_override("separation", 7)
	_panel.custom_minimum_size = Vector2(430, 0)
	add_child(_panel)
	var head := _text("SETTINGS", 13, QUIET)
	_panel.add_child(head)
	_slider("gamma", "brightness", 0.6, 1.8, 0.05)
	_slider("sens", "look speed", 0.3, 3.0, 0.1)
	_check("invert", "invert look")
	_slider("fov", "field of view", 58.0, 90.0, 1.0)
	_slider("rows", "pixel size", 1.0, 5.0, 1.0)
	_slider("captions", "caption size", 0.0, 3.0, 1.0)
	_panel.add_child(_text("", 6, QUIET))
	_slider("volume", "volume", 0.0, 1.0, 0.05)
	_slider("Music", "music", 0.0, 1.0, 0.05)
	_slider("Voice", "voice", 0.0, 1.0, 0.05)
	_slider("Effects", "effects", 0.0, 1.0, 0.05)
	_slider("Ambience", "building", 0.0, 1.0, 0.05)
	_panel.add_child(_text("", 6, QUIET))
	var fs := Button.new()
	fs.text = "fullscreen"
	fs.alignment = HORIZONTAL_ALIGNMENT_LEFT
	fs.pressed.connect(func() -> void: game.toggle_fullscreen())
	_panel.add_child(fs)
	_build_calibration(mono)
	_panel.visible = false


func _make_theme(mono: Font) -> Theme:
	var t := Theme.new()
	t.default_font = mono
	t.default_font_size = 14
	for c: String in ["Label", "Button", "CheckButton"]:
		t.set_color("font_color", c, INK)
		t.set_color("font_hover_color", c, AMBER)
		t.set_color("font_focus_color", c, AMBER)
		t.set_color("font_pressed_color", c, AMBER)
	var none := StyleBoxEmpty.new()
	var focus := StyleBoxFlat.new()
	focus.bg_color = Color(1, 1, 1, 0.0)
	focus.border_color = Color(AMBER.r, AMBER.g, AMBER.b, 0.7)
	focus.border_width_left = 2
	focus.content_margin_left = 6
	for c: String in ["Button", "CheckButton"]:
		for s: String in ["normal", "hover", "pressed", "disabled"]:
			t.set_stylebox(s, c, none)
		t.set_stylebox("focus", c, focus)
	var track := StyleBoxFlat.new()
	track.bg_color = Color(0.6, 0.63, 0.69, 0.35)
	track.content_margin_top = 1
	track.content_margin_bottom = 1
	var fill := StyleBoxFlat.new()
	fill.bg_color = Color(INK.r, INK.g, INK.b, 0.8)
	fill.content_margin_top = 1
	fill.content_margin_bottom = 1
	t.set_stylebox("slider", "HSlider", track)
	t.set_stylebox("grabber_area", "HSlider", fill)
	t.set_stylebox("grabber_area_highlight", "HSlider", fill)
	t.set_stylebox("focus", "HSlider", focus)
	var knob := Image.create(10, 14, false, Image.FORMAT_RGBA8)
	knob.fill(INK)
	var knob_hi := Image.create(10, 14, false, Image.FORMAT_RGBA8)
	knob_hi.fill(AMBER)
	t.set_icon("grabber", "HSlider", ImageTexture.create_from_image(knob))
	t.set_icon("grabber_highlight", "HSlider", ImageTexture.create_from_image(knob_hi))
	return t


func _text(s: String, size: int, colour: Color) -> Label:
	var l := Label.new()
	l.text = s
	l.add_theme_font_size_override("font_size", size)
	l.add_theme_color_override("font_color", colour)
	return l


func _slider(id: String, title: String, lo: float, hi: float, step: float) -> void:
	var row := HBoxContainer.new()
	row.add_theme_constant_override("separation", 12)
	var name_l := _text(title, 14, INK)
	name_l.custom_minimum_size = Vector2(150, 0)
	row.add_child(name_l)
	var s := HSlider.new()
	s.min_value = lo
	s.max_value = hi
	s.step = step
	s.custom_minimum_size = Vector2(190, 18)
	s.size_flags_vertical = Control.SIZE_SHRINK_CENTER
	s.focus_mode = Control.FOCUS_ALL
	row.add_child(s)
	var val := _text("", 14, QUIET)
	val.custom_minimum_size = Vector2(70, 0)
	row.add_child(val)
	s.value_changed.connect(func(v: float) -> void:
		game.set_option(id, v)
		val.text = _shown(id, v))
	_panel.add_child(row)
	_rows[id] = {"slider": s, "value": val}


func _check(id: String, title: String) -> void:
	var b := CheckButton.new()
	b.text = title
	b.focus_mode = Control.FOCUS_ALL
	b.toggled.connect(func(on: bool) -> void: game.set_option(id, 1.0 if on else 0.0))
	_panel.add_child(b)
	_rows[id] = {"check": b}


func _shown(id: String, v: float) -> String:
	match id:
		"gamma":
			return "%.2f" % v
		"sens":
			return "%.1f" % v
		"fov":
			return "%d°" % int(v)
		"rows":
			return "%d" % int(v)
		"captions":
			return CAPTION_NAMES[clampi(int(v), 0, 3)]
	return "%d%%" % int(round(v * 100.0))


## Show the values as they are now, without sending them back.
func refresh() -> void:
	for id: String in _rows:
		var r: Dictionary = _rows[id]
		var v: float = game.get_option(id)
		if r.has("check"):
			(r["check"] as CheckButton).set_pressed_no_signal(v > 0.5)
		else:
			(r["slider"] as HSlider).set_value_no_signal(v)
			(r["value"] as Label).text = _shown(id, v)


func open() -> void:
	refresh()
	_panel.visible = true


func is_open() -> bool:
	return _panel.visible


func close() -> void:
	_panel.visible = false
	var f := get_viewport().gui_get_focus_owner()
	if f and is_ancestor_of(f):
		f.release_focus()


## For a controller: put the focus on the first slider, so the d-pad can move through them.
func focus_first() -> void:
	(_rows["gamma"]["slider"] as Control).grab_focus()


func _process(_delta: float) -> void:
	if not _panel.visible and not _cal.visible:
		return
	var win := get_viewport().get_visible_rect().size
	_panel.position = Vector2(maxf(win.x * 0.5 + 20.0, win.x - _panel.size.x - 80.0), (win.y - _panel.size.y) * 0.5)
	if _cal.visible:
		var g: float = game.get_option("gamma")
		# the same curve as the lens: three marks a little above black
		for i in _cal_marks.size():
			var base := [0.012, 0.03, 0.09][i] as float
			var v := pow(base, 1.0 / g)
			_cal_marks[i].color = Color(v, v * 1.04, v * 1.08)


# ---------------------------------------------------------------- the brightness check

func _build_calibration(mono: Font) -> void:
	_cal = Control.new()
	_cal.set_anchors_and_offsets_preset(Control.PRESET_FULL_RECT)
	_cal.visible = false
	_cal.theme = _theme
	add_child(_cal)
	var black := ColorRect.new()
	black.color = Color(0, 0, 0)
	black.set_anchors_and_offsets_preset(Control.PRESET_FULL_RECT)
	_cal.add_child(black)
	var box := VBoxContainer.new()
	box.set_anchors_and_offsets_preset(Control.PRESET_CENTER)
	box.grow_horizontal = Control.GROW_DIRECTION_BOTH
	box.grow_vertical = Control.GROW_DIRECTION_BOTH
	box.add_theme_constant_override("separation", 22)
	box.alignment = BoxContainer.ALIGNMENT_CENTER
	_cal.add_child(box)
	var title := _text("BRIGHTNESS", 15, QUIET)
	title.horizontal_alignment = HORIZONTAL_ALIGNMENT_CENTER
	box.add_child(title)
	var marks := HBoxContainer.new()
	marks.alignment = BoxContainer.ALIGNMENT_CENTER
	marks.add_theme_constant_override("separation", 40)
	box.add_child(marks)
	for i in 3:
		var m := ColorRect.new()
		m.custom_minimum_size = Vector2(110, 110)
		marks.add_child(m)
		_cal_marks.append(m)
	var words := _text("Move the slider until the left mark is only just visible\nand the middle one is plain to see.", 14, INK)
	words.horizontal_alignment = HORIZONTAL_ALIGNMENT_CENTER
	box.add_child(words)
	_cal_slider = HSlider.new()
	_cal_slider.min_value = 0.6
	_cal_slider.max_value = 1.8
	_cal_slider.step = 0.05
	_cal_slider.custom_minimum_size = Vector2(420, 18)
	_cal_slider.size_flags_horizontal = Control.SIZE_SHRINK_CENTER
	_cal_slider.value_changed.connect(func(v: float) -> void: game.set_option("gamma", v))
	box.add_child(_cal_slider)
	_cal_done = Button.new()
	_cal_done.text = "done"
	_cal_done.size_flags_horizontal = Control.SIZE_SHRINK_CENTER
	_cal_done.pressed.connect(func() -> void:
		_cal.visible = false
		game.set_option("calibrated", 1.0)
		calibrated.emit())
	box.add_child(_cal_done)
	var also := _text("You can change it later on the pause screen.", 12, QUIET)
	also.horizontal_alignment = HORIZONTAL_ALIGNMENT_CENTER
	box.add_child(also)


func calibrating() -> bool:
	return _cal.visible


## Show the brightness check and wait for "done".
func calibrate() -> void:
	_cal_slider.set_value_no_signal(game.get_option("gamma"))
	_cal.visible = true
	_cal_slider.grab_focus()
	await calibrated
