using Godot;

// A bullet as its own node: flies straight, frees itself when its time is up. No hit detection yet.
public partial class Bullet : Sprite2D
{
    public Vector2 Velocity;
    public float Life; // seconds until it disappears

    public override void _Process(double delta)
    {
        Position += Velocity * (float)delta;
        Life -= (float)delta;
        if (Life <= 0) QueueFree();
    }
}
