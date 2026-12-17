using Godot;
using System.Collections.Generic;

// =====================================================================================================
// Soldier — one soldier on the map.
//
// This script STORES a soldier's information, WALKS it along its path and DRAWS it.
// It does NOT decide what the soldier does — Combat.cs does that (targets, shooting, when to walk).
//
// Looks: friendly = green dot, enemy = red square, 16 x 16 pixels (1 metre).
//        Machine gunners have a dark centre, medics a white cross.
//
// Two positions (see Main.cs):
//   SimPos   = where the soldier really is. All game rules use this. Changes 30 times a second.
//   Position = where it's drawn this frame (Godot's own field). Slides smoothly between ticks.
// =====================================================================================================
public partial class Soldier : Node2D
{
    public const float Radius = 8f; // half of the 16 px marker

    // Standing soldiers are pushed apart until they are at least this far apart (a bit more than 16 px).
    private const float MinGap = 18f;

    // ---- Shared by all soldiers ("static") ----

    // Every soldier that is alive and in the battle. Soldiers add themselves when they enter the scene
    // and remove themselves when they die or leave.
    public static readonly List<Soldier> All = new List<Soldier>();

    // F3 toggles this: draw each soldier's behaviour letter and a line to its target.
    public static bool DebugView;

    private static int _nextSerial; // used to give every soldier its own number

    // Main calls this when a battle starts, so serial numbers (and the capture spots chosen from them) are the same every battle.
    public static void ResetSerials()
    {
        _nextSerial = 0;
    }

    // ---- Who this soldier is ----

    public bool IsEnemy;
    public UnitClass Class;
    public UnitStats Stats;   // speed, range, etc. — loaded from the class's .tres file
    public int Serial;        // this soldier's own number (used to spread soldiers over capture spots)

    // ---- Orders ----

    public Behavior Behavior = Behavior.FireAtWill;
    public Soldier AttackTarget;  // a specific enemy to attack (set by right-clicking an enemy), or null
    public Vector2 AdvanceGoal;   // Advance: the point to walk to (only used while HasAdvanceGoal)
    public bool HasAdvanceGoal;
    public bool FallingBack;      // the Advance goal is a retreat (faster; dig in on arrival)
    public bool DefendSpotChosen; // Defend: has this soldier already picked its cover spot?
    public float StillSeconds;    // Defend: how long the soldier has stood still
    public Vector2 Facing = Vector2.Up; // the way the soldier was last sent (cover is searched against this direction)
    public List<PlayerOrder> OrderQueue;// orders the player queued with Shift, done one after another (null = none)
    public Objective CommandZone; // the zone a Capture command is working on (it ends when that zone is ours)
    public float GroupSpeedPx;// while walking with a selected group: the slowest member's speed (0 = use our own)
    public bool ManualMove;// walking to a spot the player right-clicked: no shooting until it arrives
    public Vector2 MoveGoal;      // where the soldier was last told to walk

    // ---- Enemy AI (see SoldierTree.cs and SquadBrain.cs). Player soldiers leave these alone. ----

    public bool UsesTree;         // true: SoldierTree decides where this soldier goes, instead of its Behavior
    public Squad Squad;           // the squad this soldier belongs to (enemy soldiers only)
    public int SquadIndex;        // this soldier's number inside its squad
    public Vector2 AiOffset;      // this soldier's place in the squad's block, relative to where the squad is heading
    public Vector2 AiGoal;        // the firing spot picked for Hold / Ambush
    public bool HasAiGoal;        // is AiGoal valid?
    public bool HoldFire;         // Ambush: don't shoot yet
    // One search timer and one remembered spot per behaviour, so the behaviours do not use up each other's cooldown
    // or keep walking to a spot that another behaviour chose. A new order resets them (SquadBrain.BeginOrder).
    public double FlankSearchTime;     // flank relocation: battle time before which it does not search again
    public Vector2 FlankSpot;          // ...and the cover spot it chose
    public double SpreadSearchTime;    // spread out from a crowd
    public Vector2 SpreadSpot;
    public double OverwatchSearchTime; // machine gun overwatch lane
    public double RepositionSearchTime; // step to a spot with a clear shot
    public Vector2 RepositionSpot;

    // ---- Filled in by Combat.cs when the soldier "looks around" (5 times a second) ----

    public Soldier Target;            // who this soldier is aiming at, or null
    public bool TargetInRange;        // is the target within weapon range?
    public bool TargetClearShot;      // is there no bullet-stopping cover in the way?
    public float TargetCover = 1f;    // hit-chance multiplier from the target's cover (1 = open ground)
    public long LastSeenTick = -1000; // the last tick an opponent could see this soldier ("spotted")
    public bool ShownToPlayer = true; // enemies only: is it currently visible to the player? (fog of war)

    // ---- Combat bookkeeping ----

    public float Health;         // this soldier's own hit points; at 0 it dies (set from Stats.MaxHealth in _Ready)
    public float DamageDealt;    // Health this soldier has taken off the other side
    public float HealFlash;      // medics: seconds left of the green "healing" animation
    public float FireCooldown;   // seconds until the next bullet sprite
    public int BurstLeft;        // bullets left in the current burst (machine guns)
    public bool Dead;

    // ---- Private walking and drawing state ----

    private bool _selected;
    private Vector2[] _path = new Vector2[0];  // the points to walk through, in order
    private int _nextPathPoint;               // index of the next point in _path
    private Vector2 _previousSimPos;          // SimPos at the start of this tick (for smooth drawing)
    private bool _drawnAtRest;                // already drew the soldier at its final standing spot

    // SimPos: where the soldier really is (see the top of this file).
    public Vector2 SimPos;

    // Selecting or unselecting redraws the soldier (to show or hide the white ring).
    public bool Selected
    {
        get { return _selected; }
        set
        {
            _selected = value;
            QueueRedraw();
        }
    }

    // True while the soldier still has path points left to walk to.
    private bool HasPathPoints
    {
        get { return _nextPathPoint < _path.Length; }
    }

    // True while the soldier is walking, or has been told to walk and is waiting in the PathQueue for its route.
    public bool IsMoving
    {
        get { return PathPending || HasPathPoints; }
    }

    // MoveTo has been called but PathQueue hasn't worked out the route yet.
    public bool PathPending { get; private set; }

    // An AI soldier whose goal turned out to be unreachable doesn't search for that goal again for a few seconds
    // (an unreachable goal is the slowest search there is, because the whole map gets explored).
    private Vector2 _unreachableGoal;
    private ulong _unreachableUntilMsec;
    private const ulong UnreachableRetryMsec = 5000;

    // Godot calls this when the soldier is added to the scene...
    public override void _EnterTree()
    {
        All.Add(this);
    }

    // ...and this when it's removed.
    public override void _ExitTree()
    {
        All.Remove(this);
    }

    // Godot calls this once, right after the soldier is added. Main.cs has already set Position and Class.
    public override void _Ready()
    {
        SimPos = Position;
        _previousSimPos = Position;
        Stats = UnitStats.For(Class);
        Health = Stats.MaxHealth;
        Serial = _nextSerial;
        _nextSerial++;
    }

    // ---- Orders ----

    // Orders the soldier to walk to 'point' (around obstacles). The route itself is worked out a moment later
    // by PathQueue, which calls ComputePath. Until then the soldier stands still but counts as moving.
    public void MoveTo(Map map, Vector2 point)
    {
        MoveGoal = point;

        bool sameGoalAsUnreachableOne = point.DistanceSquaredTo(_unreachableGoal) < 32 * 32 && Time.GetTicksMsec() < _unreachableUntilMsec;
        if (sameGoalAsUnreachableOne && !ManualMove)
        {
            Stop();
            return;
        }

        _path = new Vector2[0];
        _nextPathPoint = 0;
        if (!PathPending)
        {
            PathPending = true;
            PathQueue.Request(this);
        }
    }

    // PathQueue calls this when it is this soldier's turn: works out the route to MoveGoal and starts walking it.
    public void ComputePath(Map map)
    {
        PathPending = false;
        bool reachedGoal;
        _path = map.FindPath(SimPos, MoveGoal, out reachedGoal);
        _nextPathPoint = 0;

        if (!reachedGoal && !ManualMove)
        {
            _unreachableGoal = MoveGoal;
            _unreachableUntilMsec = Time.GetTicksMsec() + UnreachableRetryMsec;
        }
    }

    public void Stop()
    {
        PathPending = false;
        _nextPathPoint = _path.Length; // no points left = not moving
    }

    // Carries out one player order right now, dropping whatever the soldier was doing (including a walk to a
    // clicked spot): the latest command wins. Queued orders are kept; whoever gives an unqueued order clears them.
    public void ExecuteOrder(Map map, PlayerOrder order)
    {
        Vector2 toGoal = order.Goal - SimPos;
        if (order.IsMove) toGoal = order.Point - SimPos;
        if (toGoal.Length() > 1f && (order.IsMove || order.HasGoal)) Facing = toGoal.Normalized();

        if (order.IsMove)
        {
            // A move cancels Attack and Capture. Fire at will and Hold carry on after arriving.
            if (Behavior == Behavior.Attack || Behavior == Behavior.Capture) SetBehavior(Behavior.FireAtWill);
            ManualMove = true;
            GroupSpeedPx = order.GroupSpeedPx;
            MoveTo(map, order.Point);
            return;
        }

        ManualMove = false;
        GroupSpeedPx = 0;
        Stop(); // forget the old route; Combat plans a new one if the behaviour needs walking
        SetBehavior(order.Behavior, order.AttackTarget);
        if (order.HasGoal)
        {
            AdvanceGoal = order.Goal;
            HasAdvanceGoal = true;
            FallingBack = order.FallingBack;
        }
    }

    // Defend: standing still long enough to be dug in (harder to hit, hits better).
    public bool IsDugIn
    {
        get { return Behavior == Behavior.Defend && StillSeconds >= BattleRules.Current.DugInSeconds; }
    }

    // Gives the soldier a new behaviour. 'attackTarget' is only used with Behavior.Attack.
    public void SetBehavior(Behavior newBehavior, Soldier attackTarget = null)
    {
        Behavior = newBehavior;
        CommandZone = null;
        HasAdvanceGoal = false;
        FallingBack = false;
        DefendSpotChosen = false;
        StillSeconds = 0;

        if (newBehavior == Behavior.Attack) AttackTarget = attackTarget;
        else AttackTarget = null;

        // Fire at will and Hold mean "stay here" — stop walking, unless the player sent the soldier somewhere.
        bool staysInPlace = newBehavior == Behavior.FireAtWill || newBehavior == Behavior.Hold;
        if (staysInPlace && !ManualMove) Stop();
    }

    // The soldier dies: it leaves a faded marker behind and stops taking part in anything.
    public void Kill()
    {
        Dead = true;
        All.Remove(this);
        Selected = false;
        Position = SimPos;
        Modulate = new Color(1, 1, 1, 0.3f); // 30% visible
        SetPhysicsProcess(false);
        SetProcess(false);
        QueueRedraw();
    }

    // ---- Every tick / frame ----

    // Main.cs calls this at the very start of each tick, before anything moves the soldier.
    public void BeginTick()
    {
        _previousSimPos = SimPos;
    }

    // Godot calls this every tick: walk along the path.
    public override void _PhysicsProcess(double delta)
    {
        if (GroupSpeedPx > 0 && !IsMoving) GroupSpeedPx = 0; // the group walk is over: back to our own speed
        float speedPx = Stats.SpeedPx;
        if (GroupSpeedPx > 0 && GroupSpeedPx < speedPx) speedPx = GroupSpeedPx;
        if (Behavior == Behavior.Attack) speedPx *= 1f + BattleRules.Current.RushSpeedBonus;
        else if (FallingBack) speedPx *= 1f + BattleRules.Current.FallBackSpeedBonus;

        if (Behavior == Behavior.Defend)
        {
            if (IsMoving) StillSeconds = 0;
            else StillSeconds += (float)delta;
        }
        float distanceLeftThisTick = speedPx * (float)delta;

        // Keep walking until we've used up this tick's distance or reached the end of the path.
        while (distanceLeftThisTick > 0 && HasPathPoints)
        {
            Vector2 nextPoint = _path[_nextPathPoint];
            float distanceToNextPoint = SimPos.DistanceTo(nextPoint);

            if (distanceToNextPoint <= distanceLeftThisTick)
            {
                // We reach this point this tick: jump to it and carry on toward the following one.
                SimPos = nextPoint;
                _nextPathPoint++;
                distanceLeftThisTick -= distanceToNextPoint;
            }
            else
            {
                // We can't reach it yet: move part of the way.
                SimPos += (nextPoint - SimPos) / distanceToNextPoint * distanceLeftThisTick;
                distanceLeftThisTick = 0;
            }
        }
    }

    // Godot calls this every drawn frame: animations and smooth drawing.
    public override void _Process(double delta)
    {
        if (HealFlash > 0)
        {
            HealFlash = Mathf.Max(0, HealFlash - (float)delta);
        }
        if (DebugView || HealFlash > 0)
        {
            QueueRedraw(); // the heal ring animates; the debug line follows a moving target
        }

        // Performance: setting Position is a call into the Godot engine, so skip it for soldiers that
        // haven't moved since the last tick (most of them, most of the time).
        if (_previousSimPos == SimPos)
        {
            if (!_drawnAtRest) Position = SimPos;
            _drawnAtRest = true;
            return;
        }
        _drawnAtRest = false;

        // Draw the soldier part of the way between last tick's spot and this tick's spot.
        // GetPhysicsInterpolationFraction() says how far we are between two ticks (0 to 1).
        float fractionBetweenTicks = (float)Engine.GetPhysicsInterpolationFraction();
        Position = _previousSimPos.Lerp(SimPos, fractionBetweenTicks);
    }

    // ---- Keeping standing soldiers apart ----
    // Performance: this runs for every soldier every tick. It uses UnitIndex (a grid of who stands where)
    // so each soldier only checks soldiers right next to it, instead of every soldier on the map.

    private static Vector2[] _pushes = new Vector2[0];          // reused every tick (no new memory)
    private static readonly List<int> _neighbours = new List<int>();

    // Main.cs calls this once per tick. Soldiers may walk through each other, but soldiers that are standing
    // still are gently pushed apart so two never stand on the same spot.
    public static void SeparateAll(UnitIndex units, Map map, float delta)
    {
        if (_pushes.Length < units.Count)
        {
            _pushes = new Vector2[units.Count * 2]; // room to grow
        }
        ComputePushes(units, _pushes);

        // Only move a fraction of the full push each tick, so soldiers slide apart instead of jumping.
        float pushStrength = Mathf.Min(1f, 5f * delta);

        for (int i = 0; i < units.Count; i++)
        {
            if (_pushes[i] == Vector2.Zero) continue;
            Vector2 newPosition = units.Pos[i] + _pushes[i] * pushStrength;
            if (map.IsWalkable(newPosition)) // never push a soldier into a wall or tree
            {
                units.Units[i].SimPos = newPosition;
            }
        }
    }

    // Works out how hard each standing soldier should be pushed away from the standing soldiers around it.
    // pushes[i] is for the soldier at index i in 'units'.
    public static void ComputePushes(UnitIndex units, Vector2[] pushes)
    {
        for (int i = 0; i < units.Count; i++)
        {
            pushes[i] = Vector2.Zero;
            if (units.Moving[i]) continue; // walking soldiers aren't pushed

            units.Near(units.Pos[i], MinGap, _neighbours);
            foreach (int j in _neighbours)
            {
                if (j == i) continue;              // that's me
                if (units.Moving[j]) continue;     // walking soldiers don't push

                Vector2 awayFromOther = units.Pos[i] - units.Pos[j];
                float distance = awayFromOther.Length();

                Vector2 pushDirection;
                if (distance > 0.01f)
                {
                    pushDirection = awayFromOther / distance;
                }
                else
                {
                    // Standing exactly on top of each other there is no "away" direction, so pick one from the
                    // pair's numbers: the lower-numbered soldier goes one way, the other the opposite way.
                    int lower = Mathf.Min(i, j);
                    pushDirection = Vector2.FromAngle(lower);
                    if (i > j) pushDirection = -pushDirection;
                }

                // The closer they are, the harder the push.
                pushes[i] += pushDirection * (MinGap - distance);
            }
        }
    }

    // ---- Drawing ----

    public override void _Draw()
    {
        // Body
        if (IsEnemy)
        {
            DrawRect(new Rect2(-Radius, -Radius, 2 * Radius, 2 * Radius), new Color(0.85f, 0.15f, 0.15f));
        }
        else
        {
            DrawCircle(Vector2.Zero, Radius, new Color(0.55f, 0.85f, 0.25f));
        }

        // Class mark
        if (Class == UnitClass.MachineGunner)
        {
            DrawRect(new Rect2(-3, -3, 6, 6), new Color(0.1f, 0.1f, 0.1f));
        }
        if (Class == UnitClass.Medic)
        {
            DrawRect(new Rect2(-1, -5, 2, 10), Colors.White);
            DrawRect(new Rect2(-5, -1, 10, 2), Colors.White);
        }

        // Health bar above the soldier, only once it has been hurt (green, turning red as it empties).
        if (!Dead && Health < Stats.MaxHealth)
        {
            float fraction = Health / Stats.MaxHealth;
            DrawRect(new Rect2(-Radius, -Radius - 5, 2 * Radius, 3), new Color(0, 0, 0, 0.7f));
            DrawRect(new Rect2(-Radius, -Radius - 5, 2 * Radius * fraction, 3), new Color(1 - fraction, fraction, 0.1f));
        }

        // Selected: white ring
        if (_selected)
        {
            DrawArc(Vector2.Zero, Radius + 3, 0, Mathf.Tau, 24, Colors.White, 1);
        }

        // Medic healing: a growing green ring and a rising "+4 HP" that fade out
        if (HealFlash > 0)
        {
            float progress = 1 - HealFlash / Combat.HealFlashSeconds; // 0 at the start, 1 at the end
            Color green = new Color(0.5f, 1f, 0.5f, 1 - progress);
            DrawArc(Vector2.Zero, Radius + 4 + progress * 24, 0, Mathf.Tau, 32, green, 2);
            string healText = "+" + BattleRules.Current.HealHpPerMedic.ToString("0.##") + " HP";
            DrawString(ThemeDB.FallbackFont, new Vector2(-16, -14 - progress * 16), healText, HorizontalAlignment.Left, -1, 11, green);
        }

        if (DebugView && !Dead)
        {
            DrawDebugInfo();
        }
    }

    // F3 debug view: a line to the target and a letter for what the soldier is doing.
    private void DrawDebugInfo()
    {
        if (Target != null && !Target.Dead)
        {
            Color lineColour = new Color(1, 1, 1, 0.2f); // faint: shot blocked by cover
            if (TargetClearShot) lineColour = new Color(1, 1, 1, 0.6f);
            DrawLine(Vector2.Zero, ToLocal(Target.Position), lineColour, 1);
        }

        string letter = "F"; // Fire at will
        if (Behavior == Behavior.Hold) letter = "H";
        if (Behavior == Behavior.Attack) letter = "R";
        if (Behavior == Behavior.Defend) letter = "D";
        if (Behavior == Behavior.Advance) letter = "A";
        if (Behavior == Behavior.Capture) letter = "C";
        if (ManualMove) letter = "M"; // walking to a clicked spot
        DrawString(ThemeDB.FallbackFont, new Vector2(-4, -11), letter, HorizontalAlignment.Left, -1, 10);
    }
}
