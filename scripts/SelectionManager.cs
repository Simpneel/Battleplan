using Godot;
using System.Collections.Generic;

// =====================================================================================================
// SelectionManager — the player's mouse and keyboard commands.
//
//   Left click ............. select one of your soldiers
//   Left drag .............. select every soldier inside the box
//   Shift + click/drag ..... add to the current selection
//   Right click on ground .. selected soldiers walk there (without shooting) in a staggered formation
//                            facing their direction of travel (a line for 5 or fewer, a wide block, then a deeper block),
//                            all at the pace of the slowest one
//   Right click on enemy ... selected soldiers attack that enemy
//                            (either right click shows a shrinking ring where you clicked: green = move, red = attack)
//   Keys 1-4 ............... stance: Defend (cover, dug in), Advance (bounds), Rush (run at the enemy), Capture
//   S ...................... Fire at will (stop and shoot)
//   Q, W, E ................ select all riflemen / machine gunners / medics (Shift adds)
//   A, R, F + left click ... attack-move / fall back / flank to that point (Esc or right click cancels; Alt flips flank side)
//   Shift + any command .... queue it after the current one
//   F3 ..................... debug view on/off
//   The keys above are the defaults. HandleKey asks KeyBindings which command a key is bound to, so the
//   settings menu can change them (Esc, Shift, Alt, Enter, Space, Tab and the arrows stay fixed).
//
// Right clicks come from CameraController's RightClicked signal (the camera decides whether a right
// press was a click or a drag to pan).
// =====================================================================================================
public partial class SelectionManager : Node2D
{
    private const float DragThresholdPx = 4;   // mouse must move this far before a click becomes a box
    private const float SlotSpacing = 24;      // 1.5 m between soldiers in the square spawn block
    private const float StaggerSpacing = 32;   // 2 m between soldiers side by side in a walking formation
    private const float StaggerRowGap = 28;    // 1.75 m between rows of a walking formation
    private const int LineMaxSoldiers = 5;     // up to this many soldiers walk in one line
    private const int WideBlockMaxSoldiers = 20; // up to this many walk in a wide block, more in a deeper one

    private const float MarkerSeconds = 0.6f;  // how long a right-click ring stays on screen

    // A shrinking ring drawn where the player right-clicked (green for a move, red for an attack).
    private class ClickMarker
    {
        public Vector2 Position;
        public bool IsAttack;
        public float Age;
    }

    private readonly List<ClickMarker> _markers = new List<ClickMarker>();
    private readonly List<Soldier> _selected = new List<Soldier>();
    private Map _map;
    private Main _main;
    private bool _leftButtonDown;
    private bool _isDragging;
    private Vector2 _pressScreenPosition;   // where the left button went down, on screen
    private Vector2 _pressWorldPosition;    // ...and on the map

    // The currently selected soldiers (Hud.cs shows information about them).
    public List<Soldier> Selected
    {
        get { return _selected; }
    }

    public override void _Ready()
    {
        _map = GetNode<Map>("../Map");
        _main = GetParent<Main>();
        CameraController camera = GetNode<CameraController>("../Camera");
        camera.RightClicked += OnRightClick; // run OnRightClick whenever the camera sends RightClicked
    }

    // Godot calls this for input that no button or panel used.
    public override void _UnhandledInput(InputEvent inputEvent)
    {
        if (_main.Pause.IsOpen) return; // the pause menu is up
        RemoveDeadFromSelection();

        if (inputEvent is InputEventKey key && key.Pressed && !key.Echo)
        {
            HandleKey(key.PhysicalKeycode); // the physical key, so Shift + 1 still counts as 1
        }
        else if (inputEvent is InputEventMouseButton mouseButton && mouseButton.ButtonIndex == MouseButton.Left)
        {
            if (mouseButton.Pressed && _pending != PendingOrder.None)
            {
                ApplyPendingOrder(GetGlobalMousePosition()); // this click picks the order's point
            }
            else if (mouseButton.Pressed)
            {
                _leftButtonDown = true;
                _pressScreenPosition = mouseButton.Position;
                _pressWorldPosition = GetGlobalMousePosition();
            }
            else if (_leftButtonDown)
            {
                SelectUnderMouse(mouseButton.ShiftPressed);
                _leftButtonDown = false;
                _isDragging = false;
                QueueRedraw(); // hide the selection box
            }
        }
        else if (inputEvent is InputEventMouseMotion mouseMotion && _leftButtonDown)
        {
            if (mouseMotion.Position.DistanceTo(_pressScreenPosition) > DragThresholdPx)
            {
                _isDragging = true;
            }
            if (_isDragging)
            {
                QueueRedraw(); // redraw the selection box as the mouse moves
            }
        }
    }

    private void HandleKey(Key keyCode)
    {
        KeyAction action = KeyBindings.ActionFor(keyCode); // which command this key is bound to (settings menu)

        if (action == KeyAction.DebugView)
        {
            Soldier.DebugView = !Soldier.DebugView;
            // Soldiers and this node only redraw while debug is on, so redraw once now to wipe (or show) the debug marks.
            QueueRedraw();
            foreach (Soldier soldier in Soldier.All) soldier.QueueRedraw();
            if (Soldier.DebugView)
            {
                GameLog.Add("Debug view on (a white cross follows the mouse as the game sees it)");
                GameLog.Add("Window " + DisplayServer.WindowGetSize() + ", game view " + GetViewport().GetVisibleRect().Size
                            + ", screen scale " + DisplayServer.ScreenGetScale());
            }
            else GameLog.Add("Debug view off");
            return;
        }

        if (keyCode == Key.Escape)
        {
            // Esc cancels a waiting A/R/F order first; with none waiting it opens the pause menu.
            if (_pending == PendingOrder.None) _main.Pause.Open();
            _pending = PendingOrder.None;
            QueueRedraw();
            return;
        }

        // Q, W, E: select every soldier of one class (Shift adds to the selection).
        if (action == KeyAction.SelectRiflemen) { SelectClass(UnitClass.Rifleman); return; }
        if (action == KeyAction.SelectMachineGunners) { SelectClass(UnitClass.MachineGunner); return; }
        if (action == KeyAction.SelectMedics) { SelectClass(UnitClass.Medic); return; }

        // A, R, F: point orders. The next left click gives the point.
        if (action == KeyAction.AttackMove) { StartPendingOrder(PendingOrder.AttackMove); return; }
        if (action == KeyAction.FallBack) { StartPendingOrder(PendingOrder.FallBack); return; }
        if (action == KeyAction.Flank) { StartPendingOrder(PendingOrder.Flank); return; }

        Behavior behavior;
        if (action == KeyAction.StanceDefend) behavior = Behavior.Defend;
        else if (action == KeyAction.StanceAdvance) behavior = Behavior.Advance;
        else if (action == KeyAction.StanceRush) behavior = Behavior.Attack;
        else if (action == KeyAction.StanceCapture) behavior = Behavior.Capture;
        else if (action == KeyAction.StanceFireAtWill) behavior = Behavior.FireAtWill;
        else return; // some other key

        if (_selected.Count == 0) return;
        bool queue = Input.IsKeyPressed(Key.Shift);
        PlayerOrder order = new PlayerOrder();
        order.Behavior = behavior;
        foreach (Soldier soldier in _selected) GiveOrder(soldier, order, queue);
        GameLog.Add(_selected.Count + " soldier(s) " + QueueWord(queue) + "set to " + GameLog.BehaviorName(behavior));
    }

    // ---- Select by class, and point orders (attack-move, fall back, flank) ----

    private enum PendingOrder { None, AttackMove, FallBack, Flank }
    private PendingOrder _pending = PendingOrder.None;

    // For the HUD's ORDERS section: the order the selected soldiers are on now, then what is queued after it.
    // Soldiers can have different queues; this shows the one with the most queued orders.
    public string OrdersText
    {
        get
        {
            string text = "";
            if (_pending == PendingOrder.AttackMove) text = "Waiting for a click: attack-move point (Esc cancels)\n";
            else if (_pending == PendingOrder.FallBack) text = "Waiting for a click: fall back point (Esc cancels)\n";
            else if (_pending == PendingOrder.Flank) text = "Waiting for a click: flank target (Alt = other side, Esc cancels)\n";

            Soldier leader = null;
            foreach (Soldier soldier in _selected)
            {
                if (soldier.Dead) continue;
                if (leader == null) leader = soldier;
                int queued = soldier.OrderQueue == null ? 0 : soldier.OrderQueue.Count;
                int leaderQueued = leader.OrderQueue == null ? 0 : leader.OrderQueue.Count;
                if (queued > leaderQueued) leader = soldier;
            }
            if (leader == null) return text + "Nothing selected";

            text += CurrentOrderText(leader);
            if (leader.OrderQueue != null)
            {
                for (int i = 0; i < leader.OrderQueue.Count; i++) text += "\n- " + QueuedOrderText(leader.OrderQueue[i]);
            }
            return text;
        }
    }

    private static string CurrentOrderText(Soldier soldier)
    {
        if (soldier.ManualMove) return "Move to " + MetresText(soldier.MoveGoal);
        if (soldier.Behavior == Behavior.Advance && soldier.HasAdvanceGoal)
        {
            if (soldier.FallingBack) return "Fall back to " + MetresText(soldier.AdvanceGoal);
            return "Attack-move to " + MetresText(soldier.AdvanceGoal);
        }
        if (soldier.Behavior == Behavior.Attack && soldier.AttackTarget != null && !soldier.AttackTarget.Dead)
        {
            return "Attack a " + GameLog.ClassName(soldier.AttackTarget.Class);
        }
        return GameLog.BehaviorName(soldier.Behavior);
    }

    private static string QueuedOrderText(PlayerOrder order)
    {
        if (order.IsMove) return "Move to " + MetresText(order.Point);
        if (order.HasGoal)
        {
            if (order.FallingBack) return "Fall back to " + MetresText(order.Goal);
            return "Attack-move to " + MetresText(order.Goal);
        }
        if (order.AttackTarget != null) return "Attack a " + GameLog.ClassName(order.AttackTarget.Class);
        return GameLog.BehaviorName(order.Behavior);
    }

    private void SelectClass(UnitClass unitClass)
    {
        bool addToSelection = Input.IsKeyPressed(Key.Shift);
        if (!addToSelection)
        {
            foreach (Soldier soldier in _selected) soldier.Selected = false;
            _selected.Clear();
        }
        foreach (Soldier soldier in Soldier.All)
        {
            if (!soldier.IsEnemy && soldier.Class == unitClass) AddToSelection(soldier);
        }
        GameLog.Add("Selected all " + GameLog.ClassName(unitClass) + "s (" + _selected.Count + " selected)");
    }

    private void StartPendingOrder(PendingOrder kind)
    {
        RemoveDeadFromSelection();
        if (_selected.Count == 0) return;
        _pending = kind;
        string hint = "Attack-move";
        if (kind == PendingOrder.FallBack) hint = "Fall back";
        else if (kind == PendingOrder.Flank) hint = "Flank (hold Alt for the other side)";
        GameLog.Add(hint + ": left-click a point (Esc or right-click cancels)");
        QueueRedraw();
    }

    // The player left-clicked a point while an order was waiting for one.
    private void ApplyPendingOrder(Vector2 point)
    {
        RemoveDeadFromSelection();
        PendingOrder kind = _pending;
        _pending = PendingOrder.None;
        QueueRedraw();
        if (_selected.Count == 0) return;

        bool queue = Input.IsKeyPressed(Key.Shift);
        Vector2 middle = GroupMiddle(_selected);
        Vector2 forward = TravelDirection(_selected, point);

        if (kind == PendingOrder.Flank)
        {
            // First walk along an arc to a waypoint beside the target (no shooting), then attack-move to the target.
            Vector2 waypoint = FlankWaypoint(middle, point, Input.IsKeyPressed(Key.Alt));
            AddMarker(waypoint, false);
            IssueFlank(waypoint, point, forward, queue);
            AddMarker(point, true);
            GameLog.Add(_selected.Count + " soldier(s) " + QueueWord(queue) + "flanking toward (" + MetresText(point) + ") m");
            return;
        }

        if (kind == PendingOrder.FallBack)
        {
            AddMarker(point, false);
            IssuePointOrder(point, forward, PointOrderKind.FallBack, queue);
            GameLog.Add(_selected.Count + " soldier(s) " + QueueWord(queue) + "falling back to (" + MetresText(point) + ") m");
        }
        else
        {
            AddMarker(point, true);
            IssuePointOrder(point, forward, PointOrderKind.AttackMove, queue);
            GameLog.Add(_selected.Count + " soldier(s) " + QueueWord(queue) + "attack-moving to (" + MetresText(point) + ") m");
        }
        if (GetTree().Paused) PathQueue.Process(_map, double.MaxValue);
    }

    private enum PointOrderKind { Walk, AttackMove, FallBack }

    // Flank: every soldier walks to its place in a formation at the waypoint, then attack-moves to the SAME place
    // (same rank and file) in a formation at the target. Both formations face the same way, so nobody swaps
    // sides or crosses the others' paths on the way round.
    private void IssueFlank(Vector2 waypoint, Vector2 target, Vector2 forward, bool queue)
    {
        float groupSpeedPx = SlowestSpeedPx(_selected);
        List<Vector2> waypointSlots = MoveFormationSlots(waypoint, _selected.Count, forward);
        List<Vector2> targetSlots = MoveFormationSlots(target, _selected.Count, forward);
        List<Soldier> notYetPlaced = new List<Soldier>(_selected);
        for (int i = 0; i < waypointSlots.Count; i++)
        {
            Soldier soldier = ClosestTo(notYetPlaced, waypointSlots[i]);
            notYetPlaced.Remove(soldier);

            PlayerOrder walk = new PlayerOrder();
            walk.IsMove = true;
            walk.Point = waypointSlots[i];
            walk.GroupSpeedPx = groupSpeedPx;
            GiveOrder(soldier, walk, queue);

            PlayerOrder attack = new PlayerOrder();
            attack.Behavior = Behavior.Advance;
            attack.HasGoal = true;
            attack.Goal = targetSlots[i];
            GiveOrder(soldier, attack, true);
        }
        if (GetTree().Paused) PathQueue.Process(_map, double.MaxValue);
    }

    // Gives every selected soldier its own place in a formation around 'point' and an order to go there.
    private void IssuePointOrder(Vector2 point, Vector2 forward, PointOrderKind kind, bool queue)
    {
        float groupSpeedPx = SlowestSpeedPx(_selected);
        List<Soldier> notYetPlaced = new List<Soldier>(_selected);
        foreach (Vector2 slot in MoveFormationSlots(point, notYetPlaced.Count, forward))
        {
            Soldier soldier = ClosestTo(notYetPlaced, slot);
            notYetPlaced.Remove(soldier);

            PlayerOrder order = new PlayerOrder();
            if (kind == PointOrderKind.Walk)
            {
                order.IsMove = true;
                order.Point = slot;
                order.GroupSpeedPx = groupSpeedPx;
            }
            else
            {
                order.Behavior = Behavior.Advance;
                order.HasGoal = true;
                order.Goal = slot;
                order.FallingBack = kind == PointOrderKind.FallBack;
            }
            GiveOrder(soldier, order, queue);
        }
    }

    // A point beside the way to the target, half-way there and sideways by FlankArcFraction of the distance.
    // Takes the left side unless that spot is not walkable (or Alt is held to flip), then the right.
    private Vector2 FlankWaypoint(Vector2 from, Vector2 target, bool flipSide)
    {
        Vector2 toTarget = target - from;
        Vector2 sideways = new Vector2(-toTarget.Y, toTarget.X).Normalized() * toTarget.Length() * BattleRules.Current.FlankArcFraction;
        Vector2 middle = (from + target) / 2;
        Vector2 first = middle + sideways;
        Vector2 second = middle - sideways;
        if (flipSide)
        {
            Vector2 swap = first;
            first = second;
            second = swap;
        }
        if (!_map.IsWalkable(first) && _map.IsWalkable(second)) return second;
        return _map.NearestWalkable(first);
    }

    private static Vector2 GroupMiddle(List<Soldier> soldiers)
    {
        Vector2 middle = Vector2.Zero;
        foreach (Soldier soldier in soldiers) middle += soldier.SimPos;
        return middle / soldiers.Count;
    }

    private static string MetresText(Vector2 point)
    {
        return (point.X / Map.CellPx).ToString("0") + ", " + (point.Y / Map.CellPx).ToString("0");
    }

    // Gives one soldier an order. Without 'queue' it replaces everything the soldier was doing or had queued
    // (the latest command wins). With 'queue' (Shift held) it waits until the soldier's current order is done;
    // if the soldier has nothing that ends by itself, it starts at once.
    private void GiveOrder(Soldier soldier, PlayerOrder order, bool queue)
    {
        if (!queue)
        {
            soldier.OrderQueue = null;
            soldier.ExecuteOrder(_map, order);
            return;
        }

        bool queueNotEmpty = soldier.OrderQueue != null && soldier.OrderQueue.Count > 0;
        if (queueNotEmpty || Combat.OrderInProgress(soldier, _main))
        {
            if (soldier.OrderQueue == null) soldier.OrderQueue = new List<PlayerOrder>();
            soldier.OrderQueue.Add(order);
            return;
        }
        soldier.ExecuteOrder(_map, order);
    }

    private static string QueueWord(bool queue)
    {
        if (queue) return "queued: ";
        return "";
    }

    private void RemoveDeadFromSelection()
    {
        for (int i = _selected.Count - 1; i >= 0; i--)
        {
            if (_selected[i].Dead) _selected.RemoveAt(i);
        }
    }

    // The box from where the left button went down to where the mouse is now.
    private Rect2 SelectionBox()
    {
        return new Rect2(_pressWorldPosition, Vector2.Zero).Expand(GetGlobalMousePosition());
    }

    // The visible soldier of the given side closest to 'point', within a couple of pixels of its marker.
    // Returns null if there is none.
    private static Soldier SoldierAt(Vector2 point, bool isEnemy)
    {
        Soldier closest = null;
        float closestDistance = float.MaxValue;
        foreach (Soldier soldier in Soldier.All)
        {
            if (soldier.IsEnemy != isEnemy || !soldier.ShownToPlayer) continue;
            float distance = soldier.GlobalPosition.DistanceTo(point);
            if (distance <= Soldier.Radius + 2 && distance < closestDistance)
            {
                closest = soldier;
                closestDistance = distance;
            }
        }
        return closest;
    }

    private void SelectUnderMouse(bool addToSelection)
    {
        if (!addToSelection)
        {
            foreach (Soldier soldier in _selected) soldier.Selected = false;
            _selected.Clear();
        }

        if (_isDragging)
        {
            Rect2 box = SelectionBox();
            foreach (Soldier soldier in Soldier.All)
            {
                if (!soldier.IsEnemy && box.HasPoint(soldier.GlobalPosition)) AddToSelection(soldier);
            }
        }
        else
        {
            Soldier clicked = SoldierAt(GetGlobalMousePosition(), false);
            if (clicked != null) AddToSelection(clicked);
        }
    }

    private void AddToSelection(Soldier soldier)
    {
        if (soldier.Selected) return;
        soldier.Selected = true;
        _selected.Add(soldier);
    }

    // Called when the player right-clicks (without dragging) at 'point' on the map.
    private void OnRightClick(Vector2 point)
    {
        if (_pending != PendingOrder.None)
        {
            _pending = PendingOrder.None; // a right-click cancels a waiting order
            return;
        }
        RemoveDeadFromSelection();
        if (_selected.Count == 0) return;
        bool queue = Input.IsKeyPressed(Key.Shift); // Shift: add to the soldiers' queue instead of replacing their orders

        // Right-clicked an enemy: attack it.
        Soldier enemy = SoldierAt(point, true);
        if (enemy != null)
        {
            AddMarker(enemy.GlobalPosition, true);
            PlayerOrder attackOrder = new PlayerOrder();
            attackOrder.Behavior = Behavior.Attack;
            attackOrder.AttackTarget = enemy;
            foreach (Soldier soldier in _selected) GiveOrder(soldier, attackOrder, queue);
            GameLog.Add(_selected.Count + " soldier(s) " + QueueWord(queue) + "attacking an enemy " + GameLog.ClassName(enemy.Class));
            return;
        }

        // Right-clicked the ground: walk there in a staggered formation facing the way the group travels,
        // at the pace of the slowest soldier so the group arrives together.
        AddMarker(point, false);
        Vector2 forward = TravelDirection(_selected, point);
        float groupSpeedPx = SlowestSpeedPx(_selected);
        GameLog.Add(_selected.Count + " soldier(s) " + QueueWord(queue) + "moving to (" + (point.X / Map.CellPx).ToString("0") + ", "
                    + (point.Y / Map.CellPx).ToString("0") + ") m");

        List<Soldier> notYetPlaced = new List<Soldier>(_selected);
        foreach (Vector2 slot in MoveFormationSlots(point, notYetPlaced.Count, forward))
        {
            // Send the soldier closest to this spot, so soldiers don't cross over each other.
            Soldier soldier = ClosestTo(notYetPlaced, slot);
            notYetPlaced.Remove(soldier);

            PlayerOrder order = new PlayerOrder();
            order.IsMove = true;
            order.Point = slot;
            order.GroupSpeedPx = groupSpeedPx;
            GiveOrder(soldier, order, queue);
        }

        // While the game is paused (planning) no tick runs, so work out all the routes right now.
        if (GetTree().Paused) PathQueue.Process(_map, double.MaxValue);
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
    private static Vector2 TravelDirection(List<Soldier> soldiers, Vector2 destination)
    {
        Vector2 middle = Vector2.Zero;
        foreach (Soldier soldier in soldiers) middle += soldier.SimPos;
        middle /= soldiers.Count;

        Vector2 toDestination = destination - middle;
        if (toDestination.Length() < 1f) return Vector2.Up;
        return toDestination.Normalized();
    }

    private static float SlowestSpeedPx(List<Soldier> soldiers)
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

    // ---- Right-click rings ----

    private void AddMarker(Vector2 position, bool isAttack)
    {
        ClickMarker marker = new ClickMarker();
        marker.Position = position;
        marker.IsAttack = isAttack;
        _markers.Add(marker);
    }

    // Ages the rings (this node keeps running while the game is paused, so rings also show during planning).
    public override void _Process(double delta)
    {
        if (Soldier.DebugView) QueueRedraw(); // keeps the debug mouse cross moving
        if (_markers.Count == 0) return;
        for (int i = _markers.Count - 1; i >= 0; i--)
        {
            _markers[i].Age += (float)delta;
            if (_markers[i].Age >= MarkerSeconds) _markers.RemoveAt(i);
        }
        QueueRedraw();
    }

    // A ring that shrinks onto the clicked spot while fading, with four ticks pointing inward.
    // Sizes are divided by the camera zoom so the ring looks the same size on screen at any zoom.
    private void DrawMarker(ClickMarker marker)
    {
        float progress = marker.Age / MarkerSeconds; // 0 at the click, 1 when it disappears
        float zoomScale = 1f / GetViewport().GetCamera2D().Zoom.X;
        float ringRadius = Mathf.Lerp(28f, 10f, progress) * zoomScale;

        Color colour = new Color(0.4f, 1f, 0.4f, 1 - progress);
        if (marker.IsAttack) colour = new Color(1f, 0.3f, 0.3f, 1 - progress);

        DrawArc(marker.Position, ringRadius, 0, Mathf.Tau, 32, colour, 2f * zoomScale);
        for (int i = 0; i < 4; i++)
        {
            Vector2 direction = Vector2.FromAngle(i * Mathf.Pi / 2);
            DrawLine(marker.Position + direction * (ringRadius + 8 * zoomScale), marker.Position + direction * ringRadius,
                     colour, 2f * zoomScale);
        }
        DrawCircle(marker.Position, 2.5f * zoomScale, colour);
    }

    // Draws the selection box while dragging, and the right-click rings.
    public override void _Draw()
    {
        foreach (ClickMarker marker in _markers) DrawMarker(marker);

        if (Soldier.DebugView)
        {
            // Debug: where the game thinks the mouse is. If this is not under the real cursor, input is mis-mapped.
            Vector2 mouse = GetGlobalMousePosition();
            float arm = 12f / GetViewport().GetCamera2D().Zoom.X;
            DrawLine(mouse - new Vector2(arm, 0), mouse + new Vector2(arm, 0), Colors.White, 1f / GetViewport().GetCamera2D().Zoom.X);
            DrawLine(mouse - new Vector2(0, arm), mouse + new Vector2(0, arm), Colors.White, 1f / GetViewport().GetCamera2D().Zoom.X);
        }

        if (!_isDragging) return;
        Rect2 box = SelectionBox();
        DrawRect(box, new Color(1, 1, 1, 0.12f));      // faint fill
        DrawRect(box, Colors.White, false, -1);        // white outline
    }
}
