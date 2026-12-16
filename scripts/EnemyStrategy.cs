using Godot;
using System.Collections.Generic;

// =====================================================================================================
// EnemyStrategy — the enemy's plan above the squads (layer 1.5 of the enemy AI). There is no commander unit.
//
// Once a second it looks at every capture zone: how many player soldiers the enemy has spotted near it
// ("pressure") against how many enemy soldiers stand near it ("defence"). Reserve squads (SquadSpec.IsReserve)
// wait far behind the front; the strategy sends each one where it is needed:
//   - Reinforce: the zone with the most pressure beyond its defence. If the defenders there have been fighting
//     for a while, the reserve flanks round the side instead of walking straight in (a pincer).
//   - Retake: a zone the player has held for a while, when the reserve clearly outnumbers the player soldiers there.
// Only spotted soldiers count, so the enemy knows what the player's fog would allow and nothing more.
// All numbers are in data/ai_rules.tres (group "Strategy").
// =====================================================================================================
public static class EnemyStrategy
{
    private static float _timeSinceThink;
    private static float[] _pressure = new float[0];       // biggest recent player count near each zone
    private static double[] _pressureTime = new double[0];  // battle time that count was seen
    private static double[] _heldByPlayerSince = new double[0]; // battle time the player took the zone, or -1
    private static int _sideToggle;                          // alternates the flank side

    public static void Reset()
    {
        _timeSinceThink = 0;
        _pressure = new float[0];
        _pressureTime = new double[0];
        _heldByPlayerSince = new double[0];
        _sideToggle = 0;
    }

    public static void Tick(Main main, float seconds)
    {
        if (!main.EnemyAiEnabled) return;
        AiRules rules = AiRules.Current;
        _timeSinceThink += seconds;
        if (_timeSinceThink < rules.StrategySeconds) return;
        _timeSinceThink = 0;
        Think(main, main.BattleTime);
    }

    private static void Think(Main main, double now)
    {
        AiRules rules = AiRules.Current;
        int zoneCount = main.Zones.Count;
        if (_pressure.Length != zoneCount)
        {
            _pressure = new float[zoneCount];
            _pressureTime = new double[zoneCount];
            _heldByPlayerSince = new double[zoneCount];
            for (int i = 0; i < zoneCount; i++) _heldByPlayerSince[i] = -1;
        }

        float[] defence = new float[zoneCount];
        float[] playerNear = new float[zoneCount];
        float radiusSquared = rules.StrategyRadiusPx * rules.StrategyRadiusPx;
        for (int z = 0; z < zoneCount; z++)
        {
            Vector2 zonePosition = main.Zones[z].Position;
            foreach (Soldier soldier in Soldier.All)
            {
                if (soldier.Dead || soldier.SimPos.DistanceSquaredTo(zonePosition) > radiusSquared) continue;
                if (soldier.IsEnemy) defence[z] += 1;
                else if (Combat.Spotted(soldier)) playerNear[z] += 1;
            }
            // Spotting flickers, so remember the biggest count seen in the last few seconds.
            if (playerNear[z] >= _pressure[z] || now - _pressureTime[z] > rules.PressureMemorySeconds)
            {
                _pressure[z] = playerNear[z];
                _pressureTime[z] = now;
            }

            if (main.Zones[z].HeldBy == Side.Friendly)
            {
                if (_heldByPlayerSince[z] < 0) _heldByPlayerSince[z] = now;
            }
            else _heldByPlayerSince[z] = -1;
        }

        // Squads already sent to a zone but not there yet count as its defence, so the strategy does not send the
        // same help again every second while they are still walking.
        foreach (Squad squad in SquadBrain.Squads)
        {
            if (!squad.Committed || squad.Zone == null) continue;
            int target = main.Zones.IndexOf(squad.Zone);
            if (target >= 0 && squad.Centre.DistanceSquaredTo(squad.Zone.Position) > radiusSquared) defence[target] += squad.AliveCount;
        }

        // Reinforce: while some zone still lacks defenders, send it the nearest waiting reserve. A squad that is
        // sent counts as defence at that zone straight away, so the next reserve goes where it is still needed.
        for (int sent = 0; sent < SquadBrain.Squads.Count; sent++)
        {
            int zone = ChooseZoneToReinforce(main, defence);
            if (zone < 0) break;
            Squad squad = NearestWaitingReserve(main.Zones[zone].Position);
            if (squad == null) break;
            defence[zone] += squad.AliveCount;
            Dispatch(squad, main, zone, "reinforcing", defence[zone] - squad.AliveCount, now);
        }

        // Retake: reserves still waiting go after zones the player has held for a while.
        foreach (Squad squad in SquadBrain.Squads)
        {
            if (!squad.IsReserve || squad.Committed || squad.AliveCount == 0) continue;
            int zone = ChooseZoneToRetake(main, squad, now);
            if (zone >= 0) Dispatch(squad, main, zone, "retaking", defence[zone], now);
        }
    }

    private static Squad NearestWaitingReserve(Vector2 point)
    {
        Squad best = null;
        float bestDistance = float.MaxValue;
        foreach (Squad squad in SquadBrain.Squads)
        {
            if (!squad.IsReserve || squad.Committed || squad.AliveCount == 0) continue;
            float distance = squad.Centre.DistanceTo(point);
            if (distance < bestDistance)
            {
                bestDistance = distance;
                best = squad;
            }
        }
        return best;
    }

    // The zone where the spotted player soldiers most exceed the defenders, or -1 if none reaches MinPressure.
    private static int ChooseZoneToReinforce(Main main, float[] defence)
    {
        AiRules rules = AiRules.Current;
        int best = -1;
        float bestNeed = rules.MinPressure;
        for (int z = 0; z < main.Zones.Count; z++)
        {
            float need = _pressure[z] - rules.DefenceWeight * defence[z];
            if (need >= bestNeed)
            {
                bestNeed = need;
                best = z;
            }
        }
        return best;
    }

    // A zone the player has held for RetakeDelaySeconds, if the squad is RetakeRatio times the player soldiers
    // known to be near it. The closest such zone to the squad wins. Returns -1 if none.
    private static int ChooseZoneToRetake(Main main, Squad squad, double now)
    {
        AiRules rules = AiRules.Current;
        int best = -1;
        float bestDistance = float.MaxValue;
        for (int z = 0; z < main.Zones.Count; z++)
        {
            if (_heldByPlayerSince[z] < 0 || now - _heldByPlayerSince[z] < rules.RetakeDelaySeconds) continue;
            if (squad.AliveCount < rules.RetakeRatio * _pressure[z]) continue;
            float distance = squad.Centre.DistanceTo(main.Zones[z].Position);
            if (distance < bestDistance)
            {
                bestDistance = distance;
                best = z;
            }
        }
        return best;
    }

    private static void Dispatch(Squad squad, Main main, int zoneIndex, string reason, float defenders, double now)
    {
        AiRules rules = AiRules.Current;
        Objective zone = main.Zones[zoneIndex];
        squad.Committed = true;
        squad.Zone = zone;
        squad.TargetIsZone = true;
        squad.HoldPoint = zone.Position;

        // Pincer: when the defenders have been fighting for a while, come in from the side.
        Squad fighting = FindEngagedSquadNear(zone, now, rules.PincerSeconds, rules.StrategyRadiusPx);
        string how = "straight in";
        if (fighting != null && reason == "reinforcing")
        {
            squad.Route = new Vector2[] { FlankPoint(main, fighting) };
            squad.FlankWaiting = false;
            how = "flanking";
            SquadBrain.Command(squad, main, SquadOrder.Flank, "strategy: " + how + " to help at " + zone.ZoneName);
        }
        else
        {
            SquadBrain.Command(squad, main, SquadOrder.Assault, "strategy: " + reason + " " + zone.ZoneName + " (" + _pressure[zoneIndex].ToString("0") + " player soldiers vs " + defenders.ToString("0") + " defenders)");
        }
    }

    // An enemy squad near the zone that has been in a fight for at least 'seconds'.
    private static Squad FindEngagedSquadNear(Objective zone, double now, float seconds, float radiusPx)
    {
        foreach (Squad other in SquadBrain.Squads)
        {
            if (other.IsReserve && !other.Committed) continue;
            if (other.EngagedSince < 0 || now - other.EngagedSince < seconds) continue;
            if (other.Centre.DistanceTo(zone.Position) <= radiusPx) return other;
        }
        return null;
    }

    // A walkable point to the side of where the fighting squad is shooting, alternating left and right.
    private static Vector2 FlankPoint(Main main, Squad fighting)
    {
        AiRules rules = AiRules.Current;
        Vector2 toContacts = fighting.ContactCentre - fighting.Centre;
        if (toContacts.Length() < 1f) toContacts = Vector2.Up;
        toContacts = toContacts.Normalized();
        Vector2 sideways = new Vector2(-toContacts.Y, toContacts.X) * rules.PincerOffsetMeters * Map.CellPx;
        _sideToggle++;
        if (_sideToggle % 2 == 0) sideways = -sideways;

        Vector2 point = fighting.ContactCentre + sideways;
        if (!main.Map.IsWalkable(point) && main.Map.IsWalkable(fighting.ContactCentre - sideways))
        {
            point = fighting.ContactCentre - sideways;
        }
        return main.Map.NearestWalkable(point);
    }
}
