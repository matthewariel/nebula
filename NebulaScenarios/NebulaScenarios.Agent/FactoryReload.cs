#region

using System.Collections.Generic;
using HarmonyLib;
using NebulaModel.Packets.Planet;
using NebulaScenarios.Contracts;
using NebulaWorld;

#endregion

namespace NebulaScenarios.Agent;

// Makes the host send a factory again on the next visit. A Nebula client asks the host for a planet's factory only
// while it has none (PlanetModelingManager_Patch.RequestLoadPlanetFactory_Prefix); later visits reuse its own copy,
// which the game keeps after leaving (PlanetData.UnloadFactory frees the display, not the data). For a marked planet
// this asks for the factory although the client has it. When the host's copy is there, the game's factory loader
// would skip the import (it calls GetOrCreateFactory only while planet.factory is null), so the import is called
// here first: Nebula's GameData_Patch.GetOrCreateFactory_Prefix reads the host's bytes into the same factory slot
// (its planet.factory != null branch). The load then goes on as on a first visit. Lab use only: a real client never
// does this.
[HarmonyPatch]
public static class FactoryReload
{
    private static readonly HashSet<int> marked = [];
    private static readonly HashSet<int> asked = [];

    public static int Requests { get; private set; }

    // Asked the host again and waiting for its copy
    public static bool IsAsked(int planetId)
    {
        return asked.Contains(planetId);
    }

    public static ActionResult Mark(int planetId)
    {
        var planet = GameMain.galaxy.PlanetById(planetId);
        if (planet == null)
        {
            return ActionResult.Of(Outcome.Missing, $"no planet {planetId}");
        }
        if (!Multiplayer.IsActive || Multiplayer.Session.LocalPlayer.IsHost)
        {
            return ActionResult.Of(Outcome.Rejected, "only a client asks the host for factories");
        }
        if (planet == GameMain.localPlanet || planet.factoryLoaded || planet.factoryLoading)
        {
            return ActionResult.Of(Outcome.Rejected, "the player is on the planet; leave it first");
        }
        if (planet.factory == null)
        {
            return ActionResult.Of(Outcome.Rejected, "never loaded here; the next visit asks the host anyway");
        }
        marked.Add(planetId);
        return ActionResult.Of(Outcome.Done);
    }

    public static int Imports { get; private set; }

    public static Dictionary<string, long> CollectGarbage()
    {
        var process = System.Diagnostics.Process.GetCurrentProcess();
        var result = new Dictionary<string, long>
        {
            ["heap_before"] = System.GC.GetTotalMemory(false),
            ["private_before"] = process.PrivateMemorySize64,
            ["working_set_before"] = process.WorkingSet64
        };
        UnityEngine.Resources.UnloadUnusedAssets();
        System.GC.Collect();
        System.GC.WaitForPendingFinalizers();
        System.GC.Collect();
        process.Refresh();
        result["heap_after"] = System.GC.GetTotalMemory(false);
        result["private_after"] = process.PrivateMemorySize64;
        result["working_set_after"] = process.WorkingSet64;
        return result;
    }

    // Before Nebula's prefix, which then sees factoryLoading and leaves the request to us.
    [HarmonyPatch(typeof(PlanetModelingManager), nameof(PlanetModelingManager.RequestLoadPlanetFactory))]
    [HarmonyPrefix]
    [HarmonyPriority(Priority.First)]
    public static void Request_Prefix(PlanetData planet)
    {
        if (!Multiplayer.IsActive || Multiplayer.Session.LocalPlayer.IsHost || planet.factory == null ||
            planet.factoryLoaded || planet.factoryLoading || !marked.Remove(planet.id))
        {
            return;
        }
        planet.factoryLoading = true;
        asked.Add(planet.id);
        Requests++;
        ScenarioAgent.Log.LogInfo($"Asking the host again for the factory of {planet.displayName} (ID: {planet.id})");
        Multiplayer.Session.Network.SendPacket(new FactoryLoadRequest(planet.id));
    }

    // Stage 0 of the game's factory loader, once the host's copy arrived (Nebula's FactoryDataProcessor queues the
    // planet then): import it into the factory the client has.
    [HarmonyPatch(typeof(PlanetModelingManager), "LoadingPlanetFactoryMain")]
    [HarmonyPrefix]
    public static void Load_Prefix(PlanetData planet)
    {
        if (PlanetModelingManager.currentFactingStage != 0 || planet.factory == null || !asked.Contains(planet.id) ||
            !Multiplayer.IsActive || !Multiplayer.Session.Planets.PendingFactories.ContainsKey(planet.id))
        {
            return;
        }
        asked.Remove(planet.id);
        GameMain.data.GetOrCreateFactory(planet);
        Imports++;
        ScenarioAgent.Log.LogInfo($"Imported the host's factory of {planet.displayName} (ID: {planet.id}) again");
    }
}
