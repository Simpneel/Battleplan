using Godot;

// Player's fog of war: the map is darkened except where some friendly soldier can see. Each soldier's view
// is its vision circle minus the shadows cast by vision-blocking objects (buildings, walls, trees).
// A 1-pixel-per-metre texture, stretched over the map with smooth filtering for soft edges.
// Which enemies are shown is decided in Combat with the same line-of-sight rule.
// Keeps updating while the battle is paused (process_mode Always), so planning shows what your soldiers see.
public partial class Fog : Sprite2D
{
    private const float UpdateEvery = 0.2f;
    private const byte FogAlpha = 140;

    private Image _image = null!;
    private ImageTexture _texture = null!;
    private byte[] _pixels = null!;
    private bool[] _visible = null!;
    private Map _map = null!;
    private int _w, _h;
    private float _timer;

    public override void _Ready()
    {
        var map = _map = GetNode<Map>("../Map");
        _w = map.SizeCells.X;
        _h = map.SizeCells.Y;
        _pixels = new byte[_w * _h * 2];
        _visible = new bool[_w * _h];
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

    // shortcut: casts ~190 rays per friendly every update (~4k cell steps each); fine for dozens, at 300
    // friendlies only recast soldiers that moved, or update a slice of soldiers per frame.
    private void Redraw()
    {
        System.Array.Clear(_visible);
        foreach (var s in Soldier.All)
            if (!s.IsEnemy) _map.MarkVisibleCells(s.SimPos, s.Stats.VisionPx, _visible);
        for (int i = 0; i < _visible.Length; i++) { _pixels[i * 2] = 0; _pixels[i * 2 + 1] = _visible[i] ? (byte)0 : FogAlpha; }
        _image.SetData(_w, _h, false, Image.Format.La8, _pixels);
        _texture.Update(_image);
    }
}
