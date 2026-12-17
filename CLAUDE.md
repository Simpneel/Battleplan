# Battleplan

Godot 4.7.2 (.NET), C#. 2D top-down tactical RTS prototype. Windows. Solo developer (the user), full autonomy. This file is the main spec. Design write-ups for bigger features live in `docs/superpowers/specs/` and a ranked clean-up list in `docs/reassessment-2026-12-17.md`. `docs/` is git-ignored (local to this machine only, by the user's choice on 2026-12-17): never `git add` it, and do not rely on it existing in a fresh clone.

## Vision (decided 2026-12-16)
Incremental top-down pixel RTS (replay battles, meta upgrades carry over; soldiers do not). Alpha = single-player campaign, 3-5 maps, 50-80+ soldiers in squads, defend and attack objectives, difficulty levels from entry-level to extremely hard. Multiplayer and a roguelike mode come after gold. Target gold: about mid-March 2027. Not built yet: the player's squad layer (stances and orders work on any selection), meta progression, defend missions, difficulty files other than the default.

## Session start (mandatory, in this order)
1. Invoke skill `ponytail:ponytail` with args `full`. Do this before reading code, planning or editing. Keep it on all session.
2. Read this file, then the code you will touch. When the user asks for a "reassessment", read ALL project files (scripts, data, scenes text, docs, memory notes), then update `docs/reassessment-*.md`.

## Rules
- Code style (users are 7 non-programmers learning from this repo):
  - One header comment per file: what the file does.
  - Plain `if`/`switch`, explicit types, descriptive names, small single-purpose methods.
  - Forbidden: LINQ, lambdas, pattern matching, switch expressions, nullable annotations (`<Nullable>disable</Nullable>`).
- Never trade measured performance for simplicity. If code is written a fast-but-odd way, keep it and add a `Performance:` comment saying why.
  Speed-critical code: `UnitIndex` grid, `Map.Raycast`, `Fog` view cache, `Soldier.SeparateAll`, `Map._solid` array, `PathQueue`, batched `Bullets`, opt-in `GameLog` console echo.
- Game rules read `Soldier.SimPos` (30 Hz truth). `Position` is render-only, interpolated.
- Tuning numbers go in data files, not code: `data/units/*.tres` (per class: health, speed, vision, range, accuracy, damage, fire rate), `data/battle_rules.tres` (capture time, healing, cover, Hold, player stances), `data/ai_rules.tres` (enemy AI thresholds, zone contest, strategy), `data/missions/attack.tres` (enemy squads), per-zone radius/name/bonus on each `Objective` node in the scene.
- Edit C# with the Edit/Write tools. Never write C# through Python or heredoc string escaping: `\n` has corrupted files before. (Python is fine for editing `.tres`/`.tscn`/`.md` data, but check line endings.)
- Obstacles must be children of `Map/Obstacles` (or of a plain `Node2D` inside it, such as a zone chunk). Groups `blocks_vision` and `blocks_bullets` set what they block.
- Do not run `dotnet build` while Godot is running: Godot locks the DLL (it has worked anyway while the editor was open, but a failed build with a DLL lock error means close Godot).
- Check `git diff` of `scenes/Main.tscn` before committing: the user's editor can save stray changes (an accidental `Main` node offset once shifted all mouse input).
- Tests and playtests: see "Testing" below. Do not run windowed tests unless the user asks. Only stop processes you started.

## Git and builds
- Commit locally when a piece of work is done. Commit trailer: `Co-Authored-By: Claude Sonnet 5.5 <noreply@anthropic.com>`.
- Push when the user asks (or for a milestone). Remote `https://github.com/Simpneel/Battleplan.git`, branch `main`.
- Never commit `.godot/` or builds. Commit email is already configured (GitHub noreply).
- Builds only when the user asks (never offer them): export (see Commands) into `../Battleplan_builds/Battleplan_playtest/`, update `README_PLAYTEST.txt` there if the controls changed, zip to `../Battleplan_builds/Battleplan_playtest.zip` (PowerShell `Compress-Archive`). The build made at the end of the 2026-12-17 session matches `main` at `247b593`; its README does not mention the enemy reserves.

## Testing and playtesting (what worked, what it costs)
- There are no committed tests. Gameplay checks are headless runs of the real scene driven by a temporary C# probe node, deleted afterwards (do not commit probes).
  - Pattern: a GDScript file run with `$G --headless --path . -s probe.gd` that calls `change_scene_to_file("res://scenes/Main.tscn")`, waits 3 frames, takes the last root child (`Main`), calls `StartBattle()` and adds a probe `Node` whose script is `res://scripts/<Probe>.cs` with a `GameMain` property. Keep the `.gd` in the scratchpad, the `.cs` probe in `scripts/` (delete it and its `.uid` after).
  - The probe can call private `SelectionManager` methods by reflection (`GiveOrder`, `ApplyPendingOrder`, `IssuePointOrder`, `_pending`) and read `Soldier.All`, `main.Zones`, `Combat.CountAlive(bool enemySide)`, `main.BattleTime`, `main.BattleWinner`.
  - Headless input injection does not select soldiers; use the probe to add soldiers to `SelectionManager.Selected`.
  - `-- --log-console` after the script prints the game log (13 ms per line).
- Cost: a full battle takes 4-10 minutes of real time (30 Hz). Run at most 3 in parallel, cap simulated time (for example 420 s, stop with `GetTree().Quit()`), wrap every run in `timeout`, and tell the user the cost up front. A battle with no winner (stalemate) never ends by itself. Do not stack ten sweep rounds.
- A Godot test script that errors in an `await` chain never quits: always use `timeout <seconds>`, and kill only the `Godot_*` processes you started.
- Results vary by about plus or minus 5 soldiers between runs; do not read small differences as real.

## How the game works
Main.tscn is the whole battle. Scripts in `scripts/`:
- `Main`: spawns the player's army (`PlayerSoldiers` 50 at `PlayerSpawnMeters`, class pattern per 15: 10 rifle, 3 MG, 2 medic), has `MissionRunner` spawn the enemy squads, runs the tick, decides the winner (`BattleWinner`, `EndReason`). Starts paused (planning) until Start. Static state reset on every battle start (in `_Ready`): `Combat.Reset`, `SquadBrain.Reset`, `EnemyStrategy.Reset`, `PathQueue.Reset`, `GameLog.Reset`.
- `Combat` (static): all soldier behaviour. `Soldier`: data, walking, drawing. `UnitIndex`: per-tick spatial grid. `UnitClass`/`UnitClassStats`: class enum, behaviour enum, stats loaded from `.tres`.
- `Map`: per-cell walk/sight/bullet blocking, A* pathing, raycast, line of sight, cover modifier. `PathQueue`: spreads route searches over ticks. `Objective`: one capture zone (the scene has four under the `Zones` node; `Main.Zones` lists them). `Fog`: player's fog of war. `Bullets`: drawn tracers.
- Enemy AI files: `MissionScript`/`SquadSpec`/`MissionRunner`/`AiRules` (layer 1), `EnemyStrategy` (strategy above squads), `Squad`/`SquadBrain` (layer 2), `BehaviorTree`/`SoldierTree`/`CoverSearch` (layer 3).
- Player input and UI: `SelectionManager` (mouse, keys, orders, formations; 675 lines, due for a split), `PlayerOrder` (one order, used for the queue), `CameraController`, `Hud`, `GameLog`.
- Log (`GameLog`, side panel keeps the last 300 lines): deaths and medic healing are not logged one by one but added up and written as one `Losses:` line every 5 s (deaths by class, survivors, HP healed), only if someone died. The same message twice within 4 s is shown once. Other lines: battle start/end, zone changes, reinforcements, enemy squad arrivals, `AI <squad>: <order change>` and `wiped out`, player orders. AI and loss lines ignore fog (debug information).

Units: 16 px = 1 m. Map 2400x5600 px (150 wide x 350 tall m; `Map.SizeCells` and `CameraController.MapRect` in the scene must match). Pathing and sight use 1 m cells. Data files use metres; code converts to px.

Tick: 30/s. Order each tick:
1. Main: remember positions, `UnitIndex.Snapshot`, `Soldier.SeparateAll`, then (while no winner) `Combat.Tick` (enemy soldiers run `SoldierTree` on their sense turn), `PayCaptureBonuses`, `MissionRunner.Tick` (spawn due squads), `SquadBrain.Tick` (thinks once a second), `EnemyStrategy.Tick` (once a second), `PathQueue.Process` (6 ms budget).
2. Each Objective counts soldiers in its zone, updates capture.
3. Each soldier walks along its path.
`Camera`, `Selection`, `HUD`, `Fog` nodes have process mode Always so they work while paused.

## Combat
- Every 6 ticks (staggered): sense. Spot (any opponent within its vision with line of sight marks me spotted; spotted lasts 12 ticks and lets the whole enemy side shoot me). Choose target (nearest spotted enemy; prefer one in range with no bullet-blocking cover). Decide movement.
- The spotting search radius is the longest vision of any class, read from the unit data (`Combat.MaxVisionPx`; it used to be hard-coded to 20 m).
- Every tick: if standing still with a living in-range target, count down fire timer. On fire: launch tracer; if the ray is not blocked by cover, roll hit chance = accuracy x cover modifier x action modifier (`Combat.ActionModifier`: Hold, dug in, moving Rush, moving Advance); a dug-in shooter has its own chance x1.15; a hit subtracts `BulletDamage` (5) from the target's own `Health` (100 max). Health 0 means dead immediately.
- Soldiers never shoot while walking.
- Medics: every 10 s each medic heals the most wounded living ally by 4 HP.
- Squad health = sum of living soldiers' Health as % of starting total. `Main.RecalculatePools` stores it as `FriendlyPool`/`EnemyPool`, updated at the end of `Combat.Tick`.
- Cover (multiplies chance to be hit): within 2.5 m and 60 degrees toward the shooter, full cover (stops bullets) x0.25, light cover (blocks sight only) x0.5. Cover directly on the line of fire blocks the shot.
- Vision 22 m (medic 17.6 m) is shorter than weapon range (rifle 35, MG 45, medic 20). Fog hides unspotted enemies.

## Player controls and orders
Numbers are in `data/battle_rules.tres` group "Player stances". Design: `docs/superpowers/specs/2026-12-16-player-stances-and-orders-design.md`.
- Stances (keys): 1 Defend (steps to the best cover within 6 m via `CoverSearch.FindHoldSpot`, never chases; standing still 3 s makes it dug in: enemies hit x0.65), 2 Advance (hit x0.85 while moving; walks to its goal point, or the nearest spotted enemy, in bounds: while a soldier has a clear shot, half the soldiers by serial parity move for 3 s while the other half shoot, then swap; reaching an attack-move goal switches to Fire at will, a fall-back goal to Defend), 3 Rush (`Behavior.Attack`: +20% speed, closes to 12 m, hit x1.4 while moving; with nobody spotted it runs toward the nearest zone it does not hold), 4 Capture (walk to own side's spot in the nearest zone it does not hold, shoot), S Fire at will (stand and shoot). `Behavior.Hold` is enemy-AI only.
- Point orders: press A (attack-move), R (fall back, +15% speed) or F (flank: arc waypoint half way, 0.35x distance sideways, then attack-move to the same formation rank and file so paths do not cross; Alt flips side), then left-click the point (Esc or right-click cancels).
- Q/W/E select all riflemen/machine gunners/medics (Shift adds). Left click/drag selects; Shift adds. F3 debug view.
- Right-click ground = one-off move (cancels Attack/Capture): the group walks in a staggered formation facing its direction of travel (`SelectionManager.MoveFormationSlots`: a line for 5 or fewer soldiers, a wide block up to 20, a deeper block above; 2 m apart) at the pace of its slowest soldier (`Soldier.GroupSpeedPx`, cleared when the walk ends). Spawning and AI squads use the square `FormationSlots`. Right-click enemy = attack that enemy. Either right click shows a shrinking ring (green move, red attack). Selected soldiers show only a white ring. Walk speed: rifle/medic 3.45 m/s, MG 2.76 m/s.
- Orders: the latest command wins. A key or right-click replaces what the soldier was doing, including a walk to a clicked spot (`Soldier.ExecuteOrder`). With Shift held the command is queued (`Soldier.OrderQueue`, a list of `PlayerOrder`) and starts when the current one ends: a walk ends on arrival, Attack on one named enemy when it dies, Advance with a goal on arrival, Capture when the zone it started on is ours (`Combat.OrderInProgress`). Fire at will, Defend, plain Rush never end, so a Shift command after them starts at once. An unqueued command clears the queue. Queued orders start on the soldier's sense turn (up to 0.2 s late), and not while the game is paused.
- Menus (style "pixel terminal", chosen 2026-12-17): the project starts on `scenes/MainMenu.tscn` (`MainMenu`: New campaign with a map list, Settings, Quit; no Continue because there is no save system). Esc in a battle opens `PauseMenu` (Resume, Settings, Retreat, Main menu; created by `Main._Ready`; Esc first cancels a waiting A/R/F order). It pauses the tree and restores the earlier pause state on close. Looks come from `PixelTheme` (monospace system font, no pixel font file yet); options in `GameSettings` (fullscreen, camera speed, saved to `user://settings.cfg`) edited through `SettingsPanel`. The in-battle HUD and start/results panels use the same look (one shared scene, `assets/hud/Hud.tscn`, instanced as the `HUD` node of every map; its script is `scripts/Hud.cs`; colours and boxes are in that scene, font and buttons via `Hud.ApplyPixelTheme`; the start text lists the map's zones and bonuses from its `Zones` node, so a new map needs no HUD edits: instance the scene and name the node `HUD`); the pause menu hides the HUD while open. Menu widgets are built in code. To add a map, add it to the two arrays in `MainMenu`. Not checked on screen yet (headless wiring test only); no audio, so no volume option.
- Side panel: controls text, SELECTION (class counts, stance counts, or one soldier's details), ORDERS (first selected soldier with the longest queue: current order, then "- " lines for queued ones; a "waiting for a click" line while A/R/F is pending), LOG. A start panel shows before Start.

## Movement
No node map. `Map` builds one Godot `AStarGrid2D` of 1 m cells at startup from `Map/Obstacles` plus water tiles of `Ground` (tile 3,0). Cells touching an obstacle cost 3x so routes keep off walls. `Soldier.MoveTo` only records the goal and joins `PathQueue` (soldier counts as moving, stands still, until its route is ready); `Map.FindPath` then cuts straight-line shortcuts (`HasWalkLine`, 6 px side margin) so soldiers walk straight and turn only at corners. Player right-click orders are served first; while paused (planning) they are computed at once. An AI soldier whose goal is unreachable does not search for it again for 5 s. Measured on a scratch grid (4% scattered blocks, long walls): average route 2.5 ms on 150x350 m, 18 ms on 500x500 m (worst 74 ms), unreachable goal 12 ms / 68 ms. Moving soldiers still do not avoid each other (only standing ones are pushed apart).

Blocking: building/wall block walk, sight, bullets. Boulder/sandbags block walk, bullets. Tree/bush block walk, sight. Water blocks walk only.

## Win, lose, capture
Win: hold every capture zone at the same time (captured = progress reached 100%, no hold timer), or kill all enemies (and no squad still pending). Lose: all friendlies dead, or retreat. There is no time limit and no stalemate rule (a battle where nobody sees anybody never ends). Capture rules per zone: the dominant side is the one building progress; on a neutral zone the side with more soldiers inside becomes dominant. Progress 0 to 100% takes 30 s with only the dominant side inside; paused when both sides are inside and the dominant side is not outnumbered; drains at the same rate when outnumbered (a held zone is then lost; at 0 the other side becomes dominant); empty and unfinished falls 1%/s; empty and captured stays captured. The first time the player captures a zone with `BonusTroops` set, `BonusTroops` soldiers (`BonusMedics` of them medics, the rest riflemen; 8 and 2 for Camp and Fort) arrive on the player's side of it (and join the starting HP total). Those bonus soldiers start on Fire at will and stand there unless ordered.

## Map
`scenes/Main.tscn`, attack map, greybox: the player starts at the bottom (75, 330 m) with 50 soldiers and fights upward through four zones of radius 10 m, about 65 m apart: Camp (60, 255 m, +8 troops, sandbag lanes), Fort (90, 190 m, +8, ruined village), Moat (60, 125 m, moat and bridges), Keep (75, 60 m, walled compound). Blockages: river with two fords at y 288-296 m, long wall with two 10 m gates at y 223 m, river with a bridge and a ford at y 96-104 m. `Ground` tiles hold the water (tile 3,0) and dirt crossings (2,0).
- Each zone area is a saved scene in `scenes/zones/` (`ZoneSandbagLanes`, `ZoneVillage`, `ZoneMoat`, `ZoneCompound`), reusable on other maps: origin = zone centre, +y = south (toward the player), only obstacles (no `Objective`: add the zone node under `Zones` at the same position). Drop one under `Map/Obstacles`; `Map` searches plain `Node2D` children for obstacles. Spare zone areas, not yet placed in `Main.tscn`: `ZoneRuins`, `ZoneForest`, `ZoneFarm`, `ZoneRoadblock`, `ZoneQuarry` (cover is 2 m thick, walls 2 m, towers 4 m). Each keeps the strip just south of the zone circle (x -12..12 m, y 10..15 m; the moat ring starts at 17.5 m, the compound wall at y 17) free for the enemy spawn blocks.
- Moat water is blue `ColorRect`s without groups (blocks walking only, not bullets). Buildings and walls are `ColorRect` greyboxes; boulders, trees and bushes are scattered sprites. The scene was generated once by a script; edit it in Godot from now on. `Zone` order in the scene is the order `Main.Zones` uses (and `SquadSpec.ZoneIndex`).

Second map: `scenes/Crossroads.tscn` (200x200 m, player at (100,185), zones Farm, Roadblock, Quarry, Ruins, forest scenery, river with two fords at y 168-176; mission `data/missions/crossroads.tres`, 99 enemies). Generated once by a script, edit in Godot. Open it with F6; the project's main scene is still `Main.tscn`. Only a 90 s headless smoke run so far, no balance testing.

## Enemy AI (no commander unit; no hit bonuses or penalties for flanking, by decision)
Layers: mission script, strategy, squad brain, soldier tree. The AI only uses information the player's fog would allow (spotted soldiers). `Main.EnemyAiEnabled = false` switches it off (enemies then stand and shoot).
- **Mission** (`data/missions/attack.tres`, edit in the Inspector; `SquadSpec`: class counts, spawn point and delay in metres, first order, target, rally point, hold area radius, ambush trigger distance, flank route and partner name, `IsReserve`). `MissionRunner` spawns them; delayed squads make waves; the enemy is only "wiped out" when none are pending. Default mission: 99 enemies in 13 squads.
  - 80 in 8 zone squads, 20 per zone, spawned just outside the south (player-facing) edge of their zone circle (11 to 15 m from its centre, so every zone starts neutral): a Hold garrison (8R 2MG 1Med) to the south-west and an Ambush squad (7R 1MG 1Med) to the south-east, 3 m hold area (medics stand `MedicBehindMeters` = 3 m behind their squad so they stay out of the circle).
  - Rally points are at the next zone north (Camp squads fall back to the Fort area, Fort to the Moat, Moat to the Keep, Keep stays north of itself), so retreating squads reinforce the next defence.
  - 3 reserve squads of 5 (Reserve A at (75,160), B at (80,90), C at (75,25) m) wait in Hold more than 25 m from any zone; 2 waves of 2 riflemen at 90 s and 180 s spawn at the north edge, also `IsReserve`.
  - `SquadSpec.ZoneIndex` picks the zone an Assault squad goes for.
- **Strategy** `EnemyStrategy` (once a second after `SquadBrain.Tick`; design `docs/superpowers/specs/2026-12-17-enemy-strategy-design.md`; numbers in `data/ai_rules.tres` group Strategy): per zone it compares spotted player soldiers within 30 m ("pressure", the biggest count of the last 6 s) with enemy soldiers there ("defence"; squads already sent but not yet arrived count too). While pressure minus defence reaches 6 it sends the nearest waiting reserve (`Squad.IsReserve`, not yet `Committed`) to that zone: Assault, or Flank to a point 22 m beside the fighting squad's contacts if its defenders have been engaged for 8 s. Waiting reserves retake a zone the player has held 20 s when they are 1.2x the player soldiers near it. Uses `SquadBrain.Command` to switch orders.
- **Squad brain** `SquadBrain` (rules and thresholds in `data/ai_rules.tres`; a harder difficulty is another copy of that file; pick it with `Main.AiRulesFile`, and another mission with `Main.MissionFile`, in the Inspector): once a second per squad it computes Strength (HP share), Contacts (spotted player soldiers within 45 m) and how many members have a clear shot, then applies switching rules. Orders: Assault, Hold, Flank, Ambush, FallBack, Reinforce. Orders last at least 5 s except Flank-waiting and Ambush-release.
  - Zone contest (`TryContestZone`): a Hold/Ambush squad whose area is within 25 m of a zone its side does not hold assaults that zone once a spotted enemy has stood in or 3 m beside the circle for 2 s (log `defending <zone>`), and goes back to Hold when its side holds it. Last-stand squads do not contest.
  - Switches: Assault/Ambush/Flank fall back below 40% strength or after losing 30% (flank 20%) in 10 s; Hold falls back below 30%; a squad that already fell back makes a last stand (Hold at the rally point, never retreats again); Assault becomes Hold when the zone is held or the target point reached; Hold counter-attacks when few contacts stay close for 10 s; Hold/Assault squads that are not fighting reinforce a squad that asked for help (contacts over 2x its size, or strength under 50% while fighting); Ambush opens fire when a spotted enemy is inside the trigger distance or a member is spotted; Flank waits for its partner, walks the route, then assaults. Switches are logged as `AI <squad>: A -> B (reason)`.
- **Soldier tree** `SoldierTree` (own C# behaviour tree: `BtSelector`, `BtSequence`, leaf classes; one shared stateless tree, soldier state on `Soldier` and `Squad`): runs on each enemy soldier's sense turn. Priority: FallBack (bounding), Medic (stands behind squad), Flank (walk route, no stopping), clear shot (stand and fire), Assault (reposition via `CoverSearch` if target blocked, else advance), Hold/Ambush (go to chosen cover spot), Reinforce, stand. It only chooses stand/walk and where; `Combat` still does targeting and shooting. Hold/Ambush squads use `Behavior.Hold`. Ambush uses `Soldier.HoldFire`.
- Difficulty target (user, 2026-12-17), default file: pressing 4 on everyone and doing nothing else must not win; using the Camp/Fort bonus troops too must be barely winnable. Measured (3 headless runs per case, 420 s cap, before the 20 m to 22 m spotting fix): press-4-only never won (6-15 soldiers left, holding two zones); with bonus troops also on Capture it never won either but got close (Keep 34-50%, 3-10 of ours vs 22-26 enemies). Not re-measured since the spotting fix, and a human using stances should do better than the scripted stand-in. Treat the numbers as first guesses.
- Not done: some small tuning numbers (6 m, 10 m, 1.5 s search) are still in code; Reinforce has no timeout; unreachable goals re-path at 5 Hz; enemy HP % drops when a wave spawns.
- Known gap: when both sides are inside a zone but beyond each other's vision, neither sees the other and the fight stalls (nothing makes squads probe, and there is no time limit).

Not built: suppression, smoke, flanking bonuses, abilities (sprint, deploy, smoke), hit effects, per-soldier or on-map order indicators, player squads and control groups, AI adaptation, leader/commander units, defend missions.

## Layout and misc facts
- Friendly army spawns in a square block 1.5 m apart at `PlayerSpawnMeters`; each enemy squad spawns in a block at its `SpawnMeters`.
- Window 1600x900, stretch mode `canvas_items`, aspect `expand`. Right 360 px is the side panel. Physics rate is 30 ticks/s (`project.godot`).
- The root `Main` node must stay at position (0, 0); any offset shifts drawn markers against the mouse.
- Fog: one pixel per metre image over the map, redrawn 5x/s from friendly soldiers' vision (cached per cell, max 24 new views per redraw). It is only the visual overlay; which enemies are shown is decided by `Combat` spotting.
- Capture spots (`Objective.SpotFor`): 40 per side on a golden-angle spiral in that side's half of the zone (toward the player's start for the player), chosen by `serial % 40`. `Main.NearestZoneToTake` picks the zone for Capture and for Rush with no target.
- `Combat.Tick` runs only while no winner exists. `UnitIndex` is a snapshot from the start of the tick, so a soldier killed this tick still counts in that tick's zone count and in `Units`; `Combat.Act` skips dead shooters.
- Quirks (not fixed): if both sides hit 0 in the same tick the friendly side wins (enemy checked first). `Soldier._nextSerial` is static and never reset. The pool is stored (not computed on read): kill soldiers, then call `RecalculatePools`. Dead soldiers stay in the scene tree as faded markers forever.

## Open work (from `docs/reassessment-2026-12-17.md`, ranked)
1. Stalemate rule (needs the user's decision: time limit, or squads that probe).
2. Merge `Behavior.Hold` into `Defend` (the AI uses Defend with the dug-in rule).
3. Shared helper for "walk to my spot in the nearest zone I do not hold" (written 3 times) and one shared bounding routine and setting (`BattleRules.BoundSeconds` and `AiRules.BoundSeconds`).
4. Compute the winner once per tick (`Main.BattleWinner`/`EndReason` repeat conditions and `BattleWinner` is recomputed many times per tick); one `ResetAll` for static state.
5. Split `SelectionManager` (formations to `Formations.cs`, point orders to `PointOrders.cs`) and group `Soldier`'s ~35 public fields (player orders, AI, target state).
6. Tidy: `GameLog` naming helpers to a `Names` class, `CondOrder` two-argument API, `Objective._Ready` finding Main with `GetParent().GetParent<Main>()`, free dead soldier nodes, stale comments (`MissionScript` names `skirmish.tres`; comments mention deleted `SelfCheck`; `Combat` header predates stances; "Set behaviours" wording in Hud/GameLog), controls text duplicated in `Main.tscn`, start panel, README and `SelectionManager` header.
7. Scale: `SquadBrain.UpdateStats` and `EnemyStrategy.Think` loop over all soldiers; use `UnitIndex.Near` at 300+ per side (the user wants enemy soldiers "localized" later to cut cost per tick).
8. Balance: re-measure the difficulty target after the spotting fix; Advance is only about as good as plain Capture; Defend has little use until the enemy attacks.

## Commands (Git Bash)
`G=/c/Users/sethi/Godot/Godot_v4.7.2-stable_mono_win64/Godot_v4.7.2-stable_mono_win64_console.exe`
- Build: `dotnet build`
- Game log reaches the console only with `-- --log-console` (about 13 ms per printed line).
- Export: `$G --headless --path . --export-debug "Windows Desktop" ../Battleplan_builds/Battleplan_playtest/Battleplan.exe`, then update `README_PLAYTEST.txt`, then zip. Builds live in `../Battleplan_builds/`, outside the repo.
