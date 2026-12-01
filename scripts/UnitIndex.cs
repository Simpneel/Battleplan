using Godot;
using System.Collections.Generic;

// =====================================================================================================
// UnitIndex — a fast way to answer "which soldiers are near this point?".
//
// Main.cs rebuilds it at the start of every tick (Snapshot). Spacing, targeting, spotting and the capture
// zone then ask it questions with Near(...) instead of checking every soldier on the map.
//
// What it stores: a copy of each soldier's position, "is walking" and "is enemy" in plain arrays, where
// index i means the same soldier in every array (Units[i], Pos[i], Moving[i], Enemy[i]). Reading these
// arrays is much faster than asking each Soldier node, and nothing changes them during the tick.
//
// Performance — how Near() is fast:
//   The map is split into squares of 64 x 64 pixels (4 m), like a chessboard. Every tick each soldier is
//   filed under the square it stands in. To find soldiers near a point, we only look in the squares that
//   the search circle touches, instead of checking all soldiers. With 600 soldiers this is the difference
//   between 360,000 distance checks per tick and a few thousand.
//
//   The squares are stored without making any new lists each tick (that would be slow): all soldier indices
//   go into one array, _soldiersBySquare, grouped by square. _squareStart[s] says where square s's group
//   begins in that array, and _squareStart[s + 1] where it ends. Building this is a "counting sort":
//     1. count how many soldiers are in each square,
//     2. turn the counts into start positions (running total),
//     3. place each soldier's index at its square's next free slot.
// =====================================================================================================
public class UnitIndex
{
    public const float SquareSizePx = 64f; // one terrain tile (4 m)

    // Snapshot of every soldier, filled by Snapshot(). Only the first Count entries are in use.
    public Soldier[] Units = new Soldier[0];
    public Vector2[] Pos = new Vector2[0];   // SimPos of each soldier
    public bool[] Moving = new bool[0];
    public bool[] Enemy = new bool[0];
    public int Count;

    private readonly int _columns;            // number of squares across the map
    private readonly int _rows;               // number of squares down the map
    private readonly int[] _squareStart;      // where each square's group starts in _soldiersBySquare (+1 extra at the end)
    private readonly int[] _nextFreeSlot;     // used while placing soldiers into their square's group
    private int[] _soldiersBySquare = new int[0]; // soldier indices, grouped by square

    public UnitIndex(Vector2 mapSizePx)
    {
        _columns = Mathf.CeilToInt(mapSizePx.X / SquareSizePx);
        _rows = Mathf.CeilToInt(mapSizePx.Y / SquareSizePx);
        _squareStart = new int[_columns * _rows + 1];
        _nextFreeSlot = new int[_columns * _rows];
    }

    // Copies every living soldier's state into the arrays, then files them into squares.
    public void Snapshot(List<Soldier> allSoldiers)
    {
        Count = allSoldiers.Count;
        if (Pos.Length < Count)
        {
            // Not enough room: make the arrays bigger (twice what we need, so this rarely happens again).
            Units = new Soldier[Count * 2];
            Pos = new Vector2[Count * 2];
            Moving = new bool[Count * 2];
            Enemy = new bool[Count * 2];
        }
        for (int i = 0; i < Count; i++)
        {
            Soldier soldier = allSoldiers[i];
            Units[i] = soldier;
            Pos[i] = soldier.SimPos;
            Moving[i] = soldier.IsMoving;
            Enemy[i] = soldier.IsEnemy;
        }
        Build();
    }

    // Files every soldier into the square it stands in (the counting sort described at the top).
    // Public so SelfCheck.cs can fill Pos by hand and test it.
    public void Build()
    {
        if (_soldiersBySquare.Length < Count)
        {
            _soldiersBySquare = new int[Count * 2];
        }

        // 1. Count soldiers per square. (Counted one slot later, so step 2 turns counts into start positions.)
        System.Array.Clear(_squareStart);
        for (int i = 0; i < Count; i++)
        {
            _squareStart[SquareOf(Pos[i]) + 1]++;
        }

        // 2. Running total: each square's group starts where the previous square's group ended.
        for (int square = 0; square < _nextFreeSlot.Length; square++)
        {
            _squareStart[square + 1] += _squareStart[square];
        }

        // 3. Put each soldier's index into its square's group.
        System.Array.Copy(_squareStart, _nextFreeSlot, _nextFreeSlot.Length);
        for (int i = 0; i < Count; i++)
        {
            int square = SquareOf(Pos[i]);
            _soldiersBySquare[_nextFreeSlot[square]] = i;
            _nextFreeSlot[square]++;
        }
    }

    // Empties 'result' and fills it with the index of every soldier within 'radius' pixels of 'point'
    // (a soldier standing exactly on 'point' is included). Look the soldier up with Units[index], Pos[index]...
    // 'result' is passed in (instead of returned) so the same list can be reused without making new ones.
    public void Near(Vector2 point, float radius, List<int> result)
    {
        result.Clear();

        // The range of squares the search circle touches (clamped to the map).
        int firstColumn = Mathf.Clamp((int)((point.X - radius) / SquareSizePx), 0, _columns - 1);
        int lastColumn = Mathf.Clamp((int)((point.X + radius) / SquareSizePx), 0, _columns - 1);
        int firstRow = Mathf.Clamp((int)((point.Y - radius) / SquareSizePx), 0, _rows - 1);
        int lastRow = Mathf.Clamp((int)((point.Y + radius) / SquareSizePx), 0, _rows - 1);

        // Compare squared distances: same result as comparing distances, but skips a slow square root.
        float radiusSquared = radius * radius;

        for (int row = firstRow; row <= lastRow; row++)
        {
            for (int column = firstColumn; column <= lastColumn; column++)
            {
                int square = row * _columns + column;
                for (int slot = _squareStart[square]; slot < _squareStart[square + 1]; slot++)
                {
                    int soldierIndex = _soldiersBySquare[slot];
                    if (Pos[soldierIndex].DistanceSquaredTo(point) <= radiusSquared)
                    {
                        result.Add(soldierIndex);
                    }
                }
            }
        }
    }

    // The number of the square a point is in (squares are numbered row by row).
    private int SquareOf(Vector2 point)
    {
        int column = Mathf.Clamp((int)(point.X / SquareSizePx), 0, _columns - 1);
        int row = Mathf.Clamp((int)(point.Y / SquareSizePx), 0, _rows - 1);
        return column + row * _columns;
    }
}
