using Godot;
using System.Collections.Generic;

// Which side something belongs to. "None" means nobody (for example a neutral zone, or no winner yet).
public enum Side
{
    None,
    Friendly,
    Enemy,
}

// =====================================================================================================
// Objective — the circular capture zone in the middle of the map.
//
// Every tick it counts the soldiers of each side inside the circle and applies the capture rules
// (DESIGN_DECISIONS.md, "Objective and victory"):
//   - The side currently building progress is the "dominant" side.
//   - Only the dominant side inside ............ progress goes up (0% to 100% in CaptureSeconds).
//   - Other side inside but not outnumbering .... paused.
//   - Other side outnumbers the dominant side ... progress drains to 0, then the other side becomes dominant.
//   - Nobody inside and not captured yet ........ progress slowly drops (NeutralDecayPercentPerSecond).
//   - At 100% the dominant side holds the zone. Holding it for HoldSeconds with no enemy inside wins.
// The numbers (radius, capture time, hold time, decay) come from data/battle_rules.tres (BattleRules.cs).
// It also draws the circle, the progress ring and the centre dot.
// =====================================================================================================
public partial class Objective : Node2D
{
    // The rules in use (normally data/battle_rules.tres; SelfCheck.cs swaps in fixed test values).
    public BattleRules Rules { get; private set; }

    // The zone's radius in pixels, from the rules file.
    public float RadiusPx
    {
        get { return Rules.ZoneRadiusPx; }
    }

    // Direction from the zone centre toward the friendly spawn (Main.cs sets it). Enemy soldiers stand on
    // the opposite half of the zone.
    public Vector2 FriendlySideDir = new Vector2(-1, 1);

    // The zone's state. Other scripts can read these, but only this script changes them ("private set").
    public Side Dominant { get; private set; }               // side building progress right now
    public float Progress { get; private set; }              // 0 to 1 (0% to 100%)
    public Side HeldBy { get; private set; }                 // set when progress reaches 100%
    public float HoldLeft { get; private set; }              // seconds of holding still needed to win
    public Side Winner { get; private set; }                 // set when the hold timer runs out
    public int FriendlyInside { get; private set; }
    public int EnemyInside { get; private set; }

    private readonly List<int> _soldiersInside = new List<int>(); // reused every tick
    private Main _main;

    // A "constructor": runs when the zone object is created, before anything else.
    public Objective()
    {
        UseRules(BattleRules.Current);
    }

    // Switches to a different set of rules and restarts the hold timer. Only SelfCheck.cs calls this directly.
    public void UseRules(BattleRules rules)
    {
        Rules = rules;
        HoldLeft = rules.HoldSeconds;
    }

    public override void _Ready()
    {
        _main = GetParent<Main>();
    }

    // Godot calls this every tick (after Main.cs has updated the soldier snapshot).
    public override void _PhysicsProcess(double delta)
    {
        CountSoldiersInside();

        if (_main.BattleWinner == Side.None)
        {
            // Remember the old state so we can log what changed.
            Side oldDominant = Dominant;
            Side oldHeldBy = HeldBy;
            Side oldWinner = Winner;

            Step(FriendlyInside, EnemyInside, (float)delta);

            LogChanges(oldDominant, oldHeldBy, oldWinner);
        }

        QueueRedraw(); // the drawing changes with the progress
    }

    private void CountSoldiersInside()
    {
        UnitIndex units = _main.Units;
        units.Near(Position, RadiusPx, _soldiersInside);

        int enemies = 0;
        foreach (int index in _soldiersInside)
        {
            if (units.Enemy[index]) enemies++;
        }
        FriendlyInside = _soldiersInside.Count - enemies;
        EnemyInside = enemies;
    }

    // Applies the capture rules for one tick. 'seconds' is how long the tick lasts (1/30 s).
    // Public so SelfCheck.cs can test the rules without a running battle.
    public void Step(int friendlyInside, int enemyInside, float seconds)
    {
        // Neutral zone: the side with more soldiers inside becomes dominant. A tie (or empty zone) does nothing.
        if (Dominant == Side.None)
        {
            if (friendlyInside == enemyInside) return;
            if (friendlyInside > enemyInside) Dominant = Side.Friendly;
            else Dominant = Side.Enemy;
        }

        // "mine" = soldiers of the dominant side inside, "theirs" = the other side's.
        int mine;
        int theirs;
        if (Dominant == Side.Friendly)
        {
            mine = friendlyInside;
            theirs = enemyInside;
        }
        else
        {
            mine = enemyInside;
            theirs = friendlyInside;
        }

        if (mine == 0 && theirs == 0)
        {
            // Nobody inside. Unfinished progress slowly drops back; a captured zone stays captured.
            if (HeldBy == Side.None)
            {
                Progress = Mathf.Max(0, Progress - Rules.NeutralDecayPercentPerSecond / 100f * seconds);
                if (Progress == 0) Dominant = Side.None;
            }
        }
        else if (theirs > mine)
        {
            // Outnumbered: progress drains. If the zone was held, it's lost and the hold timer resets.
            Progress -= seconds / Rules.CaptureSeconds;
            if (HeldBy != Side.None)
            {
                HeldBy = Side.None;
                HoldLeft = Rules.HoldSeconds;
            }
            // Drained to 0: the other side takes over and starts building its own progress.
            if (Progress <= 0)
            {
                Progress = 0;
                if (Dominant == Side.Friendly) Dominant = Side.Enemy;
                else Dominant = Side.Friendly;
            }
        }
        else if (theirs == 0)
        {
            // Only the dominant side is inside: build progress. (0.9999 instead of 1 because adding small
            // numbers many times can end up at 0.99999 instead of exactly 1.)
            Progress = Mathf.Min(1, Progress + seconds / Rules.CaptureSeconds);
            if (Progress >= 0.9999f)
            {
                Progress = 1;
                HeldBy = Dominant;
            }
        }
        // Otherwise both sides are inside and the dominant side isn't outnumbered: progress is paused.

        // Holding the zone: count down while no enemy of the holder is inside.
        if (HeldBy != Side.None && theirs == 0)
        {
            HoldLeft = Mathf.Max(0, HoldLeft - seconds);
            if (HoldLeft == 0) Winner = HeldBy;
        }
    }

    private void LogChanges(Side oldDominant, Side oldHeldBy, Side oldWinner)
    {
        if (Dominant != oldDominant && Dominant != Side.None)
        {
            GameLog.Add("Zone: " + SideLabel(Dominant) + " now capturing");
        }
        if (HeldBy != oldHeldBy)
        {
            if (HeldBy != Side.None) GameLog.Add("Zone: captured by " + SideLabel(HeldBy) + ", " + Rules.HoldSeconds + " s hold timer started");
            else GameLog.Add("Zone: " + SideLabel(oldHeldBy) + " lost the zone");
        }
        if (Winner != oldWinner)
        {
            GameLog.Add("Zone: held for " + Rules.HoldSeconds + " s by " + SideLabel(Winner));
        }
    }

    // A fixed spot inside the zone for soldier number 'serial', on its own side's half of the zone, so the
    // two sides face each other instead of standing mixed together.
    // How: the spots are laid out in a spiral (the "golden angle" pattern sunflowers use, which spreads points
    // evenly) of radius 0.3 x zone radius, centred 0.3 x zone radius from the middle toward that side's spawn.
    public Vector2 SpotFor(int serial, bool isEnemy)
    {
        int spotNumber = serial % 40; // 40 spots per side, reused if there are more soldiers

        Vector2 towardOwnSide = FriendlySideDir;
        if (isEnemy) towardOwnSide = -FriendlySideDir;
        Vector2 spiralCentre = Position + towardOwnSide * (RadiusPx * 0.3f);

        const float goldenAngle = 2.39996f; // radians (about 137.5 degrees)
        float distanceFromCentre = RadiusPx * 0.3f * Mathf.Sqrt((spotNumber + 1) / 40f);
        return spiralCentre + Vector2.FromAngle(spotNumber * goldenAngle) * distanceFromCentre;
    }

    private static string SideLabel(Side side)
    {
        return GameLog.SideName(side == Side.Enemy);
    }

    // The colour used for a side: green for friendly, red for enemy, light grey for nobody.
    public static Color SideColor(Side side)
    {
        if (side == Side.Friendly) return new Color(0.45f, 0.9f, 0.3f);
        if (side == Side.Enemy) return new Color(1f, 0.3f, 0.3f);
        return new Color(0.9f, 0.9f, 0.9f);
    }

    public override void _Draw()
    {
        Color sideColour = SideColor(Dominant);

        // Filled circle, a bit stronger once the zone is held.
        Color fill = sideColour;
        fill.A = 0.12f;
        if (HeldBy != Side.None) fill.A = 0.22f;
        DrawCircle(Vector2.Zero, RadiusPx, fill);

        // Outline: amber while both sides are inside (contested), otherwise the side's colour.
        Color outline = sideColour;
        if (FriendlyInside > 0 && EnemyInside > 0) outline = new Color(1f, 0.75f, 0.2f);
        Color outlineFaded = outline;
        outlineFaded.A = 0.8f;
        DrawArc(Vector2.Zero, RadiusPx, 0, Mathf.Tau, 128, outlineFaded, 4);

        // Progress ring, drawn clockwise starting at the top.
        if (Progress > 0)
        {
            float start = -Mathf.Pi / 2; // top of the circle
            float end = start + Mathf.Tau * Progress;
            DrawArc(Vector2.Zero, RadiusPx - 8, start, end, 128, sideColour, 10);
        }

        DrawCircle(Vector2.Zero, 10, outline); // centre marker
    }
}
