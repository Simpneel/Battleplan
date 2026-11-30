using Godot;

// Pathfinding grid over the map: 1 cell = 16 px = 1 m. ColorRect children of "Obstacles" block movement.
public partial class Map : Node2D
{
    public const int CellPx = 16;
    [Export] public Vector2I SizeCells = new(100, 100);

    private readonly AStarGrid2D _grid = new();

    public override void _Ready()
    {
        _grid.Region = new Rect2I(Vector2I.Zero, SizeCells);
        _grid.CellSize = new Vector2(CellPx, CellPx);
        _grid.Offset = _grid.CellSize / 2; // path points at cell centres
        _grid.DiagonalMode = AStarGrid2D.DiagonalModeEnum.OnlyIfNoObstacles;
        _grid.Update();

        foreach (var node in GetNode("Obstacles").GetChildren())
        {
            if (node is not ColorRect r) continue;
            var rect = r.GetGlobalRect();
            var from = (Vector2I)(rect.Position / CellPx).Floor();
            var to = (Vector2I)(rect.End / CellPx).Ceil();
            _grid.FillSolidRegion(new Rect2I(from, to - from).Intersection(_grid.Region));
        }
    }

    public bool IsWalkable(Vector2 p)
    {
        var cell = (Vector2I)(p / CellPx).Floor();
        return _grid.IsInBoundsv(cell) && !_grid.IsPointSolid(cell);
    }

    // Returns p if walkable, else the centre of a nearby walkable cell.
    public Vector2 NearestWalkable(Vector2 p)
    {
        if (IsWalkable(p)) return p;
        var c = (Vector2I)(p / CellPx).Floor().Clamp(Vector2.Zero, SizeCells - Vector2I.One);
        for (int r = 1; r < Mathf.Max(SizeCells.X, SizeCells.Y); r++)
            for (int dx = -r; dx <= r; dx++)
                for (int dy = -r; dy <= r; dy++)
                {
                    if (Mathf.Abs(dx) != r && Mathf.Abs(dy) != r) continue; // only the ring at distance r
                    var n = c + new Vector2I(dx, dy);
                    if (_grid.IsInBoundsv(n) && !_grid.IsPointSolid(n)) return (Vector2)n * CellPx + _grid.Offset;
                }
        return p;
    }

    // Path of points from 'from' to 'to', excluding the start cell; ends exactly at 'to' (snapped if blocked).
    // shortcut: one A* per soldier per order; at 100+ soldiers, spread path requests over several frames.
    public Vector2[] FindPath(Vector2 from, Vector2 to)
    {
        from = NearestWalkable(from);
        to = NearestWalkable(to);
        var cells = _grid.GetPointPath((Vector2I)(from / CellPx).Floor(), (Vector2I)(to / CellPx).Floor(), true);
        if (cells.Length == 0) return cells;
        var path = cells[1..];
        if (path.Length == 0) return new[] { to };
        path[^1] = to;
        return path;
    }
}
