# Generates the attack maps: scenes/maps/<id>.tscn, data/missions/<id>.tres and data/map_catalog.json.
# Run from the repo root: python tools/map_gen.py. Every map is a MAPS entry below: size, player start,
# four zones (south to north), terrain features, reserves and the north-edge wave spawn.
# Units in the definitions are metres (x right, y down, +y is south toward the player). Tiles are 4 m.
import base64
import json
import os
import re
import struct

REPO = os.path.abspath(os.path.join(os.path.dirname(__file__), ".."))
CROSSROADS_SCENE = os.path.join(REPO, "scenes", "Crossroads.tscn")

GRASS = (1, 0)
DIRT = (2, 0)
WATER = (3, 0)
TILE_M = 4
PX_PER_M = 16

# Each zone: (zone scene file without .tscn, zone name, centre x, centre y, bonus troops, bonus medics).
# Reserves: 3 squads of 3 riflemen, 1 MG, 1 medic at these points. Waves spawn at (wave_x, 4).
# Features: ('river', y0, y1, [(x0, x1), ...]) water band across the map with dirt fords;
#           ('water', x0, y0, x1, y1) water rectangle; ('lake', cx, cy, r) water disc;
#           ('dirt', x0, y0, x1, y1) dirt rectangle; ('wall', y, x0, x1, [(gate0, gate1), ...]) 2 m wall with gates.
MAPS = [
    {
        "id": "salt_flats", "name": "Salt Flats", "difficulty": "Entry", "size": (200, 300),
        "start": (100, 280), "wave_x": 100,
        "description": "Pale flats south of a dry canyon. Four outposts in a zigzag, a small lake to walk around.",
        "zones": [
            ("ZoneDesertOutpost", "Outpost", 80, 225, 8, 2),
            ("ZoneBunkerComplex", "Bunkers", 150, 165, 0, 0),
            ("ZoneCanyon", "Canyon", 70, 105, 0, 0),
            ("ZoneRailYard", "Rail Yard", 150, 45, 0, 0),
        ],
        "reserves": [(30, 200), (170, 110), (100, 20)],
        "features": [("dirt", 0, 140, 200, 200), ("lake", 140, 215, 6)],
    },
    {
        "id": "harbour_road", "name": "Harbour Road", "difficulty": "Standard", "size": (240, 260),
        "start": (40, 245), "wave_x": 30,
        "description": "A harbour below a river with two fords and a bridge. Attack north along the road.",
        "zones": [
            ("ZoneHarbour", "Harbour", 120, 205, 8, 2),
            ("ZoneMarketSquare", "Market", 60, 128, 0, 0),
            ("ZoneLighthouse", "Lighthouse", 180, 80, 0, 0),
            ("ZoneSnowFort", "Snow Fort", 110, 45, 0, 0),
        ],
        "reserves": [(200, 170), (30, 60), (200, 130)],
        "features": [("river", 148, 156, [(60, 72), (168, 180)])],
    },
    {
        "id": "iron_ridge", "name": "Iron Ridge", "difficulty": "Standard", "size": (180, 320),
        "start": (90, 310), "wave_x": 150,
        "description": "Two long walls with gates cut the valley. Mills, a mine and a tunnel mouth hold the high ground.",
        "zones": [
            ("ZoneFactory", "Factory", 90, 260, 8, 2),
            ("ZoneWindmills", "Windmills", 60, 180, 0, 0),
            ("ZoneMine", "Mine", 130, 105, 0, 0),
            ("ZoneTunnelMouths", "Tunnels", 60, 35, 0, 0),
        ],
        "reserves": [(25, 200), (150, 200), (160, 40)],
        "features": [("wall", 215, 0, 180, [(20, 32), (120, 132)]), ("wall", 135, 10, 170, [(80, 92)])],
    },
    {
        "id": "ember_pass", "name": "Ember Pass", "difficulty": "Hard", "size": (160, 280),
        "start": (50, 272), "wave_x": 80,
        "description": "A narrow pass with a swamp at the bottom, a dam in the middle and a chapel at the top.",
        "zones": [
            ("ZoneSwamp", "Swamp", 80, 230, 0, 0),
            ("ZoneDam", "Dam", 80, 150, 0, 0),
            ("ZoneBridgeCrossing", "Bridge", 45, 80, 8, 2),
            ("ZoneGraveyardChapel", "Chapel", 110, 40, 0, 0),
        ],
        "reserves": [(20, 180), (140, 130), (120, 255)],
        "features": [("dirt", 60, 60, 100, 110), ("lake", 130, 170, 10)],
    },
    {
        "id": "willow_fen", "name": "Willow Fen", "difficulty": "Entry", "size": (200, 260),
        "start": (150, 240), "wave_x": 60,
        "description": "Orchards and a maze of hedges sink into fen water. Two outposts give bonus troops.",
        "zones": [
            ("ZoneOrchard", "Orchard", 70, 225, 0, 0),
            ("ZoneFarmlandMaze", "Maze", 140, 160, 8, 2),
            ("ZoneJungleRuins", "Jungle", 60, 110, 0, 0),
            ("ZoneSnowFort", "Old Fort", 130, 40, 0, 0),
        ],
        "reserves": [(30, 190), (110, 130), (180, 100)],
        "features": [("lake", 100, 190, 8), ("dirt", 150, 100, 200, 120)],
    },
    {
        "id": "stonecross", "name": "Stonecross", "difficulty": "Standard", "size": (240, 240),
        "start": (30, 230), "wave_x": 200,
        "description": "A square of roadblocks and a monastery. A single wall with two gates splits the north from the south.",
        "zones": [
            ("ZoneRoadblock", "Roadblock", 120, 200, 0, 0),
            ("ZoneMonastery", "Monastery", 60, 130, 8, 2),
            ("ZoneMarketSquare", "Stonecross Market", 170, 100, 0, 0),
            ("ZoneTrenchLines", "Trenches", 110, 30, 0, 0),
        ],
        "reserves": [(200, 170), (30, 90), (60, 200)],
        "features": [("wall", 165, 0, 240, [(20, 34), (140, 156)]), ("lake", 200, 200, 10)],
    },
    {
        "id": "red_mesa", "name": "Red Mesa", "difficulty": "Hard", "size": (160, 320),
        "start": (70, 305), "wave_x": 130,
        "description": "A tall mesa of airfield, mine and lighthouse. The river has fords on both sides.",
        "zones": [
            ("ZoneAirfield", "Airfield", 80, 245, 0, 0),
            ("ZoneMine", "Red Mine", 50, 175, 0, 0),
            ("ZoneShipwreck", "Wreck", 120, 110, 8, 2),
            ("ZoneLighthouse", "Mesa Light", 60, 45, 0, 0),
        ],
        "reserves": [(140, 190), (20, 110), (120, 20)],
        "features": [("river", 200, 208, [(20, 34), (120, 136)])],
    },
    {
        "id": "frost_line", "name": "Frost Line", "difficulty": "Standard", "size": (220, 280),
        "start": (40, 262), "wave_x": 190,
        "description": "Snow cemeteries and a ruined town. A wall with one gate guards the first zone.",
        "zones": [
            ("ZoneCemetery", "Cemetery", 130, 240, 0, 0),
            ("ZoneGraveyardChapel", "Frost Chapel", 70, 160, 8, 2),
            ("ZoneRuins", "Ruins", 170, 110, 0, 0),
            ("ZoneCompound", "Compound", 80, 40, 0, 0),
        ],
        "reserves": [(30, 120), (200, 60), (150, 180)],
        "features": [("wall", 200, 0, 100, [(40, 54)]), ("lake", 200, 220, 9)],
    },
    {
        "id": "long_bridge", "name": "Long Bridge", "difficulty": "Entry", "size": (240, 200),
        "start": (30, 185), "wave_x": 120,
        "description": "A wide river with one ford in the middle. Bridge crossing on the south bank, dam and oil field north.",
        "zones": [
            ("ZoneBridgeCrossing", "Long Bridge", 120, 150, 0, 0),
            ("ZoneDam", "Long Dam", 185, 55, 0, 0),
            ("ZoneQuarry", "Quarry Lane", 45, 62, 8, 2),
            ("ZoneOilField", "Oil Field", 110, 35, 0, 0),
        ],
        "reserves": [(30, 110), (200, 120), (150, 75)],
        "features": [("river", 90, 98, [(100, 116)]), ("lake", 200, 130, 8)],
    },
    {
        "id": "dust_bowl", "name": "Dust Bowl", "difficulty": "Hard", "size": (200, 340),
        "start": (100, 326), "wave_x": 100,
        "description": "A long dry valley of dirt. A wall with two gates crosses it under the first oil field.",
        "zones": [
            ("ZoneOilField", "Dust Oil", 100, 280, 0, 0),
            ("ZoneTunnelMouths", "Dust Tunnels", 50, 215, 0, 0),
            ("ZoneOrchard", "Dust Orchard", 150, 150, 8, 2),
            ("ZoneVillage", "Dust Village", 60, 70, 0, 0),
        ],
        "reserves": [(30, 130), (170, 230), (150, 20)],
        "features": [("dirt", 0, 120, 200, 170), ("wall", 240, 0, 200, [(20, 36), (150, 170)])],
    },
    {
        "id": "cinder_valley", "name": "Cinder Valley", "difficulty": "Standard", "size": (180, 240),
        "start": (30, 225), "wave_x": 150,
        "description": "Trenches, sandbag lanes and a burnt outpost in a narrow valley. A lake sits on the east side.",
        "zones": [
            ("ZoneTrenchLines", "Cinder Trenches", 90, 200, 0, 0),
            ("ZoneSandbagLanes", "Sandbag Lanes", 50, 130, 8, 2),
            ("ZoneDesertOutpost", "Burnt Outpost", 140, 100, 0, 0),
            ("ZoneSnowFort", "Cinder Fort", 90, 35, 0, 0),
        ],
        "reserves": [(30, 90), (165, 175), (40, 30)],
        "features": [("lake", 150, 180, 10)],
    },
    {
        "id": "thornwood", "name": "Thornwood", "difficulty": "Hard", "size": (240, 300),
        "start": (60, 290), "wave_x": 30,
        "description": "A forest and swamp with thorn bushes. A wall with gates separates the forest from the farm.",
        "zones": [
            ("ZoneForest", "Forest", 120, 245, 0, 0),
            ("ZoneSwamp", "Thorn Swamp", 60, 180, 8, 2),
            ("ZoneFarm", "Thorn Farm", 170, 115, 0, 0),
            ("ZoneCompound", "Thorn Keep", 100, 40, 0, 0),
        ],
        "reserves": [(200, 200), (20, 110), (150, 75)],
        "features": [("wall", 215, 0, 240, [(40, 56), (150, 166)])],
    },
]


def build_tile_map(width_m, height_m, features):
    """Returns the Ground tile list: a dict (tx, ty) -> atlas tile, painted by the features in order."""
    tiles_wide = width_m // TILE_M
    tiles_high = height_m // TILE_M
    tiles = {}
    for ty in range(tiles_high):
        for tx in range(tiles_wide):
            tiles[(tx, ty)] = GRASS
    for feature in features:
        kind = feature[0]
        if kind == "river":
            paint_rect(tiles, 0, feature[1], width_m, feature[2], WATER)
            for ford in feature[3]:
                paint_rect(tiles, ford[0], feature[1], ford[1], feature[2], DIRT)
        elif kind == "water":
            paint_rect(tiles, feature[1], feature[2], feature[3], feature[4], WATER)
        elif kind == "dirt":
            paint_rect(tiles, feature[1], feature[2], feature[3], feature[4], DIRT)
        elif kind == "lake":
            paint_disc(tiles, feature[1], feature[2], feature[3], WATER)
    return tiles


def paint_rect(tiles, x0, y0, x1, y1, atlas):
    """Paints every tile whose 4 m square lies inside the metre rectangle [x0, x1) x [y0, y1)."""
    for ty in range(y0 // TILE_M, (y1 + TILE_M - 1) // TILE_M):
        for tx in range(x0 // TILE_M, (x1 + TILE_M - 1) // TILE_M):
            if (tx, ty) in tiles:
                tiles[(tx, ty)] = atlas


def paint_disc(tiles, cx, cy, radius, atlas):
    """Paints every tile whose centre is within radius metres of (cx, cy)."""
    for (tx, ty) in tiles:
        centre_x = tx * TILE_M + TILE_M / 2.0
        centre_y = ty * TILE_M + TILE_M / 2.0
        if (centre_x - cx) ** 2 + (centre_y - cy) ** 2 <= radius * radius:
            tiles[(tx, ty)] = atlas


def encode_tiles(tiles):
    """Packs tiles in Godot 4 TileMapLayer format: a 2 byte header, then 12 bytes per cell."""
    data = bytearray(b"\x00\x00")
    for (tx, ty) in sorted(tiles, key=lambda cell: (cell[1], cell[0])):
        atlas = tiles[(tx, ty)]
        data += struct.pack("<hhHhhH", tx, ty, 0, atlas[0], atlas[1], 0)
    return base64.b64encode(bytes(data)).decode("ascii")


def fmt(value):
    """Formats a number the way Godot writes it in .tscn and .tres files."""
    if isinstance(value, float) and value == int(value):
        return str(int(value))
    if isinstance(value, float):
        return ("%.4f" % value).rstrip("0")
    return str(value)


def read_crossroads_ext_lines():
    """Returns the Crossroads header lines by script/tileset path, so the new scenes keep the same uids."""
    lines = {}
    with open(CROSSROADS_SCENE, encoding="utf8") as handle:
        for line in handle:
            match = re.search(r'path="([^"]+)" id="([^"]+)"', line)
            if line.startswith("[ext_resource") and match:
                lines[match.group(1)] = line.rstrip("\n")
    return lines


def ext_id_of(line):
    return re.search(r'\bid="([^"]+)"', line).group(1)  # \b skips the id inside uid="..."


def build_scene(map_def, mission_path, scene_ext_lines):
    width, height = map_def["size"]
    zones = map_def["zones"]
    # ext resources: the shared scripts (with their uids from Crossroads), then the zone scenes and the mission.
    shared_paths = [
        "res://scripts/Main.cs", "res://scripts/Map.cs", "res://scripts/SelectionManager.cs",
        "res://scripts/CameraController.cs", "res://assets/tileset.tres", "res://assets/hud/Hud.tscn",
        "res://scripts/Objective.cs", "res://scripts/Bullets.cs", "res://scripts/Fog.cs",
    ]
    ids = {}
    header = ["[gd_scene format=4]", ""]
    for path in shared_paths:
        line = scene_ext_lines[path]
        ids[path] = ext_id_of(line)
        header.append(line)
    for index, zone in enumerate(zones):
        path = "res://scenes/zones/%s.tscn" % zone[0]
        ids[path] = "z%d" % (index + 1)
        header.append('[ext_resource type="PackedScene" path="%s" id="%s"]' % (path, ids[path]))
    mission_res = "res://data/missions/%s.tres" % map_def["id"]
    ids[mission_res] = "mission"
    header.append('[ext_resource type="Resource" path="%s" id="mission"]' % mission_res)

    tiles = build_tile_map(width, height, map_def["features"])
    start_x, start_y = map_def["start"]
    body = []
    body.append('[node name="Main" type="Node2D"]')
    body.append('script = ExtResource("%s")' % ids["res://scripts/Main.cs"])
    body.append("PlayerSpawnMeters = Vector2(%s, %s)" % (fmt(start_x), fmt(start_y)))
    body.append('MissionFile = ExtResource("mission")')
    body.append("")
    body.append('[node name="Ground" type="TileMapLayer" parent="."]')
    body.append('tile_map_data = PackedByteArray("%s")' % encode_tiles(tiles))
    body.append('tile_set = ExtResource("%s")' % ids["res://assets/tileset.tres"])
    body.append("")
    body.append('[node name="Zones" type="Node2D" parent="."]')
    body.append("")
    for index, zone in enumerate(zones):
        body.append('[node name="Zone%d" type="Node2D" parent="Zones"]' % (index + 1))
        body.append("position = Vector2(%s, %s)" % (fmt(zone[2] * PX_PER_M), fmt(zone[3] * PX_PER_M)))
        body.append('script = ExtResource("%s")' % ids["res://scripts/Objective.cs"])
        body.append('ZoneName = "%s"' % zone[1])
        if zone[4] > 0:
            body.append("BonusTroops = %d" % zone[4])
            body.append("BonusMedics = %d" % zone[5])
        body.append("")
    body.append('[node name="Map" type="Node2D" parent="."]')
    body.append('script = ExtResource("%s")' % ids["res://scripts/Map.cs"])
    body.append("SizeCells = Vector2i(%d, %d)" % (width, height))
    body.append("")
    body.append('[node name="Obstacles" type="Node2D" parent="Map"]')
    body.append("")
    for index, zone in enumerate(zones):
        node_name = "%sArea" % zone[0].replace("Zone", "", 1)
        body.append('[node name="%s" parent="Map/Obstacles" instance=ExtResource("%s")]' % (node_name, ids["res://scenes/zones/%s.tscn" % zone[0]]))
        body.append("position = Vector2(%s, %s)" % (fmt(zone[2] * PX_PER_M), fmt(zone[3] * PX_PER_M)))
        body.append("")
    wall_number = 0
    for feature in map_def["features"]:
        if feature[0] != "wall":
            continue
        for rect in wall_rects(feature):
            wall_number += 1
            body.append('[node name="Wall%d" type="ColorRect" parent="Map/Obstacles" groups=["blocks_vision", "blocks_bullets"]]' % wall_number)
            body.append("offset_left = %s" % fmt(rect[0] * PX_PER_M))
            body.append("offset_top = %s" % fmt(rect[1] * PX_PER_M))
            body.append("offset_right = %s" % fmt(rect[2] * PX_PER_M))
            body.append("offset_bottom = %s" % fmt(rect[3] * PX_PER_M))
            body.append("mouse_filter = 2")
            body.append("color = Color(0.5, 0.48, 0.44, 1)")
            body.append("")
    body.append('[node name="Soldiers" type="Node2D" parent="."]')
    body.append("")
    body.append('[node name="Bullets" type="Node2D" parent="."]')
    body.append('script = ExtResource("%s")' % ids["res://scripts/Bullets.cs"])
    body.append("")
    body.append('[node name="Fog" type="Sprite2D" parent="."]')
    body.append("process_mode = 3")
    body.append('script = ExtResource("%s")' % ids["res://scripts/Fog.cs"])
    body.append("")
    body.append('[node name="Selection" type="Node2D" parent="."]')
    body.append("process_mode = 3")
    body.append('script = ExtResource("%s")' % ids["res://scripts/SelectionManager.cs"])
    body.append("")
    body.append('[node name="Camera" type="Camera2D" parent="."]')
    body.append("process_mode = 3")
    body.append("position = Vector2(%s, %s)" % (fmt(start_x * PX_PER_M), fmt((start_y - 40) * PX_PER_M)))
    body.append('script = ExtResource("%s")' % ids["res://scripts/CameraController.cs"])
    body.append("MapRect = Rect2(0, 0, %d, %d)" % (width * PX_PER_M, height * PX_PER_M))
    body.append("")
    body.append('[node name="HUD" parent="." instance=ExtResource("%s")]' % ids["res://assets/hud/Hud.tscn"])
    return "\n".join(header) + "\n\n" + "\n".join(body) + "\n"


def wall_rects(feature):
    """Splits a wall with gates into solid 2 m rectangles [x0, y0, x1, y1] in metres."""
    y = feature[1]
    x_start = feature[2]
    x_end = feature[3]
    gates = sorted(feature[4])
    rects = []
    cursor = x_start
    for gate in gates:
        if gate[0] > cursor:
            rects.append((cursor, y, gate[0], y + 2))
        cursor = gate[1]
    if cursor < x_end:
        rects.append((cursor, y, x_end, y + 2))
    return rects


def squad_text(index, name, riflemen, machine_gunners, medics, spawn, rally, order, area, trigger, reserve):
    lines = ['[sub_resource type="Resource" id="Spec%d"]' % index, 'script = ExtResource("1")',
             'SquadName = "%s"' % name, "Riflemen = %d" % riflemen, "MachineGunners = %d" % machine_gunners,
             "Medics = %d" % medics, "SpawnMeters = Vector2(%s, %s)" % (fmt(spawn[0]), fmt(spawn[1])),
             "RallyMeters = Vector2(%s, %s)" % (fmt(rally[0]), fmt(rally[1])), "StartOrder = %d" % order,
             "TargetIsZone = false", "TargetMeters = Vector2(%s, %s)" % (fmt(spawn[0]), fmt(spawn[1])),
             "AreaRadiusMeters = %s" % fmt(area)]
    if trigger is not None:
        lines.append("TriggerDistanceMeters = %s" % fmt(trigger))
    if reserve:
        lines.append("IsReserve = true")
    return "\n".join(lines) + "\n"


def wave_text(index, name, delay, spawn):
    lines = ['[sub_resource type="Resource" id="Spec%d"]' % index, 'script = ExtResource("1")',
             'SquadName = "%s"' % name, "Riflemen = 2", "MachineGunners = 0", "Medics = 0",
             "SpawnDelaySeconds = %s" % fmt(delay), "SpawnMeters = Vector2(%s, %s)" % (fmt(spawn[0]), fmt(spawn[1])),
             "RallyMeters = Vector2(%s, %s)" % (fmt(spawn[0]), fmt(spawn[1])), "StartOrder = 1",
             "TargetIsZone = false", "TargetMeters = Vector2(%s, %s)" % (fmt(spawn[0]), fmt(spawn[1])),
             "AreaRadiusMeters = 4", "IsReserve = true"]
    return "\n".join(lines) + "\n"


def build_mission(map_def):
    zones = map_def["zones"]
    squads = []
    for index, zone in enumerate(zones):
        centre = (zone[2], zone[3])
        if index + 1 < len(zones):
            next_zone = zones[index + 1]
            garrison_rally = (next_zone[2] - 2, next_zone[3] + 9)
            ambush_rally = (next_zone[2] + 6, next_zone[3] + 9)
        else:
            # The northern-most zone retreats into its own centre, which the checker verifies is walkable.
            garrison_rally = centre
            ambush_rally = centre
        garrison_spawn = (centre[0] - 6, centre[1] + 12.5)
        ambush_spawn = (centre[0] + 6, centre[1] + 13)
        squads.append(("%s Garrison" % zone[1], 8, 2, 1, garrison_spawn, garrison_rally, 1, 3.0, 25.0, False))
        squads.append(("%s Ambush" % zone[1], 7, 1, 1, ambush_spawn, ambush_rally, 3, 3.0, 22.0, False))
    for index, spot in enumerate(map_def["reserves"]):
        squads.append(("Reserve %s" % "ABC"[index], 3, 1, 1, spot, spot, 1, 4.0, None, True))
    texts = []
    for index, squad in enumerate(squads):
        texts.append(squad_text(index, squad[0], squad[1], squad[2], squad[3], squad[4], squad[5], squad[6], squad[7], squad[8], squad[9]))
    wave_index = len(squads)
    wave_spawn = (map_def["wave_x"], 4)
    texts.append(wave_text(wave_index, "Wave 1", 90.0, wave_spawn))
    texts.append(wave_text(wave_index + 1, "Wave 2", 180.0, wave_spawn))
    total = wave_index + 2
    sub_names = ", ".join('SubResource("Spec%d")' % i for i in range(total))
    header = ['[gd_resource type="Resource" script_class="MissionScript" format=3]', "",
              '[ext_resource type="Script" path="res://scripts/SquadSpec.cs" id="1"]',
              '[ext_resource type="Script" path="res://scripts/MissionScript.cs" id="2"]', ""]
    footer = ['[resource]', 'script = ExtResource("2")',
              'Squads = Array[ExtResource("1")]([%s])' % sub_names]
    return "\n".join(header) + "\n".join(texts).replace("\n[sub_resource", "\n[sub_resource") + "\n" + "\n".join(footer) + "\n"


def catalog_entry(map_def):
    width, height = map_def["size"]
    return {
        "id": map_def["id"],
        "name": map_def["name"],
        "scene": "res://scenes/maps/%s.tscn" % map_def["id"],
        "description": map_def["description"],
        "zones": len(map_def["zones"]),
        "size_m": [width, height],
        "difficulty": map_def["difficulty"],
    }


# The two maps made before this generator. They stay first in the menu and are not regenerated.
EXISTING_CATALOG = [
    {"id": "attack", "name": "Attack", "scene": "res://scenes/Main.tscn",
     "description": "The original greybox attack: fords, a sandbag camp, a fort, a moat and a keep.",
     "zones": 4, "size_m": [150, 350], "difficulty": "Standard"},
    {"id": "crossroads", "name": "Crossroads", "scene": "res://scenes/Crossroads.tscn",
     "description": "Farms and quarries at a river crossroads. 99 enemies.",
     "zones": 4, "size_m": [200, 200], "difficulty": "Standard"},
]


def main():
    scene_ext_lines = read_crossroads_ext_lines()
    maps_dir = os.path.join(REPO, "scenes", "maps")
    missions_dir = os.path.join(REPO, "data", "missions")
    os.makedirs(maps_dir, exist_ok=True)
    catalog = list(EXISTING_CATALOG)
    for map_def in MAPS:
        mission_path = os.path.join(missions_dir, "%s.tres" % map_def["id"])
        with open(os.path.join(maps_dir, "%s.tscn" % map_def["id"]), "w", encoding="utf8", newline="\n") as handle:
            handle.write(build_scene(map_def, mission_path, scene_ext_lines))
        with open(mission_path, "w", encoding="utf8", newline="\n") as handle:
            handle.write(build_mission(map_def))
        catalog.append(catalog_entry(map_def))
    with open(os.path.join(REPO, "data", "map_catalog.json"), "w", encoding="utf8", newline="\n") as handle:
        json.dump(catalog, handle, indent=2)
        handle.write("\n")
    print("Wrote %d maps and the catalog (%d entries)." % (len(MAPS), len(catalog)))


if __name__ == "__main__":
    main()
