using Godot;

// =====================================================================================================
// SoldierRules — the tuning numbers for single enemy soldiers (the behaviours in SoldierTree.cs).
// Stored in data/soldier_rules.tres. Edit them in Godot's Inspector. Distances are in METRES.
// =====================================================================================================
[GlobalClass]
public partial class SoldierRules : Resource
{
    [ExportGroup("Bounding")]
    [Export(PropertyHint.Range, "0.5,30,0.5")] public float AssaultBoundSeconds = 4f; // Assault: with a clear shot, half the squad moves while the other half stands and fires; they swap this often

    [ExportGroup("Wounded")]
    [Export(PropertyHint.Range, "0,1,0.05")] public float WoundedFraction = 0.35f;    // an Assault soldier with less than this share of its Health left pulls back to the squad

    [ExportGroup("Lone soldier")]
    [Export] public float JoinRadiusMeters = 40f;   // a lone soldier looks this far for another squad to join
    [Export] public int JoinMinSize = 3;            // ...that has at least this many living soldiers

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
}
