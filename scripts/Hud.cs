using Godot;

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
        GameLog.Added += OnLog;
    }

    public override void _ExitTree() => GameLog.Added -= OnLog;

    private void OnLog(string line)
    {
        _log.AppendText(line + "\n");
        while (_log.GetParagraphCount() > MaxLogLines) _log.RemoveParagraph(0);
    }

    public override void _Process(double delta)
    {
        _elapsed += delta;
        int s = (int)_elapsed;
        _time.Text = $"Time {s / 60:00}:{s % 60:00}";
        _friendly.Text = $"Friendly HP {_main.FriendlyPool:0.0}%";
        _enemy.Text = $"Enemy HP {_main.EnemyPool:0.0}%";

        var o = _objective;
        _objectiveBar.Value = o.Progress * 100;
        _objectiveFill.BgColor = Objective.SideColor(o.Dominant);
        _objectiveText.Text = Status(_main, o);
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
