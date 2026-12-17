using Godot;
using System.Collections.Generic;

// The standing orders a squad can have. SquadBrain.cs decides when a squad switches between them and
// SoldierTree.cs decides what each soldier does to carry the current one out.
public enum SquadOrder
{
    // The numbers are saved in mission .tres files: never renumber, add new orders at the end.
    Assault = 0,   // advance to the target and capture it; stop and fire when a soldier has a clear shot
    Hold = 1,      // take cover positions in an area and fire from them
    Flank = 2,     // walk a route round the enemy (waits first until the partner squad is fighting)
    Ambush = 3,    // wait in cover without firing until the enemy is close or has spotted us
    FallBack = 4,  // retreat to the rally point, half the squad covering while half moves
    Reinforce = 5, // go and join another squad that needs help
}

// =====================================================================================================
// Squad — the shared data of one group of soldiers ("layer 2" of the enemy AI).
//
// This class only STORES things. SquadBrain.cs fills in the per-second numbers and changes the order;
// SoldierTree.cs reads them to decide what each soldier does. Places are in pixels.
// =====================================================================================================
public class Squad
{
    // ---- Who ----
    public string Name;
    public bool IsEnemy;
    public List<Soldier> Members = new List<Soldier>(); // living soldiers only (SquadBrain removes the dead)
    public int StartCount;
    public float StartHealth;                           // total starting Health of all members

    // ---- The order and what it needs ----
    public SquadOrder Order;
    public double OrderStartTime;      // battle time when the current order began
    public Vector2 TargetPoint;        // Assault goal when TargetIsZone is false
    public Objective Zone;      // the capture zone it assaults (when TargetIsZone)
    public bool TargetIsZone;          // Assault: capture the capture zone
    public Vector2 HoldPoint;          // middle of the Hold / Ambush area
    public float AreaRadiusPx;         // size of that area
    public float TriggerDistancePx;    // Ambush: open fire when a spotted enemy is this close
    public Vector2 RallyPoint;         // where FallBack goes
    public Vector2[] Route = new Vector2[0]; // Flank waypoints
    public int RouteIndex;             // the waypoint being walked to
    public string PartnerName = "";    // Flank: the squad to wait for
    public Squad Partner;              // ...once found
    public bool FlankWaiting;          // Flank not started yet: waiting for the partner to start fighting
    public Squad ReinforceTarget;      // Reinforce: the squad being joined

    // ---- Worked out once a second by SquadBrain.UpdateStats ----
    public Vector2 Centre;             // average position of the members
    public float Strength = 1f;        // current total Health / StartHealth
    public int Contacts;               // spotted enemies near the squad
    public Vector2 ContactCentre;      // their average position (last known, updated while there are contacts)
    public int EngagedCount;           // members that have a clear shot at a target right now
    public double LastEngagedTime = -1000;
    public double EngagedSince = -1;   // battle time when the current fight began, or -1 if not fighting
    public bool RequestingHelp;
    public double ContestSince = -1;   // Hold/Ambush: when an enemy first stood in a zone this squad defends, or -1
    public double CounterSince = -1;   // Hold: when the counter-attack condition first became true, or -1
    public bool IsReserve;             // waits until EnemyStrategy sends it somewhere
    public bool Committed;             // a reserve that has been sent
    public bool LastStand;             // already fell back once: holds its ground now instead of retreating again
    public bool Probing;               // Assault sent to look for the enemy (time-pressure probe), not a real assault
    public Vector2 HomePoint;          // where a probing squad goes back to if it finds nothing
    public float FlankSpread;          // 0 = all contacts on one side, 1 = opposite sides (SquadBrain.UpdateStats)
    public double FlankedSince = -1;   // when contacts first became two-sided, or -1
    public bool Flanked;               // contacts have been two-sided for FlankSeconds
    public bool FlankReacted;          // the flank response was already applied (logs once)
    public float LastContactDistance = -1; // distance from centre to contacts last second, or -1 when none
    public double RushSince = -1;      // when the contacts first started closing fast, or -1
    public bool Rushing;               // a Hold squad is being rushed (many contacts closing fast)
    public bool IsScout;               // split off from another squad by a probe (never probed again)
    public bool LaneAmbush;            // Ambush set because a nearby squad is being rushed: back to Hold when the rush ends
    public Squad Parent;               // scouts only: the squad they were split off from
    public bool ReturningHome;         // scouts only: walking back to the parent squad to rejoin it
    public string MergedInto = "";     // set when the last member moved to another squad (so the log does not say "wiped out")
    public double ProbeArrivedAt = -1; // probe: when it reached its spot (waits ProbeHomeSeconds there), or -1
    public Vector2 NearestContact;     // the spotted enemy nearest the squad (used when flanked)

    private readonly float[] _strengthHistory = new float[10]; // the last 10 once-a-second strengths
    private int _historyIndex;

    public Squad()
    {
        for (int i = 0; i < _strengthHistory.Length; i++) _strengthHistory[i] = 1f;
    }

    // For a brand-new squad (scouts) that has no past: Strength and the whole history start at what its members
    // really have, so the 10-second loss check does not see a loss that never happened.
    public void ReseedStrength()
    {
        if (Members.Count == 0 || StartHealth <= 0) return;
        float health = 0;
        foreach (Soldier member in Members) health += member.Health;
        Strength = health / StartHealth;
        for (int i = 0; i < _strengthHistory.Length; i++) _strengthHistory[i] = Strength;
    }

    // Soldiers joined (positive) or left (negative): StartHealth changes by 'startChange' and the current total
    // Health by 'currentChange'. The strength history is rescaled to the new total, so recent real losses are kept
    // and the move itself does not look like a loss.
    // shortcut: assumes the soldiers who move took no damage in the last 10 s (true for scouts, which only leave a quiet squad); upgrade if soldiers ever move mid-fight in bulk.
    public void ChangeHealthTotals(float startChange, float currentChange)
    {
        float oldStart = StartHealth;
        StartHealth += startChange;
        if (StartHealth <= 0) return; // squad is empty
        for (int i = 0; i < _strengthHistory.Length; i++)
        {
            _strengthHistory[i] = (_strengthHistory[i] * oldStart + currentChange) / StartHealth;
        }
        Strength = (Strength * oldStart + currentChange) / StartHealth;
    }

    public int AliveCount
    {
        get { return Members.Count; }
    }

    // Saves this second's strength. Call once a second.
    public void RecordStrength()
    {
        _strengthHistory[_historyIndex] = Strength;
        _historyIndex = (_historyIndex + 1) % _strengthHistory.Length;
    }

    // How much strength was lost over the last 10 seconds (the highest recent strength minus the current one).
    public float LossLast10Seconds()
    {
        float highest = Strength;
        for (int i = 0; i < _strengthHistory.Length; i++)
        {
            if (_strengthHistory[i] > highest) highest = _strengthHistory[i];
        }
        return highest - Strength;
    }

    // The share of living members within 'radiusPx' of 'point' (0 to 1).
    public float FractionNear(Vector2 point, float radiusPx)
    {
        if (Members.Count == 0) return 0;
        int near = 0;
        float radiusSquared = radiusPx * radiusPx;
        foreach (Soldier member in Members)
        {
            if (member.SimPos.DistanceSquaredTo(point) <= radiusSquared) near++;
        }
        return (float)near / Members.Count;
    }
}
