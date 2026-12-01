public enum UnitClass { Rifleman, MachineGunner, Medic }

// Standing behaviour set with keys 1-4 (player) or by the enemy commander.
public enum Behavior { FireAtWill, Hold, Attack, Capture }

// Per-class stats from DESIGN_DECISIONS.md (guesses, tune in playtests). Distances in px: 16 px = 1 m.
// Vision is shorter than weapon range on purpose: soldiers fire at enemies any teammate has spotted.
// ShotInterval/Burst/BurstGap only drive the visual bullets; damage comes from the drain formula.
public readonly record struct UnitStats(
    float SpeedPx, float VisionPx, float RangePx, float Accuracy, float MaxDrain,
    float ShotInterval, int Burst, float BurstGap, int BulletSize)
{
    public static UnitStats For(UnitClass c) => c switch
    {
        UnitClass.MachineGunner => new(2.4f * 16, 20 * 16, 45 * 16, 0.4f, 0.40f, 1.5f, 5, 0.1f, 2),
        UnitClass.Medic => new(3.0f * 16, 16 * 16, 20 * 16, 0.3f, 0.05f, 2.0f, 1, 0f, 1),
        _ => new(3.0f * 16, 20 * 16, 35 * 16, 0.5f, 0.15f, 1.2f, 1, 0f, 1),
    };

    // 15-soldier composition: 10 riflemen, 3 machine gunners, 2 medics (repeats for bigger armies).
    public static UnitClass ClassForSpawnIndex(int i) => (i % 15) switch { < 10 => UnitClass.Rifleman, < 13 => UnitClass.MachineGunner, _ => UnitClass.Medic };
}
