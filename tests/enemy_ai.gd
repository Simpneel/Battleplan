extends SceneTree
# ==================================================================================================
# Enemy AI: runs the default mission (data/missions/skirmish.tres) for 200 s with a simple player and
# prints what each enemy squad is doing every 10 s, plus every order each squad has been in.
#
# The player's army walks into the zone (Capture), so the squads get a fight. Checks that:
#   - all three squads exist at the start,
#   - Bravo (Flank) waits at first and later leaves the waiting state,
#   - no soldier ends up outside the map, inside an obstacle, or at NaN.
#
# Add "-- nofallback" to stop squads retreating, so the Flank order runs to the end.
# Run from the project folder:
#   Godot_v4.7.2-stable_mono_win64_console.exe --headless --path . --fixed-fps 60 --script res://tests/enemy_ai.gd
#
# What a pass looks like:
#   "CHECK squads at start: Alpha=Assault ...; Bravo=Flank(waiting) ...; Charlie=Hold ...", status lines,
#   "CHECK orders seen: ..." (read it: Bravo should show Flank then Assault) and "CHECK no problems found".
# ==================================================================================================
const SECONDS := 200
var problems := []
var seen := {}   # squad name -> list of orders in the order they happened

func record(summary: String) -> void:
	for part in summary.split(";", false):
		var p = part.strip_edges()
		if p.is_empty(): continue
		var name = p.split("=")[0]
		var order = p.split("=")[1].split(" ")[0]
		if p.split("=")[1].begins_with("Fall back"): order = "Fall back"
		if not seen.has(name): seen[name] = []
		if seen[name].is_empty() or seen[name][-1] != order: seen[name].append(order)

func _initialize() -> void:
	seed(5)
	change_scene_to_file("res://scenes/Main.tscn")
	for f in 3: await process_frame
	var m = root.get_child(root.get_child_count() - 1)
	var map = m.get_node("Map")
	print("CHECK squads at start: ", m.EnemySquadSummary())
	if m.EnemySquadSummary().count(";") != 3: problems.append("expected 3 squads at start")
	if "nofallback" in OS.get_cmdline_user_args():
		# Scenario: squads never retreat, so the flank can run (the shared rules resource is the one the game uses).
		var rules = load("res://data/ai_rules.tres")
		rules.FallBackStrength = 0.0
		rules.HoldFallBackStrength = 0.0
		rules.FallBackLoss10Seconds = 5.0
		rules.FlankAbortLoss10Seconds = 5.0
		print("CHECK scenario: nofallback")
	m.StartBattle()
	for s in m.get_node("Soldiers").get_children():
		if not s.IsEnemy: s.SetBehavior(3, null)   # Capture
	for t in SECONDS:
		for f in 60: await process_frame
		var summary = m.EnemySquadSummary()
		record(summary)
		if t % 10 == 9: print("CHECK t=%ds %s | friendly %.0f%% enemy %.0f%% zone held by %d" % [t + 1, summary, m.FriendlyPool, m.EnemyPool, m.get_node("Objective").HeldBy])
		for s in m.get_node("Soldiers").get_children():
			if s.Dead: continue
			var p: Vector2 = s.SimPos
			if is_nan(p.x) or is_nan(p.y) or p.x < 0 or p.y < 0 or p.x > 1600 or p.y > 1600: problems.append("bad position %s" % [p])
			elif not map.IsWalkable(p): problems.append("inside obstacle at %s t=%d" % [p.round(), t])
		if m.BattleWinner != 0:
			print("CHECK battle ended at t=%d winner=%d reason=%s" % [t + 1, m.BattleWinner, m.EndReason])
			break
	print("CHECK orders seen: ", seen)
	if problems.is_empty(): print("CHECK no problems found")
	else: print("CHECK problems (first 5): ", problems.slice(0, 5), " total=", problems.size())
	quit()
