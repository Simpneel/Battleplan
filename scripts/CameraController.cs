using Godot;

// =====================================================================================================
// CameraController — moving and zooming the view.
//
//   Mouse wheel ............ zoom in/out toward the mouse pointer
//   Arrow keys ............. pan
//   Hold right button + drag  pan
//   Right click (no drag) .. sends the RightClicked signal, which SelectionManager turns into an order
//
// The view always stays inside the map. The right-hand 360 pixels of the window are covered by the side
// panel, so the camera lets the map scroll under the panel but keeps the map's right edge visible.
// =====================================================================================================
public partial class CameraController : Camera2D
{
    // A right click only counts as a "click" if the mouse moved less than this many pixels while held.
    private const float DragThresholdPx = 4;

    [Export] public Rect2 MapRect = new Rect2(0, 0, 1600, 1600);
    [Export] public float RightPanelPx = 360;
    [Export] public float MaxZoom = 4f;
    [Export] public float ZoomStep = 1.1f;      // each wheel step zooms by 10%
    [Export] public float KeyPanSpeed = 800f;   // screen pixels per second, so it feels the same at any zoom

    // A Godot signal: other scripts can listen for it. SelectionManager listens to this one.
    [Signal] public delegate void RightClickedEventHandler(Vector2 worldPosition);

    private bool _rightButtonDown;
    private bool _isPanning;
    private Vector2 _rightPressScreenPosition;

    public override void _Ready()
    {
        GameSettings.Load();
        ClampToMap();
    }

    // Every drawn frame: pan with the arrow keys ("ui_left" etc. are Godot's default arrow-key actions).
    public override void _Process(double delta)
    {
        Vector2 direction = Input.GetVector("ui_left", "ui_right", "ui_up", "ui_down");
        if (direction == Vector2.Zero) return;

        // Divide by Zoom so panning moves the same distance on screen whether zoomed in or out.
        Position += direction * KeyPanSpeed * GameSettings.CameraSpeedPercent / 100f * (float)delta / Zoom;
        ClampToMap();
    }

    // Godot calls this for mouse and keyboard input that no button or panel used.
    public override void _UnhandledInput(InputEvent inputEvent)
    {
        InputEventMouseButton mouseButton = inputEvent as InputEventMouseButton;
        InputEventMouseMotion mouseMotion = inputEvent as InputEventMouseMotion;

        if (mouseButton != null)
        {
            if (mouseButton.ButtonIndex == MouseButton.Right)
            {
                HandleRightButton(mouseButton);
            }
            else if (mouseButton.Pressed && mouseButton.ButtonIndex == MouseButton.WheelUp)
            {
                ZoomAtMouse(ZoomStep);
            }
            else if (mouseButton.Pressed && mouseButton.ButtonIndex == MouseButton.WheelDown)
            {
                ZoomAtMouse(1 / ZoomStep);
            }
        }
        else if (mouseMotion != null && _rightButtonDown)
        {
            // Start panning once the mouse has moved far enough while the right button is held.
            if (mouseMotion.Position.DistanceTo(_rightPressScreenPosition) > DragThresholdPx)
            {
                _isPanning = true;
            }
            if (_isPanning)
            {
                Position -= mouseMotion.Relative / Zoom;
                ClampToMap();
            }
        }
    }

    private void HandleRightButton(InputEventMouseButton mouseButton)
    {
        if (mouseButton.Pressed)
        {
            _rightButtonDown = true;
            _isPanning = false;
            _rightPressScreenPosition = mouseButton.Position;
            return;
        }

        // Button released: if we didn't drag, it was a click — tell whoever is listening where.
        if (_rightButtonDown && !_isPanning)
        {
            EmitSignal(SignalName.RightClicked, GetGlobalMousePosition());
        }
        _rightButtonDown = false;
        _isPanning = false;
    }

    private void ZoomAtMouse(float factor)
    {
        Vector2 windowSize = GetViewportRect().Size;

        // Never zoom out so far that the visible area is bigger than the map.
        float minZoomForWidth = (windowSize.X - RightPanelPx) / MapRect.Size.X;
        float minZoomForHeight = windowSize.Y / MapRect.Size.Y;
        float minZoom = Mathf.Max(minZoomForWidth, minZoomForHeight);

        float oldZoom = Zoom.X;
        float newZoom = Mathf.Clamp(oldZoom * factor, minZoom, MaxZoom);

        // Move the camera so the point under the mouse stays under the mouse while zooming.
        Vector2 mouseFromCentre = GetViewport().GetMousePosition() - windowSize / 2;
        Position += mouseFromCentre / oldZoom - mouseFromCentre / newZoom;
        Zoom = new Vector2(newZoom, newZoom);
        ClampToMap();
    }

    // Keeps the camera from showing anything outside the map.
    private void ClampToMap()
    {
        Vector2 windowSize = GetViewportRect().Size;
        Vector2 halfViewInWorld = windowSize / 2 / Zoom;
        float visibleWidthInWorld = (windowSize.X - RightPanelPx) / Zoom.X; // the part left of the side panel

        float minX = MapRect.Position.X + halfViewInWorld.X;
        float maxX = MapRect.End.X - visibleWidthInWorld + halfViewInWorld.X;
        float minY = MapRect.Position.Y + halfViewInWorld.Y;
        float maxY = MapRect.End.Y - halfViewInWorld.Y;

        // Mathf.Max(min, max) protects against the map being smaller than the view.
        float x = Mathf.Clamp(Position.X, minX, Mathf.Max(minX, maxX));
        float y = Mathf.Clamp(Position.Y, minY, Mathf.Max(minY, maxY));
        Position = new Vector2(x, y);
    }
}
