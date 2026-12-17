# Generates the new zone-area scenes in scenes/zones (obstacles only, metres, origin = zone centre, +y = south) and the zones manifest.
# Usage: python tools/zone_gen.py write scenes/zones   (writes only the NEW zones listed in NEW_ZONES; never the existing ones)
#        python tools/zone_gen.py manifest scenes/zones tools/zones_manifest.json
# Then check with: python tools/check_zones.py scenes/zones
import json
import math
import os
import random
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import check_zones  # noqa: E402  (parser shared with the checker)

PX = 16  # pixels per metre
SB = ["blocks_bullets"]
BLD = ["blocks_vision", "blocks_bullets"]
VIS = ["blocks_vision"]
SAND = (0.6, 0.52, 0.36)
WALL = (0.5, 0.48, 0.44)
HOUSE = (0.35, 0.33, 0.3)
CRATE = (0.45, 0.34, 0.2)
HEDGE = (0.2, 0.4, 0.2)
RUBBLE = (0.42, 0.4, 0.37)
ROOF = (0.5, 0.28, 0.22)
WATER = (0.25, 0.45, 0.75)
STRIP_X0, STRIP_X1, STRIP_Y0, STRIP_Y1 = -12.0, 12.0, 10.0, 15.0


class Z:
    # One zone scene being built. Every method works in metres.
    def __init__(self, name):
        self.name = name
        self.lines = []
        self.counts = {}
        self.textures = []

    def _unique(self, base):
        self.counts[base] = self.counts.get(base, 0) + 1
        if self.counts[base] == 1:
            return base
        return "%s%d" % (base, self.counts[base])

    def _groups(self, groups):
        if not groups:
            return ""
        return " groups=[%s]" % ", ".join('"%s"' % g for g in groups)

    def rect(self, base, groups, x0, y0, x1, y1, colour):
        self.lines.append('[node name="%s" type="ColorRect" parent="."%s]\noffset_left = %g\noffset_top = %g\n'
                          'offset_right = %g\noffset_bottom = %g\nmouse_filter = 2\ncolor = Color(%g, %g, %g, 1)\n'
                          % (self._unique(base), self._groups(groups), x0 * PX, y0 * PX, x1 * PX, y1 * PX,
                             colour[0], colour[1], colour[2]))

    def spr(self, base, groups, texture, x, y):
        if texture not in self.textures:
            self.textures.append(texture)
        index = self.textures.index(texture) + 1
        self.lines.append('[node name="%s" type="Sprite2D" parent="."%s]\nposition = Vector2(%g, %g)\n'
                          'texture = ExtResource("%d")\n' % (self._unique(base), self._groups(groups), x * PX, y * PX, index))

    def text(self):
        out = "[gd_scene format=3]\n\n"
        for i, texture in enumerate(self.textures):
            out += '[ext_resource type="Texture2D" path="res://assets/sprites/%s.png" id="%d"]\n' % (texture, i + 1)
        out += '\n[node name="%s" type="Node2D"]\n\n' % self.name
        return out + "\n".join(self.lines)

    # Pieces
    def bag(self, x, y, w, h=2):
        self.rect("Sandbags", SB, x, y, x + w, y + h, SAND)

    def wall(self, x0, y0, x1, y1):
        self.rect("Wall", BLD, x0, y0, x1, y1, WALL)

    def bld(self, x0, y0, x1, y1):
        self.rect("Building", BLD, x0, y0, x1, y1, HOUSE)

    def crate(self, x, y, w=2, h=2):
        self.rect("Crates", SB, x, y, x + w, y + h, CRATE)

    def rubble(self, x, y, w, h):
        self.rect("Rubble", SB, x, y, x + w, y + h, RUBBLE)

    def hedge(self, x, y, w, h=1.5):
        self.rect("Hedge", VIS, x, y, x + w, y + h, HEDGE)

    def water(self, x0, y0, x1, y1):
        self.rect("Water", None, x0, y0, x1, y1, WATER)

    def stone(self, x, y):
        self.spr("StoneWall", BLD, "stone_wall", x, y)

    def boulder(self, x, y, i=1):
        self.spr("Boulder", SB, "boulder_%d" % i, x, y)

    def tree(self, x, y, i=1):
        self.spr("Tree", VIS, "tree_%d" % i, x, y)

    def bush(self, x, y):
        self.spr("Bush", VIS, "bush", x, y)

    def nest(self, x, y, w=6):
        # U-shaped sandbag nest, open to the south (+y).
        self.bag(x, y, w)
        self.bag(x, y + 2, 2, 2)
        self.bag(x + w - 2, y + 2, 2, 2)


def cut(lo, hi, gaps):
    # The parts of [lo, hi] left after removing each (a, b) gap.
    pieces = []
    start = lo
    for a, b in sorted(gaps):
        if a > start:
            pieces.append((start, min(a, hi)))
        start = max(start, b)
    if start < hi:
        pieces.append((start, hi))
    return pieces


def piece(z, mat, x0, y0, x1, y1):
    # One 2 m thick piece of a line. mat picks the greybox type.
    if mat == "bag":
        z.bag(x0, y0, x1 - x0, y1 - y0)
    elif mat == "hedge":
        z.rect("Hedge", VIS, x0, y0, x1, y1, HEDGE)
    elif mat == "bld":
        z.bld(x0, y0, x1, y1)
    else:
        z.wall(x0, y0, x1, y1)


def ring(z, x0, y0, x1, y1, gaps, mat="wall"):
    # Rectangle of 2 m pieces. gaps maps 'N','S' (x ranges) and 'W','E' (y ranges) to open spans.
    for a, b in cut(x0, x1, gaps.get("N", [])):
        piece(z, mat, a, y0, b, y0 + 2)
    for a, b in cut(x0, x1, gaps.get("S", [])):
        piece(z, mat, a, y1 - 2, b, y1)
    for a, b in cut(y0, y1, gaps.get("W", [])):
        piece(z, mat, x0, a, x0 + 2, b)
    for a, b in cut(y0, y1, gaps.get("E", [])):
        piece(z, mat, x1 - 2, a, x1, b)


def row_x(z, mat, x0, x1, y, gaps=()):
    # Horizontal line at height y (2 m thick) from x0 to x1, with gaps.
    for a, b in cut(x0, x1, gaps):
        piece(z, mat, a, y, b, y + 2)


def row_y(z, mat, x, y0, y1, gaps=()):
    # Vertical line at x (2 m thick) from y0 to y1, with gaps.
    for a, b in cut(y0, y1, gaps):
        piece(z, mat, x, a, x + 2, b)


def water_band(z, x0, x1, y0, y1, gaps=()):
    for a, b in cut(x0, x1, gaps):
        z.water(a, y0, b, y1)


def in_strip(x, y, margin):
    return x + margin > STRIP_X0 and x - margin < STRIP_X1 and y + margin > STRIP_Y0 and y - margin < STRIP_Y1


def scatter(z, region, count, kinds, keep_out=13.0):
    # Deterministic random scatter (seeded by zone name). Keeps the spawn strip and the centre clear.
    rng = random.Random(z.name)
    x0, y0, x1, y1 = region
    placed = 0
    tries = 0
    while placed < count and tries < count * 20:
        tries += 1
        x = round(rng.uniform(x0, x1), 1)
        y = round(rng.uniform(y0, y1), 1)
        if math.hypot(x, y) < keep_out or in_strip(x, y, 3.5):
            continue
        kind = rng.choice(kinds)
        if kind == "boulder":
            z.boulder(x, y, rng.randint(1, 4))
        elif kind == "tree":
            z.tree(x, y, rng.randint(1, 2))
        else:
            z.bush(x, y)
        placed += 1


def bld_grid(z, x0, y0, cols, rows, w, h, gx, gy):
    for r in range(rows):
        for c in range(cols):
            x = x0 + c * (w + gx)
            y = y0 + r * (h + gy)
            z.bld(x, y, x + w, y + h)


# ---------- batch 1 ----------
def desert_outpost():
    z = Z("ZoneDesertOutpost")
    ring(z, -20, -22, 20, 18, {"N": [(-4, 4)], "W": [(-8, -4)], "E": [(4, 8)], "S": [(-2, 2)]}, "bag")
    z.nest(-12, -12, 6)
    z.nest(10, -10, 6)
    scatter(z, (-32, -32, 32, 4), 10, ["boulder", "bush"])
    return z


def swamp():
    z = Z("ZoneSwamp")
    for x0, y0, x1, y1 in [(-28, -28, -16, -22), (12, -26, 28, -20), (-26, -8, -16, -2), (18, -4, 26, 2), (-22, 10, -14, 14)]:
        z.water(x0, y0, x1, y1)
    scatter(z, (-30, -30, 30, 8), 24, ["tree", "bush", "bush"])
    return z


def harbour():
    z = Z("ZoneHarbour")
    z.water(-40, -30, -30, 30)
    row_y(z, "bag", -29, -30, 30, gaps=[(-4, 4)])
    for x, y in [(-24, -20), (-20, -12), (-24, -4), (-16, 4)]:
        z.crate(x, y, 4, 2)
    bld_grid(z, 10, -26, 2, 3, 8, 6, 3, 3)
    return z


def rail_yard():
    z = Z("ZoneRailYard")
    row_x(z, "bag", -30, 30, -8, [(-3, 3), (12, 16)])
    row_x(z, "bag", -30, 30, -3, [(-14, -10), (6, 9)])
    for x, y in [(-22, -18), (-10, -18), (14, -18), (-20, -22), (8, -24)]:
        z.crate(x, y, 6, 2)
    z.bld(18, -30, 24, -26)
    return z


def mine():
    z = Z("ZoneMine")
    for x, y, w, h in [(-24, -16, 6, 4), (16, -18, 6, 4), (-20, 6, 5, 3), (15, 4, 5, 3)]:
        z.rubble(x, y, w, h)
    z.bld(-4, -32, 4, -28)
    scatter(z, (-30, -30, 30, -14), 14, ["boulder"])
    scatter(z, (-30, -14, 30, 6), 8, ["boulder"])
    return z


def cemetery():
    z = Z("ZoneCemetery")
    for y in (-28, -22, -16, -10, -4):
        for x in (-24, -16, 8, 16):
            z.crate(x, y, 2, 1.5)
    z.bld(-5, -34, 5, -28)
    ring(z, -30, -32, 30, 18, {"N": [(-4, 4)], "S": [(-4, 4)]}, "hedge")
    return z


def monastery():
    z = Z("ZoneMonastery")
    ring(z, -18, -20, 18, 18, {"N": [(-3, 3)], "S": [(-3, 3)], "E": [(-14, -10)], "W": [(-14, -10)]})
    z.bld(-5, -14, 5, -6)
    z.crate(-10, 4, 3, 2)
    z.crate(7, 4, 3, 2)
    return z


def farmland_maze():
    z = Z("ZoneFarmlandMaze")
    for i, y in enumerate((-26, -20, -14, -8)):
        gap = (-22, -18) if i % 2 == 0 else (18, 22)
        row_x(z, "hedge", -28, 28, y, [gap])
    return z


def snow_fort():
    z = Z("ZoneSnowFort")
    ring(z, -16, -16, 16, 18, {"N": [(-3, 3)], "S": [(-3, 3)]})
    for x, y in [(-20, -20), (16, -20), (-20, 14), (16, 14)]:
        z.bld(x, y, x + 4, y + 4)
    scatter(z, (-30, -30, 30, 30), 10, ["boulder"])
    return z


def bridge_crossing():
    z = Z("ZoneBridgeCrossing")
    water_band(z, -40, 40, -6, -2, [(-3, 3), (14, 18)])
    z.nest(-16, -12, 6)
    z.crate(6, -10, 3, 2)
    z.crate(-8, -16, 3, 2)
    return z


def trench_lines():
    z = Z("ZoneTrenchLines")
    for y, gap in [(-22, (-18, -14)), (-16, (14, 18)), (-10, (-18, -14)), (-4, (14, 18))]:
        row_x(z, "bag", -30, 30, y, [gap])
    return z


def oil_field():
    z = Z("ZoneOilField")
    for col in range(5):
        for row in range(2):
            z.bld(-30 + col * 12, -28 + row * 10, -26 + col * 12, -24 + row * 10)
    row_x(z, "bag", -30, 30, -6, [(-4, 0), (10, 14)])
    z.rubble(-2, -24, 6, 3)
    return z


def airfield():
    z = Z("ZoneAirfield")
    z.bld(-30, -30, -18, -24)
    z.bld(18, -30, 30, -24)
    z.bld(-30, 20, -18, 26)
    row_x(z, "bag", -24, 24, -20, [(-2, 2)])
    row_x(z, "bag", -24, 24, 18, [(-2, 2)])
    scatter(z, (-30, -14, 30, 14), 8, ["boulder"])
    return z


def market_square():
    z = Z("ZoneMarketSquare")
    for x, y in [(-24, -22), (-18, -22), (12, -22), (18, -22), (-24, -14), (-18, -14), (14, -14), (20, -14), (-24, -6), (20, -6)]:
        z.crate(x, y, 3, 2)
    z.bld(-30, -32, -18, -28)
    z.bld(14, -32, 26, -28)
    z.bld(-34, 4, -28, 10)
    z.bld(26, 6, 32, 12)
    z.bld(-3, -8, 3, -4)  # fountain, north of the centre so the centre stays open
    return z


def jungle_ruins():
    z = Z("ZoneJungleRuins")
    for x0, y0, x1, y1 in [(-26, -18, -20, -16), (-20, -18, -18, -8), (18, -14, 26, -12), (22, -12, 24, -4), (-26, 14, -18, 16)]:
        z.wall(x0, y0, x1, y1)
    scatter(z, (-30, -30, 30, 24), 30, ["tree", "tree", "bush", "boulder"])
    return z


def lighthouse():
    z = Z("ZoneLighthouse")
    z.water(18, -35, 40, -4)
    z.bld(-14, -24, -10, -20)
    ring(z, -18, -28, -6, -16, {"S": [(-14, -10)]}, "bag")
    z.crate(-4, -10, 3, 2)
    row_x(z, "bag", -6, 18, -8, [(4, 8)])
    return z


def dam():
    z = Z("ZoneDam")
    water_band(z, -34, 34, -34, -26, [(-4, 4)])
    row_x(z, "wall", -34, 34, -24, [(-4, 4)])
    scatter(z, (-30, -18, 30, 8), 10, ["boulder"])
    return z


def windmills():
    z = Z("ZoneWindmills")
    for x, y in [(-16, -12), (10, -18), (-6, -26)]:
        z.bld(x, y, x + 4, y + 4)
    z.crate(-2, -8, 3, 2)
    scatter(z, (-30, -30, 30, 0), 8, ["boulder", "bush"])
    return z


def graveyard_chapel():
    z = Z("ZoneGraveyardChapel")
    z.bld(-4, -30, 4, -22)
    for x in (-20, -12, 12, 20):
        for y in (-16, -8):
            z.crate(x, y, 2, 1.5)
    ring(z, -28, -26, 28, 22, {"N": [(-4, 4)], "S": [(-4, 4)]}, "hedge")
    z.tree(-24, -20, 1)
    z.tree(22, -22, 2)
    return z


def bunker_complex():
    z = Z("ZoneBunkerComplex")
    for x, y in [(-24, -20), (18, -20), (-24, -6), (18, -6)]:
        z.bld(x, y, x + 5, y + 3)
        z.bag(x, y + 3, 5)
    z.nest(-6, -24, 6)
    row_x(z, "bag", -14, 14, -28, [(-2, 2)])
    return z


def shipwreck_beach():
    z = Z("ZoneShipwreck")
    water_band(z, -40, 40, -34, -18, [(-4, 4)])
    z.bld(-12, -14, 10, -10)
    z.rubble(-8, -6, 4, 2)
    z.rubble(4, -4, 4, 2)
    scatter(z, (-30, -16, 30, 8), 10, ["boulder", "bush"])
    return z


def canyon():
    z = Z("ZoneCanyon")
    row_y(z, "wall", -13, -34, 6, [(-22, -18)])
    row_y(z, "wall", 11, -34, 6, [(-22, -18)])
    scatter(z, (-30, -34, -15, 8), 10, ["boulder"])
    scatter(z, (15, -34, 30, 8), 10, ["boulder"])
    return z


def orchard():
    z = Z("ZoneOrchard")
    for row, y in enumerate((-30, -20, -10)):
        for col, x in enumerate((-30, -20, -10, 10, 20, 30)):
            z.tree(x, y, (row + col) % 2 + 1)
    return z


def factory():
    z = Z("ZoneFactory")
    z.bld(-26, -30, -6, -18)
    z.bld(8, -30, 28, -22)
    z.bld(20, -16, 24, -12)
    z.wall(-6, -24, -4, -18)
    for x, y in [(-14, -10), (4, -10), (-22, -2), (16, -4)]:
        z.crate(x, y, 3, 2)
    return z


def tunnel_mouths():
    z = Z("ZoneTunnelMouths")
    for x, y, i in [(-22, -22, 3), (-18, -24, 2), (-24, -16, 4), (18, -22, 3), (22, -24, 2), (16, -16, 4)]:
        z.boulder(x, y, i)
    z.wall(-30, -30, -26, -20)
    z.wall(26, -30, 30, -20)
    row_x(z, "bag", -30, 30, -4, [(-2, 2), (14, 18)])
    z.crate(-6, -8, 3, 2)
    z.crate(4, -8, 3, 2)
    return z


# ---------- batch 2 ----------
def observatory():
    z = Z("ZoneObservatory")
    ring(z, -18, -18, 18, 18, {"N": [(-3, 3)], "S": [(-3, 3)], "E": [(-10, -6)]})
    z.bld(-8, -12, -2, -6)  # dome, north-west of the centre
    z.crate(6, 4, 3, 2)
    z.crate(-10, 6, 3, 2)
    return z


def castle_gatehouse():
    z = Z("ZoneCastleGatehouse")
    ring(z, -24, -16, 24, 20, {"N": [(-4, 4)], "S": [(-4, 4)], "W": [(-6, -2)], "E": [(2, 6)]})
    z.bld(-10, 16, -4, 20)  # gate towers either side of the south gate
    z.bld(4, 16, 10, 20)
    z.crate(-12, -4, 3, 2)
    z.crate(9, -6, 3, 2)
    return z


def vineyard():
    z = Z("ZoneVineyard")
    for i, y in enumerate((-30, -25, -20, -15, -10)):
        gap = (-18, -14) if i % 2 == 0 else (14, 18)
        row_x(z, "hedge", -30, 30, y, [gap])
    z.bld(20, -4, 28, 2)  # farm shed
    return z


def stadium():
    z = Z("ZoneStadium")
    ring(z, -28, -24, 28, 22, {"N": [(-6, 6)], "S": [(-6, 6)], "W": [(-8, -4)], "E": [(4, 8)]}, "bag")
    z.crate(-18, -14, 3, 2)
    z.crate(14, -14, 3, 2)
    return z


def watchtower_ring():
    z = Z("ZoneWatchtowerRing")
    ring(z, -22, -22, 22, 8, {"N": [(-3, 3)], "S": [(-3, 3)], "W": [(-10, -6)], "E": [(6, 10)]}, "bag")
    for x, y in [(-26, -26), (22, -26), (-26, 4), (22, 4)]:
        z.bld(x, y, x + 4, y + 4)
    return z


def saline_flats():
    z = Z("ZoneSalineFlats")
    for x0, y0, x1, y1 in [(-30, -24, -22, -18), (16, -28, 26, -22), (-26, 4, -18, 8), (20, -6, 30, -2)]:
        z.water(x0, y0, x1, y1)
    scatter(z, (-30, -30, 30, 0), 6, ["boulder"])
    return z


def ice_lake():
    z = Z("ZoneIceLake")
    water_band(z, -40, 40, -20, -12, [(-6, 6)])
    scatter(z, (-30, -30, 30, -22), 8, ["boulder"])
    return z


def crossroads_plus():
    z = Z("ZoneCrossroadsPlus")
    row_x(z, "wall", -28, -6, -14, [(-18, -14)])
    row_x(z, "wall", 6, 28, -14, [(14, 18)])
    row_x(z, "wall", -28, -6, 4, [(-18, -14)])
    row_x(z, "wall", 6, 28, 4, [(14, 18)])
    row_y(z, "wall", -14, -28, -18)
    row_y(z, "wall", 14, -28, -18)
    return z


def hedge_labyrinth():
    z = Z("ZoneHedgeLabyrinth")
    for i, y in enumerate((-28, -22, -16, -10)):
        gap = (-24, -20) if i % 2 == 0 else (20, 24)
        row_x(z, "hedge", -30, 30, y, [gap])
    row_y(z, "hedge", -12, -20, -12, [(-16, -14)])
    row_y(z, "hedge", 10, -28, -20, [(-24, -22)])
    return z


def river_ferry():
    z = Z("ZoneRiverFerry")
    z.water(2, -34, 8, 6)  # river ends short of the centre and the strip
    z.bag(-10, -4, 6, 2)   # ferry dock on the west bank
    z.crate(-8, -10, 3, 2)
    return z


def ruined_cathedral():
    z = Z("ZoneRuinedCathedral")
    for x in (-18, -10, 10, 18):
        for y in (-18, -8):
            z.bld(x, y, x + 2, y + 2)  # pillars
    row_x(z, "wall", -30, -20, -24, [])
    row_x(z, "wall", 20, 30, -24, [])
    row_y(z, "wall", -24, -30, -14, [(-24, -18)])
    z.rubble(-6, -24, 5, 3)
    return z


def stone_bridge():
    z = Z("ZoneStoneBridge")
    water_band(z, -40, 40, -8, -2, [(-4, 4)])
    z.stone(-12, -14)
    z.stone(8, -14)
    z.crate(-8, 4, 3, 2)
    return z


def salt_marsh():
    z = Z("ZoneSaltMarsh")
    rng = random.Random(z.name)
    for i in range(12):
        x = rng.uniform(-30, 26)
        y = rng.uniform(-30, 4)
        if math.hypot(x, y) < 13:
            continue
        z.water(round(x, 1), round(y, 1), round(x + rng.uniform(3, 6), 1), round(y + rng.uniform(2, 4), 1))
    scatter(z, (-30, -30, 30, 4), 14, ["bush", "bush", "tree"])
    return z


def campsite():
    z = Z("ZoneCampsite")
    for x, y in [(-22, -22), (12, -24), (-20, -6), (14, -6)]:
        ring(z, x, y, x + 8, y + 6, {"S": [(x + 3, x + 5)]}, "bag")
    z.crate(-6, -22, 2, 2)
    z.crate(4, -20, 2, 2)
    return z


def spiral_fort():
    z = Z("ZoneSpiralFort")
    ring(z, -26, -26, 26, 20, {"N": [(-3, 3)], "W": [(-18, -14)]})
    ring(z, -12, -12, 12, 8, {"N": [(-3, 3)], "S": [(-3, 3)]})
    return z


def boulder_field():
    z = Z("ZoneBoulderField")
    scatter(z, (-34, -34, 34, 30), 45, ["boulder", "boulder", "bush"], keep_out=12)
    return z


def container_yard():
    z = Z("ZoneContainerYard")
    for y in (-28, -22, -16):
        for x in (-30, -22, -14, 14, 22):
            z.crate(x, y, 6, 2)
    z.crate(-2, -22, 3, 2)
    return z


def cliff_edge():
    z = Z("ZoneCliffEdge")
    row_x(z, "wall", -40, 40, -22, [(-3, 3)])
    scatter(z, (-32, -30, 32, -24), 10, ["boulder"])
    return z


def highway_overpass():
    z = Z("ZoneHighwayOverpass")
    z.bld(-14, -14, 14, -10)  # deck, road passes under it
    z.bld(-12, -9, -10, -7)   # pillars
    z.bld(10, -9, 12, -7)
    row_x(z, "bag", -30, 30, -22, [(-4, 4)])
    return z


def school_yard():
    z = Z("ZoneSchoolYard")
    z.bld(-26, -30, -6, -24)
    z.bld(-26, -24, -20, -10)
    z.bld(12, -24, 26, -18)
    z.crate(-4, -16, 4, 2)
    z.crate(6, -18, 4, 2)
    row_x(z, "hedge", -30, 30, -4, [(-18, -14), (14, 18)])
    return z


def field_hospital():
    z = Z("ZoneFieldHospital")
    for x in (-28, -18, 8, 18):
        for y in (-22, -14):
            z.bld(x, y, x + 8, y + 4)
    row_x(z, "bag", -30, 30, -6, [(-6, 6)])
    return z


def substation():
    z = Z("ZoneSubstation")
    ring(z, -26, -30, 26, -4, {"S": [(-4, 4)], "W": [(-22, -18)]})
    for x in (-18, -8, 4, 14):
        z.bld(x, -24, x + 3, -20)
    z.crate(-16, -12, 4, 2)
    z.crate(6, -12, 4, 2)
    return z


def step_temple():
    z = Z("ZoneStepTemple")
    ring(z, -24, -24, 24, 20, {"N": [(-4, 4)], "S": [(-4, 4)], "W": [(-16, -12)], "E": [(12, 16)]}, "bag")
    ring(z, -14, -14, 14, 8, {"N": [(-3, 3)], "S": [(-3, 3)]}, "bag")
    z.bld(-10, -10, -6, -6)
    return z


def grain_silos():
    z = Z("ZoneGrainSilos")
    bld_grid(z, -26, -26, 4, 2, 4, 4, 4, 4)
    row_x(z, "hedge", -30, 30, -6, [(-4, 4)])
    z.crate(12, 8, 3, 2)
    return z


def coastal_battery():
    z = Z("ZoneCoastalBattery")
    water_band(z, -40, 40, -34, -30, [(-6, 6)])
    for x in (-18, 10):
        z.bld(x, -26, x + 8, -22)
    row_x(z, "bag", -22, -14, -16, [])
    row_x(z, "bag", 8, 20, -16, [])
    return z


def reedbed():
    z = Z("ZoneReedbed")
    z.water(-36, -6, -26, -2)
    z.water(24, -10, 36, -6)
    scatter(z, (-32, -30, 32, 8), 40, ["bush", "bush", "bush", "tree"])
    return z


def swamp_chapel():
    z = Z("ZoneSwampChapel")
    z.water(-30, -22, -6, -16)  # channel with a gap in the middle
    z.water(6, -22, 30, -16)
    z.bld(-4, -32, 4, -26)
    scatter(z, (-30, -30, 30, 4), 18, ["tree", "bush"])
    return z


def rock_pass():
    z = Z("ZoneRockPass")
    for x, y, i in [(-20, -20, 1), (-16, -14, 2), (-22, -8, 3), (-18, -2, 4), (16, -22, 2), (20, -14, 3), (14, -6, 1), (18, 2, 4)]:
        z.boulder(x, y, i)
    z.rubble(-12, -22, 4, 3)
    z.wall(-6, -10, -4, -6)
    return z


def chokepoint_gate():
    z = Z("ZoneChokepointGate")
    row_x(z, "wall", -30, 30, -6, [(-3, 3)])
    row_x(z, "wall", -30, 30, -18, [(10, 14)])
    z.crate(-8, -12, 3, 2)
    z.crate(4, -12, 3, 2)
    return z


def dune_checkpoint():
    z = Z("ZoneDuneCheckpoint")
    for x, y in [(-24, -16), (20, -18), (-24, -2), (22, -4)]:
        z.boulder(x, y, 4)
    row_x(z, "bag", -8, 8, -20, [(-2, 2)])
    z.bld(-10, -12, -6, -8)
    z.bld(6, -12, 10, -8)
    scatter(z, (-30, -30, 30, -4), 10, ["boulder", "bush"])
    return z


# (file name, theme, builder). Only these names are written by "write".
NEW_ZONES = [
    ("ZoneDesertOutpost", "Desert outpost", desert_outpost),
    ("ZoneSwamp", "Swamp", swamp),
    ("ZoneHarbour", "Harbour", harbour),
    ("ZoneRailYard", "Rail yard", rail_yard),
    ("ZoneMine", "Mine", mine),
    ("ZoneCemetery", "Cemetery", cemetery),
    ("ZoneMonastery", "Monastery", monastery),
    ("ZoneFarmlandMaze", "Farmland maze", farmland_maze),
    ("ZoneSnowFort", "Snow fort", snow_fort),
    ("ZoneBridgeCrossing", "Bridge crossing", bridge_crossing),
    ("ZoneTrenchLines", "Trench lines", trench_lines),
    ("ZoneOilField", "Oil field", oil_field),
    ("ZoneAirfield", "Airfield", airfield),
    ("ZoneMarketSquare", "Market square", market_square),
    ("ZoneJungleRuins", "Jungle ruins", jungle_ruins),
    ("ZoneLighthouse", "Lighthouse", lighthouse),
    ("ZoneDam", "Dam", dam),
    ("ZoneWindmills", "Windmills", windmills),
    ("ZoneGraveyardChapel", "Graveyard chapel", graveyard_chapel),
    ("ZoneBunkerComplex", "Bunker complex", bunker_complex),
    ("ZoneShipwreck", "Shipwreck beach", shipwreck_beach),
    ("ZoneCanyon", "Canyon", canyon),
    ("ZoneOrchard", "Orchard", orchard),
    ("ZoneFactory", "Factory", factory),
    ("ZoneTunnelMouths", "Tunnel mouths", tunnel_mouths),
    ("ZoneObservatory", "Observatory", observatory),
    ("ZoneCastleGatehouse", "Castle gatehouse", castle_gatehouse),
    ("ZoneVineyard", "Vineyard", vineyard),
    ("ZoneStadium", "Stadium", stadium),
    ("ZoneWatchtowerRing", "Watchtower ring", watchtower_ring),
    ("ZoneSalineFlats", "Saline flats", saline_flats),
    ("ZoneIceLake", "Ice lake", ice_lake),
    ("ZoneCrossroadsPlus", "Crossroads plus", crossroads_plus),
    ("ZoneHedgeLabyrinth", "Hedge labyrinth", hedge_labyrinth),
    ("ZoneRiverFerry", "River ferry", river_ferry),
    ("ZoneRuinedCathedral", "Ruined cathedral", ruined_cathedral),
    ("ZoneStoneBridge", "Stone bridge", stone_bridge),
    ("ZoneSaltMarsh", "Salt marsh", salt_marsh),
    ("ZoneCampsite", "Campsite", campsite),
    ("ZoneSpiralFort", "Spiral fort", spiral_fort),
    ("ZoneBoulderField", "Boulder field", boulder_field),
    ("ZoneContainerYard", "Container yard", container_yard),
    ("ZoneCliffEdge", "Cliff edge", cliff_edge),
    ("ZoneHighwayOverpass", "Highway overpass", highway_overpass),
    ("ZoneSchoolYard", "School yard", school_yard),
    ("ZoneFieldHospital", "Field hospital", field_hospital),
    ("ZoneSubstation", "Substation", substation),
    ("ZoneStepTemple", "Step temple", step_temple),
    ("ZoneGrainSilos", "Grain silos", grain_silos),
    ("ZoneCoastalBattery", "Coastal battery", coastal_battery),
    ("ZoneReedbed", "Reedbed", reedbed),
    ("ZoneSwampChapel", "Swamp chapel", swamp_chapel),
    ("ZoneRockPass", "Rock pass", rock_pass),
    ("ZoneChokepointGate", "Chokepoint gate", chokepoint_gate),
    ("ZoneDuneCheckpoint", "Dune checkpoint", dune_checkpoint),
]

# The nine zones already in the repo: never written here, themes only for the manifest.
EXISTING_THEMES = {
    "ZoneSandbagLanes": "Sandbag lanes (camp)",
    "ZoneVillage": "Ruined village (fort)",
    "ZoneCompound": "Walled compound (keep)",
    "ZoneMoat": "Moat island",
    "ZoneRuins": "Ruins",
    "ZoneForest": "Forest",
    "ZoneFarm": "Farm",
    "ZoneRoadblock": "Roadblock",
    "ZoneQuarry": "Quarry",
}


def write_new(folder):
    names = [entry[0] for entry in NEW_ZONES]
    for name in names:
        if name in EXISTING_THEMES:
            raise SystemExit("refusing to write %s: it is an existing zone" % name)
    if len(set(names)) != len(names):
        raise SystemExit("duplicate zone name in NEW_ZONES")
    for name, theme, builder in NEW_ZONES:
        zone = builder()
        if zone.name != name:
            raise SystemExit("builder for %s made %s" % (name, zone.name))
        path = os.path.join(folder, name + ".tscn")
        with open(path, "w", newline="\n", encoding="utf-8") as handle:
            handle.write(zone.text())
        print("wrote %s (%s)" % (path, theme))


def write_manifest(folder, out_path):
    themes = dict(EXISTING_THEMES)
    for name, theme, builder in NEW_ZONES:
        themes[name] = theme
    entries = []
    for path in sorted(os.listdir(folder)):
        if not (path.startswith("Zone") and path.endswith(".tscn")):
            continue
        zone, obstacles, problems = check_zones.check_zone(os.path.join(folder, path))
        x0, y0, x1, y1 = check_zones.footprint_of(obstacles)
        entries.append({
            "file": path,
            "theme": themes.get(zone["name"], "unknown"),
            "footprint_m": {"min_x": x0, "max_x": x1, "min_y": y0, "max_y": y1},
            "obstacles": len(obstacles),
            "tags": check_zones.tags_of(zone, obstacles),
            "checker_problems": problems,
        })
    with open(out_path, "w", newline="\n", encoding="utf-8") as handle:
        json.dump({"zones": entries}, handle, indent=2)
        handle.write("\n")
    print("wrote %s with %d zones" % (out_path, len(entries)))


def main(argv):
    if len(argv) >= 3 and argv[1] == "write":
        write_new(argv[2])
    elif len(argv) >= 4 and argv[1] == "manifest":
        write_manifest(argv[2], argv[3])
    else:
        print(__doc__)
        return 2
    return 0


if __name__ == "__main__":
    sys.exit(main(sys.argv))
