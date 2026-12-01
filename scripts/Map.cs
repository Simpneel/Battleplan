using Godot;

// Movement and vision grid over the map: 1 cell = 16 px = 1 m.
// Every ColorRect or Sprite2D under "Obstacles" blocks movement; those in the "blocks_vision" group also block sight.
public partial class Map : Node2D
{
    public const int CellPx = 16;
    public const string BlocksVisionGroup = "blocks_vision";
    [Export] public Vector2I SizeCells = new(100, 100);

    private readonly AStarGrid2D _grid = new();
    private bool[] _blocksVision = null!;

    public override void _Ready()
    {
        _grid.Region = new Rect2I(Vector2I.Zero, SizeCells);
        _grid.CellSize = new Vector2(CellPx, CellPx);
        _grid.Offset = _grid.CellSize / 2; // path points at cell centres
        _grid.DiagonalMode = AStarGrid2D.DiagonalModeEnum.OnlyIfNoObstacles;
        _grid.Update();
        _blocksVision = new bool[SizeCells.X * SizeCells.Y];

        foreach (var node in GetNode("Obstacles").GetChildren())
        {
            Rect2 rect;
            if (node is ColorRect r) rect = r.GetGlobalRect();
            else if (node is Sprite2D s) rect = s.GlobalTransform * s.GetRect();
            else continue;
            var from = (Vector2I)(rect.Position / CellPx).Floor();
            var to = (Vector2I)(rect.End / CellPx).Ceil();
            var cells = new Rect2I(from, to - from).Intersection(_grid.Region);
            _grid.FillSolidRegion(cells);
            if (!node.IsInGroup(BlocksVisionGroup)) continue;
            for (int y = cells.Position.Y; y < cells.End.Y; y++)
                for (int x = cells.Position.X; x < cells.End.X; x++)
                    _blocksVision[y * SizeCells.X + x] = true;
        }

        // Water tiles (atlas 3,0 in tiles.png) are impassable.
        var ground = GetNode<TileMapLayer>("../Ground");
        int cellsPerTile = ground.TileSet.TileSize.X / CellPx;
        foreach (var tile in ground.GetUsedCellsById(0, new Vector2I(3, 0)))
            _grid.FillSolidRegion(new Rect2I(tile * cellsPerTile, Vector2I.One * cellsPerTile).Intersection(_grid.Region));
    }

    public bool IsWalkable(Vector2 p)
    {
        var cell = (Vector2I)(p / CellPx).Floor();
        return _grid.IsInBoundsv(cell) && !_grid.IsPointSolid(cell);
    }

    // True if no vision-blocking cell lies on the straight line between a and b.
    // shortcut: samples every quarter cell, so a line can slip through a blocker's exact corner; use a grid DDA if that shows.
    public bool HasLineOfSight(Vector2 a, Vector2 b)
    {
        int steps = Mathf.CeilToInt(a.DistanceTo(b) / (CellPx / 4f));
        for (int i = 0; i <= steps; i++)
        {
            var cell = (Vector2I)(a.Lerp(b, steps == 0 ? 0 : (float)i / steps) / CellPx).Floor();
            if (_grid.IsInBoundsv(cell) && _blocksVision[cell.Y * SizeCells.X + cell.X]) return false;
        }
        return true;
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
