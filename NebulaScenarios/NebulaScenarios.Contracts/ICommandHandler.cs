#region

using System.Collections.Generic;

#endregion

namespace NebulaScenarios.Contracts;

public interface ICommandHandler
{
    Status Handle(GetStatus command);
    Done Handle(HostNewGame command);
    Done Handle(JoinGame command);
    Done Handle(StartGame command);
    Done Handle(LeaveGame command);
    Snapshot Handle(GetSnapshot command);
    Done Handle(SendBarrier command);
    int Handle(GetBarrier command);
    List<string> Handle(TakeErrors command);
    Dictionary<int, int> Handle(GetInventory command);
    Done Handle(Quit command);
    int Handle(GiveItems command);
    Done Handle(UnlockItem command);
    string Handle(UnlockTech command);
    Done Handle(MovePlayer command);
    Ui Handle(GetUi command);
    Dictionary<int, int> Handle(GetBuildings command);
    Dictionary<string, string> Handle(GetStation command);
    ActionResult Handle(SelectBuilding command);
    ActionResult Handle(ClickBuild command);
    ActionResult Handle(SelectDismantle command);
    ActionResult Handle(SelectUpgrade command);
    ActionResult Handle(ClickObject command);
    ActionResult Handle(OpenStation command);
    ActionResult Handle(ChangeStation command);
    ActionResult Handle(SetStarmap command);
    ActionResult Handle(AddPlanetRoute command);
    List<PlanetInfo> Handle(GetPlanets command);
    ActionResult Handle(TravelToPlanet command);
    ActionResult Handle(MoveToStation command);
    ActionResult Handle(OpenStationAt command);
    Done Handle(CloseWindows command);
    ActionResult Handle(DismantleAt command);
    ActionResult Handle(OpenBuildingAt command);
    ActionResult Handle(MoveStorage command);
    ActionResult Handle(DropItems command);
    ActionResult Handle(PickUpItems command);
    ActionResult Handle(MoveToBelt command);
    ActionResult Handle(PutOnBelts command);
    Dictionary<int, int> Handle(CopyBlueprint command);
    ActionResult Handle(PasteBlueprint command);
    ActionResult Handle(SelectBlueprint command);
    ActionResult Handle(DismantleArea command);
    Dictionary<string, int> Handle(CountNear command);
    ActionResult Handle(ReloadFactory command);
    Dictionary<string, long> Handle(CollectGarbage command);
    Done Handle(TeleportTo command);
    Dictionary<string, string> Handle(GetStoragesNear command);
    Clock Handle(GetClock command);
    AgentInfo Handle(GetAgentInfo command);
    Done Handle(SetClientIndex command);
    EventBatch Handle(TakeEvents command);
    FrameStats Handle(GetFrameStats command);
    WatchResult Handle(Watch command);
    Done Handle(Unwatch command);
    ActionResult Handle(SetInventory command);
}
