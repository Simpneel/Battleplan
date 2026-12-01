using Godot;
using System.Collections.Generic;

// =====================================================================================================
// Fog — the player's fog of war: darkens every part of the map none of your soldiers can see.
//
// Each soldier sees a circle (its vision range) minus the shadows behind buildings, walls and trees.
// The picture is a tiny 100 x 100 pixel image (one pixel per metre) stretched over the whole map, with
// smooth filtering so the edges look soft. It's redrawn 5 times a second.
//
// (Which ENEMIES are visible is decided in Combat.cs with exact lines of sight. This file only draws
// the dark overlay.) It keeps updating while the battle is paused, so planning shows what you can see.
//
// Performance: casting a soldier's view takes ~190 rays, which is slow if 300 soldiers do it 5 times a
// second. But what a soldier sees only depends on which 1 m cell it stands in and how far it can see,
// so each view is worked out once (from the cell's centre) and saved:
//   - soldiers standing in the same cell share one saved view,
//   - soldiers standing still cost nothing,
//   - at most 24 new views are worked out per redraw; a soldier whose new view isn't ready yet shows its
//     previous view for a moment.
// =====================================================================================================
public partial class Fog : Sprite2D
{
    private const float RedrawEverySeconds = 0.2f;
    private const byte FogDarkness = 140;      // 0 = invisible fog, 255 = black
    private const int MaxNewViewsPerRedraw = 24;

    private Map _map;
    private int _width, _height;               // in cells (100 x 100)
    private Image _image;
    private ImageTexture _texture;
    private byte[] _pixels;                    // 2 bytes per pixel: grey value, then darkness (alpha)
    private bool[] _visibleNow;                // one per cell: can any soldier see it?
    private bool[] _castScratch;               // working space for working out one view
    private float _timeUntilRedraw;

    public double LastRedrawMs;                // how long the last redraw took (the stress test reads this)

    // Saved views. The key is a number made from the cell and the vision range: cellIndex * 1000 + range.
    // The value is the list of cell indices visible from there.
    private readonly Dictionary<long, int[]> _savedViews = new Dictionary<long, int[]>();
    private readonly Dictionary<Soldier, long> _lastViewOf = new Dictionary<Soldier, long>(); // what each soldier showed last time
    private readonly HashSet<long> _viewsInUse = new HashSet<long>();
    private readonly List<int> _cellList = new List<int>();

    public override void _Ready()
    {
        _map = GetNode<Map>("../Map");
        _width = _map.SizeCells.X;
        _height = _map.SizeCells.Y;
        _pixels = new byte[_width * _height * 2];
        _visibleNow = new bool[_width * _height];
        _castScratch = new bool[_width * _height];

        _image = Image.CreateEmpty(_width, _height, false, Image.Format.La8);
        _texture = ImageTexture.CreateFromImage(_image);
        Texture = _texture;
        Centered = false;
        Scale = new Vector2(Map.CellPx, Map.CellPx);  // stretch each pixel over one 16 x 16 px cell
        TextureFilter = TextureFilterEnum.Linear;     // smooth edges
        Redraw();
    }

    public override void _Process(double delta)
    {
        _timeUntilRedraw -= (float)delta;
        if (_timeUntilRedraw > 0) return;
        _timeUntilRedraw = RedrawEverySeconds;
        Redraw();
    }

    private void Redraw()
    {
        long startTime = System.Diagnostics.Stopwatch.GetTimestamp();

        System.Array.Clear(_visibleNow);
        _viewsInUse.Clear();
        int newViewsLeft = MaxNewViewsPerRedraw;

        foreach (Soldier soldier in Soldier.All)
        {
            if (soldier.IsEnemy) continue; // only your own soldiers clear the fog

            Vector2I cell = (Vector2I)(soldier.SimPos / Map.CellPx).Floor();
            int visionCells = Mathf.RoundToInt(soldier.Stats.VisionPx / Map.CellPx);
            long viewKey = (long)(cell.Y * _width + cell.X) * 1000 + visionCells;

            if (!_savedViews.ContainsKey(viewKey))
            {
                // This view hasn't been worked out yet.
                bool hasPreviousView = _lastViewOf.ContainsKey(soldier) && _savedViews.ContainsKey(_lastViewOf[soldier]);
                if (newViewsLeft > 0 || !hasPreviousView) // a soldier with no view at all always gets one
                {
                    _savedViews[viewKey] = CastView(cell, visionCells);
                    newViewsLeft--;
                }
                else
                {
                    viewKey = _lastViewOf[soldier]; // out of budget: keep showing the previous view for now
                }
            }

            _lastViewOf[soldier] = viewKey;
            _viewsInUse.Add(viewKey);
            foreach (int visibleCell in _savedViews[viewKey])
            {
                _visibleNow[visibleCell] = true;
            }
        }

        ForgetUnusedViews();

        // Turn "visible or not" into fog pixels: visible cells are clear, the rest are dark.
        for (int i = 0; i < _visibleNow.Length; i++)
        {
            _pixels[i * 2] = 0; // black
            if (_visibleNow[i]) _pixels[i * 2 + 1] = 0;
            else _pixels[i * 2 + 1] = FogDarkness;
        }
        _image.SetData(_width, _height, false, Image.Format.La8, _pixels);
        _texture.Update(_image);

        LastRedrawMs = System.Diagnostics.Stopwatch.GetElapsedTime(startTime).TotalMilliseconds;
    }

    // Drop saved views nobody is using any more, and soldiers that have died, so memory doesn't keep growing.
    private void ForgetUnusedViews()
    {
        foreach (long key in new List<long>(_savedViews.Keys))
        {
            if (!_viewsInUse.Contains(key)) _savedViews.Remove(key);
        }
        foreach (Soldier soldier in new List<Soldier>(_lastViewOf.Keys))
        {
            if (!IsInstanceValid(soldier) || soldier.Dead) _lastViewOf.Remove(soldier);
        }
    }

    // Works out what can be seen from the centre of 'cell' and returns the list of visible cell indices.
    private int[] CastView(Vector2I cell, int visionCells)
    {
        Vector2 cellCentre = (Vector2)cell * Map.CellPx + new Vector2(Map.CellPx / 2f, Map.CellPx / 2f);
        _map.MarkVisibleCells(cellCentre, visionCells * Map.CellPx, _castScratch);

        // Collect the marked cells (only the square around the circle can be marked), clearing them as we go
        // so the scratch grid is clean for the next view.
        _cellList.Clear();
        int top = Mathf.Max(0, cell.Y - visionCells - 1);
        int bottom = Mathf.Min(_height - 1, cell.Y + visionCells + 1);
        int left = Mathf.Max(0, cell.X - visionCells - 1);
        int right = Mathf.Min(_width - 1, cell.X + visionCells + 1);
        for (int y = top; y <= bottom; y++)
        {
            for (int x = left; x <= right; x++)
            {
                int index = y * _width + x;
                if (!_castScratch[index]) continue;
                _cellList.Add(index);
                _castScratch[index] = false;
            }
        }
        return _cellList.ToArray();
    }
}
