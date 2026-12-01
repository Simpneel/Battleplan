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

    // Simulation position, updated on the 30 Hz tick. Position (what is drawn) slides from the previous
    // tick's value to this one every rendered frame, so movement looks smooth at any frame rate.
    public Vector2 SimPos;
    private Vector2 _prevSimPos;

    public override void _Ready() => SimPos = _prevSimPos = Position;

    public void FollowPath(Vector2[] path)
    {
        _path = path;
        _next = 0;
    }

    // Called by Main at the start of every tick, before anything moves this soldier.
    public void BeginTick() => _prevSimPos = SimPos;

    public override void _PhysicsProcess(double delta)
    {
        float step = Speed * (float)delta;
        while (step > 0 && IsMoving)
        {
            var to = _path[_next];
            float d = SimPos.DistanceTo(to);
            if (d <= step) { SimPos = to; _next++; step -= d; }
            else { SimPos += (to - SimPos) / d * step; step = 0; }
        }
    }

    public override void _Process(double delta)
    {
        // Writing Position is an engine call; skip it for soldiers that haven't moved since the last tick.
        if (_prevSimPos == SimPos)
        {
            if (!_drawnAtRest) Position = SimPos;
            _drawnAtRest = true;
            return;
        }
        _drawnAtRest = false;
        Position = _prevSimPos.Lerp(SimPos, (float)Engine.GetPhysicsInterpolationFraction());
    }

    private bool _drawnAtRest;

    private static Vector2[] _push = [];
    private static readonly List<int> _near = new();

    // Soldiers may pass through each other while moving, but stopped soldiers are pushed apart. Call once per tick.
    public static void SeparateAll(UnitIndex units, Map map, float delta)
    {
        if (_push.Length < units.Count) _push = new Vector2[units.Count * 2];
        ComputePushes(units, _push);
        float k = Mathf.Min(1f, 5f * delta);
        for (int i = 0; i < units.Count; i++)
        {
            if (_push[i] == Vector2.Zero) continue;
            var next = units.Pos[i] + _push[i] * k;
            if (map.IsWalkable(next)) units.Units[i].SimPos = next;
        }
    }

    // Fills push[i] for every stopped soldier closer than MinGap to another stopped soldier.
    public static void ComputePushes(UnitIndex units, Vector2[] push)
    {
        for (int i = 0; i < units.Count; i++)
        {
            push[i] = Vector2.Zero;
            if (units.Moving[i]) continue;
            units.Near(units.Pos[i], MinGap, _near);
            foreach (int j in _near)
            {
                if (j == i || units.Moving[j]) continue;
                var away = units.Pos[i] - units.Pos[j];
                float d = away.Length();
                // Exactly stacked: push the pair in opposite directions along an angle picked from their indices.
                var dir = d > 0.01f ? away / d : Vector2.FromAngle(Mathf.Min(i, j)) * (i < j ? 1 : -1);
                push[i] += dir * (MinGap - d);
            }
        }
    }

    public override void _Draw()
    {
        if (IsEnemy) DrawRect(new Rect2(-Radius, -Radius, 2 * Radius, 2 * Radius), new Color(0.85f, 0.15f, 0.15f));
        else DrawCircle(Vector2.Zero, Radius, new Color(0.55f, 0.85f, 0.25f));
        if (_selected) DrawArc(Vector2.Zero, Radius + 3, 0, Mathf.Tau, 24, Colors.White, 1);
    }
}
