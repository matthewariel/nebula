#region

using System;
using System.Diagnostics;
using System.Threading;
using NebulaScenarios.Contracts;
using UnityEngine;

#endregion

namespace NebulaScenarios.Agent;

// The agent's event stream: the last 65536 events (EventRing), stamped where they happen with the Stopwatch, frame
// and tick. Emitting allocates nothing.
public static class Events
{
    private static readonly EventRing ring = new();
    private static int actionSeq;
    private static int mainThreadId = -1;

    // Stopwatch ticks per second; 10 MHz under Wine, where a tick is exactly 100 ns
    private static readonly long frequency = Stopwatch.Frequency;

    public static int ClientIndex { get; set; }
    public static long Head => ring.Head;

    // Called once from the main thread.
    public static void SetMainThread()
    {
        mainThreadId = Thread.CurrentThread.ManagedThreadId;
    }

    public static long NowNs()
    {
        return ToNs(Stopwatch.GetTimestamp());
    }

    public static long ToNs(long ticks)
    {
        return frequency == 10_000_000 ? ticks * 100 : ticks / frequency * 1_000_000_000 + ticks % frequency * 1_000_000_000 / frequency;
    }

    public static long UtcUs()
    {
        return (DateTime.UtcNow.Ticks - 621355968000000000L) / 10;
    }

    public static int NextAid()
    {
        return EventRing.Aid(ClientIndex, Interlocked.Increment(ref actionSeq));
    }

    public static int Aid(int index, int seq)
    {
        return EventRing.Aid(index, seq);
    }

    public static bool OnMainThread => Thread.CurrentThread.ManagedThreadId == mainThreadId;

    // Frame of the caller: Time.frameCount on the main thread, else the frame the main thread last started.
    public static int Frame => OnMainThread ? Time.frameCount : FrameStatsCounter.LastFrame;

    public static long Emit(Ev ev, int planet = 0, int proto = 0, int id = 0, long value = 0, int aid = 0, int aux = 0)
    {
        return Emit(ev, NowNs(), planet, false, default, proto, id, value, aid, aux);
    }

    public static long Emit(Ev ev, int planet, Vector3 pos, int proto = 0, int id = 0, long value = 0, int aid = 0, int aux = 0)
    {
        return Emit(ev, NowNs(), planet, true, pos, proto, id, value, aid, aux);
    }

    public static long Emit(Ev ev, long swNs, int planet, bool hasPos, Vector3 pos, int proto, int id, long value, int aid,
        int aux)
    {
        var record = new EventRecord
        {
            Ev = ev,
            Aid = aid,
            SwNs = swNs,
            Utc = UtcUs(),
            Frame = Frame,
            Tick = GameMain.gameTick,
            Planet = planet,
            HasPos = hasPos,
            X = pos.x,
            Y = pos.y,
            Z = pos.z,
            Proto = proto,
            Id = id,
            Value = value,
            Aux = aux
        };
        return ring.Write(record);
    }

    public static EventBatch Take(long afterSeq, int max)
    {
        var batch = ring.Take(afterSeq, max);
        batch.ClientIndex = ClientIndex;
        return batch;
    }
}
