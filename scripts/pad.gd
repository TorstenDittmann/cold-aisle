extends Node
## A game controller. The left stick walks and the right stick looks; the buttons are laid
## out the usual way round (positions, so the same on any make of pad):
##
##   A  use, badge a door, choose      B  crouch (hold), back out of a console
##   X  torch                          Y  handheld
##   LB or left stick click  jog       RB  turn the handheld's page
##   START  pause and settings         d-pad  move through a console's commands
##
## The first touch of the pad switches the hints and the pause screen to it; the mouse or a
## key switches them back.

const LOOK_SPEED := 1150.0    # mouse pixels a second at full tilt, at look speed 1
const DEADZONE := 0.18

var game: Node
var active := false


func setup(g: Node) -> void:
	game = g
	var buttons := {
		"jog": [JOY_BUTTON_LEFT_SHOULDER, JOY_BUTTON_LEFT_STICK],
		"crouch": [JOY_BUTTON_B],
		"torch": [JOY_BUTTON_X],
		"interact": [JOY_BUTTON_A],
		"handheld": [JOY_BUTTON_Y],
		"page": [JOY_BUTTON_RIGHT_SHOULDER],
	}
	for action: String in buttons:
		for b: int in buttons[action]:
			var ev := InputEventJoypadButton.new()
			ev.button_index = b as JoyButton
			InputMap.action_add_event(action, ev)
	var axes := {
		"move_left": [JOY_AXIS_LEFT_X, -1.0], "move_right": [JOY_AXIS_LEFT_X, 1.0],
		"move_forward": [JOY_AXIS_LEFT_Y, -1.0], "move_back": [JOY_AXIS_LEFT_Y, 1.0],
		"look_left": [JOY_AXIS_RIGHT_X, -1.0], "look_right": [JOY_AXIS_RIGHT_X, 1.0],
		"look_up": [JOY_AXIS_RIGHT_Y, -1.0], "look_down": [JOY_AXIS_RIGHT_Y, 1.0],
	}
	for action: String in axes:
		if not InputMap.has_action(action):
			InputMap.add_action(action)
		InputMap.action_set_deadzone(action, DEADZONE)
		var ev := InputEventJoypadMotion.new()
		ev.axis = axes[action][0] as JoyAxis
		ev.axis_value = axes[action][1]
		InputMap.action_add_event(action, ev)


## Whether this event came from the pad, and so whether the pad is the thing in use now.
func notice(event: InputEvent) -> void:
	if event is InputEventJoypadButton or (event is InputEventJoypadMotion and absf((event as InputEventJoypadMotion).axis_value) > 0.4):
		active = true
	elif event is InputEventKey or event is InputEventMouseButton or (event is InputEventMouseMotion and (event as InputEventMouseMotion).relative.length() > 3.0) or event is InputEventScreenTouch:
		active = false


func _process(delta: float) -> void:
	if not active or game == null:
		return
	var v := Input.get_vector("look_left", "look_right", "look_up", "look_down")
	if v == Vector2.ZERO or game.paused:
		return
	# a curve, so small moves of the stick are fine adjustments and a full push turns fast
	v = v * v.length()
	game.player.look(Vector2(v.x, v.y * 0.75) * LOOK_SPEED * delta)


## What a button means, as the key the rest of the game already answers to.
static func key_for(button: int, context: String) -> int:
	match button:
		JOY_BUTTON_A:
			return KEY_ENTER if context in ["title", "cine", "ending"] else KEY_E
		JOY_BUTTON_B:
			return KEY_ESCAPE if context in ["terminal", "cctv"] else KEY_NONE
		JOY_BUTTON_X:
			return KEY_C if context == "title" else KEY_F
		JOY_BUTTON_Y:
			return KEY_Q
		JOY_BUTTON_RIGHT_SHOULDER, JOY_BUTTON_DPAD_RIGHT:
			return KEY_TAB
		JOY_BUTTON_BACK:
			return KEY_F3
	return KEY_NONE
