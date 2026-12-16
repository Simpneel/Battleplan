# Battleplan — how the code works

This guide is for people who are **new to programming**. It explains how the game is put together and where
to make changes. For **what the game should do**, see [DESIGN_DECISIONS.md](DESIGN_DECISIONS.md).

Unfamiliar words are explained in the [glossary](#glossary) at the end.

**Where to start**
- Just want to change a number or move a tree? Read sections 1 and 7.
- Want to understand the code? Read it from the top.

## Contents
1. [Running the game](#1-running-the-game)
2. [What is in the project](#2-what-is-in-the-project)
3. [The scene and its scripts](#3-the-scene-and-its-scripts)
4. [The game clock](#4-the-game-clock)
5. [Measurements](#5-measurements)
6. [How each system works](#6-how-each-system-works)
7. [Where do I change…](#7-where-do-i-change)
8. [Testing](#8-testing)
9. [Editing safely](#9-editing-safely)
10. [Glossary](#glossary)

---

## 1. Running the game

1. Install **Godot 4.7.2, the .NET version**. The standard version cannot run C# code.
2. Open Godot, click **Import**, and choose the `project.godot` file in this folder.
3. Press **F5**, or the ▶ button at the top right.

The game opens paused, so you can plan. Press **Start battle** to begin.

---

## 2. What is in the project

| Folder or file | What is inside |
|---|---|
| `scenes/Main.tscn` | The whole battle: map, objects, camera and screen layout |
| `scripts/` | The C# code. Each file begins with a comment saying what it does |
| `data/units/` | Stats for each soldier class |
| `data/battle_rules.tres` | Rules for the zone, healing and cover |
| `assets/` | Pictures: ground tiles, trees, boulders, bullets |
| `tests/` | Scripts that check the game still works (section 8) |
| `project.godot` | Godot's project settings |
| `export_presets.cfg`, `Battleplan.csproj`, `Battleplan.sln` | Settings for building the game. You rarely need these |

---

## 3. The scene and its scripts

A **scene** is a tree of building blocks called **nodes**. This is `Main.tscn`. The script that controls each
node is in brackets.

```
Main                [Main.cs]             starts the battle, runs the clock, decides who won
├─ Ground                                 grass, road and water tiles
├─ Objective        [Objective.cs]        the capture zone
├─ Map              [Map.cs]              where soldiers can walk, see and shoot
│  └─ Obstacles                           buildings, walls, sandbags, boulders, trees
├─ Soldiers                               empty until the game starts; Main adds [Soldier.cs]
├─ Bullets          [Bullets.cs]          moves and draws bullets
├─ Fog              [Fog.cs]              darkens what you cannot see
├─ EnemyCommander   [EnemyCommander.cs]   the enemy AI
├─ Selection        [SelectionManager.cs] clicking, selecting and orders
├─ Camera           [CameraController.cs] zooming and panning
└─ HUD              [Hud.cs]              text, buttons and panels
```

Some scripts are not attached to a node. Other scripts call them when needed.

| Script | What it does |
|---|---|
| `Combat.cs` | What every soldier does: spot, choose a target, move, shoot, heal, die |
| `UnitIndex.cs` | Quickly answers "who is near this point?" |
| `UnitClass.cs` | The lists of classes and behaviours, and loading class stats |
| `UnitClassStats.cs` | Describes what a class stats file holds |
| `BattleRules.cs` | Describes and loads `battle_rules.tres` |
| `GameLog.cs` | Adds lines to the log in the side panel |
| `SelfCheck.cs` | Checks the game runs on itself at startup |
| `StressTest.cs` | A very large battle used to measure speed |

---

## 4. The game clock

The game rules run on a steady clock of **30 ticks per second**, however fast your computer draws the screen.
Each tick happens in this order:

```
1. Main            remembers where everyone was
                   takes a snapshot of all soldiers        (UnitIndex)
                   pushes standing soldiers apart          (Soldier.SeparateAll)
                   runs Combat.Tick: look, decide, shoot (hits and deaths), heal, add up health
2. Objective       counts soldiers in the zone and updates capture progress
3. Each soldier    walks a little further along its path
4. EnemyCommander  twice a second, gives enemy soldiers new behaviours
```

Godot runs the nodes in the order they appear in the scene tree, which is why the order above matches
section 3.

### Two positions

The screen is usually drawn more often than 30 times a second. To keep movement smooth, each soldier is drawn
part of the way between its last two spots. So a soldier has two positions:

- **`SimPos`**: where the soldier really is. **All game rules use this.**
- **`Position`**: where it is drawn at this instant. Only for looks.

### Pausing

During planning and on the results screen the game is **paused**. The clock above stops.

Four nodes keep working while paused, because their *Process Mode* is set to **Always** in the scene:
`Camera`, `Selection`, `HUD` and `Fog`. That is why you can look around and give orders before the battle.

---

## 5. Measurements

- The code measures in **pixels**. **16 pixels = 1 metre.**
- The map is 1600 × 1600 pixels, which is 100 × 100 metres.
- For walking, seeing and shooting, the map is split into **cells** of 1 × 1 metre.
- The data files use **metres**. The code converts them to pixels.

---

## 6. How each system works

### Soldiers — `Soldier.cs`
Holds what a soldier is (side, class, behaviour, stats), walks it along its path and draws it.
It does **not** decide what the soldier does. `Combat.cs` does that.

### Decisions and shooting — `Combat.cs`
Five times a second, each soldier:
1. **Spotting**: can any opponent see me? If so, the other side may shoot me.
2. **Target**: which spotted enemy should I shoot?
3. **Movement**: should I walk somewhere?

Every tick, a soldier that is standing still with a target in range counts down its fire timer. When the timer
runs out it shoots, and the shot is **hitscan**: it is settled at that instant. If no bullet-stopping cover is in
the way, a random roll against accuracy × cover × Hold decides whether it hits. A hit takes `BulletDamage` off
the target's own `Health`, and a soldier at 0 `Health` dies at once. The bullet picture is only drawn afterwards.
After shooting and healing, `Main.RecalculatePools` adds up every living soldier's `Health`: that percentage
is a side's "squad health" (`FriendlyPool` / `EnemyPool`).

Soldiers take turns thinking, so they don't all do it on the same tick.

### The map — `Map.cs`
At the start it records, for every cell, whether it blocks walking, sight or bullets, using the objects under
`Map/Obstacles` and the water tiles. It then answers questions such as:
- Can a soldier stand here?
- What is the walking route from A to B? (Godot's built-in `AStarGrid2D` finds it.)
- Is there a clear line from A to B?
- How much cover does this soldier have?

### The capture zone — `Objective.cs`
Counts who is inside, applies the capture rules and draws the circle.

### Fog of war — `Fog.cs`
Each of your soldiers sends rays outward that stop at things that block sight. Cells the rays reach are clear;
the rest are darkened. The fog updates five times a second.

### Bullets — `Bullets.cs`
Decoration only. Where each one stops is worked out when it is fired, because obstacles never move.

### Enemy AI — `EnemyCommander.cs`
Gives enemy soldiers the same behaviours you use. It never moves or shoots them directly.

### Your input — `SelectionManager.cs` and `CameraController.cs`
The camera decides whether a right press was a click or a drag. A click is passed to the selection script as
a **signal** (a message between nodes).

### The screen — `Hud.cs` and `GameLog.cs`
`Hud.cs` fills in the text and shows or hides panels. The layout and colours are set in the editor.

### Speed
Some code is written in a particular way so the game stays fast with hundreds of soldiers. These places have
comments starting **"Performance:"**.

| Where | The trick | Why |
|---|---|---|
| `UnitIndex.cs` | Files soldiers into 4 m squares each tick | Searching nearby squares is far faster than checking everyone |
| `Map.Raycast` | Jumps from one cell border to the next | Checked thousands of times a second |
| `Fog.cs` | Saves each view and reuses it; limits new ones per update | Cut a 300-soldier fog update from about 30 ms to 4 ms |
| `Soldier.SeparateAll` | Only compares close neighbours | Comparing every pair was the biggest cost at 600 soldiers |
| `Bullets.cs` | One node draws all bullets | Cheaper than one node per bullet |
| `GameLog.cs` | Does not print to the console unless asked | Printing cost about 13 ms per line and caused stutters |

---

## 7. Where do I change…

Most changes need **no code**.

### In Godot's editor

| I want to… | Do this |
|---|---|
| Change a class's health, speed, vision, range, accuracy, damage per hit or fire rate | Double-click its file in `data/units/` and edit it in the **Inspector** |
| Change the zone size, capture time, hold time or decay | `data/battle_rules.tres` → **Capture zone** |
| Change healing | `data/battle_rules.tres` → **Healing** (health restored per medic) |
| Change cover or Hold protection | `data/battle_rules.tres` → **Hit chance modifiers** (see the note below) |
| Move or add a building, wall, boulder or tree | In `Main.tscn`, drag it under `Map/Obstacles`. Objects anywhere else block nothing |
| Make an object block sight or bullets | Select it → **Node** tab → **Groups** → `blocks_vision` or `blocks_bullets` |
| Paint grass, road or water | Select `Ground` and use Godot's tile painting tools |
| Change the HUD's layout or colours | Edit the nodes under `HUD` |
| Change the controls list in the side panel | `HUD/SidePanel/Box/Controls` → **Text** |

> **Note on cover reach:** the code only looks two cells out in each direction, so raising
> **Cover Reach Meters** much above 2.5 has little or no effect.

### In code

| I want to… | File and place |
|---|---|
| Change how many soldiers of each class there are | `UnitClass.cs` → `ClassForSpawnIndex` |
| Change how many soldiers each side has | `Main.cs` → `SoldiersPerSide` |
| Change where armies start | `Main.cs` → `_Ready` |
| Change what the enemy AI does | `EnemyCommander.cs` → `_PhysicsProcess` |
| Change what a behaviour does | `Combat.cs` → `DecideMovement` |
| Change which key does what | `SelectionManager.cs` → `HandleKey` |

---

## 8. Testing

### Built into the game
- **Self-check.** When run from Godot (or a debug build), the game tests its map, cover, damage and capture
  rules at startup. The log says **"Self-check passed"**, or shows the problem in red.
  The checks expect certain objects at certain places, so moving them on the test map can make one fail.
- **Debug view.** Press **F3** to see each soldier's behaviour letter and a line to its target.
- **Log.** The side panel records orders, AI decisions, captures, casualties and healing.
  To copy it to Godot's Output panel as well, add `-- --log-console` under **Project → Project Settings →
  Editor → Run → Main Run Args**. This slows large battles.

### Test scripts
Run these from a terminal in the project folder. Replace `<godot>` with the path to
`Godot_v4.7.2-stable_mono_win64_console.exe`. Each file's opening comment explains what a pass looks like.

| Checks | Command |
|---|---|
| Three full battles, watching for broken behaviour (about 5 minutes) | `<godot> --headless --path . --fixed-fps 60 --script res://tests/scripted_battles.gd` |
| Start, retreat, results and play again (opens a window) | `<godot> --path . --fixed-fps 60 --script res://tests/ui_flow.gd` |
| Capturing and holding the zone to victory | `<godot> --headless --path . --fixed-fps 60 --script res://tests/zone_victory.gd` |
| Soldiers in front of cover can see past it | `<godot> --headless --path . --script res://tests/front_of_cover.gd` |

The three battles use fixed random numbers. If a change is only meant to tidy code, their result lines should
match `tests/scripted_battles_baseline.txt` exactly. After a change that is meant to alter gameplay, replace
that file with the new three lines.

### Speed test
`<godot> --path . -- --stress=batched` runs 300 soldiers a side and prints timing figures.
Add `--headless` before `--path` for more reliable numbers.

---

## 9. Editing safely

1. Change **one thing at a time**, press F5 and check it.
2. Commit it in GitHub Desktop once it works, so you can always return to it.
3. Read the comment at the top of a file before changing it.
4. Prefer changing a **value** over changing code.
5. Ask before restructuring anything marked **"Performance:"**.
6. In game rules, use `SimPos`, never `Position`.

---

## Glossary

### Godot words
| Word | Meaning |
|---|---|
| **Node** | One building block: a picture, a label, a camera and so on |
| **Scene** | A saved tree of nodes (a `.tscn` file) |
| **Script** | A code file attached to a node that tells it how to behave |
| **Inspector** | The editor panel that shows and edits a selected item's settings |
| **Resource** | A data file Godot can load (a `.tres` file) |
| **Group** | A tag on a node that code can check for |
| **Signal** | A message a node sends that other scripts can listen for. `[Signal]` creates one |
| **Export** | `[Export]` makes a value appear in the Inspector |
| **GlobalClass** | `[GlobalClass]` lets the editor create files of that type |
| **`_Ready`** | Runs once when a node is added to the scene |
| **`_Process`** | Runs every time the screen is drawn |
| **`_PhysicsProcess`** | Runs every tick |
| **`_Draw`** | Draws shapes for a node |
| **`_UnhandledInput`** | Receives mouse and keyboard input that no button used |
| **Vector2** | A pair of numbers (x, y): a position or a direction |

### C# words
| Word | Meaning |
|---|---|
| **Class** | A description of a kind of thing, such as `Soldier`. Each soldier is one **object** of it |
| **`: Node2D`** after a class name | The class is a kind of `Node2D` and can do everything it can |
| **`partial`** | The class may continue in another file. Godot needs this on every class that is a node or resource, because it generates extra code for it |
| **Field** | A value an object remembers |
| **Property** | A field with rules, written with `get` and `set`. `{ get; private set; }` means others may read it but only this class may change it |
| **Method** | A named list of instructions. "Calling" it runs them |
| **Constructor** | Instructions that run when an object is created |
| **`public` / `private`** | Whether other classes may use it |
| **`static`** | Belongs to the class itself, with one shared copy |
| **`const` / `readonly`** | A value that never changes / is set once |
| **`enum`** | A fixed list of named choices |
| **`[System.Flags]`** | An enum whose choices can be combined, such as blocking sight **and** bullets |
| **`struct`** | A small bundle of values that is copied when passed around |
| **`List` / array** | An ordered collection. A list can grow; an array has a fixed size |
| **`Dictionary` / `HashSet`** | A lookup table / a collection with no duplicates |
| **`foreach` / `for` / `while`** | Ways of repeating instructions |
| **`null`** | "Nothing here" |
| **`out`** | A parameter the method fills in as an extra result |
| **`is`** | Checks what kind of thing something is. `x is Sprite2D s` also names it `s` |
| **`as`** | Treats something as another type, giving `null` if it isn't one |
| **`(float)x`** | A "cast": converts a value to another type, here a decimal number |
| **`event`** | A list of methods to run when something happens |
| **`delegate`** | Describes the shape of a method, used to declare a signal |
| **`override`** | Replaces a method the class was given, such as Godot's `_Ready` |
| **`using`** | At the top of a file: lets it use code from elsewhere, such as Godot's |

### Game words
| Word | Meaning |
|---|---|
| **Tick** | One step of the game clock |
| **Cell** | One 1 × 1 metre square of the map |
| **Raycast** | Following a straight line to see what it hits |
| **Pathfinding** | Finding a route around obstacles |
