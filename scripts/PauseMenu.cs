using Godot;

// =====================================================================================================
// PauseMenu — opens with Esc during a battle (when no A/R/F order is waiting for a click): Resume, Settings,
// Retreat, Main menu. Main creates it in _Ready, so every battle map gets it without scene edits.
// While it is open the game is paused; closing it restores whatever pause state there was before
// (the planning phase before Start is also a pause). Retreat and Main menu ask "are you sure" first.
// =====================================================================================================
public partial class PauseMenu : CanvasLayer
{
    private enum Confirm
    {
        Retreat,
        MainMenu,
    }

    private const string MainMenuScene = "res://scenes/MainMenu.tscn";

    public bool IsOpen { get; private set; }

    private CanvasLayer _hud; // hidden while this menu is open

    private Main _main;
    private Control _root;
    private Control _buttonBox;
    private Control _confirmBox;
    private Label _confirmLabel;
    private SettingsPanel _settings;
    private Button _resumeButton;
    private Button _retreatButton;
    private Button _keepButton;
    private Confirm _confirm;
    private bool _wasPaused;

    public override void _Ready()
    {
        _main = GetParent<Main>();
        _hud = _main.GetNode<CanvasLayer>("HUD");
        Layer = 10;
        ProcessMode = ProcessModeEnum.Always; // must keep working while the tree is paused

        _root = new Control();
        _root.Theme = PixelTheme.Create();
        _root.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        _root.MouseFilter = Control.MouseFilterEnum.Stop; // clicks must not reach the battlefield
        _root.Visible = false;
        AddChild(_root);

        ColorRect dim = new ColorRect();
        dim.Color = new Color(0, 0, 0, 0.6f);
        dim.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        dim.MouseFilter = Control.MouseFilterEnum.Ignore;
        _root.AddChild(dim);

        CenterContainer center = new CenterContainer();
        center.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        _root.AddChild(center);

        PanelContainer panel = new PanelContainer();
        center.AddChild(panel);
        VBoxContainer content = new VBoxContainer();
        content.AddThemeConstantOverride("separation", 10);
        panel.AddChild(content);
        content.AddChild(PixelTheme.MakeLabel("== PAUSED ==", 24, PixelTheme.Green));

        _buttonBox = BuildButtonBox();
        _confirmBox = BuildConfirmBox();
        _settings = new SettingsPanel();
        _settings.Closed += ShowButtons;
        content.AddChild(_buttonBox);
        content.AddChild(_confirmBox);
        content.AddChild(_settings);
    }

    // Esc while open: back out one step (confirm or settings), or resume. Runs before the battle's own input.
    public override void _Input(InputEvent inputEvent)
    {
        if (!IsOpen) return;
        if (_settings.IsListening) return; // the settings panel is waiting for a key: Esc cancels that, not the menu
        InputEventKey key = inputEvent as InputEventKey;
        if (key == null || !key.Pressed || key.Echo || key.Keycode != Key.Escape) return;
        GetViewport().SetInputAsHandled();
        if (_buttonBox.Visible) Close();
        else ShowButtons();
    }

    public void Open()
    {
        if (IsOpen || _main.BattleWinner != Side.None) return;
        IsOpen = true;
        _wasPaused = GetTree().Paused;
        GetTree().Paused = true;
        _root.Visible = true;
        _hud.Visible = false;
        ShowButtons();
    }

    public void Close()
    {
        IsOpen = false;
        _root.Visible = false;
        _hud.Visible = true;
        GetTree().Paused = _wasPaused;
    }

    private Control BuildButtonBox()
    {
        VBoxContainer box = new VBoxContainer();
        _resumeButton = PixelTheme.MakeButton("RESUME");
        _resumeButton.Pressed += Close;
        box.AddChild(_resumeButton);
        Button settingsButton = PixelTheme.MakeButton("SETTINGS");
        settingsButton.Pressed += ShowSettings;
        box.AddChild(settingsButton);
        _retreatButton = PixelTheme.MakeButton("RETREAT");
        _retreatButton.Pressed += OnRetreatPressed;
        box.AddChild(_retreatButton);
        Button menuButton = PixelTheme.MakeButton("MAIN MENU");
        menuButton.Pressed += OnMainMenuPressed;
        box.AddChild(menuButton);
        return box;
    }

    private Control BuildConfirmBox()
    {
        VBoxContainer box = new VBoxContainer();
        _confirmLabel = PixelTheme.MakeLabel("", 20, PixelTheme.Text);
        box.AddChild(_confirmLabel);
        Button yesButton = PixelTheme.MakeButton("YES");
        yesButton.Pressed += OnConfirmed;
        box.AddChild(yesButton);
        _keepButton = PixelTheme.MakeButton("NO, GO BACK");
        _keepButton.Pressed += ShowButtons;
        box.AddChild(_keepButton);
        return box;
    }

    private void ShowButtons()
    {
        _buttonBox.Visible = true;
        _confirmBox.Visible = false;
        _settings.Visible = false;
        _retreatButton.Visible = _main.Started && _main.BattleWinner == Side.None; // nothing to retreat from before Start
        _resumeButton.GrabFocus();
    }

    private void ShowSettings()
    {
        _buttonBox.Visible = false;
        _settings.Visible = true;
        _settings.FocusFirst();
    }

    private void OnRetreatPressed()
    {
        _confirm = Confirm.Retreat;
        ShowConfirm("RETREAT? THIS COUNTS AS A DEFEAT.");
    }

    private void OnMainMenuPressed()
    {
        _confirm = Confirm.MainMenu;
        ShowConfirm("LEAVE THIS BATTLE? PROGRESS IS LOST.");
    }

    private void ShowConfirm(string question)
    {
        _confirmLabel.Text = question;
        _buttonBox.Visible = false;
        _confirmBox.Visible = true;
        _keepButton.GrabFocus();
    }

    private void OnConfirmed()
    {
        if (_confirm == Confirm.Retreat)
        {
            _main.Retreat();
            Close(); // the results screen takes over next tick
            return;
        }
        GetTree().Paused = false;
        GetTree().ChangeSceneToFile(MainMenuScene);
    }
}
