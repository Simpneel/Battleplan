using Godot;
using System.Linq;

public partial class Main : Node2D
{
    private const int SoldiersPerSide = 15;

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
        // Debug load test: run with "-- --stress=nodes|batched|none" (see StressTest.cs).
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
            SelfCheck(map);
            if (!_selfCheckFailed) GameLog.Add("Self-check passed");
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

    private static bool _selfCheckFailed;

    private static void Fail(string message)
    {
        _selfCheckFailed = true;
        GD.PushError(message);
        GameLog.Add($"[color=red]{message}[/color]");
    }

    private static void SelfCheck(Map map)
    {
        var slots = SelectionManager.FormationSlots(Vector2.Zero, SoldiersPerSide);
        if (slots.Count != SoldiersPerSide || slots.Distinct().Count() != SoldiersPerSide)
            Fail("Self-check: formation slots are wrong");

        var buildingCentre = new Vector2(620, 640); // inside the first obstacle in Main.tscn
        if (map.IsWalkable(buildingCentre)) Fail("Self-check: obstacle not marked solid");
        if (map.IsWalkable(new Vector2(1000, 160))) Fail("Self-check: pond water not marked solid");
        if (map.IsWalkable(new Vector2(200, 300))) Fail("Self-check: tree does not block movement");
        if (map.HasLineOfSight(new Vector2(400, 640), new Vector2(800, 640))) Fail("Self-check: building does not block vision");
        if (!map.HasLineOfSight(new Vector2(420, 1300), new Vector2(420, 1100))) Fail("Self-check: open ground blocks vision");
        if (!map.HasLineOfSight(new Vector2(420, 850), new Vector2(420, 950))) Fail("Self-check: boulder blocks vision");
        // Bullets: a boulder (420, 900) stops them before its centre; a tree (200, 300) and open ground don't.
        if (!map.Raycast(new Vector2(420, 800), new Vector2(420, 1000), Blocks.Bullets, out var stop) || stop.Y < 840 || stop.Y > 900)
            Fail($"Self-check: boulder does not stop bullets where expected (stopped at {stop})");
        if (map.Raycast(new Vector2(100, 300), new Vector2(300, 300), Blocks.Bullets, out _)) Fail("Self-check: tree stops bullets");
        if (map.Raycast(new Vector2(420, 1300), new Vector2(420, 1100), Blocks.Bullets, out _)) Fail("Self-check: open ground stops bullets");
        if (map.Raycast(new Vector2(1000, 500), new Vector2(1000, 500), Blocks.Bullets, out _)) Fail("Self-check: zero-length ray hit something");
        // Cover: beside a boulder facing the shooter = full cover, beside a tree = light cover, open = none.
        if (!Mathf.IsEqualApprox(map.CoverModifier(new Vector2(420, 944), new Vector2(420, 500)), 0.25f) ||
            !Mathf.IsEqualApprox(map.CoverModifier(new Vector2(200, 352), new Vector2(200, 100)), 0.5f) ||
            !Mathf.IsEqualApprox(map.CoverModifier(new Vector2(420, 944), new Vector2(420, 1400)), 1f) ||
            !Mathf.IsEqualApprox(map.CoverModifier(new Vector2(420, 1300), new Vector2(420, 1100)), 1f))
            Fail("Self-check: cover modifiers are wrong");
        // Drain and casualties: rifleman in the open 0.15 x 0.5 = 0.075 %/s; pool 50% of 15 keeps 8 alive.
        if (!Mathf.IsEqualApprox(Combat.DrainPerSecond(UnitStats.For(UnitClass.Rifleman), 1, 1), 0.075f) ||
            Combat.CasualtiesDue(50, 15, 15) != 7 || Combat.CasualtiesDue(100, 15, 15) != 0 || Combat.CasualtiesDue(0, 15, 3) != 3)
            Fail("Self-check: drain or casualty maths is wrong");

        // Capture rules (one simulated tick = 1/30 s).
        var zone = new Objective();
        void Run(int friendly, int enemy, float seconds) { for (int t = 0; t < seconds * 30; t++) zone.Step(friendly, enemy, 1f / 30); }
        Run(2, 0, 15);
        bool ok = zone.Dominant == Side.Friendly && Mathf.IsEqualApprox(zone.Progress, 0.5f, 0.01f);
        Run(2, 2, 10); // contested, not outnumbered: paused
        ok &= Mathf.IsEqualApprox(zone.Progress, 0.5f, 0.01f);
        Run(2, 3, 20); // outnumbered: drains to 0 in 15 s, then enemy becomes dominant but is paused by 2 friendlies
        ok &= zone.Dominant == Side.Enemy && zone.Progress == 0;
        Run(0, 3, 30); // enemy alone captures
        ok &= zone.HeldBy == Side.Enemy && zone.Progress == 1 && zone.Winner == Side.None;
        Run(1, 3, 30); // friendly inside but outnumbered by the holder: hold timer paused
        ok &= zone.Winner == Side.None && zone.HoldLeft > Objective.HoldSeconds - 0.1f;
        Run(0, 0, 61); // empty held zone: no decay, timer finishes
        ok &= zone.Winner == Side.Enemy && zone.Progress == 1;
        var decay = new Objective();
        for (int t = 0; t < 150; t++) decay.Step(1, 0, 1f / 30); // 5 s -> ~16.7%
        for (int t = 0; t < 300; t++) decay.Step(0, 0, 1f / 30); // 10 s empty -> -10%
        ok &= Mathf.IsEqualApprox(decay.Progress, 5f / 30 - 0.1f, 0.01f);
        zone.Free(); decay.Free();
        if (!ok) Fail("Self-check: capture zone rules are wrong");

        // Random rays in all directions: the exact raycast must agree with stepping along the line 0.25 px at a time.
        // A ray that only grazes the corner of a blocked cell may legitimately differ, so a ray shifted 1 px to
        // either side agreeing is accepted too.
        var rng = new RandomNumberGenerator { Seed = 7 };
        for (int i = 0; i < 300; i++)
        {
            var from = new Vector2(rng.RandfRange(0, 1600), rng.RandfRange(0, 1600));
            var to = new Vector2(rng.RandfRange(0, 1600), rng.RandfRange(0, 1600));
            bool hit = map.Raycast(from, to, Blocks.Bullets, out var at);
            int steps = Mathf.CeilToInt(from.DistanceTo(to) * 4);
            bool Agrees(Vector2 a, Vector2 b)
            {
                int first = Enumerable.Range(0, steps + 1).FirstOrDefault(k => map.CellBlocks(a.Lerp(b, (float)k / steps), Blocks.Bullets), -1);
                return hit == (first >= 0) && (!hit || at.DistanceTo(a.Lerp(b, (float)first / steps)) <= 1.5f);
            }
            var side = (to - from).Orthogonal().Normalized();
            if (!Agrees(from, to) && !Agrees(from + side, to + side) && !Agrees(from - side, to - side) && !(hit && at.DistanceTo(to) < 1))
            { Fail($"Self-check: raycast {from}->{to} (hit={hit} at {at}) disagrees with stepping"); break; }
        }
        var path = map.FindPath(new Vector2(200, 1400), buildingCentre);
        if (path.Length == 0 || !path.All(map.IsWalkable))
            Fail("Self-check: path into an obstacle is empty or crosses a solid cell");

        // Spacing: two stopped soldiers on one spot get opposite-ish pushes; far, moving or lone ones get none.
        var test = new UnitIndex(new Vector2(1600, 1600))
        {
            Pos = [new(100, 100), new(100, 100), new(500, 500), new(505, 500), new(900, 900), new(940, 900)],
            Moving = [false, false, true, false, false, false],
            Count = 6,
        };
        test.Build();
        var push = new Vector2[test.Count];
        Soldier.ComputePushes(test, push);
        if (push[0] == Vector2.Zero || push[1] == Vector2.Zero || push[0].Dot(push[1]) >= 0 ||
            push[2] != Vector2.Zero || push[3] != Vector2.Zero || push[4] != Vector2.Zero)
            Fail("Self-check: spacing pushes are wrong");
        // Radius query across a cell border (cells are 64 px): 900 -> 940 is 40 px apart.
        var near = new System.Collections.Generic.List<int>();
        test.Near(new Vector2(900, 900), 50, near);
        if (!near.Contains(4) || !near.Contains(5) || near.Count != 2) Fail("Self-check: Near() missed or added units");
        test.Near(new Vector2(900, 900), 30, near);
        if (near.Count != 1 || near[0] != 4) Fail("Self-check: Near() radius is wrong");
    }
}
