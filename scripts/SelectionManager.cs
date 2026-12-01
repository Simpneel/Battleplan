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
            if (Soldier.DebugView) GameLog.Add("Debug view on");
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
            foreach (Soldier soldier in _selected) soldier.SetBehavior(Behavior.Attack, enemy);
            GameLog.Add(_selected.Count + " soldier(s) attacking an enemy " + GameLog.ClassName(enemy.Class));
            return;
        }

        // Right-clicked the ground: walk there in a square formation.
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

    // Draws the selection box while dragging.
    public override void _Draw()
    {
        if (!_isDragging) return;
        Rect2 box = SelectionBox();
        DrawRect(box, new Color(1, 1, 1, 0.12f));      // faint fill
        DrawRect(box, Colors.White, false, -1);        // white outline
    }
}
