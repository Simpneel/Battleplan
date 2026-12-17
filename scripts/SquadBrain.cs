using Godot;
using System.Collections.Generic;

// =====================================================================================================
// SquadBrain — decides when each enemy squad switches order ("layer 2" of the enemy AI).
//
// Once a second (AiRules.ThinkSeconds) it does two passes over every enemy squad:
//   1. UpdateStats:  count the living members, work out strength, which enemies the squad has spotted
//                    (its "contacts"), and how many members have a clear shot.
//   2. Think:        apply the switching rules for the squad's current order (see the Think... methods).
// A new order is kept for at least AiRules.MinSecondsInOrder so squads don't flicker between orders.
//
// The soldiers do not decide any of this. They read squad.Order and carry it out (SoldierTree.cs).
// All the thresholds live in data/ai_rules.tres.
// =====================================================================================================
public static class SquadBrain
{
    public static readonly List<Squad> Squads = new List<Squad>();

    private static float _timeSinceThink;

    // Main.cs calls this when a battle starts (also after "Play again"), so nothing carries over.
    public static void Reset()
    {
        Squads.Clear();
        _timeSinceThink = 0;
    }

    // Registers a squad whose Order, places and members are already filled in, and starts that order.
    public static void Add(Squad squad, Main main)
    {
        Squads.Add(squad);
        BeginOrder(squad, main, squad.Order);
    }

    public static void Tick(Main main, float seconds)
    {
        if (!main.EnemyAiEnabled) return;

        AiRules rules = AiRules.Current;
        _timeSinceThink += seconds;
        if (_timeSinceThink < rules.ThinkSeconds) return;
        _timeSinceThink = 0;

        double now = main.BattleTime;
        for (int i = Squads.Count - 1; i >= 0; i--)
        {
            UpdateStats(Squads[i], main, now);
            if (Squads[i].AliveCount == 0)
            {
                if (Squads[i].MergedInto != "") Log(Squads[i], "merged into " + Squads[i].MergedInto);
                else Log(Squads[i], "wiped out");
                Squads.RemoveAt(i); // (other squads still know it as AliveCount 0)
            }
        }
        for (int i = 0; i < Squads.Count; i++)
        {
            Think(Squads[i], main, now);
        }
    }

    // ---- Pass 1: numbers ----

    private static void UpdateStats(Squad squad, Main main, double now)
    {
        AiRules rules = AiRules.Current;

        for (int i = squad.Members.Count - 1; i >= 0; i--)
        {
            if (squad.Members[i].Dead) squad.Members.RemoveAt(i);
        }
        if (squad.Members.Count == 0) return;

        Vector2 positionSum = Vector2.Zero;
        float health = 0;
        int engaged = 0;
        foreach (Soldier member in squad.Members)
        {
            positionSum += member.SimPos;
            health += member.Health;
            if (member.Target != null && !member.Target.Dead && member.TargetInRange && member.TargetClearShot) engaged++;
        }
        squad.Centre = positionSum / squad.Members.Count;
        squad.Strength = health / squad.StartHealth;
        squad.RecordStrength();
        squad.EngagedCount = engaged;

        // Contacts: opposing soldiers that this side has spotted, near the squad. (Only spotted ones: the AI
        // gets no information the player's fog would hide from a human.)
        float radiusSquared = rules.ContactRadiusPx * rules.ContactRadiusPx;
        int contacts = 0;
        Vector2 contactSum = Vector2.Zero;
        Vector2 directionSum = Vector2.Zero; // unit vectors from the squad to each contact (for the flank check)
        float nearestSquared = float.MaxValue;
        Vector2 nearestContact = Vector2.Zero;
        foreach (Soldier other in Soldier.All)
        {
            if (other.IsEnemy == squad.IsEnemy) continue;
            if (!Combat.Spotted(other)) continue;
            float distanceSquared = other.SimPos.DistanceSquaredTo(squad.Centre);
            if (distanceSquared > radiusSquared) continue;
            contacts++;
            contactSum += other.SimPos;
            directionSum += (other.SimPos - squad.Centre).Normalized();
            if (distanceSquared < nearestSquared)
            {
                nearestSquared = distanceSquared;
                nearestContact = other.SimPos;
            }
        }
        squad.Contacts = contacts;
        if (contacts > 0) squad.ContactCentre = contactSum / contacts; // otherwise keep the last known spot
        if (contacts > 0) squad.NearestContact = nearestContact;
        UpdateFlankAndRush(squad, rules, now, contacts, directionSum);

        if (engaged > 0)
        {
            squad.LastEngagedTime = now;
            if (squad.EngagedSince < 0) squad.EngagedSince = now;
        }
        else if (now - squad.LastEngagedTime > 2) // a two second grace period so a short gap isn't "not fighting"
        {
            squad.EngagedSince = -1;
        }

        if (squad.Partner == null && squad.PartnerName != "")
        {
            squad.Partner = FindByName(squad.PartnerName, squad.IsEnemy);
        }

        bool fighting = squad.Order == SquadOrder.Assault || squad.Order == SquadOrder.Hold || squad.Order == SquadOrder.Ambush;
        squad.RequestingHelp = fighting && (squad.Contacts > rules.ReinforceRatio * squad.AliveCount
                                            || (squad.Strength < rules.ReinforceHelpStrength && engaged > 0));
        // Enemies on two sides: ask for help even before it is losing (a squad already falling back does not).
        if (squad.Flanked && squad.Order != SquadOrder.FallBack) squad.RequestingHelp = true;
    }

    // Two-sided contacts (flank detection) and fast closing contacts (rush detection), worked out once a second.
    // Both only read numbers already at hand; no loop over soldiers here.
    private static void UpdateFlankAndRush(Squad squad, AiRules rules, double now, int contacts, Vector2 directionSum)
    {
        if (!rules.NewBehavioursEnabled)
        {
            squad.Flanked = false;
            squad.Rushing = false;
            return;
        }
        if (contacts > 0) squad.FlankSpread = 1f - directionSum.Length() / contacts;

        bool twoSided = contacts >= rules.FlankMinContacts && squad.FlankSpread >= rules.FlankSpreadThreshold;
        if (!twoSided)
        {
            squad.FlankedSince = -1;
            squad.Flanked = false;
        }
        else
        {
            if (squad.FlankedSince < 0) squad.FlankedSince = now;
            if (now - squad.FlankedSince >= rules.FlankSeconds) squad.Flanked = true;
        }

        // Rush: only a Hold squad counts (a walking squad closes on contacts by its own movement).
        float distance = -1;
        if (contacts > 0) distance = squad.ContactCentre.DistanceTo(squad.Centre);
        bool closingFast = squad.Order == SquadOrder.Hold && contacts >= rules.RushMinContacts
                           && distance >= 0 && squad.LastContactDistance >= 0
                           && squad.LastContactDistance - distance >= rules.RushClosingPx * rules.ThinkSeconds;
        squad.LastContactDistance = distance;
        if (!closingFast)
        {
            squad.RushSince = -1;
            squad.Rushing = false;
            return;
        }
        if (squad.RushSince < 0) squad.RushSince = now;
        if (now - squad.RushSince >= rules.RushSeconds) squad.Rushing = true;
    }

    private static Squad FindByName(string name, bool isEnemy)
    {
        foreach (Squad squad in Squads)
        {
            if (squad.IsEnemy == isEnemy && squad.Name == name) return squad;
        }
        return null;
    }

    // ---- Pass 2: switching rules ----

    private static void Think(Squad squad, Main main, double now)
    {
        if (squad.AliveCount == 0) return;
        AiRules rules = AiRules.Current;

        // Two states act at once, without the minimum time in order.
        if (squad.Order == SquadOrder.Flank && squad.FlankWaiting)
        {
            ThinkFlankWaiting(squad, main, now);
            return;
        }
        if (squad.Order == SquadOrder.Ambush && AmbushShouldFire(squad))
        {
            ReleaseAmbush(squad, now);
            return;
        }

        if (now - squad.OrderStartTime < rules.MinSecondsInOrder) return;
        if (TryRushResponse(squad, main)) return;
        if (TryFlankResponse(squad, main)) return;
        if (TryLaneEnd(squad, main)) return;
        if (TryRushLane(squad, main)) return;
        if (TryContestZone(squad, main, now)) return;
        if (TryReinforce(squad, main)) return;

        switch (squad.Order)
        {
            case SquadOrder.Assault: ThinkAssault(squad, main); break;
            case SquadOrder.Hold: ThinkHold(squad, main, now); break;
            case SquadOrder.Ambush: ThinkAmbush(squad, main); break;
            case SquadOrder.Flank: ThinkFlank(squad, main); break;
            case SquadOrder.FallBack: ThinkFallBack(squad, main, now); break;
            case SquadOrder.Reinforce: ThinkReinforce(squad, main); break;
        }
    }

    // A holding squad that is being rushed falls back toward the next defence line. (Its arrival makes it a
    // last stand, the same as any other fall back.)
    private static bool TryRushResponse(Squad squad, Main main)
    {
        if (!squad.Rushing || squad.Order != SquadOrder.Hold || squad.LastStand) return false;
        SwitchOrder(squad, main, SquadOrder.FallBack, "rushed by " + squad.Contacts + " players");
        return true;
    }

    // Holding squads that are further from the player's start than a rushed squad and close to it ambush the lane:
    // they hold fire until the rush reaches them.
    private static bool TryRushLane(Squad squad, Main main)
    {
        if (squad.Order != SquadOrder.Hold || squad.Contacts > 0) return false;
        Squad rushed = FindRushedSquadAhead(squad, main);
        if (rushed == null) return false;
        SwitchOrder(squad, main, SquadOrder.Ambush, "rush lane: " + rushed.Name + " is being rushed");
        squad.LaneAmbush = true;
        return true;
    }

    // A lane ambush goes back to Hold once no rushed squad is ahead of it any more.
    private static bool TryLaneEnd(Squad squad, Main main)
    {
        if (!squad.LaneAmbush || squad.Order != SquadOrder.Ambush) return false;
        if (FindRushedSquadAhead(squad, main) != null) return false;
        SwitchOrder(squad, main, SquadOrder.Hold, "rush is over");
        return true;
    }

    // A rushed squad near this one, on the same side and further forward (closer to the enemy's rally), or null.
    private static Squad FindRushedSquadAhead(Squad squad, Main main)
    {
        AiRules rules = AiRules.Current;
        float ownDistance = squad.Centre.DistanceTo(main.PlayerSpawn);
        foreach (Squad other in Squads)
        {
            if (other == squad || !other.Rushing || other.IsEnemy != squad.IsEnemy) continue;
            if (other.Centre.DistanceTo(squad.Centre) > rules.RushLaneRadiusPx) continue;
            if (ownDistance <= other.Centre.DistanceTo(main.PlayerSpawn) + 10 * Map.CellPx) continue; // only squads behind it
            return other;
        }
        return null;
    }

    // Contacts from two sides for a while: a holding squad re-picks its cover so it faces the enemy that is
    // actually there, and every squad asks for help (see UpdateFlankAndRush). Logs once per flank.
    private static bool TryFlankResponse(Squad squad, Main main)
    {
        if (!squad.Flanked)
        {
            squad.FlankReacted = false;
            return false;
        }
        if (squad.FlankReacted) return false;
        squad.FlankReacted = true;
        if (squad.Order == SquadOrder.Ambush)
        {
            SwitchOrder(squad, main, SquadOrder.Hold, "enemies on two sides, opening fire");
            return true;
        }
        if (squad.Order == SquadOrder.Hold)
        {
            AssignHoldSpots(squad, main);
            Log(squad, "enemies on two sides: picks new cover, asks for help");
            return false;
        }
        Log(squad, "enemies on two sides, asks for help");
        return false;
    }

    // Time-pressure probe: a Hold squad walks toward the last known enemy contact (or toward the player's start)
    // to find out where the player is. Called by EnemyStrategy. The squad goes home if it finds nothing.
    // Returns false (and sends nothing) when no scouts could be split off.
    public static bool StartProbe(Squad squad, Main main, Vector2 point, string reason)
    {
        Squad group = squad;
        if (AiRules.Current.ProbeScouts > 0)
        {
            group = DetachScouts(squad);
            if (group == squad) return false;
        }
        group.TargetPoint = point;
        group.TargetIsZone = false;
        group.HomePoint = squad.HoldPoint;
        group.ProbeArrivedAt = -1;
        SwitchOrder(group, main, SquadOrder.Assault, reason);
        group.Probing = true;
        return true;
    }

    // A name not used by any squad yet: "Scouts of Camp Garrison", then "Scouts of Camp Garrison 2", and so on.
    private static string UniqueScoutName(string rootName)
    {
        string baseName = "Scouts of " + rootName;
        string name = baseName;
        int number = 2;
        while (NameTaken(name))
        {
            name = baseName + " " + number;
            number++;
        }
        return name;
    }

    private static bool NameTaken(string name)
    {
        foreach (Squad squad in Squads)
        {
            if (squad.Name == name) return true;
        }
        return false;
    }

    // Splits a few riflemen (or, if there are not enough, other non-medics) off a squad into a new scout squad
    // that stays on the same side. The squad keeps its place and its health share is recalculated for both.
    // Returns the squad itself when nobody can be split off.
    private static Squad DetachScouts(Squad squad)
    {
        int wanted = AiRules.Current.ProbeScouts;
        Squad scouts = new Squad();
        scouts.Name = UniqueScoutName(squad.Name);
        scouts.IsScout = true;
        scouts.Parent = squad;
        scouts.IsReserve = false;   // reserves are never probed, so a scout party is never a reserve
        scouts.Committed = false;
        scouts.IsEnemy = squad.IsEnemy;
        scouts.Order = SquadOrder.Hold;
        scouts.HoldPoint = squad.HoldPoint;
        scouts.AreaRadiusPx = squad.AreaRadiusPx;
        scouts.RallyPoint = squad.RallyPoint;
        scouts.OrderStartTime = squad.OrderStartTime;

        for (int pass = 0; pass < 2 && scouts.Members.Count < wanted; pass++)
        {
            for (int i = squad.Members.Count - 1; i >= 0 && scouts.Members.Count < wanted; i--)
            {
                if (squad.Members.Count <= 2) break; // the squad keeps at least two soldiers
                Soldier soldier = squad.Members[i];
                bool fits = soldier.Class != UnitClass.Medic; // second pass: any non-medic
                if (pass == 0) fits = soldier.Class == UnitClass.Rifleman; // first pass: riflemen only
                if (!fits) continue;
                squad.Members.RemoveAt(i);
                scouts.Members.Add(soldier);
                soldier.Squad = scouts;
            }
        }
        if (scouts.Members.Count == 0) return squad;

        float health = 0;
        float currentHealth = 0;
        Vector2 positionSum = Vector2.Zero;
        foreach (Soldier soldier in scouts.Members)
        {
            health += soldier.Stats.MaxHealth;
            currentHealth += soldier.Health;
            positionSum += soldier.SimPos;
        }
        scouts.StartCount = scouts.Members.Count;
        scouts.StartHealth = health;
        scouts.Centre = positionSum / scouts.Members.Count;
        squad.StartCount -= scouts.StartCount;
        squad.ChangeHealthTotals(-health, -currentHealth); // the parent keeps its recent losses on record
        scouts.ReseedStrength();                          // the scouts have no past: start from what they have
        Squads.Add(scouts);
        return scouts;
    }

    // A probing squad: arrives, then holds where it found the enemy, or walks home after ProbeHomeSeconds.
    private static void ThinkProbe(Squad squad, Main main, double now)
    {
        AiRules rules = AiRules.Current;
        bool arrived = squad.FractionNear(squad.TargetPoint, 6 * Map.CellPx) >= 0.6f;
        if (squad.Contacts > 0 && arrived)
        {
            squad.Probing = false;
            squad.HoldPoint = squad.TargetPoint;
            squad.AreaRadiusPx = 6 * Map.CellPx;
            SwitchOrder(squad, main, SquadOrder.Hold, "probe found the enemy");
            return;
        }
        if (arrived)
        {
            // No contact yet: wait at the spot for ProbeHomeSeconds before going back.
            if (squad.ProbeArrivedAt < 0) squad.ProbeArrivedAt = now;
            if (now - squad.ProbeArrivedAt < rules.ProbeHomeSeconds) return;
        }
        else if (now - squad.OrderStartTime <= rules.ProbeHomeSeconds) return; // still walking, within the limit

        squad.ProbeArrivedAt = -1;
        squad.Probing = false;
        squad.HoldPoint = squad.HomePoint;
        SwitchOrder(squad, main, SquadOrder.Hold, "probe found nothing, going back");
        squad.ReturningHome = squad.Parent != null; // ThinkHold merges the scouts into the parent when they arrive
    }

    // Scouts that walked home: once most of them are back, they rejoin the squad they came from (if it still exists).
    private static bool TryRejoinParent(Squad squad)
    {
        if (!squad.ReturningHome) return false;
        if (squad.Parent == null || squad.Parent.AliveCount == 0 || !Squads.Contains(squad.Parent))
        {
            squad.ReturningHome = false; // the parent is gone: stay a squad of their own
            return false;
        }
        if (squad.FractionNear(squad.HomePoint, 6 * Map.CellPx) < 0.6f) return false; // still walking: the usual Hold rules apply
        for (int i = squad.Members.Count - 1; i >= 0; i--) MoveSoldier(squad.Members[i], squad, squad.Parent);
        return true;
    }

    // Moves one soldier from one squad to another: member lists, starting totals, fire control, a place in the new
    // squad's block, and a fresh strength history for both. The emptied squad is removed (and logged as merged) at the
    // next once-a-second update, not here, because Think is looping over the squad list.
    public static void MoveSoldier(Soldier soldier, Squad from, Squad to)
    {
        from.Members.Remove(soldier);
        to.Members.Add(soldier);
        soldier.Squad = to;

        float maxHealth = soldier.Stats.MaxHealth;
        from.StartCount--;
        from.ChangeHealthTotals(-maxHealth, -soldier.Health);
        to.StartCount++;
        to.ChangeHealthTotals(maxHealth, soldier.Health);
        if (from.Members.Count == 0) from.MergedInto = to.Name;

        soldier.HoldFire = to.Order == SquadOrder.Ambush;
        soldier.HasAiGoal = false;
        soldier.FlankSearchTime = 0;
        soldier.SpreadSearchTime = 0;
        soldier.OverwatchSearchTime = 0;
        soldier.RepositionSearchTime = 0;

        // Only the newcomer gets a new place; the others keep theirs.
        List<Vector2> slots = Formations.FormationSlots(Vector2.Zero, to.Members.Count);
        soldier.AiOffset = slots[to.Members.Count - 1];
        soldier.SquadIndex = to.Members.Count - 1;
    }

    // A Hold or Ambush squad defends the capture zone next to its area: when a spotted enemy has stood in (or
    // just beside) a zone its side does not hold for ContestSeconds, the squad assaults that zone.
    // It then goes back to Hold by itself once its side holds the zone (see ThinkAssault).
    // Division of work with EnemyStrategy: this is the LOCAL defence (the squad whose area touches the zone
    // acts at once); EnemyStrategy decides which waiting RESERVE squad goes to a zone that needs more help.
    private static bool TryContestZone(Squad squad, Main main, double now)
    {
        if (squad.Order != SquadOrder.Hold && squad.Order != SquadOrder.Ambush) return false;
        if (squad.LastStand) return false;
        AiRules rules = AiRules.Current;
        Side ownSide = Side.Friendly;
        if (squad.IsEnemy) ownSide = Side.Enemy;

        Objective contested = null;
        foreach (Objective zone in main.Zones)
        {
            if (zone.HeldBy == ownSide) continue;
            if (zone.Position.DistanceTo(squad.HoldPoint) > rules.ContestRadiusPx) continue;
            float reach = zone.RadiusPx + rules.ContestMarginMeters * Map.CellPx;
            foreach (Soldier other in Soldier.All)
            {
                if (other.IsEnemy == squad.IsEnemy || !Combat.Spotted(other)) continue;
                if (other.SimPos.DistanceSquaredTo(zone.Position) <= reach * reach)
                {
                    contested = zone;
                    break;
                }
            }
            if (contested != null) break;
        }

        if (contested == null)
        {
            squad.ContestSince = -1;
            return false;
        }
        if (squad.ContestSince < 0) squad.ContestSince = now;
        if (now - squad.ContestSince < rules.ContestSeconds) return false;

        squad.ContestSince = -1;
        squad.Zone = contested;
        squad.TargetIsZone = true;
        if (squad.Order == SquadOrder.Ambush) ReleaseAmbush(squad, now); // fire is open from now on
        SwitchOrder(squad, main, SquadOrder.Assault, "defending " + contested.ZoneName);
        return true;
    }

    // Retreat when too weak, or after losing too much too quickly. A squad that has already fallen back once
    // makes a last stand instead of running again.
    private static bool ShouldFallBack(Squad squad, float strengthLimit)
    {
        if (squad.LastStand) return false;
        AiRules rules = AiRules.Current;
        return squad.Strength < strengthLimit || squad.LossLast10Seconds() >= rules.FallBackLoss10Seconds;
    }

    private static void ThinkAssault(Squad squad, Main main)
    {
        AiRules rules = AiRules.Current;
        if (squad.Probing && ShouldFallBack(squad, rules.FallBackStrength))
        {
            // A hurt probe walks home instead of falling back, so it keeps its last stand for the real fight.
            squad.Probing = false;
            squad.HoldPoint = squad.HomePoint;
            SwitchOrder(squad, main, SquadOrder.Hold, "probe was hurt, going back");
            return;
        }
        if (ShouldFallBack(squad, rules.FallBackStrength))
        {
            SwitchOrder(squad, main, SquadOrder.FallBack, "strength " + Percent(squad.Strength));
            return;
        }
        if (squad.Probing)
        {
            ThinkProbe(squad, main, main.BattleTime);
            return;
        }

        if (squad.TargetIsZone)
        {
            Side ownSide = Side.Friendly;
            if (squad.IsEnemy) ownSide = Side.Enemy;
            if (squad.Zone.HeldBy == ownSide)
            {
                squad.HoldPoint = squad.Zone.Position;
                squad.AreaRadiusPx = squad.Zone.RadiusPx * 0.5f;
                SwitchOrder(squad, main, SquadOrder.Hold, "zone captured");
            }
        }
        else if (squad.FractionNear(squad.TargetPoint, 6 * Map.CellPx) >= 0.6f)
        {
            squad.HoldPoint = squad.TargetPoint;
            squad.AreaRadiusPx = 6 * Map.CellPx;
            SwitchOrder(squad, main, SquadOrder.Hold, "reached its target");
        }
    }

    private static void ThinkHold(Squad squad, Main main, double now)
    {
        AiRules rules = AiRules.Current;
        if (TryRejoinParent(squad)) return;
        if (ShouldFallBack(squad, rules.HoldFallBackStrength))
        {
            SwitchOrder(squad, main, SquadOrder.FallBack, "strength " + Percent(squad.Strength));
            return;
        }

        // Counter-attack: few enemies, close to our area, for long enough.
        bool weakEnemyNearby = squad.Contacts > 0
            && squad.Contacts < rules.CounterAttackRatio * squad.AliveCount
            && squad.ContactCentre.DistanceTo(squad.HoldPoint) <= squad.AreaRadiusPx + rules.CounterAttackRangePx;
        if (!weakEnemyNearby)
        {
            squad.CounterSince = -1;
            return;
        }
        if (squad.CounterSince < 0) squad.CounterSince = now;
        if (now - squad.CounterSince >= rules.CounterAttackSeconds)
        {
            squad.TargetPoint = squad.ContactCentre;
            squad.TargetIsZone = false;
            SwitchOrder(squad, main, SquadOrder.Assault, "counter-attack on " + squad.Contacts + " enemies");
        }
    }

    private static void ThinkAmbush(Squad squad, Main main)
    {
        if (ShouldFallBack(squad, AiRules.Current.FallBackStrength))
        {
            SwitchOrder(squad, main, SquadOrder.FallBack, "strength " + Percent(squad.Strength));
        }
    }

    private static void ThinkFlank(Squad squad, Main main)
    {
        AiRules rules = AiRules.Current;
        float loss = squad.LossLast10Seconds();
        if (!squad.LastStand && loss >= rules.FlankAbortLoss10Seconds)
        {
            SwitchOrder(squad, main, SquadOrder.FallBack, "flank is losing");
            return;
        }
        if (squad.Partner != null && squad.Partner.Order == SquadOrder.FallBack)
        {
            SwitchOrder(squad, main, SquadOrder.FallBack, "partner squad fell back");
            return;
        }
        if (squad.EngagedCount > 0 && loss > 0.05f)
        {
            SwitchOrder(squad, main, SquadOrder.Assault, "engaged while flanking");
            return;
        }

        // Walk the route: move on to the next waypoint once most of the squad is near this one.
        if (squad.RouteIndex < squad.Route.Length && squad.FractionNear(squad.Route[squad.RouteIndex], 5 * Map.CellPx) >= 0.6f)
        {
            squad.RouteIndex++;
        }
        if (squad.RouteIndex >= squad.Route.Length)
        {
            SwitchOrder(squad, main, SquadOrder.Assault, "reached the flank point");
        }
    }

    private static void ThinkFlankWaiting(Squad squad, Main main, double now)
    {
        AiRules rules = AiRules.Current;

        if (ShouldFallBack(squad, rules.FallBackStrength)) // attacked while waiting: retreat like everyone else
        {
            squad.FlankWaiting = false;
            SwitchOrder(squad, main, SquadOrder.FallBack, "attacked while waiting to flank");
            return;
        }
        if (squad.PartnerName != "" && squad.Partner == null) return; // partner not on the map yet
        if (squad.Partner != null && squad.Partner.AliveCount == 0)
        {
            squad.FlankWaiting = false;
            SwitchOrder(squad, main, SquadOrder.Assault, "partner squad is gone");
            return;
        }
        if (squad.Partner != null && squad.Partner.Order == SquadOrder.FallBack)
        {
            squad.FlankWaiting = false;
            squad.HoldPoint = squad.RallyPoint;
            squad.AreaRadiusPx = 6 * Map.CellPx;
            SwitchOrder(squad, main, SquadOrder.Hold, "partner squad fell back");
            return;
        }

        bool partnerFixing = squad.Partner != null && squad.Partner.EngagedSince >= 0
                             && now - squad.Partner.EngagedSince >= rules.FlankFixSeconds;
        if (squad.PartnerName == "" || partnerFixing)
        {
            squad.FlankWaiting = false;
            squad.OrderStartTime = now;
            squad.RouteIndex = 0;
            Log(squad, "flank begins");
            if (squad.Route.Length == 0) SwitchOrder(squad, main, SquadOrder.Assault, "no flank route");
        }
    }

    private static void ThinkFallBack(Squad squad, Main main, double now)
    {
        AiRules rules = AiRules.Current;
        bool arrived = squad.FractionNear(squad.RallyPoint, 5 * Map.CellPx) >= 0.6f;
        bool timedOut = now - squad.OrderStartTime > rules.FallBackTimeoutSeconds;
        if (!arrived && !timedOut) return;

        if (arrived) squad.HoldPoint = squad.RallyPoint;
        else squad.HoldPoint = squad.Centre;
        squad.AreaRadiusPx = 6 * Map.CellPx;
        squad.LastStand = true;
        SwitchOrder(squad, main, SquadOrder.Hold, "last stand");
    }

    // Joins another squad: walks to it, then takes over its order.
    private static void ThinkReinforce(Squad squad, Main main)
    {
        Squad target = squad.ReinforceTarget;
        if (target == null || target.AliveCount == 0)
        {
            squad.HoldPoint = squad.Centre;
            squad.AreaRadiusPx = 6 * Map.CellPx;
            SwitchOrder(squad, main, SquadOrder.Hold, "the squad it was helping is gone");
            return;
        }
        if (squad.Centre.DistanceTo(target.Centre) > 10 * Map.CellPx) return;

        squad.TargetPoint = target.TargetPoint;
        squad.TargetIsZone = target.TargetIsZone;
        squad.Zone = target.Zone;
        squad.HoldPoint = target.HoldPoint;
        squad.AreaRadiusPx = target.AreaRadiusPx;
        squad.TriggerDistancePx = target.TriggerDistancePx;
        SquadOrder joined = target.Order;
        if (joined == SquadOrder.Reinforce || joined == SquadOrder.Flank || joined == SquadOrder.FallBack)
        {
            joined = SquadOrder.Assault;
        }
        SwitchOrder(squad, main, joined, "joined " + target.Name);
    }

    // A squad that is not fighting goes to help the nearest squad that has asked for help.
    private static bool TryReinforce(Squad squad, Main main)
    {
        if (squad.Order != SquadOrder.Hold && squad.Order != SquadOrder.Assault) return false;
        AiRules rules = AiRules.Current;
        if (squad.EngagedCount > 0 || squad.Strength < rules.ReinforceMinStrength) return false;

        Squad nearest = null;
        float nearestDistance = rules.ReinforceRadiusPx;
        foreach (Squad other in Squads)
        {
            if (other == squad || other.IsEnemy != squad.IsEnemy || !other.RequestingHelp || other.AliveCount == 0) continue;
            float distance = other.Centre.DistanceTo(squad.Centre);
            if (distance < 10 * Map.CellPx) continue; // already beside it: joining again would only make soldiers shuffle
            if (distance <= nearestDistance)
            {
                nearestDistance = distance;
                nearest = other;
            }
        }
        if (nearest == null) return false;

        squad.ReinforceTarget = nearest;
        SwitchOrder(squad, main, SquadOrder.Reinforce, "helping " + nearest.Name);
        return true;
    }

    // ---- Ambush ----

    // Open fire when any member has been spotted, or a spotted enemy is inside the trigger distance.
    private static bool AmbushShouldFire(Squad squad)
    {
        foreach (Soldier member in squad.Members)
        {
            if (Combat.Spotted(member)) return true;
        }

        float triggerSquared = squad.TriggerDistancePx * squad.TriggerDistancePx;
        foreach (Soldier other in Soldier.All)
        {
            if (other.IsEnemy == squad.IsEnemy || !Combat.Spotted(other)) continue;
            if (other.SimPos.DistanceSquaredTo(squad.Centre) <= triggerSquared) return true;
        }
        return false;
    }

    // The ambush is sprung: everyone may fire, and the squad now simply holds the positions it took.
    private static void ReleaseAmbush(Squad squad, double now)
    {
        foreach (Soldier member in squad.Members) member.HoldFire = false;
        squad.LaneAmbush = false; // the rush that caused a lane ambush is over once it fires
        squad.Order = SquadOrder.Hold;
        squad.OrderStartTime = now;
        Log(squad, "Ambush -> Hold (opens fire)");
    }

    // ---- Changing order ----

    // For EnemyStrategy: gives a squad a new order at once, ignoring the minimum time in an order.
    public static void Command(Squad squad, Main main, SquadOrder newOrder, string reason)
    {
        SwitchOrder(squad, main, newOrder, reason);
    }

    // Changes the order and writes one line in the log: "AI Alpha: Assault -> Fall back (strength 38%)".
    private static void SwitchOrder(Squad squad, Main main, SquadOrder newOrder, string reason)
    {
        string oldName = OrderName(squad.Order);
        BeginOrder(squad, main, newOrder);
        Log(squad, oldName + " -> " + OrderName(newOrder) + " (" + reason + ")");
    }

    // Starts an order: remembers when, gives every member its place in the squad's block, switches fire
    // control, and for Hold / Ambush picks every soldier's firing spot.
    private static void BeginOrder(Squad squad, Main main, SquadOrder order)
    {
        squad.Order = order;
        squad.OrderStartTime = main.BattleTime;
        squad.CounterSince = -1;
        squad.ReturningHome = false; // ThinkProbe sets it again after its SwitchOrder
        if (order != SquadOrder.Assault) squad.Probing = false; // a probe is only an Assault; StartProbe sets it after this
        squad.LaneAmbush = false;                              // TryRushLane sets it again after its SwitchOrder
        if (order == SquadOrder.Flank) squad.RouteIndex = 0;

        AssignOffsets(squad);
        foreach (Soldier member in squad.Members)
        {
            member.HoldFire = order == SquadOrder.Ambush;
            member.HasAiGoal = false;
            member.FlankSearchTime = 0;
            member.SpreadSearchTime = 0;
            member.OverwatchSearchTime = 0;
            member.RepositionSearchTime = 0;
        }
        if (order == SquadOrder.Hold || order == SquadOrder.Ambush)
        {
            AssignHoldSpots(squad, main);
        }
    }

    // Gives each member a fixed place in a square block (1.5 m apart) around wherever the squad is heading.
    private static void AssignOffsets(Squad squad)
    {
        List<Vector2> slots = Formations.FormationSlots(Vector2.Zero, squad.Members.Count);
        for (int i = 0; i < squad.Members.Count; i++)
        {
            squad.Members[i].AiOffset = slots[i];
            squad.Members[i].SquadIndex = i;
        }
    }

    // Picks a cover spot inside the area for every member except medics (they stay behind the squad).
    // Spots are chosen for cover against the direction the enemy is expected from: where the contacts are,
    // or else toward the player's start. Machine gunners take a spot 4 m further back, for their longer range.
    private static void AssignHoldSpots(Squad squad, Main main)
    {
        Vector2 contactSpot = main.PlayerSpawn;
        // Flanked: the average of two opposite groups points at nothing, so face the nearest enemy instead.
        if (squad.Contacts > 0 && squad.Flanked) contactSpot = squad.NearestContact;
        else if (squad.Contacts > 0) contactSpot = squad.ContactCentre;
        Vector2 towardEnemy = (contactSpot - squad.HoldPoint).Normalized();
        Vector2 shooterPoint = squad.HoldPoint + towardEnemy * 600f;

        List<Vector2> taken = new List<Vector2>();
        foreach (Soldier member in squad.Members)
        {
            if (member.Class == UnitClass.Medic) continue;

            Vector2 searchCentre = squad.HoldPoint;
            if (member.Class == UnitClass.MachineGunner) searchCentre -= towardEnemy * 4 * Map.CellPx;

            Vector2 spot = CoverSearch.FindHoldSpot(main.Map, searchCentre, squad.AreaRadiusPx, shooterPoint, taken);
            taken.Add(spot);
            member.AiGoal = spot;
            member.HasAiGoal = true;
        }
    }

    // ---- Small helpers ----

    private static void Log(Squad squad, string text)
    {
        GameLog.Add("AI " + squad.Name + ": " + text);
    }

    private static string Percent(float fraction)
    {
        return Mathf.RoundToInt(fraction * 100) + "%";
    }

    public static string OrderName(SquadOrder order)
    {
        switch (order)
        {
            case SquadOrder.Hold: return "Hold";
            case SquadOrder.Flank: return "Flank";
            case SquadOrder.Ambush: return "Ambush";
            case SquadOrder.FallBack: return "Fall back";
            case SquadOrder.Reinforce: return "Reinforce";
            default: return "Assault";
        }
    }
}
