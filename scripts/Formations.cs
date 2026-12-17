using Godot;
using System.Collections.Generic;

// =====================================================================================================
// Formations — where soldiers stand: the square block used for spawning, the staggered block a group
// walks in, and the helpers that hand each soldier the slot nearest to it. Pure maths, no scene nodes.
// =====================================================================================================
public static class Formations
{
    private const float SlotSpacing = 24;      // 1.5 m between soldiers in the square spawn block
    private const float StaggerSpacing = 32;   // 2 m between soldiers side by side in a walking formation
    private const float StaggerRowGap = 28;    // 1.75 m between rows of a walking formation
    private const int LineMaxSoldiers = 5;     // up to this many soldiers walk in one line
    private const int WideBlockMaxSoldiers = 20; // up to this many walk in a wide block, more in a deeper one

    // Matches soldiers to slots so that soldiers do not cross over each other: slot 0 goes to the soldier
    // closest to it, slot 1 to the closest of the rest, and so on. Result[i] is the soldier for slots[i].
    public static List<Soldier> SoldiersBySlot(List<Soldier> soldiers, List<Vector2> slots)
    {
        List<Soldier> notYetPlaced = new List<Soldier>(soldiers);
        List<Soldier> placed = new List<Soldier>(slots.Count);
        for (int i = 0; i < slots.Count; i++)
        {
            Soldier soldier = ClosestTo(notYetPlaced, slots[i]);
            notYetPlaced.Remove(soldier);
            placed.Add(soldier);
        }
        return placed;
    }

    private static Soldier ClosestTo(List<Soldier> soldiers, Vector2 point)
    {
        Soldier closest = soldiers[0];
        foreach (Soldier soldier in soldiers)
        {
            if (soldier.SimPos.DistanceSquaredTo(point) < closest.SimPos.DistanceSquaredTo(point)) closest = soldier;
        }
        return closest;
    }

    // The direction a group will travel: from the middle of the group toward the clicked point (north if the
    // click is right on top of the group).
    public static Vector2 TravelDirection(List<Soldier> soldiers, Vector2 destination)
    {
        Vector2 middle = Vector2.Zero;
        foreach (Soldier soldier in soldiers) middle += soldier.SimPos;
        middle /= soldiers.Count;

        Vector2 toDestination = destination - middle;
        if (toDestination.Length() < 1f) return Vector2.Up;
        return toDestination.Normalized();
    }

    public static float SlowestSpeedPx(List<Soldier> soldiers)
    {
        float slowest = soldiers[0].Stats.SpeedPx;
        foreach (Soldier soldier in soldiers)
        {
            if (soldier.Stats.SpeedPx < slowest) slowest = soldier.Stats.SpeedPx;
        }
        return slowest;
    }

    // How many soldiers stand side by side. A small group makes one line; a bigger group a wide block;
    // a large group a deeper block (width : depth is about 2.5 : 1 for up to 20 soldiers, 1.6 : 1 above that).
    private static int ColumnsFor(int count)
    {
        if (count <= LineMaxSoldiers) return count;
        if (count <= WideBlockMaxSoldiers) return Mathf.CeilToInt(Mathf.Sqrt(count * 2.5f));
        return Mathf.CeilToInt(Mathf.Sqrt(count * 1.6f));
    }

    // Positions for a group walking somewhere: rows perpendicular to 'forward', every second row shifted half a
    // step sideways (staggered, so nobody stands directly behind another), the last row centred. The block is
    // centred on 'center'; row 0 is the front.
    public static List<Vector2> MoveFormationSlots(Vector2 center, int count, Vector2 forward)
    {
        List<Vector2> slots = new List<Vector2>(count);
        if (count <= 0) return slots;

        int columns = ColumnsFor(count);
        int rows = (count + columns - 1) / columns; // rounded up
        Vector2 right = new Vector2(-forward.Y, forward.X);
        float middleOfDepth = (rows - 1) * StaggerRowGap / 2;

        for (int row = 0; row < rows; row++)
        {
            int soldiersInRow = Mathf.Min(columns, count - row * columns);
            float stagger = StaggerSpacing / 4;
            if (row % 2 == 1) stagger = -stagger;

            for (int i = 0; i < soldiersInRow; i++)
            {
                float across = (i - (soldiersInRow - 1) / 2f) * StaggerSpacing + stagger;
                float back = row * StaggerRowGap;
                slots.Add(center + right * across + forward * (middleOfDepth - back));
            }
        }
        return slots;
    }

    // A square block of 'count' positions centred on 'center', 1.5 m apart (used for spawning and AI squads).
    public static List<Vector2> FormationSlots(Vector2 center, int count)
    {
        int columns = Mathf.CeilToInt(Mathf.Sqrt(count));
        int rows = 0;
        if (columns > 0) rows = (count + columns - 1) / columns; // rounded up

        // Top-left slot, chosen so the block is centred on 'center'.
        Vector2 topLeft = center - new Vector2(columns - 1, rows - 1) * SlotSpacing / 2;

        List<Vector2> slots = new List<Vector2>(count);
        for (int i = 0; i < count; i++)
        {
            int column = i % columns;
            int row = i / columns;
            slots.Add(topLeft + new Vector2(column, row) * SlotSpacing);
        }
        return slots;
    }
}
