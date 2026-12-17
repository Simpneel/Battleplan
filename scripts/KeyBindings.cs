using Godot;
using System.Collections.Generic;

// =====================================================================================================
// KeyBindings — which keyboard key does which battle command. Every action has a default key; the
// player can change them in the settings menu (SettingsPanel). Saved in user://settings.cfg, section
// [keys]. SelectionManager asks ActionFor(key) when a key is pressed; Hud shows ControlsText() in the
// side panel and refreshes it when Changed is raised.
// Fixed keys (Esc, Shift, Alt, Enter, Space, Tab, arrows, mouse) are not rebindable: see IsReserved.
// =====================================================================================================
public enum KeyAction
{
    None,
    SelectRiflemen,
    SelectMachineGunners,
    SelectMedics,
    AttackMove,
    FallBack,
    Flank,
    StanceDefend,
    StanceAdvance,
    StanceRush,
    StanceCapture,
    StanceFireAtWill,
    DebugView,
}

public static class KeyBindings
{
    private const string FilePath = "user://settings.cfg";
    private const string Section = "keys";

    // Raised after a key changes (Set or ResetAll), so the side panel text can refresh.
    public static event System.Action Changed;

    private static Key[] _keys;   // indexed by (int)KeyAction
    private static bool _loaded;

    // How many commands can be bound (KeyAction.None not counted).
    public static int ActionCount
    {
        get { return System.Enum.GetValues(typeof(KeyAction)).Length - 1; }
    }

    // The key for an action.
    public static Key Get(KeyAction action)
    {
        EnsureLoaded();
        return _keys[(int)action];
    }

    // Binds a key to an action. If another action already uses that key, the two swap keys.
    // Returns "" on a plain change, a short message on a swap, or a message and no change if the key is fixed.
    public static string Set(KeyAction action, Key key)
    {
        EnsureLoaded();
        if (action == KeyAction.None) return "";
        if (key == Key.None || IsReserved(key))
        {
            return KeyName(key) + " is fixed to another control";
        }

        string message = "";
        KeyAction other = ActionFor(key);
        if (other != KeyAction.None && other != action)
        {
            _keys[(int)other] = _keys[(int)action];
            message = "Swapped with " + DisplayName(other);
        }
        _keys[(int)action] = key;
        Save();
        if (Changed != null) Changed();
        return message;
    }

    // Puts every action back to its default key.
    public static void ResetAll()
    {
        EnsureLoaded();
        ResetKeysArray();
        Save();
        if (Changed != null) Changed();
    }

    // The action bound to a key, or KeyAction.None.
    public static KeyAction ActionFor(Key key)
    {
        EnsureLoaded();
        for (int i = 1; i < _keys.Length; i++)
        {
            if (_keys[i] == key) return (KeyAction)i;
        }
        return KeyAction.None;
    }

    // True for keys that cannot be bound to a command.
    public static bool IsReserved(Key key)
    {
        if (key == Key.Escape || key == Key.Shift || key == Key.Alt || key == Key.Ctrl || key == Key.Meta) return true;
        if (key == Key.Enter || key == Key.KpEnter || key == Key.Space || key == Key.Tab) return true;
        if (key == Key.Up || key == Key.Down || key == Key.Left || key == Key.Right) return true;
        return false;
    }

    // Readable name of a key, e.g. "Q", "1", "F3".
    public static string KeyName(Key key)
    {
        string name = OS.GetKeycodeString(key);
        if (name == "") return "?";
        return name;
    }

    // Name of an action for the settings menu.
    public static string DisplayName(KeyAction action)
    {
        switch (action)
        {
            case KeyAction.SelectRiflemen: return "Select riflemen";
            case KeyAction.SelectMachineGunners: return "Select machine guns";
            case KeyAction.SelectMedics: return "Select medics";
            case KeyAction.AttackMove: return "Attack-move order";
            case KeyAction.FallBack: return "Fall back order";
            case KeyAction.Flank: return "Flank order";
            case KeyAction.StanceDefend: return "Stance: Defend";
            case KeyAction.StanceAdvance: return "Stance: Advance";
            case KeyAction.StanceRush: return "Stance: Rush";
            case KeyAction.StanceCapture: return "Stance: Capture";
            case KeyAction.StanceFireAtWill: return "Stance: Fire at will";
            case KeyAction.DebugView: return "Debug view";
        }
        return "";
    }

    // The side panel's CONTROLS text, built from the current keys.
    public static string ControlsText()
    {
        string q = KeyName(Get(KeyAction.SelectRiflemen));
        string w = KeyName(Get(KeyAction.SelectMachineGunners));
        string e = KeyName(Get(KeyAction.SelectMedics));
        string a = KeyName(Get(KeyAction.AttackMove));
        string r = KeyName(Get(KeyAction.FallBack));
        string f = KeyName(Get(KeyAction.Flank));
        string s1 = KeyName(Get(KeyAction.StanceDefend));
        string s2 = KeyName(Get(KeyAction.StanceAdvance));
        string s3 = KeyName(Get(KeyAction.StanceRush));
        string s4 = KeyName(Get(KeyAction.StanceCapture));
        string s5 = KeyName(Get(KeyAction.StanceFireAtWill));

        return "Left click  -  select a soldier\n" +
               "Left drag  -  box select\n" +
               "Shift + click  -  add to selection\n" +
               "Right click ground  -  move (no firing)\n" +
               "Right click enemy  -  attack it\n" +
               "Shift + any command  -  queue it after the current one\n" +
               "Right drag / Arrow keys  -  pan camera\n" +
               "Mouse wheel  -  zoom\n" +
               "\n" +
               q + " riflemen  " + w + " machine guns  " + e + " medics  -  select all\n" +
               "\n" +
               "Stance for selected soldiers:\n" +
               s1 + "  Defend (cover, dug in)   " + s2 + "  Advance (bounds)\n" +
               s3 + "  Rush (fast, exposed)      " + s4 + "  Capture zone\n" +
               s5 + "  Fire at will (stop)\n" +
               "\n" +
               "Point orders (then left click the point):\n" +
               a + "  attack-move   " + r + "  fall back   " + f + "  flank (Alt = other side)\n" +
               "\n" +
               KeyName(Get(KeyAction.DebugView)) + "  -  debug view (behaviour, target lines)";
    }

    // The built-in key of each action (the keys the game used before rebinding existed).
    public static Key DefaultKey(KeyAction action)
    {
        switch (action)
        {
            case KeyAction.SelectRiflemen: return Key.Q;
            case KeyAction.SelectMachineGunners: return Key.W;
            case KeyAction.SelectMedics: return Key.E;
            case KeyAction.AttackMove: return Key.A;
            case KeyAction.FallBack: return Key.R;
            case KeyAction.Flank: return Key.F;
            case KeyAction.StanceDefend: return Key.Key1;
            case KeyAction.StanceAdvance: return Key.Key2;
            case KeyAction.StanceRush: return Key.Key3;
            case KeyAction.StanceCapture: return Key.Key4;
            case KeyAction.StanceFireAtWill: return Key.S;
            case KeyAction.DebugView: return Key.F3;
        }
        return Key.None;
    }

    // Reads the saved keys once. Missing, invalid or duplicate values fall back to the defaults.
    private static void EnsureLoaded()
    {
        if (_loaded) return;
        _loaded = true;
        _keys = new Key[System.Enum.GetValues(typeof(KeyAction)).Length];
        for (int i = 1; i < _keys.Length; i++)
        {
            _keys[i] = DefaultKey((KeyAction)i);
        }

        ConfigFile file = new ConfigFile();
        if (file.Load(FilePath) != Error.Ok) return;
        for (int i = 1; i < _keys.Length; i++)
        {
            KeyAction action = (KeyAction)i;
            if (!file.HasSectionKey(Section, action.ToString())) continue;
            Key saved = (Key)file.GetValue(Section, action.ToString(), 0).AsInt64();
            if (saved == Key.None || IsReserved(saved)) continue;
            _keys[i] = saved;
        }
        if (HasDuplicates()) ResetKeysArray(); // a clashing save would make two commands fire together
    }

    private static bool HasDuplicates()
    {
        HashSet<Key> seen = new HashSet<Key>();
        for (int i = 1; i < _keys.Length; i++)
        {
            if (seen.Contains(_keys[i])) return true;
            seen.Add(_keys[i]);
        }
        return false;
    }

    private static void ResetKeysArray()
    {
        for (int i = 1; i < _keys.Length; i++)
        {
            _keys[i] = DefaultKey((KeyAction)i);
        }
    }

    // Writes the [keys] section, keeping the display and camera settings already in the file.
    private static void Save()
    {
        ConfigFile file = new ConfigFile();
        file.Load(FilePath); // ignore the error if the file does not exist yet
        for (int i = 1; i < _keys.Length; i++)
        {
            file.SetValue(Section, ((KeyAction)i).ToString(), (long)_keys[i]);
        }
        file.Save(FilePath);
    }
}
