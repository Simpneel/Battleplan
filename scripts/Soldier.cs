using Godot;
using System.Collections.Generic;

// One soldier marker: friendly = green dot, enemy = red square, 16 x 16 px (1 m).
// Machine gunners carry a dark centre, medics a white cross. Combat.cs decides what soldiers do;
// this class holds their state, walks their path and draws them.
public partial class Soldier : Node2D
{
    public const float Radius = 8f;
    private const float MinGap = 18f; // idle soldiers are pushed apart until this far from each other (> 16 px marker)

    public static readonly List<Soldier> All = new(); // living soldiers only
    public static bool DebugView;                      // F3: draw behaviour letters and target lines
    private static int _serial;

    public bool IsEnemy;
    public UnitClass Class;
    public UnitStats Stats;
    public int Serial; // stable per-soldier number (spreads capture spots)

    // Behaviour and orders
    public Behavior Behavior = Behavior.FireAtWill;
    public Soldier? AttackTarget;  // set by right-clicking an enemy
    public bool ManualMove;        // walking a player's move order: no firing until it arrives

    // Filled by Combat's sensing step (5 times a second)
    public Soldier? Target;
    public bool TargetInRange, TargetClearShot;
    public float TargetCover = 1f;  // cover modifier of the target as seen from this soldier
    public long LastSeenTick = -1000; // enemies: last tick a friendly saw them (fog of war)
    public bool ShownToPlayer = true; // mirrors Visible without an engine call per check
    public Vector2 MoveGoal;

    // Combat state
    public float DamageTaken;      // pool damage dealt while this soldier was the target (picks casualties)
    public float DamageDealt;      // pool damage this soldier has drained from the other side
    public float HealFlash;        // seconds left of the medic heal pulse
    public float FireCooldown;
    public int BurstLeft;
    public bool Dead;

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

    public override void _Ready()
    {
        SimPos = _prevSimPos = Position;
        Stats = UnitStats.For(Class);
        Serial = _serial++;
    }

    public void MoveTo(Map map, Vector2 point)
    {
        MoveGoal = point;
        _path = map.FindPath(SimPos, point);
        _next = 0;
    }

    public void Stop() => _next = _path.Length;

    public void SetBehavior(Behavior b, Soldier? attackTarget = null)
    {
        Behavior = b;
        AttackTarget = b == Behavior.Attack ? attackTarget : null;
        if (b is Behavior.FireAtWill or Behavior.Hold && !ManualMove) Stop();
    }

    // Leaves a faded casualty marker behind; the soldier stops taking part in anything.
    public void Kill()
    {
        Dead = true;
        All.Remove(this);
        Selected = false;
        Position = SimPos;
        Modulate = new Color(1, 1, 1, 0.3f);
        SetPhysicsProcess(false);
        SetProcess(false);
        QueueRedraw();
    }

    // Called by Main at the start of every tick, before anything moves this soldier.
    public void BeginTick() => _prevSimPos = SimPos;

    public override void _PhysicsProcess(double delta)
    {
        float step = Stats.SpeedPx * (float)delta;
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
        if (HealFlash > 0) HealFlash = Mathf.Max(0, HealFlash - (float)delta);
        if (DebugView || HealFlash > 0) QueueRedraw(); // heal pulse animates; debug view tracks a moving target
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
        if (Class == UnitClass.MachineGunner) DrawRect(new Rect2(-3, -3, 6, 6), new Color(0.1f, 0.1f, 0.1f));
        if (Class == UnitClass.Medic)
        {
            DrawRect(new Rect2(-1, -5, 2, 10), Colors.White);
            DrawRect(new Rect2(-5, -1, 10, 2), Colors.White);
        }
        if (_selected)
        {
            DrawArc(Vector2.Zero, Radius + 3, 0, Mathf.Tau, 24, Colors.White, 1);
            DrawArc(Vector2.Zero, Stats.RangePx, 0, Mathf.Tau, 96, new Color(1, 1, 1, 0.22f), 1); // weapon range
        }
        if (HealFlash > 0) // medic heal: expanding ring and a rising "+0.25%"
        {
            float t = 1 - HealFlash / Combat.HealFlashSeconds;
            var green = new Color(0.5f, 1f, 0.5f, 1 - t);
            DrawArc(Vector2.Zero, Radius + 4 + t * 24, 0, Mathf.Tau, 32, green, 2);
            DrawString(ThemeDB.FallbackFont, new Vector2(-16, -14 - t * 16), $"+{Combat.HealPerMedic:0.##}%", HorizontalAlignment.Left, -1, 11, green);
        }
        if (!DebugView || Dead) return;
        if (Target is { Dead: false })
            DrawLine(Vector2.Zero, ToLocal(Target.Position), TargetClearShot ? new Color(1, 1, 1, 0.6f) : new Color(1, 1, 1, 0.2f), 1);
        string letter = ManualMove ? "M" : Behavior switch { Behavior.Hold => "H", Behavior.Attack => "A", Behavior.Capture => "C", _ => "F" };
        DrawString(ThemeDB.FallbackFont, new Vector2(-4, -11), letter, HorizontalAlignment.Left, -1, 10);
    }
}
