#region

using System.Diagnostics;
using System.Threading;
using NebulaScenarios.Contracts;
using UnityEngine;

#endregion

namespace NebulaScenarios.Agent;

// Frame timing as the player at this peer feels it, counted once per frame from the agent's Update with no
// allocation: a frame interval histogram, hitches (a frame interval >= 100 ms) and sim stalls (frames go on but the
// game tick stays frozen >= 250 ms, e.g. Nebula's pause while a player joins). Only in a game: the menu and loading
// screens are not counted. Readers on other threads see plain 64-bit fields, which may be a frame apart.
public static class FrameStatsCounter
{
    public const long HitchNs = 100_000_000;
    public const long StallNs = 250_000_000;

    public static readonly int[] EdgesMs = [5, 10, 15, 17, 20, 25, 34, 50, 67, 100, 150, 250, 500, 1000, 2000, 5000];
    private static readonly long[] edgesNs = new long[16];
    private static readonly long[] hist = new long[17];

    private static long lastSwNs;
    private static long lastTick = -1;
    private static long tickChangedSwNs;
    private static int framesSinceTick;
    private static long frames, ticks, inGameNs, frameNsMax, hitches, stalls, stallNs, stallNowNs;
    private static long secondStartSwNs, secondStartTick;
    private static long upsMilli;

    public static volatile int LastFrame;
    public static long LastTick;
    public static long LastFrameSwNs;

    static FrameStatsCounter()
    {
        for (var i = 0; i < EdgesMs.Length; i++)
        {
            edgesNs[i] = EdgesMs[i] * 1_000_000L;
        }
    }

    // Once per frame on the main thread.
    public static void OnFrame(bool inGame)
    {
        var now = Events.ToNs(Stopwatch.GetTimestamp());
        var tick = GameMain.gameTick;
        LastFrame = Time.frameCount;
        Volatile.Write(ref LastTick, tick);
        Volatile.Write(ref LastFrameSwNs, now);
        var dt = lastSwNs == 0 ? 0 : now - lastSwNs;
        lastSwNs = now;
        if (!inGame || dt <= 0 || lastTick < 0)
        {
            // Start over on entering a game.
            lastTick = inGame ? tick : -1;
            tickChangedSwNs = now;
            framesSinceTick = 0;
            secondStartSwNs = now;
            secondStartTick = tick;
            Volatile.Write(ref stallNowNs, 0);
            return;
        }

        frames++;
        inGameNs += dt;
        var bucket = 0;
        while (bucket < edgesNs.Length && dt >= edgesNs[bucket])
        {
            bucket++;
        }
        hist[bucket]++;
        if (dt > frameNsMax)
        {
            frameNsMax = dt;
        }
        if (dt >= HitchNs)
        {
            hitches++;
            Events.Emit(Ev.Hitch, now, GameMain.localPlanet?.id ?? 0, false, default, 0, 0, dt, 0, 0);
        }

        if (tick != lastTick)
        {
            ticks += tick > lastTick ? tick - lastTick : 0;
            var frozen = now - tickChangedSwNs;
            // At least two frames without a tick: one long frame is a hitch, not a stall.
            if (frozen >= StallNs && framesSinceTick >= 2)
            {
                stalls++;
                stallNs += frozen;
                Events.Emit(Ev.SimStall, now, GameMain.localPlanet?.id ?? 0, false, default, 0, framesSinceTick, frozen, 0, 0);
            }
            lastTick = tick;
            tickChangedSwNs = now;
            framesSinceTick = 0;
            Volatile.Write(ref stallNowNs, 0);
        }
        else
        {
            framesSinceTick++;
            Volatile.Write(ref stallNowNs, now - tickChangedSwNs);
        }

        if (now - secondStartSwNs >= 1_000_000_000)
        {
            Volatile.Write(ref upsMilli, (tick - secondStartTick) * 1_000_000_000_000L / (now - secondStartSwNs));
            secondStartSwNs = now;
            secondStartTick = tick;
        }
    }

    public static FrameStats Read()
    {
        return new FrameStats
        {
            SwNs = Events.NowNs(),
            Frame = LastFrame,
            Tick = Volatile.Read(ref LastTick),
            Frames = Volatile.Read(ref frames),
            Ticks = Volatile.Read(ref ticks),
            InGameNs = Volatile.Read(ref inGameNs),
            FrameNsMax = Volatile.Read(ref frameNsMax),
            Hitches = Volatile.Read(ref hitches),
            Stalls = Volatile.Read(ref stalls),
            StallNs = Volatile.Read(ref stallNs),
            StallNowNs = Volatile.Read(ref stallNowNs),
            Ups = Volatile.Read(ref upsMilli) / 1000.0,
            HistEdgesMs = (int[])EdgesMs.Clone(),
            Hist = ReadHist()
        };
    }

    private static long[] ReadHist()
    {
        var copy = new long[hist.Length];
        for (var i = 0; i < hist.Length; i++)
        {
            copy[i] = Volatile.Read(ref hist[i]);
        }
        return copy;
    }
}
