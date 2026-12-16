# Project reassessment, 2026-12-17

Scope: every script in `scripts/`, the data files, `Main.tscn` text, `CLAUDE.md`, both design docs and the memory notes. Nothing was changed while writing this; it is a list to pick from. Ranked by value.

## A. Bugs and wrong numbers (fix first)

1. **Spotting stops at 20 m, not 22 m.** `Combat.MaxVisionPx = 20 * 16` is hard-coded, but riflemen and machine gunners have `VisionMeters = 22` in `data/units/*.tres`. `IsSeenByAnOpponent` only looks at soldiers within 20 m, so the real spotting range is 20 m. It also breaks the rule that tuning numbers live in data. Fix: take the largest `VisionPx` over the loaded classes.
2. **Defend spot list leaks across battles.** `Combat._defendSpots` and `_defendBatchTime` are not cleared in `Combat.Reset`. After "Play again" `BattleTime` restarts near 0, `BattleTime - _defendBatchTime` is negative, the list is never cleared and every new Defend soldier avoids the old battle's spots. Fix: reset both in `Combat.Reset`.
3. **No end to a stalemate.** In the headless runs a battle can stay `winner=None` for 400+ s (player holds 2 zones, enemy holds 1, nobody sees anybody). Nothing times out or forces a result. This is the known gap in CLAUDE.md and now shows up in normal play.
4. **`Combat.HealSide` returns instead of continuing** when the most wounded soldier is at full health. Harmless today (the whole side is full), but it breaks silently if healing ever depends on the medic.
5. **`Soldier._nextSerial` is never reset** and `Soldier.Kill` plus `_ExitTree` both remove the soldier from `All`. Both are harmless now; they are traps for later (capture spots use `serial % 40`).

## B. Redundancy and refactors

1. **`Soldier` holds three jobs and ~35 public fields** (player orders, enemy AI, combat state, plus walking and drawing). Group the fields into small classes (`PlayerOrderState`, `AiState`, `TargetState`) so a reader can see which belong to the player and which to the AI. Behaviour stays the same.
2. **`Behavior.Hold` and `Behavior.Defend` do almost the same thing** (a hit modifier while standing). Hold is enemy-only (x0.8 at once), Defend is player-only (x0.65 after 3 s). Pick one: let the AI use Defend with the same dug-in rule, delete `Hold`, `HoldModifier` and its `Soldier`/`GameLog` branches.
3. **"Walk to my spot in the nearest zone I do not hold" is written three times** (Capture and Rush in `Combat.DecideMovement`, and `SoldierTree.ActAdvance` uses the same `SpotFor` idea). Make one helper.
4. **Bounding is written twice**: `Combat.AdvanceStep` (player, `BattleRules.BoundSeconds`) and `SoldierTree.ActFallBack` (enemy, `AiRules.BoundSeconds`). Two settings with the same name and meaning. Share one routine and one setting, or name them differently.
5. **`SelectionManager` (675 lines) does five things**: input, formation maths (`FormationSlots`, `MoveFormationSlots`, `TravelDirection`, `SlowestSpeedPx`, `ClosestTo`), order giving and the queue, pending orders (attack-move, fall back, flank) and drawing the markers. Move the formation maths into `Formations.cs` and the pending-order code into `PointOrders.cs`. The three "assign each soldier its nearest slot" loops (`OnRightClick`, `IssuePointOrder`, `IssueFlank`) collapse into one.
6. **`Main.BattleWinner` and `EndReason` repeat the same four conditions**, and `BattleWinner` is recomputed several times per tick (`Main`, every `Objective`, `Hud`). Compute it once per tick, store a result and a reason together.
7. **Static state resets are scattered**: `Main._Ready` calls `Combat.Reset`, `SquadBrain.Reset`, `EnemyStrategy.Reset`, `PathQueue.Reset`, `GameLog.Reset` one by one, and bug A2 is exactly a reset someone forgot. Add one `BattleState.ResetAll()` that each static class registers with.
8. **`GameLog` also holds UI naming** (`ClassName`, `BehaviorName`, `SideName`). Move them to a `Names` class so logging and naming are not tied together.
9. **Behaviour tree API:** `CondOrder(first, second)` ("give the same order twice for one") is awkward. Use a params array.
10. **`SquadBrain.Think...` and `EnemyStrategy` both write squad orders**, and `TryContestZone` plus the strategy's reinforce rule overlap (both decide who goes to a contested zone). Keep `TryContestZone` for local defenders and say so in both files, or fold it into the strategy.
11. **Dead soldiers stay in the scene tree forever** (a faded marker, processing off). A long run with waves leaves hundreds of nodes. Free them after a short time, or draw the corpses in one batched node.
12. **Three near-duplicate help texts**: the Controls label in `Main.tscn`, the start panel text and `README_PLAYTEST.txt` all list the controls, plus the header comment of `SelectionManager.cs`. Keep one source (the Controls label) and copy from it.
13. **`Objective._Ready` finds Main with `GetParent().GetParent<Main>()`**: breaks if a zone is re-parented. `Main` already knows its zones, so pass it in.

## C. Performance and scale (matches the user's "localize enemy soldiers" note)

- `SquadBrain.UpdateStats` loops over all soldiers once per squad per second, and `EnemyStrategy.Think` over all soldiers once per zone per second. With ~100 soldiers it costs nothing; at 300+ per side use `UnitIndex.Near`, as `Combat` does.
- `Combat.HealSide` is medics x soldiers every 10 s. Fine now.
- Every enemy soldier runs the tree five times a second regardless of distance to the player. The cheap step is to run only a squad's leader and a few members each turn, or skip squads that are far from any contact.

## D. Stale text and documents

- `CLAUDE.md` still says "No other design or architecture docs exist" (there are two specs now) and "Player keys 1-4 and the player's squad layer are separate and not built yet" in the Vision section.
- `scripts/MissionScript.cs` header names `data/missions/skirmish.tres`, which does not exist (the file is `attack.tres`).
- Comments mention `SelfCheck.cs` (`Combat.HitChance`, `Soldier.ComputePushes`, `UnitIndex.Near`), which was deleted with the tests.
- `Combat.cs` header describes only the old behaviours (Attack, Capture, Hold) and not the stances.
- The memory notes `project-enemy-bt-plan.md` ("behaviours still being designed") and `project-end-goal.md` ("mechanics list undecided") are out of date; a new note for the strategy layer and the difficulty target is missing.
- `Hud`/`GameLog` still say "Set behaviours and orders" (should be stances).

## E. Design gaps seen while reading

- Enemy side has no way to win except wiping out the player; there is no time limit and no player-zone loss condition.
- The player's order feedback is thin: no markers for queued orders on the map, no per-soldier indicator.
- Stances Defend and Advance have no value against an enemy that never attacks; the new reserves and retakes finally give Defend a use, but this is untested with a human.

## Suggested order of work

1. A1, A2, A4 (small, safe, one commit).
2. B6 and B7 (touches the battle loop, easy to verify with the headless runs).
3. B2 (Hold vs Defend) and B3/B4 (shared helpers).
4. B1 and B5 (the two big splits), with the stalemate fix (A3) once the user picks a rule.
5. D (documentation) alongside each step.
