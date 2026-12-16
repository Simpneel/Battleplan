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

    // The same message twice within this many seconds is shown once (a player clicking the same order repeatedly).
    private const double RepeatSeconds = 4;
    // Deaths and healing are not logged one by one: they are added up and written as one line this often.
    private const double SummarySeconds = 5;

    private static string _lastMessage = "";
    private static double _lastMessageTime = -100;
    private static double _nextSummaryTime = SummarySeconds;
    private static readonly int[,] _deaths = new int[2, 3];   // [0 friendly / 1 enemy, class number]
    private static readonly float[] _healed = new float[2];   // [0 friendly / 1 enemy] hit points healed

    // Forgets everything (called when a battle starts).
    public static void Reset()
    {
        Time = 0;
        _lastMessage = "";
        _lastMessageTime = -100;
        _nextSummaryTime = SummarySeconds;
        System.Array.Clear(_deaths, 0, _deaths.Length);
        System.Array.Clear(_healed, 0, _healed.Length);
    }

    public static void CountDeath(bool victimIsEnemy, UnitClass unitClass)
    {
        _deaths[SideIndex(victimIsEnemy), (int)unitClass]++;
    }

    public static void CountHeal(bool enemySide, float hitPoints)
    {
        _healed[SideIndex(enemySide)] += hitPoints;
    }

    private static int SideIndex(bool isEnemy)
    {
        if (isEnemy) return 1;
        return 0;
    }

    // True when it is time to write the casualty summary (so the caller only counts survivors when needed).
    public static bool SummaryDue(bool force)
    {
        return force || Time >= _nextSummaryTime;
    }

    // Writes one line with the deaths since the last one, the survivors and the healing done. Nothing is
    // written if nobody died; healing then carries over to the next line.
    public static void FlushSummary(int friendlyAlive, int enemyAlive)
    {
        _nextSummaryTime = Time + SummarySeconds;
        int friendlyDead = DeathTotal(0);
        int enemyDead = DeathTotal(1);
        if (friendlyDead + enemyDead == 0) return;

        string line = "Losses:";
        if (friendlyDead > 0) line += " " + SideName(false) + " " + friendlyDead + " (" + DeathBreakdown(0) + ")";
        if (enemyDead > 0) line += " " + SideName(true) + " " + enemyDead + " (" + DeathBreakdown(1) + ")";
        line += "  |  alive " + friendlyAlive + " vs " + enemyAlive;
        if (_healed[0] + _healed[1] > 0) line += "  |  healed " + _healed[0].ToString("0") + " / " + _healed[1].ToString("0") + " HP";
        Add(line);

        System.Array.Clear(_deaths, 0, _deaths.Length);
        System.Array.Clear(_healed, 0, _healed.Length);
    }

    private static int DeathTotal(int side)
    {
        return _deaths[side, 0] + _deaths[side, 1] + _deaths[side, 2];
    }

    // For example "7 rifle, 1 MG, 1 medic".
    private static string DeathBreakdown(int side)
    {
        string[] names = { "rifle", "MG", "medic" };
        string text = "";
        for (int unitClass = 0; unitClass < 3; unitClass++)
        {
            if (_deaths[side, unitClass] == 0) continue;
            if (text != "") text += ", ";
            text += _deaths[side, unitClass] + " " + names[unitClass];
        }
        return text;
    }

    public static void Add(string message)
    {
        if (message == _lastMessage && Time - _lastMessageTime < RepeatSeconds) return;
        _lastMessage = message;
        _lastMessageTime = Time;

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
            case Behavior.Attack: return "Rush";
            case Behavior.Defend: return "Defend";
            case Behavior.Advance: return "Advance";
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
