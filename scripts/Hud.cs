using Godot;
using System.Collections.Generic;

// Placeholder HUD: elapsed time (top left), objective bar (top centre), enemy pool (top right),
// friendly pool (bottom left), and the right side panel with the controls list and the GameLog.
public partial class Hud : CanvasLayer
{
    private Main _main = null!;
    private Objective _objective = null!;
    private Label _time = null!, _friendly = null!, _enemy = null!, _objectiveText = null!;
    private ProgressBar _objectiveBar = null!;
    private StyleBoxFlat _objectiveFill = null!;
    private RichTextLabel _log = null!;
    private Label _selectionText = null!;
    private SelectionManager _selection = null!;
    private const int MaxLogLines = 300;
    private double _elapsed;

    public override void _Ready()
    {
        _main = GetParent<Main>();
        _objective = _main.GetNode<Objective>("Objective");
        _time = GetNode<Label>("Time");
        _friendly = GetNode<Label>("FriendlyHp");
        _enemy = GetNode<Label>("EnemyHp");
        _objectiveText = GetNode<Label>("ObjectiveBox/Text");
        _objectiveBar = GetNode<ProgressBar>("ObjectiveBox/Bar");
        _objectiveFill = (StyleBoxFlat)_objectiveBar.GetThemeStylebox("fill");
        _log = GetNode<RichTextLabel>("SidePanel/Box/Log");
        _selectionText = GetNode<Label>("SidePanel/Box/Selection");
        _selection = _main.GetNode<SelectionManager>("Selection");
        GameLog.Added += OnLog;
    }

    public override void _ExitTree() => GameLog.Added -= OnLog;

    private void OnLog(string line)
    {
        _log.AppendText(line + "\n");
        while (_log.GetParagraphCount() > MaxLogLines) _log.RemoveParagraph(0);
    }

    private const double RefreshEvery = 0.25; // text 4x a second is plenty and avoids rebuilding strings every frame
    private double _refreshTimer;

    public override void _Process(double delta)
    {
        _elapsed += delta;
        _refreshTimer -= delta;
        if (_refreshTimer > 0) return;
        _refreshTimer = RefreshEvery;
        int s = (int)_elapsed;
        _time.Text = $"Time {s / 60:00}:{s % 60:00}";
        _friendly.Text = $"Friendly HP {_main.FriendlyPool:0.0}%";
        _enemy.Text = $"Enemy HP {_main.EnemyPool:0.0}%";

        var o = _objective;
        _objectiveBar.Value = o.Progress * 100;
        _objectiveFill.BgColor = Objective.SideColor(o.Dominant);
        _objectiveText.Text = Status(_main, o);
        _selectionText.Text = SelectionInfo(_selection.Selected);
    }

    // What the selected soldiers are and do, so class differences are visible.
    private static string SelectionInfo(IReadOnlyList<Soldier> selected)
    {
        int n = 0, rifle = 0, mg = 0, medic = 0;
        Soldier? one = null;
        foreach (var s in selected)
        {
            if (s.Dead) continue;
            n++; one = s;
            if (s.Class == UnitClass.MachineGunner) mg++; else if (s.Class == UnitClass.Medic) medic++; else rifle++;
        }
        if (n == 0) return "Nothing selected (click or drag over your soldiers)";
        if (n > 1)
        {
            float dealt = 0;
            foreach (var s in selected) if (!s.Dead) dealt += s.DamageDealt;
            return $"{n} soldiers: {rifle} riflemen, {mg} machine gunners, {medic} medics\n" +
                   $"Damage dealt together: {dealt:0.0}% of the enemy pool\nSelect one soldier for details.";
        }
        var u = one!;
        var st = u.Stats;
        string target = u.Target is { Dead: false } t
            ? $"{GameLog.ClassName(t.Class)} at {u.SimPos.DistanceTo(t.SimPos) / Map.CellPx:0} m, " +
              (!u.TargetInRange ? "out of range" : u.TargetClearShot ? $"clear shot (cover x{u.TargetCover:0.##})" : "blocked by cover")
            : "none spotted in range";
        string role = u.Class == UnitClass.Medic ? $"\nHeals the pool +{Combat.HealPerMedic}% every 10 s" : "";
        return $"{GameLog.ClassName(u.Class)}  -  {GameLog.BehaviorName(u.Behavior)}{(u.IsMoving ? ", moving" : "")}\n" +
               $"Range {st.RangePx / Map.CellPx:0} m · vision {st.VisionPx / Map.CellPx:0} m · speed {st.SpeedPx / Map.CellPx:0.0} m/s\n" +
               $"Drain {Combat.DrainPerSecond(st, 1, 1):0.000}%/s on a target in the open{role}\n" +
               $"Target: {target}\nDealt {u.DamageDealt:0.00}% · taken {u.DamageTaken:0.00}%";
    }

    private static string Status(Main main, Objective o)
    {
        static string Name(Side side) => side == Side.Friendly ? "Friendly" : "Enemy";
        if (o.Winner != Side.None) return o.Winner == Side.Friendly ? "VICTORY: zone held" : "DEFEAT: enemy held the zone";
        if (main.BattleWinner != Side.None)
            return main.BattleWinner == Side.Friendly ? "VICTORY: enemy wiped out" : "DEFEAT: your forces were wiped out";
        if (o.Dominant == Side.None) return o.FriendlyInside > 0 ? "Objective: contested" : "Objective: neutral";

        int mine = o.Dominant == Side.Friendly ? o.FriendlyInside : o.EnemyInside;
        int theirs = o.Dominant == Side.Friendly ? o.EnemyInside : o.FriendlyInside;
        string state = theirs > mine ? " (losing)" : theirs > 0 ? " (contested, paused)" : "";
        return o.HeldBy != Side.None
            ? $"{Name(o.HeldBy)} holds the zone: {Mathf.CeilToInt(o.HoldLeft)} s left{state}"
            : $"{Name(o.Dominant)} capturing {o.Progress * 100:0}%{state}";
    }
}
