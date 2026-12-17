using Godot;
using System.Collections.Generic;

// =====================================================================================================
// Main — runs the battle. It's attached to the top node of scenes/Main.tscn.
//
//   - At the start it spawns your army and the enemy squads of the mission script (MissionRunner.cs) and
//     pauses the game for PLANNING.
//   - StartBattle() (the Start button) un-pauses it. From then on, 30 times a second, _PhysicsProcess runs
//     one "tick" of the game (order: remember positions, snapshot, separate, Combat.Tick, bonus troops,
//     mission spawns, squad brain, enemy strategy, path queue, then each zone counts its soldiers and each soldier walks).
//   - The battle is OVER when you hold every capture zone, a side has no soldiers left, or the player
//     retreats. Then the game pauses again and the HUD shows the results.
//   - The first time you capture a zone that has BonusTroops set, that many new soldiers arrive there.
//
// Each soldier has its own Health. A side's "pool" (FriendlyPool / EnemyPool) is not kept per soldier: it is the
// total Health of that side's living soldiers as a percentage of what they started with (bonus troops and
// enemy waves add to the starting total when they arrive). RecalculatePools adds it up and stores the result.
// =====================================================================================================
public partial class Main : Node2D
{
    private const string MissionPath = "res://data/missions/attack.tres";
    private const double PathBudgetMilliseconds = 6; // time per tick (of 33) that route searches may use, see PathQueue.cs

    // Your army: how many soldiers and where they start (in metres from the top left corner of the map).
    [Export] public int PlayerSoldiers = 50;
    [Export] public Vector2 PlayerSpawnMeters = new Vector2(75, 330);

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
    public List<Objective> Zones = new List<Objective>(); // the capture zones, in scene order (first = nearest your start)
    public Bullets Bullets;
    public UnitIndex Units;   // snapshot of all soldiers, rebuilt every tick (see UnitIndex.cs)
    public MissionRunner Mission = new MissionRunner(); // spawns the enemy squads (see MissionRunner.cs)
    public Vector2 PlayerSpawn;  // where your army starts, in pixels (the enemy AI expects attacks from this direction)
    public PauseMenu Pause;      // the Esc menu, created in _Ready
    public bool EnemyAiEnabled = true; // can be switched off; enemies then just stand and shoot

    // Battle phase. "{ get; private set; }" means other scripts can read these but only Main changes them.
    public bool Started { get; private set; }
    public bool Retreated { get; private set; }
    public double BattleTime { get; private set; } // seconds of fighting (planning time not counted)

    // How many zones the player holds right now.
    public int ZonesHeldByPlayer
    {
        get
        {
            int held = 0;
            foreach (Objective zone in Zones)
            {
                if (zone.HeldBy == Side.Friendly) held++;
            }
            return held;
        }
    }

    // Who won, or Side.None while the battle is still going, and why (shown on the results screen).
    // Worked out once at the start of every tick (and on Retreat) by UpdateResult, then only read.
    public Side BattleWinner { get; private set; } = Side.None;
    public string EndReason { get; private set; } = "";

    // Checks the end conditions in order and stores the result together with its reason.
    private void UpdateResult()
    {
        if (Retreated) SetResult(Side.Enemy, "You retreated");
        else if (Zones.Count > 0 && ZonesHeldByPlayer == Zones.Count) SetResult(Side.Friendly, "You captured all " + Zones.Count + " zones");
        else if (EnemyPool <= 0 && Mission.PendingCount == 0) SetResult(Side.Friendly, "Enemy wiped out");
        else if (FriendlyPool <= 0) SetResult(Side.Enemy, "Your forces were wiped out");
        else SetResult(Side.None, "");
    }

    private void SetResult(Side winner, string reason)
    {
        BattleWinner = winner;
        EndReason = reason;
    }

    // Forgets the state that the static classes keep between battles. Add every new static class that holds
    // battle state here, or its old values leak into the next battle ("Play again" reloads the scene).
    private void ResetStaticState()
    {
        Combat.Reset();
        SquadBrain.Reset();
        EnemyStrategy.Reset();
        PathQueue.Reset();
        GameLog.Reset();
        Soldier.ResetSerials();
        AiRules.Current = AiRulesFile; // null means "load the default file"
    }

    // Godot calls this once, after all the child nodes (Map, Zones, HUD...) are ready.
    public override void _Ready()
    {
        ResetStaticState();
        Map = GetNode<Map>("Map");
        Bullets = GetNode<Bullets>("Bullets");
        Units = new UnitIndex((Vector2)Map.SizeCells * Map.CellPx);
        Pause = new PauseMenu();
        AddChild(Pause);

        PlayerSpawn = PlayerSpawnMeters * Map.CellPx;
        foreach (Node child in GetNode("Zones").GetChildren())
        {
            Objective zone = child as Objective;
            if (zone == null) continue;
            zone.SetMain(this);
            zone.FriendlySideDir = (PlayerSpawn - zone.Position).Normalized();
            Zones.Add(zone);
        }

        SpawnFriendlies(PlayerSpawn, PlayerSoldiers, 0);
        MissionScript mission = MissionFile;
        if (mission == null) mission = GD.Load<MissionScript>(MissionPath);
        Mission.Start(this, mission);

        GameLog.Add("Planning: " + FriendlyStart + " vs " + EnemyStart + ". Set stances and orders, then press Start.");

        // Planning phase: pause the battle. The camera, selection and HUD keep working because their
        // process_mode is set to "Always" in the scene.
        GetTree().Paused = true;
    }

    // Adds 'count' of your soldiers to the "Soldiers" node in one square block around 'centre'.
    // With medics = 0 the usual mix is used (10 riflemen, 3 machine gunners, 2 medics per 15); otherwise the
    // last 'medics' soldiers are medics and the rest riflemen. (The enemy squads are spawned by MissionRunner.)
    private void SpawnFriendlies(Vector2 centre, int count, int medics)
    {
        Node soldiersNode = GetNode("Soldiers");
        List<Vector2> slots = Formations.FormationSlots(centre, count);
        for (int i = 0; i < count; i++)
        {
            Soldier friendly = new Soldier();
            friendly.Position = Map.NearestWalkable(slots[i]);
            friendly.Class = UnitStats.ClassForSpawnIndex(i);
            if (medics > 0)
            {
                friendly.Class = UnitClass.Rifleman;
                if (i >= count - medics) friendly.Class = UnitClass.Medic;
            }
            soldiersNode.AddChild(friendly);
            _friendlyMaxHealth += friendly.Stats.MaxHealth;
        }
        FriendlyStart += count;
        RecalculatePools();
    }

    // The first time you hold a zone with BonusTroops, those soldiers arrive on your side of it.
    private void PayCaptureBonuses()
    {
        foreach (Objective zone in Zones)
        {
            if (zone.HeldBy != Side.Friendly || zone.BonusPaid) continue;
            zone.BonusPaid = true;
            if (zone.BonusTroops <= 0) continue;

            SpawnFriendlies(zone.Position + zone.FriendlySideDir * (zone.RadiusPx * 0.5f), zone.BonusTroops, zone.BonusMedics);
            GameLog.Add(zone.ZoneName + ": " + zone.BonusTroops + " reinforcements arrive (" + zone.BonusMedics + " medics)");
        }
    }

    // The zone a soldier of that side should go and take: the nearest one its side does not hold yet
    // (or just the nearest one if its side holds them all).
    public Objective NearestZoneToTake(Vector2 from, bool isEnemy)
    {
        Side ownSide = Side.Friendly;
        if (isEnemy) ownSide = Side.Enemy;

        Objective best = null;
        float bestDistance = float.MaxValue;
        for (int pass = 0; pass < 2 && best == null; pass++)
        {
            foreach (Objective zone in Zones)
            {
                if (pass == 0 && zone.HeldBy == ownSide) continue; // first pass skips zones already held
                float distance = from.DistanceSquaredTo(zone.Position);
                if (distance < bestDistance)
                {
                    bestDistance = distance;
                    best = zone;
                }
            }
        }
        return best;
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
        UpdateResult();
        GameLog.Add("Retreat ordered");
    }

    // One game tick (30 per second, set by physics_ticks_per_second in project.godot). Godot calls Main's
    // before its children's, so this runs before the soldiers walk and before the zones count them.
    public override void _PhysicsProcess(double delta)
    {
        if (BattleWinner == Side.None) UpdateResult(); // once decided, the result stays
        foreach (Soldier soldier in Soldier.All) soldier.BeginTick();
        Units.Snapshot(Soldier.All);
        Soldier.SeparateAll(Units, Map, (float)delta);

        if (BattleWinner == Side.None)
        {
            BattleTime += delta;
            GameLog.Time = BattleTime;
            Combat.Tick(this, (float)delta);
            PayCaptureBonuses();
            Mission.Tick(this);
            SquadBrain.Tick(this, (float)delta);
            EnemyStrategy.Tick(this, (float)delta);
            PathQueue.Process(Map, PathBudgetMilliseconds);
            if (GameLog.SummaryDue(false)) GameLog.FlushSummary(Combat.CountAlive(false), Combat.CountAlive(true));
        }
        else
        {
            GameLog.FlushSummary(Combat.CountAlive(false), Combat.CountAlive(true)); // the last losses before the end
            string result = "DEFEAT";
            if (BattleWinner == Side.Friendly) result = "VICTORY";
            GameLog.Add("[b]Battle over: " + result + " - " + EndReason + "[/b]");
            GetTree().Paused = true; // freeze the battlefield behind the results screen
        }
    }
}
