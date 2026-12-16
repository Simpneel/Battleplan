using Godot;

// =====================================================================================================
// MissionScript — what the enemy brings to one battle: a list of squads (SquadSpec), each with its
// starting place, first order and optional spawn delay. This is "layer 1" of the enemy AI.
//
// Edit data/missions/skirmish.tres in the Inspector to change the fight. Later missions are more files
// like it (defence waves = squads with spawn delays; attack missions = squads that Hold or Ambush).
// =====================================================================================================
[GlobalClass]
public partial class MissionScript : Resource
{
    [Export] public Godot.Collections.Array<SquadSpec> Squads = new Godot.Collections.Array<SquadSpec>();
}
