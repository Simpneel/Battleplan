using Godot;
using System.Collections.Generic;
using System.Linq;

// Left click selects one friendly soldier, left drag selects all inside the box, Shift adds.
// Right click (without dragging): on a visible enemy = attack it; on the ground = move there (no firing on the way).
// Keys 1-4 set the selection's behaviour: 1 Fire at will, 2 Hold position, 3 Attack, 4 Capture. F3 toggles the debug view.
public partial class SelectionManager : Node2D
{
    private const float DragThresholdPx = 4;
    private const float SlotSpacing = 24; // 1.5 m between soldiers in a group move

    private readonly List<Soldier> _selected = new();
    public IReadOnlyList<Soldier> Selected => _selected;
    private Map _map = null!;
    private bool _leftDown, _dragging;
    private Vector2 _pressScreen, _pressWorld;

    public override void _Ready()
    {
        _map = GetNode<Map>("../Map");
        GetNode<CameraController>("../Camera").RightClicked += OnRightClick;
    }

    public override void _UnhandledInput(InputEvent e)
    {
        _selected.RemoveAll(s => s.Dead);
        if (e is InputEventKey { Pressed: true, Echo: false } key)
        {
            Behavior? b = key.Keycode switch
            {
                Key.Key1 => Behavior.FireAtWill,
                Key.Key2 => Behavior.Hold,
                Key.Key3 => Behavior.Attack,
                Key.Key4 => Behavior.Capture,
                _ => null,
            };
            if (b is { } behavior && _selected.Count > 0)
            {
                foreach (var s in _selected) s.SetBehavior(behavior);
                GameLog.Add($"{_selected.Count} soldier(s) set to {GameLog.BehaviorName(behavior)}");
            }
            if (key.Keycode == Key.F3)
            {
                Soldier.DebugView = !Soldier.DebugView;
                GameLog.Add($"Debug view {(Soldier.DebugView ? "on" : "off")}");
            }
        }
        else if (e is InputEventMouseButton { ButtonIndex: MouseButton.Left } mb)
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

    private static Soldier? SoldierAt(Vector2 point, bool enemy) =>
        Soldier.All.Where(s => s.IsEnemy == enemy && s.ShownToPlayer && s.GlobalPosition.DistanceTo(point) <= Soldier.Radius + 2)
                   .MinBy(s => s.GlobalPosition.DistanceTo(point));

    private void Select(bool additive)
    {
        if (!additive)
        {
            foreach (var s in _selected) s.Selected = false;
            _selected.Clear();
        }
        var picked = _dragging
            ? Soldier.All.Where(s => !s.IsEnemy && DragRect().HasPoint(s.GlobalPosition))
            : SoldierAt(GetGlobalMousePosition(), enemy: false) is { } one ? new[] { one } : [];
        foreach (var s in picked.Where(s => !s.Selected))
        {
            s.Selected = true;
            _selected.Add(s);
        }
    }

    private void OnRightClick(Vector2 point)
    {
        _selected.RemoveAll(s => s.Dead);
        if (SoldierAt(point, enemy: true) is { } enemy)
        {
            foreach (var s in _selected) s.SetBehavior(Behavior.Attack, enemy);
            if (_selected.Count > 0) GameLog.Add($"{_selected.Count} soldier(s) attacking an enemy {GameLog.ClassName(enemy.Class)}");
            return;
        }
        var free = new List<Soldier>(_selected);
        if (free.Count > 0) GameLog.Add($"{free.Count} soldier(s) moving to ({point.X / Map.CellPx:0}, {point.Y / Map.CellPx:0}) m");
        foreach (var slot in FormationSlots(point, free.Count))
        {
            var s = free.MinBy(u => u.SimPos.DistanceSquaredTo(slot))!;
            free.Remove(s);
            // A manual move overrides Attack and Capture; Fire at will and Hold resume on arrival.
            if (s.Behavior is Behavior.Attack or Behavior.Capture) s.SetBehavior(Behavior.FireAtWill);
            s.ManualMove = true;
            s.MoveTo(_map, slot);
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
