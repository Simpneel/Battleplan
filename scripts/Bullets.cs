using Godot;
using System.Collections.Generic;

// All visual bullets in one list, moved and drawn by this single node (cheaper than a node per bullet;
// see StressTest). Where a shot stops is decided once at firing time: obstacles never move.
public partial class Bullets : Node2D
{
    private const float Speed = 1600f; // 100 m/s: slow enough to read as tracers

    private struct Shot { public Vector2 Pos, Vel; public float Life; public Texture2D Tex; }

    private readonly List<Shot> _shots = new();
    private Map _map = null!;
    private readonly Texture2D[] _tex = new Texture2D[4]; // [friendly 1, friendly 2, enemy 1, enemy 2]

    public int Count => _shots.Count;

    public override void _Ready()
    {
        _map = GetNode<Map>("../Map");
        for (int i = 0; i < 4; i++)
            _tex[i] = GD.Load<Texture2D>($"res://assets/sprites/bullets/bullet_{(i < 2 ? "green" : "red")}_{i % 2 + 1}.png");
    }

    // size: 1 = small (rifle, medic), 2 = larger (machine gun). Returns true if cover stops the shot.
    public bool Fire(Vector2 from, Vector2 at, bool enemy, int size)
    {
        bool blocked = _map.Raycast(from, at, Blocks.Bullets, out var stop);
        float dist = from.DistanceTo(stop);
        if (dist < 1) return blocked;
        _shots.Add(new Shot { Pos = from, Vel = (stop - from) / dist * Speed, Life = dist / Speed, Tex = _tex[(enemy ? 2 : 0) + size - 1] });
        return blocked;
    }

    public override void _Process(double delta)
    {
        float dt = (float)delta;
        for (int i = _shots.Count - 1; i >= 0; i--)
        {
            var s = _shots[i];
            s.Pos += s.Vel * dt;
            s.Life -= dt;
            if (s.Life > 0) { _shots[i] = s; continue; }
            _shots[i] = _shots[^1]; // swap-remove: order doesn't matter
            _shots.RemoveAt(_shots.Count - 1);
        }
        QueueRedraw();
    }

    public override void _Draw()
    {
        foreach (var s in _shots)
        {
            DrawSetTransform(s.Pos, s.Vel.Angle() + Mathf.Pi / 2);
            DrawTexture(s.Tex, -s.Tex.GetSize() / 2);
        }
        DrawSetTransform(Vector2.Zero);
    }
}
