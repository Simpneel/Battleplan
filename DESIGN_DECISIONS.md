# Design decisions (overrides the Master GDD, 30 Nov 2026 draft)

Where this file and the GDD disagree, this file wins until the GDD is updated.

## Tech
- Engine: Godot 4.7.2 (.NET build), C#. The GDD's Unity references are outdated.
- Scale: 16 px = 1 m (Godot 2D: 1 unit = 1 px). Terrain tiles 64 × 64 px. Test map 1600 × 1600 px.
- Platform: PC only.
- Game logic runs on a fixed 30 Hz tick (`_PhysicsProcess`); soldiers are drawn smoothly between ticks.
  All tuning values per second are therefore frame-rate independent.
- Each tick, `Main` snapshots all soldiers into `UnitIndex` (plain arrays + 4 m grid). Systems that need
  "who is near X" (spacing now; targeting, vision, capture later) query it instead of looping over everyone.

## Camera
- Mouse wheel zooms toward the cursor. Hold right mouse button and drag to pan. Subject to change.
- A right click without dragging is a move order, so panning and ordering share the button.
- Group move: soldiers spread into a square block 1.5 m apart around the clicked point.
- Pathfinding grid: 1 m cells (100 × 100 on the test map).

## Units and selection
- Groups are temporary drag-selections. Fixed squads come later.
- Left click selects, Shift+click adds. No control groups yet.
- Units can pass through each other but are softly pushed apart when stopped.
- 10–15 soldiers per side now; systems must scale to triple digits.
- First playable classes: rifleman, machine gunner, medic.

## Health and casualties
- One shared HP pool per side (design lead's call; to be revisited after the prototype).
- HP drain uses the GDD's continuous decay formula (to be revisited).
- Casualties: soldiers alive = ceil(pool% × starting count). When the count drops, the soldier
  with the most pool damage dealt while it was targeted dies. Dead soldiers stay dead.
- Medics heal the pool by 0.25% per medic every 10 s.

## Fog of war
- Vision ranges and fog of war are in. First playable: circular vision, enemy visible only with
  clear line of sight within range, simple circle-cut overlay, AI sees everything.
- Walls block line of sight. No enterable buildings yet.
- Every map object under `Map/Obstacles` blocks movement (including trees and bushes; water tiles too).
  Objects in the `blocks_vision` group also block sight: buildings, walls, trees and bushes do;
  boulders and sandbags (low cover) don't. Toggle per object in Godot's Node > Groups tab.

## Objective and victory
- One circular zone, one third of the map area (radius ≈ 32.6 m / 521 px), map centre.
- All troops are eligible. One side present: progress fills in 30 s. Both present: paused.
  Empty: drops back toward neutral at 1% per second.
- Owning the zone starts a 60 s timer; if no enemy enters the zone before it ends, the owner wins.
  An enemy entering resets the timer (assumed; confirm).
- Win: enemy wiped out, or the hold timer completes. Lose: own pool reaches 0, or Retreat.

## Starting stats (guesses, tune in playtests)
Per side: 10 riflemen, 3 machine gunners, 2 medics.

| | Rifleman | Machine gunner | Medic |
|---|---|---|---|
| Speed | 3.0 m/s | 2.4 m/s | 3.0 m/s |
| Vision | 45 m | 45 m | 40 m |
| Range | 35 m | 45 m | 20 m |
| Base accuracy | 0.5 | 0.4 | 0.3 |
| Max drain (pool %/s) | 0.15 | 0.40 | 0.05 |

## Open
- Soldier marker size: GDD says 12 × 12 px, tile sheet uses 16 × 16 px.
- Stone wall art is side-on and 78 px deep; needs a 16–32 px top-down piece.
- Cover rules (directional? flanking?) and standard-move firing: undecided.
- Water on the first map?
