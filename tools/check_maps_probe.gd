# Headless map checker run by tools/check_maps.py: loads every map in data/map_catalog.json (one Godot process),
# checks walkable ground for the start, zones, spawn and rally points, and that they all lie in one connected area.
# Connectivity is a flood fill over Map.IsWalkable (4-way, 1 m cells): Map.FindPath has an out parameter,
# which Godot's call() cannot pass, so the route search itself is not used here.
# With the argument --smoke it also starts each battle for 60 physics frames and checks that soldiers exist.
# Prints one line per map: "RESULT <id> PASS" or "RESULT <id> FAIL <reason>". Run it through check_maps.py.
extends SceneTree

const CATALOG_PATH := "res://data/map_catalog.json"
const DEFAULT_MISSION_PATH := "res://data/missions/attack.tres"
const PX_PER_M := 16.0

var _smoke := false
var _only_id := ""


func _initialize() -> void:
	for arg in OS.get_cmdline_user_args():
		if arg == "--smoke":
			_smoke = true
		if arg.begins_with("--only="):
			_only_id = arg.trim_prefix("--only=")
	run_all()


func run_all() -> void:
	var catalog_file := FileAccess.open(CATALOG_PATH, FileAccess.READ)
	var catalog: Array = JSON.parse_string(catalog_file.get_as_text())
	for entry in catalog:
		if _only_id != "" and entry["id"] != _only_id:
			continue
		var reason: String = await check_map(entry)
		if reason == "":
			print("RESULT %s PASS" % entry["id"])
		else:
			print("RESULT %s FAIL %s" % [entry["id"], reason])
	quit(0)


# Returns "" when the map passes, otherwise the first problem found.
func check_map(entry: Dictionary) -> String:
	var packed: PackedScene = load(entry["scene"])
	if packed == null:
		return "scene does not load"
	var map_scene: Node = packed.instantiate()
	root.add_child(map_scene)
	for frame in range(3):
		await process_frame
	var reason := check_nodes(map_scene)
	if reason == "" and _smoke:
		reason = await smoke_battle(map_scene)
	map_scene.queue_free()
	await process_frame
	return reason


func check_nodes(map_scene: Node) -> String:
	var map_node: Node = map_scene.get_node("Map")
	var mission: Resource = map_scene.get("MissionFile")
	if mission == null:
		# Main.cs loads this file when no mission is set (the original Attack map).
		mission = load(DEFAULT_MISSION_PATH)
	var zones: Array = map_scene.get_node("Zones").get_children()
	if zones.size() != 4:
		return "expected 4 zones, found %d" % zones.size()
	var start_m: Vector2 = map_scene.get("PlayerSpawnMeters")
	var start_px: Vector2 = start_m * PX_PER_M
	if not map_node.call("IsWalkable", start_px):
		return "player start is not walkable"
	var zone_points: Array[Vector2] = []
	for zone in zones:
		zone_points.append(zone.position)
	for index in range(zone_points.size()):
		if not map_node.call("IsWalkable", zone_points[index]):
			return "zone %d centre is not walkable" % (index + 1)
	var must_reach: Array[Vector2] = zone_points.duplicate()
	for squad in mission.get("Squads"):
		var spawn_m: Vector2 = squad.get("SpawnMeters")
		var rally_m: Vector2 = squad.get("RallyMeters")
		if not map_node.call("IsWalkable", spawn_m * PX_PER_M):
			return "spawn of %s is not walkable" % squad.get("SquadName")
		if not map_node.call("IsWalkable", rally_m * PX_PER_M):
			return "rally of %s is not walkable" % squad.get("SquadName")
		must_reach.append(spawn_m * PX_PER_M)
		must_reach.append(rally_m * PX_PER_M)
	return check_connected(map_node, start_px, must_reach)


# Flood fill from the player start. Every zone, spawn and rally point must be in the same walkable area.
func check_connected(map_node: Node, start_px: Vector2, must_reach: Array[Vector2]) -> String:
	var size: Vector2i = map_node.get("SizeCells")
	var reached := PackedByteArray()
	reached.resize(size.x * size.y)
	var queue := PackedInt32Array()
	var start_cell := Vector2i((start_px / PX_PER_M).floor())
	queue.append(start_cell.y * size.x + start_cell.x)
	reached[start_cell.y * size.x + start_cell.x] = 1
	var head := 0
	while head < queue.size():
		var index: int = queue[head]
		head += 1
		var cell := Vector2i(index % size.x, index / size.x)
		for step in [Vector2i(1, 0), Vector2i(-1, 0), Vector2i(0, 1), Vector2i(0, -1)]:
			var next: Vector2i = cell + step
			if next.x < 0 or next.y < 0 or next.x >= size.x or next.y >= size.y:
				continue
			var next_index: int = next.y * size.x + next.x
			if reached[next_index] == 1:
				continue
			var centre_px := (Vector2(next) + Vector2(0.5, 0.5)) * PX_PER_M
			if not map_node.call("IsWalkable", centre_px):
				continue
			reached[next_index] = 1
			queue.append(next_index)
	for point in must_reach:
		var cell := Vector2i((point / PX_PER_M).floor())
		if reached[cell.y * size.x + cell.x] == 0:
			return "point %s is cut off from the player start" % str(point / PX_PER_M)
	return ""


# Starts a battle for 60 physics frames and checks that soldiers were spawned.
func smoke_battle(map_scene: Node) -> String:
	map_scene.call("StartBattle")
	for frame in range(60):
		await physics_frame
	var soldiers: Node = map_scene.get_node("Soldiers")
	if soldiers.get_child_count() == 0:
		return "no soldiers after StartBattle"
	return ""
