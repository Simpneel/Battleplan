using Godot;

// =====================================================================================================
// BattleRules — the battle's tunable rules, stored in data/battle_rules.tres.
//
// To change the capture zone, healing or cover, double-click data/battle_rules.tres in Godot's FileSystem
// panel and edit the numbers in the Inspector — no code needed. Distances are in METRES (1 m = 16 px).
// The numbers written below are only the starting values used if the file is missing a value.
//
// Scripts read the rules with BattleRules.Current (the file is loaded once, the first time it's needed).
// =====================================================================================================
[GlobalClass]
public partial class BattleRules : Resource
{
    [ExportGroup("Capture zone")]
    // A quarter of the 100 x 100 m map's area: radius = square root of (100 x 100 / 4 / pi) = 28.2 m.
    [Export] public float ZoneRadiusMeters = 28.2f;
    [Export] public float CaptureSeconds = 30f;              // time to go from 0% to 100% captured
    [Export] public float HoldSeconds = 60f;                 // hold the captured zone this long to win
    [Export] public float NeutralDecayPercentPerSecond = 1f; // how fast unfinished progress drops when nobody is inside

    [ExportGroup("Healing")]
    [Export] public float HealHpPerMedic = 4f;               // Health each medic restores to its most wounded ally...
    [Export] public float HealIntervalSeconds = 10f;         // ...every this many seconds

    [ExportGroup("Hit chance modifiers")]
    // Multipliers on the chance of being hit (1 = normal). Damage per hit never changes. See Map.CoverModifier and Combat.ActionModifier.
    [Export(PropertyHint.Range, "0,1,0.05")] public float FullCover = 0.25f;  // next to something that stops bullets
    [Export(PropertyHint.Range, "0,1,0.05")] public float LightCover = 0.5f;  // next to something that only blocks sight
    [Export] public float CoverReachMeters = 2.5f;           // how close the cover must be to count
    [Export(PropertyHint.Range, "0,1,0.05")] public float HoldModifier = 0.8f; // soldiers on Hold ("dug in")

    private static BattleRules _current;

    // The rules from data/battle_rules.tres, loaded the first time they're asked for.
    public static BattleRules Current
    {
        get
        {
            if (_current == null)
            {
                _current = GD.Load<BattleRules>("res://data/battle_rules.tres");
            }
            return _current;
        }
    }

    public float ZoneRadiusPx
    {
        get { return ZoneRadiusMeters * Map.CellPx; }
    }

    public float CoverReachPx
    {
        get { return CoverReachMeters * Map.CellPx; }
    }
}
