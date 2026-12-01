extends SceneTree
# ==================================================================================================
# Zone victory: with the enemy AI switched off, friendly soldiers capture the zone and hold it for 60 s.
#
# Checks that capturing, the hold timer, the VICTORY result and the results screen all work end to end.
#
# Run from the project folder (adds no window unless noted; takes a while for long tests):
#   Godot_v4.7.2-stable_mono_win64_console.exe --headless --path . --fixed-fps 60 --script res://tests/zone_victory.gd
#
# What a pass looks like:
#   Progress reaches 100%, the hold timer counts down, and the last line reads
#   "CHECK results visible=true title=VICTORY reason=You held the zone for 60 s".
#
# Behaviour numbers used below: 0 = Fire at will, 1 = Hold, 2 = Attack, 3 = Capture.
# ==================================================================================================
func _initialize() -> void:
	change_scene_to_file("res://scenes/Main.tscn")
	for f in 3: await process_frame
	var m = root.get_child(root.get_child_count() - 1)
	m.get_node("EnemyCommander").process_mode = Node.PROCESS_MODE_DISABLED
	m.StartBattle()
	for s in m.get_node("Soldiers").get_children():
		if not s.IsEnemy: s.SetBehavior(3, null)
	var obj = m.get_node("Objective")
	var hud = m.get_node("HUD")
	for sec in range(1, 141):
		for f in 60: await process_frame
		if sec % 20 == 0 or m.BattleWinner != 0:
			print("CHECK t=%d dominant=%d progress=%.0f%% heldBy=%d holdLeft=%.0f winner=%d paused=%s" % [sec, obj.Dominant, obj.Progress * 100, obj.HeldBy, obj.HoldLeft, m.BattleWinner, paused])
		if m.BattleWinner != 0: break
	for f in 30: await process_frame
	print("CHECK results visible=%s title=%s reason=%s" % [hud.get_node("ResultsPanel").visible, hud.get_node("ResultsPanel/Box/Title").text, m.EndReason])
	quit()
