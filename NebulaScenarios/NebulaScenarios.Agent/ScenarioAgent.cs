#region

using System;
using System.Collections.Concurrent;
using System.IO;
using System.Text.RegularExpressions;
using BepInEx;
using BepInEx.Logging;
using HarmonyLib;
using NebulaAPI;
using NebulaWorld;
using UnityEngine;

#endregion

namespace NebulaScenarios.Agent;

// Drives one game instance for the scenario runner in NebulaScenarios/.
// Client mode: the game was started with -scenario-agent PORT -scenario-name NAME (inert without them).
// Server mode: a Nebula dedicated server (-nebula-server) with this plugin in its BepInEx plugins (a lab mod profile).
// It relays barriers and stamps what the host applies (builds on every planet, barriers, factory sends, frame stats)
// into an event file (-scenario-events PATH, default scenario-events.jsonl beside the -logFile). It takes no commands
// unless also given -scenario-agent PORT, and then only from localhost. Only the instrumentation is patched in: none
// of the player-input patches.
[BepInPlugin(PluginId, "NebulaScenarioAgent", Version)]
[BepInDependency("dsp.nebula-multiplayer")]
public class ScenarioAgent : BaseUnityPlugin
{
    public const string Version = "0.2.0";
    private const string PluginId = "dsp.nebula-multiplayer.scenario-agent";

    // Patches of the event stream, the only ones a server-mode agent applies.
    private static readonly Type[] instrumentation =
    [
        typeof(BuildEvents_Patch), typeof(Arrival.Request_Patch), typeof(Arrival.FragmentInfo_Patch),
        typeof(Arrival.Progress_Patch), typeof(Arrival.FactoryData_Patch), typeof(Arrival.Import_Patch),
        typeof(Arrival.HostFactory_Patch)
    ];

    private static readonly ConcurrentQueue<Action> mainThreadQueue = new();
    private ControlServer controlServer;
    private EventSink eventSink;
    private int instrumentationErrors;

    public static string InstanceName { get; private set; }
    public static string Mode { get; private set; }
    public static string EventFile { get; private set; }
    public static ManualLogSource Log { get; private set; }
    public static ErrorLog Errors { get; } = new();

    private void Awake()
    {
        Log = Logger;
        var hasPort = int.TryParse(GetArg("-scenario-agent"), out var port);
        var server = Multiplayer.IsDedicated || Array.IndexOf(Environment.GetCommandLineArgs(), "-nebula-server") >= 0;
        if (!hasPort && !server)
        {
            Logger.LogInfo("No -scenario-agent PORT given, staying inactive");
            enabled = false;
            return;
        }
        Events.SetMainThread();
        Mode = server ? "server" : "client";
        InstanceName = GetArg("-scenario-name") ?? (server ? "server" : $"agent{port}");
        Events.ClientIndex = server ? 0 : IndexFromName(InstanceName);
        NebulaModAPI.RegisterPackets(typeof(ScenarioAgent).Assembly);
        if (server)
        {
            var harmony = new Harmony(PluginId);
            foreach (var type in instrumentation)
            {
                harmony.CreateClassProcessor(type).Patch();
            }
            Watches.WatchAllBuilds();
            EventFile = GetArg("-scenario-events") ?? DefaultEventFile();
        }
        else
        {
            NebulaModel.Config.Options.Nickname = InstanceName;
            Harmony.CreateAndPatchAll(typeof(ScenarioAgent).Assembly, PluginId);
            EventFile = GetArg("-scenario-events");
        }
        if (EventFile != null)
        {
            eventSink = new EventSink(EventFile);
        }
        Events.Emit(Ev.AgentStart, value: System.Diagnostics.Stopwatch.Frequency, aux: server ? 1 : 0);

        // Peers that lose focus must keep simulating.
        Application.runInBackground = true;
        if (hasPort)
        {
            BepInEx.Logging.Logger.Listeners.Add(Errors);
            controlServer = new ControlServer(port, new CommandHandler());
        }
        Logger.LogInfo($"Scenario agent {Version} {InstanceName} ({Mode}, client index {Events.ClientIndex})" +
                       (hasPort ? $" on localhost port {port}" : ", no control port") +
                       (EventFile != null ? $", events to {EventFile}" : ""));
    }

    private void Update()
    {
        try
        {
            var phase = CommandHandler.GetPhase();
            // A dedicated server may have no player of its own; it is in its game once the game runs.
            var inGame = phase == Contracts.Phase.InGame ||
                         Mode == "server" && GameMain.isRunning && !DSPGame.IsMenuDemo && !GameMain.isLoading;
            FrameStatsCounter.OnFrame(inGame);
            Arrival.OnFrame((int)phase);
            if (inGame)
            {
                Watches.OnFrame(FrameStatsCounter.LastFrameSwNs);
            }
        }
        catch (Exception ex)
        {
            // The instrumentation must never break a frame; the first five failures are logged.
            if (instrumentationErrors++ < 5)
            {
                Logger.LogWarning($"Scenario agent instrumentation: {ex}");
            }
        }
        // One per frame, as a player acts: the game's update and late update run between two commands.
        if (mainThreadQueue.TryDequeue(out var action))
        {
            action();
        }
    }

    private void OnDestroy()
    {
        controlServer?.Dispose();
        eventSink?.Dispose();
    }

    public static void RunOnMainThread(Action action)
    {
        mainThreadQueue.Enqueue(action);
    }

    // client3 -> 3; no trailing number -> 1
    public static int IndexFromName(string name)
    {
        var match = Regex.Match(name ?? "", @"(\d+)$");
        return match.Success && int.TryParse(match.Groups[1].Value, out var n) ? n & 0x7F : 1;
    }

    private static string DefaultEventFile()
    {
        var logFile = GetArg("-logFile");
        var dir = string.IsNullOrEmpty(logFile) ? Paths.BepInExRootPath : Path.GetDirectoryName(logFile);
        return Path.Combine(dir ?? Paths.BepInExRootPath, "scenario-events.jsonl");
    }

    private static string GetArg(string name)
    {
        var args = Environment.GetCommandLineArgs();
        var i = Array.IndexOf(args, name);
        return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
    }
}
