using Godot;
using System.Linq;

public partial class Main : Node2D
{
    private const int SoldiersPerSide = 15;

    // Shared HP pool per side, in percent. Combat will drain these.
    public float FriendlyPool = 100f;
    public float EnemyPool = 100f;

    private Map _map = null!;

    // Snapshot of all soldiers, rebuilt every simulation tick; combat, vision and capture will query it too.
    public UnitIndex Units = null!;

    public override void _Ready()
    {
        var map = _map = GetNode<Map>("Map");
        Units = new UnitIndex((Vector2)map.SizeCells * Map.CellPx);
        var soldiers = GetNode("Soldiers");
        // Debug load test: run with "-- --stress=nodes|batched|none" (see StressTest.cs).
        var stress = OS.GetCmdlineUserArgs().FirstOrDefault(a => a.StartsWith("--stress="))?["--stress=".Length..];
        int perSide = stress == null ? SoldiersPerSide : StressTest.SoldiersPerSide;
        // Spawn areas in opposite corners (pulled inward for the bigger stress-test blocks).
        // Classes (10 rifle, 3 MG, 2 medic) arrive with combat.
        var (ownSpawn, enemySpawn) = stress == null
            ? (new Vector2(200, 1400), new Vector2(1400, 200))
            : (new Vector2(300, 1300), new Vector2(1300, 300));
        foreach (var slot in SelectionManager.FormationSlots(ownSpawn, perSide))
            soldiers.AddChild(new Soldier { Position = slot });
        foreach (var slot in SelectionManager.FormationSlots(enemySpawn, perSide))
            soldiers.AddChild(new Soldier { Position = slot, IsEnemy = true });

        if (stress != null) AddChild(new StressTest { Mode = stress });
        if (OS.IsDebugBuild()) SelfCheck(map);
    }

    // Simulation tick (physics_ticks_per_second in project.godot). Runs before the soldiers' own ticks.
    public override void _PhysicsProcess(double delta)
    {
        long start = System.Diagnostics.Stopwatch.GetTimestamp();
        foreach (var s in Soldier.All) s.BeginTick();
        Units.Snapshot(Soldier.All);
        Soldier.SeparateAll(Units, _map, (float)delta);
        LastTickMs = System.Diagnostics.Stopwatch.GetElapsedTime(start).TotalMilliseconds;
    }

    // Time the shared tick work above took, for the stress test's budget report.
    public double LastTickMs;

    private static void SelfCheck(Map map)
    {
        var slots = SelectionManager.FormationSlots(Vector2.Zero, SoldiersPerSide);
        if (slots.Count != SoldiersPerSide || slots.Distinct().Count() != SoldiersPerSide)
            GD.PushError("Self-check: formation slots are wrong");

        var buildingCentre = new Vector2(620, 640); // inside the first obstacle in Main.tscn
        if (map.IsWalkable(buildingCentre)) GD.PushError("Self-check: obstacle not marked solid");
        if (map.IsWalkable(new Vector2(1000, 160))) GD.PushError("Self-check: pond water not marked solid");
        if (map.IsWalkable(new Vector2(200, 300))) GD.PushError("Self-check: tree does not block movement");
        if (map.HasLineOfSight(new Vector2(400, 640), new Vector2(800, 640))) GD.PushError("Self-check: building does not block vision");
        if (!map.HasLineOfSight(new Vector2(420, 1300), new Vector2(420, 1100))) GD.PushError("Self-check: open ground blocks vision");
        if (!map.HasLineOfSight(new Vector2(420, 850), new Vector2(420, 950))) GD.PushError("Self-check: boulder blocks vision");
        var path = map.FindPath(new Vector2(200, 1400), buildingCentre);
        if (path.Length == 0 || !path.All(map.IsWalkable))
            GD.PushError("Self-check: path into an obstacle is empty or crosses a solid cell");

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
            GD.PushError("Self-check: spacing pushes are wrong");
        // Radius query across a cell border (cells are 64 px): 900 -> 940 is 40 px apart.
        var near = new System.Collections.Generic.List<int>();
        test.Near(new Vector2(900, 900), 50, near);
        if (!near.Contains(4) || !near.Contains(5) || near.Count != 2) GD.PushError("Self-check: Near() missed or added units");
        test.Near(new Vector2(900, 900), 30, near);
        if (near.Count != 1 || near[0] != 4) GD.PushError("Self-check: Near() radius is wrong");
    }
}
