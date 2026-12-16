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
                Log(Squads[i], "wiped out");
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
        foreach (Soldier other in Soldier.All)
        {
            if (other.IsEnemy == squad.IsEnemy) continue;
            if (!Combat.Spotted(other)) continue;
            if (other.SimPos.DistanceSquaredTo(squad.Centre) > radiusSquared) continue;
            contacts++;
            contactSum += other.SimPos;
        }
        squad.Contacts = contacts;
        if (contacts > 0) squad.ContactCentre = contactSum / contacts; // otherwise keep the last known spot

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

    // A Hold or Ambush squad defends the capture zone next to its area: when a spotted enemy has stood in (or
    // just beside) a zone its side does not hold for ContestSeconds, the squad assaults that zone.
    // It then goes back to Hold by itself once its side holds the zone (see ThinkAssault).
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
        if (ShouldFallBack(squad, rules.FallBackStrength))
        {
            SwitchOrder(squad, main, SquadOrder.FallBack, "strength " + Percent(squad.Strength));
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
        squad.Order = SquadOrder.Hold;
        squad.OrderStartTime = now;
        squad.ReleaseTime = now;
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
        if (order == SquadOrder.Flank) squad.RouteIndex = 0;

        AssignOffsets(squad);
        foreach (Soldier member in squad.Members)
        {
            member.HoldFire = order == SquadOrder.Ambush;
            member.HasAiGoal = false;
            member.AiNextSearchTime = 0;
        }
        if (order == SquadOrder.Hold || order == SquadOrder.Ambush)
        {
            AssignHoldSpots(squad, main);
        }
    }

    // Gives each member a fixed place in a square block (1.5 m apart) around wherever the squad is heading.
    private static void AssignOffsets(Squad squad)
    {
        List<Vector2> slots = SelectionManager.FormationSlots(Vector2.Zero, squad.Members.Count);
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
        if (squad.Contacts > 0) contactSpot = squad.ContactCentre;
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

    // One line describing every squad, for tests and debugging: "Alpha=Assault 100% n=5; Bravo=Flank(waiting) 100% n=5".
    public static string Summary()
    {
        string text = "";
        foreach (Squad squad in Squads)
        {
            text += squad.Name + "=" + OrderName(squad.Order);
            if (squad.Order == SquadOrder.Flank && squad.FlankWaiting) text += "(waiting)";
            text += " " + Percent(squad.Strength) + " n=" + squad.AliveCount + "; ";
        }
        return text;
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
