using Godot;

// =====================================================================================================
// SettingsPanel — the settings screen, used by both the main menu and the pause menu. It writes through
// GameSettings and KeyBindings, so changes apply and save at once. The KEYS list scrolls so the panel
// fits on a 1600x900 screen. Click a command's key button, then press the new key (Esc cancels).
// "Back" raises the Closed event and the owner hides it.
// =====================================================================================================
public partial class SettingsPanel : PanelContainer
{
    public event System.Action Closed;

    private Button _fullscreenButton;
    private HSlider _cameraSlider;
    private Label _cameraLabel;
    private Button[] _keyButtons;                  // one per KeyAction, indexed by (int)action
    private Label _keyMessage;
    private Button _backButton;
    private KeyAction _listening = KeyAction.None; // the command waiting for a new key, if any

    // Remembers which command a key button belongs to (a method group cannot carry that by itself).
    private class KeyRowButton
    {
        public SettingsPanel Panel;
        public KeyAction Action;

        public void OnPressed()
        {
            Panel.StartListening(Action);
        }
    }

    public override void _Ready()
    {
        VBoxContainer box = new VBoxContainer();
        box.AddThemeConstantOverride("separation", 14);
        AddChild(box);

        VisibilityChanged += OnVisibilityChanged;
        box.AddChild(PixelTheme.MakeLabel("== SETTINGS ==", 24, PixelTheme.Green));

        _fullscreenButton = PixelTheme.MakeButton("");
        _fullscreenButton.Pressed += OnFullscreenPressed;
        box.AddChild(_fullscreenButton);
        ShowFullscreen();

        _cameraLabel = PixelTheme.MakeLabel("", 20, PixelTheme.Text);
        box.AddChild(_cameraLabel);
        _cameraSlider = new HSlider();
        _cameraSlider.MinValue = GameSettings.MinCameraSpeedPercent;
        _cameraSlider.MaxValue = GameSettings.MaxCameraSpeedPercent;
        _cameraSlider.Step = 10;
        _cameraSlider.Value = GameSettings.CameraSpeedPercent;
        _cameraSlider.CustomMinimumSize = new Vector2(280, 24);
        _cameraSlider.ValueChanged += OnCameraSpeedChanged;
        box.AddChild(_cameraSlider);
        ShowCameraSpeed();

        box.AddChild(PixelTheme.MakeLabel("ARROW KEYS PAN. RIGHT DRAG PANS. WHEEL ZOOMS.", 14, PixelTheme.Dim));

        BuildKeyList(box);

        _backButton = PixelTheme.MakeButton("BACK");
        _backButton.Pressed += OnBackPressed;
        box.AddChild(_backButton);
    }

    // The KEYS section: a scrolling list with one row per command, then a reset button.
    private void BuildKeyList(VBoxContainer box)
    {
        box.AddChild(PixelTheme.MakeLabel("KEYS (CLICK A KEY, THEN PRESS THE NEW ONE)", 16, PixelTheme.Green));

        ScrollContainer scroll = new ScrollContainer();
        scroll.CustomMinimumSize = new Vector2(420, 260);
        scroll.HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled;
        box.AddChild(scroll);

        VBoxContainer rows = new VBoxContainer();
        rows.AddThemeConstantOverride("separation", 4);
        rows.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        scroll.AddChild(rows);

        int actionCount = KeyBindings.ActionCount;
        _keyButtons = new Button[actionCount + 1];
        for (int i = 1; i <= actionCount; i++)
        {
            KeyAction action = (KeyAction)i;
            HBoxContainer row = new HBoxContainer();
            row.AddThemeConstantOverride("separation", 10);
            rows.AddChild(row);

            Label name = PixelTheme.MakeLabel(KeyBindings.DisplayName(action), 16, PixelTheme.Text);
            name.CustomMinimumSize = new Vector2(230, 0);
            row.AddChild(name);

            Button keyButton = PixelTheme.MakeButton("");
            keyButton.CustomMinimumSize = new Vector2(150, 32);
            KeyRowButton handler = new KeyRowButton();
            handler.Panel = this;
            handler.Action = action;
            keyButton.Pressed += handler.OnPressed;
            row.AddChild(keyButton);
            _keyButtons[i] = keyButton;
        }

        Button resetButton = PixelTheme.MakeButton("RESET KEYS");
        resetButton.Pressed += OnResetKeysPressed;
        rows.AddChild(resetButton);

        _keyMessage = PixelTheme.MakeLabel("", 14, PixelTheme.Dim);
        box.AddChild(_keyMessage);
        RefreshKeyButtons();
    }

    // Called by the owner when the panel is shown, so the keyboard works at once.
    public void FocusFirst()
    {
        RefreshKeyButtons();
        _backButton.GrabFocus();
    }

    // Esc cancels a waiting key change. While waiting, every other key is taken here, so it cannot
    // also start a battle command (SetInputAsHandled stops it before the battle's own input sees it).
    public override void _Input(InputEvent inputEvent)
    {
        if (_listening == KeyAction.None) return;
        InputEventKey key = inputEvent as InputEventKey;
        if (key == null || !key.Pressed || key.Echo) return;
        GetViewport().SetInputAsHandled();

        if (key.PhysicalKeycode == Key.Escape)
        {
            StopListening("Cancelled");
            return;
        }
        string note;
        if (!KeyBindings.Set(_listening, key.PhysicalKeycode, out note))
        {
            _keyMessage.Text = note + ". Press another key (Esc cancels).";
            return; // stay in listening mode so the player can try another key
        }
        string text = KeyBindings.DisplayName(_listening) + " is now " + KeyBindings.KeyName(key.PhysicalKeycode);
        if (note != "") text += " (" + note + ")";
        StopListening(text);
    }

    // True while a key change is waiting for a press. PauseMenu checks this so Esc cancels the change
    // instead of closing the menu.
    public bool IsListening
    {
        get { return _listening != KeyAction.None; }
    }

    // Shown or hidden (the pause menu switches between its panels): drop a half-finished key change.
    private void OnVisibilityChanged()
    {
        _listening = KeyAction.None;
        if (_keyMessage != null) _keyMessage.Text = "";
        RefreshKeyButtons();
    }

    private void StartListening(KeyAction action)
    {
        _listening = action;
        _keyMessage.Text = "Press a key for " + KeyBindings.DisplayName(action) + " (Esc cancels)";
        RefreshKeyButtons();
    }

    private void StopListening(string message)
    {
        _listening = KeyAction.None;
        _keyMessage.Text = message;
        RefreshKeyButtons();
    }

    private void RefreshKeyButtons()
    {
        if (_keyButtons == null) return;
        for (int i = 1; i < _keyButtons.Length; i++)
        {
            KeyAction action = (KeyAction)i;
            if (_listening == action) _keyButtons[i].Text = "PRESS A KEY...";
            else _keyButtons[i].Text = KeyBindings.KeyName(KeyBindings.Get(action));
        }
    }

    private void OnResetKeysPressed()
    {
        KeyBindings.ResetAll();
        StopListening("Keys reset to the defaults");
    }

    private void OnFullscreenPressed()
    {
        GameSettings.SetFullscreen(!GameSettings.Fullscreen);
        ShowFullscreen();
    }

    private void ShowFullscreen()
    {
        if (GameSettings.Fullscreen) _fullscreenButton.Text = "FULLSCREEN: [X] ON";
        else _fullscreenButton.Text = "FULLSCREEN: [ ] OFF";
    }

    private void OnCameraSpeedChanged(double value)
    {
        GameSettings.SetCameraSpeedPercent((int)value);
        ShowCameraSpeed();
    }

    private void ShowCameraSpeed()
    {
        _cameraLabel.Text = "CAMERA SPEED " + GameSettings.CameraSpeedPercent + "%";
    }

    private void OnBackPressed()
    {
        _listening = KeyAction.None;
        if (Closed != null) Closed();
    }
}
