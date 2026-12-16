using Godot;
using System.Collections.Generic;

// =====================================================================================================
// PathQueue — spreads route searches over several ticks.
//
// Finding a route can take several milliseconds on a big map, and a group order (50 soldiers right-clicked
// at once, or a whole army's first AI turn) used to do all the searches in one frame, which froze the game.
// Now Soldier.MoveTo only writes down "I want to go there" and joins this queue; Main.cs calls Process once
// per tick, which answers requests until a small time budget is used up (always at least one). Soldiers wait
// standing still, counted as moving, for a few ticks until their route is ready.
//
// Requests from the player's right-click go first. SelectionManager.cs processes the whole queue at once
// while the game is paused (planning), so orders given during planning have their routes ready at Start.
// =====================================================================================================
public static class PathQueue
{
    private static readonly Queue<Soldier> _playerOrders = new Queue<Soldier>();
    private static readonly Queue<Soldier> _others = new Queue<Soldier>();

    // Forgets every waiting request (a new battle starts).
    public static void Reset()
    {
        _playerOrders.Clear();
        _others.Clear();
    }

    // Soldier.MoveTo calls this once per soldier until its route has been computed.
    public static void Request(Soldier soldier)
    {
        if (soldier.ManualMove) _playerOrders.Enqueue(soldier);
        else _others.Enqueue(soldier);
    }

    // Computes waiting routes until 'budgetMilliseconds' have passed. At least one is always done.
    public static void Process(Map map, double budgetMilliseconds)
    {
        long startTime = System.Diagnostics.Stopwatch.GetTimestamp();
        while (_playerOrders.Count > 0 || _others.Count > 0)
        {
            Soldier soldier;
            if (_playerOrders.Count > 0) soldier = _playerOrders.Dequeue();
            else soldier = _others.Dequeue();

            if (soldier.Dead || !soldier.PathPending) continue; // died, or was told to stop, while waiting
            soldier.ComputePath(map);

            if (System.Diagnostics.Stopwatch.GetElapsedTime(startTime).TotalMilliseconds >= budgetMilliseconds) break;
        }
    }
}
