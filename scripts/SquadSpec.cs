using Godot;

// =====================================================================================================
// SquadSpec — the recipe for one enemy squad in a mission: who is in it, where it starts, when it
// appears and what its first order is. A MissionScript holds a list of these.
//
// All places are in METRES (1 m = 16 px) on the map, x to the right and y downwards.
// =====================================================================================================
[GlobalClass]
public partial class SquadSpec : Resource
{
    [ExportGroup("Who")]
    [Export] public string SquadName = "Squad";
    [Export] public int Riflemen = 4;
    [Export] public int MachineGunners = 1;
    [Export] public int Medics = 0;

    [ExportGroup("When and where")]
    [Export] public float SpawnDelaySeconds = 0f;   // 0 = there from the start; later numbers make an attack wave
    [Export] public Vector2 SpawnMeters;            // the middle of the starting block of soldiers
    [Export] public Vector2 RallyMeters;            // where the squad retreats to (a spot near its own side)

    [ExportGroup("First order")]
    [Export] public SquadOrder StartOrder = SquadOrder.Assault;
    // Assault: capture the zone (true) or walk to TargetMeters (false). Hold and Ambush: the area's middle is the
    // zone's centre (true) or TargetMeters (false).
    [Export] public bool TargetIsZone = true;
    [Export] public int ZoneIndex = 0;   // which zone to assault (0 = first child of the scene's Zones node)
    [Export] public Vector2 TargetMeters;
    [Export] public float AreaRadiusMeters = 8f;    // Hold and Ambush: soldiers pick firing spots inside this radius
    [Export] public float TriggerDistanceMeters = 25f; // Ambush: open fire when a spotted enemy comes this close

    [ExportGroup("Strategy")]
    // A reserve waits (Hold) far behind the front until EnemyStrategy sends it to the zone that needs it.
    [Export] public bool IsReserve = false;

    [ExportGroup("Flank")]
    // Waypoints to walk through, in order. The squad waits until the partner squad (by name) has been fighting
    // for a while, then follows them and finally assaults its target.
    [Export] public Vector2[] RouteMeters = new Vector2[0];
    [Export] public string PartnerName = "";
}
