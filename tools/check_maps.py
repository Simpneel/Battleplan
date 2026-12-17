# Checks every map in data/map_catalog.json: scene and mission parse, sizes, zones, spawn points, enemy count,
# then runs tools/check_maps_probe.gd in one headless Godot process for walkable ground and connectivity.
# Usage (repo root): python tools/check_maps.py [--smoke] [--godot PATH]
# --smoke also starts each battle for 60 physics frames (cheap; no full battle).
import argparse
import base64
import json
import math
import os
import re
import struct
import subprocess
import sys

REPO = os.path.abspath(os.path.join(os.path.dirname(__file__), ".."))
DEFAULT_GODOT = os.environ.get("GODOT", "C:/Users/sethi/Godot/Godot_v4.7.2-stable_mono_win64/Godot_v4.7.2-stable_mono_win64_console.exe")
ZONES_MANIFEST = os.path.join(REPO, "tools", "zones_manifest.json")
PX_PER_M = 16
TILE_M = 4
MIN_ZONE_SPACING_M = 45.0
ZONE_EDGE_MARGIN_M = 15.0
RESERVE_MIN_DISTANCE_M = 25.0
PLAYER_START_MIN_M = 45.0
NEW_MAP_ENEMY_COUNT = 99
# Maps made before the generator (not edited by it). Their problems are printed as KNOWN and do not fail the run.
EXISTING_MAP_IDS = ("attack", "crossroads")


def entry_is_new(entry):
    return entry["id"] not in EXISTING_MAP_IDS


def read_text(path):
    with open(path, encoding="utf8") as handle:
        return handle.read()


def load_zone_footprints():
    """Zone scene file name -> footprint box in metres (min_x, min_y, max_x, max_y), from the zones manifest."""
    footprints = {}
    for zone in json.load(open(ZONES_MANIFEST, encoding="utf8"))["zones"]:
        box = zone["footprint_m"]
        footprints[zone["file"]] = (box["min_x"], box["min_y"], box["max_x"], box["max_y"])
    return footprints


def parse_vector2(text):
    numbers = re.findall(r"-?[0-9.]+", text)
    return float(numbers[0]), float(numbers[1])


def ext_path_by_id(text):
    """Maps ExtResource ids in a scene or resource file to their res:// paths."""
    paths = {}
    for match in re.finditer(r'\[ext_resource[^\]]*path="([^"]+)"[^\]]*\bid="([^"]+)"\]', text):
        paths[match.group(2)] = match.group(1)
    return paths


def check_tile_grid(scene_text, width_m, height_m, problems):
    match = re.search(r'tile_map_data = PackedByteArray\("([^"]+)"\)', scene_text)
    if match is None:
        problems.append("no Ground tile data")
        return
    data = base64.b64decode(match.group(1))
    cell_count = (len(data) - 2) // 12
    if cell_count != (width_m // TILE_M) * (height_m // TILE_M):
        problems.append("tile grid has %d cells, expected %d" % (cell_count, (width_m // TILE_M) * (height_m // TILE_M)))
    max_x = 0
    max_y = 0
    for offset in range(2, len(data), 12):
        x, y = struct.unpack("<hh", data[offset:offset + 4])
        max_x = max(max_x, x)
        max_y = max(max_y, y)
    if (max_x + 1) * TILE_M != width_m or (max_y + 1) * TILE_M != height_m:
        problems.append("tile grid is %dx%d m, map is %dx%d m" % ((max_x + 1) * TILE_M, (max_y + 1) * TILE_M, width_m, height_m))


def check_scene(entry, footprints, problems, facts):
    scene_path = os.path.join(REPO, entry["scene"].replace("res://", ""))
    text = read_text(scene_path)
    size_match = re.search(r"SizeCells = Vector2i\((\d+), (\d+)\)", text)
    rect_match = re.search(r"MapRect = Rect2\(([^)]+)\)", text)
    if size_match is None or rect_match is None:
        problems.append("SizeCells or MapRect missing")
        return None
    width_m, height_m = int(size_match.group(1)), int(size_match.group(2))
    rect_values = [float(v) for v in rect_match.group(1).split(",")]
    if (rect_values[2] / PX_PER_M, rect_values[3] / PX_PER_M) != (width_m, height_m):
        problems.append("MapRect %s does not match SizeCells %dx%d" % (rect_match.group(1), width_m, height_m))
    check_tile_grid(text, width_m, height_m, problems)
    if (width_m, height_m) != tuple(entry["size_m"]):
        problems.append("catalog size %s differs from scene %dx%d" % (entry["size_m"], width_m, height_m))
    ext = ext_path_by_id(text)
    zone_nodes = re.findall(r'\[node name="[^"]+" type="Node2D" parent="Zones"[^\]]*\]\s*\nposition = Vector2\(([^)]+)\)[^\[]*?ZoneName = "([^"]+)"', text, re.S)
    if len(zone_nodes) != 4:
        problems.append("expected 4 Objective zones, found %d" % len(zone_nodes))
    zones = []
    for position_text, name in zone_nodes:
        x_px, y_px = parse_vector2(position_text)
        zones.append((name, x_px / PX_PER_M, y_px / PX_PER_M))
    # Zone area instances under Map/Obstacles, matched to a zone by position (the original maps also hold a forest).
    instances = []
    for match in re.finditer(r'\[node name="[^"]+" parent="Map/Obstacles" instance=ExtResource\("([^"]+)"\)[^\]]*\]\s*\nposition = Vector2\(([^)]+)\)', text):
        path = ext.get(match.group(1), "")
        if not path.startswith("res://scenes/zones/"):
            continue
        if not os.path.exists(os.path.join(REPO, path.replace("res://", ""))):
            problems.append("zone scene missing: %s" % path)
        x_px, y_px = parse_vector2(match.group(2))
        instances.append((os.path.basename(path), x_px / PX_PER_M, y_px / PX_PER_M))
    zone_files = []
    for name, cx, cy in zones:
        found = None
        for file_name, ix, iy in instances:
            if abs(ix - cx) < 0.5 and abs(iy - cy) < 0.5:
                found = file_name
        zone_files.append(found)
        if found is None:
            problems.append("no zone scene at the centre of %s" % name)
    facts["size"] = (width_m, height_m)
    facts["zones"] = zones
    facts["zone_files"] = zone_files
    check_zone_layout(zones, (width_m, height_m), problems)
    start_match = re.search(r"PlayerSpawnMeters = Vector2\(([^)]+)\)", text)
    if start_match and zones:
        start_x, start_y = parse_vector2(start_match.group(1))
        if math.hypot(start_x - zones[0][1], start_y - zones[0][2]) < PLAYER_START_MIN_M:
            problems.append("player start is less than %d m from zone 1" % PLAYER_START_MIN_M)
    bonus_count = len(re.findall(r"^BonusTroops = \d+", text, re.M))
    if entry_is_new(entry) and not 1 <= bonus_count <= 2:
        problems.append("%d zones give bonus troops (want 1 or 2)" % bonus_count)
    mission_match = re.search(r'MissionFile = ExtResource\("([^"]+)"\)', text)
    if mission_match:
        facts["mission_path"] = ext.get(mission_match.group(1), "")
    else:
        facts["mission_path"] = "res://data/missions/attack.tres"
    return scene_path


def check_zone_layout(zones, size, problems):
    width_m, height_m = size
    for name, cx, cy in zones:
        if cx < ZONE_EDGE_MARGIN_M or cy < ZONE_EDGE_MARGIN_M or cx > width_m - ZONE_EDGE_MARGIN_M or cy > height_m - ZONE_EDGE_MARGIN_M:
            problems.append("zone %s centre is closer than %d m to the map edge" % (name, ZONE_EDGE_MARGIN_M))
    for i in range(len(zones)):
        for j in range(i + 1, len(zones)):
            distance = math.hypot(zones[i][1] - zones[j][1], zones[i][2] - zones[j][2])
            if distance < MIN_ZONE_SPACING_M:
                problems.append("zones %s and %s are %.0f m apart (min %d)" % (zones[i][0], zones[j][0], distance, MIN_ZONE_SPACING_M))


def check_footprints(zone_files, zones, size, footprints, problems):
    """zone_files: scene file names in zone order; each footprint must lie inside the map and not overlap another."""
    width_m, height_m = size
    boxes = []
    for index, (name, cx, cy) in enumerate(zones):
        file_name = zone_files[index] if index < len(zone_files) else None
        if file_name is None or file_name not in footprints:
            continue
        min_x, min_y, max_x, max_y = footprints[file_name]
        box = (cx + min_x, cy + min_y, cx + max_x, cy + max_y)
        if box[0] < 0 or box[1] < 0 or box[2] > width_m or box[3] > height_m:
            problems.append("zone %s footprint leaves the map" % name)
        boxes.append((name, box))
    for i in range(len(boxes)):
        for j in range(i + 1, len(boxes)):
            a = boxes[i][1]
            b = boxes[j][1]
            if a[0] < b[2] and b[0] < a[2] and a[1] < b[3] and b[1] < a[3]:
                problems.append("zone footprints %s and %s overlap" % (boxes[i][0], boxes[j][0]))


def parse_mission(text):
    """Returns a list of squad dicts from a mission .tres file."""
    squads = []
    for block in re.split(r"\n\[sub_resource ", text)[1:]:
        if "SquadName" not in block:
            continue
        squad = {}
        for key in ("Riflemen", "MachineGunners", "Medics"):
            match = re.search(r"\n%s = (\d+)" % key, block)
            squad[key] = int(match.group(1)) if match else 0
        squad["SquadName"] = re.search(r'SquadName = "([^"]+)"', block).group(1)
        for key in ("SpawnMeters", "RallyMeters", "TargetMeters"):
            match = re.search(r"\n%s = Vector2\(([^)]+)\)" % key, block)
            squad[key] = parse_vector2(match.group(1)) if match else None
        delay = re.search(r"SpawnDelaySeconds = ([0-9.]+)", block)
        squad["Delay"] = float(delay.group(1)) if delay else 0.0
        squad["IsReserve"] = "IsReserve = true" in block
        squads.append(squad)
    return squads


def check_mission(entry, facts, problems, footprints_unused):
    mission_path = os.path.join(REPO, facts["mission_path"].replace("res://", ""))
    if not os.path.exists(mission_path):
        problems.append("mission file missing: %s" % facts["mission_path"])
        return
    squads = parse_mission(read_text(mission_path))
    width_m, height_m = facts["size"]
    total = 0
    for squad in squads:
        total += squad["Riflemen"] + squad["MachineGunners"] + squad["Medics"]
        for key in ("SpawnMeters", "RallyMeters"):
            point = squad[key]
            if point is None:
                continue
            if not (0 <= point[0] <= width_m and 0 <= point[1] <= height_m):
                problems.append("%s %s is outside the map" % (squad["SquadName"], key))
        if squad["IsReserve"]:
            spawn = squad["SpawnMeters"]
            for name, cx, cy in facts["zones"]:
                if math.hypot(spawn[0] - cx, spawn[1] - cy) <= RESERVE_MIN_DISTANCE_M:
                    problems.append("reserve %s is within %d m of zone %s" % (squad["SquadName"], RESERVE_MIN_DISTANCE_M, name))
    facts["enemies"] = total
    if entry["id"] not in ("attack", "crossroads") and total != NEW_MAP_ENEMY_COUNT:
        problems.append("enemy count is %d, expected %d" % (total, NEW_MAP_ENEMY_COUNT))


def run_godot(godot, smoke, only_id=None):
    """Runs the probe once. Smoke runs use one process per map: in one process, a battle started after an earlier map
    was freed crashed Godot with a null reference (seen after several maps; cause not found)."""
    command = [godot, "--headless", "--path", REPO, "-s", "tools/check_maps_probe.gd"]
    user_args = []
    if smoke:
        user_args.append("--smoke")
    if only_id is not None:
        user_args.append("--only=" + only_id)
    if user_args:
        command += ["--"] + user_args
    completed = subprocess.run(command, capture_output=True, text=True, timeout=900)
    results = {}
    for line in completed.stdout.splitlines():
        match = re.match(r"RESULT (\S+) (PASS|FAIL)(?: (.*))?$", line.strip())
        if match:
            results[match.group(1)] = (match.group(2) == "PASS", match.group(3) or "")
    return results


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--smoke", action="store_true")
    parser.add_argument("--godot", default=DEFAULT_GODOT)
    args = parser.parse_args()
    catalog = json.load(open(os.path.join(REPO, "data", "map_catalog.json"), encoding="utf8"))
    footprints = load_zone_footprints()
    static_problems = {}
    used_zone_files = set()
    for entry in catalog:
        problems = []
        facts = {}
        scene_path = check_scene(entry, footprints, problems, facts)
        if scene_path is not None:
            check_footprints(facts.get("zone_files", []), facts["zones"], facts["size"], footprints, problems)
            check_mission(entry, facts, problems, None)
            found_files = [name for name in facts.get("zone_files", []) if name is not None]
            if len(set(found_files)) != len(found_files):
                problems.append("the same zone scene is used twice")
            used_zone_files.update(facts.get("zone_files", []))
        static_problems[entry["id"]] = problems
    godot_results = run_godot(args.godot, False)
    if args.smoke:
        for entry in catalog:
            smoke_results = run_godot(args.godot, True, entry["id"])
            if entry["id"] not in smoke_results:
                godot_results[entry["id"]] = (False, "smoke: no result from Godot")
            elif not smoke_results[entry["id"]][0]:
                godot_results[entry["id"]] = (False, "smoke: " + smoke_results[entry["id"]][1])
    failures = 0
    for entry in catalog:
        problems = list(static_problems[entry["id"]])
        if entry["id"] in godot_results:
            passed, reason = godot_results[entry["id"]]
            if not passed:
                problems.append("headless: " + reason)
        else:
            problems.append("headless: no result from Godot")
        if entry["id"] in EXISTING_MAP_IDS:
            # Reported only: these maps were made before the generator and are not edited here.
            status = "KNOWN" if problems else "PASS"
        else:
            status = "PASS" if not problems else "FAIL"
            if problems:
                failures += 1
        print("%-16s %s %s" % (entry["id"], status, "; ".join(problems)))
    # Zones from the zones manifest that no map uses (ZoneMoat is left out: it is known to block the spawn strip).
    # The original Attack map (scenes/Main.tscn) also uses zone scenes; count every scene file that references them.
    for scene_file in os.listdir(os.path.join(REPO, "scenes")):
        if scene_file.endswith(".tscn"):
            for match in re.finditer(r"res://scenes/zones/(\w+\.tscn)", read_text(os.path.join(REPO, "scenes", scene_file))):
                used_zone_files.add(match.group(1))
    unused = []
    for file_name in sorted(footprints):
        if file_name not in used_zone_files and file_name != "ZoneMoat.tscn":
            unused.append(file_name)
    if unused:
        print("zone scenes not used by any map: " + ", ".join(unused))
    print("%d maps, %d failing" % (len(catalog), failures))
    return 1 if failures else 0


if __name__ == "__main__":
    sys.exit(main())
