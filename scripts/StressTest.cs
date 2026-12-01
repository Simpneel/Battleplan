using Godot;
using System.Collections.Generic;

// =====================================================================================================
// StressTest — a speed test for programmers, not part of the normal game.
//
// It runs a real battle with 300 soldiers per side (combat, AI, fog — everything) and prints how long
// frames, game ticks and fog redraws took, then quits. Start it from a terminal:
//     Godot_v4.7.2-stable_mono_win64_console.exe --path . -- --stress=none
//     Godot_v4.7.2-stable_mono_win64_console.exe --path . -- --stress=batched
// "none" is just the battle; "batched" also makes every soldier fire an extra visual bullet at a random
// enemy every 0.2-0.6 s, to test lots of bullets. Main.cs creates this node when it sees "--stress=".
//
// It measures for 10 seconds after a 20 second warm-up (so both armies have met and are fighting).
// =====================================================================================================
public partial class StressTest : Node2D
{
    public const int SoldiersPerSide = 300;
    private const double WarmupSeconds = 20;
    private const double MeasureSeconds = 10;

    public string Mode = "batched";

    private readonly RandomNumberGenerator _random = new RandomNumberGenerator();
    private Main _main;
    private Bullets _bullets;
    private Fog _fog;

    // For the extra bullets: each soldier fires at one random enemy.
    private Soldier[] _shooters;
    private Soldier[] _targets;
    private double[] _secondsUntilShot;

    // Measurements
    private double _elapsed;
    private int _frames, _ticks, _fogRedraws, _peakBullets;
    private double _frameMsTotal, _worstFrameMs, _processMsTotal, _tickMsTotal, _worstTickMs, _fireMsTotal;
    private double _fogMsTotal, _worstFogMs, _lastFogMs, _firstFogMs = -1;
    private long _shotsFired, _shotsBlocked;

    public override void _Ready()
    {
        _main = GetParent<Main>();
        _bullets = GetNode<Bullets>("../Bullets");
        _fog = GetNode<Fog>("../Fog");
        DisplayServer.WindowSetVsyncMode(DisplayServer.VSyncMode.Disabled); // measure the real frame cost

        List<Soldier> friendlies = new List<Soldier>();
        List<Soldier> enemies = new List<Soldier>();
        foreach (Soldier soldier in Soldier.All)
        {
            if (soldier.IsEnemy) enemies.Add(soldier);
            else friendlies.Add(soldier);
        }

        _shooters = Soldier.All.ToArray();
        _targets = new Soldier[_shooters.Length];
        for (int i = 0; i < _shooters.Length; i++)
        {
            if (_shooters[i].IsEnemy) _targets[i] = friendlies[_random.RandiRange(0, friendlies.Count - 1)];
            else _targets[i] = enemies[_random.RandiRange(0, enemies.Count - 1)];
        }
        _secondsUntilShot = new double[_shooters.Length];
        for (int i = 0; i < _shooters.Length; i++)
        {
            _secondsUntilShot[i] = _random.RandfRange(0f, 0.6f);
        }

        // The enemy AI goes for the zone, so send our side there too: the armies meet in the middle.
        foreach (Soldier soldier in friendlies) soldier.SetBehavior(Behavior.Capture);
    }

    // Every tick: record how long Main's tick took (Main runs before this node, so it's the tick that just ran).
    public override void _PhysicsProcess(double delta)
    {
        if (_elapsed < WarmupSeconds) return;
        _tickMsTotal += _main.LastTickMs;
        _worstTickMs = Mathf.Max(_worstTickMs, _main.LastTickMs);
        _ticks++;
    }

    // Every frame: fire the extra bullets and record frame and fog times.
    public override void _Process(double delta)
    {
        if (Mode == "batched") FireExtraBullets(delta);

        _elapsed += delta;
        RecordFogRedraw();
        if (_elapsed < WarmupSeconds) return;

        double frameMs = delta * 1000;
        _frames++;
        _frameMsTotal += frameMs;
        _worstFrameMs = Mathf.Max(_worstFrameMs, frameMs);
        _processMsTotal += Performance.GetMonitor(Performance.Monitor.TimeProcess) * 1000;
        _peakBullets = Mathf.Max(_peakBullets, _bullets.Count);

        if (_elapsed >= WarmupSeconds + MeasureSeconds)
        {
            PrintResults();
            GetTree().Quit();
        }
    }

    private void FireExtraBullets(double delta)
    {
        for (int i = 0; i < _shooters.Length; i++)
        {
            _secondsUntilShot[i] -= delta;
            if (_secondsUntilShot[i] > 0 || _shooters[i].Dead || _targets[i].Dead) continue;
            _secondsUntilShot[i] = _random.RandfRange(0.2f, 0.6f);

            long startTime = System.Diagnostics.Stopwatch.GetTimestamp();
            if (_bullets.Fire(_shooters[i].SimPos, _targets[i].SimPos, _shooters[i].IsEnemy, 1)) _shotsBlocked++;
            _fireMsTotal += System.Diagnostics.Stopwatch.GetElapsedTime(startTime).TotalMilliseconds;
            _shotsFired++;
        }
    }

    // The fog redraws 5 times a second; whenever its timing changes, a new redraw happened. Tracked for the whole
    // run. The very first redraw is kept separately: it works out every soldier's view at once.
    private void RecordFogRedraw()
    {
        if (_fog.LastRedrawMs == _lastFogMs) return;
        _lastFogMs = _fog.LastRedrawMs;
        if (_firstFogMs < 0)
        {
            _firstFogMs = _lastFogMs;
            return;
        }
        _fogMsTotal += _lastFogMs;
        _fogRedraws++;
        _worstFogMs = Mathf.Max(_worstFogMs, _lastFogMs);
    }

    private void PrintResults()
    {
        double averageFrameMs = _frameMsTotal / _frames;
        double firePerShotMicroseconds = 0;
        if (_shotsFired > 0) firePerShotMicroseconds = _fireMsTotal * 1000 / _shotsFired;
        double averageFogMs = 0;
        if (_fogRedraws > 0) averageFogMs = _fogMsTotal / _fogRedraws;

        GD.Print("STRESS mode=" + Mode
                 + " soldiers=" + _shooters.Length
                 + " alive=" + Soldier.All.Count
                 + " avgFrame=" + averageFrameMs.ToString("F2") + "ms (" + (1000 / averageFrameMs).ToString("F0") + " fps)"
                 + " worstFrame=" + _worstFrameMs.ToString("F1") + "ms"
                 + " avgProcess=" + (_processMsTotal / _frames).ToString("F2") + "ms"
                 + " bulletsFired=" + _shotsFired
                 + " blockedByCover=" + _shotsBlocked
                 + " firePerShot=" + firePerShotMicroseconds.ToString("F2") + "us"
                 + " peakBulletsAlive=" + _peakBullets
                 + " simTick=" + (_tickMsTotal / _ticks).ToString("F3") + "ms (max " + _worstTickMs.ToString("F1") + ")"
                 + " fogRedraw avg=" + averageFogMs.ToString("F2") + "ms max=" + _worstFogMs.ToString("F2") + "ms first=" + _firstFogMs.ToString("F1") + "ms"
                 + " nodes=" + Performance.GetMonitor(Performance.Monitor.ObjectNodeCount));
    }
}
