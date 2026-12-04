# How Battleplan works — a guide for new programmers

This guide explains how the game's code is put together, in plain language. You don't need to know any
programming yet. Read it top to bottom once, then use the **"Where do I change…"** table whenever you want
to change something. Words in *italics* are explained in the [glossary](#glossary) at the end.

---

## 1. Opening and running the game

1. Install **Godot 4.7.2 — .NET version** (the normal version can't run C# code).
2. Open Godot, click **Import**, and pick the `project.godot` file in this folder.
3. Press **F5** (or the ▶ button at the top right) to play.

The game starts paused in a **planning** phase. Press **Start battle** (or Enter) to begin.

---

## 2. The folders

| Folder / file | What's inside |
|---|---|
| `scenes/Main.tscn` | The battle *scene*: the map, the objects on it, the camera and the HUD. Open it in Godot to see everything. |
| `scripts/` | All the C# code. One file per *class*; each file starts with a comment saying what it does. |
| `data/units/` | The soldier stats (`rifleman.tres`, `machine_gunner.tres`, `medic.tres`). **Change numbers here, not in code.** |
| `data/battle_rules.tres` | The battle rules: capture zone size and timings, healing, cover and Hold modifiers. Also edited in the Inspector. |
| `assets/` | Art: map tiles, trees, boulders, bullet sprites. |
| `DESIGN_DECISIONS.md` | Every game-design rule we agreed on (what the code is supposed to do). |
| `ARCHITECTURE.md` | This guide (how the code does it). |

---

## 3. The big picture

The battle is one scene, `Main.tscn`. In Godot's **Scene** panel it looks like this (each line is a *node*;
the script that controls it is in brackets):

```
Main                [Main.cs]            runs the battle: spawns soldiers, runs the game clock, decides who won
├─ Ground                                the grass/road/water tiles you paint on
├─ Objective        [Objective.cs]       the capture zone in the middle
├─ Map              [Map.cs]             knows where soldiers can walk, see and shoot
│  └─ Obstacles                          every building, wall, sandbag, boulder and tree
├─ Soldiers                              empty at the start — Main.cs adds the soldiers here [Soldier.cs]
├─ Bullets          [Bullets.cs]         draws all the flying bullets
├─ Fog              [Fog.cs]             darkens what your soldiers can't see
├─ EnemyCommander   [EnemyCommander.cs]  the enemy AI's "brain"
├─ Selection        [SelectionManager.cs] mouse clicks, selection box, keys 1-4
├─ Camera           [CameraController.cs] zoom and panning
└─ HUD              [Hud.cs]             all text and buttons on screen
```

Some code has no node of its own. These are helpers that other scripts call:

| File | What it is |
|---|---|
| `Combat.cs` | All soldier behaviour and shooting. Called by `Main.cs` every tick. |
| `UnitIndex.cs` | A fast "who is near this point?" lookup, rebuilt every tick. |
| `UnitClass.cs` | The list of soldier classes and behaviours, and loading their stats. |
| `UnitClassStats.cs` | Describes what a `.tres` stats file contains. |
| `BattleRules.cs` | Describes what `data/battle_rules.tres` contains, and loads it (`BattleRules.Current`). |
| `GameLog.cs` | Writes lines into the log in the side panel. |
| `SelfCheck.cs` | Tests the game runs on itself at startup (see section 8). |
| `StressTest.cs` | A big 300-vs-300 battle for measuring speed (see section 8). |

---

## 4. The game clock (ticks)

The game does its thinking on a fixed clock: **30 ticks per second**, no matter how fast your computer
draws the screen. One tick goes like this:

```
Main._PhysicsProcess                       (Main.cs)
  1. Remember everyone's position           Soldier.BeginTick
  2. Take a snapshot of all soldiers        UnitIndex.Snapshot
  3. Push standing soldiers apart           Soldier.SeparateAll
  4. Soldiers look around, decide, shoot    Combat.Tick
       - each soldier "senses" 5x a second: who can I see? who do I shoot? where do I walk?
       - every tick: shoot at the chosen target (drains the other side's HP pool)
       - medics heal every 10 s, soldiers die when the pool drops
Soldier._PhysicsProcess (each soldier)      walk a little further along its path
Objective._PhysicsProcess                   count soldiers in the zone, update capture progress
EnemyCommander._PhysicsProcess              2x a second: give enemy soldiers new behaviours
```

Between ticks, the screen is redrawn as often as your computer can (60+ times a second). To make movement
look smooth, each soldier is drawn sliding between where it was last tick and where it is now.
That's why a soldier has **two positions**:

- `SimPos` — where the soldier really is. **All game rules use this.**
- `Position` — where it's drawn on screen this frame (a smooth in-between). Only for looks.

---

## 5. Measurements

- The map is measured in **pixels**. **16 pixels = 1 metre.**
- The map is 1600 × 1600 pixels = 100 × 100 metres.
- For walking, seeing and shooting, the map is divided into a grid of **1 m × 1 m cells** (100 × 100 cells).
- Stats files use **metres**; the code converts them to pixels when it loads them.

---

## 6. How each system works

### Soldiers (`Soldier.cs`, `UnitClass.cs`, `data/units/*.tres`)
Every soldier has a side (friendly or enemy), a class (rifleman, machine gunner, medic), a **behaviour**
(1 Fire at will, 2 Hold, 3 Attack, 4 Capture) and stats loaded from its class's `.tres` file.
`Soldier.cs` stores this information, walks the soldier along its path and draws it. It does **not**
decide what the soldier does — that's `Combat.cs`.

### Behaviour and shooting (`Combat.cs`)
Five times a second each soldier:
1. **Spotting** — is any enemy soldier looking at *me*? (If yes, I'm "spotted" and the enemy team can shoot me.)
2. **Choosing a target** — the nearest spotted enemy, preferring one in weapon range with no cover in the way.
3. **Deciding to move** — Attack walks toward the target; Capture walks into the zone; the others stay put.

Every tick, a soldier with a target in range "fires": it drains the other side's HP pool using the
GDD's formula, and every so often a bullet sprite is launched just for looks.

### The map (`Map.cs`)
Keeps three facts about every 1 m cell: *can you walk here?*, *can you see through it?*, *can bullets pass?*
It fills these in at startup from the objects under `Map/Obstacles`. It also finds walking paths
(using Godot's built-in `AStarGrid2D`) and answers "is there a clear line between A and B?".

### The capture zone (`Objective.cs`)
Counts soldiers of each side inside the circle every tick and applies the capture rules from
`DESIGN_DECISIONS.md`. It also draws the circle and the progress ring.

### Fog of war (`Fog.cs`)
Darkens everything your soldiers can't see. Each soldier "looks" with 190 rays that stop at walls and trees,
which creates the shadow cones. Results are saved and reused, so soldiers who stand still cost nothing.

### Enemy AI (`EnemyCommander.cs`)
Twice a second it looks at the zone and gives enemy soldiers behaviour 4 (Capture) or 2 (Hold) — the same
behaviours you use. The soldiers then act on their own through `Combat.cs`.

### Player input (`SelectionManager.cs`, `CameraController.cs`)
Clicks, the selection box, keys 1-4, right-click orders, zoom and panning.

### Screen (`Hud.cs`, `GameLog.cs`)
Timer, HP boxes, the objective bar, the side panel (controls, selection info, log), the start panel,
the Retreat button and the results screen.

---

## 7. Where do I change…

| I want to… | Go to | How |
|---|---|---|
| Change a class's speed, range, accuracy, damage, vision | `data/units/<class>.tres` | Double-click it in Godot's FileSystem panel, edit in the Inspector. No code. |
| Change how many soldiers of each class spawn | `scripts/UnitClass.cs` → `ClassForSpawnIndex` | Change the numbers 10 and 13 (riflemen are 0-9, machine gunners 10-12, the rest medics). |
| Change how many soldiers per side | `scripts/Main.cs` → `SoldiersPerSide` | Change the number. |
| Move or add a building, wall, boulder or tree | `scenes/Main.tscn` → `Map/Obstacles` | Drag it in the editor. New objects must be **under `Map/Obstacles`** to block anything. |
| Make an object block (or stop blocking) sight or bullets | Select it → **Node** tab → **Groups** | Add/remove `blocks_vision` or `blocks_bullets`. |
| Paint water, grass or road | `scenes/Main.tscn` → `Ground` | Use Godot's TileMap painting tools. Water can't be walked on. |
| Change the zone size, capture time, hold time or decay | `data/battle_rules.tres` | Double-click it, edit **Capture zone** in the Inspector. No code. |
| Change healing | `data/battle_rules.tres` | **Healing** section in the Inspector. |
| Change cover or Hold damage reduction | `data/battle_rules.tres` | **Damage modifiers** section (full cover, light cover, how close cover must be, Hold). |
| Change what the enemy AI does | `scripts/EnemyCommander.cs` | The rules are in `_PhysicsProcess`, explained line by line. |
| Change text, colours or layout of the HUD | `scenes/Main.tscn` → `HUD` | Select a label/panel and edit it in the Inspector. |
| Change the controls text in the side panel | `scenes/Main.tscn` → `HUD/SidePanel/Box/Controls` | Edit its `Text` in the Inspector. |

If you're unsure, change a **value** (a number or a checkbox) rather than code, and test with F5.

---

## 8. Testing tools

- **Self-check** — every time the game starts (in the editor), `SelfCheck.cs` tests the map, line of sight,
  cover, damage maths and capture rules. The log says **"Self-check passed"**, or shows the failure in red.
  If you change a rule on purpose, the matching check may need updating too.
- **Debug view** — press **F3** in game to see each soldier's behaviour letter and a line to its target.
- **Log** — the side panel lists orders, AI decisions, zone events, casualties and healing.
  To also print it to Godot's Output panel, put `-- --log-console` in Project → Project Settings →
  Editor → Run → Main Run Args (this slows big battles down).
- **Stress test** — runs a 300-vs-300 battle and prints speed numbers. From a terminal:
  `Godot_v4.7.2-stable_mono_win64_console.exe --path . -- --stress=batched`

---

## 9. Rules of thumb for editing code safely

1. **Change one thing at a time**, press F5, check it works, then commit it in GitHub Desktop.
2. **Read the comment at the top of a file** before changing it — it says what the file is responsible for.
3. **Some code is built for speed** and is marked *"Performance:"* in its comments (`UnitIndex.cs`,
   `Map.Raycast`, `Fog.cs`, `Soldier.SeparateAll`). These run thousands of times a second; ask before
   restructuring them.
4. **Game rules use `SimPos`**, never `Position` (see section 4).
5. If something breaks, GitHub Desktop can show exactly what you changed and undo it.

---

## Glossary

| Word | Meaning |
|---|---|
| **Node** | One building block in a Godot scene (a sprite, a label, a camera…). Nodes are arranged in a tree. |
| **Scene** | A saved tree of nodes (`.tscn` file). `Main.tscn` is the whole battle. |
| **Script** | A code file attached to a node that tells it how to behave. |
| **Class** | The definition of a kind of thing in code, e.g. `Soldier`. Each soldier on the map is one *object* made from that class. |
| **Field / variable** | A named value an object remembers, e.g. a soldier's `Behavior`. |
| **Method / function** | A named list of instructions, e.g. `MoveTo(...)`. "Calling" it runs those instructions. |
| **Constant** | A value that never changes while the game runs (`const`). Easy to find and tweak at the top of files. |
| **static** | Belongs to the class itself, shared by everyone, instead of to one object. `Soldier.All` is one shared list of every living soldier. |
| **enum** | A fixed list of named options, e.g. `Behavior` = FireAtWill, Hold, Attack, Capture. |
| **List / array** | An ordered collection of things. Arrays have a fixed size; lists can grow. |
| **Dictionary** | A lookup table: give it a key, get back a value. |
| **null** | "Nothing here", e.g. a soldier with no target has `Target = null`. |
| **Loop** (`for`, `foreach`, `while`) | Repeats instructions, e.g. once for every soldier. |
| **Vector2** | A pair of numbers (x, y): a position or a direction on the map. |
| **_Ready / _Process / _PhysicsProcess** | Methods Godot calls for you: once at the start, every drawn frame, and every game tick. |
| **Export** | A field marked `[Export]` shows up in Godot's Inspector so it can be changed without code. |
| **Resource / .tres** | A data file Godot can load, e.g. the soldier stats. |
| **Group** | A tag you put on nodes in the editor (e.g. `blocks_vision`) that code can check. |
| **Tick** | One step of the game clock (30 per second). |
| **Raycast** | Checking a straight line across the map for obstacles, like shining a laser. |
| **Pathfinding** | Finding a route around obstacles from A to B. |
