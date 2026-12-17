using Godot;

// =====================================================================================================
// PixelTheme — the look of every menu (main, settings, pause): dark background, green text, hard square
// corners, no smoothing. One place to change colours or fonts. The menus build their own widgets in code
// and use the helpers here, so all three screens always match.
// =====================================================================================================
public static class PixelTheme
{
    public static readonly Color Background = new Color("12161a");
    public static readonly Color GridLine = new Color("1b2127");
    public static readonly Color Green = new Color("8bd94a");
    public static readonly Color Text = new Color("cfe8c0");
    public static readonly Color Red = new Color("d83a3a");
    public static readonly Color Dim = new Color("5d6b60");

    // The theme to put on the root Control of a menu screen.
    public static Theme Create()
    {
        Theme theme = new Theme();

        // No pixel font file in the project yet: use a monospace system font without smoothing.
        // To use a real pixel font later, load it here instead (theme.DefaultFont = GD.Load<Font>(...)).
        SystemFont font = new SystemFont();
        font.FontNames = new string[] { "Consolas", "Courier New", "monospace" };
        font.Antialiasing = TextServer.FontAntialiasing.None;
        theme.DefaultFont = font;
        theme.DefaultFontSize = 20;

        theme.SetColor("font_color", "Label", Text);
        theme.SetColor("default_color", "RichTextLabel", Text);

        // Buttons: plain text; the hovered or focused one is filled green with dark text.
        theme.SetStylebox("normal", "Button", Box(Colors.Transparent, 0));
        theme.SetStylebox("hover", "Button", Box(Green, 0));
        theme.SetStylebox("focus", "Button", Box(Green, 0));
        theme.SetStylebox("pressed", "Button", Box(Green, 0));
        theme.SetStylebox("disabled", "Button", Box(Colors.Transparent, 0));
        SetButtonColors(theme, "Button");
        theme.SetStylebox("normal", "CheckButton", Box(Colors.Transparent, 0));
        theme.SetStylebox("hover", "CheckButton", Box(Green, 0));
        theme.SetStylebox("focus", "CheckButton", Box(Green, 0));
        theme.SetStylebox("pressed", "CheckButton", Box(Colors.Transparent, 0));
        theme.SetStylebox("hover_pressed", "CheckButton", Box(Green, 0));
        SetButtonColors(theme, "CheckButton");

        theme.SetStylebox("panel", "PanelContainer", Box(Background, 2));

        theme.SetStylebox("slider", "HSlider", Box(GridLine, 0));
        theme.SetStylebox("grabber_area", "HSlider", Box(Green, 0));
        theme.SetStylebox("grabber_area_highlight", "HSlider", Box(Green, 0));
        return theme;
    }

    private static void SetButtonColors(Theme theme, string type)
    {
        theme.SetColor("font_color", type, Text);
        theme.SetColor("font_hover_color", type, Background);
        theme.SetColor("font_focus_color", type, Background);
        theme.SetColor("font_pressed_color", type, Background);
        theme.SetColor("font_hover_pressed_color", type, Background);
        theme.SetColor("font_disabled_color", type, Dim);
    }

    // A flat rectangle with square corners; border 0 means no border.
    private static StyleBoxFlat Box(Color fill, int border)
    {
        StyleBoxFlat box = new StyleBoxFlat();
        box.BgColor = fill;
        box.SetBorderWidthAll(border);
        box.BorderColor = Green;
        box.ContentMarginLeft = 10;
        box.ContentMarginRight = 10;
        box.ContentMarginTop = 4;
        box.ContentMarginBottom = 4;
        if (border > 0)
        {
            box.ContentMarginLeft = 24;
            box.ContentMarginRight = 24;
            box.ContentMarginTop = 16;
            box.ContentMarginBottom = 16;
        }
        return box;
    }

    // A left-aligned menu button.
    public static Button MakeButton(string text)
    {
        Button button = new Button();
        button.Text = text;
        button.Alignment = HorizontalAlignment.Left;
        button.CustomMinimumSize = new Vector2(280, 36);
        return button;
    }

    public static Label MakeLabel(string text, int size, Color color)
    {
        Label label = new Label();
        label.Text = text;
        label.AddThemeFontSizeOverride("font_size", size);
        label.AddThemeColorOverride("font_color", color);
        return label;
    }

    // Four small squares under a title, like the unit markers (green friendly, red enemy).
    public static Control MakeMarkerRow()
    {
        HBoxContainer row = new HBoxContainer();
        row.AddThemeConstantOverride("separation", 6);
        Color[] colors = new Color[] { Green, Green, Red, Red };
        foreach (Color color in colors)
        {
            ColorRect square = new ColorRect();
            square.Color = color;
            square.CustomMinimumSize = new Vector2(8, 8);
            row.AddChild(square);
        }
        return row;
    }
}
