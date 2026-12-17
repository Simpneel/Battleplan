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
        "id": "salt_flats", "name": "Salt Flats", "size": (200, 300),
        "start": (100, 280), "wave_x": 100,
        "description": "Pale flats south of a dry canyon. Desert outposts and bunkers in a zigzag, a small lake to walk around.",
        "zones": [
            ("ZoneDesertOutpost", 80, 225, 8, 2),
            ("ZoneBunkerComplex", 150, 165, 0, 0),
            ("ZoneCanyon", 70, 105, 0, 0),
            ("ZoneSalineFlats", 150, 45, 0, 0),
        ],
        "reserves": [(30, 200), (170, 110), (100, 20)],
        "features": [("dirt", 0, 140, 200, 200), ("lake", 140, 215, 6)],
    },
    {
        "id": "harbour_road", "name": "Harbour Road", "size": (240, 260),
        "start": (40, 245), "wave_x": 30,
        "description": "A harbour below a river with two fords and a bridge. Attack north along the road past the market and lighthouse.",
        "zones": [
            ("ZoneHarbour", 120, 205, 8, 2),
            ("ZoneMarketSquare", 60, 128, 0, 0),
            ("ZoneLighthouse", 180, 80, 0, 0),
            ("ZoneRiverFerry", 110, 45, 0, 0),
        ],
        "reserves": [(200, 170), (30, 60), (200, 130)],
        "features": [("river", 148, 156, [(60, 72), (168, 180)])],
    },
    {
        "id": "iron_ridge", "name": "Iron Ridge", "size": (180, 320),
        "start": (90, 310), "wave_x": 150,
        "description": "Two long walls with gates cut the valley. Windmills, a mine and tunnel mouths climb the ridge in a straight line.",
        "zones": [
            ("ZoneWatchtowerRing", 90, 260, 8, 2),
            ("ZoneWindmills", 90, 180, 0, 0),
            ("ZoneMine", 90, 105, 0, 0),
            ("ZoneTunnelMouths", 90, 35, 0, 0),
        ],
        "reserves": [(25, 200), (150, 200), (160, 40)],
                "features": [("wall", 215, 0, 180, [(20, 32), (120, 132)]), ("wall", 135, 10, 170, [(80, 92)])],
    },
    {
        "id": "ember_pass", "name": "Ember Pass", "size": (160, 280),
        "start": (50, 272), "wave_x": 80,
        "description": "A narrow pass: reedbed at the bottom, a dam in the middle, a bridge and a graveyard chapel at the top.",
        "zones": [
            ("ZoneReedbed", 80, 230, 0, 0),
            ("ZoneDam", 80, 150, 0, 0),
            ("ZoneBridgeCrossing", 45, 80, 8, 2),
            ("ZoneGraveyardChapel", 110, 40, 0, 0),
        ],
        "reserves": [(20, 180), (140, 130), (120, 255)],
        "features": [("dirt", 60, 60, 100, 110), ("lake", 130, 170, 10)],
    },
    {
        "id": "willow_fen", "name": "Willow Fen", "size": (200, 260),
        "start": (150, 240), "wave_x": 60,
        "description": "Vineyards and a farmland maze sink into fen water. Jungle ruins and a snow fort sit on the high ground.",
        "zones": [
            ("ZoneVineyard", 70, 225, 0, 0),
            ("ZoneFarmlandMaze", 140, 160, 8, 2),
            ("ZoneJungleRuins", 60, 110, 0, 0),
            ("ZoneSnowFort", 130, 40, 0, 0),
        ],
        "reserves": [(30, 190), (110, 130), (180, 100)],
        "features": [("lake", 100, 190, 8), ("dirt", 150, 100, 200, 120)],
    },
    {
        "id": "stonecross", "name": "Stonecross", "size": (240, 240),
        "start": (30, 230), "wave_x": 200,
        "description": "A square of roadblocks, a monastery and a market. A single wall with two gates splits the north from the south.",
        "zones": [
            ("ZoneRoadblock", 120, 200, 0, 0),
            ("ZoneMonastery", 60, 130, 8, 2),
            ("ZoneMarketSquare", 170, 100, 0, 0),
            ("ZoneStepTemple", 110, 30, 0, 0),
        ],
        "reserves": [(200, 170), (30, 90), (60, 200)],
        "features": [("wall", 165, 0, 240, [(20, 34), (140, 156)]), ("lake", 200, 200, 10)],
    },
    {
        "id": "red_mesa", "name": "Red Mesa", "size": (160, 320),
        "start": (70, 305), "wave_x": 130,
        "description": "A tall mesa of highway overpass, mine, shipwreck beach and lighthouse. The river has fords on both sides.",
        "zones": [
            ("ZoneHighwayOverpass", 80, 245, 0, 0),
            ("ZoneMine", 50, 175, 0, 0),
            ("ZoneShipwreck", 120, 110, 8, 2),
            ("ZoneLighthouse", 60, 45, 0, 0),
        ],
        "reserves": [(140, 190), (20, 110), (120, 20)],
        "features": [("river", 200, 208, [(20, 34), (120, 136)])],
    },
    {
        "id": "frost_line", "name": "Frost Line", "size": (220, 280),
        "start": (40, 262), "wave_x": 190,
        "description": "Snow cemeteries, a ruined town and an ice lake. A wall with one gate guards the first zone.",
        "zones": [
            ("ZoneCemetery", 130, 240, 0, 0),
            ("ZoneGraveyardChapel", 70, 160, 8, 2),
            ("ZoneRuins", 170, 110, 0, 0),
            ("ZoneIceLake", 80, 40, 0, 0),
        ],
        "reserves": [(30, 120), (200, 60), (150, 180)],
        "features": [("wall", 200, 0, 100, [(40, 54)]), ("lake", 200, 220, 9)],
    },
    {
        "id": "long_bridge", "name": "Long Bridge", "size": (240, 200),
        "start": (30, 185), "wave_x": 225,
        "description": "A wide river with one ford in the middle. Bridge crossing on the south bank, quarry and coastal battery north.",
        "zones": [
            ("ZoneBridgeCrossing", 120, 150, 0, 0),
            ("ZoneDam", 185, 55, 8, 2),
            ("ZoneQuarry", 45, 62, 0, 0),
            ("ZoneCoastalBattery", 110, 35, 0, 0),
        ],
        "reserves": [(30, 110), (200, 120), (150, 75)],
        "features": [("river", 90, 98, [(100, 116)]), ("lake", 200, 130, 8)],
    },
    {
        "id": "dust_bowl", "name": "Dust Bowl", "size": (200, 340),
        "start": (100, 326), "wave_x": 100,
        "description": "A long dry valley of dirt. A wall with two gates crosses it under the first oil field.",
        "zones": [
            ("ZoneOilField", 100, 280, 0, 0),
            ("ZoneTunnelMouths", 50, 215, 0, 0),
            ("ZoneDuneCheckpoint", 150, 150, 8, 2),
            ("ZoneVillage", 60, 70, 0, 0),
        ],
        "reserves": [(30, 130), (170, 230), (150, 20)],
        "features": [("dirt", 0, 120, 200, 170), ("wall", 240, 0, 200, [(20, 36), (150, 170)])],
    },
    {
        "id": "cinder_valley", "name": "Cinder Valley", "size": (180, 240),
        "start": (30, 225), "wave_x": 150,
        "description": "Trench lines, sandbag lanes, a desert outpost and a campsite in a narrow valley. A lake sits on the east side.",
        "zones": [
            ("ZoneTrenchLines", 90, 200, 0, 0),
            ("ZoneSandbagLanes", 50, 130, 8, 2),
            ("ZoneDesertOutpost", 140, 100, 0, 0),
            ("ZoneCampsite", 90, 35, 0, 0),
        ],
        "reserves": [(30, 90), (165, 175), (40, 30)],
        "features": [("lake", 150, 180, 10)],
    },
    {
        "id": "thornwood", "name": "Thornwood", "size": (240, 300),
        "start": (60, 290), "wave_x": 30,
        "description": "A forest and swamp with thorn bushes. A wall with gates separates the forest from the farm.",
        "zones": [
            ("ZoneForest", 120, 245, 0, 0),
            ("ZoneSwamp", 60, 180, 8, 2),
            ("ZoneFarm", 170, 115, 0, 0),
            ("ZoneHedgeLabyrinth", 100, 40, 0, 0),
        ],
        "reserves": [(200, 200), (20, 110), (150, 75)],
        "features": [("wall", 215, 0, 240, [(40, 56), (150, 166)])],
    },
    {
        "id": "signal_hill", "name": "Signal Hill", "size": (220, 320),
        "start": (110, 300), "wave_x": 180,
        "description": "A cemetery at the foot of a hill, a rail yard and windmills, with an observatory at the top.",
        "zones": [
            ("ZoneCemetery", 110, 245, 0, 0),
            ("ZoneRailYard", 50, 180, 8, 2),
            ("ZoneWindmills", 160, 130, 0, 0),
            ("ZoneObservatory", 80, 50, 0, 0),
        ],
        "reserves": [(30, 260), (200, 200), (150, 80)],
        "features": [("lake", 190, 240, 10)],
    },
    {
        "id": "lantern_coast", "name": "Lantern Coast", "size": (240, 280),
        "start": (60, 265), "wave_x": 200,
        "description": "A shipwreck beach and a lake on the way inland, with a monastery and crossroads and trench lines at the top.",
        "zones": [
            ("ZoneShipwreck", 120, 190, 0, 0),
            ("ZoneCrossroadsPlus", 50, 130, 0, 0),
            ("ZoneMonastery", 170, 90, 8, 2),
            ("ZoneTrenchLines", 100, 40, 0, 0),
        ],
        "reserves": [(200, 240), (30, 190), (120, 60)],
        "features": [("dirt", 0, 200, 240, 215), ("lake", 200, 200, 12)],
    },
    {
        "id": "broken_rail", "name": "Broken Rail", "size": (200, 300),
        "start": (100, 280), "wave_x": 180,
        "description": "Old rail lines behind two walls. Gates in each wall force the attack through narrow lanes.",
        "zones": [
            ("ZoneRoadblock", 110, 225, 0, 0),
            ("ZoneMine", 50, 165, 0, 0),
            ("ZoneSandbagLanes", 150, 105, 8, 2),
            ("ZoneRuinedCathedral", 70, 35, 0, 0),
        ],
        "reserves": [(20, 230), (170, 170), (150, 25)],
        "features": [("wall", 195, 0, 200, [(10, 24), (150, 164)]), ("wall", 80, 0, 110, [(50, 64)]), ("lake", 170, 200, 9)],
    },
    {
        "id": "oakhollow", "name": "Oakhollow", "size": (180, 260),
        "start": (30, 240), "wave_x": 120,
        "description": "Oak woods, a market square and a boulder field. The first zone, jungle ruins, gives bonus troops.",
        "zones": [
            ("ZoneJungleRuins", 90, 200, 8, 2),
            ("ZoneMarketSquare", 40, 120, 0, 0),
            ("ZoneBoulderField", 140, 105, 0, 0),
            ("ZoneTunnelMouths", 70, 35, 0, 0),
        ],
        "reserves": [(150, 200), (20, 60), (150, 60)],
        "features": [("wall", 150, 0, 90, [(40, 54)]), ("dirt", 0, 140, 180, 160), ("lake", 150, 175, 9)],
    },
    {
        "id": "ash_plateau", "name": "Ash Plateau", "size": (240, 300),
        "start": (120, 290), "wave_x": 40,
        "description": "A flat plateau of ash cut by a river. Ruins, an oil field, a desert outpost and grain silos. Fords are the only way across.",
        "zones": [
            ("ZoneRuins", 120, 230, 0, 0),
            ("ZoneOilField", 45, 160, 8, 2),
            ("ZoneDesertOutpost", 190, 130, 0, 0),
            ("ZoneGrainSilos", 120, 55, 0, 0),
        ],
        "reserves": [(30, 230), (200, 220), (200, 40)],
        "features": [("river", 180, 188, [(80, 96), (160, 176)])],
    },
    {
        "id": "glass_orchard", "name": "Glass Orchard", "size": (240, 300),
        "start": (30, 290), "wave_x": 210,
        "description": "A bridge is the first crossing, a farm the second, with a swamp and a castle gatehouse beyond.",
        "zones": [
            ("ZoneBridgeCrossing", 120, 250, 0, 0),
            ("ZoneFarm", 60, 175, 8, 2),
            ("ZoneSwamp", 160, 120, 0, 0),
            ("ZoneCastleGatehouse", 70, 50, 0, 0),
        ],
        "reserves": [(150, 220), (30, 130), (200, 40)],
        "features": [("dirt", 0, 200, 240, 215), ("lake", 200, 220, 10)],
    },
    {
        "id": "frostgate", "name": "Frostgate", "size": (200, 300),
        "start": (100, 285), "wave_x": 40,
        "description": "A snow gate in a long wall. Bunkers and a spiral fort guard the gate, windmills and a village hold the top.",
        "zones": [
            ("ZoneBunkerComplex", 100, 230, 0, 0),
            ("ZoneSpiralFort", 40, 160, 0, 0),
            ("ZoneWindmills", 150, 140, 8, 2),
            ("ZoneVillage", 80, 55, 0, 0),
        ],
        "reserves": [(30, 230), (180, 210), (150, 20)],
        "features": [("wall", 180, 0, 200, [(110, 124)]), ("lake", 170, 220, 8)],
    },
    {
        "id": "quarry_heights", "name": "Quarry Heights", "size": (220, 260),
        "start": (30, 245), "wave_x": 200,
        "description": "Quarry pits above a river with two fords. Canyon, farmland maze and rock pass look down on the road.",
        "zones": [
            ("ZoneQuarry", 110, 200, 0, 0),
            ("ZoneCanyon", 50, 130, 0, 0),
            ("ZoneFarmlandMaze", 170, 110, 8, 2),
            ("ZoneRockPass", 110, 40, 0, 0),
        ],
        "reserves": [(30, 170), (190, 190), (60, 60)],
        "features": [("river", 150, 158, [(40, 56), (150, 166)])],
    },
    {
        "id": "stormbreak", "name": "Stormbreak", "size": (240, 240),
        "start": (150, 225), "wave_x": 110,
        "description": "A harbour at the south, a ruined town and a stone bridge in the middle, a bridge crossing on the north bank.",
        "zones": [
            ("ZoneHarbour", 60, 190, 0, 0),
            ("ZoneRuins", 170, 150, 8, 2),
            ("ZoneBridgeCrossing", 60, 100, 0, 0),
            ("ZoneStoneBridge", 170, 40, 0, 0),
        ],
        "reserves": [(40, 232), (120, 140), (200, 100)],
        "features": [("river", 116, 124, [(120, 136)])],
    },
    {
        "id": "canyon_run", "name": "Canyon Run", "size": (160, 300),
        "start": (80, 290), "wave_x": 120,
        "description": "A long canyon run with a wall and two gates. A chokepoint gate sits at the top end.",
        "zones": [
            ("ZoneCanyon", 80, 225, 0, 0),
            ("ZoneTunnelMouths", 40, 150, 0, 0),
            ("ZoneDesertOutpost", 120, 95, 8, 2),
            ("ZoneChokepointGate", 60, 35, 0, 0),
        ],
        "reserves": [(140, 240), (20, 90), (140, 200)],
        "features": [("wall", 180, 0, 160, [(20, 36), (110, 126)])],
    },
    {
        "id": "sunken_road", "name": "Sunken Road", "size": (200, 240),
        "start": (30, 225), "wave_x": 100,
        "description": "A sunken road runs east to west past a stadium, a snow fort, trench lines and a village.",
        "zones": [
            ("ZoneStadium", 150, 200, 0, 0),
            ("ZoneSnowFort", 70, 150, 8, 2),
            ("ZoneTrenchLines", 150, 95, 0, 0),
            ("ZoneVillage", 50, 40, 0, 0),
        ],
        "reserves": [(30, 130), (120, 220), (190, 30)],
        "features": [("dirt", 0, 100, 200, 110), ("lake", 100, 205, 6)],
    },
    {
        "id": "rustwater", "name": "Rustwater", "size": (240, 320),
        "start": (120, 305), "wave_x": 200,
        "description": "A river of rust water behind a factory yard. Fords on both sides of the middle.",
        "zones": [
            ("ZoneFactory", 120, 245, 0, 0),
            ("ZoneSandbagLanes", 50, 180, 8, 2),
            ("ZoneSaltMarsh", 170, 150, 0, 0),
            ("ZoneCompound", 120, 60, 0, 0),
        ],
        "reserves": [(25, 215), (200, 230), (60, 120)],
        "features": [("river", 280, 288, [(40, 56), (170, 186)])],
    },
    {
        "id": "greyline", "name": "Greyline", "size": (180, 300),
        "start": (90, 280), "wave_x": 150,
        "description": "A grey coast with a shipwreck beach, a dam and a cliff edge. A wall with two gates cuts it in half.",
        "zones": [
            ("ZoneShipwreck", 90, 215, 0, 0),
            ("ZoneMarketSquare", 35, 135, 8, 2),
            ("ZoneDam", 140, 100, 0, 0),
            ("ZoneCliffEdge", 60, 35, 0, 0),
        ],
        "reserves": [(150, 240), (20, 190), (150, 45)],
        "features": [("wall", 160, 0, 180, [(60, 76), (120, 136)]), ("dirt", 0, 150, 180, 160), ("lake", 150, 190, 12)],
    },
    {
        "id": "hollow_bridge", "name": "Hollow Bridge", "size": (220, 280),
        "start": (110, 262), "wave_x": 180,
        "description": "A bridge over a river in a hollow, with a roadblock, field hospital and sandbag lanes on the far bank.",
        "zones": [
            ("ZoneBridgeCrossing", 110, 200, 8, 2),
            ("ZoneRoadblock", 40, 130, 0, 0),
            ("ZoneFieldHospital", 170, 120, 0, 0),
            ("ZoneSandbagLanes", 110, 50, 0, 0),
        ],
        "reserves": [(30, 220), (200, 200), (120, 20)],
        "features": [("river", 160, 168, [(80, 96), (150, 166)])],
    },
    {
        "id": "cliffside", "name": "Cliffside", "size": (180, 260),
        "start": (40, 255), "wave_x": 150,
        "description": "A lighthouse on a cliff, an oil field below it and a rail yard by the wall. A school yard at the bottom.",
        "zones": [
            ("ZoneLighthouse", 120, 200, 0, 0),
            ("ZoneOilField", 50, 150, 0, 0),
            ("ZoneRailYard", 130, 100, 8, 2),
            ("ZoneSchoolYard", 60, 40, 0, 0),
        ],
        "reserves": [(30, 200), (160, 200), (20, 60)],
        "features": [("wall", 130, 90, 180, [(110, 124)]), ("lake", 150, 230, 9)],
    },
    {
        "id": "pale_crossing", "name": "Pale Crossing", "size": (200, 340),
        "start": (100, 320), "wave_x": 150,
        "description": "A pale river with fords near both banks. A village, chapel, airfield and substation guard the north.",
        "zones": [
            ("ZoneVillage", 100, 260, 0, 0),
            ("ZoneGraveyardChapel", 60, 190, 8, 2),
            ("ZoneAirfield", 150, 130, 0, 0),
            ("ZoneSubstation", 70, 50, 0, 0),
        ],
        "reserves": [(30, 280), (180, 240), (190, 80)],
        "features": [("river", 225, 232, [(30, 46), (120, 136)])],
    },
    {
        "id": "bramble_ford", "name": "Bramble Ford", "size": (160, 252),
                "start": (100, 240), "wave_x": 20,
        "description": "Four zones in a two-by-two block. A forest and a desert outpost face a ford with brambles; bunkers and a swamp chapel lie north of the river.",
        "zones": [
            ("ZoneForest", 45, 190, 0, 0),
            ("ZoneDesertOutpost", 115, 190, 0, 0),
            ("ZoneBunkerComplex", 45, 120, 8, 2),
            ("ZoneSwampChapel", 115, 120, 0, 0),
        ],
                "reserves": [(140, 140), (10, 230), (150, 100)],
                "features": [("river", 150, 157, [(60, 76)])],
    },
    {
        "id": "dry_wells", "name": "Dry Wells", "size": (240, 240),
        "start": (200, 215), "wave_x": 200,
        "description": "Orchard, trench lines, a graveyard chapel and container yard in a diamond. Dirt roads run between them.",
        "zones": [
            ("ZoneOrchard", 120, 190, 0, 0),
            ("ZoneTrenchLines", 50, 130, 0, 0),
            ("ZoneGraveyardChapel", 190, 130, 8, 2),
            ("ZoneContainerYard", 120, 60, 0, 0),
        ],
                "reserves": [(25, 185), (222, 75), (40, 230)],
        "features": [("dirt", 0, 100, 240, 120), ("lake", 30, 200, 10)],
    },
]


ZONES_MANIFEST = os.path.join(REPO, "tools", "zones_manifest.json")


def zone_name_from_theme(zone_file):
    """The name a zone shows in the game: its theme from the zones manifest, without a bracketed note.
    For example 'Sandbag lanes (camp)' becomes 'Sandbag lanes'."""
    with open(ZONES_MANIFEST, encoding="utf8") as handle:
        for zone in json.load(handle)["zones"]:
            if zone["file"] == zone_file + ".tscn":
                return re.sub(r"\s*\(.*\)$", "", zone["theme"])
    raise ValueError("zone scene not in the manifest: %s" % zone_file)


# Each zone is (scene, name, centre x, centre y, bonus troops, bonus medics) once normalised: the name comes from the
# theme, so a map can never show a name that does not match its zone scene. The definitions above omit the name.
for map_def in MAPS:
    normalised = []
    for zone in map_def["zones"]:
        normalised.append((zone[0], zone_name_from_theme(zone[0]), zone[1], zone[2], zone[3], zone[4]))
    map_def["zones"] = normalised
    names = [zone[1] for zone in normalised]
    if len(set(names)) != len(names):
        raise ValueError("%s: two zones have the same name" % map_def["id"])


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


def tile_order(cell):
    """Sort key: row by row, left to right."""
    return (cell[1], cell[0])


def encode_tiles(tiles):
    """Packs tiles in Godot 4 TileMapLayer format: a 2 byte header, then 12 bytes per cell."""
    data = bytearray(b"\x00\x00")
    for (tx, ty) in sorted(tiles, key=tile_order):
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
    return "\n".join(header) + "\n".join(texts) + "\n" + "\n".join(footer) + "\n"


def catalog_entry(map_def):
    width, height = map_def["size"]
    return {
        "id": map_def["id"],
        "name": map_def["name"],
        "scene": "res://scenes/maps/%s.tscn" % map_def["id"],
        "description": map_def["description"],
        "zones": len(map_def["zones"]),
        "size_m": [width, height],
    }


# The two maps made before this generator. They stay first in the menu and are not regenerated.
EXISTING_CATALOG = [
    {"id": "attack", "name": "Attack", "scene": "res://scenes/Main.tscn",
     "description": "The original greybox attack: fords, a sandbag camp, a fort, a moat and a keep.",
     "zones": 4, "size_m": [150, 350]},
    {"id": "crossroads", "name": "Crossroads", "scene": "res://scenes/Crossroads.tscn",
     "description": "Farms and quarries at a river crossroads. 99 enemies.",
     "zones": 4, "size_m": [200, 200]},
]


def main():
    scene_ext_lines = read_crossroads_ext_lines()
    maps_dir = os.path.join(REPO, "scenes", "maps")
    missions_dir = os.path.join(REPO, "data", "missions")
    os.makedirs(maps_dir, exist_ok=True)
    catalog = list(EXISTING_CATALOG)
    for map_def in MAPS:
        if map_def["size"][0] % TILE_M or map_def["size"][1] % TILE_M:
            raise ValueError("%s: size must be a multiple of %d m (the tile grid)" % (map_def["id"], TILE_M))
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
