using Godot;
using System.Collections.Generic;

// One soldier marker: friendly = green dot, enemy = red square (GDD: 12 x 12 px; tile sheet uses 16 px, open question).
public partial class Soldier : Node2D
{
    public const float Radius = 6f;
    private const float MinGap = 14f; // idle soldiers are pushed apart until this far from each other

    public static readonly List<Soldier> All = new();

    public bool IsEnemy;
    public float Speed = 48f; // 3 m/s
    public Map Map = null!;

    private bool _selected;
    private Vector2[] _path = System.Array.Empty<Vector2>();
    private int _next;

    public bool Selected
    {
        get => _selected;
        set { _selected = value; QueueRedraw(); }
    }

    public bool IsMoving => _next < _path.Length;

    public override void _EnterTree() => All.Add(this);
    public override void _ExitTree() => All.Remove(this);

    public void FollowPath(Vector2[] path)
    {
        _path = path;
        _next = 0;
    }

    public override void _Process(double delta)
    {
        float step = Speed * (float)delta;
        while (step > 0 && IsMoving)
        {
            var to = _path[_next];
            float d = Position.DistanceTo(to);
            if (d <= step) { Position = to; _next++; step -= d; }
            else { Position += (to - Position) / d * step; step = 0; }
        }
        if (!IsMoving) SeparateFromOthers((float)delta);
    }

    // Soldiers may pass through each other while moving, but not stand on the same spot.
    // shortcut: checks every soldier, O(n^2); fine for 30, switch to a spatial grid before ~200.
    private void SeparateFromOthers(float delta)
    {
        var push = Vector2.Zero;
        foreach (var o in All)
        {
            if (o == this || o.IsMoving) continue;
            var away = Position - o.Position;
            float d = away.Length();
            if (d >= MinGap) continue;
            // Exactly stacked: pick a direction that differs per soldier.
            push += (d > 0.01f ? away / d : Vector2.FromAngle(GetInstanceId() % 360)) * (MinGap - d);
        }
        if (push == Vector2.Zero) return;
        var next = Position + push * Mathf.Min(1f, 5f * delta);
        if (Map.IsWalkable(next)) Position = next;
    }

    public override void _Draw()
    {
        if (IsEnemy) DrawRect(new Rect2(-Radius, -Radius, 2 * Radius, 2 * Radius), new Color(0.85f, 0.15f, 0.15f));
        else DrawCircle(Vector2.Zero, Radius, new Color(0.55f, 0.85f, 0.25f));
        if (_selected) DrawArc(Vector2.Zero, Radius + 3, 0, Mathf.Tau, 24, Colors.White, 1);
    }
}
