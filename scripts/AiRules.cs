using Godot;

// =====================================================================================================
// AiRules — the numbers that decide WHEN enemy squads switch orders. Stored in data/ai_rules.tres.
//
// Edit them in Godot's Inspector (double-click data/ai_rules.tres). A harder difficulty is just another
// copy of that file with different numbers. Distances are in METRES (the code converts to pixels).
// "Strength" means a squad's total health as a share of what it started with (1 = full, 0.4 = 40%).
// =====================================================================================================
[GlobalClass]
public partial class AiRules : Resource
{
    [ExportGroup("Thinking")]
    [Export] public float ThinkSeconds = 1f;            // squads re-evaluate their order this often
    [Export] public float MinSecondsInOrder = 5f;       // a new order is kept at least this long (stops flicker)
    [Export] public float ContactRadiusMeters = 45f;    // spotted enemies this close to a squad count as its contacts

    [ExportGroup("Fall back")]
    [Export(PropertyHint.Range, "0,1,0.05")] public float FallBackStrength = 0.4f;      // Assault, Ambush and Flank retreat below this
    [Export(PropertyHint.Range, "0,1,0.05")] public float HoldFallBackStrength = 0.3f;  // Hold stands longer
    [Export(PropertyHint.Range, "0,1,0.05")] public float FallBackLoss10Seconds = 0.3f; // ...or after losing this share in 10 s
    [Export(PropertyHint.Range, "0.5,30,0.5")] public float BoundSeconds = 4f;           // while falling back, half the squad moves and half covers; they swap this often
    [Export] public float FallBackTimeoutSeconds = 40f; // give up reaching the rally point after this long and hold where we are

    [ExportGroup("Hold")]
    [Export] public float CounterAttackRatio = 0.5f;        // counter-attack when contacts are fewer than this x our size...
    [Export] public float CounterAttackRangeMeters = 15f;   // ...and within this distance of the hold area's edge...
    [Export] public float CounterAttackSeconds = 10f;       // ...for this long

    [ExportGroup("Contest a zone")]
    [Export] public float ContestRadiusMeters = 25f;   // a Hold or Ambush squad defends zones this close to its area
    [Export] public float ContestMarginMeters = 3f;    // an enemy this far outside the zone circle already counts as inside
    [Export] public float ContestSeconds = 2f;         // ...for this long before the squad moves in

    [ExportGroup("Strategy")]
    [Export] public float StrategySeconds = 1f;         // EnemyStrategy thinks this often
    [Export] public float StrategyRadiusMeters = 30f;   // soldiers this close to a zone count as being at it
    [Export] public float PressureMemorySeconds = 6f;   // spotting flickers, so the biggest recent count is kept this long
    [Export] public float MinPressure = 6f;             // a reserve is sent when (player soldiers - DefenceWeight x defenders) reaches this
    [Export] public float DefenceWeight = 1f;
    [Export] public float PincerSeconds = 8f;           // defenders engaged this long: the reserve flanks instead of walking straight in
    [Export] public float PincerOffsetMeters = 22f;     // how far to the side the flank waypoint is
    [Export] public float RetakeRatio = 1.2f;           // retake a zone when the reserve is this many times the player soldiers near it
    [Export] public float RetakeDelaySeconds = 20f;     // ...once the player has held it this long

    [ExportGroup("Flank")]
    [Export] public float FlankFixSeconds = 10f;                                         // partner squad must be fighting this long first
    [Export(PropertyHint.Range, "0,1,0.05")] public float FlankAbortLoss10Seconds = 0.2f; // a flanking squad that loses this much falls back

    [ExportGroup("Reinforce")]
    [Export] public float ReinforceRatio = 2f;           // a squad asks for help when contacts exceed this x its size
    [Export] public float ReinforceRadiusMeters = 40f;   // only squads this close answer
    [Export(PropertyHint.Range, "0,1,0.05")] public float ReinforceHelpStrength = 0.5f; // ...or when it is fighting below this strength
    [Export(PropertyHint.Range, "0,1,0.05")] public float ReinforceMinStrength = 0.5f;  // squads weaker than this don't go to help

    [ExportGroup("Soldiers")]
    [Export] public float MedicBehindMeters = 3f;       // medics stand this far behind their squad
    [Export] public float CoverSearchMeters = 6f;       // how far a soldier looks for a better firing spot

    private static AiRules _current;

    // The rules in use: data/ai_rules.tres unless Main.AiRulesFile picked another file (a difficulty).
    public static AiRules Current
    {
        set { _current = value; }
        get
        {
            if (_current == null)
            {
                _current = GD.Load<AiRules>("res://data/ai_rules.tres");
            }
            return _current;
        }
    }

    public float ContactRadiusPx
    {
        get { return ContactRadiusMeters * Map.CellPx; }
    }

    public float ReinforceRadiusPx
    {
        get { return ReinforceRadiusMeters * Map.CellPx; }
    }

    public float CounterAttackRangePx
    {
        get { return CounterAttackRangeMeters * Map.CellPx; }
    }

    public float ContestRadiusPx
    {
        get { return ContestRadiusMeters * Map.CellPx; }
    }

    public float StrategyRadiusPx
    {
        get { return StrategyRadiusMeters * Map.CellPx; }
    }

    public float MedicBehindPx
    {
        get { return MedicBehindMeters * Map.CellPx; }
    }

    public float CoverSearchPx
    {
        get { return CoverSearchMeters * Map.CellPx; }
    }
}
