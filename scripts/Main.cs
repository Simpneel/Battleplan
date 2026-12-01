using Godot;
using System.Linq;

public partial class Main : Node2D
{
    public const int SoldiersPerSide = 15;

    // Shared HP pool per side, in percent, drained by Combat.
    public float FriendlyPool = 100f;
    public float EnemyPool = 100f;
    public int FriendlyStart, EnemyStart;

    public Map Map = null!;
    public Objective Objective = null!;
    public Bullets Bullets = null!;

    // Holding the zone for 60 s wins; so does wiping out the other side (its pool reaching 0).
    private bool _battleOverLogged;

    public Side BattleWinner =>
        Objective.Winner != Side.None ? Objective.Winner
        : EnemyPool <= 0 ? Side.Friendly
        : FriendlyPool <= 0 ? Side.Enemy
        : Side.None;

    // Snapshot of all soldiers, rebuilt every simulation tick; combat, vision and capture will query it too.
    public UnitIndex Units = null!;

    public override void _Ready()
    {
        var map = Map = GetNode<Map>("Map");
        Objective = GetNode<Objective>("Objective");
        Bullets = GetNode<Bullets>("Bullets");
        Units = new UnitIndex((Vector2)map.SizeCells * Map.CellPx);
        var soldiers = GetNode("Soldiers");
        // Debug load test: run with "-- --stress=batched|none" (see StressTest.cs).
        var stress = OS.GetCmdlineUserArgs().FirstOrDefault(a => a.StartsWith("--stress="))?["--stress=".Length..];
        int perSide = stress == null ? SoldiersPerSide : StressTest.SoldiersPerSide;
        // Spawn areas in opposite corners (pulled inward for the bigger stress-test blocks).
        var (ownSpawn, enemySpawn) = stress == null
            ? (new Vector2(200, 1400), new Vector2(1400, 200))
            : (new Vector2(300, 1300), new Vector2(1300, 300));
        var ownSlots = SelectionManager.FormationSlots(ownSpawn, perSide);
        var enemySlots = SelectionManager.FormationSlots(enemySpawn, perSide);
        for (int i = 0; i < perSide; i++)
        {
            soldiers.AddChild(new Soldier { Position = ownSlots[i], Class = UnitStats.ClassForSpawnIndex(i) });
            soldiers.AddChild(new Soldier { Position = enemySlots[i], Class = UnitStats.ClassForSpawnIndex(i), IsEnemy = true });
        }
        FriendlyStart = EnemyStart = perSide;
        Objective.FriendlySideDir = (ownSpawn - Objective.Position).Normalized();

        if (stress != null) AddChild(new StressTest { Mode = stress });
        if (OS.IsDebugBuild())
        {
            if (SelfCheck.Run(map)) GameLog.Add("Self-check passed");
        }
        GameLog.Add($"Battle start: {perSide} vs {perSide}");
    }

    // Simulation tick (physics_ticks_per_second in project.godot). Runs before the soldiers' own ticks.
    public override void _PhysicsProcess(double delta)
    {
        long start = System.Diagnostics.Stopwatch.GetTimestamp();
        foreach (var s in Soldier.All) s.BeginTick();
        Units.Snapshot(Soldier.All);
        Soldier.SeparateAll(Units, Map, (float)delta);
        if (BattleWinner == Side.None) Combat.Tick(this, (float)delta);
        else if (!_battleOverLogged)
        {
            _battleOverLogged = true;
            GameLog.Add($"[b]Battle over: {GameLog.SideName(BattleWinner == Side.Enemy)} wins[/b]");
        }
        LastTickMs = System.Diagnostics.Stopwatch.GetElapsedTime(start).TotalMilliseconds;
    }

    // Time the shared tick work above took, for the stress test's budget report.
    public double LastTickMs;
}
