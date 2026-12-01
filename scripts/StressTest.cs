using Godot;
using System.Linq;

// Debug load test: SoldiersPerSide per side running the real game (combat, AI, fog).
//   --stress=none     only the real battle
//   --stress=batched  plus extra visual fire: each soldier also shoots at a random enemy every 0.2-0.6 s
// Run: Godot --path . -- --stress=batched. Prints frame stats after Warmup + Duration seconds, then quits.
public partial class StressTest : Node2D
{
    public const int SoldiersPerSide = 300;
    private const double Warmup = 20, Duration = 10; // warmup lets both armies reach the zone and engage

    public string Mode = "batched";

    private readonly RandomNumberGenerator _rng = new();
    private Soldier[] _shooters = null!, _targets = null!;
    private double[] _cooldown = null!;

    private double _t, _sumMs, _maxMs, _sumProcessMs, _sumTickMs, _fireMs;
    private int _ticks, _frames, _peakAlive;
    private long _fired, _blocked;
    private Bullets _bullets = null!;
    private Fog _fog = null!;
    private double _fogSumMs, _fogMaxMs, _lastFogMs, _fogFirstMs = -1, _maxTickMs;
    private int _fogRedraws;

    public override void _Ready()
    {
        _bullets = GetNode<Bullets>("../Bullets");
        _fog = GetNode<Fog>("../Fog");
        DisplayServer.WindowSetVsyncMode(DisplayServer.VSyncMode.Disabled); // measure real frame cost
        var friendly = Soldier.All.Where(s => !s.IsEnemy).ToArray();
        var enemy = Soldier.All.Where(s => s.IsEnemy).ToArray();
        _shooters = Soldier.All.ToArray();
        _targets = _shooters.Select(s => s.IsEnemy ? friendly[_rng.RandiRange(0, friendly.Length - 1)]
                                                   : enemy[_rng.RandiRange(0, enemy.Length - 1)]).ToArray();
        _cooldown = _shooters.Select(_ => (double)_rng.RandfRange(0f, 0.6f)).ToArray();
        foreach (var s in friendly) s.SetBehavior(Behavior.Capture); // the enemy AI captures too, so the armies meet
    }

    public override void _PhysicsProcess(double delta)
    {
        if (_t < Warmup) return;
        _sumTickMs += GetParent<Main>().LastTickMs; // previous tick's cost; Main runs before this node
        _maxTickMs = Mathf.Max(_maxTickMs, GetParent<Main>().LastTickMs);
        _ticks++;
    }

    public override void _Process(double delta)
    {
        if (Mode == "batched")
            for (int i = 0; i < _shooters.Length; i++)
            {
                _cooldown[i] -= delta;
                if (_cooldown[i] > 0 || _shooters[i].Dead || _targets[i].Dead) continue;
                _cooldown[i] = _rng.RandfRange(0.2f, 0.6f);
                long start = System.Diagnostics.Stopwatch.GetTimestamp();
                if (_bullets.Fire(_shooters[i].SimPos, _targets[i].SimPos, _shooters[i].IsEnemy, 1)) _blocked++;
                _fireMs += System.Diagnostics.Stopwatch.GetElapsedTime(start).TotalMilliseconds;
                _fired++;
            }

        _t += delta;
        if (_fog.LastRedrawMs != _lastFogMs) // a new fog redraw happened; tracked for the whole run, warmup included
        {
            _lastFogMs = _fog.LastRedrawMs;
            if (_fogFirstMs < 0) _fogFirstMs = _lastFogMs; // first redraw casts every soldier's view at once
            else { _fogSumMs += _lastFogMs; _fogRedraws++; _fogMaxMs = Mathf.Max(_fogMaxMs, _lastFogMs); }
        }
        if (_t < Warmup) return;
        double ms = delta * 1000;
        _frames++; _sumMs += ms; _maxMs = Mathf.Max(_maxMs, ms);
        _sumProcessMs += Performance.GetMonitor(Performance.Monitor.TimeProcess) * 1000;
        _peakAlive = Mathf.Max(_peakAlive, _bullets.Count);
        if (_t < Warmup + Duration) return;

        double avg = _sumMs / _frames;
        GD.Print($"STRESS mode={Mode} soldiers={_shooters.Length} alive={Soldier.All.Count} avgFrame={avg:F2}ms ({1000 / avg:F0} fps) " +
                 $"worstFrame={_maxMs:F1}ms avgProcess={_sumProcessMs / _frames:F2}ms bulletsFired={_fired} blockedByCover={_blocked} " +
                 $"firePerShot={(_fired > 0 ? _fireMs * 1000 / _fired : 0):F2}us peakBulletsAlive={_peakAlive} simTick={_sumTickMs / _ticks:F3}ms (max {_maxTickMs:F1}) " +
                 $"fogRedraw avg={(_fogRedraws > 0 ? _fogSumMs / _fogRedraws : 0):F2}ms max={_fogMaxMs:F2}ms first={_fogFirstMs:F1}ms " +
                 $"nodes={Performance.GetMonitor(Performance.Monitor.ObjectNodeCount)}");
        GetTree().Quit();
    }
}
