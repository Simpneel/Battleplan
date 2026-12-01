using Godot;
using System.Collections.Generic;

// Soldier behaviour and combat for both sides, run once per simulation tick by Main.
//   Sense (each soldier 5 times a second, spread over ticks): spotting, target choice, movement decisions.
// Spotting is shared: a soldier is "spotted" while any opponent within its own vision range has line of sight
// to it, and every soldier of that side may then fire at it if it is in weapon range.
//   Act (every tick): fire at the sensed target - drain the target side's pool and spawn visual bullets.
// Damage model (DESIGN_DECISIONS.md, option 1a): the GDD drain formula alone decides damage; a shot whose
// line of fire is blocked by blocks_bullets cover drains nothing. Bullets are visual only.
public static class Combat
{
    public const int SenseEveryTicks = 6;          // 30 Hz / 6 = 5 Hz
    public const float HealPerMedic = 0.25f, HealFlashSeconds = 1.5f;
    private const float HealIntervalSeconds = 10f, HoldModifier = 0.8f;
    private const float MaxVisionPx = 20 * 16f;
    private const float SeekRangePx = 60 * 16f; // Attack behaviour looks this far for spotted enemies

    private static readonly List<int> _near = new();
    private static readonly List<(float D2, int J)> _candidates = new();
    private static long _tick;
    private static float _healTimer;

    // Static state belongs to one battle; Main calls this when a battle (re)starts.
    public static void Reset()
    {
        _tick = 0;
        _healTimer = 0;
    }

    public static void Tick(Main main, float dt)
    {
        _tick++;
        var u = main.Units;
        for (int i = 0; i < u.Count; i++)
            if ((i + _tick) % SenseEveryTicks == 0) Sense(u.Units[i], main);
        for (int i = 0; i < u.Count; i++)
        {
            var s = u.Units[i];
            if (s.IsEnemy) ShowIfSeen(s);
            Act(s, main, dt);
        }
        Heal(main, dt);
        ApplyCasualties(main, enemySide: false);
        ApplyCasualties(main, enemySide: true);
        // Drop targets killed this tick right away instead of at each soldier's next sensing round.
        foreach (var s in Soldier.All) if (s.Target is { Dead: true }) s.Target = null;
    }

    private static void Sense(Soldier s, Main main)
    {
        var u = main.Units;
        var map = main.Map;
        if (s.AttackTarget is { Dead: true }) s.AttackTarget = null;
        if (SeenByOpponents(s, u, map)) s.LastSeenTick = _tick;

        // Target: a right-clicked enemy, else the nearest spotted enemy, preferring one in range with a clear shot.
        Soldier? best = null;
        bool inRange = false, clear = false;
        float range2 = s.Stats.RangePx * s.Stats.RangePx;
        if (s.AttackTarget is { } forced)
        {
            float d2 = s.SimPos.DistanceSquaredTo(forced.SimPos);
            best = forced;
            inRange = Spotted(forced) && d2 <= range2;
            clear = inRange && !map.Raycast(s.SimPos, forced.SimPos, Blocks.Bullets, out _);
        }
        else
        {
            u.Near(s.SimPos, s.Behavior == Behavior.Attack ? Mathf.Max(SeekRangePx, s.Stats.RangePx) : s.Stats.RangePx, _near);
            _candidates.Clear();
            foreach (int j in _near)
                if (u.Enemy[j] != s.IsEnemy && Spotted(u.Units[j])) _candidates.Add((u.Pos[j].DistanceSquaredTo(s.SimPos), j));
            _candidates.Sort();
            foreach (var (d2, j) in _candidates)
            {
                if (best != null && d2 > range2) break; // have a fallback, and nothing further away is in range
                var o = u.Units[j];
                bool r = d2 <= range2;
                bool c = r && !map.Raycast(s.SimPos, o.SimPos, Blocks.Bullets, out _);
                if (best == null || c) { best = o; inRange = r; clear = c; }
                if (c) break;
            }
        }
        s.Target = best;
        s.TargetInRange = inRange;
        s.TargetClearShot = clear;
        s.TargetCover = clear ? map.CoverModifier(best!.SimPos, s.SimPos) : 1f;

        DecideMovement(s, main);
    }

    private static void DecideMovement(Soldier s, Main main)
    {
        if (s.ManualMove)
        {
            if (s.IsMoving) return;
            s.ManualMove = false; // arrived: back to the standing behaviour
        }
        switch (s.Behavior)
        {
            case Behavior.Attack:
                if (s.Target == null || (s.TargetInRange && s.TargetClearShot)) { if (s.IsMoving) s.Stop(); }
                else if (!s.IsMoving || s.MoveGoal.DistanceSquaredTo(s.Target.SimPos) > 32 * 32) s.MoveTo(main.Map, s.Target.SimPos);
                break;
            case Behavior.Capture:
                var spot = main.Map.NearestWalkable(main.Objective.SpotFor(s.Serial, s.IsEnemy));
                if (!s.IsMoving && s.SimPos.DistanceSquaredTo(spot) > 24 * 24) s.MoveTo(main.Map, spot);
                break;
        }
    }

    // True while some opponent within its own vision range has line of sight to x.
    private static bool SeenByOpponents(Soldier x, UnitIndex u, Map map)
    {
        u.Near(x.SimPos, MaxVisionPx, _near);
        foreach (int j in _near)
        {
            if (u.Enemy[j] == x.IsEnemy) continue;
            var o = u.Units[j];
            if (o.SimPos.DistanceSquaredTo(x.SimPos) <= o.Stats.VisionPx * o.Stats.VisionPx && map.HasLineOfSight(o.SimPos, x.SimPos))
                return true;
        }
        return false;
    }

    // Spotted by the other side within the last two sensing rounds (a little slack so spotting doesn't flicker).
    public static bool Spotted(Soldier x) => _tick - x.LastSeenTick <= 2 * SenseEveryTicks;

    private static void ShowIfSeen(Soldier enemy)
    {
        bool seen = Spotted(enemy);
        if (seen == enemy.ShownToPlayer) return;
        enemy.ShownToPlayer = seen;
        enemy.Visible = seen;
    }

    private static void Act(Soldier s, Main main, float dt)
    {
        // Standard moves don't fire (DESIGN_DECISIONS.md); neither do soldiers with nothing in range.
        if (s.IsMoving || s.Target is not { Dead: false } t || !s.TargetInRange) { s.BurstLeft = 0; return; }

        if (s.TargetClearShot) // GDD: HP -= MaxDecay x Accuracy x Position_Modifier x Action_Modifier x dt (suppression 0)
        {
            float dmg = DrainPerSecond(s.Stats, s.TargetCover, ActionModifier(t)) * dt;
            if (t.IsEnemy) main.EnemyPool = Mathf.Max(0, main.EnemyPool - dmg);
            else main.FriendlyPool = Mathf.Max(0, main.FriendlyPool - dmg);
            t.DamageTaken += dmg;
            s.DamageDealt += dmg;
        }

        s.FireCooldown -= dt;
        if (s.FireCooldown > 0) return;
        main.Bullets.Fire(s.SimPos, t.SimPos, s.IsEnemy, s.Stats.BulletSize);
        if (s.BurstLeft <= 0) s.BurstLeft = s.Stats.Burst;
        s.BurstLeft--;
        s.FireCooldown = s.BurstLeft > 0 ? s.Stats.BurstGap : s.Stats.ShotInterval * (float)GD.RandRange(0.8, 1.2);
    }

    public static float DrainPerSecond(UnitStats shooter, float coverModifier, float actionModifier) =>
        shooter.MaxDrain * shooter.Accuracy * coverModifier * actionModifier;

    private static float ActionModifier(Soldier target) =>
        target.Behavior == Behavior.Hold && !target.IsMoving ? HoldModifier : 1f;

    private static void Heal(Main main, float dt)
    {
        _healTimer += dt;
        if (_healTimer < HealIntervalSeconds) return;
        _healTimer -= HealIntervalSeconds;
        main.FriendlyPool = HealPool(main.FriendlyPool, enemy: false);
        main.EnemyPool = HealPool(main.EnemyPool, enemy: true);
    }

    // Medics only pulse and log when their side's pool actually goes up.
    private static float HealPool(float pool, bool enemy)
    {
        int medics = 0;
        foreach (var s in Soldier.All) if (s.Class == UnitClass.Medic && s.IsEnemy == enemy) medics++;
        if (medics == 0 || pool <= 0 || pool >= 100) return pool;
        float healed = Mathf.Min(100, pool + HealPerMedic * medics);
        foreach (var s in Soldier.All) if (s.Class == UnitClass.Medic && s.IsEnemy == enemy) s.HealFlash = HealFlashSeconds;
        GameLog.Add($"{GameLog.SideName(enemy)} medics ({medics}) healed +{healed - pool:0.00}% -> {healed:0.0}%");
        return healed;
    }

    // Soldiers alive = ceil(pool% x starting count). Extra soldiers die, most-shot-at first.
    public static int CasualtiesDue(float pool, int start, int alive) =>
        Mathf.Max(0, alive - Mathf.CeilToInt(Mathf.Max(pool, 0) / 100f * start));

    private static void ApplyCasualties(Main main, bool enemySide)
    {
        float pool = enemySide ? main.EnemyPool : main.FriendlyPool;
        int start = enemySide ? main.EnemyStart : main.FriendlyStart;
        int alive = 0;
        foreach (var s in Soldier.All) if (s.IsEnemy == enemySide) alive++;
        for (int due = CasualtiesDue(pool, start, alive); due > 0; due--)
        {
            Soldier? victim = null;
            foreach (var s in Soldier.All)
                if (s.IsEnemy == enemySide && (victim == null || s.DamageTaken > victim.DamageTaken)) victim = s;
            if (victim == null) break;
            victim.Kill();
            GameLog.Add($"{GameLog.SideName(enemySide)} {GameLog.ClassName(victim.Class)} killed (pool {pool:0.0}%, {alive - 1} left)");
            alive--;
        }
    }
}
