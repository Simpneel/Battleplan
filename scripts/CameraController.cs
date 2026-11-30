using Godot;

// Mouse wheel zooms toward the cursor; holding right mouse button drags the view.
// The camera's Limit* values define the map bounds.
public partial class CameraController : Camera2D
{
    [Export] public float MaxZoom = 4f;
    [Export] public float ZoomStep = 1.1f;

    private bool _panning;

    public override void _Ready() => ClampToMap();

    public override void _UnhandledInput(InputEvent e)
    {
        if (e is InputEventMouseButton mb)
        {
            // shortcut: any right-press pans; when right-click move orders arrive, treat a press without drag as an order.
            if (mb.ButtonIndex == MouseButton.Right) _panning = mb.Pressed;
            else if (mb.Pressed && mb.ButtonIndex == MouseButton.WheelUp) ZoomAtCursor(ZoomStep);
            else if (mb.Pressed && mb.ButtonIndex == MouseButton.WheelDown) ZoomAtCursor(1 / ZoomStep);
        }
        else if (e is InputEventMouseMotion mm && _panning)
        {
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
