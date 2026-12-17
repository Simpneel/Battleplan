using Godot;

// =====================================================================================================
// SettingsPanel — the settings screen, used by both the main menu and the pause menu. It writes through
// GameSettings, so changes apply and save at once. "Back" raises the Closed event and the owner hides it.
// =====================================================================================================
public partial class SettingsPanel : PanelContainer
{
    public event System.Action Closed;

    private CheckButton _fullscreenToggle;
    private HSlider _cameraSlider;
    private Label _cameraLabel;
    private Button _backButton;

    public override void _Ready()
    {
        VBoxContainer box = new VBoxContainer();
        box.AddThemeConstantOverride("separation", 14);
        AddChild(box);

        box.AddChild(PixelTheme.MakeLabel("== SETTINGS ==", 24, PixelTheme.Green));

        _fullscreenToggle = new CheckButton();
        _fullscreenToggle.Text = "FULLSCREEN";
        _fullscreenToggle.ButtonPressed = GameSettings.Fullscreen;
        _fullscreenToggle.Toggled += OnFullscreenToggled;
        box.AddChild(_fullscreenToggle);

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

        _backButton = PixelTheme.MakeButton("BACK");
        _backButton.Pressed += OnBackPressed;
        box.AddChild(_backButton);
    }

    // Called by the owner when the panel is shown, so the keyboard works at once.
    public void FocusFirst()
    {
        _backButton.GrabFocus();
    }

    private void OnFullscreenToggled(bool on)
    {
        GameSettings.SetFullscreen(on);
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
        if (Closed != null) Closed();
    }
}
