using Godot;

// Tunable stats for one soldier class, stored as data/units/<class>.tres so they can be edited in Godot's
// Inspector without touching code. Distances in metres (1 m = 16 px). Read at game start via UnitStats.For.
[GlobalClass]
public partial class UnitClassStats : Resource
{
    [ExportGroup("Movement and sight")]
    [Export] public float SpeedMetersPerSecond = 3f;
    [Export] public float VisionMeters = 20f;

    [ExportGroup("Weapon (drain model)")]
    [Export] public float RangeMeters = 35f;
    [Export(PropertyHint.Range, "0,1,0.01")] public float Accuracy = 0.5f;
    [Export] public float MaxDrainPercentPerSecond = 0.15f;

    [ExportGroup("Visual bullets (no effect on damage)")]
    [Export] public float ShotIntervalSeconds = 1.2f;
    [Export] public int BurstShots = 1;
    [Export] public float BurstGapSeconds = 0f;
    [Export(PropertyHint.Range, "1,2,1")] public int BulletSize = 1;
}
