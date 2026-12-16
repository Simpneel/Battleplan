using Godot;
using System.Collections.Generic;

// =====================================================================================================
// SelfCheck — the game tests itself every time it starts from the editor.
//
// Each check sets up a small situation and compares the result with what the rules say should happen.
// If everything matches, the log says "Self-check passed". If not, the failure is shown in red in the log
// and in Godot's Debugger/Errors panel, saying which check failed.
//
// If you change a rule ON PURPOSE (for example cover values), the matching check below needs the new
// expected value too. Positions like (420, 900) refer to objects placed in scenes/Main.tscn.
// =====================================================================================================
public static class SelfCheck
{
    private static bool _anyFailed;

    // Runs every check. Returns true if all passed.
    public static bool Run(Map map)
    {
        _anyFailed = false;
        CheckFormation();
        CheckMapBlocking(map);
        CheckBullets(map);
        CheckCover(map);
        CheckDamageMaths();
        CheckCaptureRules();
        CheckEnemyMission();
        CheckRaycastAgainstSlowMethod(map);
        CheckPathfinding(map);
        CheckSpacingAndNearbySearch();
        return !_anyFailed;
    }

    private static void Fail(string message)
    {
        _anyFailed = true;
        GD.PushError(message);
        GameLog.Add("[color=red]" + message + "[/color]");
    }

    // A group move of 15 soldiers needs 15 different spots.
    private static void CheckFormation()
    {
        List<Vector2> slots = SelectionManager.FormationSlots(Vector2.Zero, Main.SoldiersPerSide);
        HashSet<Vector2> different = new HashSet<Vector2>(slots);
        if (slots.Count != Main.SoldiersPerSide || different.Count != Main.SoldiersPerSide)
        {
            Fail("Self-check: formation slots are wrong");
        }
    }

    private static void CheckMapBlocking(Map map)
    {
        Vector2 insideBuildingA = new Vector2(620, 640);
        if (map.IsWalkable(insideBuildingA)) Fail("Self-check: obstacle not marked solid");
        if (map.IsWalkable(new Vector2(1000, 160))) Fail("Self-check: pond water not marked solid");
        if (map.IsWalkable(new Vector2(200, 300))) Fail("Self-check: tree does not block movement");

        if (map.HasLineOfSight(new Vector2(400, 640), new Vector2(800, 640))) Fail("Self-check: building does not block vision");
        if (!map.HasLineOfSight(new Vector2(420, 1300), new Vector2(420, 1100))) Fail("Self-check: open ground blocks vision");
        if (!map.HasLineOfSight(new Vector2(420, 850), new Vector2(420, 950))) Fail("Self-check: boulder blocks vision");
    }

    // A boulder at (420, 900) stops bullets just before it; a tree and open ground don't.
    private static void CheckBullets(Map map)
    {
        Vector2 stopPoint;
        bool stopped = map.Raycast(new Vector2(420, 800), new Vector2(420, 1000), Blocks.Bullets, out stopPoint);
        if (!stopped || stopPoint.Y < 840 || stopPoint.Y > 900)
        {
            Fail("Self-check: boulder does not stop bullets where expected (stopped at " + stopPoint + ")");
        }

        Vector2 unused;
        if (map.Raycast(new Vector2(100, 300), new Vector2(300, 300), Blocks.Bullets, out unused)) Fail("Self-check: tree stops bullets");
        if (map.Raycast(new Vector2(420, 1300), new Vector2(420, 1100), Blocks.Bullets, out unused)) Fail("Self-check: open ground stops bullets");
        if (map.Raycast(new Vector2(1000, 500), new Vector2(1000, 500), Blocks.Bullets, out unused)) Fail("Self-check: zero-length ray hit something");
    }

    // Beside a boulder facing the shooter = full cover; beside a tree = light cover; boulder behind you, or
    // open ground = no cover (1). The expected values are whatever data/battle_rules.tres says.
    // (Assumes CoverReachMeters is at least 1.5 m: the test soldiers stand that far from the cover.)
    private static void CheckCover(Map map)
    {
        BattleRules rules = BattleRules.Current;
        bool ok = true;
        ok &= Mathf.IsEqualApprox(map.CoverModifier(new Vector2(420, 944), new Vector2(420, 500)), rules.FullCover);
        ok &= Mathf.IsEqualApprox(map.CoverModifier(new Vector2(200, 352), new Vector2(200, 100)), rules.LightCover);
        ok &= Mathf.IsEqualApprox(map.CoverModifier(new Vector2(420, 944), new Vector2(420, 1400)), 1f);
        ok &= Mathf.IsEqualApprox(map.CoverModifier(new Vector2(420, 1300), new Vector2(420, 1100)), 1f);
        if (!ok) Fail("Self-check: cover modifiers are wrong");
    }

    // A shot hits with chance accuracy x cover x Hold (a hit always does BulletDamage, whatever the distance).
    private static void CheckDamageMaths()
    {
        UnitStats rifleman = UnitStats.For(UnitClass.Rifleman);
        bool ok = true;
        ok &= Mathf.IsEqualApprox(Combat.HitChance(rifleman, 1, 1), rifleman.Accuracy);
        ok &= Mathf.IsEqualApprox(Combat.HitChance(rifleman, 0.5f, 0.8f), rifleman.Accuracy * 0.4f);
        ok &= rifleman.MaxHealth > 0 && rifleman.BulletDamage > 0;
        if (!ok) Fail("Self-check: hit chance or health stats are wrong");
    }

    // The enemy mission script and AI rules load, and the mission brings 15 soldiers (10 riflemen,
    // 3 machine gunners, 2 medics) like the player's army. Also checks the squad strength-loss maths.
    private static void CheckEnemyMission()
    {
        MissionScript mission = GD.Load<MissionScript>("res://data/missions/skirmish.tres");
        bool ok = mission != null && mission.Squads.Count > 0 && AiRules.Current != null;
        if (ok)
        {
            int riflemen = 0, machineGunners = 0, medics = 0;
            foreach (SquadSpec spec in mission.Squads)
            {
                riflemen += spec.Riflemen;
                machineGunners += spec.MachineGunners;
                medics += spec.Medics;
            }
            ok = riflemen == 10 && machineGunners == 3 && medics == 2;
        }

        Squad squad = new Squad();
        squad.Strength = 0.8f;
        squad.RecordStrength();
        squad.Strength = 0.5f;
        ok &= Mathf.IsEqualApprox(squad.LossLast10Seconds(), 0.5f); // from the full 1.0 it started at
        if (!ok) Fail("Self-check: enemy mission or AI rules are wrong");
    }

    // Plays the capture rules through a made-up sequence of who is in the zone. It uses the standard rule
    // values written in BattleRules.cs (30 s capture, 60 s hold, 1%/s decay), not the editable .tres file,
    // so tuning the file never breaks this check.
    private static void CheckCaptureRules()
    {
        BattleRules standardRules = new BattleRules();
        Objective zone = new Objective();
        zone.UseRules(standardRules);
        bool ok = true;

        RunZone(zone, 2, 0, 15);  // 2 friendlies alone for 15 s -> half captured
        ok &= zone.Dominant == Side.Friendly && Mathf.IsEqualApprox(zone.Progress, 0.5f, 0.01f);
        RunZone(zone, 2, 2, 10);  // equal numbers: paused
        ok &= Mathf.IsEqualApprox(zone.Progress, 0.5f, 0.01f);
        RunZone(zone, 2, 3, 20);  // outnumbered: drains to 0 in 15 s, then the enemy takes over (paused by 2 friendlies)
        ok &= zone.Dominant == Side.Enemy && zone.Progress == 0;
        RunZone(zone, 0, 3, 30);  // enemy alone captures
        ok &= zone.HeldBy == Side.Enemy && zone.Progress == 1 && zone.Winner == Side.None;
        RunZone(zone, 1, 3, 30);  // a friendly inside (outnumbered) pauses the hold timer
        ok &= zone.Winner == Side.None && zone.HoldLeft > standardRules.HoldSeconds - 0.1f;
        RunZone(zone, 0, 0, 61);  // empty held zone: no decay, the timer finishes
        ok &= zone.Winner == Side.Enemy && zone.Progress == 1;

        Objective decay = new Objective();
        decay.UseRules(standardRules);
        RunZone(decay, 1, 0, 5);   // 5 s alone -> about 16.7%
        RunZone(decay, 0, 0, 10);  // 10 s empty -> loses 10%
        ok &= Mathf.IsEqualApprox(decay.Progress, 5f / 30 - 0.1f, 0.01f);

        zone.Free();
        decay.Free();
        if (!ok) Fail("Self-check: capture zone rules are wrong");
    }

    // Runs the zone rules for 'seconds' of game time with the given numbers of soldiers inside.
    private static void RunZone(Objective zone, int friendlyInside, int enemyInside, float seconds)
    {
        for (int tick = 0; tick < seconds * 30; tick++)
        {
            zone.Step(friendlyInside, enemyInside, 1f / 30);
        }
    }

    // The fast raycast must give the same answer as a slow, obviously-correct method: stepping along the line
    // a quarter of a pixel at a time. We try 300 random lines. A line that only grazes the very corner of a
    // blocked cell may legitimately differ, so a line shifted 1 px to either side agreeing is accepted too.
    private static void CheckRaycastAgainstSlowMethod(Map map)
    {
        RandomNumberGenerator random = new RandomNumberGenerator();
        random.Seed = 7; // same "random" lines every time
        for (int i = 0; i < 300; i++)
        {
            Vector2 from = new Vector2(random.RandfRange(0, 1600), random.RandfRange(0, 1600));
            Vector2 to = new Vector2(random.RandfRange(0, 1600), random.RandfRange(0, 1600));
            Vector2 hitPoint;
            bool hit = map.Raycast(from, to, Blocks.Bullets, out hitPoint);

            Vector2 sideways = (to - from).Orthogonal().Normalized();
            bool agrees = SlowMethodAgrees(map, from, to, hit, hitPoint)
                          || SlowMethodAgrees(map, from + sideways, to + sideways, hit, hitPoint)
                          || SlowMethodAgrees(map, from - sideways, to - sideways, hit, hitPoint)
                          || (hit && hitPoint.DistanceTo(to) < 1);
            if (!agrees)
            {
                Fail("Self-check: raycast " + from + "->" + to + " (hit=" + hit + " at " + hitPoint + ") disagrees with stepping");
                break;
            }
        }
    }

    private static bool SlowMethodAgrees(Map map, Vector2 from, Vector2 to, bool fastHit, Vector2 fastHitPoint)
    {
        int steps = Mathf.CeilToInt(from.DistanceTo(to) * 4);
        for (int step = 0; step <= steps; step++)
        {
            Vector2 point = from.Lerp(to, (float)step / steps);
            if (map.CellBlocks(point, Blocks.Bullets))
            {
                return fastHit && fastHitPoint.DistanceTo(point) <= 1.5f; // both hit, at about the same place
            }
        }
        return !fastHit; // the slow method found nothing: the fast one must not have either
    }

    // A path into a building must still exist (it ends beside it) and never cross a blocked cell.
    private static void CheckPathfinding(Map map)
    {
        Vector2[] path = map.FindPath(new Vector2(200, 1400), new Vector2(620, 640));
        bool ok = path.Length > 0;
        foreach (Vector2 point in path)
        {
            if (!map.IsWalkable(point)) ok = false;
        }
        if (!ok) Fail("Self-check: path into an obstacle is empty or crosses a solid cell");
    }

    // Spacing: two standing soldiers on the same spot get pushed in opposite directions; walking, distant or
    // lone soldiers get no push. Also checks UnitIndex.Near across the edge of one of its 64 px squares.
    private static void CheckSpacingAndNearbySearch()
    {
        UnitIndex test = new UnitIndex(new Vector2(1600, 1600));
        test.Pos = new Vector2[] { new Vector2(100, 100), new Vector2(100, 100), new Vector2(500, 500),
                                   new Vector2(505, 500), new Vector2(900, 900), new Vector2(940, 900) };
        test.Moving = new bool[] { false, false, true, false, false, false };
        test.Count = 6;
        test.Build();

        Vector2[] pushes = new Vector2[test.Count];
        Soldier.ComputePushes(test, pushes);
        bool ok = pushes[0] != Vector2.Zero && pushes[1] != Vector2.Zero && pushes[0].Dot(pushes[1]) < 0;
        ok &= pushes[2] == Vector2.Zero && pushes[3] == Vector2.Zero && pushes[4] == Vector2.Zero;
        if (!ok) Fail("Self-check: spacing pushes are wrong");

        // Soldiers 4 and 5 are 40 px apart, in different 64 px squares.
        List<int> nearby = new List<int>();
        test.Near(new Vector2(900, 900), 50, nearby);
        if (!nearby.Contains(4) || !nearby.Contains(5) || nearby.Count != 2) Fail("Self-check: Near() missed or added units");
        test.Near(new Vector2(900, 900), 30, nearby);
        if (nearby.Count != 1 || nearby[0] != 4) Fail("Self-check: Near() radius is wrong");
    }
}
