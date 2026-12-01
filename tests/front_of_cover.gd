extends SceneTree
# ==================================================================================================
# Front of cover: soldiers standing right in front of vision-blocking cover must see away from it.
#
# For every free cell touching a building, wall or tree, checks the line of sight 2 m and 6 m straight away
# from that object. Guards against obstacle footprints being bigger than their art.
#
# Run from the project folder (adds no window unless noted; takes a while for long tests):
#   Godot_v4.7.2-stable_mono_win64_console.exe --headless --path . --script res://tests/front_of_cover.gd
#
# What a pass looks like:
#   "CHECK in-front-of-cover sight lines tested=... blocked=0".
#
# Behaviour numbers used below: 0 = Fire at will, 1 = Hold, 2 = Attack, 3 = Capture.
# ==================================================================================================
func _initialize() -> void:
	var scene = load("res://scenes/Main.tscn").instantiate()
	root.add_child(scene)
	await process_frame
	var map = scene.get_node("Map")
	var tested := 0
	var bad := 0
	var example := ""
	for y in range(1, 99):
		for x in range(1, 99):
			var c = Vector2(x * 16 + 8, y * 16 + 8)
			if not map.IsWalkable(c) or map.CellBlocks(c, 1): continue
			for d in [Vector2(1, 0), Vector2(-1, 0), Vector2(0, 1), Vector2(0, -1)]:
				if not map.CellBlocks(c - d * 16, 1): continue   # blocker directly behind, looking away from it
				for dist in [32, 96]:
					var end = c + d * dist
					if map.CellBlocks(end, 1) or end.x < 0 or end.y < 0 or end.x > 1600 or end.y > 1600: continue
					# soldiers stand anywhere in their cell, so try the cell centre and points 6 px off it
					for off in [Vector2.ZERO, d.orthogonal() * 6, -d.orthogonal() * 6]:
						var from = c + off
						var clear_path := true
						for k in range(1, int(dist / 4)):  # skip if something else genuinely sits on the line
							if map.CellBlocks(from + d * k * 4, 1): clear_path = false
						if not clear_path: continue
						tested += 1
						if not map.HasLineOfSight(from, from + d * dist):
							bad += 1
							if example == "": example = "from %s looking %s %dpx" % [from, d, dist]
	print("CHECK in-front-of-cover sight lines tested=%d blocked=%d %s" % [tested, bad, example])
	quit()
