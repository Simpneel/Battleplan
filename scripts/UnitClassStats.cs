using Godot;

// =====================================================================================================
// UnitClassStats — describes what goes inside a soldier stats file (data/units/*.tres).
//
// Each class (rifleman, machine gunner, medic) has one .tres file made from this. To change a class,
// double-click its file in Godot's FileSystem panel and edit the numbers in the Inspector — no code needed.
// Distances are in METRES here; UnitClass.cs converts them to pixels (16 px = 1 m) when the game starts.
//
// [GlobalClass] lets Godot offer this as a resource type in the editor.
// [Export] makes a value appear in the Inspector. [ExportGroup] puts the values under a heading.
// =====================================================================================================
[GlobalClass]
public partial class UnitClassStats : Resource
{
    [ExportGroup("Movement and sight")]
    [Export] public float SpeedMetersPerSecond = 3f;
    [Export] public float VisionMeters = 20f;

    [ExportGroup("Weapon (drain model)")]
    [Export] public float RangeMeters = 35f;
    // How well the soldier aims, from 0 (never hits) to 1 (always hits).
    [Export(PropertyHint.Range, "0,1,0.01")] public float Accuracy = 0.5f;
    // The most HP (in % of the enemy pool) this soldier can drain per second with perfect aim.
    [Export] public float MaxDrainPercentPerSecond = 0.15f;

    // These only change how the bullet sprites look. Damage comes from the drain values above.
    [ExportGroup("Visual bullets (no effect on damage)")]
    [Export] public float ShotIntervalSeconds = 1.2f;
    [Export] public int BurstShots = 1;
    [Export] public float BurstGapSeconds = 0f;
    // 1 = small bullet sprite, 2 = larger one.
    [Export(PropertyHint.Range, "1,2,1")] public int BulletSize = 1;
}
