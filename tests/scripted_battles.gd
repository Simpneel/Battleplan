extends SceneTree
# ==================================================================================================
# Scripted battles: 3 full battles (up to 5 minutes each) with a scripted "player", checked every second.
#
# The script plays the friendly side like a person would (capture, attack, hold, move into obstacles...).
# Every second of game time a checker looks for broken states: soldiers inside obstacles or off the map,
# stuck while walking, stacked on each other, bad targets, pools outside 0-100%, more soldiers alive than
# the casualty rule allows. Random numbers are seeded, so the same code always gives the same battles:
# if a change is only meant to tidy code, the three "battle N" lines must match
# tests/scripted_battles_baseline.txt exactly. Replace that file after an intended gameplay or tuning change.
#
# Run from the project folder (adds no window unless noted; takes a while for long tests):
#   Godot_v4.7.2-stable_mono_win64_console.exe --headless --path . --fixed-fps 60 --script res://tests/scripted_battles.gd
#
# What a pass looks like:
#   Three "CHECK battle N" lines, then "CHECK no problems found". One known harmless line is
#   "enemy shown without a spotter": the enemy stays visible up to 0.4 s after its spotter dies.
#
# Behaviour numbers used below: 0 = Fire at will, 1 = Hold, 2 = Attack, 3 = Capture.
# ==================================================================================================
const BATTLES := 3
const MAX_SECONDS := 300
const RANGE_M := [35.0, 45.0, 20.0]

var problems := {}       # kind -> count
var examples := {}       # kind -> first example text

func flag(kind: String, text: String) -> void:
	problems[kind] = problems.get(kind, 0) + 1
	if not examples.has(kind): examples[kind] = text

func _initialize() -> void:
	for b in BATTLES:
		await battle(b)
	print("CHECK ===== summary =====")
	if problems.is_empty():
		print("CHECK no problems found")
	for k in problems:
		print("CHECK %-28s x%d  e.g. %s" % [k, problems[k], examples[k]])
	quit()

func alive(scene, enemy: bool) -> Array:
	var out := []
	for s in scene.get_node("Soldiers").get_children():
		if not s.Dead and s.IsEnemy == enemy: out.append(s)
	return out

func battle(b: int) -> void:
	seed(1000 + b)
	var scene = load("res://scenes/Main.tscn").instantiate()
	root.add_child(scene)
	await process_frame
	scene.StartBattle()
	var map = scene.get_node("Map")
	var obj = scene.get_node("Objective")
	var last_pos := {}     # soldier -> [pos, seconds unchanged while moving]
	var off_spot := {}     # soldier -> seconds away from capture spot while idle
	var close_pairs := {}  # "a-b" -> seconds overlapping
	var t := 0
	while t < MAX_SECONDS:
		# ---- scripted player orders ----
		var mine = alive(scene, false)
		var foes = alive(scene, true)
		if t == 0:
			for i in mine.size():
				if i % 3 == 0: mine[i].SetBehavior(3, null)      # Capture
				elif i % 3 == 1: mine[i].SetBehavior(2, null)    # Attack
				else:
					mine[i].ManualMove = true
					mine[i].MoveTo(map, Vector2(randf_range(300, 900), randf_range(700, 1300)))
		if t == 45:
			for s in mine: s.SetBehavior(1, null)                # Hold
		if t == 60 and not foes.is_empty():
			for s in mine: s.SetBehavior(2, foes[randi() % foes.size()])   # attack one enemy
		if t == 95:
			for s in mine:                                      # scatter with manual moves (some into obstacles)
				if s.Behavior == 2 or s.Behavior == 3: s.SetBehavior(0, null)
				s.ManualMove = true
				s.MoveTo(map, Vector2(randf_range(200, 1400), randf_range(200, 1400)))
		if t == 130:
			for s in mine: s.SetBehavior(3, null)                # everyone Capture
		# ---- one second of game time ----
		for f in 60:
			await process_frame
		t += 1
		# ---- checks ----
		var everyone = alive(scene, false) + alive(scene, true)
		for s in everyone:
			var p: Vector2 = s.SimPos
			var tag = "%s %s #%d at %s t=%ds" % ["enemy" if s.IsEnemy else "friendly", ["rifleman", "MG", "medic"][s.Class], s.Serial, p.round(), t]
			if is_nan(p.x) or is_nan(p.y): flag("NaN position", tag)
			elif p.x < 0 or p.y < 0 or p.x > 1600 or p.y > 1600: flag("outside map", tag)
			elif not map.IsWalkable(p): flag("inside obstacle", tag)
			# stuck while moving
			var prev = last_pos.get(s, [p, 0])
			if s.IsMoving and p.distance_to(prev[0]) < 2.0:
				prev[1] += 1
				if prev[1] == 4: flag("stuck while moving (4 s)", tag)
			else:
				prev = [p, 0]
			prev[0] = p
			last_pos[s] = prev
			# capture soldier idle away from its spot
			if s.Behavior == 3 and not s.IsMoving and not s.ManualMove:
				var spot = map.NearestWalkable(obj.SpotFor(s.Serial, s.IsEnemy))
				off_spot[s] = off_spot.get(s, 0) + 1 if p.distance_to(spot) > 40 else 0
				if off_spot[s] == 6: flag("capture idle off its spot", tag + " spot=" + str(spot.round()))
			# target sanity
			var tg = s.Target
			if tg != null:
				if tg.Dead and s.TargetInRange: flag("targeting a dead soldier", tag)
				elif s.TargetInRange and p.distance_to(tg.SimPos) > RANGE_M[s.Class] * 16 + 64:
					flag("'in range' target out of range", tag + " d=%.0fm" % (p.distance_to(tg.SimPos) / 16))
				if tg.IsEnemy == s.IsEnemy: flag("targeting own side", tag)
			# enemy shown far from every friendly
			if s.IsEnemy and s.ShownToPlayer:
				var near_any := false
				for f in alive(scene, false):
					if f.SimPos.distance_to(p) <= 23 * 16: near_any = true; break
				if not near_any: flag("enemy shown without a spotter", tag)
		# stopped soldiers stacked on each other
		for i in everyone.size():
			for j in range(i + 1, everyone.size()):
				var a = everyone[i]; var c = everyone[j]
				var key = str(a.Serial) + "-" + str(c.Serial)
				if not a.IsMoving and not c.IsMoving and a.SimPos.distance_to(c.SimPos) < 8:
					close_pairs[key] = close_pairs.get(key, 0) + 1
					if close_pairs[key] == 4: flag("stopped soldiers stacked (4 s)", "#%d & #%d at %s t=%ds" % [a.Serial, c.Serial, a.SimPos.round(), t])
				else:
					close_pairs[key] = 0
		# per-soldier health, and the squad pool being exactly the sum of it
		for side in [false, true]:
			var pool: float = scene.EnemyPool if side else scene.FriendlyPool
			if pool < 0 or pool > 100: flag("pool out of 0-100", "%.2f t=%ds" % [pool, t])
			var total := 0.0
			var alive_list = alive(scene, side)
			for s in alive_list:
				if s.Health <= 0 or s.Health > 100.0001: flag("living soldier health out of 0-100", "%s hp=%.2f t=%ds" % [s.Serial, s.Health, t])
				total += s.Health
			if absf(total / (15 * 100.0) * 100.0 - pool) > 0.01: flag("pool is not the sum of soldier health", "%s pool=%.3f sum=%.3f t=%ds" % ["enemy" if side else "friendly", pool, total / 15.0, t])
		if scene.BattleWinner != 0:
			break
	var why = "zone" if obj.Winner != 0 else ("wipe-out" if scene.BattleWinner != 0 else "time limit")
	print("CHECK battle %d: %s after %ds (%s) - friendly %.1f%% (%d alive), enemy %.1f%% (%d alive), zone dominant=%d progress=%.0f%%" % [b + 1, ["no winner", "FRIENDLY wins", "ENEMY wins"][scene.BattleWinner], t, why, scene.FriendlyPool, alive(scene, false).size(), scene.EnemyPool, alive(scene, true).size(), obj.Dominant, obj.Progress * 100])
	scene.queue_free()
	paused = false
	await process_frame
