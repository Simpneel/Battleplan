using Godot;
using System.Collections.Generic;

// =====================================================================================================
// Combat — what every soldier does, for both sides. Main.cs calls Combat.Tick once per game tick.
//
// Each tick, for every soldier:
//   SENSE (only 5 times a second per soldier, spread out so not everyone thinks on the same tick):
//     1. Spotting:  is an opponent looking at me? If so I'm "spotted" and the whole enemy team may shoot me.
//     2. Targeting: pick who to shoot — the nearest spotted enemy, preferring one in range with no cover in the way.
//     3. Movement:  Attack walks toward the target, Capture walks into the zone, the others stay put.
//   ACT (every tick):
//     If standing still with a target in range, "fire": drain the other side's HP pool (the GDD formula),
//     and now and then launch a bullet sprite just for looks.
// Then: medics heal every 10 s, and soldiers die when their side's pool drops (see ApplyCasualties).
//
// Damage model (DESIGN_DECISIONS.md, "option 1a"): the GDD's drain formula alone decides damage. A shot whose
// line of fire is blocked by bullet-stopping cover drains nothing. Bullets are only visual.
//
// This is a "static class": there's only one, and it keeps no per-soldier data of its own — that lives
// in each Soldier. To change healing or the Hold bonus, change the constants just below.
// =====================================================================================================
public static class Combat
{
    public const int SenseEveryTicks = 6;          // 30 ticks/s ÷ 6 = each soldier senses 5 times a second
    public const float HealPerMedic = 0.25f;       // % of the pool each medic heals...
    private const float HealIntervalSeconds = 10f; // ...every this many seconds
    public const float HealFlashSeconds = 1.5f;    // length of the green healing animation
    private const float HoldModifier = 0.8f;       // soldiers on Hold take 80% damage (the GDD's "dig in")
    private const float MaxVisionPx = 20 * 16f;    // the longest vision of any class (20 m)
    private const float SeekRangePx = 60 * 16f;    // Attack behaviour looks this far (60 m) for enemies to chase

    // One possible target found while sensing: its index in the UnitIndex and its squared distance.
    private struct Candidate
    {
        public float DistanceSquared;
        public int Index;
    }

    // Lists reused every time (making new lists thousands of times a second would slow the game down).
    private static readonly List<int> _nearby = new List<int>();
    private static readonly List<Candidate> _candidates = new List<Candidate>();
    private static readonly System.Comparison<Candidate> _nearestFirst = CompareCandidates;

    private static long _tick;        // how many ticks this battle has run
    private static float _healTimer;  // seconds since the last heal

    // Main.cs calls this when a battle starts (also after "Play again"), so nothing carries over.
    public static void Reset()
    {
        _tick = 0;
        _healTimer = 0;
    }

    public static void Tick(Main main, float seconds)
    {
        _tick++;
        UnitIndex units = main.Units;

        // SENSE: each soldier only on its turn. Soldier i senses on ticks where (i + tick) divides by 6.
        for (int i = 0; i < units.Count; i++)
        {
            if ((i + _tick) % SenseEveryTicks == 0)
            {
                Sense(units.Units[i], main);
            }
        }

        // ACT: everyone, every tick.
        for (int i = 0; i < units.Count; i++)
        {
            Soldier soldier = units.Units[i];
            if (soldier.IsEnemy) ShowIfSpotted(soldier);
            Act(soldier, main, seconds);
        }

        Heal(main, seconds);
        ApplyCasualties(main, false);
        ApplyCasualties(main, true);

        // Forget targets that died this tick straight away (instead of at each soldier's next sensing turn).
        foreach (Soldier soldier in Soldier.All)
        {
            if (soldier.Target != null && soldier.Target.Dead) soldier.Target = null;
        }
    }

    // ---- SENSE ----

    private static void Sense(Soldier soldier, Main main)
    {
        if (soldier.AttackTarget != null && soldier.AttackTarget.Dead)
        {
            soldier.AttackTarget = null;
        }

        if (IsSeenByAnOpponent(soldier, main.Units, main.Map))
        {
            soldier.LastSeenTick = _tick;
        }

        ChooseTarget(soldier, main);
        DecideMovement(soldier, main);
    }

    // Is any opponent, within its own vision range, able to see 'soldier'?
    private static bool IsSeenByAnOpponent(Soldier soldier, UnitIndex units, Map map)
    {
        units.Near(soldier.SimPos, MaxVisionPx, _nearby);
        foreach (int index in _nearby)
        {
            if (units.Enemy[index] == soldier.IsEnemy) continue; // same side
            Soldier opponent = units.Units[index];
            float visionSquared = opponent.Stats.VisionPx * opponent.Stats.VisionPx;
            if (opponent.SimPos.DistanceSquaredTo(soldier.SimPos) <= visionSquared
                && map.HasLineOfSight(opponent.SimPos, soldier.SimPos))
            {
                return true;
            }
        }
        return false;
    }

    // Has the other side seen this soldier recently? ("Recently" = within the last two sensing turns, so a
    // soldier doesn't flicker in and out of view.)
    public static bool Spotted(Soldier soldier)
    {
        return _tick - soldier.LastSeenTick <= 2 * SenseEveryTicks;
    }

    // Fills in soldier.Target, TargetInRange, TargetClearShot and TargetCover.
    private static void ChooseTarget(Soldier soldier, Main main)
    {
        Map map = main.Map;
        Soldier best = null;
        bool inRange = false;
        bool clearShot = false;
        float rangeSquared = soldier.Stats.RangePx * soldier.Stats.RangePx;
        Vector2 unused;

        if (soldier.AttackTarget != null)
        {
            // The player right-clicked a specific enemy: always aim at it.
            best = soldier.AttackTarget;
            float distanceSquared = soldier.SimPos.DistanceSquaredTo(best.SimPos);
            inRange = Spotted(best) && distanceSquared <= rangeSquared;
            clearShot = inRange && !map.Raycast(soldier.SimPos, best.SimPos, Blocks.Bullets, out unused);
        }
        else
        {
            // Collect every spotted enemy within range (Attack looks further, to find someone to chase).
            float searchRadius = soldier.Stats.RangePx;
            if (soldier.Behavior == Behavior.Attack) searchRadius = Mathf.Max(SeekRangePx, soldier.Stats.RangePx);

            UnitIndex units = main.Units;
            units.Near(soldier.SimPos, searchRadius, _nearby);
            _candidates.Clear();
            foreach (int index in _nearby)
            {
                if (units.Enemy[index] == soldier.IsEnemy) continue; // same side
                if (!Spotted(units.Units[index])) continue;          // nobody on our side can see it
                Candidate candidate = new Candidate();
                candidate.DistanceSquared = units.Pos[index].DistanceSquaredTo(soldier.SimPos);
                candidate.Index = index;
                _candidates.Add(candidate);
            }
            _candidates.Sort(_nearestFirst);

            // Walk from nearest to furthest. The nearest one is the fallback; keep looking for one that is
            // in range AND has no cover in the way, and take the first such one.
            foreach (Candidate candidate in _candidates)
            {
                if (best != null && candidate.DistanceSquared > rangeSquared) break; // nothing further can be in range

                Soldier enemy = units.Units[candidate.Index];
                bool thisInRange = candidate.DistanceSquared <= rangeSquared;
                bool thisClear = thisInRange && !map.Raycast(soldier.SimPos, enemy.SimPos, Blocks.Bullets, out unused);

                if (best == null || thisClear)
                {
                    best = enemy;
                    inRange = thisInRange;
                    clearShot = thisClear;
                }
                if (thisClear) break;
            }
        }

        soldier.Target = best;
        soldier.TargetInRange = inRange;
        soldier.TargetClearShot = clearShot;
        soldier.TargetCover = 1f;
        if (clearShot) soldier.TargetCover = map.CoverModifier(best.SimPos, soldier.SimPos);
    }

    // Nearest first; if two are exactly as far, the lower index first (so the result never depends on luck).
    private static int CompareCandidates(Candidate a, Candidate b)
    {
        int byDistance = a.DistanceSquared.CompareTo(b.DistanceSquared);
        if (byDistance != 0) return byDistance;
        return a.Index.CompareTo(b.Index);
    }

    private static void DecideMovement(Soldier soldier, Main main)
    {
        // Walking to a spot the player clicked: don't interrupt. Once there, go back to the normal behaviour.
        if (soldier.ManualMove)
        {
            if (soldier.IsMoving) return;
            soldier.ManualMove = false;
        }

        if (soldier.Behavior == Behavior.Attack)
        {
            bool nothingToChase = soldier.Target == null;
            bool canShootFromHere = soldier.TargetInRange && soldier.TargetClearShot;
            if (nothingToChase || canShootFromHere)
            {
                if (soldier.IsMoving) soldier.Stop();
            }
            else
            {
                // Walk toward the target. Only ask for a new path if we're not walking, or the target has
                // moved more than 2 m (32 px) away from where we were heading.
                bool targetMovedAway = soldier.MoveGoal.DistanceSquaredTo(soldier.Target.SimPos) > 32 * 32;
                if (!soldier.IsMoving || targetMovedAway)
                {
                    soldier.MoveTo(main.Map, soldier.Target.SimPos);
                }
            }
        }
        else if (soldier.Behavior == Behavior.Capture)
        {
            // Each soldier has its own spot on its side's half of the zone. Walk there if more than 1.5 m away.
            Vector2 spot = main.Map.NearestWalkable(main.Objective.SpotFor(soldier.Serial, soldier.IsEnemy));
            if (!soldier.IsMoving && soldier.SimPos.DistanceSquaredTo(spot) > 24 * 24)
            {
                soldier.MoveTo(main.Map, spot);
            }
        }
        // Fire at will and Hold don't move.
    }

    // Fog of war for enemies: show them only while spotted. (Visible is a Godot property; ShownToPlayer
    // remembers its value so we only touch Godot when it actually changes.)
    private static void ShowIfSpotted(Soldier enemy)
    {
        bool spotted = Spotted(enemy);
        if (spotted == enemy.ShownToPlayer) return;
        enemy.ShownToPlayer = spotted;
        enemy.Visible = spotted;
    }

    // ---- ACT ----

    private static void Act(Soldier soldier, Main main, float seconds)
    {
        Soldier target = soldier.Target;

        // Soldiers don't shoot while walking, and need a living target in range.
        if (soldier.IsMoving || target == null || target.Dead || !soldier.TargetInRange)
        {
            soldier.BurstLeft = 0;
            return;
        }

        // Damage — the GDD's formula (with suppression left at 0 for now):
        //   HP lost = MaxDrain x Accuracy x Position_Modifier (cover) x Action_Modifier (Hold) x seconds
        if (soldier.TargetClearShot)
        {
            float damage = DrainPerSecond(soldier.Stats, soldier.TargetCover, ActionModifier(target)) * seconds;
            if (target.IsEnemy) main.EnemyPool = Mathf.Max(0, main.EnemyPool - damage);
            else main.FriendlyPool = Mathf.Max(0, main.FriendlyPool - damage);
            target.DamageTaken += damage;
            soldier.DamageDealt += damage;
        }

        // Bullet sprites (looks only): one every ShotInterval seconds, or bursts for machine guns.
        soldier.FireCooldown -= seconds;
        if (soldier.FireCooldown > 0) return;

        main.Bullets.Fire(soldier.SimPos, target.SimPos, soldier.IsEnemy, soldier.Stats.BulletSize);
        if (soldier.BurstLeft <= 0) soldier.BurstLeft = soldier.Stats.Burst;
        soldier.BurstLeft--;
        if (soldier.BurstLeft > 0)
        {
            soldier.FireCooldown = soldier.Stats.BurstGap; // next bullet of the burst
        }
        else
        {
            // Wait a slightly random time (80% to 120%) so soldiers don't all fire in sync.
            soldier.FireCooldown = soldier.Stats.ShotInterval * (float)GD.RandRange(0.8, 1.2);
        }
    }

    // % of the enemy pool drained per second. Public so the HUD and SelfCheck can use it.
    public static float DrainPerSecond(UnitStats shooter, float coverModifier, float actionModifier)
    {
        return shooter.MaxDrain * shooter.Accuracy * coverModifier * actionModifier;
    }

    private static float ActionModifier(Soldier target)
    {
        if (target.Behavior == Behavior.Hold && !target.IsMoving) return HoldModifier;
        return 1f;
    }

    // ---- Healing ----

    private static void Heal(Main main, float seconds)
    {
        _healTimer += seconds;
        if (_healTimer < HealIntervalSeconds) return;
        _healTimer -= HealIntervalSeconds;

        main.FriendlyPool = HealPool(main.FriendlyPool, false);
        main.EnemyPool = HealPool(main.EnemyPool, true);
    }

    // Returns the pool after healing. Medics only flash green and log a line if the pool actually went up.
    private static float HealPool(float pool, bool enemySide)
    {
        int medics = 0;
        foreach (Soldier soldier in Soldier.All)
        {
            if (soldier.Class == UnitClass.Medic && soldier.IsEnemy == enemySide) medics++;
        }
        if (medics == 0 || pool <= 0 || pool >= 100) return pool;

        float healed = Mathf.Min(100, pool + HealPerMedic * medics);
        foreach (Soldier soldier in Soldier.All)
        {
            if (soldier.Class == UnitClass.Medic && soldier.IsEnemy == enemySide) soldier.HealFlash = HealFlashSeconds;
        }
        GameLog.Add(GameLog.SideName(enemySide) + " medics (" + medics + ") healed +" + (healed - pool).ToString("0.00")
                    + "% -> " + healed.ToString("0.0") + "%");
        return healed;
    }

    // ---- Casualties ----

    // How many soldiers must die. The rule: soldiers alive = pool% x starting count, rounded up.
    // For example pool 50% of 15 soldiers -> 7.5 -> 8 may live, so with 15 alive, 7 must die.
    public static int CasualtiesDue(float pool, int startCount, int alive)
    {
        int allowedAlive = Mathf.CeilToInt(Mathf.Max(pool, 0) / 100f * startCount);
        return Mathf.Max(0, alive - allowedAlive);
    }

    // Kills soldiers of one side until the casualty rule is met. The soldier that took the most damage dies first.
    private static void ApplyCasualties(Main main, bool enemySide)
    {
        float pool = main.FriendlyPool;
        int startCount = main.FriendlyStart;
        if (enemySide)
        {
            pool = main.EnemyPool;
            startCount = main.EnemyStart;
        }

        int alive = 0;
        foreach (Soldier soldier in Soldier.All)
        {
            if (soldier.IsEnemy == enemySide) alive++;
        }

        for (int due = CasualtiesDue(pool, startCount, alive); due > 0; due--)
        {
            Soldier mostDamaged = null;
            foreach (Soldier soldier in Soldier.All)
            {
                if (soldier.IsEnemy != enemySide) continue;
                if (mostDamaged == null || soldier.DamageTaken > mostDamaged.DamageTaken) mostDamaged = soldier;
            }
            if (mostDamaged == null) break;

            mostDamaged.Kill();
            GameLog.Add(GameLog.SideName(enemySide) + " " + GameLog.ClassName(mostDamaged.Class) + " killed (pool "
                        + pool.ToString("0.0") + "%, " + (alive - 1) + " left)");
            alive--;
        }
    }
}
