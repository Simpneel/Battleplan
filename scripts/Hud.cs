using Godot;
using System.Collections.Generic;

// Placeholder HUD: battle time (top left), objective bar (top centre), enemy pool (top right), friendly pool and
// Retreat (bottom left), the right side panel (controls, selection, GameLog), and the start and results panels.
// Runs while the battle is paused (process_mode Always), so it works during planning and on the results screen.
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
    private Control _startPanel = null!, _resultsPanel = null!;
    private Label _resultTitle = null!, _resultDetails = null!;
    private Button _retreatButton = null!;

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

        _startPanel = GetNode<Control>("StartPanel");
        _resultsPanel = GetNode<Control>("ResultsPanel");
        _resultTitle = GetNode<Label>("ResultsPanel/Box/Title");
        _resultDetails = GetNode<Label>("ResultsPanel/Box/Details");
        _retreatButton = GetNode<Button>("RetreatButton");
        var confirm = GetNode<ConfirmationDialog>("RetreatConfirm");
        GetNode<Button>("StartPanel/Box/StartButton").Pressed += Start;
        _retreatButton.Pressed += () => confirm.PopupCentered();
        confirm.Confirmed += () => _main.Retreat();
        GetNode<Button>("ResultsPanel/Box/Buttons/RestartButton").Pressed += () => { GetTree().Paused = false; GetTree().ReloadCurrentScene(); };
        GetNode<Button>("ResultsPanel/Box/Buttons/QuitButton").Pressed += () => GetTree().Quit();
    }

    private void Start() => _main.StartBattle(); // the panels follow the battle state in _Process

    public override void _UnhandledInput(InputEvent e)
    {
        if (!_main.Started && e.IsActionPressed("ui_accept")) Start(); // Enter / Space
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
        _refreshTimer -= delta;
        if (_refreshTimer > 0 && _startPanel.Visible == !_main.Started) return; // refresh at once when the battle starts
        _refreshTimer = RefreshEvery;
        int s = (int)_main.BattleTime;
        _time.Text = $"Time {s / 60:00}:{s % 60:00}";
        _friendly.Text = $"Friendly HP {_main.FriendlyPool:0.0}%";
        _enemy.Text = $"Enemy HP {_main.EnemyPool:0.0}%";

        var o = _objective;
        _objectiveBar.Value = o.Progress * 100;
        _objectiveFill.BgColor = Objective.SideColor(o.Dominant);
        _objectiveText.Text = Status(_main, o);
        _selectionText.Text = SelectionInfo(_selection.Selected);

        _startPanel.Visible = !_main.Started;
        _retreatButton.Visible = _main.Started && _main.BattleWinner == Side.None;
        if (_main.BattleWinner != Side.None && !_resultsPanel.Visible) ShowResults();
    }

    private void ShowResults()
    {
        bool won = _main.BattleWinner == Side.Friendly;
        int friendlyAlive = 0, enemyAlive = 0;
        foreach (var s in Soldier.All) if (s.IsEnemy) enemyAlive++; else friendlyAlive++;
        int t = (int)_main.BattleTime;
        _resultTitle.Text = won ? "VICTORY" : "DEFEAT";
        _resultTitle.AddThemeColorOverride("font_color", won ? Objective.SideColor(Side.Friendly) : Objective.SideColor(Side.Enemy));
        _resultDetails.Text =
            $"{_main.EndReason}\n\nBattle time {t / 60:00}:{t % 60:00}\n" +
            $"Your soldiers: {friendlyAlive} / {_main.FriendlyStart} left  (HP {_main.FriendlyPool:0.0}%)\n" +
            $"Enemy soldiers: {enemyAlive} / {_main.EnemyStart} left  (HP {_main.EnemyPool:0.0}%)\n" +
            $"Enemy casualties inflicted: {_main.EnemyStart - enemyAlive}";
        _resultsPanel.Show();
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
        if (main.BattleWinner != Side.None) return $"{(main.BattleWinner == Side.Friendly ? "VICTORY" : "DEFEAT")}: {main.EndReason}";
        if (!main.Started) return "Planning - press Start";
        if (o.Dominant == Side.None) return o.FriendlyInside > 0 ? "Objective: contested" : "Objective: neutral";

        int mine = o.Dominant == Side.Friendly ? o.FriendlyInside : o.EnemyInside;
        int theirs = o.Dominant == Side.Friendly ? o.EnemyInside : o.FriendlyInside;
        string state = theirs > mine ? " (losing)" : theirs > 0 ? " (contested, paused)" : "";
        return o.HeldBy != Side.None
            ? $"{Name(o.HeldBy)} holds the zone: {Mathf.CeilToInt(o.HoldLeft)} s left{state}"
            : $"{Name(o.Dominant)} capturing {o.Progress * 100:0}%{state}";
    }
}
