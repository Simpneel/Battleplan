# Battleplan

Godot 4.7.2 (.NET), C#. 2D top-down tactical RTS prototype. Windows. No other design or architecture docs exist: this file is the only spec.

## Vision (decided 2026-12-16)
Incremental top-down pixel RTS (replay battles, meta upgrades carry over; soldiers do not). Solo developer, full autonomy. Alpha = single-player campaign, 3-5 maps, 50-80+ soldiers in squads, defend and attack objectives, difficulty levels from entry-level to extremely hard. Multiplayer and a roguelike mode come after gold. Target gold: about mid-March 2027. Enemy AI (built 2026-12-16): three layers, no commander unit (see "Enemy AI" below). Player keys 1-4 and the player's squad layer are separate and not built yet.

## Session start (mandatory, in this order)
1. Invoke skill `ponytail:ponytail` with args `full`. Do this before reading code, planning or editing. Keep it on all session.
2. Then read the code you will touch.

## Rules
- Code style (users are 7 non-programmers learning from this repo):
  - One header comment per file: what the file does.
  - Plain `if`/`switch`, explicit types, descriptive names, small single-purpose methods.
  - Forbidden: LINQ, lambdas, pattern matching, switch expressions, nullable annotations (`<Nullable>disable</Nullable>`).
- Never trade measured performance for simplicity. If code is written a fast-but-odd way, keep it and add a `Performance:` comment saying why.
  Speed-critical code: `UnitIndex` grid, `Map.Raycast`, `Fog` view cache, `Soldier.SeparateAll`, `Map._solid` array, `PathQueue`, batched `Bullets`, opt-in `GameLog` console echo.
- Game rules read `Soldier.SimPos` (30 Hz truth). `Position` is render-only, interpolated.
- Tuning numbers go in data files, not code: `data/units/*.tres` (per class: health, speed, vision, range, accuracy, damage, fire rate), `data/battle_rules.tres` (capture time, healing, cover, Hold), per-zone radius/name/bonus on each `Objective` node in the scene.
- Edit C# with Edit/Write tools. Never write C# through Python or heredoc string escaping: `\n` has corrupted files before.
- Obstacles must be children of `Map/Obstacles` (or of a plain `Node2D` inside it, such as a zone chunk). Groups `blocks_vision` and `blocks_bullets` set what they block.
- Do not run `dotnet build` while Godot is running: Godot locks the DLL.

## Git
- Commit locally when a piece of work is done.
- Push only for a milestone or new system, or when the user asks.
- Never commit `.godot/` or builds. Commit email is already configured (GitHub noreply).

## How the game works
Main.tscn is the whole battle. Scripts in `scripts/`:
- `Main`: spawns the player's army (`PlayerSoldiers` 50 at `PlayerSpawnMeters`, class pattern per 15: 10 rifle, 3 MG, 2 medic) and has `MissionRunner` spawn the enemy squads, runs the tick, decides the winner. Starts paused (planning) until Start. Static state reset on every battle start: `Combat.Reset`, `SquadBrain.Reset`.
- `Combat` (static): all soldier behaviour. `Soldier`: data, walking, drawing. `UnitIndex`: per-tick spatial grid. `UnitClass`/`UnitClassStats`: class enum, behaviours, stats loaded from `.tres`.
- `Map`: per-cell walk/sight/bullet blocking, A* pathing, raycast, line of sight, cover modifier. `PathQueue`: spreads route searches over ticks. `Objective`: one capture zone (the scene has several under the `Zones` node; `Main.Zones` lists them). `Fog`: player's fog of war. `Bullets`: drawn tracers.
- Enemy AI files: `MissionScript`/`SquadSpec`/`MissionRunner`/`AiRules` (layer 1), `Squad`/`SquadBrain` (layer 2), `BehaviorTree`/`SoldierTree`/`CoverSearch` (layer 3).
- `SelectionManager`, `CameraController`, `Hud`, `GameLog`: input and UI.
- Log (`GameLog`, side panel keeps the last 300 lines): deaths and medic healing are not logged one by one but added up and written as one `Losses:` line every 5 s (deaths by class, survivors, HP healed), only if someone died. The same message twice within 4 s is shown once. Other lines: battle start/end, zone changes, reinforcements, enemy squad arrivals, `AI <squad>: <order change>` and `wiped out`, player orders. AI and loss lines ignore fog (debug information).

Units: 16 px = 1 m. Map 2400x5600 px (150 wide x 350 tall m; `Map.SizeCells` and `CameraController.MapRect` in the scene must match). Pathing and sight use 1 m cells. Data files use metres; code converts to px.

Tick: 30/s. Order each tick:
1. Main: remember positions, `UnitIndex.Snapshot`, `Soldier.SeparateAll`, `Combat.Tick` (enemy soldiers run `SoldierTree` on their sense turn), `MissionRunner.Tick` (spawn due squads), `SquadBrain.Tick` (thinks once a second), `PathQueue.Process` (6 ms budget).
2. Each Objective counts soldiers in its zone, updates capture. (Bonus troops for a newly captured zone are spawned in step 1 after `Combat.Tick`.)
3. Each soldier walks along its path.
`Camera`, `Selection`, `HUD`, `Fog` nodes have process mode Always so they work while paused.

Combat (per soldier):
- Every 6 ticks (staggered): sense. Spot (any opponent within its vision with line of sight marks me spotted; spotted lasts 12 ticks and lets the whole enemy side shoot me). Choose target (nearest spotted enemy; prefer one in range with no bullet-blocking cover). Decide movement.
- Every tick: if standing still with a living in-range target, count down fire timer. On fire: launch tracer; if the ray is not blocked by cover, roll hit chance = accuracy x cover modifier x Hold modifier; a hit subtracts `BulletDamage` (5) from the target's own `Health` (100 max). Health 0 means dead immediately.
- Soldiers never shoot while walking.
- Medics: every 10 s each medic heals the most wounded living ally by 4 HP.
- Squad health = sum of living soldiers' Health as % of starting total. `Main.RecalculatePools` stores it as `FriendlyPool`/`EnemyPool`, updated at the end of `Combat.Tick`.

Stances (keys 1-4, S; numbers in `BattleRules` "Player stances"; design in `docs/superpowers/specs/2026-12-16-player-stances-and-orders-design.md`): 1 Defend (steps to the best cover within 6 m via `CoverSearch.FindHoldSpot`, never chases; standing still 3 s makes it dug in: enemies hit x0.65, its own hit chance x1.15), 2 Advance (hit x0.85 while moving; walks to its goal point, or the nearest spotted enemy, in bounds: while a soldier has a clear shot, half the soldiers by serial parity move for 3 s while the other half shoot, then swap; reaching an attack-move goal switches to Fire at will, a fall-back goal to Defend), 3 Rush (`Behavior.Attack`: +20% speed, closes to 12 m, hit x1.4 while moving; with nobody spotted it runs toward the nearest zone it does not hold), 4 Capture (walk to own side's spot in zone, shoot), S Fire at will (stand and shoot). `Behavior.Hold` is now enemy-AI only. Point orders: press A (attack-move), R (fall back, +15% speed) or F (flank: arc waypoint half way, 0.35x distance sideways, then attack-move to the same formation rank and file so paths do not cross; Alt flips side), then left-click the point (Esc or right-click cancels). Q/W/E select all riflemen/machine gunners/medics (Shift adds). The side panel ORDERS section lists the first selected soldier with the longest queue: its current order, then "- " lines for queued ones. Right-click ground = one-off move (cancels Attack/Capture): the group walks in a staggered formation facing its direction of travel (`SelectionManager.MoveFormationSlots`: a line for 5 or fewer soldiers, a wide block up to 20, a deeper block above; 2 m apart) at the pace of its slowest soldier (`Soldier.GroupSpeedPx`, cleared when the walk ends). Spawning and AI squads still use the square `FormationSlots`. Right-click enemy = attack that enemy. Either right click shows a shrinking ring (green move, red attack). Selected soldiers show only a white ring (no range circle). Walk speed: rifle/medic 3.45 m/s, MG 2.76 m/s.
Orders: the latest command wins. A key 1-4 or a right-click replaces what the soldier was doing, including a walk to a clicked spot (`Soldier.ExecuteOrder`). With Shift held the command is queued (`Soldier.OrderQueue`, a list of `PlayerOrder`) and starts when the current one ends: a walk ends on arrival, Attack on one named enemy when it dies, Capture when the zone it started on is ours (`Combat.OrderInProgress`). Fire at will, Hold and plain Attack never end, so a Shift command after them starts at once. An unqueued command clears the queue. Queued orders are started on the soldier's sense turn (up to 0.2 s late), and not while the game is paused.

Cover (multiplies chance to be hit): within 2.5 m and 60 degrees toward the shooter, full cover (stops bullets) x0.25, light cover (blocks sight only) x0.5. Cover directly on the line of fire blocks the shot.

Movement: no node map. `Map` builds one Godot `AStarGrid2D` of 1 m cells at startup from `Map/Obstacles` plus water tiles of `Ground` (tile 3,0). Cells touching an obstacle cost 3x so routes keep off walls. `Soldier.MoveTo` only records the goal and joins `PathQueue` (soldier counts as moving, stands still, until its route is ready); `Map.FindPath` then cuts straight-line shortcuts (`HasWalkLine`, 6 px side margin) so soldiers walk straight and turn only at corners. Player right-click orders are served first; while paused (planning) they are computed at once. An AI soldier whose goal is unreachable does not search for it again for 5 s. Measured on a scratch grid (4% scattered blocks, long walls): average route 2.5 ms on 150x350 m, 18 ms on 500x500 m (worst 74 ms), unreachable goal 12 ms / 68 ms. Moving soldiers still do not avoid each other (only standing ones are pushed apart).

Blocking: building/wall block walk, sight, bullets. Boulder/sandbags block walk, bullets. Tree/bush block walk, sight. Water blocks walk only.

Vision 22 m (medic 17.6 m) is shorter than weapon range (rifle 35, MG 45, medic 20). Fog hides unspotted enemies.

Win: hold every capture zone at the same time (captured = progress reached 100%, no hold timer), or kill all enemies. Lose: all friendlies dead, or retreat. Capture rules per zone: the dominant side is the one building progress; on a neutral zone the side with more soldiers inside becomes dominant. Progress 0 to 100% takes 30 s with only the dominant side inside; paused when both sides are inside and the dominant side is not outnumbered; drains at the same rate when outnumbered (a held zone is then lost; at 0 the other side becomes dominant); empty and unfinished falls 1%/s; empty and captured stays captured. The first time the player captures a zone with `BonusTroops` set, `BonusTroops` soldiers (`BonusMedics` of them medics, the rest riflemen; 8 and 2 for Camp and Fort) arrive on the player's side of it (and join the starting HP total).

Map (`scenes/Main.tscn`, attack map, greybox): the player starts at the bottom (75, 330 m) with 50 soldiers and fights upward through four zones of radius 10 m, about 65 m apart: Camp (60, 255 m, +8 troops, sandbag lanes), Fort (90, 190 m, +8, ruined village), Moat (60, 125 m, moat and bridges), Keep (75, 60 m, walled compound). Blockages: river with two fords at y 288-296 m, long wall with two 10 m gates at y 223 m, river with a bridge and a ford at y 96-104 m. `Ground` tiles hold the water (tile 3,0) and dirt crossings (2,0). Each zone area is a saved scene in `scenes/zones/` (`ZoneSandbagLanes`, `ZoneVillage`, `ZoneMoat`, `ZoneCompound`), reusable on other maps: origin = zone centre, +y = south (toward the player), only obstacles (no `Objective`: add the zone node under `Zones` at the same position). Drop one under `Map/Obstacles`; `Map` searches plain `Node2D` children for obstacles. Each keeps the strip just south of the zone circle (x -12..12 m, y 10..15 m; the moat ring starts at 17.5 m, the compound wall at y 17) free for the enemy spawn blocks. Moat water is blue `ColorRect`s without groups (blocks walking only, not bullets). Buildings and walls are `ColorRect` greyboxes; boulders, trees and bushes are scattered sprites. The scene was generated once by a script; edit it in Godot from now on. `Zone` order in the scene is the order `Main.Zones` uses (and `SquadSpec.ZoneIndex`).

Enemy AI (no commander unit; no hit bonuses or penalties for flanking, by decision):
- Layer 1 `MissionScript` (`data/missions/attack.tres`, edit in the Inspector): list of `SquadSpec` (class counts, spawn point and delay in metres, first order, target, rally point, hold area radius, ambush trigger distance, flank route and partner name). `MissionRunner` spawns them; delayed squads make waves; the enemy is only "wiped out" when none are pending. Default mission: 80 enemies in 8 squads, 20 per zone, all spawned just outside the south (player-facing) edge of their zone circle (11 to 15 m from its centre, so every zone starts neutral): a Hold garrison (8R 2MG 1Med) to the south-west and an Ambush squad (7R 1MG 1Med) to the south-east, with a 3 m hold area (medics stand `MedicBehindMeters` = 3 m behind their squad, kept small so they stay out of the circle), rally points north of the zone. Nobody assaults: the player comes to them. `SquadSpec.ZoneIndex` picks the zone an Assault squad goes for.
- Layer 2 `SquadBrain` (rules and thresholds in `data/ai_rules.tres`; a harder difficulty is another copy of that file; pick it with `Main.AiRulesFile`, and another mission with `Main.MissionFile`, in the Inspector): once a second per squad it computes Strength (HP share), Contacts (spotted player soldiers within 45 m) and how many members have a clear shot, then applies switching rules. Orders: Assault, Hold, Flank, Ambush, FallBack, Reinforce. Zone contest: a Hold/Ambush squad whose area is within 25 m of a zone its side does not hold assaults that zone once a spotted enemy has stood in or 3 m beside the circle for 2 s (log `defending <zone>`), and goes back to Hold when its side holds it (`TryContestZone`). Orders last at least 5 s except Flank-waiting and Ambush-release. Switches: Assault/Ambush/Flank fall back below 40% strength or after losing 30% (flank 20%) in 10 s; Hold falls back below 30%; a squad that already fell back makes a last stand (Hold at the rally point, never retreats again); Assault becomes Hold when the zone is held or the target point reached; Hold counter-attacks when few contacts stay close for 10 s; Hold/Assault squads that are not fighting reinforce a squad that asked for help (contacts over 2x its size, or strength under 50% while fighting); Ambush opens fire when a spotted enemy is inside the trigger distance or a member is spotted; Flank waits for its partner, walks the route, then assaults. Switches are logged as `AI <squad>: A -> B (reason)`.
- Layer 3 `SoldierTree` (own C# behaviour tree: `BtSelector`, `BtSequence`, leaf classes; one shared stateless tree, soldier state on `Soldier` and `Squad`): runs on each enemy soldier's sense turn. Priority: FallBack (bounding), Medic (stands 8 m behind squad), Flank (walk route, no stopping), clear shot (stand and fire), Assault (reposition via `CoverSearch` if target blocked, else advance), Hold/Ambush (go to chosen cover spot), Reinforce, stand. It only chooses stand/walk and where; `Combat` still does targeting and shooting. Hold/Ambush squads use `Behavior.Hold`. Ambush uses `Soldier.HoldFire`.
- AI only uses information the player's fog would allow for contacts (spotted soldiers). `Main.EnemyAiEnabled = false` switches the AI off (enemies then stand and shoot).
- Not done from the three layer reviews: some small tuning numbers (6 m, 10 m, 1.5 s search) are still in code; Reinforce has no timeout; unreachable goals re-path at 5 Hz; enemy HP % drops when a wave spawns.
- Known gap: when both sides are inside a zone but beyond each other's 22 m vision, neither sees the other and the fight stalls (nothing makes squads probe). Orders/thresholds are first guesses, untuned.

Not built: suppression, smoke, flanking bonuses, abilities, hit effects, per-soldier order indicator, player squads, AI adaptation, leader/commander units.

Layout and misc facts:
- Friendly army spawns in a square block 1.5 m apart at `PlayerSpawnMeters`; each enemy squad spawns in a block at its `SpawnMeters`.
- Window 1600x900. Right 360 px is the side panel (controls, selection info, log). Physics rate is 30 ticks/s (`project.godot`).
- Fog: one pixel per metre image over the map, redrawn 5x/s from friendly soldiers' vision (cached per cell, max 24 new views per redraw). It is only the visual overlay; which enemies are shown is decided by `Combat` spotting.
- Capture spots (`Objective.SpotFor`): 40 per side on a golden-angle spiral in that side's half of the zone (toward the player's start for the player), chosen by `serial % 40`. Key 4 (Capture) sends a soldier to the nearest zone its side does not hold (`Main.NearestZoneToTake`).
- `Combat.Tick` runs only while no winner exists. `UnitIndex` is a snapshot from the start of the tick, so a soldier killed this tick still counts in that tick's zone count and in `Units`; `Combat.Act` skips dead shooters.
- Quirks (not fixed): if both sides hit 0 in the same tick the friendly side wins (enemy checked first). `Soldier._nextSerial` is static and never reset (it no longer affects sides: enemies come from `MissionRunner`). The pool is stored (not computed on read): kill soldiers, then call `RecalculatePools`.
- A stale playtest build may exist in `../Battleplan_builds/` from before the hitscan change.

## Commands (Git Bash)
`G=/c/Users/sethi/Godot/Godot_v4.7.2-stable_mono_win64/Godot_v4.7.2-stable_mono_win64_console.exe`
- Build: `dotnet build`
- There are no tests right now (all deleted 2026-12-16; new gameplay tests will be written). A Godot test script that errors in an `await` chain never quits: wrap runs in `timeout <seconds>` and kill stray `Godot_*` processes you started. Do not run windowed tests unless the user asks.
- Game log reaches the console only with `-- --log-console` (about 13 ms per printed line).
- Export: `$G --headless --path . --export-debug "Windows Desktop" ../Battleplan_builds/Battleplan_playtest/Battleplan.exe`, then add `README_PLAYTEST.txt` and zip. Builds live in `../Battleplan_builds/`, outside the repo.
