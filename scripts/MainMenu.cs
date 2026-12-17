using Godot;

// =====================================================================================================
// MainMenu — the first screen: New campaign (pick a map), Settings, Quit. Everything is built in code from
// PixelTheme, so there is nothing to edit in the scene (scenes/MainMenu.tscn is just this script on a Control).
// To add a map: add a line to Maps below.
// =====================================================================================================
public partial class MainMenu : Control
{
    private static readonly string[] MapNames = new string[] { "ATTACK (4 ZONES, 150 x 350 M)", "CROSSROADS (4 ZONES, 200 x 200 M)" };
    private static readonly string[] MapScenes = new string[] { "res://scenes/Main.tscn", "res://scenes/Crossroads.tscn" };

    private Control _mainBox;
    private Control _mapBox;
    private SettingsPanel _settings;
    private Button _newButton;
    private Button _firstMapButton;

    public override void _Ready()
    {
        GameSettings.Load();
        Theme = PixelTheme.Create();
        SetAnchorsPreset(LayoutPreset.FullRect);
        Resized += QueueRedraw;

        VBoxContainer column = new VBoxContainer();
        column.Position = new Vector2(80, 80);
        column.AddThemeConstantOverride("separation", 12);
        AddChild(column);

        column.AddChild(PixelTheme.MakeLabel("BATTLEPLAN", 64, PixelTheme.Green));
        column.AddChild(PixelTheme.MakeMarkerRow());
        column.AddChild(PixelTheme.MakeLabel("", 20, PixelTheme.Text)); // gap

        _mainBox = BuildMainBox();
        _mapBox = BuildMapBox();
        _settings = new SettingsPanel();
        _settings.Closed += ShowMainBox;
        column.AddChild(_mainBox);
        column.AddChild(_mapBox);
        column.AddChild(_settings);

        ShowMainBox();
    }

    // The grid background.
    public override void _Draw()
    {
        DrawRect(new Rect2(Vector2.Zero, Size), PixelTheme.Background);
        for (float x = 0; x < Size.X; x += 16) DrawLine(new Vector2(x, 0), new Vector2(x, Size.Y), PixelTheme.GridLine);
        for (float y = 0; y < Size.Y; y += 16) DrawLine(new Vector2(0, y), new Vector2(Size.X, y), PixelTheme.GridLine);
    }

    private Control BuildMainBox()
    {
        VBoxContainer box = new VBoxContainer();
        _newButton = PixelTheme.MakeButton("NEW CAMPAIGN");
        _newButton.Pressed += ShowMapBox;
        box.AddChild(_newButton);
        Button settingsButton = PixelTheme.MakeButton("SETTINGS");
        settingsButton.Pressed += ShowSettings;
        box.AddChild(settingsButton);
        Button quitButton = PixelTheme.MakeButton("QUIT");
        quitButton.Pressed += OnQuitPressed;
        box.AddChild(quitButton);
        return box;
    }

    private Control BuildMapBox()
    {
        VBoxContainer box = new VBoxContainer();
        box.AddChild(PixelTheme.MakeLabel("CHOOSE A MAP", 20, PixelTheme.Dim));
        for (int i = 0; i < MapNames.Length; i++)
        {
            MapButton button = new MapButton();
            button.Text = MapNames[i];
            button.ScenePath = MapScenes[i];
            button.Alignment = HorizontalAlignment.Left;
            button.CustomMinimumSize = new Vector2(280, 36);
            box.AddChild(button);
            if (i == 0) _firstMapButton = button;
        }
        Button backButton = PixelTheme.MakeButton("BACK");
        backButton.Pressed += ShowMainBox;
        box.AddChild(backButton);
        return box;
    }

    private void ShowMainBox()
    {
        _mainBox.Visible = true;
        _mapBox.Visible = false;
        _settings.Visible = false;
        _newButton.GrabFocus();
    }

    private void ShowMapBox()
    {
        _mainBox.Visible = false;
        _mapBox.Visible = true;
        _firstMapButton.GrabFocus();
    }

    private void ShowSettings()
    {
        _mainBox.Visible = false;
        _settings.Visible = true;
        _settings.FocusFirst();
    }

    private void OnQuitPressed()
    {
        GetTree().Quit();
    }
}
