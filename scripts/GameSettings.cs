using Godot;

// =====================================================================================================
// GameSettings — the player's options (fullscreen, camera speed). Saved in user://settings.cfg and
// loaded once per run. Menus change the values and call Save; CameraController reads CameraSpeedPercent.
// =====================================================================================================
public static class GameSettings
{
    private const string FilePath = "user://settings.cfg";
    public const int MinCameraSpeedPercent = 50;
    public const int MaxCameraSpeedPercent = 200;

    public static bool Fullscreen { get; private set; }
    public static int CameraSpeedPercent { get; private set; } = 100;

    private static bool _loaded;

    // Reads the file the first time it is called; later calls do nothing.
    public static void Load()
    {
        if (_loaded) return;
        _loaded = true;
        ConfigFile file = new ConfigFile();
        if (file.Load(FilePath) != Error.Ok) return;
        Fullscreen = file.GetValue("display", "fullscreen", false).AsBool();
        CameraSpeedPercent = Mathf.Clamp(file.GetValue("camera", "speed_percent", 100).AsInt32(),
                                         MinCameraSpeedPercent, MaxCameraSpeedPercent);
        if (Fullscreen) ApplyFullscreen();
    }

    public static void SetFullscreen(bool value)
    {
        Fullscreen = value;
        ApplyFullscreen();
        Save();
    }

    public static void SetCameraSpeedPercent(int percent)
    {
        CameraSpeedPercent = Mathf.Clamp(percent, MinCameraSpeedPercent, MaxCameraSpeedPercent);
        Save();
    }

    private static void ApplyFullscreen()
    {
        if (Fullscreen) DisplayServer.WindowSetMode(DisplayServer.WindowMode.Fullscreen);
        else DisplayServer.WindowSetMode(DisplayServer.WindowMode.Windowed);
    }

    // Reads the cfg file so a save keeps the sections it does not change. A file that exists but cannot
    // be read is copied to settings.cfg.bak first, so a corrupt file is not silently lost.
    public static ConfigFile LoadForWrite()
    {
        ConfigFile file = new ConfigFile();
        if (file.Load(FilePath) == Error.Ok) return file;
        if (FileAccess.FileExists(FilePath))
        {
            DirAccess.CopyAbsolute(ProjectSettings.GlobalizePath(FilePath), ProjectSettings.GlobalizePath(FilePath + ".bak"));
            GD.PushWarning("settings.cfg could not be read; the old file was copied to settings.cfg.bak");
        }
        return new ConfigFile();
    }

    private static void Save()
    {
        ConfigFile file = LoadForWrite(); // keeps the other sections (the [keys] section belongs to KeyBindings)
        file.SetValue("display", "fullscreen", Fullscreen);
        file.SetValue("camera", "speed_percent", CameraSpeedPercent);
        file.Save(FilePath);
    }
}
