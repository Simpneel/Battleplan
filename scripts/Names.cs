using Godot;

// =====================================================================================================
// Names — turns game values (class, stance, side) into the words shown in the HUD and the log.
// It lives apart from GameLog so that naming and logging can change independently.
// =====================================================================================================
public static class Names
{
    // "rifleman", "machine gunner" or "medic" (lower case, for the middle of a sentence).
    public static string Class(UnitClass unitClass)
    {
        switch (unitClass)
        {
            case UnitClass.MachineGunner: return "machine gunner";
            case UnitClass.Medic: return "medic";
            default: return "rifleman";
        }
    }

    // The stance as the player sees it.
    public static string Behaviour(Behavior behavior)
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

    // "Friendly" in green or "Enemy" in red (BBCode colour tags, for the log).
    public static string Side(bool isEnemy)
    {
        if (isEnemy)
        {
            return "[color=#ff5a5a]Enemy[/color]";
        }
        return "[color=#7be04f]Friendly[/color]";
    }
}
