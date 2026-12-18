#region

using System.Collections.Generic;
using System.Linq;
using NebulaModel;
using NebulaScenarios.Contracts;
using NebulaWorld;
using UnityEngine;

#endregion

namespace NebulaScenarios.Agent;

public class CommandHandler : ICommandHandler
{
    public Status Handle(GetStatus command)
    {
        var players = Multiplayer.IsActive ? Multiplayer.Session.Server?.Players : null;
        return new Status
        {
            Name = ScenarioAgent.InstanceName,
            Phase = GetPhase(),
            Role = !Multiplayer.IsActive ? Role.None : Multiplayer.Session.LocalPlayer.IsHost ? Role.Host : Role.Client,
            LocalPlanetId = GameMain.localPlanet?.id ?? 0,
            Position = GameMain.mainPlayer == null ? null : Surface.ToArray(GameMain.mainPlayer.position),
            Joining = players == null ? 0 : players.Pending.Count + players.Syncing.Count,
            Connected = players?.Connected.Count ?? 0,
            HandItem = GameMain.mainPlayer?.inhandItemId ?? 0,
            Tool = GameMain.mainPlayer?.controller?.actionBuild?.activeTool?.GetType().Name,
            StationWindow = Stations.Shown(),
            Travelling = GameMain.mainPlayer?.fastTravelling ?? false,
            StorageWindow = Items.StorageShown(),
            FreeSlots = GameMain.mainPlayer?.package?.grids.Take(GameMain.mainPlayer.package.size).Count(g => g.count == 0) ?? 0,
            FactoriesAskedAgain = FactoryReload.Requests,
            FactoriesImportedAgain = FactoryReload.Imports
        };
    }

    public Done Handle(HostNewGame command)
    {
        Config.Options.HostPort = command.Port;
        Menu.HostNewGame(command.Seed, command.StarCount);
        return new Done();
    }

    public Done Handle(JoinGame command)
    {
        Menu.JoinGame(command.Address);
        return new Done();
    }

    public Done Handle(StartGame command)
    {
        Menu.StartGame();
        return new Done();
    }

    public Done Handle(LeaveGame command)
    {
        Menu.LeaveGame();
        return new Done();
    }

    public Snapshot Handle(GetSnapshot command)
    {
        return GameState.Capture();
    }

    public Done Handle(SendBarrier command)
    {
        Barrier.Send(command.Id);
        return new Done();
    }

    public int Handle(GetBarrier command)
    {
        return Barrier.Reached;
    }

    public List<string> Handle(TakeErrors command)
    {
        return ScenarioAgent.Errors.Take();
    }

    public Dictionary<int, int> Handle(GetInventory command)
    {
        return GameState.Inventory();
    }

    public Done Handle(Quit command)
    {
        // After this reply went out.
        ScenarioAgent.RunOnMainThread(Application.Quit);
        return new Done();
    }

    public int Handle(GiveItems command)
    {
        return Setup.GiveItems(command.ItemId, command.Count);
    }

    public Done Handle(UnlockItem command)
    {
        Setup.UnlockItem(command.ItemId);
        return new Done();
    }

    public string Handle(UnlockTech command)
    {
        return Setup.UnlockTech(command.TechId);
    }

    public Done Handle(MovePlayer command)
    {
        Setup.MovePlayer(command.East, command.North);
        return new Done();
    }

    public Ui Handle(GetUi command)
    {
        return UiState.Capture();
    }

    public Dictionary<int, int> Handle(GetBuildings command)
    {
        return GameState.Buildings();
    }

    public Dictionary<string, string> Handle(GetStation command)
    {
        var factory = GameMain.localPlanet?.factory;
        var station = Stations.First(factory);
        return station == null ? [] : new Dictionary<string, string>(Stations.Read(factory, station));
    }

    public ActionResult Handle(SelectBuilding command)
    {
        return Building.Select(command.ItemId);
    }

    public ActionResult Handle(ClickBuild command)
    {
        return Building.Click(command.East, command.North);
    }

    public ActionResult Handle(SelectDismantle command)
    {
        return Building.SelectDismantle();
    }

    public ActionResult Handle(SelectUpgrade command)
    {
        return Building.SelectUpgrade();
    }

    public ActionResult Handle(ClickObject command)
    {
        return Building.ClickObject(command.ItemId, command.Index);
    }

    public ActionResult Handle(OpenStation command)
    {
        return Stations.Open();
    }

    public ActionResult Handle(ChangeStation command)
    {
        return Stations.Change(command.Setting, command.Value);
    }

    public ActionResult Handle(SetStarmap command)
    {
        return Routes.SetStarmap(command.Open);
    }

    public ActionResult Handle(AddPlanetRoute command)
    {
        return Routes.AddPlanetRoute(command.ItemId);
    }

    public List<PlanetInfo> Handle(GetPlanets command)
    {
        return Activities.Planets();
    }

    public ActionResult Handle(TravelToPlanet command)
    {
        return Activities.TravelTo(command.PlanetId);
    }

    public ActionResult Handle(MoveToStation command)
    {
        return Activities.MoveToStation(command.Index);
    }

    public ActionResult Handle(OpenStationAt command)
    {
        return Activities.OpenStation(command.Index);
    }

    public Done Handle(CloseWindows command)
    {
        Activities.CloseWindows();
        return new Done();
    }

    public ActionResult Handle(DismantleAt command)
    {
        return Activities.DismantleAt(command.East, command.North);
    }

    public ActionResult Handle(OpenBuildingAt command)
    {
        return Items.OpenBuildingAt(command.East, command.North);
    }

    public ActionResult Handle(MoveStorage command)
    {
        return Items.MoveStorage(command.ToStorage);
    }

    public ActionResult Handle(DropItems command)
    {
        return Items.Drop(command.ItemId, command.Stacks);
    }

    public ActionResult Handle(PickUpItems command)
    {
        return Items.PickUp(command.RadiusM);
    }

    public ActionResult Handle(MoveToBelt command)
    {
        return Items.MoveToBelt(command.ItemId);
    }

    public ActionResult Handle(PutOnBelts command)
    {
        return Items.PutOnBelts(command.ItemId, command.Count, command.RadiusM);
    }

    public Dictionary<int, int> Handle(CopyBlueprint command)
    {
        return Blueprints.Copy(command.ItemId, command.Index, command.RadiusM, command.MaxBuildings);
    }

    public ActionResult Handle(SelectBlueprint command)
    {
        return Blueprints.Select();
    }

    public ActionResult Handle(PasteBlueprint command)
    {
        return Blueprints.Paste(command.East, command.North);
    }

    public ActionResult Handle(DismantleArea command)
    {
        return Blueprints.DismantleArea(command.East, command.North);
    }

    public Dictionary<string, int> Handle(CountNear command)
    {
        return Blueprints.CountNear(command.East, command.North, command.RadiusM);
    }

    public ActionResult Handle(ReloadFactory command)
    {
        return FactoryReload.Mark(command.PlanetId);
    }

    public Dictionary<string, long> Handle(CollectGarbage command)
    {
        return FactoryReload.CollectGarbage();
    }

    public Done Handle(TeleportTo command)
    {
        Setup.TeleportTo(command.Position);
        return new Done();
    }

    public Dictionary<string, string> Handle(GetStoragesNear command)
    {
        return Items.StoragesNear(command.Position, command.RadiusM);
    }

    private static Phase GetPhase()
    {
        var inGame = !DSPGame.IsMenuDemo && GameMain.isRunning && GameMain.mainPlayer != null;
        if (inGame && (!Multiplayer.IsActive || Multiplayer.Session.IsGameLoaded))
        {
            return Phase.InGame;
        }
        if (Multiplayer.IsActive && Multiplayer.Session.IsInLobby)
        {
            return Phase.Lobby;
        }
        if (inGame || Multiplayer.IsActive || GameMain.isLoading)
        {
            return Phase.Loading;
        }
        // The menu opens before its background demo game runs; Nebula's menu actions need that game's data.
        var menuReady = DSPGame.IsMenuDemo && GameMain.isRunning && UIRoot.instance.uiMainMenu.active;
        return menuReady ? Phase.Menu : Phase.Starting;
    }
}
