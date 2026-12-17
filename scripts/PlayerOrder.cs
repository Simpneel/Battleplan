using Godot;

// =====================================================================================================
// PlayerOrder — one command the player gave a soldier: either "walk to this spot" or "use this behaviour"
// (a stance: Fire at will, Defend, Advance, Rush (Behavior.Attack), Capture; Rush may name one enemy; or a walk). SelectionManager makes them. A soldier
// carries out one at a time; orders given with Shift held wait in Soldier.OrderQueue until the current one
// is finished (see Combat.OrderInProgress and Combat.DecideMovement).
// =====================================================================================================
public class PlayerOrder
{
    public bool IsMove;               // true: walk to Point; false: take up Behavior
    public Vector2 Point;
    public float GroupSpeedPx;        // walking pace of the group this move was given to (the slowest soldier's)
    public Behavior Behavior;
    public Soldier AttackTarget;      // only for Behavior.Attack aimed at one enemy
    public bool HasGoal;              // Behavior.Advance with a point to walk to (attack-move, fall back)
    public Vector2 Goal;
    public bool FallingBack;          // the goal is a retreat: faster, and the soldier digs in on arrival
}
