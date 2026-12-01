using Godot;
using System.Collections.Generic;

public enum Side { None, Friendly, Enemy }

// The capture zone: counts soldiers inside every tick, applies the capture/hold rules
// (DESIGN_DECISIONS.md, "Objective and victory") and draws itself on the map.
public partial class Objective : Node2D
{
    public const float CaptureSeconds = 30f, NeutralDecayPerSecond = 0.01f, HoldSeconds = 60f;

    [Export] public float RadiusPx = 451f; // a quarter of the 1600 x 1600 map's area: sqrt(1600^2 / 4 / pi)

    public Side Dominant { get; private set; }   // side currently building progress
    public float Progress { get; private set; }  // 0..1
    public Side HeldBy { get; private set; }     // set at 100%
    public float HoldLeft { get; private set; } = HoldSeconds;
    public Side Winner { get; private set; }
    public int FriendlyInside { get; private set; }
    public int EnemyInside { get; private set; }

    private readonly List<int> _inside = new();
    private Main _main = null!;

    public override void _Ready() => _main = GetParent<Main>();

    public override void _PhysicsProcess(double delta)
    {
        var units = _main.Units;
        units.Near(Position, RadiusPx, _inside);
        int enemy = 0;
        foreach (int i in _inside) if (units.Enemy[i]) enemy++;
        FriendlyInside = _inside.Count - enemy;
        EnemyInside = enemy;
        if (_main.BattleWinner == Side.None)
        {
            var (dominant, heldBy, winner) = (Dominant, HeldBy, Winner);
            Step(FriendlyInside, EnemyInside, (float)delta);
            if (Dominant != dominant && Dominant != Side.None) GameLog.Add($"Zone: {SideLabel(Dominant)} now capturing");
            if (HeldBy != heldBy) GameLog.Add(HeldBy != Side.None ? $"Zone: captured by {SideLabel(HeldBy)}, 60 s hold timer started" : $"Zone: {SideLabel(heldBy)} lost the zone");
            if (Winner != winner) GameLog.Add($"Zone: held for 60 s by {SideLabel(Winner)}");
        }
        QueueRedraw();
    }

    // One tick of the rules, given how many soldiers of each side are inside.
    public void Step(int friendly, int enemy, float dt)
    {
        if (Dominant == Side.None)
        {
            if (friendly == enemy) return; // empty, or equal numbers on a neutral zone
            Dominant = friendly > enemy ? Side.Friendly : Side.Enemy;
        }
        int mine = Dominant == Side.Friendly ? friendly : enemy;
        int theirs = Dominant == Side.Friendly ? enemy : friendly;

        if (mine == 0 && theirs == 0)
        {
            if (HeldBy == Side.None) // partial progress slowly returns to neutral; an owned zone stays owned
            {
                Progress = Mathf.Max(0, Progress - NeutralDecayPerSecond * dt);
                if (Progress == 0) Dominant = Side.None;
            }
        }
        else if (theirs > mine) // outnumbered: drain back to 0, then the other side takes over
        {
            Progress -= dt / CaptureSeconds;
            if (HeldBy != Side.None) { HeldBy = Side.None; HoldLeft = HoldSeconds; }
            if (Progress <= 0) { Progress = 0; Dominant = Dominant == Side.Friendly ? Side.Enemy : Side.Friendly; }
        }
        else if (theirs == 0) // only the dominant side inside: build progress
        {
            Progress = Mathf.Min(1, Progress + dt / CaptureSeconds);
            if (Progress >= 0.9999f) { Progress = 1; HeldBy = Dominant; }
        }
        // else: the other side is inside but not outnumbering -> paused

        if (HeldBy != Side.None && theirs == 0)
        {
            HoldLeft = Mathf.Max(0, HoldLeft - dt);
            if (HoldLeft == 0) Winner = HeldBy;
        }
    }

    // Direction from the zone centre toward the friendly spawn (set by Main); the enemy side is opposite.
    public Vector2 FriendlySideDir = new(-1, 1);

    // A stable spot inside the zone for soldier number 'serial', on its own side's half: a golden-angle
    // spiral of radius 0.3 R centred 0.3 R from the middle toward that side's spawn. Keeps the two sides
    // facing each other across the zone instead of standing mixed together.
    public Vector2 SpotFor(int serial, bool enemy)
    {
        int k = serial % 40;
        var centre = Position + (enemy ? -FriendlySideDir : FriendlySideDir) * (RadiusPx * 0.3f);
        return centre + Vector2.FromAngle(k * 2.39996f) * (RadiusPx * 0.3f * Mathf.Sqrt((k + 1) / 40f));
    }

    private static string SideLabel(Side s) => GameLog.SideName(s == Side.Enemy);

    public static Color SideColor(Side s) => s switch
    {
        Side.Friendly => new Color(0.45f, 0.9f, 0.3f),
        Side.Enemy => new Color(1f, 0.3f, 0.3f),
        _ => new Color(0.9f, 0.9f, 0.9f),
    };

    public override void _Draw()
    {
        var color = SideColor(Dominant);
        DrawCircle(Vector2.Zero, RadiusPx, color with { A = HeldBy != Side.None ? 0.22f : 0.12f });
        // Outline turns amber while both sides are inside.
        var outline = FriendlyInside > 0 && EnemyInside > 0 ? new Color(1f, 0.75f, 0.2f) : color;
        DrawArc(Vector2.Zero, RadiusPx, 0, Mathf.Tau, 128, outline with { A = 0.8f }, 4);
        if (Progress > 0) // progress ring, clockwise from the top
            DrawArc(Vector2.Zero, RadiusPx - 8, -Mathf.Pi / 2, -Mathf.Pi / 2 + Mathf.Tau * Progress, 128, color, 10);
        DrawCircle(Vector2.Zero, 10, outline); // centre marker
    }
}
