# Battleplan — notes for Claude Code sessions

A 2D top-down tactical RTS prototype in **Godot 4.7.2 (.NET) with C#**. Read `ARCHITECTURE.md` (how the code
works) and `DESIGN_DECISIONS.md` (the agreed game rules; overrides the Master GDD) before changing anything.

## Team and code style
- The programming lead is the only programmer of eight; everyone else is **new to coding** and learns from this
  codebase. Write all C# for beginners: a "what this file does" header per file, plain `if`/`switch`, explicit
  types, descriptive names, methods split by job, no LINQ / lambdas / pattern matching / switch expressions /
  nullable markers (`<Nullable>disable</Nullable>`).
- **Never trade measured performance for simplicity** — explain it instead with a `Performance:` comment.
  Speed-critical: `UnitIndex` grid, `Map.Raycast`, `Fog` view cache, `Soldier.SeparateAll`, batched `Bullets`,
  opt-in console log (`GameLog`). Game rules use `SimPos`, never `Position`.
- Keep `ARCHITECTURE.md` and `DESIGN_DECISIONS.md` in sync with changes.
- Tuning numbers belong in data files the team edits in the Inspector, not in code: unit stats in
  `data/units/*.tres`, battle rules (zone, healing, cover, Hold) in `data/battle_rules.tres`.

## Git
- Commit locally when work is done; **push only for major changes** (a milestone or a new system), or when asked.
- Commits use the user's GitHub noreply email (already set in git config). Never commit `.godot/` or builds.

## Tools and commands (Windows, Git Bash paths)
- Godot console: `/c/Users/sethi/Godot/Godot_v4.7.2-stable_mono_win64/Godot_v4.7.2-stable_mono_win64_console.exe`
- Build C#: `dotnet build`
- Self-check (runs at every debug start): `<godot> --headless --path . --quit-after 30 -- --log-console`
  → look for "Self-check passed".
- Tests in `tests/` (see each file's header for what a pass looks like; excluded from exports):
  - `<godot> --headless --path . --fixed-fps 60 --script res://tests/scripted_battles.gd` — 3 seeded 5-minute
    battles with invariant checks (~5 min). Seeded: a refactor must leave the "battle N" lines matching
    `tests/scripted_battles_baseline.txt`. Re-record that file after an intended gameplay or tuning change.
  - `<godot> --path . --fixed-fps 60 --script res://tests/ui_flow.gd` — start/retreat/results/play again (needs a window).
  - `<godot> --headless --path . --fixed-fps 60 --script res://tests/zone_victory.gd` — capture and 60 s hold.
  - `<godot> --headless --path . --script res://tests/front_of_cover.gd` — sight lines in front of cover.
- Stress test (300 vs 300): `<godot> --headless --path . --max-fps 0 -- --stress=batched` (or `=none`).
  Prints `STRESS ... simTick=... fogRedraw ...`. Window runs are capped at 60 fps by the driver; use headless for numbers.
- The game log only prints to the console with `-- --log-console` (printing costs ~13 ms per line).
- Export: `<godot> --headless --path . --export-debug "Windows Desktop" ../Battleplan_builds/Battleplan_playtest/Battleplan.exe`
  then add `README_PLAYTEST.txt` and zip. Builds live in `../Battleplan_builds/`, outside the repo.

## Gotchas
- Write C# with the editor tool, not via Python/heredoc string escaping (`\n` has broken files before).
- Running Godot locks the built DLL; don't `dotnet build` while a test is running.
- New obstacles must be children of `Map/Obstacles`; groups `blocks_vision` / `blocks_bullets` decide what they block.
