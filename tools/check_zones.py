# Checks every zone scene in a folder (default scenes/zones): no Objective, spawn strip free, centre reachable, names unique, inside bounds.
# Usage: python tools/check_zones.py [scenes/zones folder]. Prints one line per zone and a summary; exit code 1 on any failure.
# The parsing helpers (read_zone, obstacles_of, footprint_of, tags_of) are also used by tools/zone_gen.py for the manifest.
import glob
import math
import os
import re
import struct
import sys

PX_PER_M = 16
STRIP_X0 = -12.0  # spawn strip (enemy squads spawn here), metres from zone centre
STRIP_X1 = 12.0
STRIP_Y0 = 10.0
STRIP_Y1 = 15.0
BOUND_X = 40.0    # obstacles must stay within x -40..40 and y -35..35 m
BOUND_Y = 35.0
SAMPLE_OFFSETS = [0.125, 0.375, 0.625, 0.875]  # 4x4 sample points per 1 m cell, as Map.AddObstacle uses
SAMPLES_TO_BLOCK = 7
REPO_ROOT = os.path.normpath(os.path.join(os.path.dirname(os.path.abspath(__file__)), ".."))
SPRITE_FOLDER = os.path.join(REPO_ROOT, "assets", "sprites")

# Colours used by the greybox pieces (see zone_gen.py palette); used for manifest tags only.
TAG_COLOURS = {
    "water": (0.25, 0.45, 0.75),
    "sandbags": (0.6, 0.52, 0.36),
    "crates": (0.45, 0.34, 0.2),
    "walls": (0.5, 0.48, 0.44),
    "buildings": (0.35, 0.33, 0.3),
    "roofs": (0.5, 0.28, 0.22),
    "hedges": (0.2, 0.4, 0.2),
    "rubble": (0.42, 0.4, 0.37),
}


def read_zone(path):
    # Plain-text parse of a .tscn: ext resources, nodes with groups and properties.
    text = open(path, encoding="utf-8").read()
    ext = {}
    nodes = []
    current = None
    for raw in text.splitlines():
        line = raw.strip()
        if line.startswith("[ext_resource"):
            res_path = re.search(r'path="res://([^"]+)"', line).group(1)
            ext[re.search(r'id="([^"]+)"', line).group(1)] = res_path
            current = None
        elif line.startswith("[node"):
            name = re.search(r'name="([^"]*)"', line).group(1)
            type_match = re.search(r'type="([^"]*)"', line)
            groups_match = re.search(r"groups=\[([^\]]*)\]", line)
            groups = re.findall(r'"([^"]*)"', groups_match.group(1)) if groups_match else []
            current = {"name": name, "type": type_match.group(1) if type_match else "", "groups": groups, "props": {}}
            nodes.append(current)
        elif line.startswith("["):
            current = None
        elif "=" in line and current is not None:
            key, value = line.split("=", 1)
            current["props"][key.strip()] = value.strip()
    return {"path": path, "name": os.path.basename(path)[:-5], "text": text, "ext": ext, "nodes": nodes}


def read_png_size(file_name):
    data = open(os.path.join(SPRITE_FOLDER, file_name), "rb").read(24)
    width, height = struct.unpack(">II", data[16:24])
    return width, height


def vector_of(value):
    match = re.search(r"Vector2\(([-\d.e]+),\s*([-\d.e]+)\)", value)
    return float(match.group(1)), float(match.group(2))


def colour_of(value):
    parts = re.search(r"Color\(([^)]*)\)", value).group(1).split(",")
    return float(parts[0]), float(parts[1]), float(parts[2])


def obstacles_of(zone, problems):
    # Every ColorRect and Sprite2D as a rectangle in metres, relative to the zone centre.
    found = []
    for node in zone["nodes"]:
        props = node["props"]
        if node["type"] == "ColorRect":
            if "offset_left" in props:
                x0 = float(props["offset_left"]) / PX_PER_M
                y0 = float(props["offset_top"]) / PX_PER_M
                x1 = float(props["offset_right"]) / PX_PER_M
                y1 = float(props["offset_bottom"]) / PX_PER_M
            else:
                problems.append("%s uses position/size, not offsets" % node["name"])
                continue
            found.append({"name": node["name"], "kind": "rect", "x0": x0, "y0": y0, "x1": x1, "y1": y1,
                          "groups": node["groups"], "colour": colour_of(props["color"]), "texture": ""})
        elif node["type"] == "Sprite2D":
            for unsupported in ("scale", "centered", "offset", "rotation"):
                if unsupported in props:
                    problems.append("%s sets %s (not checked)" % (node["name"], unsupported))
            texture_file = zone["ext"][re.search(r"ExtResource\(\"([^\"]+)\"\)", props["texture"]).group(1)]
            width, height = read_png_size(os.path.basename(texture_file))
            cx, cy = vector_of(props["position"])
            half_w = width / 2.0 / PX_PER_M
            half_h = height / 2.0 / PX_PER_M
            x_m = cx / PX_PER_M
            y_m = cy / PX_PER_M
            found.append({"name": node["name"], "kind": "sprite", "x0": x_m - half_w, "y0": y_m - half_h,
                          "x1": x_m + half_w, "y1": y_m + half_h, "groups": node["groups"], "colour": None,
                          "texture": os.path.basename(texture_file)[:-4]})
    return found


def footprint_of(obstacles):
    if not obstacles:
        return (0.0, 0.0, 0.0, 0.0)
    return (min(o["x0"] for o in obstacles), min(o["y0"] for o in obstacles),
            max(o["x1"] for o in obstacles), max(o["y1"] for o in obstacles))


def blocked_cells(obstacles):
    # 1 m cells blocked the way Map.AddObstacle does it (rects exact; sprites use their full box, a conservative stand-in).
    blocked = set()
    for o in obstacles:
        for iy in range(int(math.floor(o["y0"])) - 1, int(math.ceil(o["y1"])) + 1):
            for ix in range(int(math.floor(o["x0"])) - 1, int(math.ceil(o["x1"])) + 1):
                hits = 0
                for sy in SAMPLE_OFFSETS:
                    for sx in SAMPLE_OFFSETS:
                        px = ix + sx
                        py = iy + sy
                        if o["x0"] <= px < o["x1"] and o["y0"] <= py < o["y1"]:
                            hits += 1
                if hits >= SAMPLES_TO_BLOCK:
                    blocked.add((ix, iy))
    return blocked


def reachable(blocked, starts, target):
    # Flood fill over free 1 m cells within the bounds grid from the start cells; True if target is reached.
    seen = set()
    stack = []
    for cell in starts:
        if cell not in blocked and cell not in seen:
            seen.add(cell)
            stack.append(cell)
    while stack:
        ix, iy = stack.pop()
        if (ix, iy) == target:
            return True
        for nx, ny in ((ix + 1, iy), (ix - 1, iy), (ix, iy + 1), (ix, iy - 1)):
            if nx < -int(BOUND_X) or nx >= int(BOUND_X) or ny < -int(BOUND_Y) or ny >= int(BOUND_Y):
                continue
            if (nx, ny) in blocked or (nx, ny) in seen:
                continue
            seen.add((nx, ny))
            stack.append((nx, ny))
    return False


def tags_of(zone, obstacles):
    tags = []
    colours = [o["colour"] for o in obstacles if o["colour"] is not None]
    for tag, rgb in TAG_COLOURS.items():
        if any(all(abs(c[i] - rgb[i]) < 0.01 for i in range(3)) for c in colours):
            tags.append(tag)
    textures = [o["texture"] for o in obstacles if o["texture"]]
    if any(t.startswith("tree") for t in textures):
        tags.append("trees")
    if any(t == "bush" for t in textures):
        tags.append("bushes")
    if any(t.startswith("boulder") for t in textures):
        tags.append("boulders")
    if any(t == "stone_wall" for t in textures):
        tags.append("stone_walls")
    if len(obstacles) >= 80:
        tags.append("dense")
    elif len(obstacles) < 30:
        tags.append("open")
    return tags


def overlaps_strip(o):
    return o["x0"] < STRIP_X1 and o["x1"] > STRIP_X0 and o["y0"] < STRIP_Y1 and o["y1"] > STRIP_Y0


def check_zone(path):
    # Returns (obstacles, problems) for one scene.
    zone = read_zone(path)
    problems = []
    if "Objective" in zone["text"]:
        problems.append("mentions Objective (zones must not have one)")
    for node in zone["nodes"]:
        if node["type"] not in ("Node2D", "ColorRect", "Sprite2D"):
            problems.append("node %s has type %s" % (node["name"], node["type"]))
        if "script" in node["props"]:
            problems.append("node %s has a script" % node["name"])
    names = [node["name"] for node in zone["nodes"]]
    for name in set(names):
        if names.count(name) > 1:
            problems.append("duplicate node name %s" % name)
    obstacles = obstacles_of(zone, problems)
    for o in obstacles:
        if overlaps_strip(o):
            problems.append("%s blocks the spawn strip" % o["name"])
        if o["x0"] < -BOUND_X or o["x1"] > BOUND_X or o["y0"] < -BOUND_Y or o["y1"] > BOUND_Y:
            problems.append("%s is outside the bounds" % o["name"])
    blocked = blocked_cells(obstacles)
    centre = (0, 0)
    outer = [(x, y) for x in range(-int(BOUND_X), int(BOUND_X)) for y in (-int(BOUND_Y), int(BOUND_Y) - 1)]
    outer += [(x, y) for y in range(-int(BOUND_Y), int(BOUND_Y)) for x in (-int(BOUND_X), int(BOUND_X) - 1)]
    south = [(x, int(BOUND_Y) - 1) for x in range(-int(BOUND_X), int(BOUND_X))]
    if not reachable(blocked, outer, centre):
        problems.append("circle is sealed off: centre not reachable from outside")
    elif not reachable(blocked, south, centre):
        problems.append("centre not reachable from the south edge (player side)")
    return zone, obstacles, problems


def main(argv):
    folder = argv[1] if len(argv) > 1 else os.path.join(REPO_ROOT, "scenes", "zones")
    paths = sorted(glob.glob(os.path.join(folder, "Zone*.tscn")))
    failed = 0
    for path in paths:
        zone, obstacles, problems = check_zone(path)
        if problems:
            failed += 1
            print("FAIL %s: %s" % (zone["name"], "; ".join(problems)))
        else:
            x0, y0, x1, y1 = footprint_of(obstacles)
            print("OK   %s  obstacles=%d  footprint x %.1f..%.1f  y %.1f..%.1f" % (zone["name"], len(obstacles), x0, x1, y0, y1))
    print("Summary: %d zones checked, %d failed" % (len(paths), failed))
    return 1 if failed else 0


if __name__ == "__main__":
    sys.exit(main(sys.argv))
