using Godot;
using System.Linq;

// Debug load test: SoldiersPerSide per side running the real game (combat, AI, fog), plus extra synthetic fire:
// each soldier also shoots at a random enemy every 0.2-0.6 s (visual only).
//   --stress=nodes    synthetic shots as one Bullet node each (created and freed)
//   --stress=batched  synthetic shots through the game's batched Bullets system
//   --stress=none     no synthetic shots, only the real battle
// Run: Godot --path . -- --stress=nodes. Prints frame stats after Warmup + Duration seconds, then quits.
public partial class StressTest : Node2D
{
    public const int SoldiersPerSide = 300;
    private const float BulletSpeed = 1600f; // matches Bullets.cs
    private const double Warmup = 20, Duration = 10; // warmup lets both armies reach the zone and engage

    public string Mode = "nodes";

    private readonly RandomNumberGenerator _rng = new();
    private readonly Texture2D _green = GD.Load<Texture2D>("res://assets/sprites/bullets/bullet_green_1.png");
    private readonly Texture2D _red = GD.Load<Texture2D>("res://assets/sprites/bullets/bullet_red_1.png");
    private Soldier[] _shooters = null!, _targets = null!;
    private double[] _cooldown = null!;

    private double _t, _sumMs, _maxMs, _sumProcessMs, _sumTickMs;
    private int _ticks;
    private int _frames, _peakAlive;
    private long _fired, _blocked;
    private double _raycastMs;
    private Map _map = null!;
    private Bullets _bullets = null!;

    public override void _Ready()
    {
        _map = GetNode<Map>("../Map");
        _bullets = GetNode<Bullets>("../Bullets");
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
        _ticks++;
    }

    public override void _Process(double delta)
    {
        if (Mode != "none")
            for (int i = 0; i < _shooters.Length; i++)
            {
                _cooldown[i] -= delta;
                if (_cooldown[i] > 0 || _shooters[i].Dead || _targets[i].Dead) continue;
                _cooldown[i] = _rng.RandfRange(0.2f, 0.6f);
                Fire(_shooters[i], _targets[i]);
            }

        int alive = Mode == "nodes" ? GetChildCount() : _bullets.Count;

        _t += delta;
        if (_t < Warmup) return;
        double ms = delta * 1000;
        _frames++; _sumMs += ms; _maxMs = Mathf.Max(_maxMs, ms);
        _sumProcessMs += Performance.GetMonitor(Performance.Monitor.TimeProcess) * 1000;
        _peakAlive = Mathf.Max(_peakAlive, alive);
        if (_t < Warmup + Duration) return;

        double avg = _sumMs / _frames;
        GD.Print($"STRESS mode={Mode} soldiers={_shooters.Length} alive={Soldier.All.Count} avgFrame={avg:F2}ms ({1000 / avg:F0} fps) " +
                 $"worstFrame={_maxMs:F1}ms avgProcess={_sumProcessMs / _frames:F2}ms bulletsFired={_fired} blockedByCover={_blocked} raycastPerShot={_raycastMs * 1000 / _fired:F2}us " +
                 $"peakBulletsAlive={_peakAlive} simTick={_sumTickMs / _ticks:F3}ms nodes={Performance.GetMonitor(Performance.Monitor.ObjectNodeCount)}");
        GetTree().Quit();
    }

    private void Fire(Soldier from, Soldier to)
    {
        _fired++;
        long start = System.Diagnostics.Stopwatch.GetTimestamp();
        if (Mode == "batched")
        {
            if (_bullets.Fire(from.SimPos, to.SimPos, from.IsEnemy, 1)) _blocked++;
            _raycastMs += System.Diagnostics.Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            return;
        }
        // Obstacles don't move, so one raycast at firing time tells exactly where the shot stops.
        if (_map.Raycast(from.SimPos, to.SimPos, Blocks.Bullets, out var stop)) _blocked++;
        _raycastMs += System.Diagnostics.Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        var vel = (to.SimPos - from.SimPos).Normalized() * BulletSpeed;
        AddChild(new Bullet { Texture = from.IsEnemy ? _red : _green, Position = from.SimPos,
                              Rotation = vel.Angle() + Mathf.Pi / 2, Velocity = vel, Life = from.SimPos.DistanceTo(stop) / BulletSpeed });
    }
}
