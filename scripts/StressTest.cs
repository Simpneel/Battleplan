using Godot;
using System.Collections.Generic;
using System.Linq;

// Debug load test: SoldiersPerSide per side, each firing at a random enemy every 0.2–0.6 s. No hit detection.
//   --stress=nodes    one Bullet node per shot (created and freed)
//   --stress=batched  bullets as plain structs in one list, drawn by this node
//   --stress=none     soldiers only, no firing
// Run: Godot --path . -- --stress=nodes. Prints frame stats after Warmup + Duration seconds, then quits.
public partial class StressTest : Node2D
{
    public const int SoldiersPerSide = 300;
    private const float BulletSpeed = 1600f; // 100 m/s, slow enough to see as tracers
    private const double Warmup = 2, Duration = 10;

    public string Mode = "nodes";

    private struct Shot { public Vector2 Pos, Vel; public float Life; public bool Enemy; }

    private readonly RandomNumberGenerator _rng = new();
    private readonly Texture2D _green = GD.Load<Texture2D>("res://assets/sprites/bullets/bullet_green_1.png");
    private readonly Texture2D _red = GD.Load<Texture2D>("res://assets/sprites/bullets/bullet_red_1.png");
    private readonly List<Shot> _shots = new();
    private Soldier[] _shooters = null!, _targets = null!;
    private double[] _cooldown = null!;

    private double _t, _sumMs, _maxMs, _sumProcessMs, _sumTickMs;
    private int _ticks;
    private int _frames, _peakAlive;
    private long _fired;

    public override void _Ready()
    {
        DisplayServer.WindowSetVsyncMode(DisplayServer.VSyncMode.Disabled); // measure real frame cost
        var friendly = Soldier.All.Where(s => !s.IsEnemy).ToArray();
        var enemy = Soldier.All.Where(s => s.IsEnemy).ToArray();
        _shooters = Soldier.All.ToArray();
        _targets = _shooters.Select(s => s.IsEnemy ? friendly[_rng.RandiRange(0, friendly.Length - 1)]
                                                   : enemy[_rng.RandiRange(0, enemy.Length - 1)]).ToArray();
        _cooldown = _shooters.Select(_ => (double)_rng.RandfRange(0f, 0.6f)).ToArray();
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
                if (_cooldown[i] > 0) continue;
                _cooldown[i] = _rng.RandfRange(0.2f, 0.6f);
                Fire(_shooters[i], _targets[i]);
            }

        int alive = Mode == "nodes" ? GetChildCount() : _shots.Count;
        if (Mode == "batched") { MoveShots((float)delta); QueueRedraw(); }

        _t += delta;
        if (_t < Warmup) return;
        double ms = delta * 1000;
        _frames++; _sumMs += ms; _maxMs = Mathf.Max(_maxMs, ms);
        _sumProcessMs += Performance.GetMonitor(Performance.Monitor.TimeProcess) * 1000;
        _peakAlive = Mathf.Max(_peakAlive, alive);
        if (_t < Warmup + Duration) return;

        double avg = _sumMs / _frames;
        GD.Print($"STRESS mode={Mode} soldiers={_shooters.Length} avgFrame={avg:F2}ms ({1000 / avg:F0} fps) " +
                 $"worstFrame={_maxMs:F1}ms avgProcess={_sumProcessMs / _frames:F2}ms bulletsFired={_fired} " +
                 $"peakBulletsAlive={_peakAlive} simTick={_sumTickMs / _ticks:F3}ms nodes={Performance.GetMonitor(Performance.Monitor.ObjectNodeCount)}");
        GetTree().Quit();
    }

    private void Fire(Soldier from, Soldier to)
    {
        var offset = to.SimPos - from.SimPos;
        var vel = offset.Normalized() * BulletSpeed;
        float life = offset.Length() / BulletSpeed;
        _fired++;
        if (Mode == "nodes")
            AddChild(new Bullet { Texture = from.IsEnemy ? _red : _green, Position = from.SimPos,
                                  Rotation = vel.Angle() + Mathf.Pi / 2, Velocity = vel, Life = life });
        else
            _shots.Add(new Shot { Pos = from.SimPos, Vel = vel, Life = life, Enemy = from.IsEnemy });
    }

    private void MoveShots(float delta)
    {
        for (int i = _shots.Count - 1; i >= 0; i--)
        {
            var s = _shots[i];
            s.Pos += s.Vel * delta;
            s.Life -= delta;
            if (s.Life > 0) { _shots[i] = s; continue; }
            _shots[i] = _shots[^1]; // swap-remove: order doesn't matter
            _shots.RemoveAt(_shots.Count - 1);
        }
    }

    public override void _Draw()
    {
        foreach (var s in _shots)
        {
            var tex = s.Enemy ? _red : _green;
            DrawSetTransform(s.Pos, s.Vel.Angle() + Mathf.Pi / 2);
            DrawTexture(tex, -tex.GetSize() / 2);
        }
        DrawSetTransform(Vector2.Zero);
    }
}
