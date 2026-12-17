using Godot;
using System.Collections.Generic;

// =====================================================================================================
// CoverSearch — finds good places for AI soldiers to stand. Static helpers, used by SquadBrain.cs (firing
// spots for Hold and Ambush) and SoldierTree.cs (stepping to a spot with a clear shot).
//
// "Good" means: a walkable cell that Map.CoverModifier says is well covered against the expected shooter.
// Lower modifier = better cover (0.25 full cover, 0.5 light cover, 1 open ground).
//
// Performance: each candidate cell costs one CoverModifier call (25 cells each). Squads search once when
// an order starts, and a soldier repositioning searches at most once every 1.5 s, so the cost is small.
// =====================================================================================================
public static class CoverSearch
{
    private const float MinSpacingPx = 24f; // chosen spots are at least 1.5 m apart

    // The best cover cell within 'radiusPx' of 'centre' against a shooter at 'shooterPoint', not within
    // 1.5 m of any spot already in 'taken'. Ties go to the cell closest to 'centre'.
    // Returns the nearest walkable point to 'centre' if nothing better exists.
    public static Vector2 FindHoldSpot(Map map, Vector2 centre, float radiusPx, Vector2 shooterPoint, List<Vector2> taken)
    {
        Vector2 best = map.NearestWalkable(centre);
        float bestScore = float.MaxValue;
        int radiusCells = Mathf.CeilToInt(radiusPx / Map.CellPx);
        Vector2I centreCell = (Vector2I)(centre / Map.CellPx).Floor();

        for (int dy = -radiusCells; dy <= radiusCells; dy++)
        {
            for (int dx = -radiusCells; dx <= radiusCells; dx++)
            {
                Vector2 point = (Vector2)(centreCell + new Vector2I(dx, dy)) * Map.CellPx + new Vector2(Map.CellPx / 2f, Map.CellPx / 2f);
                float distance = point.DistanceTo(centre);
                if (distance > radiusPx) continue;
                if (!map.IsWalkable(point) || IsTaken(point, taken)) continue;

                // Cover matters most; distance from the middle only breaks ties.
                float score = map.CoverModifier(point, shooterPoint) + distance / (radiusPx * 100f);
                if (score < bestScore)
                {
                    bestScore = score;
                    best = point;
                }
            }
        }
        return best;
    }

    // A cell within 'searchPx' of 'from' that is inside weapon range of 'targetPos' with no bullet-stopping
    // cover on the line to it, preferring well-covered cells, then close ones. Returns false if there is none.
    public static bool FindFiringSpot(Map map, Vector2 from, Vector2 targetPos, float searchPx, float rangePx, out Vector2 spot)
    {
        spot = from;
        bool found = false;
        float bestScore = float.MaxValue;
        int radiusCells = Mathf.CeilToInt(searchPx / Map.CellPx);
        Vector2I fromCell = (Vector2I)(from / Map.CellPx).Floor();
        Vector2 unused;

        for (int dy = -radiusCells; dy <= radiusCells; dy++)
        {
            for (int dx = -radiusCells; dx <= radiusCells; dx++)
            {
                Vector2 point = (Vector2)(fromCell + new Vector2I(dx, dy)) * Map.CellPx + new Vector2(Map.CellPx / 2f, Map.CellPx / 2f);
                float distance = point.DistanceTo(from);
                if (distance > searchPx || !map.IsWalkable(point)) continue;
                if (point.DistanceTo(targetPos) > rangePx) continue;
                if (map.Raycast(point, targetPos, Blocks.Bullets, out unused)) continue; // no clear shot from here

                float score = map.CoverModifier(point, targetPos) + distance / (searchPx * 100f);
                if (score < bestScore)
                {
                    bestScore = score;
                    spot = point;
                    found = true;
                }
            }
        }
        return found;
    }

    // Overwatch (machine guns): a walkable cell within 'searchPx' of 'from' that is in weapon range of
    // 'enemyPos' and has the longest clear lane toward it (how far the line of fire runs before bullet-stopping
    // cover). Prefers long lanes, then short walks. Returns false if no cell is in range.
    public static bool FindOverwatchSpot(Map map, Vector2 from, Vector2 enemyPos, float searchPx, float rangePx, out Vector2 spot)
    {
        spot = from;
        bool found = false;
        float bestScore = float.MinValue;
        int radiusCells = Mathf.CeilToInt(searchPx / Map.CellPx);
        Vector2I fromCell = (Vector2I)(from / Map.CellPx).Floor();
        Vector2 hit;

        for (int dy = -radiusCells; dy <= radiusCells; dy++)
        {
            for (int dx = -radiusCells; dx <= radiusCells; dx++)
            {
                Vector2 point = (Vector2)(fromCell + new Vector2I(dx, dy)) * Map.CellPx + new Vector2(Map.CellPx / 2f, Map.CellPx / 2f);
                float distance = point.DistanceTo(from);
                if (distance > searchPx || !map.IsWalkable(point)) continue;
                float rangeToEnemy = point.DistanceTo(enemyPos);
                if (rangeToEnemy > rangePx) continue;

                // Lane = distance to the first bullet-stopping cover on the line, or all the way if none.
                float lane = rangeToEnemy;
                if (map.Raycast(point, enemyPos, Blocks.Bullets, out hit)) lane = hit.DistanceTo(point);

                float score = lane - distance * 0.5f;
                if (score > bestScore)
                {
                    bestScore = score;
                    spot = point;
                    found = true;
                }
            }
        }
        return found;
    }

    private static bool IsTaken(Vector2 point, List<Vector2> taken)
    {
        foreach (Vector2 other in taken)
        {
            if (other.DistanceTo(point) < MinSpacingPx) return true;
        }
        return false;
    }
}
