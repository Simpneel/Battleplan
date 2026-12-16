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

    [ExportGroup("Health")]
    [Export] public float MaxHealth = 100f;

    [ExportGroup("Weapon")]
    [Export] public float RangeMeters = 35f;
    // Chance that a shot with a clear line of fire hits, from 0 (never) to 1 (always). Cover and Hold lower it.
    [Export(PropertyHint.Range, "0,1,0.01")] public float Accuracy = 0.5f;
    // Health taken off the target by each bullet that hits, whatever the distance.
    [Export] public float BulletDamage = 5f;
    // Rate of fire: one shot every ShotInterval seconds, or a burst of BurstShots shots BurstGap seconds apart.
    [Export] public float ShotIntervalSeconds = 1.2f;
    [Export] public int BurstShots = 1;
    [Export] public float BurstGapSeconds = 0f;
    // Which bullet sprite is drawn (looks only): 1 = small, 2 = larger.
    [Export(PropertyHint.Range, "1,2,1")] public int BulletSize = 1;
}
