using Godot;

// =====================================================================================================
// EnemyCommander — the enemy AI's "brain".
//
// Twice a second it looks at the capture zone and gives each enemy soldier a behaviour: the same
// behaviours the player sets with keys 1-4. It never moves or shoots soldiers itself; Combat.cs does that
// based on the behaviour. The rules (from DESIGN_DECISIONS.md):
//
//   - If the enemy holds the zone:  soldiers inside the zone Hold it, everyone else Captures (moves in).
//   - Otherwise:                    machine gunners already inside Hold, everyone else Captures.
//
// The AI can see every soldier (it ignores fog of war). Retreating when losing is not built yet.
// To change how the AI plays, change the rules in _PhysicsProcess below.
// =====================================================================================================
public partial class EnemyCommander : Node
{
    private const float ThinkEverySeconds = 0.5f;

    private float _timeUntilNextThink;
    private Main _main;

    public override void _Ready()
    {
        _main = GetParent<Main>();
    }

    // Godot calls this every game tick (30 times a second).
    public override void _PhysicsProcess(double delta)
    {
        // Only think every half second, and not after the battle is over.
        _timeUntilNextThink -= (float)delta;
        if (_timeUntilNextThink > 0) return;
        if (_main.BattleWinner != Side.None) return;
        _timeUntilNextThink = ThinkEverySeconds;

        Objective zone = _main.Objective;
        bool weHoldTheZone = zone.HeldBy == Side.Enemy;
        int sentToHold = 0;
        int sentToCapture = 0;

        foreach (Soldier soldier in Soldier.All)
        {
            if (!soldier.IsEnemy) continue; // only command our own (enemy) soldiers

            // "Inside" uses 90% of the zone radius, so soldiers right on the edge still count as outside.
            bool isInsideZone = soldier.SimPos.DistanceTo(zone.Position) <= zone.RadiusPx * 0.9f;

            Behavior wanted = Behavior.Capture;
            if (isInsideZone && weHoldTheZone) wanted = Behavior.Hold;
            if (isInsideZone && soldier.Class == UnitClass.MachineGunner) wanted = Behavior.Hold;

            if (soldier.Behavior == wanted) continue; // already doing it
            soldier.SetBehavior(wanted);
            if (wanted == Behavior.Hold) sentToHold++;
            else sentToCapture++;
        }

        LogOrders(sentToCapture, sentToHold, weHoldTheZone);
    }

    // Writes one line like "AI: 3 to Capture, 2 to Hold (defending the zone)" if anything changed.
    private void LogOrders(int sentToCapture, int sentToHold, bool weHoldTheZone)
    {
        if (sentToCapture == 0 && sentToHold == 0) return;

        string line = "AI: ";
        if (sentToCapture > 0) line += sentToCapture + " to Capture";
        if (sentToCapture > 0 && sentToHold > 0) line += ", ";
        if (sentToHold > 0) line += sentToHold + " to Hold";
        if (weHoldTheZone) line += " (defending the zone)";
        GameLog.Add(line);
    }
}
