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
        Events.Emit(Ev.ExecJoin, aid: Events.NextAid());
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
        return Exec.Run(Ev.ExecClickBuild, command.Aid, At(command.East, command.North), HandItem(),
            () => Building.Click(command.East, command.North));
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
        return Exec.Run(Ev.ExecClickObject, command.Aid, Player(), command.ItemId,
            () => Building.ClickObject(command.ItemId, command.Index));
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
        // proto: the planet travelled to
        return Exec.Run(Ev.ExecTravel, command.Aid, Player(), command.PlanetId, () => Activities.TravelTo(command.PlanetId));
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
        return Exec.Run(Ev.ExecDismantleAt, command.Aid, At(command.East, command.North), 0,
            () => Activities.DismantleAt(command.East, command.North));
    }

    public ActionResult Handle(OpenBuildingAt command)
    {
        return Items.OpenBuildingAt(command.East, command.North);
    }

    public ActionResult Handle(MoveStorage command)
    {
        // proto: 1 into the box, 0 out of it
        return Exec.Run(Ev.ExecMoveStorage, command.Aid, Player(), command.ToStorage ? 1 : 0,
            () => Items.MoveStorage(command.ToStorage));
    }

    public ActionResult Handle(DropItems command)
    {
        return Exec.Run(Ev.ExecDropItems, command.Aid, Player(), command.ItemId, () => Items.Drop(command.ItemId, command.Stacks));
    }

    public ActionResult Handle(PickUpItems command)
    {
        return Exec.Run(Ev.ExecPickUp, command.Aid, Player(), 0, () => Items.PickUp(command.RadiusM));
    }

    public ActionResult Handle(MoveToBelt command)
    {
        return Items.MoveToBelt(command.ItemId);
    }

    public ActionResult Handle(PutOnBelts command)
    {
        return Exec.Run(Ev.ExecPutOnBelts, command.Aid, Player(), command.ItemId,
            () => Items.PutOnBelts(command.ItemId, command.Count, command.RadiusM));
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
        return Exec.Run(Ev.ExecPasteBlueprint, command.Aid, At(command.East, command.North), 0,
            () => Blueprints.Paste(command.East, command.North));
    }

    public ActionResult Handle(DismantleArea command)
    {
        return Exec.Run(Ev.ExecDismantleArea, command.Aid, At(command.East, command.North), 0,
            () => Blueprints.DismantleArea(command.East, command.North));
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

    public Clock Handle(GetClock command)
    {
        var now = Events.NowNs();
        return new Clock
        {
            SwNs = now,
            UtcUs = Events.UtcUs(),
            Frame = FrameStatsCounter.LastFrame,
            Tick = System.Threading.Volatile.Read(ref FrameStatsCounter.LastTick),
            FrameSwNs = System.Threading.Volatile.Read(ref FrameStatsCounter.LastFrameSwNs),
            SwFrequency = System.Diagnostics.Stopwatch.Frequency,
            ClientIndex = Events.ClientIndex
        };
    }

    public AgentInfo Handle(GetAgentInfo command)
    {
        return new AgentInfo
        {
            Version = ScenarioAgent.Version,
            Mode = ScenarioAgent.Mode,
            ClientIndex = Events.ClientIndex,
            Features = ["events-v1", "barrier-v2", "watch-v1", "frame-stats-v1", "clock-v1", "set-inventory-v1", "exec-stamps-v1",
                "arrival-v1"],
            EventFile = ScenarioAgent.EventFile
        };
    }

    public Done Handle(SetClientIndex command)
    {
        if (command.Index is < 0 or > 127)
        {
            throw new System.ArgumentException("Index must be 0..127");
        }
        Events.ClientIndex = command.Index;
        return new Done();
    }

    public EventBatch Handle(TakeEvents command)
    {
        return Events.Take(command.AfterSeq, command.Max);
    }

    public FrameStats Handle(GetFrameStats command)
    {
        return FrameStatsCounter.Read();
    }

    public WatchResult Handle(Watch command)
    {
        return Watches.Add(command);
    }

    public Done Handle(Unwatch command)
    {
        Watches.Remove(command.Id);
        return new Done();
    }

    public ActionResult Handle(SetInventory command)
    {
        return Exec.Run(Ev.ExecSetInventory, command.Aid, Player(), 0, () => Setup.SetInventory(command.Items, command.ClearOthers));
    }

    private static Vector3? At(float east, float north)
    {
        return GameMain.mainPlayer == null ? null : Surface.Offset(east, north);
    }

    private static Vector3? Player()
    {
        return GameMain.mainPlayer?.position;
    }

    private static int HandItem()
    {
        return GameMain.mainPlayer?.inhandItemId ?? 0;
    }

    public static Phase GetPhase()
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
        var menuReady = DSPGame.IsMenuDemo && GameMain.isRunning && UIRoot.instance?.uiMainMenu != null && UIRoot.instance.uiMainMenu.active;
        return menuReady ? Phase.Menu : Phase.Starting;
    }
}
