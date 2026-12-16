# Player stances, orders and class select

Approved by the user in chat on 2026-12-16 ("Do the stances and the orders but not abilities", plus Q/W/E class select).

## Why
Keys 1-3 (Fire at will, Hold, Attack) were nearly the same: only Attack moved, and Hold's only effect was 20% fewer hits. Each command should change a real tactical decision (position, risk, tempo) so that managing 50-80 soldiers is interesting.

## Goals
- Three stances with real trade-offs, a few point orders, quick select by class. All numbers in `data/battle_rules.tres`.
- Everything works on any selection and can be Shift-queued (existing `PlayerOrder` queue).

## Non-goals
Abilities (sprint, deploy, smoke, suppression), squads and control groups, fire discipline for Defend (enemy and soldier vision is shorter than weapon range, so a "hold fire until close" rule would change nothing today), enemy AI changes (AI keeps `Behavior.Hold`/`FireAtWill`).

## Design
Keys: 1 Defend, 2 Advance, 3 Rush, 4 Capture (unchanged), S Stop (Fire at will, the default stance). Q / W / E select all riflemen / machine gunners / medics (Shift adds).

- **Defend**: each soldier steps to the best cover within 6 m facing the threat (`CoverSearch.FindHoldSpot`), then does not chase. After 3 s standing still it is dug in: enemies hit it x0.65 and it hits x1.15 (resets when it moves).
- **Advance**: walks toward its goal (or the nearest spotted enemy) in bounds. While a soldier has a clear shot, half the soldiers (by serial parity) move for 3 s while the other half stand and shoot, then they swap. With no enemy in range everyone walks. Without a goal it stops closing at 60% of weapon range.
- **Rush** (the old Attack): +30% speed, closes to 12 m before stopping; enemies hit a moving Rusher x1.2.
- **Orders** (left-click a point after pressing the key; Esc or right-click cancels; Shift queues): A attack-move (Advance to the point, then Fire at will), R fall back (bounded move at +15% speed to the point, then Defend), F flank (move along an arc to one side, then attack-move to the point; Alt takes the other side). Move stays on right-click. Group orders hand each soldier a formation slot at the point.

## Approaches considered
1. Stances only on the current Behavior enum plus data (chosen): smallest, reuses `CoverSearch`, the order queue and the data file.
2. Wait for the squad layer first: more correct for bounding (squad-level halves) but delays the whole feature; per-soldier serial parity gives the same effect now.
3. Abilities per class: deferred by the user.

## Left to the builder
Exact numbers are first guesses (data file). Flank side is chosen by which waypoint is walkable.
