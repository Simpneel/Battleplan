using Godot;
using System.Collections.Generic;

// =====================================================================================================
// SoldierTree — the behaviour tree every enemy soldier runs ("layer 3" of the enemy AI), and the small
// condition and action nodes it is built from.
//
// Combat.Sense calls SoldierTree.Run for each enemy soldier on its sensing turn (5 times a second).
// The tree reads the soldier's squad order (set by SquadBrain.cs) and decides where the soldier should be:
// stand still, or walk somewhere. Walking and standing are the soldier's only levers; aiming and shooting
// stay in Combat.cs (a soldier shoots when it stands still with a target in range).
//
// The tree, top to bottom (the first branch that works wins):
//   1. FallBack order ........ move to the rally point; one half of the squad covers while the other moves
//   2. Medic ................. stand a few metres behind the squad
//   3. Flank order ........... wait, then walk the route (no stopping to shoot)
//   4. Flanked ............... a spotted enemy shoots from a side away from the target: step to cover facing it
//   4. Assault, clear shot ... bounding: half the squad (by SquadIndex) stands and fires, the other half advances
//   5. Has a clear shot ...... stand and fire
//   6. Assault or Flank ...... flanked (a spotted enemy shoots from a side away from the target): step to cover facing it
//   7. Lone soldier .......... its squad is gone: walk to the nearest squad that has enough soldiers
//   8. Assault, wounded ...... pull back to the squad instead of advancing
//   9. Assault, crowded ...... step away from a cluster of friends
//  10. Assault order ......... if the target is in range but blocked, step to a spot with a clear shot;
//                              otherwise walk toward the objective
//  11. Machine gun, Hold ..... pick a firing spot with a long clear lane (then the next branch walks there)
//  12. Hold / Ambush, wounded  walk to a medic within 15 m
//  13. Hold / Ambush order ... go to the firing spot chosen for this soldier
//  14. Reinforce order ....... walk to the squad being helped
//  15. Otherwise ............. stand
// =====================================================================================================
public static class SoldierTree
{
    private const float StopRadiusPx = 28f; // a soldier within this distance of its goal counts as arrived

    private static readonly BtNode _root = BuildTree();

    // Lists reused every time (no new lists in the sensing code).
    private static readonly List<int> _nearby = new List<int>();
    private static readonly List<Vector2> _noSpots = new List<Vector2>(); // never filled: "no spots already taken"

    // Runs the tree for one soldier, then sets how dug in it is: soldiers in a Hold or Ambush squad use
    // the Hold behaviour (harder to hit while standing still), everyone else Fire at will.
    public static void Run(Soldier soldier, Main main)
    {
        Squad squad = soldier.Squad;
        if (squad == null || soldier.Dead) return;

        _root.Tick(soldier, main);

        if (squad.Order == SquadOrder.Hold || squad.Order == SquadOrder.Ambush) soldier.Behavior = Behavior.Hold;
        else soldier.Behavior = Behavior.FireAtWill;
    }

    private static BtNode BuildTree()
    {
        BtSelector assaultMoves = new BtSelector();
        assaultMoves.Add(new BtSequence().Add(new CondTargetBlocked()).Add(new ActReposition()));
        assaultMoves.Add(new ActAdvance());

        BtSelector root = new BtSelector();
        root.Add(new BtSequence().Add(new CondOrder(SquadOrder.FallBack, SquadOrder.FallBack)).Add(new ActFallBack()));
        root.Add(new BtSequence().Add(new CondClass(UnitClass.Medic)).Add(new ActMedic()));
        root.Add(new BtSequence().Add(new CondOrder(SquadOrder.Flank, SquadOrder.Flank)).Add(new ActFlank()));
        root.Add(new BtSequence().Add(new CondOrder(SquadOrder.Assault, SquadOrder.Assault)).Add(new CondHasClearShot()).Add(new ActBoundAssault()));
        root.Add(new BtSequence().Add(new CondHasClearShot()).Add(new ActStand()));
        root.Add(new BtSequence().Add(new CondOrder(SquadOrder.Assault, SquadOrder.Flank)).Add(new ActRelocateFlank()));
        root.Add(new BtSequence().Add(new CondLone()).Add(new ActJoinSquad()));
        root.Add(new BtSequence().Add(new CondOrder(SquadOrder.Assault, SquadOrder.Assault)).Add(new CondWounded()).Add(new ActPullBack()));
        root.Add(new BtSequence().Add(new CondOrder(SquadOrder.Assault, SquadOrder.Assault)).Add(new ActSpread()));
        root.Add(new BtSequence().Add(new CondOrder(SquadOrder.Assault, SquadOrder.Assault)).Add(assaultMoves));
        root.Add(new BtSequence().Add(new CondOrder(SquadOrder.Hold, SquadOrder.Ambush)).Add(new CondClass(UnitClass.MachineGunner)).Add(new ActPrepareOverwatch()));
        root.Add(new BtSequence().Add(new CondOrder(SquadOrder.Hold, SquadOrder.Ambush)).Add(new CondWounded()).Add(new ActPullToMedic()));
        root.Add(new BtSequence().Add(new CondOrder(SquadOrder.Hold, SquadOrder.Ambush)).Add(new ActGoToSpot()));
        root.Add(new BtSequence().Add(new CondOrder(SquadOrder.Reinforce, SquadOrder.Reinforce)).Add(new ActReinforce()));
        root.Add(new ActStand());
        return root;
    }

    // Where an Assault soldier walks: its own spot in the zone, or the squad's target point.
    private static Vector2 AssaultGoal(Soldier soldier)
    {
        Squad squad = soldier.Squad;
        if (squad.TargetIsZone) return squad.Zone.SpotFor(soldier.Serial, soldier.IsEnemy);
        return squad.TargetPoint + soldier.AiOffset;
    }

    // ---- Shared helpers ----

    private static bool HasClearShot(Soldier soldier)
    {
        return soldier.Target != null && !soldier.Target.Dead && soldier.TargetInRange && soldier.TargetClearShot;
    }

    // Walks the soldier toward 'goal' (the nearest walkable spot to it). Returns Success once it has arrived
    // and stopped, Running while it walks. It only asks for a new route when the soldier isn't walking or the
    // goal has moved more than 2 m, so calling it five times a second doesn't search for a path every time.
    private static BtStatus GoTo(Soldier soldier, Main main, Vector2 goal, float stopRadiusPx)
    {
        goal = main.Map.NearestWalkable(goal);
        if (soldier.SimPos.DistanceSquaredTo(goal) <= stopRadiusPx * stopRadiusPx)
        {
            if (soldier.IsMoving) soldier.Stop();
            return BtStatus.Success;
        }

        bool goalMoved = soldier.MoveGoal.DistanceSquaredTo(goal) > 32 * 32;
        if (!soldier.IsMoving || goalMoved)
        {
            soldier.MoveTo(main.Map, goal);
            if (!soldier.IsMoving) return BtStatus.Failure; // no route (goal unreachable): let the next branch decide
        }
        return BtStatus.Running;
    }

    // ---- Conditions ----

    // True if the soldier's squad has one of these two orders (give the same order twice to test for one).
    private class CondOrder : BtNode
    {
        private readonly SquadOrder _first;
        private readonly SquadOrder _second;

        public CondOrder(SquadOrder first, SquadOrder second)
        {
            _first = first;
            _second = second;
        }

        public override BtStatus Tick(Soldier soldier, Main main)
        {
            SquadOrder order = soldier.Squad.Order;
            if (order == _first || order == _second) return BtStatus.Success;
            return BtStatus.Failure;
        }
    }

    private class CondClass : BtNode
    {
        private readonly UnitClass _unitClass;

        public CondClass(UnitClass unitClass)
        {
            _unitClass = unitClass;
        }

        public override BtStatus Tick(Soldier soldier, Main main)
        {
            if (soldier.Class == _unitClass) return BtStatus.Success;
            return BtStatus.Failure;
        }
    }

    // Is there a target in weapon range with no bullet-stopping cover in the way?
    private class CondHasClearShot : BtNode
    {
        public override BtStatus Tick(Soldier soldier, Main main)
        {
            if (HasClearShot(soldier)) return BtStatus.Success;
            return BtStatus.Failure;
        }
    }

    // Is there a target in weapon range, but cover blocks the shot?
    private class CondTargetBlocked : BtNode
    {
        public override BtStatus Tick(Soldier soldier, Main main)
        {
            if (soldier.Target != null && !soldier.Target.Dead && soldier.TargetInRange && !soldier.TargetClearShot)
            {
                return BtStatus.Success;
            }
            return BtStatus.Failure;
        }
    }

    // Is this soldier the last one left of its squad (so it has no squad to fight with)?
    private class CondLone : BtNode
    {
        public override BtStatus Tick(Soldier soldier, Main main)
        {
            if (soldier.Squad.AliveCount <= 1) return BtStatus.Success;
            return BtStatus.Failure;
        }
    }

    // Is this soldier badly hurt (below WoundedFraction of its maximum Health)?
    private class CondWounded : BtNode
    {
        public override BtStatus Tick(Soldier soldier, Main main)
        {
            if (soldier.Health < soldier.Stats.MaxHealth * SoldierRules.Current.WoundedFraction) return BtStatus.Success;
            return BtStatus.Failure;
        }
    }

    // ---- Actions ----

    private class ActStand : BtNode
    {
        public override BtStatus Tick(Soldier soldier, Main main)
        {
            if (soldier.IsMoving) soldier.Stop();
            return BtStatus.Success;
        }
    }

    // Retreat to the rally point. In each pair of soldiers one covers (stands and fires if it has a shot)
    // while the other moves; they swap every AiRules.BoundSeconds.
    private class ActFallBack : BtNode
    {
        public override BtStatus Tick(Soldier soldier, Main main)
        {
            Squad squad = soldier.Squad;
            int swaps = (int)(main.BattleTime / AiRules.Current.BoundSeconds);
            int group = (soldier.SquadIndex + swaps) % 2;
            if (group == 0 && HasClearShot(soldier))
            {
                if (soldier.IsMoving) soldier.Stop();
                return BtStatus.Success;
            }
            return GoTo(soldier, main, squad.RallyPoint + soldier.AiOffset, StopRadiusPx);
        }
    }

    // Medics stand a few metres (MedicBehindMeters) behind the squad, on the side away from the enemy (toward the rally point).
    private class ActMedic : BtNode
    {
        public override BtStatus Tick(Soldier soldier, Main main)
        {
            Squad squad = soldier.Squad;
            if (squad.Order == SquadOrder.Flank && squad.FlankWaiting)
            {
                if (soldier.IsMoving) soldier.Stop();
                return BtStatus.Success;
            }

            Vector2 behind = squad.Centre + (squad.RallyPoint - squad.Centre).Normalized() * AiRules.Current.MedicBehindPx;
            return GoTo(soldier, main, behind, 3 * StopRadiusPx);
        }
    }

    // Wait for the partner squad to start fighting, then walk the route waypoint by waypoint.
    private class ActFlank : BtNode
    {
        public override BtStatus Tick(Soldier soldier, Main main)
        {
            Squad squad = soldier.Squad;
            if (squad.FlankWaiting || squad.RouteIndex >= squad.Route.Length)
            {
                if (soldier.IsMoving) soldier.Stop();
                return BtStatus.Success;
            }
            return GoTo(soldier, main, squad.Route[squad.RouteIndex] + soldier.AiOffset, StopRadiusPx);
        }
    }

    // Walk toward the squad's objective: this soldier's own spot in the capture zone, or the target point.
    private class ActAdvance : BtNode
    {
        public override BtStatus Tick(Soldier soldier, Main main)
        {
            return GoTo(soldier, main, AssaultGoal(soldier), StopRadiusPx);
        }
    }

    // Assault with a clear shot: bounding, as the player's Advance does. Half the squad (by a count that
    // flips every AssaultBoundSeconds) stands and fires; the other half walks on. Soldiers in the walking
    // half that cannot walk (no route) fall through to the normal stand-and-fire branch.
    private class ActBoundAssault : BtNode
    {
        public override BtStatus Tick(Soldier soldier, Main main)
        {
            SoldierRules rules = SoldierRules.Current;
            if (!rules.EnableBounding) return BtStatus.Failure;
            if (soldier.Target == null) return BtStatus.Failure;
            // Close in, everyone stands and fires (bounding halves the shooters, so it is only used at range).
            if (soldier.SimPos.DistanceTo(soldier.Target.SimPos) <= rules.BoundMinRangeFraction * soldier.Stats.RangePx) return BtStatus.Failure;
            int swaps = (int)(main.BattleTime / rules.AssaultBoundSeconds);
            int group = (soldier.SquadIndex + swaps) % 2;
            if (group == 0)
            {
                if (soldier.IsMoving) soldier.Stop();
                return BtStatus.Success;
            }
            return GoTo(soldier, main, AssaultGoal(soldier), StopRadiusPx);
        }
    }

    // Wounded in an assault: walk back to the middle of the squad and stay there.
    private class ActPullBack : BtNode
    {
        public override BtStatus Tick(Soldier soldier, Main main)
        {
            if (!SoldierRules.Current.EnableWoundedPullBack) return BtStatus.Failure;
            return GoTo(soldier, main, soldier.Squad.Centre, StopRadiusPx);
        }
    }

    // The squad is gone except for this soldier: walk to the nearest friendly squad that has enough soldiers.
    // Fails (so the soldier stands) if there is no such squad in range.
    private class ActJoinSquad : BtNode
    {
        public override BtStatus Tick(Soldier soldier, Main main)
        {
            if (!SoldierRules.Current.EnableJoinSquad) return BtStatus.Failure;
            if (main.BattleTime < soldier.AiNextSearchTime) return BtStatus.Failure; // resting after a join
            UnitIndex units = main.Units;
            units.Near(soldier.SimPos, SoldierRules.Current.JoinRadiusPx, _nearby);
            Squad best = null;
            float bestDistanceSquared = float.MaxValue;
            foreach (int index in _nearby)
            {
                if (units.Enemy[index] != soldier.IsEnemy) continue;
                Soldier other = units.Units[index];
                if (other.Dead || other.Squad == null || other.Squad == soldier.Squad) continue;
                if (other.Squad.AliveCount < SoldierRules.Current.JoinMinSize) continue;
                float distanceSquared = units.Pos[index].DistanceSquaredTo(soldier.SimPos);
                if (distanceSquared < bestDistanceSquared)
                {
                    bestDistanceSquared = distanceSquared;
                    best = other.Squad;
                }
            }
            if (best == null) return BtStatus.Failure;
            Vector2 joinGoal = best.Centre + soldier.AiOffset;
            if (soldier.SimPos.DistanceTo(joinGoal) <= SoldierRules.Current.JoinArrivalPx)
            {
                // Arrived: rest here for a while, and run the soldier's own order meanwhile (no re-join each tick).
                soldier.AiNextSearchTime = main.BattleTime + SoldierRules.Current.JoinRestSeconds;
                return BtStatus.Failure;
            }
            return GoTo(soldier, main, joinGoal, StopRadiusPx);
        }
    }

    // Flanked: a spotted enemy is shooting from a side away from the target (more than 90 degrees from it,
    // within FlankRadius). The soldier steps to cover that faces the flanker. Searches at most once per
    // FlankCooldownSeconds; while walking in the cooldown it keeps walking.
    private class ActRelocateFlank : BtNode
    {
        public override BtStatus Tick(Soldier soldier, Main main)
        {
            SoldierRules rules = SoldierRules.Current;
            if (!rules.EnableFlankRelocation) return BtStatus.Failure;
            Soldier target = soldier.Target;
            if (target == null || target.Dead || !soldier.TargetInRange) return BtStatus.Failure;

            double now = main.BattleTime;
            if (now < soldier.AiNextSearchTime)
            {
                if (soldier.IsMoving) return GoTo(soldier, main, soldier.MoveGoal, StopRadiusPx); // keep walking to the spot already chosen
                return BtStatus.Failure;
            }

            Vector2 flanker;
            if (!FindFlanker(soldier, target, main, out flanker)) return BtStatus.Failure;
            soldier.AiNextSearchTime = now + rules.FlankCooldownSeconds;
            Vector2 spot = CoverSearch.FindHoldSpot(main.Map, soldier.SimPos, rules.FlankSearchPx, flanker, _noSpots);
            return GoTo(soldier, main, spot, StopRadiusPx);
        }
    }

    // Finds an opponent within FlankRadius that the other side can see and that stands on the far side of
    // the soldier from its target. Fills 'flanker' with its position.
    private static bool FindFlanker(Soldier soldier, Soldier target, Main main, out Vector2 flanker)
    {
        UnitIndex units = main.Units;
        units.Near(soldier.SimPos, SoldierRules.Current.FlankRadiusPx, _nearby);
        Vector2 toTarget = target.SimPos - soldier.SimPos;
        flanker = Vector2.Zero;
        foreach (int index in _nearby)
        {
            if (units.Enemy[index] == soldier.IsEnemy) continue; // same side
            Soldier other = units.Units[index];
            if (other == target || other.Dead || !Combat.Spotted(other)) continue;
            Vector2 toOther = units.Pos[index] - soldier.SimPos;
            if (toOther.Dot(toTarget) >= 0) continue; // on the same side as the target
            flanker = units.Pos[index];
            return true;
        }
        return false;
    }

    // Crowded: at least SpreadMinAllies living friends within SpreadRadius. Walks one step directly away from
    // the crowd's middle, at most once per SpreadCooldownSeconds (while walking in the cooldown it keeps walking).
    private class ActSpread : BtNode
    {
        public override BtStatus Tick(Soldier soldier, Main main)
        {
            SoldierRules rules = SoldierRules.Current;
            if (!rules.EnableSpread) return BtStatus.Failure;

            double now = main.BattleTime;
            if (now < soldier.AiNextSearchTime)
            {
                if (soldier.IsMoving) return GoTo(soldier, main, soldier.MoveGoal, StopRadiusPx); // keep walking to the step already chosen
                return BtStatus.Failure;
            }

            Vector2 crowdMiddle;
            if (!FindCrowd(soldier, main, out crowdMiddle)) return BtStatus.Failure;
            soldier.AiNextSearchTime = now + rules.SpreadCooldownSeconds;

            Vector2 away = soldier.SimPos - crowdMiddle;
            Vector2 direction = Vector2.FromAngle(soldier.Serial); // used when standing exactly on the middle
            if (away.LengthSquared() >= 1f) direction = away.Normalized();
            return GoTo(soldier, main, soldier.SimPos + direction * rules.SpreadStepPx, StopRadiusPx);
        }
    }

    // Fills 'middle' with the average position of the friends close to 'soldier'. Returns false if there are too few.
    private static bool FindCrowd(Soldier soldier, Main main, out Vector2 middle)
    {
        UnitIndex units = main.Units;
        units.Near(soldier.SimPos, SoldierRules.Current.SpreadRadiusPx, _nearby);
        Vector2 sum = Vector2.Zero;
        int allies = 0;
        foreach (int index in _nearby)
        {
            if (units.Enemy[index] != soldier.IsEnemy) continue; // opponents
            if (units.Units[index] == soldier) continue;
            sum += units.Pos[index];
            allies++;
        }
        middle = soldier.SimPos;
        if (allies < SoldierRules.Current.SpreadMinAllies) return false;
        middle = sum / allies;
        return true;
    }

    // Wounded in Hold or Ambush: walk to the nearest living medic of its side within WoundedMedicRadius (the
    // medic heals the most wounded soldier of its side). Fails when no medic is near, so the soldier keeps its spot.
    private class ActPullToMedic : BtNode
    {
        public override BtStatus Tick(Soldier soldier, Main main)
        {
            if (!SoldierRules.Current.EnableWoundedPullBack) return BtStatus.Failure;
            UnitIndex units = main.Units;
            units.Near(soldier.SimPos, SoldierRules.Current.WoundedMedicRadiusPx, _nearby);
            Vector2 medicPos = Vector2.Zero;
            float bestDistanceSquared = float.MaxValue;
            bool found = false;
            foreach (int index in _nearby)
            {
                if (units.Enemy[index] != soldier.IsEnemy) continue; // opponents
                Soldier other = units.Units[index];
                if (other.Dead || other.Class != UnitClass.Medic) continue;
                float distanceSquared = units.Pos[index].DistanceSquaredTo(soldier.SimPos);
                if (distanceSquared < bestDistanceSquared)
                {
                    bestDistanceSquared = distanceSquared;
                    medicPos = units.Pos[index];
                    found = true;
                }
            }
            if (!found) return BtStatus.Failure;
            return GoTo(soldier, main, medicPos, StopRadiusPx);
        }
    }

    // Machine gun overwatch: every OverwatchRecheckSeconds, pick a cell near its firing spot with the longest
    // clear lane toward the squad's contacts, and store it as the firing spot. Always returns Failure: it only
    // prepares, so the next branch (Hold / Ambush walk to the firing spot) does the walking.
    private class ActPrepareOverwatch : BtNode
    {
        public override BtStatus Tick(Soldier soldier, Main main)
        {
            SoldierRules rules = SoldierRules.Current;
            if (!rules.EnableOverwatch) return BtStatus.Failure;
            Squad squad = soldier.Squad;
            if (squad.Contacts == 0) return BtStatus.Failure; // nothing to look down a lane at

            double now = main.BattleTime;
            if (now < soldier.AiNextSearchTime) return BtStatus.Failure;
            soldier.AiNextSearchTime = now + rules.OverwatchRecheckSeconds;

            Vector2 centre = squad.HoldPoint + soldier.AiOffset;
            if (soldier.HasAiGoal) centre = soldier.AiGoal;
            Vector2 spot;
            if (!CoverSearch.FindOverwatchSpot(main.Map, centre, squad.ContactCentre, rules.OverwatchSearchPx, soldier.Stats.RangePx, out spot)) return BtStatus.Failure;
            soldier.AiGoal = spot;
            soldier.HasAiGoal = true;
            return BtStatus.Failure;
        }
    }

    // The target is in range but cover blocks the shot: look for a nearby spot with a clear shot and step
    // there. Fails (so the soldier simply advances) if there is none, and searches at most every 1.5 s.
    private class ActReposition : BtNode
    {
        public override BtStatus Tick(Soldier soldier, Main main)
        {
            double now = main.BattleTime;
            if (now < soldier.AiNextSearchTime)
            {
                if (soldier.IsMoving) return BtStatus.Running; // still walking to the spot found earlier
                return BtStatus.Failure;
            }
            soldier.AiNextSearchTime = now + 1.5;

            Vector2 spot;
            bool found = CoverSearch.FindFiringSpot(main.Map, soldier.SimPos, soldier.Target.SimPos,
                                                    AiRules.Current.CoverSearchPx, soldier.Stats.RangePx, out spot);
            if (!found) return BtStatus.Failure;
            return GoTo(soldier, main, spot, StopRadiusPx); // must exceed the 18 px separation push, or soldiers re-path forever
        }
    }

    // Go to the firing spot SquadBrain picked for this soldier (or, if none, its place in the hold area).
    private class ActGoToSpot : BtNode
    {
        public override BtStatus Tick(Soldier soldier, Main main)
        {
            Squad squad = soldier.Squad;
            Vector2 goal = squad.HoldPoint + soldier.AiOffset;
            if (soldier.HasAiGoal) goal = soldier.AiGoal;
            return GoTo(soldier, main, goal, StopRadiusPx);
        }
    }

    private class ActReinforce : BtNode
    {
        public override BtStatus Tick(Soldier soldier, Main main)
        {
            Squad target = soldier.Squad.ReinforceTarget;
            if (target == null || target.AliveCount == 0)
            {
                if (soldier.IsMoving) soldier.Stop();
                return BtStatus.Success;
            }
            return GoTo(soldier, main, target.Centre + soldier.AiOffset, StopRadiusPx);
        }
    }
}
