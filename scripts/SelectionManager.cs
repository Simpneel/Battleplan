using Godot;
using System.Collections.Generic;

// =====================================================================================================
// SelectionManager — the player's mouse and keyboard commands.
//
//   Left click ............. select one of your soldiers
//   Left drag .............. select every soldier inside the box
//   Shift + click/drag ..... add to the current selection
//   Right click on ground .. selected soldiers walk there (without shooting), spread out in a square
//   Right click on enemy ... selected soldiers attack that enemy
//                            (either right click shows a shrinking ring where you clicked: green = move, red = attack)
//   Keys 1-4 ............... set the selected soldiers' behaviour (Fire at will, Hold, Attack, Capture)
//   F3 ..................... debug view on/off
//
// Right clicks come from CameraController's RightClicked signal (the camera decides whether a right
// press was a click or a drag to pan).
// =====================================================================================================
public partial class SelectionManager : Node2D
{
    private const float DragThresholdPx = 4;   // mouse must move this far before a click becomes a box
    private const float SlotSpacing = 24;      // 1.5 m between soldiers when a group walks somewhere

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
        CameraController camera = GetNode<CameraController>("../Camera");
        camera.RightClicked += OnRightClick; // run OnRightClick whenever the camera sends RightClicked
    }

    // Godot calls this for input that no button or panel used.
    public override void _UnhandledInput(InputEvent inputEvent)
    {
        RemoveDeadFromSelection();

        if (inputEvent is InputEventKey key && key.Pressed && !key.Echo)
        {
            HandleKey(key.Keycode);
        }
        else if (inputEvent is InputEventMouseButton mouseButton && mouseButton.ButtonIndex == MouseButton.Left)
        {
            if (mouseButton.Pressed)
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
        if (keyCode == Key.F3)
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

        Behavior behavior;
        if (keyCode == Key.Key1) behavior = Behavior.FireAtWill;
        else if (keyCode == Key.Key2) behavior = Behavior.Hold;
        else if (keyCode == Key.Key3) behavior = Behavior.Attack;
        else if (keyCode == Key.Key4) behavior = Behavior.Capture;
        else return; // some other key

        if (_selected.Count == 0) return;
        foreach (Soldier soldier in _selected)
        {
            soldier.SetBehavior(behavior);
        }
        GameLog.Add(_selected.Count + " soldier(s) set to " + GameLog.BehaviorName(behavior));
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
        RemoveDeadFromSelection();
        if (_selected.Count == 0) return;

        // Right-clicked an enemy: attack it.
        Soldier enemy = SoldierAt(point, true);
        if (enemy != null)
        {
            AddMarker(enemy.GlobalPosition, true);
            foreach (Soldier soldier in _selected) soldier.SetBehavior(Behavior.Attack, enemy);
            GameLog.Add(_selected.Count + " soldier(s) attacking an enemy " + GameLog.ClassName(enemy.Class));
            return;
        }

        // Right-clicked the ground: walk there in a square formation.
        AddMarker(point, false);
        GameLog.Add(_selected.Count + " soldier(s) moving to (" + (point.X / Map.CellPx).ToString("0") + ", "
                    + (point.Y / Map.CellPx).ToString("0") + ") m");

        List<Soldier> notYetPlaced = new List<Soldier>(_selected);
        foreach (Vector2 slot in FormationSlots(point, notYetPlaced.Count))
        {
            // Send the soldier closest to this spot, so soldiers don't cross over each other.
            Soldier soldier = ClosestTo(notYetPlaced, slot);
            notYetPlaced.Remove(soldier);

            // A manual move cancels Attack and Capture. Fire at will and Hold carry on after arriving.
            if (soldier.Behavior == Behavior.Attack || soldier.Behavior == Behavior.Capture)
            {
                soldier.SetBehavior(Behavior.FireAtWill);
            }
            soldier.ManualMove = true;
            soldier.MoveTo(_map, slot);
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

    // A square block of 'count' positions centred on 'center', 1.5 m apart (used for group moves and spawning).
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
