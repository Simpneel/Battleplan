using Godot;

// Player's fog of war: the map is darkened except inside circles of each friendly soldier's vision range.
// A 1-pixel-per-metre texture, stretched over the map with smooth filtering for soft edges.
// (Which enemies are shown is decided in Combat with line of sight; this overlay is the simple circle cut.)
public partial class Fog : Sprite2D
{
    private const float UpdateEvery = 0.2f;
    private const byte FogAlpha = 140;

    private Image _image = null!;
    private ImageTexture _texture = null!;
    private byte[] _pixels = null!;
    private int _w, _h;
    private float _timer;

    public override void _Ready()
    {
        var map = GetNode<Map>("../Map");
        _w = map.SizeCells.X;
        _h = map.SizeCells.Y;
        _pixels = new byte[_w * _h * 2];
        _image = Image.CreateEmpty(_w, _h, false, Image.Format.La8);
        _texture = ImageTexture.CreateFromImage(_image);
        Texture = _texture;
        Centered = false;
        Scale = new Vector2(Map.CellPx, Map.CellPx);
        TextureFilter = TextureFilterEnum.Linear;
        Redraw();
    }

    public override void _Process(double delta)
    {
        _timer -= (float)delta;
        if (_timer > 0) return;
        _timer = UpdateEvery;
        Redraw();
    }

    // shortcut: stamps every friendly's full circle (~6k cells each); fine for dozens, at 300 friendlies
    // only stamp soldiers that moved, or merge nearby soldiers.
    private void Redraw()
    {
        for (int i = 0; i < _pixels.Length; i += 2) { _pixels[i] = 0; _pixels[i + 1] = FogAlpha; }
        foreach (var s in Soldier.All)
        {
            if (s.IsEnemy) continue;
            int cx = (int)(s.SimPos.X / Map.CellPx), cy = (int)(s.SimPos.Y / Map.CellPx);
            int r = (int)(s.Stats.VisionPx / Map.CellPx);
            for (int y = Mathf.Max(0, cy - r); y <= Mathf.Min(_h - 1, cy + r); y++)
                for (int x = Mathf.Max(0, cx - r); x <= Mathf.Min(_w - 1, cx + r); x++)
                    if ((x - cx) * (x - cx) + (y - cy) * (y - cy) <= r * r) _pixels[(y * _w + x) * 2 + 1] = 0;
        }
        _image.SetData(_w, _h, false, Image.Format.La8, _pixels);
        _texture.Update(_image);
    }
}
