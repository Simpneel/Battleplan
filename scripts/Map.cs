using Godot;
using System.Collections.Generic;

// What a map cell stops, besides walking. "[System.Flags]" means the values can be combined:
// a building is Vision + Bullets (= 3), a tree is only Vision (= 1), open ground is None (= 0).
[System.Flags]
public enum Blocks : byte
{
    None = 0,
    Vision = 1,
    Bullets = 2,
}

// =====================================================================================================
// Map — knows where soldiers can walk, see and shoot.
//
// The 1600 x 1600 px map is divided into a grid of 1 m cells (16 x 16 px, so 100 x 100 cells). At startup
// every object under Map/Obstacles marks the cells it covers:
//   - every obstacle blocks WALKING;
//   - objects in the "blocks_vision" group also block SIGHT;
//   - objects in the "blocks_bullets" group also stop BULLETS.
// Water tiles painted on Ground block walking too.
//
// Other scripts then ask the Map questions:
//   IsWalkable(point)              can a soldier stand here?
//   FindPath(from, to)             a list of points to walk around obstacles (Godot's AStarGrid2D does the work)
//   HasLineOfSight(a, b)           can someone at a see b?
//   Raycast(a, b, ...)             where does a straight line from a to b first hit something?
//   CoverModifier(target, shooter) how much cover does the target have against that shooter?
//   MarkVisibleCells(...)          which cells can a soldier see? (used by the fog of war)
// =====================================================================================================
public partial class Map : Node2D
{
    public const int CellPx = 16; // 1 metre

    [Export] public Vector2I SizeCells = new Vector2I(100, 100);

    // Godot's built-in pathfinding grid. It also remembers which cells are "solid" (can't be walked on).
    private readonly AStarGrid2D _walkGrid = new AStarGrid2D();

    // For every cell: what it blocks besides walking. Cell (x, y) is stored at index y * SizeCells.X + x.
    private Blocks[] _cellBlocks;

    // Sprite pictures already loaded for checking their see-through pixels (one per picture, reused).
    private readonly Dictionary<Texture2D, Image> _spriteImages = new Dictionary<Texture2D, Image>();

    public override void _Ready()
    {
        _walkGrid.Region = new Rect2I(Vector2I.Zero, SizeCells);
        _walkGrid.CellSize = new Vector2(CellPx, CellPx);
        _walkGrid.Offset = _walkGrid.CellSize / 2; // path points are the centres of cells
        _walkGrid.DiagonalMode = AStarGrid2D.DiagonalModeEnum.OnlyIfNoObstacles; // no cutting corners
        _walkGrid.Update();
        _cellBlocks = new Blocks[SizeCells.X * SizeCells.Y];

        foreach (Node node in GetNode("Obstacles").GetChildren())
        {
            if (node is ColorRect || node is Sprite2D)
            {
                AddObstacle((CanvasItem)node);
            }
        }

        // Water tiles can't be walked on. In tiles.png the water tile is the 4th tile: atlas position (3, 0).
        TileMapLayer ground = GetNode<TileMapLayer>("../Ground");
        int cellsPerTile = ground.TileSet.TileSize.X / CellPx; // a 64 px tile is 4 x 4 cells
        foreach (Vector2I tile in ground.GetUsedCellsById(0, new Vector2I(3, 0)))
        {
            Rect2I tileCells = new Rect2I(tile * cellsPerTile, Vector2I.One * cellsPerTile);
            _walkGrid.FillSolidRegion(tileCells.Intersection(_walkGrid.Region));
        }
    }

    // ---- Building the grid from the obstacles ----

    // Marks the cells an obstacle really covers. We test 16 points inside each cell (a 4 x 4 pattern); if at
    // least 7 of them land on the object, the cell is blocked. For a sprite, a point counts only if the pixel
    // there is at least half opaque — so the empty corners around a round tree, or a boulder's faint shadow,
    // don't block anything. That way soldiers standing right in front of cover aren't treated as inside it.
    private void AddObstacle(CanvasItem obstacle)
    {
        // Work out the obstacle's rectangle on the map, and (for sprites) what we need to check its pixels.
        Rect2 areaOnMap;
        ColorRect block = obstacle as ColorRect;
        Sprite2D sprite = obstacle as Sprite2D;
        Image picture = null;
        Transform2D mapToSprite = Transform2D.Identity;
        Rect2 spriteRect = new Rect2();

        if (block != null)
        {
            areaOnMap = block.GetGlobalRect();
        }
        else
        {
            spriteRect = sprite.GetRect();
            areaOnMap = sprite.GlobalTransform * spriteRect;
            mapToSprite = sprite.GlobalTransform.AffineInverse(); // turns a map point into a sprite-local point
            picture = GetSpriteImage(sprite.Texture);
        }

        // What this obstacle blocks besides walking, from its groups (set in the editor's Node > Groups tab).
        Blocks blocks = Blocks.None;
        if (obstacle.IsInGroup("blocks_vision")) blocks |= Blocks.Vision;
        if (obstacle.IsInGroup("blocks_bullets")) blocks |= Blocks.Bullets;

        // Every cell the rectangle touches, limited to the map.
        Vector2I firstCell = (Vector2I)(areaOnMap.Position / CellPx).Floor();
        Vector2I pastLastCell = (Vector2I)(areaOnMap.End / CellPx).Ceil();
        Rect2I cells = new Rect2I(firstCell, pastLastCell - firstCell).Intersection(_walkGrid.Region);

        int cellsMarked = 0;
        for (int y = cells.Position.Y; y < cells.End.Y; y++)
        {
            for (int x = cells.Position.X; x < cells.End.X; x++)
            {
                int pointsOnObject = 0;
                for (int sampleY = 0; sampleY < 4; sampleY++)
                {
                    for (int sampleX = 0; sampleX < 4; sampleX++)
                    {
                        Vector2 samplePoint = new Vector2(x * CellPx + 2 + sampleX * 4, y * CellPx + 2 + sampleY * 4);
                        bool onObject;
                        if (block != null) onObject = areaOnMap.HasPoint(samplePoint);
                        else onObject = SpritePixelIsSolid(picture, mapToSprite, spriteRect, samplePoint);
                        if (onObject) pointsOnObject++;
                    }
                }
                if (pointsOnObject < 7) continue;

                MarkCell(new Vector2I(x, y), blocks);
                cellsMarked++;
            }
        }

        // An object thinner than half a cell would mark nothing, so it blocks the cell under its centre instead.
        if (cellsMarked == 0)
        {
            MarkCell((Vector2I)(areaOnMap.GetCenter() / CellPx).Floor(), blocks);
        }
    }

    private Image GetSpriteImage(Texture2D texture)
    {
        if (!_spriteImages.ContainsKey(texture))
        {
            Image image = texture.GetImage();
            if (image.IsCompressed()) image.Decompress();
            _spriteImages[texture] = image;
        }
        return _spriteImages[texture];
    }

    // Is the sprite's pixel at this map point at least half opaque?
    private static bool SpritePixelIsSolid(Image picture, Transform2D mapToSprite, Rect2 spriteRect, Vector2 mapPoint)
    {
        Vector2 pixel = mapToSprite * mapPoint - spriteRect.Position; // position inside the picture
        if (pixel.X < 0 || pixel.Y < 0) return false;
        if (pixel.X >= picture.GetWidth() || pixel.Y >= picture.GetHeight()) return false;
        return picture.GetPixel((int)pixel.X, (int)pixel.Y).A >= 0.5f;
    }

    private void MarkCell(Vector2I cell, Blocks blocks)
    {
        if (!_walkGrid.IsInBoundsv(cell)) return;
        _walkGrid.SetPointSolid(cell);                          // can't walk here
        _cellBlocks[cell.Y * SizeCells.X + cell.X] |= blocks;   // add what else it blocks
    }

    // ---- Questions other scripts ask ----

    public bool IsWalkable(Vector2 point)
    {
        Vector2I cell = (Vector2I)(point / CellPx).Floor();
        return _walkGrid.IsInBoundsv(cell) && !_walkGrid.IsPointSolid(cell);
    }

    // Does the cell under 'point' block any of 'what'? For example CellBlocks(p, Blocks.Bullets).
    public bool CellBlocks(Vector2 point, Blocks what)
    {
        Vector2I cell = (Vector2I)(point / CellPx).Floor();
        if (!_walkGrid.IsInBoundsv(cell)) return false;
        return (_cellBlocks[cell.Y * SizeCells.X + cell.X] & what) != 0;
    }

    // The GDD's "position modifier": how much less likely a shot is to hit a soldier at 'target' takes from a shooter at 'shooter'.
    //   FullCover  (0.25) = something that stops bullets, e.g. a boulder, is right next to the target
    //   LightCover (0.5)  = something that only blocks sight, e.g. a tree, is right next to the target
    //   1                 = open ground
    // The numbers come from data/battle_rules.tres.
    // "Right next to" means within CoverReachMeters (2.5 m) of the target AND on the shooter's side (within 60 degrees of
    // the direction to the shooter). Cover exactly on the line of fire stops the shot completely instead —
    // Combat.cs checks that separately with Raycast.
    public float CoverModifier(Vector2 target, Vector2 shooter)
    {
        Vector2 directionToShooter = (shooter - target).Normalized();
        Vector2I targetCell = (Vector2I)(target / CellPx).Floor();
        BattleRules rules = BattleRules.Current;
        float reachSquared = rules.CoverReachPx * rules.CoverReachPx;
        float bestModifier = 1f;

        // Look at the 5 x 5 cells around the target.
        for (int dy = -2; dy <= 2; dy++)
        {
            for (int dx = -2; dx <= 2; dx++)
            {
                Vector2I cell = targetCell + new Vector2I(dx, dy);
                if (!_walkGrid.IsInBoundsv(cell)) continue;

                Blocks blocks = _cellBlocks[cell.Y * SizeCells.X + cell.X];
                if (blocks == Blocks.None) continue;

                Vector2 cellCentre = (Vector2)cell * CellPx + _walkGrid.Offset;
                Vector2 toCover = cellCentre - target;
                if (toCover.LengthSquared() > reachSquared) continue; // too far away to count
                // A dot product of two directions is 1 if they point the same way and 0.5 at 60 degrees apart.
                if (toCover.Normalized().Dot(directionToShooter) < 0.5f) continue; // not on the shooter's side

                float modifier = rules.LightCover;
                if ((blocks & Blocks.Bullets) != 0) modifier = rules.FullCover;
                bestModifier = Mathf.Min(bestModifier, modifier);
            }
        }
        return bestModifier;
    }

    // For the fog of war: marks in 'visible' (one true/false per cell) every cell a soldier at 'origin' can see
    // within 'radiusPx'. Rays fan out in a full circle and each stops at the first cell that blocks vision, so
    // buildings, walls and trees cast shadows. The blocking cell itself is marked, so its near side is visible.
    // About 1.5 rays per cell around the edge of the circle, so no cells are missed between rays.
    public void MarkVisibleCells(Vector2 origin, float radiusPx, bool[] visible)
    {
        int rayCount = Mathf.CeilToInt(Mathf.Tau * radiusPx / CellPx * 1.5f);
        for (int i = 0; i < rayCount; i++)
        {
            Vector2 rayEnd = origin + Vector2.FromAngle(Mathf.Tau * i / rayCount) * radiusPx;
            Vector2 unused;
            Raycast(origin, rayEnd, Blocks.Vision, out unused, visible);
        }
    }

    // Can someone at 'a' see 'b'? (No vision-blocking cell on the straight line between them.)
    public bool HasLineOfSight(Vector2 a, Vector2 b)
    {
        Vector2 unused;
        return !Raycast(a, b, Blocks.Vision, out unused);
    }

    // Follows the straight line from 'a' to 'b' cell by cell and stops at the first cell that blocks 'what'.
    //   Returns true  and sets 'hitPoint' to where the line enters that cell, if something is in the way.
    //   Returns false and sets 'hitPoint' to 'b', if the line is clear.
    // Use Blocks.Bullets for "where does this shot stop", Blocks.Vision for "can I see it".
    // If 'visited' is given, every cell the line passes through (including the blocking one) is marked true.
    //
    // Performance: this runs thousands of times a second, so instead of checking many points along the line it
    // jumps straight from one cell border to the next (the "Amanatides-Woo" grid walk):
    //   - 't' measures how far along the line we are: 0 at 'a', 1 at 'b'.
    //   - nextBorderX / nextBorderY: the 't' where the line next crosses a vertical / horizontal cell border.
    //   - tPerCellX / tPerCellY: how much 't' grows to cross one whole cell in that direction.
    //   Each step crosses whichever border comes first, moving into the next cell in that direction.
    public bool Raycast(Vector2 a, Vector2 b, Blocks what, out Vector2 hitPoint, bool[] visited = null)
    {
        Vector2 line = b - a;
        Vector2I cell = (Vector2I)(a / CellPx).Floor();
        Vector2I endCell = (Vector2I)(b / CellPx).Floor();

        // Which way we step through the grid: +1 (right/down), -1 (left/up) or 0 (not moving that way).
        int stepX = System.Math.Sign(line.X);
        int stepY = System.Math.Sign(line.Y);

        float tPerCellX = float.PositiveInfinity;
        float nextBorderX = float.PositiveInfinity;
        if (stepX != 0)
        {
            tPerCellX = CellPx / Mathf.Abs(line.X);
            int borderCellX = cell.X;
            if (stepX > 0) borderCellX = cell.X + 1; // moving right: the border is the cell's right edge
            nextBorderX = (borderCellX * CellPx - a.X) / line.X;
        }

        float tPerCellY = float.PositiveInfinity;
        float nextBorderY = float.PositiveInfinity;
        if (stepY != 0)
        {
            tPerCellY = CellPx / Mathf.Abs(line.Y);
            int borderCellY = cell.Y;
            if (stepY > 0) borderCellY = cell.Y + 1; // moving down: the border is the cell's bottom edge
            nextBorderY = (borderCellY * CellPx - a.Y) / line.Y;
        }

        float t = 0;
        while (true)
        {
            if (_walkGrid.IsInBoundsv(cell))
            {
                int index = cell.Y * SizeCells.X + cell.X;
                if (visited != null) visited[index] = true;
                if ((_cellBlocks[index] & what) != 0)
                {
                    hitPoint = a + line * t;
                    return true;
                }
            }
            if (cell == endCell) break;

            // Cross whichever border comes first.
            if (nextBorderX < nextBorderY)
            {
                t = nextBorderX;
                nextBorderX += tPerCellX;
                cell.X += stepX;
            }
            else
            {
                t = nextBorderY;
                nextBorderY += tPerCellY;
                cell.Y += stepY;
            }
            if (t > 1) break; // gone past 'b'
        }

        hitPoint = b;
        return false;
    }

    // Returns 'point' if a soldier can stand there; otherwise the centre of the closest cell where one can.
    // It searches in growing square rings around the point: first the 8 cells around it, then the 16 around
    // those, and so on, and returns the closest free cell in the first ring that has one.
    public Vector2 NearestWalkable(Vector2 point)
    {
        if (IsWalkable(point)) return point;

        Vector2I centreCell = (Vector2I)(point / CellPx).Floor().Clamp(Vector2.Zero, SizeCells - Vector2I.One);
        int maxRing = Mathf.Max(SizeCells.X, SizeCells.Y);
        for (int ring = 1; ring < maxRing; ring++)
        {
            bool found = false;
            Vector2 best = point;
            for (int dx = -ring; dx <= ring; dx++)
            {
                for (int dy = -ring; dy <= ring; dy++)
                {
                    bool onThisRing = Mathf.Abs(dx) == ring || Mathf.Abs(dy) == ring;
                    if (!onThisRing) continue; // inner cells were checked by smaller rings

                    Vector2I cell = centreCell + new Vector2I(dx, dy);
                    if (!_walkGrid.IsInBoundsv(cell) || _walkGrid.IsPointSolid(cell)) continue;

                    Vector2 cellCentre = (Vector2)cell * CellPx + _walkGrid.Offset;
                    if (!found || cellCentre.DistanceSquaredTo(point) < best.DistanceSquaredTo(point))
                    {
                        best = cellCentre;
                        found = true;
                    }
                }
            }
            if (found) return best;
        }
        return point; // the whole map is blocked (never happens in practice)
    }

    // A walking route from 'from' to 'to' as a list of points (cell centres), not including the starting cell.
    // The last point is exactly 'to' (moved to the nearest free spot if 'to' is inside an obstacle).
    // Godot's AStarGrid2D finds the route. (Measured: fine even with 300 soldiers per side.)
    public Vector2[] FindPath(Vector2 from, Vector2 to)
    {
        from = NearestWalkable(from);
        to = NearestWalkable(to);
        Vector2I fromCell = (Vector2I)(from / CellPx).Floor();
        Vector2I toCell = (Vector2I)(to / CellPx).Floor();

        // 'true' = if 'to' can't be reached, go as close as possible.
        Vector2[] route = _walkGrid.GetPointPath(fromCell, toCell, true);
        if (route.Length == 0) return route;            // no route at all
        if (route.Length == 1) return new Vector2[] { to }; // already in the right cell: just step to 'to'

        // Drop the first point (the cell we're standing in) and end exactly at 'to'.
        Vector2[] path = new Vector2[route.Length - 1];
        System.Array.Copy(route, 1, path, 0, path.Length);
        path[path.Length - 1] = to;
        return path;
    }
}
