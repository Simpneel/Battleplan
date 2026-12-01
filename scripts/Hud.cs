using Godot;

// Placeholder HUD: elapsed time (top left), enemy pool (top right), friendly pool (bottom left).
public partial class Hud : CanvasLayer
{
    private Main _main = null!;
    private Label _time = null!, _friendly = null!, _enemy = null!;
    private double _elapsed;

    public override void _Ready()
    {
        _main = GetParent<Main>();
        _time = GetNode<Label>("Time");
        _friendly = GetNode<Label>("FriendlyHp");
        _enemy = GetNode<Label>("EnemyHp");
    }

    public override void _Process(double delta)
    {
        _elapsed += delta;
        int s = (int)_elapsed;
        _time.Text = $"Time {s / 60:00}:{s % 60:00}";
        _friendly.Text = $"Friendly HP {_main.FriendlyPool:0}%";
        _enemy.Text = $"Enemy HP {_main.EnemyPool:0}%";
    }
}
