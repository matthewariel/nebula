#region

using System.Collections.Generic;
using Newtonsoft.Json;

#endregion

namespace NebulaScenarios.Contracts;

// Instrumentation for dsp-lab's player-experience tests: an event stream stamped in the game at the moment a thing
// happens (Stopwatch time, frame, tick), watches that choose which game changes become events, frame statistics and
// a clock to line the agent's Stopwatch up with the runner's clock. Times are Stopwatch nanoseconds ("sw_ns") of the
// game process: one monotonic clock per machine under Wine, so two agents and the runner in one container share it.

// Commands the agent answers on its socket thread at once, without waiting for a frame of the main thread.
public interface ISocketThreadCommand;

// The agent's Stopwatch, frame and tick right now. Socket thread: bracket it with the runner's clock to get the
// offset between the two clocks.
public class GetClock : Command<Clock>, ISocketThreadCommand
{
    public override object Accept(ICommandHandler handler) => handler.Handle(this);
}

public class Clock
{
    // Stopwatch time in nanoseconds when the reply was made
    public long SwNs { get; set; }
    // Unix time in microseconds when the reply was made
    public long UtcUs { get; set; }
    // Frame and tick the main thread last started (Time.frameCount, GameMain.gameTick), and the Stopwatch time then
    public int Frame { get; set; }
    public long Tick { get; set; }
    public long FrameSwNs { get; set; }
    // Stopwatch ticks per second (10 000 000 under Wine: sw_ns = ticks * 100)
    public long SwFrequency { get; set; }
    public int ClientIndex { get; set; }
}

// Version, mode and features of the agent. Socket thread.
public class GetAgentInfo : Command<AgentInfo>, ISocketThreadCommand
{
    public override object Accept(ICommandHandler handler) => handler.Handle(this);
}

public class AgentInfo
{
    public string Version { get; set; }
    // "client" (started with -scenario-agent PORT) or "server" (a Nebula dedicated server with the agent in its plugins)
    public string Mode { get; set; }
    public int ClientIndex { get; set; }
    // e.g. "events-v1", "barrier-v2", "watch-v1", "frame-stats-v1", "clock-v1", "set-inventory-v1", "exec-stamps-v1"
    public List<string> Features { get; set; } = [];
    // Where a server-mode agent writes its events and frame statistics (null when it writes none)
    public string EventFile { get; set; }
}

// Sets the index that action ids carry (aid = ClientIndex << 24 | sequence) and barriers name as their sender, 0..127.
// Defaults: 0 on a server or host, else the trailing number of -scenario-name (client3 -> 3).
public class SetClientIndex : Command<Done>
{
    public int Index { get; set; }

    public override object Accept(ICommandHandler handler) => handler.Handle(this);
}

// Events with seq > AfterSeq, oldest first, at most Max (0: 4096). Socket thread. Reading does not remove them:
// the agent keeps the last 65536 events, so a reader retries with the same AfterSeq and several readers may read.
public class TakeEvents : Command<EventBatch>, ISocketThreadCommand
{
    public long AfterSeq { get; set; }
    public int Max { get; set; }

    public override object Accept(ICommandHandler handler) => handler.Handle(this);
}

public class EventBatch
{
    public int ClientIndex { get; set; }
    // seq of the newest event the agent has made
    public long HeadSeq { get; set; }
    // Pass as AfterSeq next time: the seq of the last event returned, or where reading stopped
    public long NextSeq { get; set; }
    // Events after AfterSeq that were overwritten before this read (the reader fell more than 65536 events behind)
    public long Dropped { get; set; }
    public List<AgentEvent> Events { get; set; } = [];
}

// One event, as the runner writes it to its event log. Names are the log's field names. Which fields mean what
// depends on ev; see the contracts document in dsp-data/research. Unused fields are 0, pos null.
public class AgentEvent
{
    [JsonProperty("seq")] public long Seq { get; set; }
    [JsonProperty("ev")] public string Ev { get; set; }
    // Action id: ClientIndex << 24 | sequence, for exec_* events and barriers (sender << 24 | barrier id & 0xFFFFFF)
    [JsonProperty("aid")] public int Aid { get; set; }
    [JsonProperty("sw_ns")] public long SwNs { get; set; }
    // Unix time in microseconds
    [JsonProperty("utc")] public long Utc { get; set; }
    [JsonProperty("frame")] public int Frame { get; set; }
    [JsonProperty("tick")] public long Tick { get; set; }
    [JsonProperty("planet")] public int Planet { get; set; }
    // [x, y, z] on the planet, as GetStatus gives positions
    [JsonProperty("pos")] public float[] Pos { get; set; }
    [JsonProperty("proto")] public int Proto { get; set; }
    [JsonProperty("id")] public int Id { get; set; }
    [JsonProperty("value")] public long Value { get; set; }
    [JsonProperty("aux")] public int Aux { get; set; }
}

// Cumulative frame statistics since the agent started; diff two readings for an interval. Socket thread.
public class GetFrameStats : Command<FrameStats>, ISocketThreadCommand
{
    public override object Accept(ICommandHandler handler) => handler.Handle(this);
}

public class FrameStats
{
    public long SwNs { get; set; }
    public int Frame { get; set; }
    public long Tick { get; set; }
    // Frames and game ticks counted while in a game (not in menus or loading screens), and the time they took
    public long Frames { get; set; }
    public long Ticks { get; set; }
    public long InGameNs { get; set; }
    // Longest frame interval in a game since the start
    public long FrameNsMax { get; set; }
    // Frame intervals >= 100 ms (each one is also a "hitch" event)
    public long Hitches { get; set; }
    // Game ticks frozen >= 250 ms while frames went on (each one is also a "sim_stall" event), and their total time
    public long Stalls { get; set; }
    public long StallNs { get; set; }
    // How long the tick has been frozen right now (0 when it moves)
    public long StallNowNs { get; set; }
    // Ticks in the last whole second
    public double Ups { get; set; }
    // Frame interval histogram: Hist[i] counts intervals below HistEdgesMs[i] (and not below the edge before);
    // the last bucket counts the rest
    public int[] HistEdgesMs { get; set; }
    public long[] Hist { get; set; }
}

// What a watch turns into events. Kinds:
//   "build"     prebuild_add/remove and entity_add/remove on PlanetId (-1: every planet) within RadiusM of Centre
//               (null Centre: the whole planet)
//   "storages"  storage events when an item count in a watched storage box changes. Ids: storage ids, or none and
//               Centre + RadiusM: the boxes there now
//   "stations"  station events for station slots, the same way (station ids of the planet)
//   "inventory" inventory events when an item count in the local player's inventory changes
//   "remote"    remote_pos events of the other players, 10 per second. Ids: Nebula player ids, none: all of them
// PlanetId 0: the local planet. At most 32 storages and stations over all watches.
public class Watch : Command<WatchResult>
{
    public string Kind { get; set; }
    public int PlanetId { get; set; }
    public float[] Centre { get; set; }
    public float RadiusM { get; set; }
    public int[] Ids { get; set; }

    public override object Accept(ICommandHandler handler) => handler.Handle(this);
}

public class WatchResult
{
    public int Id { get; set; }
    public string Kind { get; set; }
    public int PlanetId { get; set; }
    // The storages, stations or players watched
    public List<int> Ids { get; set; } = [];
    // The item counts at the start, "storage 12" -> {item: count}, so the first event has a baseline
    public Dictionary<string, Dictionary<int, int>> Counts { get; set; } = [];
}

// Ends watch Id; 0 ends every watch made by Watch.
public class Unwatch : Command<Done>
{
    public int Id { get; set; }

    public override object Accept(ICommandHandler handler) => handler.Handle(this);
}

// Sets the local player's inventory to exact counts: adds or takes the difference for each item of Items, and with
// ClearOthers takes every other item out. Setup shortcut (the game's own inventory calls). Count: items moved.
public class SetInventory : Command<ActionResult>
{
    public Dictionary<int, int> Items { get; set; } = [];
    public bool ClearOthers { get; set; }
    public int Aid { get; set; }

    public override object Accept(ICommandHandler handler) => handler.Handle(this);
}
