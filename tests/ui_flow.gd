extends SceneTree
# ==================================================================================================
# UI flow: planning -> Start -> Retreat (confirm) -> results -> Play again -> Enter -> victory by wipe-out.
#
# Presses the real buttons and keys and checks each screen. Needs a window (no --headless).
# Optional: pass a file path after "--" to also save screenshots of the start and results panels.
#
# Run from the project folder (adds no window unless noted; takes a while for long tests):
#   Godot_v4.7.2-stable_mono_win64_console.exe --path . --fixed-fps 60 --script res://tests/ui_flow.gd [-- C:/somewhere/flow]
#
# What a pass looks like:
#   Nine "CHECK" lines: planning paused and frozen, started, dialog shown, DEFEAT "You retreated" with
#   the dialog closed, a fresh battle after Play again, Enter starts it, VICTORY "Enemy wiped out".
#
# Behaviour numbers used below: 0 = Fire at will, 1 = Hold, 2 = Attack, 3 = Capture.
# ==================================================================================================
var out := ""  # screenshot path prefix, or "" for no screenshots
func shot(name: String) -> void:
	await process_frame
	if out != "": root.get_texture().get_image().save_png(out + "_" + name + ".png")

func main_scene():
	return root.get_child(root.get_child_count() - 1)

func _initialize() -> void:
	if OS.get_cmdline_user_args().size() > 0: out = OS.get_cmdline_user_args()[0]
	change_scene_to_file("res://scenes/Main.tscn")
	for f in 5: await process_frame
	var m = main_scene()
	var hud = m.get_node("HUD")
	print("CHECK planning: paused=%s started=%s startPanel=%s retreatVisible=%s soldiers=%d" % [paused, m.Started, hud.get_node("StartPanel").visible, hud.get_node("RetreatButton").visible, m.get_node("Soldiers").get_child_count()])
	await shot("start")
	var before = m.get_node("Soldiers").get_child(0).SimPos
	for f in 60: await process_frame
	print("CHECK planning keeps the battle frozen: soldier moved=%s battleTime=%.2f" % [m.get_node("Soldiers").get_child(0).SimPos != before, m.BattleTime])
	hud.get_node("StartPanel/Box/StartButton").emit_signal("pressed")
	for f in 180: await process_frame
	print("CHECK started: paused=%s started=%s startPanel=%s battleTime=%.1f retreatVisible=%s" % [paused, m.Started, hud.get_node("StartPanel").visible, m.BattleTime, hud.get_node("RetreatButton").visible])
	hud.get_node("RetreatButton").emit_signal("pressed")
	await process_frame
	var dlg = hud.get_node("RetreatConfirm")
	print("CHECK retreat dialog shown=%s (battle still running: winner=%d)" % [dlg.visible, m.BattleWinner])
	dlg.get_ok_button().emit_signal("pressed")
	for f in 30: await process_frame
	print("CHECK after retreat: winner=%d paused=%s results=%s title=%s dialogStillOpen=%s" % [m.BattleWinner, paused, hud.get_node("ResultsPanel").visible, hud.get_node("ResultsPanel/Box/Title").text, dlg.visible])
	print("CHECK results text: ", hud.get_node("ResultsPanel/Box/Details").text.replace("\n", " | "))
	await shot("results")
	hud.get_node("ResultsPanel/Box/Buttons/RestartButton").emit_signal("pressed")
	for f in 10: await process_frame
	m = main_scene()
	hud = m.get_node("HUD")
	print("CHECK play again: new scene paused=%s started=%s battleTime=%.1f startPanel=%s results=%s soldiers=%d friendlyHP=%.0f" % [paused, m.Started, m.BattleTime, hud.get_node("StartPanel").visible, hud.get_node("ResultsPanel").visible, m.get_node("Soldiers").get_child_count(), m.FriendlyPool])
	var ev := InputEventKey.new()
	ev.keycode = KEY_ENTER
	ev.physical_keycode = KEY_ENTER
	ev.pressed = true
	Input.parse_input_event(ev)
	for f in 10: await process_frame
	print("CHECK Enter starts the battle: started=%s paused=%s" % [m.Started, paused])
	for s in m.get_node("Soldiers").get_children():
		if s.IsEnemy and not s.Dead: s.Health = 0.0; s.Kill()
	m.RecalculatePools()
	for f in 30: await process_frame
	print("CHECK wipe-out: winner=%d title=%s reason=%s" % [m.BattleWinner, hud.get_node("ResultsPanel/Box/Title").text, m.EndReason])
	quit()
