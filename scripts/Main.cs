using Godot;

// =====================================================================================================
// Main — runs the battle. It's attached to the top node of scenes/Main.tscn.
//
//   - At the start it spawns both armies, runs the self-check and pauses the game for PLANNING.
//   - StartBattle() (the Start button) un-pauses it. From then on, 30 times a second, _PhysicsProcess runs
//     one "tick" of the game (see ARCHITECTURE.md, section 4 for the full order).
//   - The battle is OVER when a side holds the zone long enough, a side's HP pool reaches 0, or the player
//     retreats. Then the game pauses again and the HUD shows the results.
//
// Each side has one shared HP pool, in percent (FriendlyPool / EnemyPool). Combat.cs drains them.
// =====================================================================================================
public partial class Main : Node2D
{
    public const int SoldiersPerSide = 15;

    // Shared HP pools (0 to 100%) and how many soldiers each side started with.
    public float FriendlyPool = 100f;
    public float EnemyPool = 100f;
    public int FriendlyStart;
    public int EnemyStart;

    // Other parts of the battle that many scripts need. Main finds them once in _Ready.
    public Map Map;
    public Objective Objective;
    public Bullets Bullets;
    public UnitIndex Units;   // snapshot of all soldiers, rebuilt every tick (see UnitIndex.cs)

    // Battle phase. "{ get; private set; }" means other scripts can read these but only Main changes them.
    public bool Started { get; private set; }
    public bool Retreated { get; private set; }
    public double BattleTime { get; private set; } // seconds of fighting (planning time not counted)

    public double LastTickMs; // how long the last tick took (the stress test reads this)

    // Who won, or Side.None while the battle is still going.
    public Side BattleWinner
    {
        get
        {
            if (Retreated) return Side.Enemy;
            if (Objective.Winner != Side.None) return Objective.Winner;
            if (EnemyPool <= 0) return Side.Friendly;
            if (FriendlyPool <= 0) return Side.Enemy;
            return Side.None;
        }
    }

    // Why the battle ended, in words (shown on the results screen).
    public string EndReason
    {
        get
        {
            if (Retreated) return "You retreated";
            float holdSeconds = BattleRules.Current.HoldSeconds;
            if (Objective.Winner == Side.Friendly) return "You held the zone for " + holdSeconds + " s";
            if (Objective.Winner == Side.Enemy) return "The enemy held the zone for " + holdSeconds + " s";
            if (EnemyPool <= 0) return "Enemy wiped out";
            if (FriendlyPool <= 0) return "Your forces were wiped out";
            return "";
        }
    }

    // Godot calls this once, after all the child nodes (Map, Objective, HUD...) are ready.
    public override void _Ready()
    {
        Combat.Reset();
        GameLog.Time = 0;
        Map = GetNode<Map>("Map");
        Objective = GetNode<Objective>("Objective");
        Bullets = GetNode<Bullets>("Bullets");
        Units = new UnitIndex((Vector2)Map.SizeCells * Map.CellPx);

        // The stress test (a 300-vs-300 speed test) is started with "-- --stress=batched" or "-- --stress=none".
        string stressMode = StressModeFromCommandLine();
        int perSide = SoldiersPerSide;
        if (stressMode != null) perSide = StressTest.SoldiersPerSide;

        // Spawn points in opposite corners (moved inward for the much bigger stress-test armies).
        Vector2 friendlySpawn = new Vector2(200, 1400);
        Vector2 enemySpawn = new Vector2(1400, 200);
        if (stressMode != null)
        {
            friendlySpawn = new Vector2(300, 1300);
            enemySpawn = new Vector2(1300, 300);
        }
        SpawnArmies(friendlySpawn, enemySpawn, perSide);
        Objective.FriendlySideDir = (friendlySpawn - Objective.Position).Normalized();

        // Debug builds (running from the editor) test themselves at startup.
        if (OS.IsDebugBuild() && SelfCheck.Run(Map))
        {
            GameLog.Add("Self-check passed");
        }
        GameLog.Add("Planning: " + perSide + " vs " + perSide + ". Set behaviours and orders, then press Start.");

        // Planning phase: pause the battle. The camera, selection and HUD keep working because their
        // process_mode is set to "Always" in the scene.
        GetTree().Paused = true;

        if (stressMode != null)
        {
            StressTest stressTest = new StressTest();
            stressTest.Mode = stressMode;
            AddChild(stressTest);
            StartBattle();
        }
    }

    // Adds the soldiers to the "Soldiers" node in square blocks. Friendly and enemy soldiers are added in
    // turns (friendly 0, enemy 0, friendly 1, enemy 1, ...), which gives them alternating Serial numbers.
    private void SpawnArmies(Vector2 friendlySpawn, Vector2 enemySpawn, int perSide)
    {
        Node soldiersNode = GetNode("Soldiers");
        var friendlySlots = SelectionManager.FormationSlots(friendlySpawn, perSide);
        var enemySlots = SelectionManager.FormationSlots(enemySpawn, perSide);
        for (int i = 0; i < perSide; i++)
        {
            Soldier friendly = new Soldier();
            friendly.Position = friendlySlots[i];
            friendly.Class = UnitStats.ClassForSpawnIndex(i);
            soldiersNode.AddChild(friendly);

            Soldier enemy = new Soldier();
            enemy.Position = enemySlots[i];
            enemy.Class = UnitStats.ClassForSpawnIndex(i);
            enemy.IsEnemy = true;
            soldiersNode.AddChild(enemy);
        }
        FriendlyStart = perSide;
        EnemyStart = perSide;
    }

    // Returns "batched" or "none" if the game was started with "-- --stress=...", otherwise null.
    private static string StressModeFromCommandLine()
    {
        foreach (string argument in OS.GetCmdlineUserArgs())
        {
            if (argument.StartsWith("--stress=")) return argument.Substring("--stress=".Length);
        }
        return null;
    }

    // The Start button (or Enter) calls this.
    public void StartBattle()
    {
        if (Started) return;
        Started = true;
        GetTree().Paused = false;
        GameLog.Add("[b]Battle started[/b]");
    }

    // The Retreat button's confirmation calls this. Retreating counts as a defeat.
    public void Retreat()
    {
        if (!Started || BattleWinner != Side.None) return;
        Retreated = true;
        GameLog.Add("Retreat ordered");
    }

    // One game tick (30 per second, set by physics_ticks_per_second in project.godot). Godot calls Main's
    // before its children's, so this runs before the soldiers walk and before the zone counts them.
    public override void _PhysicsProcess(double delta)
    {
        long startTime = System.Diagnostics.Stopwatch.GetTimestamp();

        foreach (Soldier soldier in Soldier.All) soldier.BeginTick();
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
            string result = "DEFEAT";
            if (BattleWinner == Side.Friendly) result = "VICTORY";
            GameLog.Add("[b]Battle over: " + result + " - " + EndReason + "[/b]");
            GetTree().Paused = true; // freeze the battlefield behind the results screen
        }

        LastTickMs = System.Diagnostics.Stopwatch.GetElapsedTime(startTime).TotalMilliseconds;
    }
}
