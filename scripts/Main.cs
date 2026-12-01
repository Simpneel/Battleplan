using Godot;
using System.Linq;

// The battle: spawns both sides, runs the 30 Hz simulation tick, and tracks the battle's phases:
// planning (paused until Start), running, and over (zone held, a side wiped out, or the player retreated).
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

    public bool Started { get; private set; }
    public bool Retreated { get; private set; }
    public double BattleTime { get; private set; } // seconds of simulated battle (excludes planning)

    // Holding the zone for 60 s wins; so does wiping out the other side (its pool reaching 0). Retreat loses.
    public Side BattleWinner =>
        Retreated ? Side.Enemy
        : Objective.Winner != Side.None ? Objective.Winner
        : EnemyPool <= 0 ? Side.Friendly
        : FriendlyPool <= 0 ? Side.Enemy
        : Side.None;

    public string EndReason =>
        Retreated ? "You retreated"
        : Objective.Winner == Side.Friendly ? "You held the zone for 60 s"
        : Objective.Winner == Side.Enemy ? "The enemy held the zone for 60 s"
        : EnemyPool <= 0 ? "Enemy wiped out"
        : FriendlyPool <= 0 ? "Your forces were wiped out"
        : "";

    // Snapshot of all soldiers, rebuilt every simulation tick; combat, vision and capture query it.
    public UnitIndex Units = null!;

    public override void _Ready()
    {
        Combat.Reset();
        GameLog.Time = 0;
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

        if (OS.IsDebugBuild() && SelfCheck.Run(map)) GameLog.Add("Self-check passed");
        GameLog.Add($"Planning: {perSide} vs {perSide}. Set behaviours and orders, then press Start.");
        // Planning phase: the simulation is paused; camera, selection and HUD keep working (process_mode Always).
        GetTree().Paused = true;
        if (stress != null)
        {
            AddChild(new StressTest { Mode = stress });
            StartBattle();
        }
    }

    public void StartBattle()
    {
        if (Started) return;
        Started = true;
        GetTree().Paused = false;
        GameLog.Add("[b]Battle started[/b]");
    }

    public void Retreat()
    {
        if (!Started || BattleWinner != Side.None) return;
        Retreated = true;
        GameLog.Add("Retreat ordered");
    }

    // Simulation tick (physics_ticks_per_second in project.godot). Runs before the soldiers' own ticks.
    public override void _PhysicsProcess(double delta)
    {
        long start = System.Diagnostics.Stopwatch.GetTimestamp();
        foreach (var s in Soldier.All) s.BeginTick();
        Units.Snapshot(Soldier.All);
        Soldier.SeparateAll(Units, Map, (float)delta);
        if (BattleWinner == Side.None)
        {
            BattleTime += delta;
            GameLog.Time = BattleTime;
            Combat.Tick(this, (float)delta);
        }
        else
        {
            GameLog.Add($"[b]Battle over: {(BattleWinner == Side.Friendly ? "VICTORY" : "DEFEAT")} - {EndReason}[/b]");
            GetTree().Paused = true; // freeze the battlefield behind the results screen
        }
        LastTickMs = System.Diagnostics.Stopwatch.GetElapsedTime(start).TotalMilliseconds;
    }

    // Time the shared tick work above took, for the stress test's budget report.
    public double LastTickMs;
}
