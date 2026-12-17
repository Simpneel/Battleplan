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
//   - Retake: a zone the player has held for a while, when the reserve clearly outnumbers the player soldiers there
//     (sooner when nobody is near the zone). With two threatened zones at once the smaller threat is answered first.
//   - Probe: when no enemy has spotted anything for ProbeAfterSeconds, one Hold squad walks out to look (so a
//     turtling player or a stalled battle cannot last forever).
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
    private static double _lastContactTime;                  // battle time any enemy squad last had a spotted contact
    private static double _lastProbeTime = -1000;           // battle time the last probe was sent
    private static Vector2 _lastContactPoint;                // where the last contact was (centre of its squad's contacts)
    private static bool _hasContactPoint;

    public static void Reset()
    {
        _timeSinceThink = 0;
        _pressure = new float[0];
        _pressureTime = new double[0];
        _heldByPlayerSince = new double[0];
        _sideToggle = 0;
        _lastContactTime = 0;
        _lastProbeTime = -1000;
        _hasContactPoint = false;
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
            int zone = ChooseZoneToRetake(main, squad, now, defence);
            if (zone >= 0) Dispatch(squad, main, zone, "retaking", defence[zone], now);
        }

        TrackContacts(now);
        TryProbe(main, now);
    }

    // Remembers when and where the enemy last spotted anything. Reads the per-squad numbers SquadBrain already made.
    private static void TrackContacts(double now)
    {
        foreach (Squad squad in SquadBrain.Squads)
        {
            if (squad.Contacts <= 0) continue;
            _lastContactTime = now;
            _lastContactPoint = squad.ContactCentre;
            _hasContactPoint = true;
        }
    }

    // Time-pressure probe: nothing spotted for ProbeAfterSeconds (the player is turtling, or nobody is touching).
    // One Hold squad that is not in contact walks toward the last known contact, or toward the player's start, and
    // looks. Only one probe at a time, at most one per ProbeCooldownSeconds. Stops the battle stalling forever.
    private static void TryProbe(Main main, double now)
    {
        AiRules rules = AiRules.Current;
        if (!rules.NewBehavioursEnabled || rules.ProbeAfterSeconds <= 0) return;
        if (now - _lastContactTime < rules.ProbeAfterSeconds) return;
        if (now - _lastProbeTime < rules.ProbeCooldownSeconds) return;
        foreach (Squad squad in SquadBrain.Squads)
        {
            if (squad.Probing) return;
        }

        Squad chosen = NearestHoldSquadForProbe(main.PlayerSpawn);
        if (chosen == null) return;

        Vector2 target = _lastContactPoint;
        if (!_hasContactPoint)
        {
            Vector2 towardSquad = (chosen.Centre - main.PlayerSpawn).Normalized();
            target = main.PlayerSpawn + towardSquad * rules.ProbeStandoffPx;
        }
        if (!SquadBrain.StartProbe(chosen, main, target, "probe: no enemy spotted for " + (now - _lastContactTime).ToString("0") + " s")) return;
        _lastProbeTime = now;
    }

    // The Hold squad nearest the player's start that is not in contact and has at least 3 soldiers.
    private static Squad NearestHoldSquadForProbe(Vector2 point)
    {
        Squad best = null;
        float bestDistance = float.MaxValue;
        foreach (Squad squad in SquadBrain.Squads)
        {
            if (squad.Order != SquadOrder.Hold || squad.Contacts > 0 || squad.AliveCount < 3 || squad.Probing) continue;
            if (squad.IsReserve || squad.IsScout || squad.LaneAmbush) continue; // reserves wait for orders; scouts are already out
            float distance = squad.Centre.DistanceTo(point);
            if (distance < bestDistance)
            {
                bestDistance = distance;
                best = squad;
            }
        }
        return best;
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
    // Split fronts: when two or more zones are threatened at once, the SMALLEST threat gets the reserve first
    // (defeat in detail), because that is the one a single reserve can actually turn.
    private static int ChooseZoneToReinforce(Main main, float[] defence)
    {
        AiRules rules = AiRules.Current;
        int threatened = 0;
        for (int z = 0; z < main.Zones.Count; z++)
        {
            if (_pressure[z] - rules.DefenceWeight * defence[z] >= rules.MinPressure) threatened++;
        }
        if (rules.NewBehavioursEnabled && rules.SplitSmallestFirst && threatened >= 2) return ChooseSmallestThreat(main, defence);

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

    // The threatened zone (need at least MinPressure) with the smallest need. Returns -1 if none.
    private static int ChooseSmallestThreat(Main main, float[] defence)
    {
        AiRules rules = AiRules.Current;
        int best = -1;
        float smallestNeed = float.MaxValue;
        for (int z = 0; z < main.Zones.Count; z++)
        {
            float need = _pressure[z] - rules.DefenceWeight * defence[z];
            if (need >= rules.MinPressure && need < smallestNeed)
            {
                smallestNeed = need;
                best = z;
            }
        }
        return best;
    }

    // A zone the player has held for RetakeDelaySeconds, if the squad is RetakeRatio times the player soldiers
    // known to be near it. The closest such zone to the squad wins. Returns -1 if none.
    private static int ChooseZoneToRetake(Main main, Squad squad, double now, float[] defence)
    {
        AiRules rules = AiRules.Current;
        int best = -1;
        float bestDistance = float.MaxValue;
        for (int z = 0; z < main.Zones.Count; z++)
        {
            // An unattended zone (no player soldier near it lately) is retaken sooner, but only by a big enough
            // reserve that the zone's enemy defenders are fewer than the reserve. Effect: the enemy takes empty
            // zones without a fight, which the player cannot see.
            float delay = rules.RetakeDelaySeconds;
            if (rules.NewBehavioursEnabled && _pressure[z] <= 0)
            {
                if (squad.AliveCount < rules.UnattendedRetakeMinSize || defence[z] >= squad.AliveCount) continue;
                delay = rules.UnattendedRetakeDelaySeconds;
            }
            if (_heldByPlayerSince[z] < 0 || now - _heldByPlayerSince[z] < delay) continue;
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
