#region

using System.Collections.Generic;
using System.Linq;
using NebulaScenarios.Contracts;

#endregion

namespace NebulaScenarios.Agent;

// What scripted benchmark players do to keep a host busy: travel between planets, open stations, tear down what
// they built. Travel and station moves are setup shortcuts; the rest goes through the game's own tools and windows.
public static class Activities
{
    private const double MetersPerLightYear = 2400000.0;

    public static List<PlanetInfo> Planets()
    {
        var stations = new Dictionary<int, int>();
        var transport = GameMain.data.galacticTransport;
        for (var i = 1; i < transport.stationCursor; i++)
        {
            var station = transport.stationPool[i];
            if (station != null && station.gid == i)
            {
                stations[station.planetId] = stations.TryGetValue(station.planetId, out var n) ? n + 1 : 1;
            }
        }
        var from = GameMain.mainPlayer.uPosition;
        var galaxy = GameMain.galaxy;
        return galaxy.stars.Take(galaxy.starCount)
            .SelectMany(star => star.planets.Take(star.planetCount))
            .Select(planet => new PlanetInfo
            {
                Id = planet.id,
                StarId = planet.star.id,
                Name = planet.displayName,
                Gas = planet.type == EPlanetType.Gas,
                Stations = stations.TryGetValue(planet.id, out var n) ? n : 0,
                FactoryLoaded = planet.factoryLoaded,
                Entities = planet.factory?.entityCount ?? 0,
                Distance = (planet.uPosition - from).magnitude / MetersPerLightYear
            })
            .ToList();
    }

    // The sandbox starmap's fast travel without its sandbox check. The game moves the player on its next ticks
    // and lands it once the planet's factory is loaded, which on a client means: once the host sent it.
    public static ActionResult TravelTo(int planetId)
    {
        var planet = GameMain.galaxy.PlanetById(planetId);
        if (planet == null)
        {
            return ActionResult.Of(Outcome.Missing, $"no planet {planetId}");
        }
        var player = GameMain.mainPlayer;
        if (player.fastTravelling || player.warping)
        {
            return ActionResult.Of(Outcome.Rejected, player.warping ? "warping" : "already travelling");
        }
        player.controller.actionSail.StartFastTravelToPlanet(planet);
        return ActionResult.Of(Outcome.Done);
    }

    public static ActionResult MoveToStation(int index)
    {
        var factory = GameMain.localPlanet?.factory;
        var station = Station(factory, index);
        if (station == null)
        {
            return ActionResult.Of(Outcome.Missing, $"no station {index} on the local planet");
        }
        // Beside it rather than on its roof: the globe map's teleport, a few meters to the side.
        var pos = factory.entityPool[station.entityId].pos;
        var up = pos.normalized;
        var side = UnityEngine.Vector3.Cross(up, UnityEngine.Vector3.up).normalized;
        if (side.sqrMagnitude < 0.5f)
        {
            side = UnityEngine.Vector3.Cross(up, UnityEngine.Vector3.right).normalized;
        }
        UIRoot.instance.uiGame.globemap.LocalPlanetTeleport(pos + side * 8f);
        return ActionResult.Of(Outcome.Done);
    }

    public static ActionResult OpenStation(int index)
    {
        var factory = GameMain.localPlanet?.factory;
        var station = Station(factory, index);
        if (station == null)
        {
            return ActionResult.Of(Outcome.Missing, $"no station {index} on the local planet");
        }
        var inspect = GameMain.mainPlayer.controller.actionInspect;
        inspect.SetInspectee(EObjectType.None, station.entityId);
        return inspect.inspectId == station.entityId
            ? ActionResult.Of(Outcome.Done)
            : ActionResult.Of(Outcome.Rejected, "the station is out of reach");
    }

    public static void CloseWindows()
    {
        GameMain.mainPlayer.controller.actionInspect.InspectNothing();
        UIRoot.instance.uiGame.ShutAllFunctionWindow();
    }

    public static ActionResult DismantleAt(float east, float north)
    {
        var actionBuild = GameMain.mainPlayer.controller.actionBuild;
        var tool = actionBuild.activeTool;
        if (tool != actionBuild.dismantleTool)
        {
            return ActionResult.Of(Outcome.Missing, $"build tool {tool?.GetType().Name ?? "none"} is active");
        }
        actionBuild.dismantleTool.cursorType = 0;     // one building at a time (DismantleArea leaves the area brush on)
        using var pointer = new Pointer(Pointer.Above(Surface.Offset(east, north)));
        // The tool acts on the press and clears its previews then; read them while hovering before.
        pointer.Hover(tool);
        var targets = tool.buildPreviews.Count;
        var refused = tool.buildPreviews.Select(p => p.condition).Where(c => c != EBuildCondition.Ok).Distinct().ToList();
        pointer.Press(tool);
        pointer.Release(tool);
        return targets == 0 ? ActionResult.Of(Outcome.Missing, "nothing under the cursor")
            : refused.Count > 0 ? ActionResult.Of(Outcome.Rejected, string.Join(", ", refused))
            : ActionResult.Of(Outcome.Done);
    }

    // The Index-th station of the planet by station id, null if there are fewer.
    private static StationComponent Station(PlanetFactory factory, int index)
    {
        return factory?.transport.stationPool.Where(station => station != null && station.id > 0).Skip(index).FirstOrDefault();
    }
}
