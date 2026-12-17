using Godot;
using System.Collections.Generic;

// =====================================================================================================
// MissionRunner — turns a MissionScript into enemy squads on the map ("layer 1" of the enemy AI).
//
// Main.cs creates one at the start of every battle. Start() queues every SquadSpec; Tick() (once per game
// tick) spawns each squad when its spawn delay has passed, so a mission can send attack waves.
// =====================================================================================================
public class MissionRunner
{
    private readonly List<SquadSpec> _pending = new List<SquadSpec>();

    // How many squads are still waiting to appear. Main.cs doesn't call the enemy "wiped out" while this is above 0.
    public int PendingCount
    {
        get { return _pending.Count; }
    }

    public void Start(Main main, MissionScript mission)
    {
        foreach (SquadSpec spec in mission.Squads)
        {
            if (spec == null) continue; // an empty slot in the Inspector list
            _pending.Add(spec);
        }
        foreach (SquadSpec spec in _pending)
        {
            if (spec.PartnerName != "" && !HasSquadNamed(spec.PartnerName)) GD.PushWarning("Mission: squad " + spec.SquadName + " names partner '" + spec.PartnerName + "' that does not exist");
        }
        Tick(main);
    }

    private bool HasSquadNamed(string name)
    {
        foreach (SquadSpec spec in _pending)
        {
            if (spec.SquadName == name) return true;
        }
        return false;
    }

    public void Tick(Main main)
    {
        for (int i = _pending.Count - 1; i >= 0; i--)
        {
            if (main.BattleTime >= _pending[i].SpawnDelaySeconds)
            {
                Spawn(main, _pending[i]);
                _pending.RemoveAt(i);
            }
        }
    }

    // Creates the soldiers of one squad (riflemen first, then machine gunners, then medics) in a block
    // around its spawn point, and hands the squad to SquadBrain.
    private void Spawn(Main main, SquadSpec spec)
    {
        int count = spec.Riflemen + spec.MachineGunners + spec.Medics;
        if (count <= 0) return;

        Squad squad = new Squad();
        squad.Name = spec.SquadName;
        squad.IsEnemy = true;
        squad.Order = spec.StartOrder;
        squad.TargetPoint = spec.TargetMeters * Map.CellPx;
        squad.HoldPoint = squad.TargetPoint;
        squad.TargetIsZone = spec.TargetIsZone && main.Zones.Count > 0;
        if (squad.TargetIsZone)
        {
            squad.Zone = main.Zones[Mathf.Clamp(spec.ZoneIndex, 0, main.Zones.Count - 1)];
            squad.HoldPoint = squad.Zone.Position;
        }
        squad.AreaRadiusPx = spec.AreaRadiusMeters * Map.CellPx;
        squad.TriggerDistancePx = spec.TriggerDistanceMeters * Map.CellPx;
        squad.RallyPoint = spec.RallyMeters * Map.CellPx;
        squad.IsReserve = spec.IsReserve;
        squad.PartnerName = spec.PartnerName;
        squad.FlankWaiting = spec.StartOrder == SquadOrder.Flank;
        squad.Route = new Vector2[spec.RouteMeters.Length];
        for (int i = 0; i < spec.RouteMeters.Length; i++) squad.Route[i] = spec.RouteMeters[i] * Map.CellPx;

        Node soldiersNode = main.GetNode("Soldiers");
        List<Vector2> slots = Formations.FormationSlots(spec.SpawnMeters * Map.CellPx, count);
        float health = 0;
        for (int i = 0; i < count; i++)
        {
            Soldier soldier = new Soldier();
            soldier.Position = main.Map.NearestWalkable(slots[i]);
            soldier.IsEnemy = true;
            soldier.UsesTree = true;
            soldier.Squad = squad;
            if (i < spec.Riflemen) soldier.Class = UnitClass.Rifleman;
            else if (i < spec.Riflemen + spec.MachineGunners) soldier.Class = UnitClass.MachineGunner;
            else soldier.Class = UnitClass.Medic;
            soldiersNode.AddChild(soldier); // Soldier._Ready runs now and loads its stats
            soldier.ShownToPlayer = false; // fog of war: hidden until spotted. Combat.ShowIfSpotted does not run while
            soldier.Visible = false;       // the game is paused for planning, so hide the enemy here from the start

            squad.Members.Add(soldier);
            health += soldier.Stats.MaxHealth;
        }
        squad.StartCount = count;
        squad.StartHealth = health;

        main.RegisterEnemySpawn(health, count);
        SquadBrain.Add(squad, main);
        if (main.BattleTime > 0) GameLog.Add("Enemy squad " + squad.Name + " arrives (" + count + " soldiers)");
    }
}
