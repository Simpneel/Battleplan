using Godot;
using System.Collections.Generic;

// =====================================================================================================
// Hud — everything drawn on top of the battle: text, buttons and panels. (HUD = heads-up display.)
//
//   Top left ...... battle time            Top centre .. capture zone status and progress bar
//   Top right ..... enemy HP               Bottom left . friendly HP and the Retreat button
//   Right side .... panel with CONTROLS, SELECTION (info on selected soldiers) and LOG
//   Centre ........ the start panel (before the battle) and the results panel (after it)
//
// The layout, colours and fonts are set in the editor (assets/hud/Hud.tscn, shared by every map); this script only fills
// in the text and shows/hides panels. The HUD keeps working while the battle is paused (its process_mode
// is "Always"), so it works during planning and on the results screen.
// =====================================================================================================
public partial class Hud : CanvasLayer
{
    private const int MaxLogLines = 300;           // older log lines are removed
    private const double RefreshEverySeconds = 0.25; // text updates 4 times a second (every frame is wasteful)

    private Main _main;
    private SelectionManager _selection;

    private Control _sideBox, _controlsView; // the side panel shows one of these: the normal sections, or the full controls list
    private Label _timeLabel, _friendlyHpLabel, _enemyHpLabel, _objectiveLabel, _selectionLabel, _pendingLabel, _controlsLabel;
    private ProgressBar _objectiveBar;
    private StyleBoxFlat _objectiveBarFill;   // the coloured part of the progress bar
    private RichTextLabel _log;
    private Control _startPanel, _resultsPanel;
    private Label _resultTitle, _resultDetails;
    private Button _retreatButton;
    private ConfirmationDialog _retreatConfirm;

    private double _timeUntilRefresh;

    // Godot calls this once at the start: find all the HUD's nodes and connect the buttons.
    public override void _Ready()
    {
        _main = GetParent<Main>();
        _selection = _main.GetNode<SelectionManager>("Selection");

        _timeLabel = GetNode<Label>("Time");
        _friendlyHpLabel = GetNode<Label>("FriendlyHp");
        _enemyHpLabel = GetNode<Label>("EnemyHp");
        _objectiveLabel = GetNode<Label>("ObjectiveBox/Text");
        _objectiveBar = GetNode<ProgressBar>("ObjectiveBox/Bar");
        _objectiveBarFill = (StyleBoxFlat)_objectiveBar.GetThemeStylebox("fill");
        _controlsLabel = GetNode<Label>("SidePanel/ControlsView/Scroll/Controls");
        _sideBox = GetNode<Control>("SidePanel/Box");
        _controlsView = GetNode<Control>("SidePanel/ControlsView");
        _controlsLabel.Text = KeyBindings.ControlsText();
        _selectionLabel = GetNode<Label>("SidePanel/Box/Selection");
        _pendingLabel = GetNode<Label>("SidePanel/Box/Pending");
        _log = GetNode<RichTextLabel>("SidePanel/Box/Log");
        _startPanel = GetNode<Control>("StartPanel");
        _resultsPanel = GetNode<Control>("ResultsPanel");
        _resultTitle = GetNode<Label>("ResultsPanel/Box/Title");
        _resultDetails = GetNode<Label>("ResultsPanel/Box/Details");
        _retreatButton = GetNode<Button>("RetreatButton");
        _retreatConfirm = GetNode<ConfirmationDialog>("RetreatConfirm");

        ApplyPixelTheme();
        AddZoneSentencesToStartText();

        // Connect buttons to the methods below ("when this is pressed, run that").
        GetNode<Button>("StartPanel/Box/StartButton").Pressed += OnStartPressed;
        GetNode<Button>("SidePanel/Box/ControlsButton").Pressed += OnControlsListPressed;
        GetNode<Button>("SidePanel/ControlsView/BackButton").Pressed += OnControlsBackPressed;
        _retreatButton.Pressed += OnRetreatPressed;
        _retreatConfirm.Confirmed += OnRetreatConfirmed;
        GetNode<Button>("ResultsPanel/Box/Buttons/RestartButton").Pressed += OnPlayAgainPressed;
        GetNode<Button>("ResultsPanel/Box/Buttons/QuitButton").Pressed += OnQuitPressed;

        GameLog.Added += OnLogLineAdded;
        KeyBindings.Changed += OnKeyBindingsChanged;
    }

    // The start panel's text is the same on every map; the zone names and bonuses come from the map's
    // Zones node, so a new map needs no HUD edits.
    private void AddZoneSentencesToStartText()
    {
        string zoneNames = "";
        string bonuses = "";
        int zoneCount = 0;
        foreach (Node child in _main.GetNode("Zones").GetChildren())
        {
            Objective zone = child as Objective;
            if (zone == null) continue;
            if (zoneCount > 0) zoneNames += ", ";
            zoneNames += zone.ZoneName;
            zoneCount++;
            if (zone.BonusTroops > 0)
            {
                if (bonuses != "") bonuses += ", ";
                bonuses += zone.ZoneName + " +" + zone.BonusTroops + " (" + zone.BonusMedics + " medics)";
            }
        }
        Label body = GetNode<Label>("StartPanel/Box/Body");
        body.Text += "\n\nCapture all " + zoneCount + " zones (" + zoneNames + ") to win, or wipe out the enemy.";
        if (bonuses != "") body.Text += "\nCapturing a zone the first time brings reinforcements: " + bonuses + ".";
    }

    // The same look as the menus: monospace font, flat buttons. Colours and boxes are set in the scene.
    private void ApplyPixelTheme()
    {
        Theme theme = PixelTheme.Create();
        foreach (Node child in GetChildren())
        {
            Control control = child as Control;
            if (control != null) control.Theme = theme;
        }
        _retreatConfirm.Theme = theme; // a Window, so it does not inherit from the HUD
    }

    // Godot calls this when the HUD is removed (e.g. "Play again" reloads the scene).
    public override void _ExitTree()
    {
        GameLog.Added -= OnLogLineAdded; // stop listening, or the old HUD would keep receiving lines
        KeyBindings.Changed -= OnKeyBindingsChanged;
    }

    // A key was rebound in the settings menu: show the new keys in the CONTROLS section.
    private void OnKeyBindingsChanged()
    {
        _controlsLabel.Text = KeyBindings.ControlsText();
    }

    // ---- Buttons and keys ----

    // "Controls list": the key list takes over the whole side panel.
    private void OnControlsListPressed()
    {
        _sideBox.Visible = false;
        _controlsView.Visible = true;
    }

    private void OnControlsBackPressed()
    {
        _controlsView.Visible = false;
        _sideBox.Visible = true;
    }

    private void OnStartPressed()
    {
        _main.StartBattle(); // the panels update themselves in _Process
    }

    private void OnRetreatPressed()
    {
        _retreatConfirm.PopupCentered(); // "Retreat?" — the battle only ends if the player confirms
    }

    private void OnRetreatConfirmed()
    {
        _main.Retreat();
    }

    private void OnPlayAgainPressed()
    {
        GetTree().Paused = false;
        GetTree().ReloadCurrentScene(); // start a brand-new battle
    }

    private void OnQuitPressed()
    {
        GetTree().Quit();
    }

    // Enter or Space starts the battle during planning ("ui_accept" is Godot's name for those keys).
    public override void _UnhandledInput(InputEvent inputEvent)
    {
        if (!_main.Started && !_main.Pause.IsOpen && inputEvent.IsActionPressed("ui_accept"))
        {
            OnStartPressed();
        }
    }

    // ---- Log ----

    private void OnLogLineAdded(string line)
    {
        _log.AppendText(line + "\n");
        while (_log.GetParagraphCount() > MaxLogLines)
        {
            _log.RemoveParagraph(0); // drop the oldest line
        }
    }

    // ---- Updating the text ----

    // Godot calls this every drawn frame; we only refresh the text 4 times a second, except right when the
    // battle starts (so the start panel disappears immediately).
    public override void _Process(double delta)
    {
        _timeUntilRefresh -= delta;
        bool startPanelIsOutOfDate = _startPanel.Visible == _main.Started;
        if (_timeUntilRefresh > 0 && !startPanelIsOutOfDate) return;
        _timeUntilRefresh = RefreshEverySeconds;

        _timeLabel.Text = "Time " + FormatTime(_main.BattleTime);
        _friendlyHpLabel.Text = "Friendly HP " + _main.FriendlyPool.ToString("0.0") + "%";
        _enemyHpLabel.Text = "Enemy HP " + _main.EnemyPool.ToString("0.0") + "%";

        Objective focus = FocusZone();
        _objectiveBar.Value = focus.Progress * 100;
        _objectiveBarFill.BgColor = Objective.SideColor(focus.Dominant);
        _objectiveLabel.Text = ObjectiveStatusText(focus);
        _selectionLabel.Text = SelectionInfoText(_selection.Selected);
        _pendingLabel.Text = _selection.OrdersText;

        _startPanel.Visible = !_main.Started;
        _retreatButton.Visible = _main.Started && _main.BattleWinner == Side.None;
        if (_main.BattleWinner != Side.None && !_resultsPanel.Visible)
        {
            ShowResults();
        }
    }

    // 75.3 seconds -> "01:15"
    private static string FormatTime(double totalSeconds)
    {
        int seconds = (int)totalSeconds;
        return (seconds / 60).ToString("00") + ":" + (seconds % 60).ToString("00");
    }

    private void ShowResults()
    {
        bool won = _main.BattleWinner == Side.Friendly;

        int friendlyAlive = 0;
        int enemyAlive = 0;
        foreach (Soldier soldier in Soldier.All)
        {
            if (soldier.IsEnemy) enemyAlive++;
            else friendlyAlive++;
        }

        if (won)
        {
            _resultTitle.Text = "VICTORY";
            _resultTitle.AddThemeColorOverride("font_color", Objective.SideColor(Side.Friendly));
        }
        else
        {
            _resultTitle.Text = "DEFEAT";
            _resultTitle.AddThemeColorOverride("font_color", Objective.SideColor(Side.Enemy));
        }

        _resultDetails.Text =
            _main.EndReason + "\n\n" +
            "Battle time " + FormatTime(_main.BattleTime) + "\n" +
            "Your soldiers: " + friendlyAlive + " / " + _main.FriendlyStart + " left  (HP " + _main.FriendlyPool.ToString("0.0") + "%)\n" +
            "Enemy soldiers: " + enemyAlive + " / " + _main.EnemyStart + " left  (HP " + _main.EnemyPool.ToString("0.0") + "%)\n" +
            "Enemy casualties inflicted: " + (_main.EnemyStart - enemyAlive);
        _resultsPanel.Show();
    }

    // The zone the bar shows: the one with the most soldiers inside right now; if all are empty, the first
    // zone you don't hold yet (or the last zone if you hold them all).
    private Objective FocusZone()
    {
        Objective busiest = null;
        int mostInside = 0;
        foreach (Objective zone in _main.Zones)
        {
            int inside = zone.FriendlyInside + zone.EnemyInside;
            if (inside > mostInside)
            {
                mostInside = inside;
                busiest = zone;
            }
        }
        if (busiest != null) return busiest;

        foreach (Objective zone in _main.Zones)
        {
            if (zone.HeldBy != Side.Friendly) return zone;
        }
        return _main.Zones[_main.Zones.Count - 1];
    }

    // The text above the objective bar, e.g. "Zones 1 / 3  |  Zone B: Friendly capturing 45% (contested, paused)".
    private string ObjectiveStatusText(Objective zone)
    {
        if (_main.BattleWinner != Side.None)
        {
            if (_main.BattleWinner == Side.Friendly) return "VICTORY: " + _main.EndReason;
            return "DEFEAT: " + _main.EndReason;
        }
        if (!_main.Started) return "Planning - press Start";

        string summary = "Zones " + _main.ZonesHeldByPlayer + " / " + _main.Zones.Count + "  |  " + zone.ZoneName + ": ";
        if (zone.HeldBy != Side.None) return summary + SideWord(zone.HeldBy) + " holds it";
        if (zone.Dominant == Side.None)
        {
            if (zone.FriendlyInside > 0) return summary + "contested";
            return summary + "neutral";
        }

        // How many of the dominant side are inside ("mine") versus the other side ("theirs").
        int mine = zone.EnemyInside;
        int theirs = zone.FriendlyInside;
        if (zone.Dominant == Side.Friendly)
        {
            mine = zone.FriendlyInside;
            theirs = zone.EnemyInside;
        }

        string percent = (zone.Progress * 100).ToString("0");
        if (theirs > mine)
        {
            // The dominant side is outnumbered, so its progress drains.
            Side pushingBack = Side.Friendly;
            if (zone.Dominant == Side.Friendly) pushingBack = Side.Enemy;
            return summary + SideWord(pushingBack) + " pushing back " + SideWord(zone.Dominant) + " (" + percent + "% left)";
        }
        string situation = "";
        if (theirs > 0) situation = " (contested, paused)";
        return summary + SideWord(zone.Dominant) + " capturing " + percent + "%" + situation;
    }

    private static string SideWord(Side side)
    {
        if (side == Side.Friendly) return "Friendly";
        return "Enemy";
    }

    // The SELECTION section of the side panel: what the selected soldiers are and what they're doing.
    private static string SelectionInfoText(List<Soldier> selected)
    {
        int count = 0, riflemen = 0, machineGunners = 0, medics = 0;
        int[] stanceCounts = new int[System.Enum.GetValues(typeof(Behavior)).Length];
        int walking = 0, queued = 0;
        Soldier onlySoldier = null;
        float damageDealtTogether = 0;
        foreach (Soldier soldier in selected)
        {
            if (soldier.Dead) continue;
            count++;
            onlySoldier = soldier;
            if (soldier.ManualMove) walking++;
            else stanceCounts[(int)soldier.Behavior]++;
            if (soldier.OrderQueue != null && soldier.OrderQueue.Count > 0) queued++;
            damageDealtTogether += soldier.DamageDealt;
            if (soldier.Class == UnitClass.MachineGunner) machineGunners++;
            else if (soldier.Class == UnitClass.Medic) medics++;
            else riflemen++;
        }

        if (count == 0) return "Nothing selected (click or drag over your soldiers)";
        if (count > 1)
        {
            string queuedText = "";
            if (queued > 0) queuedText = "  (" + queued + " with queued orders)";
            return count + " soldiers: " + riflemen + " riflemen, " + machineGunners + " machine gunners, " + medics + " medics\n" +
                   "Stance: " + StanceSummary(stanceCounts, walking) + queuedText + "\n" +
                   "Damage dealt together: " + damageDealtTogether.ToString("0") + " HP\n" +
                   "Select one soldier for details.";
        }
        return OneSoldierText(onlySoldier);
    }

    // "3 Defend, 5 Advance, 2 walking" for a group of soldiers.
    private static string StanceSummary(int[] stanceCounts, int walking)
    {
        string text = "";
        for (int i = 0; i < stanceCounts.Length; i++)
        {
            if (stanceCounts[i] == 0) continue;
            if (text != "") text += ", ";
            text += stanceCounts[i] + " " + Names.Behaviour((Behavior)i);
        }
        if (walking > 0)
        {
            if (text != "") text += ", ";
            text += walking + " walking";
        }
        return text;
    }

    private static string OneSoldierText(Soldier soldier)
    {
        UnitStats stats = soldier.Stats;

        string title = Names.Class(soldier.Class) + "  -  " + Names.Behaviour(soldier.Behavior);
        if (soldier.ManualMove) title = Names.Class(soldier.Class) + "  -  Walking to a spot";
        else if (soldier.IsDugIn) title += " (dug in)";
        else if (soldier.Behavior == Behavior.Defend) title += " (taking cover)";
        else if (soldier.IsMoving) title += ", moving";
        if (soldier.OrderQueue != null && soldier.OrderQueue.Count > 0) title += "  |  " + soldier.OrderQueue.Count + " queued";

        string distances = "Range " + (stats.RangePx / Map.CellPx).ToString("0") + " m | vision "
                           + (stats.VisionPx / Map.CellPx).ToString("0") + " m | speed "
                           + (stats.SpeedPx / Map.CellPx).ToString("0.0") + " m/s";

        string drain = "Hit chance " + (Combat.HitChance(stats, 1, 1) * 100).ToString("0") + "% in the open | "
                       + stats.BulletDamage.ToString("0.#") + " damage per hit";
        if (soldier.Class == UnitClass.Medic)
        {
            BattleRules rules = BattleRules.Current;
            drain += "\nHeals the most wounded ally +" + rules.HealHpPerMedic + " HP every " + rules.HealIntervalSeconds + " s";
        }

        string target = "none spotted in range";
        if (soldier.Target != null && !soldier.Target.Dead)
        {
            float metres = soldier.SimPos.DistanceTo(soldier.Target.SimPos) / Map.CellPx;
            target = Names.Class(soldier.Target.Class) + " at " + metres.ToString("0") + " m, ";
            if (!soldier.TargetInRange) target += "out of range";
            else if (soldier.TargetClearShot) target += "clear shot (cover x" + soldier.TargetCover.ToString("0.##") + ")";
            else target += "blocked by cover";
        }

        string damage = "Health " + soldier.Health.ToString("0") + " / " + stats.MaxHealth.ToString("0")
                        + " | damage dealt " + soldier.DamageDealt.ToString("0") + " HP";

        return title + "\n" + distances + "\n" + drain + "\nTarget: " + target + "\n" + damage;
    }
}
