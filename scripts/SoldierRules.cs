using Godot;

// =====================================================================================================
// SoldierRules — the tuning numbers for single enemy soldiers (the behaviours in SoldierTree.cs).
// Stored in data/soldier_rules.tres. Edit them in Godot's Inspector. Distances are in METRES.
// Each behaviour has an Enabled switch: turn it off to see how the battle plays without it.
// =====================================================================================================
[GlobalClass]
public partial class SoldierRules : Resource
{
    [ExportGroup("Bounding")]
    [Export] public bool EnableBounding = true;
    [Export(PropertyHint.Range, "0.5,30,0.5")] public float AssaultBoundSeconds = 4f; // Assault: with a clear shot, half the squad moves while the other half stands and fires; they swap this often
    [Export(PropertyHint.Range, "0,1,0.05")] public float BoundMinRangeFraction = 0.6f; // only bound when the target is farther than this share of weapon range; closer, everyone stands and fires

    [ExportGroup("Wounded")]
    [Export] public bool EnableWoundedPullBack = true;
    [Export(PropertyHint.Range, "0,1,0.05")] public float WoundedFraction = 0.35f;    // a soldier with less than this share of its Health left pulls back (Assault: to the squad; Hold/Ambush: to a medic)
    [Export] public float WoundedMedicRadiusMeters = 15f; // Hold/Ambush: a wounded soldier walks to a medic of its side this close

    [ExportGroup("Lone soldier")]
    [Export] public bool EnableJoinSquad = true;
    [Export] public float JoinRadiusMeters = 40f;   // a lone soldier looks this far for another squad to join
    [Export] public int JoinMinSize = 3;            // ...that has at least this many living soldiers
    [Export] public float JoinArrivalMeters = 6f;   // within this distance of that squad's place it has joined
    [Export] public float JoinRestSeconds = 30f;    // then it runs its own order for this long before joining again

    [ExportGroup("Flanked")]
    [Export] public bool EnableFlankRelocation = true;
    [Export] public float FlankRadiusMeters = 15f;  // a spotted enemy this close, outside the target's direction, counts as a flanker
    [Export] public float FlankSearchMeters = 6f;   // the soldier steps to cover facing the flanker within this distance
    [Export] public float FlankCooldownSeconds = 3f; // searches at most this often

    [ExportGroup("Machine gun overwatch")]
    [Export] public bool EnableOverwatch = true;
    [Export] public float OverwatchSearchMeters = 4f;   // a machine gunner looks this far around its firing spot for a long lane
    [Export] public float OverwatchRecheckSeconds = 20f; // it chooses again this often

    [ExportGroup("Spread out")]
    [Export] public bool EnableSpread = true;
    [Export] public float SpreadRadiusMeters = 2f;      // allies this close count as crowding
    [Export] public int SpreadMinAllies = 3;            // ...at least this many of them
    [Export] public float SpreadStepMeters = 2.5f;      // the soldier steps this far away from the crowd
    [Export] public float SpreadCooldownSeconds = 1.5f; // steps at most this often

    private static SoldierRules _current;

    // The rules in use: data/soldier_rules.tres.
    public static SoldierRules Current
    {
        get
        {
            if (_current == null)
            {
                _current = GD.Load<SoldierRules>("res://data/soldier_rules.tres");
            }
            return _current;
        }
    }

    public float JoinRadiusPx
    {
        get { return JoinRadiusMeters * Map.CellPx; }
    }

    public float JoinArrivalPx
    {
        get { return JoinArrivalMeters * Map.CellPx; }
    }

    public float WoundedMedicRadiusPx
    {
        get { return WoundedMedicRadiusMeters * Map.CellPx; }
    }

    public float FlankRadiusPx
    {
        get { return FlankRadiusMeters * Map.CellPx; }
    }

    public float FlankSearchPx
    {
        get { return FlankSearchMeters * Map.CellPx; }
    }

    public float OverwatchSearchPx
    {
        get { return OverwatchSearchMeters * Map.CellPx; }
    }

    public float SpreadRadiusPx
    {
        get { return SpreadRadiusMeters * Map.CellPx; }
    }

    public float SpreadStepPx
    {
        get { return SpreadStepMeters * Map.CellPx; }
    }
}
