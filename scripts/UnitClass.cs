using Godot;
using System.Collections.Generic;

public enum UnitClass { Rifleman, MachineGunner, Medic }

// Standing behaviour set with keys 1-4 (player) or by the enemy commander.
public enum Behavior { FireAtWill, Hold, Attack, Capture }

// Runtime stats for one class, in pixels (16 px = 1 m), loaded from data/units/<class>.tres (UnitClassStats).
// Vision is shorter than weapon range on purpose: soldiers fire at enemies any teammate has spotted.
// ShotInterval/Burst/BurstGap only drive the visual bullets; damage comes from the drain formula.
public readonly record struct UnitStats(
    float SpeedPx, float VisionPx, float RangePx, float Accuracy, float MaxDrain,
    float ShotInterval, int Burst, float BurstGap, int BulletSize)
{
    private static readonly Dictionary<UnitClass, UnitStats> _cache = new();

    public static UnitStats For(UnitClass c)
    {
        if (_cache.TryGetValue(c, out var stats)) return stats;
        string file = c switch { UnitClass.MachineGunner => "machine_gunner", UnitClass.Medic => "medic", _ => "rifleman" };
        var r = GD.Load<UnitClassStats>($"res://data/units/{file}.tres");
        const float m = Map.CellPx;
        stats = new(r.SpeedMetersPerSecond * m, r.VisionMeters * m, r.RangeMeters * m, r.Accuracy, r.MaxDrainPercentPerSecond,
                    r.ShotIntervalSeconds, r.BurstShots, r.BurstGapSeconds, r.BulletSize);
        _cache[c] = stats;
        return stats;
    }

    // 15-soldier composition: 10 riflemen, 3 machine gunners, 2 medics (repeats for bigger armies).
    public static UnitClass ClassForSpawnIndex(int i) => (i % 15) switch { < 10 => UnitClass.Rifleman, < 13 => UnitClass.MachineGunner, _ => UnitClass.Medic };
}
