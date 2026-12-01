using Godot;

// =====================================================================================================
// GameLog — writes lines into the LOG section of the side panel.
//
// Any script can add a line with:   GameLog.Add("something happened");
// Each line starts with the battle time (minutes:seconds). The text may contain BBCode tags for colour,
// for example "[color=red]warning[/color]", because the log is shown in a RichTextLabel.
//
// This is a "static class": there is only one log, so you don't create one, you just call GameLog.Add.
// =====================================================================================================
public static class GameLog
{
    // Hud.cs listens to this: every time a line is added, Hud puts it on screen.
    // (A C# "event" is a list of methods to call when something happens. Static classes can't use
    // Godot signals, so this one uses a plain C# event instead.)
    public static event System.Action<string> Added;

    // The current battle time in seconds. Main.cs updates this every tick.
    public static double Time;

    // Printing to Godot's Output/console is slow (about 13 ms per line), which made big battles stutter
    // every time a soldier died. So it only happens if the game was started with "-- --log-console".
    private static readonly bool EchoToConsole = System.Array.IndexOf(OS.GetCmdlineUserArgs(), "--log-console") >= 0;

    public static void Add(string message)
    {
        int totalSeconds = (int)Time;
        int minutes = totalSeconds / 60;
        int seconds = totalSeconds % 60;
        string line = $"[color=#8a8a8a]{minutes:00}:{seconds:00}[/color] {message}";

        if (EchoToConsole)
        {
            GD.PrintRich(line);
        }
        if (Added != null)
        {
            Added(line);
        }
    }

    // ---- Small helpers that turn game values into readable words for log lines ----

    public static string ClassName(UnitClass unitClass)
    {
        switch (unitClass)
        {
            case UnitClass.MachineGunner: return "machine gunner";
            case UnitClass.Medic: return "medic";
            default: return "rifleman";
        }
    }

    public static string BehaviorName(Behavior behavior)
    {
        switch (behavior)
        {
            case Behavior.Hold: return "Hold position";
            case Behavior.Attack: return "Attack";
            case Behavior.Capture: return "Capture";
            default: return "Fire at will";
        }
    }

    // "Friendly" in green or "Enemy" in red.
    public static string SideName(bool isEnemy)
    {
        if (isEnemy)
        {
            return "[color=#ff5a5a]Enemy[/color]";
        }
        return "[color=#7be04f]Friendly[/color]";
    }
}
