using Godot;

// =====================================================================================================
// Main — runs the battle. It's attached to the top node of scenes/Main.tscn.
//
//   - At the start it spawns your army and the enemy squads of the mission script (MissionRunner.cs), runs the
//     self-check and pauses the game for PLANNING.
//   - StartBattle() (the Start button) un-pauses it. From then on, 30 times a second, _PhysicsProcess runs
//     one "tick" of the game (order: remember positions, snapshot, separate, Combat.Tick, mission spawns, squad brain, zone, walk).
//   - The battle is OVER when a side holds the zone long enough, a side has no soldiers left, or the player
//     retreats. Then the game pauses again and the HUD shows the results.
//
// Each soldier has its own Health. A side's "pool" (FriendlyPool / EnemyPool) is not stored per side: it is the
// total Health of that side's living soldiers as a percentage of what they started with. RecalculatePools adds it up.
// =====================================================================================================
public partial class Main : Node2D
{
    public const int SoldiersPerSide = 15;
    private const string MissionPath = "res://data/missions/skirmish.tres";

    // Difficulty and mission: drop another AiRules / MissionScript .tres here in the Inspector (empty = defaults).
    [Export] public AiRules AiRulesFile;
    [Export] public MissionScript MissionFile;

    // Each side's total Health as a percentage (0 to 100) of its starting total, and how many soldiers it started with.
    // Only RecalculatePools changes the percentages.
    public float FriendlyPool { get; private set; } = 100f;
    public float EnemyPool { get; private set; } = 100f;
    public int FriendlyStart;
    public int EnemyStart;
    private float _friendlyMaxHealth;
    private float _enemyMaxHealth;

    // Other parts of the battle that many scripts need. Main finds them once in _Ready.
    public Map Map;
    public Objective Objective;
    public Bullets Bullets;
    public UnitIndex Units;   // snapshot of all soldiers, rebuilt every tick (see UnitIndex.cs)
    public MissionRunner Mission = new MissionRunner(); // spawns the enemy squads (see MissionRunner.cs)
    public Vector2 PlayerSpawn;  // where your army starts (the enemy AI expects attacks from this direction)
    public bool EnemyAiEnabled = true; // tests switch the enemy AI off; enemies then just stand and shoot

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
            if (EnemyPool <= 0 && Mission.PendingCount == 0) return Side.Friendly;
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
            if (EnemyPool <= 0 && Mission.PendingCount == 0) return "Enemy wiped out";
            if (FriendlyPool <= 0) return "Your forces were wiped out";
            return "";
        }
    }

    // Godot calls this once, after all the child nodes (Map, Objective, HUD...) are ready.
    public override void _Ready()
    {
        Combat.Reset();
        SquadBrain.Reset();
        AiRules.Current = AiRulesFile; // null means "load the default file"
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
        PlayerSpawn = friendlySpawn;
        Objective.FriendlySideDir = (friendlySpawn - Objective.Position).Normalized();
        SpawnFriendlyArmy(friendlySpawn, perSide);
        if (stressMode != null)
        {
            Mission.StartStress(this, perSide, enemySpawn);
        }
        else
        {
            MissionScript mission = MissionFile;
            if (mission == null) mission = GD.Load<MissionScript>(MissionPath);
            Mission.Start(this, mission);
        }

        // Debug builds (running from the editor) test themselves at startup.
        if (OS.IsDebugBuild() && SelfCheck.Run(Map))
        {
            GameLog.Add("Self-check passed");
        }
        GameLog.Add("Planning: " + FriendlyStart + " vs " + EnemyStart + ". Set behaviours and orders, then press Start.");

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

    // Adds your soldiers to the "Soldiers" node in one square block. (The enemy squads are spawned by MissionRunner.)
    private void SpawnFriendlyArmy(Vector2 friendlySpawn, int perSide)
    {
        Node soldiersNode = GetNode("Soldiers");
        var friendlySlots = SelectionManager.FormationSlots(friendlySpawn, perSide);
        for (int i = 0; i < perSide; i++)
        {
            Soldier friendly = new Soldier();
            friendly.Position = friendlySlots[i];
            friendly.Class = UnitStats.ClassForSpawnIndex(i);
            soldiersNode.AddChild(friendly);
            _friendlyMaxHealth += friendly.Stats.MaxHealth;
        }
        FriendlyStart = perSide;
        RecalculatePools();
    }

    // One line about every enemy squad's order and strength (the tests print it).
    public string EnemySquadSummary()
    {
        return SquadBrain.Summary();
    }

    // MissionRunner calls this for every enemy squad it spawns, so the enemy's "starting total" grows with
    // each attack wave.
    public void RegisterEnemySpawn(float health, int count)
    {
        _enemyMaxHealth += health;
        EnemyStart += count;
        RecalculatePools();
    }

    // Adds up every living soldier's Health. Dead soldiers have left Soldier.All, so they count as 0.
    // Combat.Tick calls this after shooting and healing; the result is read many times a tick, so it is stored.
    public void RecalculatePools()
    {
        float friendlyHealth = 0;
        float enemyHealth = 0;
        foreach (Soldier soldier in Soldier.All)
        {
            if (soldier.IsEnemy) enemyHealth += soldier.Health;
            else friendlyHealth += soldier.Health;
        }
        FriendlyPool = friendlyHealth / _friendlyMaxHealth * 100f;
        EnemyPool = 100f;
        if (_enemyMaxHealth > 0) EnemyPool = enemyHealth / _enemyMaxHealth * 100f;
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
            Mission.Tick(this);
            SquadBrain.Tick(this, (float)delta);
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
