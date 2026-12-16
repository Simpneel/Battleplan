using Godot;

// =====================================================================================================
// BattleRules — the battle's tunable rules, stored in data/battle_rules.tres.
//
// To change capture speed, healing or cover, double-click data/battle_rules.tres in Godot's FileSystem
// panel and edit the numbers in the Inspector — no code needed. Distances are in METRES (1 m = 16 px).
// The numbers written below are only the starting values used if the file is missing a value.
//
// Scripts read the rules with BattleRules.Current (the file is loaded once, the first time it's needed).
// =====================================================================================================
[GlobalClass]
public partial class BattleRules : Resource
{
    [ExportGroup("Capture zone")]
    [Export] public float CaptureSeconds = 30f;              // time to go from 0% to 100% captured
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

    [ExportGroup("Player stances")]
    [Export] public float DefendCoverSearchMeters = 6f;      // Defend: how far a soldier walks to find cover
    [Export] public float DugInSeconds = 3f;                 // Defend: standing still this long makes a soldier dug in
    [Export(PropertyHint.Range, "0,1,0.05")] public float DugInHitModifier = 0.65f; // dug in: enemies hit this much as often
    [Export] public float DugInAccuracyBonus = 1.15f;        // dug in: the soldier's own hit chance is multiplied by this
    [Export] public float BoundSeconds = 3f;                 // Advance and Fall back: half the soldiers move this long, then swap
    [Export(PropertyHint.Range, "0.3,1,0.05")] public float AdvanceStopFraction = 0.6f; // Advance with no goal stops closing at this share of weapon range
    [Export] public float RushSpeedBonus = 0.2f;             // Rush: extra walking speed (0.2 = 20% faster)
    [Export] public float RushCloseMeters = 12f;             // Rush: gets this close to the enemy before stopping
    [Export] public float RushExposedModifier = 1.4f;        // a moving Rusher is hit this much more often
    [Export(PropertyHint.Range, "0.3,1,0.05")] public float AdvanceMovingModifier = 0.85f; // a moving Advance soldier is hit this much as often (the others cover it)
    [Export] public float FallBackSpeedBonus = 0.15f;        // Fall back: extra walking speed
    [Export] public float FlankArcFraction = 0.35f;           // Flank: sideways distance of the arc, as a share of the distance to the target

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

    public float CoverReachPx
    {
        get { return CoverReachMeters * Map.CellPx; }
    }
}
