using Godot;

// =====================================================================================================
// MainMenu — the first screen: New campaign (pick a map), Settings, Quit. Everything is built in code from
// PixelTheme, so there is nothing to edit in the scene (scenes/MainMenu.tscn is just this script on a Control).
// The map list is read from data/map_catalog.json (tools/map_gen.py writes the generated entries).
// =====================================================================================================
public partial class MainMenu : Control
{
    private const string CatalogPath = "res://data/map_catalog.json";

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

    // The list scrolls (there are more maps than fit on screen). Each button shows the map's name, zone count
    // and size; the description is its tooltip.
    private Control BuildMapBox()
    {
        VBoxContainer box = new VBoxContainer();
        box.AddChild(PixelTheme.MakeLabel("CHOOSE A MAP", 20, PixelTheme.Dim));
        ScrollContainer scroll = new ScrollContainer();
        scroll.CustomMinimumSize = new Vector2(600, 520);
        scroll.HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled;
        scroll.FollowFocus = true; // keyboard focus scrolls the list
        VBoxContainer list = new VBoxContainer();
        list.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        list.AddThemeConstantOverride("separation", 6);
        scroll.AddChild(list);
        box.AddChild(scroll);
        Godot.Collections.Array maps = ReadCatalog();
        if (maps.Count == 0)
        {
            list.AddChild(PixelTheme.MakeLabel("NO MAPS: data/map_catalog.json is missing or empty", 20, PixelTheme.Text));
        }
        for (int i = 0; i < maps.Count; i++)
        {
            Godot.Collections.Dictionary entry = (Godot.Collections.Dictionary)maps[i];
            MapButton button = new MapButton();
            button.Text = MapLabel(entry);
            button.TooltipText = entry["description"].AsString();
            button.ScenePath = entry["scene"].AsString();
            button.Alignment = HorizontalAlignment.Left;
            button.CustomMinimumSize = new Vector2(580, 36);
            list.AddChild(button);
            if (i == 0) _firstMapButton = button;
        }
        Button backButton = PixelTheme.MakeButton("BACK");
        backButton.Pressed += ShowMainBox;
        box.AddChild(backButton);
        return box;
    }

    // Returns the catalog entries (an empty array if the file is missing or broken).
    private static Godot.Collections.Array ReadCatalog()
    {
        FileAccess file = FileAccess.Open(CatalogPath, FileAccess.ModeFlags.Read);
        if (file == null)
        {
            GD.PushError("Map catalog not found: " + CatalogPath);
            return new Godot.Collections.Array();
        }
        Variant parsed = Json.ParseString(file.GetAsText());
        if (parsed.VariantType != Variant.Type.Array)
        {
            GD.PushError("Map catalog is not a list: " + CatalogPath);
            return new Godot.Collections.Array();
        }
        return parsed.AsGodotArray();
    }

    // For example "ATTACK   4 ZONES   150 x 350 M".
    private static string MapLabel(Godot.Collections.Dictionary entry)
    {
        Godot.Collections.Array size = entry["size_m"].AsGodotArray();
        return entry["name"].AsString().ToUpper() + "   " + entry["zones"].AsInt32() + " ZONES   "
            + size[0].AsInt32() + " x " + size[1].AsInt32() + " M";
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
        if (_firstMapButton != null) _firstMapButton.GrabFocus();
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
