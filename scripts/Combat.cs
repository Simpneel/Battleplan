using Godot;
using System.Collections.Generic;

// =====================================================================================================
// Combat — what every soldier does, for both sides. Main.cs calls Combat.Tick once per game tick.
//
// Each tick, for every soldier:
//   SENSE (only 5 times a second per soldier, spread out so not everyone thinks on the same tick):
//     1. Spotting:  is an opponent looking at me? If so I'm "spotted" and the whole enemy team may shoot me.
//     2. Targeting: pick who to shoot — the nearest spotted enemy, preferring one in range with no cover in the way.
//     3. Movement:  by stance: Rush walks toward the target (or the nearest zone to take), Capture walks to its
//                   spot in the zone, Advance moves in bounds, Defend steps to cover, Fire at will stands still.
//   ACT (every tick):
//     If standing still with a target in range, fire a shot every ShotInterval seconds (machine guns: bursts).
//     A shot is "hitscan": it is resolved the instant it is fired. If nothing that stops bullets is in the
//     way, it hits with a chance (accuracy x cover x action modifier) and then takes a flat BulletDamage off the
//     target's own Health. A soldier whose Health reaches 0 dies on the spot.
// Then: medics heal wounded soldiers every few seconds.
//
// Damage model (the agreed rules): every soldier has its own Health (100). Each bullet that hits
// does 5 damage, whatever the distance or the shooter. The "squad health" shown on screen is just the
// total of its soldiers' Health as a percentage (Main.RecalculatePools). The bullet sprite is drawn flying
// to where the shot stopped; the damage has already been dealt when it is fired.
//
// This is a "static class": there's only one, and it keeps no per-soldier data of its own — that lives
// in each Soldier. Healing and the Hold bonus come from data/battle_rules.tres (BattleRules.cs).
// =====================================================================================================
public static class Combat
{
    public const int SenseEveryTicks = 6;          // 30 ticks/s ÷ 6 = each soldier senses 5 times a second
    public const float HealFlashSeconds = 1.5f;    // length of the green healing animation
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

    // The longest vision of any class, read from the unit data files (so changing a class's vision in its
    // .tres file also changes how far soldiers are looked for when spotting).
    private static float _maxVisionPx;

    private static float MaxVisionPx
    {
        get
        {
            if (_maxVisionPx == 0)
            {
                _maxVisionPx = Mathf.Max(UnitStats.For(UnitClass.Rifleman).VisionPx,
                                         Mathf.Max(UnitStats.For(UnitClass.MachineGunner).VisionPx, UnitStats.For(UnitClass.Medic).VisionPx));
            }
            return _maxVisionPx;
        }
    }

    private static long _tick;        // how many ticks this battle has run
    private static float _healTimer;  // seconds since the last heal

    // Main.cs calls this when a battle starts (also after "Play again"), so nothing carries over.
    public static void Reset()
    {
        _tick = 0;
        _healTimer = 0;
        _defendSpots.Clear();
        _defendBatchTime = -10; // else the next battle's early BattleTime is "before" the old batch and the list never clears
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
        main.RecalculatePools();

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
        if (soldier.UsesTree && main.EnemyAiEnabled) SoldierTree.Run(soldier, main);
        else DecideMovement(soldier, main);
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
            if (soldier.Behavior == Behavior.Attack || soldier.Behavior == Behavior.Advance) searchRadius = Mathf.Max(SeekRangePx, soldier.Stats.RangePx);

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

    // Is the soldier in the middle of a player order that ends by itself? Walking to a clicked spot ends on
    // arrival, attacking one named enemy when it dies, Capture when the zone it started on is ours. Fire at will,
    // Fire at will, Defend and plain Rush never end, so a Shift order after them starts at once.
    public static bool OrderInProgress(Soldier soldier, Main main)
    {
        if (soldier.ManualMove) return true;
        if (soldier.Behavior == Behavior.Attack && soldier.AttackTarget != null && !soldier.AttackTarget.Dead) return true;
        if (soldier.Behavior == Behavior.Advance && soldier.HasAdvanceGoal) return true;
        if (soldier.Behavior == Behavior.Capture)
        {
            if (soldier.CommandZone == null) soldier.CommandZone = main.NearestZoneToTake(soldier.SimPos, soldier.IsEnemy);
            return soldier.CommandZone.HeldBy != Side.Friendly;
        }
        return false;
    }

    private static void DecideMovement(Soldier soldier, Main main)
    {
        // Walking to a spot the player clicked: don't interrupt. Once there, go back to the normal behaviour.
        if (soldier.ManualMove)
        {
            if (soldier.IsMoving) return;
            soldier.ManualMove = false;
        }

        // Orders the player queued with Shift: start the next one when the current one is finished.
        if (soldier.OrderQueue != null && soldier.OrderQueue.Count > 0 && !OrderInProgress(soldier, main))
        {
            PlayerOrder next = soldier.OrderQueue[0];
            soldier.OrderQueue.RemoveAt(0);
            soldier.ExecuteOrder(main.Map, next);
            return; // let the new order start before the behaviour code below can change the route
        }

        if (soldier.Behavior == Behavior.Attack)
        {
            // Rush: keep running until close (BattleRules.RushCloseMeters), not just until the weapon reaches.
            bool nothingToChase = soldier.Target == null;
            bool canShootFromHere = soldier.TargetInRange && soldier.TargetClearShot && IsWithin(soldier, BattleRules.Current.RushCloseMeters * Map.CellPx);
            if (nothingToChase)
            {
                // Nobody spotted: run toward the nearest zone its side does not hold, until an enemy shows up.
                WalkToZoneSpot(soldier, main);
            }
            else if (canShootFromHere)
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
            WalkToZoneSpot(soldier, main);
        }
        else if (soldier.Behavior == Behavior.Advance)
        {
            AdvanceStep(soldier, main);
        }
        else if (soldier.Behavior == Behavior.Defend)
        {
            if (!soldier.DefendSpotChosen) ChooseDefendSpot(soldier, main);
        }
        // Fire at will and Hold don't move.
    }

    // Each soldier has its own spot on its side's half of the nearest zone its side does not hold yet.
    // Walk there if standing still and more than 1.5 m away (used by Capture and by Rush with nobody spotted).
    private static void WalkToZoneSpot(Soldier soldier, Main main)
    {
        Objective zone = main.NearestZoneToTake(soldier.SimPos, soldier.IsEnemy);
        Vector2 spot = main.Map.NearestWalkable(zone.SpotFor(soldier.Serial, soldier.IsEnemy));
        if (!soldier.IsMoving && soldier.SimPos.DistanceSquaredTo(spot) > 24 * 24) soldier.MoveTo(main.Map, spot);
    }

    // Bounding (used by Advance, the player's fall back and the AI's fall back and assault): a squad takes
    // turns, half moves while the other half covers. This says which half (0 or 1) a member belongs to right
    // now; the halves swap every boundSeconds. Each caller decides which half moves.
    public static int BoundGroup(int memberNumber, double battleTime, float boundSeconds)
    {
        int swaps = (int)(battleTime / boundSeconds);
        return (memberNumber + swaps) & 1;
    }

    private static bool IsWithin(Soldier soldier, float distancePx)
    {
        if (soldier.Target == null) return false;
        return soldier.SimPos.DistanceSquaredTo(soldier.Target.SimPos) <= distancePx * distancePx;
    }

    // ---- Advance: moving in bounds ----

    private const float ArrivalPx = 48f; // an Advance goal counts as reached within 3 m

    // Walks toward the goal point (attack-move, fall back) or, without one, toward the nearest spotted enemy.
    // While this soldier has a clear shot the soldiers take turns: half (by serial number) move for BoundSeconds
    // while the other half stand and shoot, then they swap, so the group keeps firing while it closes in.
    // With no enemy to shoot at everyone just walks.
    private static void AdvanceStep(Soldier soldier, Main main)
    {
        BattleRules rules = BattleRules.Current;
        Vector2 goal;
        if (soldier.HasAdvanceGoal)
        {
            if (soldier.SimPos.DistanceTo(soldier.AdvanceGoal) <= ArrivalPx)
            {
                // Arrived: an attack-move goes back to fire at will, a fall back digs in.
                soldier.Stop();
                if (soldier.FallingBack) soldier.SetBehavior(Behavior.Defend);
                else soldier.SetBehavior(Behavior.FireAtWill);
                return;
            }
            goal = soldier.AdvanceGoal;
        }
        else if (soldier.Target != null)
        {
            goal = soldier.Target.SimPos;
            if (IsWithin(soldier, rules.AdvanceStopFraction * soldier.Stats.RangePx) && soldier.TargetClearShot)
            {
                if (soldier.IsMoving) soldier.Stop();
                return;
            }
        }
        else
        {
            if (soldier.IsMoving) soldier.Stop(); // nobody in sight and nowhere to go
            return;
        }

        bool engaged = soldier.Target != null && soldier.TargetInRange && soldier.TargetClearShot;
        if (engaged)
        {
            if (BoundGroup(soldier.Serial, main.BattleTime, rules.BoundSeconds) == 1)
            {
                if (soldier.IsMoving) soldier.Stop(); // this half covers the other half
                return;
            }
        }

        bool goalMoved = soldier.MoveGoal.DistanceSquaredTo(goal) > 32 * 32;
        if (!soldier.IsMoving || goalMoved) soldier.MoveTo(main.Map, goal);
    }

    // ---- Defend: find cover ----

    private static readonly List<Vector2> _defendSpots = new List<Vector2>(); // spots chosen in the current batch
    private static double _defendBatchTime = -10;

    // Steps to the best cover within BattleRules.DefendCoverSearchMeters, against the enemy we can see or else
    // the direction we were last sent. Soldiers ordered at the same moment spread over different spots.
    private static void ChooseDefendSpot(Soldier soldier, Main main)
    {
        soldier.DefendSpotChosen = true;
        if (main.BattleTime - _defendBatchTime > 1.0)
        {
            _defendSpots.Clear();
            _defendBatchTime = main.BattleTime;
        }

        Vector2 threat = soldier.SimPos + soldier.Facing * 30f * Map.CellPx;
        if (soldier.Target != null) threat = soldier.Target.SimPos;

        float radiusPx = BattleRules.Current.DefendCoverSearchMeters * Map.CellPx;
        Vector2 spot = CoverSearch.FindHoldSpot(main.Map, soldier.SimPos, radiusPx, threat, _defendSpots);
        _defendSpots.Add(spot);
        if (soldier.SimPos.DistanceSquaredTo(spot) > 24 * 24) soldier.MoveTo(main.Map, spot);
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
        if (soldier.Dead) return; // killed earlier in this same tick

        Soldier target = soldier.Target;

        // Soldiers don't shoot while walking, and need a living target in range.
        if (soldier.IsMoving || target == null || target.Dead || !soldier.TargetInRange)
        {
            soldier.BurstLeft = 0;
            return;
        }

        // Ambush: wait in silence until the squad opens fire.
        if (soldier.HoldFire)
        {
            soldier.BurstLeft = 0;
            return;
        }

        // One shot every ShotInterval seconds, or bursts for machine guns.
        soldier.FireCooldown -= seconds;
        if (soldier.FireCooldown > 0) return;

        // Fire the bullet sprite; it says whether bullet-stopping cover is in the way (then the shot can't hit).
        bool blocked = main.Bullets.Fire(soldier.SimPos, target.SimPos, soldier.IsEnemy, soldier.Stats.BulletSize);
        if (!blocked) ResolveShot(soldier, target, main);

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

    // Hitscan: decides right now whether this shot hits, and if so takes BulletDamage off the target.
    private static void ResolveShot(Soldier shooter, Soldier target, Main main)
    {
        float cover = main.Map.CoverModifier(target.SimPos, shooter.SimPos);
        float hitChance = HitChance(shooter.Stats, cover, ActionModifier(target));
        if (shooter.IsDugIn) hitChance *= BattleRules.Current.DugInAccuracyBonus;
        if (GD.Randf() >= hitChance) return; // missed

        float damage = shooter.Stats.BulletDamage;
        target.Health -= damage;
        target.QueueRedraw(); // show the new health bar
        shooter.DamageDealt += damage;

        if (target.Health <= 0)
        {
            target.Health = 0;
            target.Kill();
            GameLog.CountDeath(target.IsEnemy, target.Class); // written as one summary line every few seconds
        }
    }

    // Chance (0 to 1) that one shot hits: the shooter's accuracy, reduced by the target's cover and by Hold.
    // Public so the HUD can use it.
    public static float HitChance(UnitStats shooter, float coverModifier, float actionModifier)
    {
        return shooter.Accuracy * coverModifier * actionModifier;
    }

    public static int CountAlive(bool enemySide)
    {
        int alive = 0;
        foreach (Soldier soldier in Soldier.All)
        {
            if (soldier.IsEnemy == enemySide) alive++;
        }
        return alive;
    }

    private static float ActionModifier(Soldier target)
    {
        BattleRules rules = BattleRules.Current;
        if (target.Behavior == Behavior.Hold && !target.IsMoving) return rules.HoldModifier;
        if (target.IsDugIn) return rules.DugInHitModifier;
        if (target.Behavior == Behavior.Attack && target.IsMoving) return rules.RushExposedModifier;
        if (target.Behavior == Behavior.Advance && target.IsMoving) return rules.AdvanceMovingModifier;
        return 1f;
    }

    // ---- Healing ----

    private static void Heal(Main main, float seconds)
    {
        _healTimer += seconds;
        float interval = BattleRules.Current.HealIntervalSeconds;
        if (_healTimer < interval) return;
        _healTimer -= interval;

        HealSide(false);
        HealSide(true);
    }

    // Every living medic of one side restores HealHpPerMedic to the most wounded living soldier of its side
    // (itself included). Where the medic stands does not matter. A medic only flashes green and logs a line
    // if there was somebody to heal.
    private static void HealSide(bool enemySide)
    {
        float healPerMedic = BattleRules.Current.HealHpPerMedic;
        foreach (Soldier medic in Soldier.All)
        {
            if (medic.Class != UnitClass.Medic || medic.IsEnemy != enemySide) continue;

            Soldier mostWounded = null;
            float biggestMissing = 0;
            foreach (Soldier soldier in Soldier.All)
            {
                if (soldier.IsEnemy != enemySide) continue;
                float missing = soldier.Stats.MaxHealth - soldier.Health;
                if (missing > biggestMissing)
                {
                    biggestMissing = missing;
                    mostWounded = soldier;
                }
            }
            if (mostWounded == null) continue; // the whole side is at full health

            float healed = Mathf.Min(healPerMedic, biggestMissing);
            mostWounded.Health += healed;
            mostWounded.QueueRedraw();
            medic.HealFlash = HealFlashSeconds;
            GameLog.CountHeal(enemySide, healed);
        }
    }
}
