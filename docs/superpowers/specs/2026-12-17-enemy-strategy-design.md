# Enemy strategy layer

Approved by the user in chat on 2026-12-17 (design proposal, plus the difficulty target below).

## Why
Pressing 4 (Capture) on every soldier and never touching anything else won the default mission with about 50% HP left, without using the troops gained from Camp and Fort. The enemy had no plan above squad level: 20 defenders per zone, each pair of squads reacting only to what is next to it, so the player's whole army met 11 soldiers at a time.

## Target (user's decision)
Default difficulty: pressing 4 on everyone and leaving it alone is a definite loss, especially if the Camp/Fort bonus troops are not used. It becomes barely winnable when the player also uses those extra troops.

## Design
New static `EnemyStrategy` (ticked from `Main` after `SquadBrain.Tick`, once a second). It is not a commander unit and uses only spotted (fog-legal) information. Rules live in `data/ai_rules.tres`.
- **Pressure and defence per zone:** spotted player soldiers within 30 m of the zone (remembered for 6 s because spotting flickers) versus enemy soldiers within 30 m.
- **Mobile reserve:** `SquadSpec.IsReserve` squads wait in Hold far behind the front. Each is dispatched to the zone with the largest `pressure - 0.8 x defence`, once that is at least 6. If that zone's defenders have been engaged for 8 s or more, the reserve flanks (a waypoint 22 m to the side of the contact point, then assault) instead of going straight in.
- **Retake:** a zone held by the player for 20 s or more is attacked by an uncommitted reserve when the reserve is at least 1.2 x the player soldiers near the zone.
- **Waves:** reserve squads with a spawn delay arrive from the north and join the same dispatch pool.
- **Defence in depth (data only):** garrison and ambush rally points are moved to the next zone north, so a squad that falls back reinforces the next defence (the zone-contest rule then pulls it in).

## Non-goals
Per-difficulty file tuning beyond the default, player-side AI, new soldier classes, abilities.

## Approaches considered
1. A strategy layer above `SquadBrain` that issues orders through the existing order switch (chosen): reuses squad behaviour, one new file.
2. Rewrite `SoldierTree` per soldier: wrong layer, the problem is allocation of squads, not soldier tactics.
3. Just add more enemies: raises the cost per tick and still loses to piecemeal play.

## Left to the builder
Squad sizes, reserve positions and wave times are first guesses, tuned by headless runs (press-4-only must lose; press-4 plus ordering the bonus troops to capture must barely win).
