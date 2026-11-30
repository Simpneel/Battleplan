using Godot;
using System.Collections.Generic;
using System.Linq;

// Left click selects one friendly soldier, left drag selects all inside the box, Shift adds.
// Right click (without dragging) orders the selection to move there.
public partial class SelectionManager : Node2D
{
    private const float DragThresholdPx = 4;
    private const float SlotSpacing = 24; // 1.5 m between soldiers in a group move

    private readonly List<Soldier> _selected = new();
    private Map _map = null!;
    private bool _leftDown, _dragging;
    private Vector2 _pressScreen, _pressWorld;

    public override void _Ready()
    {
        _map = GetNode<Map>("../Map");
        GetNode<CameraController>("../Camera").RightClicked += OrderMove;
    }

    public override void _UnhandledInput(InputEvent e)
    {
        if (e is InputEventMouseButton { ButtonIndex: MouseButton.Left } mb)
        {
            if (mb.Pressed)
            {
                _leftDown = true;
                _pressScreen = mb.Position;
                _pressWorld = GetGlobalMousePosition();
            }
            else if (_leftDown)
            {
                Select(mb.ShiftPressed);
                _leftDown = _dragging = false;
                QueueRedraw();
            }
        }
        else if (e is InputEventMouseMotion mm && _leftDown)
        {
            _dragging |= mm.Position.DistanceTo(_pressScreen) > DragThresholdPx;
            if (_dragging) QueueRedraw();
        }
    }

    private Rect2 DragRect() => new Rect2(_pressWorld, Vector2.Zero).Expand(GetGlobalMousePosition());

    private void Select(bool additive)
    {
        if (!additive)
        {
            foreach (var s in _selected) s.Selected = false;
            _selected.Clear();
        }
        var mouse = GetGlobalMousePosition();
        var friendly = Soldier.All.Where(s => !s.IsEnemy);
        var picked = _dragging
            ? friendly.Where(s => DragRect().HasPoint(s.GlobalPosition))
            : friendly.Where(s => s.GlobalPosition.DistanceTo(mouse) <= Soldier.Radius + 2)
                      .OrderBy(s => s.GlobalPosition.DistanceTo(mouse)).Take(1);
        foreach (var s in picked.Where(s => !s.Selected))
        {
            s.Selected = true;
            _selected.Add(s);
        }
    }

    private void OrderMove(Vector2 target)
    {
        var free = new List<Soldier>(_selected);
        foreach (var slot in FormationSlots(target, free.Count))
        {
            var s = free.MinBy(u => u.Position.DistanceSquaredTo(slot))!;
            free.Remove(s);
            s.FollowPath(_map.FindPath(s.Position, slot));
        }
    }

    // A square block of positions centred on 'center', 1.5 m apart.
    public static List<Vector2> FormationSlots(Vector2 center, int count)
    {
        int cols = Mathf.CeilToInt(Mathf.Sqrt(count));
        int rows = cols == 0 ? 0 : (count + cols - 1) / cols;
        var origin = center - new Vector2(cols - 1, rows - 1) * SlotSpacing / 2;
        var slots = new List<Vector2>(count);
        for (int i = 0; i < count; i++) slots.Add(origin + new Vector2(i % cols, i / cols) * SlotSpacing);
        return slots;
    }

    public override void _Draw()
    {
        if (!_dragging) return;
        var r = DragRect();
        DrawRect(r, new Color(1, 1, 1, 0.12f));
        DrawRect(r, Colors.White, false, -1);
    }
}
