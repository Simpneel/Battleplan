using Godot;
using System.Linq;

public partial class Main : Node2D
{
    private const int SoldiersPerSide = 15;

    public override void _Ready()
    {
        var map = GetNode<Map>("Map");
        var soldiers = GetNode("Soldiers");
        // Spawn areas in opposite corners. Classes (10 rifle, 3 MG, 2 medic) arrive with combat.
        foreach (var slot in SelectionManager.FormationSlots(new Vector2(200, 1400), SoldiersPerSide))
            soldiers.AddChild(new Soldier { Position = slot, Map = map });
        foreach (var slot in SelectionManager.FormationSlots(new Vector2(1400, 200), SoldiersPerSide))
            soldiers.AddChild(new Soldier { Position = slot, Map = map, IsEnemy = true });

        if (OS.IsDebugBuild()) SelfCheck(map);
    }

    private static void SelfCheck(Map map)
    {
        var slots = SelectionManager.FormationSlots(Vector2.Zero, SoldiersPerSide);
        if (slots.Count != SoldiersPerSide || slots.Distinct().Count() != SoldiersPerSide)
            GD.PushError("Self-check: formation slots are wrong");

        var buildingCentre = new Vector2(620, 640); // inside the first obstacle in Main.tscn
        if (map.IsWalkable(buildingCentre)) GD.PushError("Self-check: obstacle not marked solid");
        var path = map.FindPath(new Vector2(200, 1400), buildingCentre);
        if (path.Length == 0 || !path.All(map.IsWalkable))
            GD.PushError("Self-check: path into an obstacle is empty or crosses a solid cell");
    }
}
