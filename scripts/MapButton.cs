using Godot;

// =====================================================================================================
// MapButton — a main-menu button that loads one map (battle scene) when pressed.
// =====================================================================================================
public partial class MapButton : Button
{
    public string ScenePath = "";

    public override void _Pressed()
    {
        GetTree().ChangeSceneToFile(ScenePath);
    }
}
