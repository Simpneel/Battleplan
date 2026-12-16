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
  Speed-critical code: `UnitIndex` grid, `Map.Raycast`, `Fog` view cache, `Soldier.SeparateAll`, batched `Bullets`, opt-in `GameLog` console echo.
- Game rules read `Soldier.SimPos` (30 Hz truth). `Position` is render-only, interpolated.
- Tuning numbers go in data files, not code: `data/units/*.tres` (per class: health, speed, vision, range, accuracy, damage, fire rate), `data/battle_rules.tres` (zone, healing, cover, Hold).
- Edit C# with Edit/Write tools. Never write C# through Python or heredoc string escaping: `\n` has corrupted files before.
- Obstacles must be children of `Map/Obstacles`. Groups `blocks_vision` and `blocks_bullets` set what they block.
- Do not run `dotnet build` while Godot is running: Godot locks the DLL.

## Git
- Commit locally when a piece of work is done.
- Push only for a milestone or new system, or when the user asks.
- Never commit `.godot/` or builds. Commit email is already configured (GitHub noreply).

## How the game works
Main.tscn is the whole battle. Scripts in `scripts/`:
- `Main`: spawns the player's 15 (10 rifle, 3 MG, 2 medic) and has `MissionRunner` spawn the enemy squads, runs the tick, decides the winner. Starts paused (planning) until Start. Static state reset on every battle start: `Combat.Reset`, `SquadBrain.Reset`.
- `Combat` (static): all soldier behaviour. `Soldier`: data, walking, drawing. `UnitIndex`: per-tick spatial grid. `UnitClass`/`UnitClassStats`: class enum, behaviours, stats loaded from `.tres`.
- `Map`: per-cell walk/sight/bullet blocking, A* pathing, raycast, line of sight, cover modifier. `Objective`: capture zone. `Fog`: player's fog of war. `Bullets`: drawn tracers.
- Enemy AI files: `MissionScript`/`SquadSpec`/`MissionRunner`/`AiRules` (layer 1), `Squad`/`SquadBrain` (layer 2), `BehaviorTree`/`SoldierTree`/`CoverSearch` (layer 3).
- `SelectionManager`, `CameraController`, `Hud`, `GameLog`: input and UI. `SelfCheck`, `StressTest`: tests built into the game.

Units: 16 px = 1 m. Map 1600x1600 px (100x100 m). Pathing and sight use 1 m cells. Data files use metres; code converts to px.

Tick: 30/s. Order each tick:
1. Main: remember positions, `UnitIndex.Snapshot`, `Soldier.SeparateAll`, `Combat.Tick` (enemy soldiers run `SoldierTree` on their sense turn), `MissionRunner.Tick` (spawn due squads), `SquadBrain.Tick` (thinks once a second).
2. Objective counts soldiers in zone, updates capture.
3. Each soldier walks along its path.
`Camera`, `Selection`, `HUD`, `Fog` nodes have process mode Always so they work while paused.

Combat (per soldier):
- Every 6 ticks (staggered): sense. Spot (any opponent within its vision with line of sight marks me spotted; spotted lasts 12 ticks and lets the whole enemy side shoot me). Choose target (nearest spotted enemy; prefer one in range with no bullet-blocking cover). Decide movement.
- Every tick: if standing still with a living in-range target, count down fire timer. On fire: launch tracer; if the ray is not blocked by cover, roll hit chance = accuracy x cover modifier x Hold modifier; a hit subtracts `BulletDamage` (5) from the target's own `Health` (100 max). Health 0 means dead immediately.
- Soldiers never shoot while walking.
- Medics: every 10 s each medic heals the most wounded living ally by 4 HP.
- Squad health = sum of living soldiers' Health as % of starting total. `Main.RecalculatePools` stores it as `FriendlyPool`/`EnemyPool`, updated at the end of `Combat.Tick`.

Behaviours (keys 1-4): FireAtWill (stay, shoot), Hold (same, hit x0.8 while still), Attack (walk toward a target until clear shot, looks 60 m), Capture (walk to own side's spot in zone, shoot). Right-click ground = one-off move (cancels Attack/Capture). Right-click enemy = attack that enemy.

Cover (multiplies chance to be hit): within 2.5 m and 60 degrees toward the shooter, full cover (stops bullets) x0.25, light cover (blocks sight only) x0.5. Cover directly on the line of fire blocks the shot.

Blocking: building/wall block walk, sight, bullets. Boulder/sandbags block walk, bullets. Tree/bush block walk, sight. Water blocks walk only.

Vision 20 m (medic 16 m) is shorter than weapon range (rifle 35, MG 45, medic 20). Fog hides unspotted enemies.

Win: hold the captured zone 60 s (timer runs only while no opponent of the holder is inside), or kill all enemies. Lose: enemy holds zone, all friendlies dead, or retreat. Zone: circle radius 28.2 m centred at (864, 800) px (near map centre). The dominant side is the one building progress; on a neutral zone the side with more soldiers inside becomes dominant. Progress 0 to 100% takes 30 s with only the dominant side inside; paused when both sides are inside and the dominant side is not outnumbered; drains at the same rate when outnumbered (a held zone is then lost and the hold timer resets; at 0 the other side becomes dominant); empty and unfinished falls 1%/s; empty and captured stays captured.

Enemy AI (no commander unit; no hit bonuses or penalties for flanking, by decision):
- Layer 1 `MissionScript` (`data/missions/skirmish.tres`, edit in the Inspector): list of `SquadSpec` (class counts, spawn point and delay in metres, first order, target, rally point, hold area radius, ambush trigger distance, flank route and partner name). `MissionRunner` spawns them; delayed squads make waves; the enemy is only "wiped out" when none are pending. Default mission: Alpha (4R 1MG) assaults the zone, Bravo (3R 1MG 1Med) flanks via a route once Alpha has fought 10 s, Charlie (3R 1MG 1Med) holds an area on the enemy side of the zone.
- Layer 2 `SquadBrain` (rules and thresholds in `data/ai_rules.tres`; a harder difficulty is another copy of that file): once a second per squad it computes Strength (HP share), Contacts (spotted player soldiers within 45 m) and how many members have a clear shot, then applies switching rules. Orders: Assault, Hold, Flank, Ambush, FallBack, Reinforce. Orders last at least 5 s except Flank-waiting and Ambush-release. Switches: Assault/Ambush/Flank fall back below 40% strength or after losing 30% (flank 20%) in 10 s; Hold falls back below 30%; a squad that already fell back makes a last stand (Hold at the rally point, never retreats again); Assault becomes Hold when the zone is held or the target point reached; Hold counter-attacks when few contacts stay close for 10 s; Hold/Assault squads that are not fighting reinforce a squad that asked for help (contacts over 2x its size, or strength under 50% while fighting); Ambush opens fire when a spotted enemy is inside the trigger distance or a member is spotted; Flank waits for its partner, walks the route, then assaults. Switches are logged as `AI <squad>: A -> B (reason)`.
- Layer 3 `SoldierTree` (own C# behaviour tree: `BtSelector`, `BtSequence`, leaf classes; one shared stateless tree, soldier state on `Soldier` and `Squad`): runs on each enemy soldier's sense turn. Priority: FallBack (bounding), Medic (stands 8 m behind squad), Flank (walk route, no stopping), clear shot (stand and fire), Assault (reposition via `CoverSearch` if target blocked, else advance), Hold/Ambush (go to chosen cover spot), Reinforce, stand. It only chooses stand/walk and where; `Combat` still does targeting and shooting. Hold/Ambush squads use `Behavior.Hold`. Ambush uses `Soldier.HoldFire`.
- AI only uses information the player's fog would allow for contacts (spotted soldiers). Tests switch the AI off with `Main.EnemyAiEnabled = false` (enemies then stand and shoot).
- Not done from the three layer reviews: `AiRules` and the mission path are hard-coded (`AiRules.Current`, `Main.MissionPath`), so difficulty copies cannot be selected yet; some small tuning numbers (6 m, 10 m, 1.5 s search) are still in code; Reinforce has no timeout; unreachable goals re-path at 5 Hz; enemy HP % drops when a wave spawns.
- Known gap: when both sides are inside the zone but beyond each other's 20 m vision, neither sees the other and the fight stalls (nothing makes squads probe). Orders/thresholds are first guesses, untuned.

Not built: suppression, smoke, flanking bonuses, abilities, hit effects, per-soldier order indicator, player squads, AI adaptation, leader/commander units.

Layout and misc facts:
- Friendly army spawns around (200, 1400) px, enemy around (1400, 200) px, in square blocks 1.5 m apart. Soldiers spawn alternately friendly/enemy.
- Window 1600x900. Right 360 px is the side panel (controls, selection info, log). Physics rate is 30 ticks/s (`project.godot`).
- Fog: 100x100 image over the map, redrawn 5x/s from friendly soldiers' vision (cached per cell, max 24 new views per redraw). It is only the visual overlay; which enemies are shown is decided by `Combat` spotting.
- Capture spots (`Objective.SpotFor`): 40 per side on a golden-angle spiral in that side's half of the zone, chosen by `serial % 40`.
- `Combat.Tick` runs only while no winner exists. `UnitIndex` is a snapshot from the start of the tick, so a soldier killed this tick still counts in that tick's zone count and in `Units`; `Combat.Act` skips dead shooters.
- Quirks (not fixed): if both sides hit 0 in the same tick the friendly side wins (enemy checked first). `Soldier._nextSerial` is static and never reset (it no longer affects sides: enemies come from `MissionRunner`). The pool is stored (not computed on read), so tests that need a wipe-out must kill soldiers and call `RecalculatePools`.
- A stale playtest build may exist in `../Battleplan_builds/` from before the hitscan change.

## Commands (Git Bash)
`G=/c/Users/sethi/Godot/Godot_v4.7.2-stable_mono_win64/Godot_v4.7.2-stable_mono_win64_console.exe`
- Build: `dotnet build`
- Self-check (also runs on every debug start). Pass = line "Self-check passed": `$G --headless --path . --quit-after 30 -- --log-console`
- UI flow (needs a window): `$G --path . --fixed-fps 60 --script res://tests/ui_flow.gd`
- Zone capture and 60 s hold: `$G --headless --path . --fixed-fps 60 --script res://tests/zone_victory.gd`
- Sight lines in front of cover: `$G --headless --path . --script res://tests/front_of_cover.gd`
- Enemy AI (200 s default mission, prints squad orders every 10 s and the orders each squad went through; add `-- nofallback` to let the flank run): `$G --headless --path . --fixed-fps 60 --script res://tests/enemy_ai.gd`
- A Godot test script that errors in an `await` chain never quits: wrap runs in `timeout <seconds>` and kill stray `Godot_*` processes you started.
- Each test file's header says what a pass looks like. Tests are excluded from exports.
- Stress 300 vs 300: `$G --headless --path . --max-fps 0 -- --stress=batched` (or `=none`). Prints a `STRESS ...` line. Use headless for numbers: windowed runs are capped at 60 fps.
- Game log reaches the console only with `-- --log-console` (about 13 ms per printed line).
- Export: `$G --headless --path . --export-debug "Windows Desktop" ../Battleplan_builds/Battleplan_playtest/Battleplan.exe`, then add `README_PLAYTEST.txt` and zip. Builds live in `../Battleplan_builds/`, outside the repo.
