using Godot;

// What a map cell stops besides movement.
[System.Flags]
public enum Blocks : byte { None = 0, Vision = 1, Bullets = 2 }

// Movement, vision and bullet grid over the map: 1 cell = 16 px = 1 m.
// Every ColorRect or Sprite2D under "Obstacles" blocks movement. Those in the "blocks_vision" group
// also block sight; those in the "blocks_bullets" group also stop bullets.
public partial class Map : Node2D
{
    public const int CellPx = 16;
    [Export] public Vector2I SizeCells = new(100, 100);

    private readonly AStarGrid2D _grid = new();
    private Blocks[] _blocks = null!;

    public override void _Ready()
    {
        _grid.Region = new Rect2I(Vector2I.Zero, SizeCells);
        _grid.CellSize = new Vector2(CellPx, CellPx);
        _grid.Offset = _grid.CellSize / 2; // path points at cell centres
        _grid.DiagonalMode = AStarGrid2D.DiagonalModeEnum.OnlyIfNoObstacles;
        _grid.Update();
        _blocks = new Blocks[SizeCells.X * SizeCells.Y];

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
            var flags = (node.IsInGroup("blocks_vision") ? Blocks.Vision : 0) | (node.IsInGroup("blocks_bullets") ? Blocks.Bullets : 0);
            if (flags == Blocks.None) continue;
            for (int y = cells.Position.Y; y < cells.End.Y; y++)
                for (int x = cells.Position.X; x < cells.End.X; x++)
                    _blocks[y * SizeCells.X + x] |= flags;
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

    // True if the cell under p has any of 'mask' (e.g. "is this spot inside something that stops bullets").
    public bool CellBlocks(Vector2 p, Blocks mask)
    {
        var cell = (Vector2I)(p / CellPx).Floor();
        return _grid.IsInBoundsv(cell) && (_blocks[cell.Y * SizeCells.X + cell.X] & mask) != 0;
    }

    // GDD position modifier for a soldier at 'target' shot at from 'shooter': cover within ~2.5 m of the target,
    // roughly toward the shooter (within 60 degrees). Bullet-stopping cover is full cover (0.25), vision-only
    // cover such as trees is light cover (0.5), otherwise open ground (1). Cover exactly on the line of fire
    // stops the shot entirely instead (see Raycast).
    public float CoverModifier(Vector2 target, Vector2 shooter)
    {
        var toShooter = (shooter - target).Normalized();
        var c = (Vector2I)(target / CellPx).Floor();
        float best = 1f;
        for (int dy = -2; dy <= 2; dy++)
            for (int dx = -2; dx <= 2; dx++)
            {
                var n = c + new Vector2I(dx, dy);
                if (!_grid.IsInBoundsv(n)) continue;
                var flags = _blocks[n.Y * SizeCells.X + n.X];
                if (flags == Blocks.None) continue;
                var toCover = (Vector2)n * CellPx + _grid.Offset - target;
                if (toCover.LengthSquared() > 40 * 40 || toCover.Normalized().Dot(toShooter) < 0.5f) continue;
                best = Mathf.Min(best, (flags & Blocks.Bullets) != 0 ? 0.25f : 0.5f);
            }
        return best;
    }

    // Marks in 'visible' (one bool per cell) every cell a soldier at 'origin' can see within radiusPx:
    // rays fan out to the circle's edge and stop at the first vision-blocking cell, so buildings, walls and
    // trees cast shadows. The blocking cell itself is marked, so its near face stays visible.
    public void MarkVisibleCells(Vector2 origin, float radiusPx, bool[] visible)
    {
        int rays = Mathf.CeilToInt(Mathf.Tau * radiusPx / CellPx * 1.5f); // ~1.5 rays per edge cell: no gaps
        for (int i = 0; i < rays; i++)
            Raycast(origin, origin + Vector2.FromAngle(Mathf.Tau * i / rays) * radiusPx, Blocks.Vision, out _, visible);
    }

    // True if no vision-blocking cell lies on the straight line between a and b.
    public bool HasLineOfSight(Vector2 a, Vector2 b) => !Raycast(a, b, Blocks.Vision, out _);

    // Walks every grid cell the segment a -> b passes through, in order (Amanatides-Woo grid traversal).
    // Returns true and the entry point into the first cell that has any of 'mask', or false and hit = b.
    // Use Blocks.Bullets for "where does this shot stop", Blocks.Vision for line of sight.
    // If 'visited' is given, every cell the ray reaches (including the blocking one) is marked true in it.
    public bool Raycast(Vector2 a, Vector2 b, Blocks mask, out Vector2 hit, bool[]? visited = null)
    {
        var dir = b - a;
        var cell = (Vector2I)(a / CellPx).Floor();
        var end = (Vector2I)(b / CellPx).Floor();
        int stepX = System.Math.Sign(dir.X), stepY = System.Math.Sign(dir.Y);
        // t runs 0..1 along the segment; tMax is where the next cell border is crossed, tDelta the t per cell.
        float tDeltaX = stepX != 0 ? CellPx / Mathf.Abs(dir.X) : float.PositiveInfinity;
        float tDeltaY = stepY != 0 ? CellPx / Mathf.Abs(dir.Y) : float.PositiveInfinity;
        float tMaxX = stepX != 0 ? ((cell.X + (stepX > 0 ? 1 : 0)) * CellPx - a.X) / dir.X : float.PositiveInfinity;
        float tMaxY = stepY != 0 ? ((cell.Y + (stepY > 0 ? 1 : 0)) * CellPx - a.Y) / dir.Y : float.PositiveInfinity;
        float t = 0;
        while (true)
        {
            if (_grid.IsInBoundsv(cell))
            {
                int idx = cell.Y * SizeCells.X + cell.X;
                if (visited != null) visited[idx] = true;
                if ((_blocks[idx] & mask) != 0)
                {
                    hit = a + dir * t;
                    return true;
                }
            }
            if (cell == end) break;
            if (tMaxX < tMaxY) { t = tMaxX; tMaxX += tDeltaX; cell.X += stepX; }
            else { t = tMaxY; tMaxY += tDeltaY; cell.Y += stepY; }
            if (t > 1) break;
        }
        hit = b;
        return false;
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
