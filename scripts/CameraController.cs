using Godot;

// Mouse wheel zooms toward the cursor; arrow keys or right-drag pan; a right click without dragging raises RightClicked.
// The camera's Limit* values define the map bounds.
public partial class CameraController : Camera2D
{
    private const float DragThresholdPx = 4;

    [Export] public float MaxZoom = 4f;
    [Export] public float ZoomStep = 1.1f;

    public event System.Action<Vector2>? RightClicked;

    private bool _rightDown, _panning;
    private Vector2 _pressScreen;

    [Export] public float KeyPanSpeed = 800f; // screen pixels per second, so it feels the same at any zoom

    public override void _Ready() => ClampToMap();

    public override void _Process(double delta)
    {
        // ui_* actions are bound to the arrow keys by default.
        var dir = Input.GetVector("ui_left", "ui_right", "ui_up", "ui_down");
        if (dir == Vector2.Zero) return;
        Position += dir * KeyPanSpeed * (float)delta / Zoom;
        ClampToMap();
    }

    public override void _UnhandledInput(InputEvent e)
    {
        if (e is InputEventMouseButton mb)
        {
            if (mb.ButtonIndex == MouseButton.Right)
            {
                if (mb.Pressed) { _rightDown = true; _panning = false; _pressScreen = mb.Position; }
                else
                {
                    if (_rightDown && !_panning) RightClicked?.Invoke(GetGlobalMousePosition());
                    _rightDown = _panning = false;
                }
            }
            else if (mb.Pressed && mb.ButtonIndex == MouseButton.WheelUp) ZoomAtCursor(ZoomStep);
            else if (mb.Pressed && mb.ButtonIndex == MouseButton.WheelDown) ZoomAtCursor(1 / ZoomStep);
        }
        else if (e is InputEventMouseMotion mm && _rightDown)
        {
            _panning |= mm.Position.DistanceTo(_pressScreen) > DragThresholdPx;
            if (!_panning) return;
            Position -= mm.Relative / Zoom;
            ClampToMap();
        }
    }

    private void ZoomAtCursor(float factor)
    {
        var view = GetViewportRect().Size;
        // Never zoom out past the map, so the view always stays inside the limits.
        float minZoom = Mathf.Max(view.X / (LimitRight - LimitLeft), view.Y / (LimitBottom - LimitTop));
        float oldZoom = Zoom.X;
        float newZoom = Mathf.Clamp(oldZoom * factor, minZoom, MaxZoom);

        // Keep the world point under the cursor fixed while zooming.
        var fromCenter = GetViewport().GetMousePosition() - view / 2;
        Position += fromCenter / oldZoom - fromCenter / newZoom;
        Zoom = new Vector2(newZoom, newZoom);
        ClampToMap();
    }

    private void ClampToMap()
    {
        var half = GetViewportRect().Size / 2 / Zoom;
        Position = new Vector2(
            Mathf.Clamp(Position.X, LimitLeft + half.X, Mathf.Max(LimitLeft + half.X, LimitRight - half.X)),
            Mathf.Clamp(Position.Y, LimitTop + half.Y, Mathf.Max(LimitTop + half.Y, LimitBottom - half.Y)));
    }
}
