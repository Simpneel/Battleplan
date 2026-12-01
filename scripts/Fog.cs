using Godot;
using System.Collections.Generic;

// Player's fog of war: the map is darkened except where some friendly soldier can see. Each soldier's view
// is its vision circle minus the shadows cast by vision-blocking objects (buildings, walls, trees).
// A 1-pixel-per-metre texture, stretched over the map with smooth filtering for soft edges.
// Which enemies are shown is decided in Combat with exact line of sight; this overlay is the picture of it.
// Keeps updating while the battle is paused (process_mode Always), so planning shows what your soldiers see.
//
// Performance: a view only depends on the 1 m cell a soldier stands in and its vision range, so views are cast
// from the cell centre once and cached per (cell, range). Soldiers sharing a cell share a view, stationary
// soldiers cost nothing, and at most MaxCastsPerRedraw new views are cast per redraw; a soldier whose new view
// isn't cast yet keeps showing its previous one for a moment.
public partial class Fog : Sprite2D
{
    private const float UpdateEvery = 0.2f;
    private const byte FogAlpha = 140;
    private const int MaxCastsPerRedraw = 24;

    private Image _image = null!;
    private ImageTexture _texture = null!;
    private byte[] _pixels = null!;
    private bool[] _visible = null!, _scratch = null!;
    private Map _map = null!;
    private int _w, _h;
    private float _timer;
    public double LastRedrawMs; // read by the stress test

    private readonly Dictionary<long, int[]> _views = new();      // (cell, vision range) -> visible cell indices
    private readonly Dictionary<Soldier, long> _lastView = new(); // view each soldier showed last redraw
    private readonly HashSet<long> _used = new();
    private readonly List<int> _cells = new();

    public override void _Ready()
    {
        var map = _map = GetNode<Map>("../Map");
        _w = map.SizeCells.X;
        _h = map.SizeCells.Y;
        _pixels = new byte[_w * _h * 2];
        _visible = new bool[_w * _h];
        _scratch = new bool[_w * _h];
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

    private void Redraw()
    {
        long start = System.Diagnostics.Stopwatch.GetTimestamp();
        System.Array.Clear(_visible);
        _used.Clear();
        int budget = MaxCastsPerRedraw;
        foreach (var s in Soldier.All)
        {
            if (s.IsEnemy) continue;
            var cell = (Vector2I)(s.SimPos / Map.CellPx).Floor();
            int radiusCells = Mathf.RoundToInt(s.Stats.VisionPx / Map.CellPx);
            long key = ((long)(cell.Y * _w + cell.X) << 8) | (uint)radiusCells;
            if (!_views.ContainsKey(key))
            {
                bool hasOld = _lastView.TryGetValue(s, out long old) && _views.ContainsKey(old);
                if (budget > 0 || !hasOld) // never leave a soldier without any view
                {
                    _views[key] = Cast(cell, radiusCells);
                    budget--;
                }
                else key = old; // over budget: show the previous view until its turn comes
            }
            _lastView[s] = key;
            _used.Add(key);
            foreach (int i in _views[key]) _visible[i] = true;
        }
        // Forget views nobody uses any more, and soldiers that died.
        foreach (var k in new List<long>(_views.Keys)) if (!_used.Contains(k)) _views.Remove(k);
        foreach (var s in new List<Soldier>(_lastView.Keys)) if (!IsInstanceValid(s) || s.Dead) _lastView.Remove(s);

        for (int i = 0; i < _visible.Length; i++) { _pixels[i * 2] = 0; _pixels[i * 2 + 1] = _visible[i] ? (byte)0 : FogAlpha; }
        _image.SetData(_w, _h, false, Image.Format.La8, _pixels);
        _texture.Update(_image);
        LastRedrawMs = System.Diagnostics.Stopwatch.GetElapsedTime(start).TotalMilliseconds;
    }

    // Casts the view from the centre of 'cell' and returns the visible cell indices.
    private int[] Cast(Vector2I cell, int radiusCells)
    {
        var origin = (Vector2)cell * Map.CellPx + new Vector2(Map.CellPx / 2f, Map.CellPx / 2f);
        _map.MarkVisibleCells(origin, radiusCells * Map.CellPx, _scratch);
        _cells.Clear();
        for (int y = Mathf.Max(0, cell.Y - radiusCells - 1); y <= Mathf.Min(_h - 1, cell.Y + radiusCells + 1); y++)
            for (int x = Mathf.Max(0, cell.X - radiusCells - 1); x <= Mathf.Min(_w - 1, cell.X + radiusCells + 1); x++)
            {
                int i = y * _w + x;
                if (!_scratch[i]) continue;
                _cells.Add(i);
                _scratch[i] = false; // leave the scratch grid clean for the next cast
            }
        return _cells.ToArray();
    }
}
