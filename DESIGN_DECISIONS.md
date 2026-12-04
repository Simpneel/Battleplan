# Design decisions (overrides the Master GDD, 30 Nov 2026 draft)

Where this file and the GDD disagree, this file wins until the GDD is updated.

## Tech
- Engine: Godot 4.7.2 (.NET build), C#. The GDD's Unity references are outdated.
- Scale: 16 px = 1 m (Godot 2D: 1 unit = 1 px). Terrain tiles 64 × 64 px. Test map 1600 × 1600 px.
- Platform: PC only.
- Game logic runs on a fixed 30 Hz tick (`_PhysicsProcess`); soldiers are drawn smoothly between ticks.
  All tuning values per second are therefore frame-rate independent.
- Each tick, `Main` snapshots all soldiers into `UnitIndex` (plain arrays + 4 m grid). Spacing, spotting,
  targeting and the capture zone ask it "who is near X" instead of looping over everyone.
- Fog of war views are cast from the centre of a soldier's 1 m cell and cached per (cell, vision range):
  soldiers sharing a cell share a view, stationary soldiers cost nothing, and at most 24 new views are cast
  per fog update (5 per second). At 300 friendlies this cut the fog update from ~30 ms to ~4 ms.
- The game log lives in the side panel only. Echoing it to the console/Output costs ~13 ms per line and
  stalled big battles on every casualty, so it's opt-in: launch with `-- --log-console` to get it.

## Camera
- Mouse wheel zooms toward the cursor. Arrow keys, or holding the right mouse button and dragging, pan.
- A right click without dragging is a move order, so panning and ordering share the button.
- Group move: soldiers spread into a square block 1.5 m apart around the clicked point.
- Pathfinding grid: 1 m cells (100 × 100 on the test map).

## Units and selection
- Groups are temporary drag-selections. Fixed squads come later.
- Left click selects, Shift+click adds. No control groups yet.
- Units can pass through each other but are softly pushed apart when stopped.
- 10–15 soldiers per side now; systems must scale to triple digits.
- First playable classes: rifleman, machine gunner, medic.
- Soldier markers are 16 × 16 px (matches the tile sheet art; replaces the GDD's 12 px).

## Health and casualties
- One shared HP pool per side (design lead's call; to be revisited after the prototype).
- HP drain uses the GDD's continuous decay formula (to be revisited).
- **Damage model for the prototype (option 1a):** the drain formula alone decides damage. Bullets are
  visual only. A shooter drains the target side's pool only while its line of fire is not blocked by
  `blocks_bullets` cover. This is deliberately built as specified so the team can judge the drain model
  in play; the programming lead expects to replace it with per-bullet hits.
- **Cover modifiers:** hard cover already stops shots completely. The GDD's position modifiers apply to a
  soldier within 2.5 m of a cover object on the side away from the shooter: boulders, sandbags and walls
  are full cover (×0.25), trees and bushes light cover (×0.5). Flanking (×1.5) is deferred.
  Provisional: changes when bullets start doing the damage.
- Casualties: soldiers alive = ceil(pool% × starting count). When the count drops, the soldier
  with the most pool damage dealt while it was targeted dies. Dead soldiers stay dead.
- Medics heal the pool by 0.25% per medic every 10 s. Each heal shows a green pulse and "+0.25%" on every
  medic, and a log line with the amount healed.
- Class feedback (no stat changes): selected soldiers show their weapon-range ring; the side panel's
  SELECTION section lists class counts, or for one soldier its class, behaviour, range/vision/speed,
  drain per second, current target (distance, clear or blocked, cover) and damage dealt/taken.

## Firing and behaviour (first playable)
- Soldiers fire automatically at the nearest spotted enemy in range, preferring one with a clear line of fire.
- Standard move: no firing while walking (firing on the move is the later "Move & Fire" ability).
- Behaviours for selected soldiers, keys 1-4 (stay until changed):
  1 Fire at will (default: stay, fire, don't chase) · 2 Hold position (as 1, incoming damage x0.8)
  · 3 Attack (walk toward the nearest spotted enemy until in range with a clear shot, then fire)
  · 4 Capture (walk to a spot on own side's half of the zone, then fire from there).
- Right-click ground: move there without firing; Fire at will / Hold resume on arrival, Attack / Capture
  switch to Fire at will. Right-click a visible enemy: Attack that soldier. F3: debug view (behaviour letter, target line).
- Visual fire rates (damage is the drain): rifle every ~1.2 s, machine gun bursts of 5 every ~1.5 s, medic every ~2 s.
- Enemy AI commander (every 0.5 s, uses the same behaviours): zone held by enemy -> soldiers inside Hold,
  others Capture; otherwise machine gunners already inside Hold and everyone else Captures.
  Retreat/regroup when losing and medics following groups are not in yet.
- Bullet sprites (visual only) stay no bigger than the 16 px soldiers: rifleman `bullet_*_1` (4 × 10),
  machine gunner `bullet_*_2` (8 × 14), medic `bullet_*_1`. Size 6 (8 × 18) is unused.

## Fog of war
- Vision ranges and fog of war are in. Vision is 20 m (medics 16 m), shorter than weapon range.
- Shared spotting: a soldier is spotted while any opponent within that opponent's vision range has line of
  sight to it; every soldier of that side may then fire at it if it is within weapon range with a clear shot.
  Applies to both sides (the AI commander still ignores fog for its own decisions).
- The fog overlay shows exactly what friendlies see: vision circles minus the shadows (cones) cast by
  vision-blocking objects. Enemies are shown only while spotted.
- Walls block line of sight. No enterable buildings yet.
- Every map object under `Map/Obstacles` blocks movement (including trees and bushes; water tiles too).
  Objects in the `blocks_vision` group also block sight: buildings, walls, trees and bushes do;
  boulders and sandbags (low cover) don't. Objects in the `blocks_bullets` group stop bullets:
  buildings, walls, boulders and sandbags do; trees and bushes don't. Toggle per object in Godot's Node > Groups tab.
- Bullets: obstacles never move, so where a shot stops is decided once when it is fired (`Map.Raycast`).
- Obstacle footprints follow the art: a 1 m cell is blocked when about half of it is covered by the object
  (ColorRect area, or sprite pixels at least half opaque). Transparent sprite corners and faint shadows don't
  block, so soldiers standing right in front of cover are not treated as inside or behind it.

## Objective and victory
The zone numbers below (radius, capture time, hold time, decay), healing and the cover/Hold modifiers are
editable in `data/battle_rules.tres` (Godot Inspector). The values here are the agreed starting point.
- One circular zone, a quarter of the map area (radius ≈ 28.2 m / 451 px), centred on the crossroads
  (864, 800). Drawn on the map in the colour of the side capturing/owning it; a HUD bar shows progress.
- All troops are eligible. The side currently building progress is the "dominant" side.
  - Only the dominant side inside: progress fills (30 s from 0 to 100%).
  - Other side inside but not outnumbering the dominant side: paused.
  - Other side outnumbers the dominant side: progress drains back to 0; at 0 the other side becomes
    dominant and starts building its own progress.
  - Zone empty and not yet owned: progress drops back toward neutral at 1% per second.
- Reaching 100% makes that side the owner and starts a 60 s hold timer. The timer runs while no enemy is
  inside, pauses while enemies are inside, and the owner wins when it reaches 0. If enemies outnumber the
  owner and drain the progress below 100%, ownership is lost and the timer resets (assumed).
- Win: enemy wiped out, or the hold timer completes. Lose: own pool reaches 0, or Retreat.

## Battle flow (milestone 4)
- Planning: the battle opens paused with a start panel. The camera, selection, behaviour keys 1-4 and
  move orders work; soldiers start moving when the battle starts. Start with the button or Enter.
- Retreat: a button above the friendly HP box, with a confirmation dialog ("Retreat" / "Keep fighting").
  Confirming ends the battle as a defeat.
- Results: the battle freezes and a panel shows VICTORY or DEFEAT, the reason (zone held, enemy wiped out,
  forces wiped out, retreated), battle time, soldiers left and HP per side, enemy casualties inflicted,
  and "Play again" / "Quit". The HUD timer and log times count battle time only (not planning).

## Starting stats (guesses, tune in playtests)
The live values are in `data/units/rifleman.tres`, `machine_gunner.tres` and `medic.tres`: open one in
Godot and edit it in the Inspector (no code changes needed). The table below is the starting point.
Per side: 10 riflemen, 3 machine gunners, 2 medics.

| | Rifleman | Machine gunner | Medic |
|---|---|---|---|
| Speed | 3.0 m/s | 2.4 m/s | 3.0 m/s |
| Vision | 20 m | 20 m | 16 m |
| Range | 35 m | 45 m | 20 m |
| Base accuracy | 0.5 | 0.4 | 0.3 |
| Max drain (pool %/s) | 0.15 | 0.40 | 0.05 |

## Open
- Drain does not scale with army size: each shooter drains a fixed % of the whole pool, so 300 soldiers
  per side empty a pool ~20x faster than 15 per side. Another point for per-bullet damage.
- Stone wall art is side-on and 78 px deep; needs a 16–32 px top-down piece.
- Flanking modifier, suppression, and replacing the drain model with per-bullet damage.
