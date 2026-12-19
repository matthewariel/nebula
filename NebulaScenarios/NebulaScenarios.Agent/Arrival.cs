#region

using System.Reflection;
using HarmonyLib;
using NebulaModel.Packets.Planet;
using NebulaWorld;

#endregion

namespace NebulaScenarios.Agent;

// Phases of a client's arrival at a planet whose factory comes from the host (PX-3), and of joining a game (PX-6):
//   arr_request      the client asks the host for the factory (value 1) or loads its own copy (value 0)
//   arr_info         the host's size announcement arrived: the host has exported the factory and the data follows
//   arr_first_bytes  the first progress of the download seen (Nebula samples it a few times a second)
//   arr_data         the whole factory arrived (value: bytes)
//   arr_import       the client imported it (value: import time in ns)
//   arr_loaded       first frame with the planet's factory loaded
// On the host: host_factory_req when a client's request is processed, host_factory_sent after the export and send
// (value: their time in ns). Phase changes (menu, lobby, loading, in game) are "phase" events; on a host, changes in
// the joining and connected player counts are "peers" events.
public static class Arrival
{
    private static int pendingPlanet;
    private static bool sawBytes;
    private static long importStartNs;
    private static int lastPhase = -1;
    private static int lastJoining = -1, lastConnected = -1;

    public static void Requested(PlanetData planet, bool network)
    {
        pendingPlanet = planet.id;
        sawBytes = false;
        Events.Emit(Ev.ArrRequest, planet.id, value: network ? 1 : 0);
    }

    // Once per frame on the main thread.
    public static void OnFrame(int phase)
    {
        if (phase != lastPhase)
        {
            Events.Emit(Ev.Phase, GameMain.localPlanet?.id ?? 0, value: phase, aux: lastPhase);
            lastPhase = phase;
        }
        if (pendingPlanet != 0)
        {
            var planet = GameMain.galaxy?.PlanetById(pendingPlanet);
            if (planet == null)
            {
                pendingPlanet = 0;
            }
            else if (planet.factoryLoaded)
            {
                Events.Emit(Ev.ArrLoaded, pendingPlanet);
                pendingPlanet = 0;
            }
        }
        if (Multiplayer.IsActive && Multiplayer.Session.LocalPlayer.IsHost && Multiplayer.Session.Server?.Players != null)
        {
            var players = Multiplayer.Session.Server.Players;
            var joining = players.Pending.Count + players.Syncing.Count;
            var connected = players.Connected.Count;
            if (joining != lastJoining || connected != lastConnected)
            {
                Events.Emit(Ev.Peers, value: connected, aux: joining);
                lastJoining = joining;
                lastConnected = connected;
            }
        }
    }

    // ProcessPacket of a Nebula packet processor (NebulaNetwork, which the agent does not reference).
    private static MethodBase Processor(string typeName)
    {
        return AccessTools.DeclaredMethod(AccessTools.TypeByName(typeName), "ProcessPacket");
    }

    private static bool IsClient => Multiplayer.IsActive && !Multiplayer.Session.LocalPlayer.IsHost;

    [HarmonyPatch(typeof(PlanetModelingManager), nameof(PlanetModelingManager.RequestLoadPlanetFactory))]
    public static class Request_Patch
    {
        // Before Nebula's prefix and FactoryReload's, which set factoryLoading.
        [HarmonyPrefix]
        [HarmonyPriority(Priority.First + 100)]
        public static void Prefix(PlanetData planet, out bool __state)
        {
            __state = planet.factoryLoading || planet.factoryLoaded;
        }

        [HarmonyPostfix]
        public static void Postfix(PlanetData planet, bool __state)
        {
            if (!__state && planet.factoryLoading && IsClient)
            {
                Requested(planet, planet.factory == null || FactoryReload.IsAsked(planet.id));
            }
        }
    }

    [HarmonyPatch]
    public static class FragmentInfo_Patch
    {
        private static MethodBase TargetMethod()
        {
            return Processor("NebulaNetwork.PacketProcessors.GameStates.FragmentInfoProcessor");
        }

        [HarmonyPostfix]
        public static void Postfix()
        {
            if (IsClient)
            {
                sawBytes = false;
                Events.Emit(Ev.ArrInfo, pendingPlanet, value: NebulaWorld.GameStates.GameStatesManager.FragmentSize);
            }
        }
    }

    [HarmonyPatch(typeof(NebulaWorld.GameStates.GameStatesManager), nameof(NebulaWorld.GameStates.GameStatesManager.UpdateBufferLength))]
    public static class Progress_Patch
    {
        [HarmonyPostfix]
        public static void Postfix(int length)
        {
            if (!sawBytes && length > 0)
            {
                sawBytes = true;
                Events.Emit(Ev.ArrFirstBytes, pendingPlanet, value: length);
            }
        }
    }

    [HarmonyPatch]
    public static class FactoryData_Patch
    {
        private static MethodBase TargetMethod()
        {
            return Processor("NebulaNetwork.PacketProcessors.Planet.FactoryDataProcessor");
        }

        [HarmonyPrefix]
        public static void Prefix(FactoryData packet)
        {
            if (IsClient)
            {
                Events.Emit(Ev.ArrData, packet.PlanetId, value: packet.BinaryData?.Length ?? 0);
            }
        }
    }

    [HarmonyPatch(typeof(GameData), nameof(GameData.GetOrCreateFactory))]
    public static class Import_Patch
    {
        [HarmonyPrefix]
        [HarmonyPriority(Priority.First + 100)]
        public static void Prefix(PlanetData planet, out bool __state)
        {
            __state = IsClient && Multiplayer.Session.Planets.PendingFactories.ContainsKey(planet.id);
            if (__state)
            {
                importStartNs = Events.NowNs();
            }
        }

        [HarmonyPostfix]
        public static void Postfix(PlanetData planet, bool __state)
        {
            if (__state)
            {
                Events.Emit(Ev.ArrImport, planet.id, value: Events.NowNs() - importStartNs);
                pendingPlanet = planet.id;
            }
        }
    }

    [HarmonyPatch]
    public static class HostFactory_Patch
    {
        private static MethodBase TargetMethod()
        {
            return Processor("NebulaNetwork.PacketProcessors.Planet.FactoryLoadRequestProcessor");
        }

        [HarmonyPrefix]
        public static void Prefix(FactoryLoadRequest packet, out long __state)
        {
            __state = 0;
            if (Multiplayer.IsActive && Multiplayer.Session.LocalPlayer.IsHost)
            {
                __state = Events.NowNs();
                Events.Emit(Ev.HostFactoryReq, packet.PlanetID);
            }
        }

        [HarmonyPostfix]
        public static void Postfix(FactoryLoadRequest packet, long __state)
        {
            if (__state != 0)
            {
                Events.Emit(Ev.HostFactorySent, packet.PlanetID, value: Events.NowNs() - __state);
            }
        }
    }
}
