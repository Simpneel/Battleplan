# Generates the new zone-area scenes in scenes/zones (obstacles only, metres, origin = zone centre, +y = south) and the zones manifest.
# Usage: python tools/zone_gen.py write scenes/zones   (writes only the NEW zones in NEW_ZONES, then runs the checker)
#        python tools/zone_gen.py manifest scenes/zones tools/zones_manifest.json
import json
import math
import os
import random
import re
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import check_zones  # noqa: E402
from zone_common import PX, STRIP_X0, STRIP_X1, STRIP_Y0, STRIP_Y1, WATER, SAND, WALL, HOUSE, CRATE, HEDGE, RUBBLE  # noqa: E402

SB = ["blocks_bullets"]
BLD = ["blocks_vision", "blocks_bullets"]
VIS = ["blocks_vision"]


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

    def tower(self, x, y, size=4):
        # Tall building: at least 4 m on each side (the checker enforces it).
        self.rect("Tower", BLD, x, y, x + size, y + size, HOUSE)

    def crate(self, x, y, w=2, h=2):
        self.rect("Crates", SB, x, y, x + w, y + h, CRATE)

    def rubble(self, x, y, w, h):
        self.rect("Rubble", SB, x, y, x + w, y + h, RUBBLE)

    def hedge(self, x, y, w, h=2):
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
        z.hedge(x0, y0, x1 - x0, y1 - y0)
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


def diag(z, mat, x0, y0, x1, y1, step=2.0):
    # Diagonal line of 2x2 pieces from (x0, y0) to (x1, y1), one piece every `step` metres (positions on a 0.5 m grid).
    count = max(1, int(max(abs(x1 - x0), abs(y1 - y0)) / step))
    for i in range(count + 1):
        t = i / float(count)
        x = round((x0 + (x1 - x0) * t) * 2) / 2
        y = round((y0 + (y1 - y0) * t) * 2) / 2
        piece(z, mat, x, y, x + 2, y + 2)


def arc(z, cx, cy, r, mat, start, end, gaps=()):
    # Circle arc of 2x2 pieces, angles in degrees (0 = east, 90 = south). gaps are (a, b) angle spans left open.
    step = 2.0 / r * 57.2958
    angle = start
    while angle <= end:
        open_here = True
        for a, b in gaps:
            if a <= angle <= b:
                open_here = False
        x = round((cx + r * math.cos(math.radians(angle))) * 2) / 2
        y = round((cy + r * math.sin(math.radians(angle))) * 2) / 2
        if open_here and not in_strip(x, y, 2.0):
            piece(z, mat, x - 1, y - 1, x + 1, y + 1)
        angle += step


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


# ---------- batch 1 (redesigned where marked) ----------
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
            z.crate(x, y, 2, 2)
    z.bld(-5, -34, 5, -28)
    ring(z, -30, -32, 30, 18, {"N": [(-4, 4)], "S": [(-4, 4)]}, "hedge")
    return z


def monastery():
    # Redesigned: an L-shaped wall with a chapel and cloister pieces, instead of a closed ring.
    z = Z("ZoneMonastery")
    row_y(z, "wall", -18, -22, 6, [(-4, 0)])          # west wing, gate in the middle
    row_x(z, "wall", -18, 14, -4, [(4, 8)])           # south wing, gate to the east
    z.bld(-12, -18, -6, -12)                          # chapel in the north-west corner
    z.bld(4, -16, 10, -10)                            # cloister block
    row_x(z, "bag", -12, 4, -22, [(-2, 0)])           # cloister wall along the north
    z.crate(-10, 0, 3, 2)
    return z


def farmland_maze():
    z = Z("ZoneFarmlandMaze")
    for i, y in enumerate((-26, -20, -14, -8)):
        gap = (-22, -18) if i % 2 == 0 else (18, 22)
        row_x(z, "hedge", -28, 28, y, [gap])
    return z


def snow_fort():
    # Redesigned: four tower islands joined to the centre by diagonal causeways.
    z = Z("ZoneSnowFort")
    for x, y in [(-22, -20), (16, -20), (-22, 6), (16, 6)]:
        z.tower(x, y, 4)
    diag(z, "bag", -18, -16, -6, -6)
    diag(z, "bag", 16, -16, 6, -6)
    diag(z, "bag", -18, 8, -6, 4)
    diag(z, "bag", 16, 8, 6, 4)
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
    # Redesigned: three diagonal trenches instead of parallel rows.
    z = Z("ZoneTrenchLines")
    for k in range(3):
        x0 = -30 + k * 10
        diag(z, "bag", x0, -28, x0 + 22, -6)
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
        z.tower(x, y, 4)
    z.crate(-2, -8, 3, 2)
    scatter(z, (-30, -30, 30, 0), 8, ["boulder", "bush"])
    return z


def graveyard_chapel():
    z = Z("ZoneGraveyardChapel")
    z.bld(-4, -30, 4, -22)
    for x in (-20, -12, 12, 20):
        for y in (-16, -8):
            z.crate(x, y, 2, 2)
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


# ---------- batch 2 (redesigned where marked) ----------
def observatory():
    # Redesigned: one tall block with satellite cover around it, plus partial outer walls.
    z = Z("ZoneObservatory")
    z.tower(-9, -14, 4)
    z.bag(-11, -10, 6)
    z.crate(-13, -16, 2, 2)
    z.crate(-2, -16, 2, 2)
    z.crate(-13, -6, 2, 2)
    row_x(z, "wall", -20, -12, -22, [])
    row_x(z, "wall", 8, 20, -22, [])
    return z


def castle_gatehouse():
    # Redesigned: a long spine wall with side pockets, instead of a gatehouse ring.
    z = Z("ZoneCastleGatehouse")
    row_y(z, "wall", -6, -30, 8, [(-14, -10)])
    z.bag(-12, -22, 4)
    z.bag(-12, -4, 4)
    z.crate(-2, -24, 3, 2)
    z.crate(-12, 4, 3, 2)
    z.bld(2, -12, 8, -8)
    return z


def vineyard():
    # Redesigned: four diagonal hedge rows, the gentle slope of a terraced vineyard.
    z = Z("ZoneVineyard")
    for i in range(4):
        diag(z, "hedge", -28, -30 + i * 4, 28, -14 + i * 4)
    z.bld(24, 4, 30, 8)
    return z


def stadium():
    # Redesigned: four blocks around a cross of open streets.
    z = Z("ZoneStadium")
    z.bld(-22, -22, -6, -6)
    z.bld(6, -22, 22, -6)
    z.bld(-22, 6, -6, 9)
    z.bld(6, 6, 22, 9)
    z.crate(-2, -14, 3, 2)
    z.crate(-2, 3, 3, 2)
    return z


def watchtower_ring():
    # Redesigned: four tower islands joined to the centre by diagonal causeways.
    z = Z("ZoneWatchtowerRing")
    for x, y in [(-24, -24), (20, -24), (-24, 4), (20, 4)]:
        z.tower(x, y, 4)
    diag(z, "bag", -20, -20, -6, -6)
    diag(z, "bag", 20, -20, 6, -6)
    diag(z, "bag", -20, 4, -6, -2)
    diag(z, "bag", 20, 4, 6, -2)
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
    # Thickened: river, dock, bank piers, crates along both banks, boulders and bushes.
    z = Z("ZoneRiverFerry")
    z.water(2, -34, 8, 6)
    z.bag(-10, -4, 6, 2)
    z.crate(-8, -10, 3, 2)
    row_y(z, "bag", -20, -30, -14, [(-24, -20)])
    z.crate(-16, -22, 3, 2)
    z.crate(-16, -10, 3, 2)
    z.crate(12, -20, 3, 2)
    z.crate(12, -12, 3, 2)
    z.crate(12, -4, 2, 2)
    z.boulder(-26, -24, 2)
    z.boulder(22, -26, 3)
    z.boulder(20, -6, 1)
    z.bush(-24, -6)
    z.bush(24, -18)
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
    # Thickened: river with a bridge gap and a ford, stone walls on the north bank, crates and boulders.
    z = Z("ZoneStoneBridge")
    water_band(z, -40, 40, -8, -2, [(-4, 4), (20, 24)])
    z.stone(-12, -14)
    z.stone(8, -14)
    z.stone(-12, -22)
    z.stone(8, -22)
    z.crate(-8, 4, 3, 2)
    z.crate(4, 4, 3, 2)
    z.crate(-14, 6, 3, 2)
    z.boulder(-20, -16, 2)
    z.boulder(18, -18, 3)
    z.boulder(20, 4, 1)
    z.bush(-24, 2)
    z.bush(22, 8)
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
    # Redesigned: tents set on two diagonals, no rings.
    z = Z("ZoneCampsite")
    for i in range(3):
        x = -26 + i * 8
        y = -26 + i * 7
        z.bld(x, y, x + 5, y + 3)
        z.bag(x, y + 3, 5)
        x2 = 26 - i * 8 - 5
        z.bld(x2, y, x2 + 5, y + 3)
        z.bag(x2, y + 3, 5)
    z.crate(-10, -14, 2, 2)
    z.crate(4, -20, 2, 2)
    return z


def spiral_fort():
    # Redesigned: concentric partial arcs (rects along circles), each with a gap at a different angle.
    z = Z("ZoneSpiralFort")
    arc(z, 0, 0, 6, "wall", 0, 360, [(70, 110)])
    arc(z, 0, 0, 12, "wall", 0, 360, [(170, 200)])
    arc(z, 0, 0, 18, "wall", 0, 360, [(-12, 14)])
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
    # Thickened: deck and pillars, two lanes of barriers with gaps, crate verges, boulders and bushes.
    z = Z("ZoneHighwayOverpass")
    z.bld(-14, -14, 14, -10)
    z.bld(-12, -9, -10, -7)
    z.bld(10, -9, 12, -7)
    row_x(z, "bag", -30, 30, -22, [(-4, 4)])
    row_x(z, "bag", -30, 30, 18, [(-4, 4)])
    z.crate(-26, -6, 3, 2)
    z.crate(22, -6, 3, 2)
    z.crate(-26, 6, 3, 2)
    z.crate(22, 6, 3, 2)
    z.boulder(-20, -18, 2)
    z.boulder(18, -18, 3)
    z.bush(-24, -2)
    z.bush(24, 2)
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
    # Redesigned: a U-shaped complex open to the north, with transformers inside.
    z = Z("ZoneSubstation")
    row_y(z, "wall", -20, -30, -8)
    row_y(z, "wall", -8, -30, -8)
    row_x(z, "wall", -20, -6, -8)
    z.bld(-16, -26, -12, -22)
    z.bld(-16, -16, -12, -12)
    z.tower(-26, -30, 4)
    z.crate(-26, -16, 3, 2)
    z.crate(-2, -22, 3, 2)
    return z


def step_temple():
    # Redesigned: a funnel of two diagonal walls narrowing to a 12 m mouth, with terraces inside.
    z = Z("ZoneStepTemple")
    diag(z, "bag", -24, -24, -6, 6)
    diag(z, "bag", 24, -24, 6, 6)
    row_x(z, "bag", -14, 14, -14, [(-3, 3)])
    row_x(z, "bag", -10, 10, -6, [(-3, 3)])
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


def theme_from_name(zone_name):
    # ZoneSandbagLanes -> "Sandbag lanes": the manifest theme for zones this tool did not write.
    words = re.sub(r"(?<!^)(?=[A-Z])", " ", zone_name[4:]).lower()
    return words[:1].upper() + words[1:]


def write_new(folder):
    names = [entry[0] for entry in NEW_ZONES]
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
    print("running the checker on %s" % folder)
    if check_zones.run_checks(folder):
        raise SystemExit(1)


def write_manifest(folder, out_path):
    new_themes = dict((name, theme) for name, theme, builder in NEW_ZONES)
    entries = []
    for path in sorted(os.listdir(folder)):
        if not (path.startswith("Zone") and path.endswith(".tscn")):
            continue
        zone, obstacles, problems = check_zones.check_zone(os.path.join(folder, path))
        x0, y0, x1, y1 = check_zones.footprint_of(obstacles)
        name = zone["name"]
        entries.append({
            "file": path,
            "theme": new_themes.get(name, theme_from_name(name)),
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
