using Godot;

// Debug event log shown in the side panel (and printed to Godot's output). Lines are prefixed with
// game time; BBCode such as [color=red]...[/color] is allowed.
public static class GameLog
{
    public static event System.Action<string>? Added;

    public static void Add(string message)
    {
        int s = (int)(Engine.GetPhysicsFrames() / (ulong)Engine.PhysicsTicksPerSecond);
        string line = $"[color=#8a8a8a]{s / 60:00}:{s % 60:00}[/color] {message}";
        GD.PrintRich(line);
        Added?.Invoke(line);
    }

    public static string ClassName(UnitClass c) => c switch { UnitClass.MachineGunner => "machine gunner", UnitClass.Medic => "medic", _ => "rifleman" };

    public static string BehaviorName(Behavior b) => b switch
    {
        Behavior.Hold => "Hold position", Behavior.Attack => "Attack", Behavior.Capture => "Capture", _ => "Fire at will",
    };

    public static string SideName(bool enemy) => enemy ? "[color=#ff5a5a]Enemy[/color]" : "[color=#7be04f]Friendly[/color]";
}
