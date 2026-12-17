# Shared constants for the zone tools (zone_gen.py and check_zones.py): pixels per metre, spawn strip, bounds and greybox colours.
import os

PX = 16  # pixels per metre
STRIP_X0 = -12.0  # spawn strip (enemy squads spawn here), metres from zone centre
STRIP_X1 = 12.0
STRIP_Y0 = 10.0
STRIP_Y1 = 15.0
BOUND_X = 40.0  # obstacles must stay within x -40..40 and y -35..35 m
BOUND_Y = 35.0
REPO_ROOT = os.path.normpath(os.path.join(os.path.dirname(os.path.abspath(__file__)), ".."))
SPRITE_FOLDER = os.path.join(REPO_ROOT, "assets", "sprites")

WATER = (0.25, 0.45, 0.75)
SAND = (0.6, 0.52, 0.36)
WALL = (0.5, 0.48, 0.44)
HOUSE = (0.35, 0.33, 0.3)
CRATE = (0.45, 0.34, 0.2)
HEDGE = (0.2, 0.4, 0.2)
RUBBLE = (0.42, 0.4, 0.37)
ROOF = (0.5, 0.28, 0.22)

# Colour name for each greybox colour, used for manifest tags.
TAG_COLOURS = {
    "water": WATER,
    "sandbags": SAND,
    "crates": CRATE,
    "walls": WALL,
    "buildings": HOUSE,
    "roofs": ROOF,
    "hedges": HEDGE,
    "rubble": RUBBLE,
}
