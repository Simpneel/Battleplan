# Battleplan — design decisions

This document says **what the game does**. It is written for the whole team, so you don't need to know any
programming to read it. For **how the code does it**, see [ARCHITECTURE.md](ARCHITECTURE.md).

It sits on top of the Master GDD (draft of 30 November 2026). **Where the two disagree, this file wins**
until the GDD is updated.

Each section is marked with how settled it is:

| Mark | Meaning |
|---|---|
| **Agreed** | The team decided this. |
| **Provisional** | A first version suggested by programming, to try out and change as needed. |
| **Assumed** | Nobody has decided; programming picked something so work could continue. Please confirm. |
| **TBD** | Still undecided. |

## Contents
1. [What changed from the GDD](#1-what-changed-from-the-gdd)
2. [The battle from start to finish](#2-the-battle-from-start-to-finish)
3. [Controls](#3-controls)
4. [Soldiers and classes](#4-soldiers-and-classes)
5. [Behaviours](#5-behaviours)
6. [Seeing and spotting](#6-seeing-and-spotting)
7. [Shooting and damage](#7-shooting-and-damage)
8. [Health, healing and casualties](#8-health-healing-and-casualties)
9. [The map and cover](#9-the-map-and-cover)
10. [Objective and victory](#10-objective-and-victory)
11. [Enemy AI](#11-enemy-ai)
12. [Not built yet](#12-not-built-yet)
13. [Open questions](#13-open-questions)

---

## 1. What changed from the GDD

| Topic | GDD says | We do | Status |
|---|---|---|---|
| Engine | Unity | Godot 4.7.2 (.NET version), written in C# | Agreed |
| Platform | TBD | PC only | Agreed |
| Soldier size | 12 × 12 px | 16 × 16 px, matching the tile sheet art | Agreed |
| Health | Squad or individual, unresolved | Every soldier has its own 100 HP; the squad's health is the total as a percentage | Agreed |
| Objective capture | Pauses when both sides are inside | Also drains when the other side outnumbers (see [section 10](#10-objective-and-victory)) | Agreed |

Scale is unchanged: **16 px = 1 metre**. The test map is 100 × 100 metres (1600 × 1600 px).

---

## 2. The battle from start to finish

**Planning** — Assumed
- The battle opens paused.
- You can move the camera, select soldiers, set behaviours and give move orders.
- Soldiers start acting when you press **Start battle** (or Enter, or Space).
- The GDD lists "no stop/start planning loop" as a non-goal. This pause happens only once, before the
  battle. **The design lead should confirm it is acceptable.**

**Fighting** — Agreed
- The battle runs continuously. There are no speed controls for the player.
- Each side has 15 soldiers: friendly in the bottom-left corner, enemy in the top-right.
- The team asked for 10–15 per side now, with room to grow into the hundreds.

**Ending** — Agreed
- You **win** by holding the objective for long enough, or by wiping out the enemy.
- You **lose** if the enemy holds the objective, all your soldiers are dead, or you retreat.
- **Retreat** asks for confirmation first, then ends the battle as a defeat.

**Results** — Agreed (contents are Provisional)
- The battlefield freezes and shows victory or defeat, the reason, the battle time, soldiers and health left
  for each side, and enemy casualties.
- You can **Play again** or **Quit**.

---

## 3. Controls

**Agreed**

| Input | What it does |
|---|---|
| Left click | Select one of your soldiers |
| Left drag | Select every soldier in the box |
| Shift + click or drag | Add to the selection |
| Right click on ground | Move there |
| Right click on a visible enemy | Attack that enemy |
| Right drag, or arrow keys | Move the camera |
| Mouse wheel | Zoom toward the pointer |
| 1, 2, 3, 4 | Set the selected soldiers' behaviour |
| F3 | Debug view (a developer tool) |

- A selected group is temporary. Fixed squads are planned for later.
- There are no control groups yet.

---

## 4. Soldiers and classes

Each side has **10 riflemen, 3 machine gunners and 2 medics**. All three classes are Agreed.

**Starting stats** — Provisional. These are guesses to tune in playtests.

| | Rifleman | Machine gunner | Medic |
|---|---|---|---|
| Speed | 3.0 m/s | 2.4 m/s | 3.0 m/s |
| Vision | 20 m | 20 m | 16 m |
| Weapon range | 35 m | 45 m | 20 m |
| Accuracy (chance a shot hits, 0 to 1) | 0.5 | 0.4 | 0.3 |
| Health | 100 | 100 | 100 |
| Damage per hit | 5 | 5 | 5 |
| Shots | 1 every 1.2 s | bursts of 5 every 1.5 s | 1 every 2.0 s |

The live values are in `data/units/`. Open a file there in Godot to change it.

**Movement and spacing** — Agreed
- Soldiers can walk through each other.
- Standing soldiers are gently pushed apart so they never share a spot.
- A group sent to one point spreads into a square, about 1.5 m between soldiers.

**How you tell them apart** — Provisional
- Friendly soldiers are green circles; enemies are red squares.
- Machine gunners have a dark centre. Medics have a white cross.
- A selected soldier shows its weapon range as a faint circle.
- A wounded soldier shows a small health bar above it (green to red).
- The side panel describes the selection: class, behaviour, stats, target and damage.

---

## 5. Behaviours

A behaviour is a standing instruction. It stays until you change it.
The four keys were requested by the team (Agreed). The details below are Provisional.

| Key | Behaviour | What the soldier does |
|---|---|---|
| 1 | Fire at will (the default) | Stays put and shoots enemies in range. Does not chase. |
| 2 | Hold position | The same as 1, and is harder to hit while standing still. |
| 3 | Attack | Walks toward an enemy until it has a clear shot, then shoots. Looks up to 60 m away. |
| 4 | Capture | Walks to a spot on its own side of the objective, then shoots from there. |

**Orders given by right click**
- A move order is a one-off. When the soldier arrives, Fire at will or Hold carry on as before.
- A move order cancels Attack and Capture; the soldier switches to Fire at will.
- Right-clicking an enemy makes the soldier attack that particular enemy.

**Walking and shooting** — Agreed
- A soldier **never shoots while walking**, whatever its behaviour.
- Shooting on the move is a possible later ability ("Move & Fire").

---

## 6. Seeing and spotting

**Fog of war** — Agreed
- Your soldiers see 20 m (medics 16 m), which is shorter than weapon range.
- Buildings, walls, trees and bushes block sight and cast shadows in the fog.
- The fog shows what your soldiers can see, to within about a metre.
- Enemies are only drawn while one of your soldiers has spotted them.

**Shared spotting** — Agreed
- A soldier is **spotted** when any opponent can see it.
- Once spotted, **every** soldier on the other side may shoot it, if it is within their weapon range.
- This lets a machine gunner fire at something a teammate sees. It works the same for both sides.

---

## 7. Shooting and damage

**Choosing a target** — Provisional
- Soldiers shoot automatically at the nearest spotted enemy in range.
- They prefer one with a clear line of fire.

**Hitscan damage** — Agreed
- Every shot is resolved the instant it is fired. If nothing that stops bullets is in the way, the shot
  **hits with a chance** equal to the shooter's accuracy × cover modifier × Hold modifier (see section 9).
- A hit takes **5 health** off that one soldier, whatever the distance, the weapon or the target. A miss does nothing.
- If something that stops bullets is in the way, the shot cannot hit.
- The bullet picture flies to where the shot stopped. The damage has already been dealt when it is fired.
- Each soldier fires on a timer: riflemen one shot every 1.2 s, machine gunners a burst of 5 every 1.5 s,
  medics one every 2 s. These rates are in `data/units/` and are untuned guesses.
- This replaces the earlier "drain" model, where damage came from a formula and bullets were decoration.

Suppression is part of the GDD's formula but is not built yet.

**Bullet appearance**
- Bullets are never bigger than a soldier. (Agreed)
- Machine guns use a larger bullet and fire in bursts. (Provisional)

---

## 8. Health, healing and casualties

**Individual health** — Agreed
- Every soldier has its own health, **100** to start. At 0 the soldier dies.
- A wounded soldier shows a small health bar above it.
- A squad's health, shown at the top of the screen, is the **total health of its living soldiers as a
  percentage of the total it started with**. Dead soldiers count as 0. 15 soldiers at full health is 100%.

**Casualties** — Agreed
- A soldier dies the moment its health reaches 0. A faded marker is left behind.
- Dead soldiers stay dead.

**Medics** — Provisional
- Every 10 seconds each living medic restores **4 health** to the most wounded living soldier on its side
  (a medic can heal itself). Where the medic stands does not matter. Nobody can be healed above 100.
- When healing happens, the medic flashes green and the log records it.

These healing values can be changed in `data/battle_rules.tres`.

---

## 9. The map and cover

**What objects block** — Provisional (walls blocking sight is Agreed)

| Object | Walking | Sight | Bullets |
|---|---|---|---|
| Building, wall | Blocks | Blocks | Blocks |
| Boulder, sandbags | Blocks | See over | Blocks |
| Tree, bush | Blocks | Blocks | Passes |
| Water | Blocks | See over | Passes |

- Buildings cannot be entered. (Agreed, for now.)
- Only the solid part of an object's picture blocks. Empty corners and faint shadows do not.

**Cover** — Provisional
- Cover **directly in the line of fire** stops the shot completely.
- A soldier is also protected by cover that is **close to it and roughly between it and the shooter**
  (within 2.5 m and 60 degrees):

| Cover | Damage taken |
|---|---|
| Something that stops bullets (full cover) | × 0.25 |
| Something that only blocks sight (light cover) | × 0.5 |
| Nothing | × 1 |

These multiply the **chance a shot hits**. The damage of a hit never changes.

- A soldier on **Hold** and standing still is hit × 0.8 as often.
- The GDD's extra damage for being flanked is not built.

These values can be changed in `data/battle_rules.tres`.

---

## 10. Objective and victory

**The zone** — Agreed
- One circle covering a quarter of the map (about 28 m radius), centred on the crossroads.
- All soldiers count.
- The ground inside takes the colour of the side capturing it, and a bar at the top shows progress.

**Capturing** — Agreed

The side currently building progress is called the **dominant** side. On an empty zone, whichever side has
more soldiers inside becomes dominant.

| Who is inside | What happens to progress |
|---|---|
| Only the dominant side | Rises. 0 to 100% takes 30 seconds. |
| Both, and the other side does not outnumber | Paused |
| Both or only the other side, and it outnumbers | Drains toward 0. At 0 the other side becomes dominant. |
| Nobody, before capture is complete | Falls back by 1% per second |
| Nobody, after capture is complete | Stays captured |

**Holding** — Agreed
- At 100% the dominant side holds the zone, and a 60-second timer starts.
- The timer counts down only while no enemy of the holder is inside.
- When it reaches 0, the holder wins.

**Losing a held zone** — Assumed
- If the holder is outnumbered and progress drops at all, the zone is no longer held and the 60-second timer
  starts over next time.

The radius and timings can be changed in `data/battle_rules.tres`.

---

## 11. Enemy AI

**Provisional.** The enemy uses the same four behaviours as you.

Twice a second it decides:

| Situation | Soldiers inside the zone | Soldiers outside |
|---|---|---|
| The enemy holds the zone | Hold | Capture (move in) |
| Otherwise | Machine gunners Hold; others Capture | Capture |

- The team agreed the AI may ignore fog of war. Today its decisions only look at the zone and at its own
  soldiers. Its soldiers shoot using the same spotting rules as yours.
- It does not yet retreat or regroup, and medics do not follow their group.

---

## 12. Not built yet

**Asked for by the GDD's first version**
- A visible effect where bullets hit.
- An indicator on each soldier showing its current order. (Today only the side panel and the F3 view show it.)
- AI regrouping or repositioning when it is losing.

**Optional extensions, for later**
- Suppression, smoke, special abilities and class artwork.

---

## 13. Open questions

All **TBD**.

**Damage**
- Damage per hit, health, accuracy and fire rates are first guesses. At the moment each shot is about twice as
  deadly as the old drain, so battles are shorter.
- Should hit chance depend on distance (the design currently says no)?
- Should Hold and cover lower the chance to hit, as now, or the damage taken?
- Battles tend to stall once both sides are in the zone.

**Unresolved in the GDD**
- Suppression: the formula reduces accuracy from the start, but the written rule says only above 50%.
- Smoke: does it stop soldiers being targeted, or only reduce damage?
- Is a "tactical withdrawal" needed, separate from retreating from the battle?
- Which keys should special abilities use? (1–4 are taken.)
- How should flanking work?

**Art**
- A wall seen from directly above is needed, 16–32 px thick. The current one is drawn from the side.
- The GDD gives trees as 16–48 px across; the current art is up to 102 px. Which is intended?
