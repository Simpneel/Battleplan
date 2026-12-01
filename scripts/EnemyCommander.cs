using Godot;

// Enemy AI commander: twice a second it reads the zone and gives its soldiers the same behaviours the
// player sets with keys 1-4. The soldiers' behaviours (Combat.cs) do the actual moving and shooting.
//   Zone held by the enemy: soldiers inside Hold, the rest Capture (move in).
//   Otherwise: machine gunners already inside Hold the zone; everyone else Captures.
// The AI ignores fog of war (DESIGN_DECISIONS.md). Retreat/regroup when losing badly is not in yet.
public partial class EnemyCommander : Node
{
    private const float ThinkEvery = 0.5f;
    private float _timer;
    private Main _main = null!;

    public override void _Ready() => _main = GetParent<Main>();

    public override void _PhysicsProcess(double delta)
    {
        _timer -= (float)delta;
        if (_timer > 0 || _main.BattleWinner != Side.None) return;
        _timer = ThinkEvery;

        var zone = _main.Objective;
        bool held = zone.HeldBy == Side.Enemy;
        int toHold = 0, toCapture = 0;
        foreach (var s in Soldier.All)
        {
            if (!s.IsEnemy) continue;
            bool inside = s.SimPos.DistanceTo(zone.Position) <= zone.RadiusPx * 0.9f;
            var want = inside && (held || s.Class == UnitClass.MachineGunner) ? Behavior.Hold : Behavior.Capture;
            if (s.Behavior == want) continue;
            s.SetBehavior(want);
            if (want == Behavior.Hold) toHold++; else toCapture++;
        }
        if (toHold + toCapture > 0)
            GameLog.Add($"AI: {(toCapture > 0 ? $"{toCapture} to Capture" : "")}{(toCapture > 0 && toHold > 0 ? ", " : "")}{(toHold > 0 ? $"{toHold} to Hold" : "")}{(held ? " (defending the zone)" : "")}");
    }
}
