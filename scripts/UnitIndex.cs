using Godot;
using System.Collections.Generic;

// Per-tick snapshot of every soldier plus a grid for "who is near this point" queries.
// Built once per simulation tick and shared by spacing (and later targeting, vision, capture).
// Index i refers to the same soldier in Units, Pos, Moving and Enemy.
public sealed class UnitIndex
{
    public const float CellPx = 64f; // one terrain tile (4 m): small enough for spacing, few enough cells for 45 m range queries

    public Soldier[] Units = [];
    public Vector2[] Pos = [];
    public bool[] Moving = [];
    public bool[] Enemy = [];
    public int Count;

    private readonly int _cols, _rows;
    private readonly int[] _cellStart, _cursor;
    private int[] _order = [];

    public UnitIndex(Vector2 areaPx)
    {
        _cols = Mathf.CeilToInt(areaPx.X / CellPx);
        _rows = Mathf.CeilToInt(areaPx.Y / CellPx);
        _cellStart = new int[_cols * _rows + 1];
        _cursor = new int[_cols * _rows];
    }

    // Copies each soldier's simulation state into plain arrays, then rebuilds the grid.
    public void Snapshot(List<Soldier> all)
    {
        Count = all.Count;
        if (Pos.Length < Count)
        {
            Units = new Soldier[Count * 2];
            Pos = new Vector2[Count * 2];
            Moving = new bool[Count * 2];
            Enemy = new bool[Count * 2];
        }
        for (int i = 0; i < Count; i++)
        {
            var s = all[i];
            Units[i] = s;
            Pos[i] = s.SimPos;
            Moving[i] = s.IsMoving;
            Enemy[i] = s.IsEnemy;
        }
        Build();
    }

    // Rebuilds the grid from Pos[0..Count). Counting sort: _order[_cellStart[c] .. _cellStart[c + 1]) are the units in cell c.
    public void Build()
    {
        if (_order.Length < Count) _order = new int[Count * 2];
        System.Array.Clear(_cellStart);
        for (int i = 0; i < Count; i++) _cellStart[CellOf(Pos[i]) + 1]++;
        for (int c = 0; c < _cursor.Length; c++) _cellStart[c + 1] += _cellStart[c];
        System.Array.Copy(_cellStart, _cursor, _cursor.Length);
        for (int i = 0; i < Count; i++) _order[_cursor[CellOf(Pos[i])]++] = i;
    }

    // Clears 'into' and fills it with every unit within 'radius' of p (including a unit standing exactly at p).
    public void Near(Vector2 p, float radius, List<int> into)
    {
        into.Clear();
        int x0 = Mathf.Clamp((int)((p.X - radius) / CellPx), 0, _cols - 1), x1 = Mathf.Clamp((int)((p.X + radius) / CellPx), 0, _cols - 1);
        int y0 = Mathf.Clamp((int)((p.Y - radius) / CellPx), 0, _rows - 1), y1 = Mathf.Clamp((int)((p.Y + radius) / CellPx), 0, _rows - 1);
        float r2 = radius * radius;
        for (int y = y0; y <= y1; y++)
            for (int x = x0; x <= x1; x++)
                for (int o = _cellStart[y * _cols + x]; o < _cellStart[y * _cols + x + 1]; o++)
                {
                    int j = _order[o];
                    if (Pos[j].DistanceSquaredTo(p) <= r2) into.Add(j);
                }
    }

    private int CellOf(Vector2 p) =>
        Mathf.Clamp((int)(p.X / CellPx), 0, _cols - 1) + Mathf.Clamp((int)(p.Y / CellPx), 0, _rows - 1) * _cols;
}
