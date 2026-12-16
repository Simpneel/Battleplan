using Godot;
using System.Collections.Generic;

// =====================================================================================================
// UnitClass.cs — the kinds of soldiers, the behaviours they can have, and their stats.
//
// An "enum" is a fixed list of named options. A soldier's Class is one of UnitClass's options and its
// Behavior is one of Behavior's options.
// =====================================================================================================

public enum UnitClass
{
    Rifleman,
    MachineGunner,
    Medic,
}

// The standing order a soldier follows until it gets a new one. The player sets these with keys 1-4 and S
// (see SelectionManager); the enemy AI sets Hold or FireAtWill on its soldiers. Combat.cs carries them out.
public enum Behavior
{
    FireAtWill, // key S: stay where you are and shoot whatever is in range (the default)
    Hold,       // enemy AI only: same as FireAtWill, but harder to hit (BattleRules.HoldModifier)
    Attack,     // key 3, "Rush": run at the nearest spotted enemy and get close (also used to attack one named enemy)
    Capture,    // key 4: walk to a spot in the capture zone, then shoot from there
    Defend,     // key 1: step to cover, then dig in (harder to hit, hits better); never chases
    Advance,    // key 2: move toward a goal point or the nearest enemy in bounds, half moving while half fire
}

// The stats of one soldier class, ready for the game to use (distances already converted to pixels).
// They're read from data/units/<class>.tres the first time they're needed, then remembered.
// Vision is shorter than weapon range on purpose: soldiers may shoot at enemies a teammate has spotted.
public class UnitStats
{
    public float SpeedPx;       // pixels per second
    public float VisionPx;      // how far the soldier can see, in pixels
    public float RangePx;       // how far the weapon reaches, in pixels
    public float Accuracy;      // chance that a shot hits, 0 to 1
    public float MaxHealth;     // starting Health of one soldier of this class
    public float BulletDamage;  // Health taken off the target by one hit
    public float ShotInterval;  // seconds between shots (or between bursts)
    public int Burst;           // shots per burst (1 = single shots)
    public float BurstGap;      // seconds between shots inside a burst
    public int BulletSize;      // 1 = small sprite, 2 = larger sprite (looks only)

    // Stats already loaded, so each .tres file is only read once.
    private static readonly Dictionary<UnitClass, UnitStats> _loaded = new Dictionary<UnitClass, UnitStats>();

    // Returns the stats for a class, loading its .tres file the first time.
    public static UnitStats For(UnitClass unitClass)
    {
        if (_loaded.ContainsKey(unitClass))
        {
            return _loaded[unitClass];
        }

        string fileName = "rifleman";
        if (unitClass == UnitClass.MachineGunner) fileName = "machine_gunner";
        if (unitClass == UnitClass.Medic) fileName = "medic";
        UnitClassStats file = GD.Load<UnitClassStats>("res://data/units/" + fileName + ".tres");

        float pixelsPerMetre = Map.CellPx; // 16
        UnitStats stats = new UnitStats();
        stats.SpeedPx = file.SpeedMetersPerSecond * pixelsPerMetre;
        stats.VisionPx = file.VisionMeters * pixelsPerMetre;
        stats.RangePx = file.RangeMeters * pixelsPerMetre;
        stats.Accuracy = file.Accuracy;
        stats.MaxHealth = file.MaxHealth;
        stats.BulletDamage = file.BulletDamage;
        stats.ShotInterval = file.ShotIntervalSeconds;
        stats.Burst = file.BurstShots;
        stats.BurstGap = file.BurstGapSeconds;
        stats.BulletSize = file.BulletSize;

        _loaded[unitClass] = stats;
        return stats;
    }

    // Which class the soldier with spawn number 'index' gets. Every group of 15 soldiers is
    // 10 riflemen (numbers 0-9), 3 machine gunners (10-12) and 2 medics (13-14).
    public static UnitClass ClassForSpawnIndex(int index)
    {
        int positionInGroup = index % 15;
        if (positionInGroup < 10) return UnitClass.Rifleman;
        if (positionInGroup < 13) return UnitClass.MachineGunner;
        return UnitClass.Medic;
    }
}
