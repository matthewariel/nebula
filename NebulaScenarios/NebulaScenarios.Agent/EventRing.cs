#region

using System;
using System.Threading;
using NebulaScenarios.Contracts;

#endregion

namespace NebulaScenarios.Agent;

// Kinds of events; their names in the stream are EventRing.Names, in the same order.
public enum Ev : byte
{
    None,
    AgentStart,
    Phase,
    Peers,
    ExecClickBuild,
    ExecDismantleAt,
    ExecMoveStorage,
    ExecPutOnBelts,
    ExecPasteBlueprint,
    ExecTravel,
    ExecSetInventory,
    ExecJoin,
    ExecDismantleArea,
    ExecClickObject,
    ExecDropItems,
    ExecPickUp,
    BarrierSend,
    BarrierRelay,
    BarrierReach,
    PrebuildAdd,
    PrebuildRemove,
    EntityAdd,
    EntityRemove,
    Storage,
    Station,
    Inventory,
    RemotePos,
    Hitch,
    SimStall,
    ArrRequest,
    ArrInfo,
    ArrFirstBytes,
    ArrData,
    ArrImport,
    ArrLoaded,
    HostFactoryReq,
    HostFactorySent
}

// One event as the ring keeps it.
public struct EventRecord
{
    public Ev Ev;
    public bool HasPos;
    public int Aid;
    public long SwNs;
    public long Utc;
    public int Frame;
    public long Tick;
    public int Planet;
    public float X, Y, Z;
    public int Proto;
    public int Id;
    public long Value;
    public int Aux;
}

// The last Capacity events. Writers on any thread take a seq with one interlocked add and publish their slot seqlock
// style (the slot's seq is negative while it is written); readers copy what is published, check the seq again, and
// never block a writer. Writing allocates nothing. Pure .NET, so the runner's tests compile it too.
public sealed class EventRing(int capacityPow2 = 1 << 16)
{
    public static readonly string[] Names =
    [
        "none", "agent_start", "phase", "peers", "exec_click_build", "exec_dismantle_at", "exec_move_storage",
        "exec_put_on_belts", "exec_paste_blueprint", "exec_travel", "exec_set_inventory", "exec_join",
        "exec_dismantle_area", "exec_click_object", "exec_drop_items", "exec_pick_up", "barrier_send", "barrier_relay",
        "barrier_reach", "prebuild_add", "prebuild_remove", "entity_add", "entity_remove", "storage", "station",
        "inventory", "remote_pos", "hitch", "sim_stall", "arr_request", "arr_info", "arr_first_bytes", "arr_data",
        "arr_import", "arr_loaded", "host_factory_req", "host_factory_sent"
    ];

    private readonly Slot[] slots = (capacityPow2 & capacityPow2 - 1) == 0 && capacityPow2 > 0
        ? new Slot[capacityPow2]
        : throw new ArgumentException("capacity must be a power of two");
    private long head;

    public int Capacity => slots.Length;
    public long Head => Volatile.Read(ref head);

    public long Write(in EventRecord record)
    {
        var seq = Interlocked.Increment(ref head);
        ref var slot = ref slots[seq & slots.Length - 1];
        Interlocked.Exchange(ref slot.Seq, -seq);
        slot.Record = record;
        Volatile.Write(ref slot.Seq, seq);
        return seq;
    }

    // Events with seq > afterSeq, oldest first, at most max (0: 4096).
    public EventBatch Take(long afterSeq, int max)
    {
        max = max <= 0 ? 4096 : Math.Min(max, slots.Length);
        var batch = new EventBatch();
        var top = Head;
        // Past the head: the agent started again (its seq starts at 1), so from the start.
        afterSeq = afterSeq > top ? 0 : Math.Max(0, afterSeq);
        var oldest = Math.Max(1, top - slots.Length + 1);
        var next = Math.Max(afterSeq + 1, oldest);
        batch.Dropped = next - (afterSeq + 1);
        batch.NextSeq = Math.Min(next - 1, top);
        for (var seq = next; seq <= top && batch.Events.Count < max; seq++)
        {
            ref var slot = ref slots[seq & slots.Length - 1];
            var before = Volatile.Read(ref slot.Seq);
            if (before != seq)
            {
                if (before > seq || -before > seq)
                {
                    // Overwritten meanwhile: lost
                    batch.Dropped++;
                    batch.NextSeq = seq;
                    continue;
                }
                // Not published yet; the next read gets it.
                break;
            }
            var copy = slot.Record;
            Thread.MemoryBarrier();
            if (Volatile.Read(ref slot.Seq) != seq)
            {
                batch.Dropped++;
                batch.NextSeq = seq;
                continue;
            }
            batch.Events.Add(ToContract(seq, copy));
            batch.NextSeq = seq;
        }
        batch.HeadSeq = top;
        return batch;
    }

    public static AgentEvent ToContract(long seq, in EventRecord r)
    {
        return new AgentEvent
        {
            Seq = seq,
            Ev = (int)r.Ev < Names.Length ? Names[(int)r.Ev] : r.Ev.ToString(),
            Aid = r.Aid,
            SwNs = r.SwNs,
            Utc = r.Utc,
            Frame = r.Frame,
            Tick = r.Tick,
            Planet = r.Planet,
            Pos = r.HasPos ? [r.X, r.Y, r.Z] : null,
            Proto = r.Proto,
            Id = r.Id,
            Value = r.Value,
            Aux = r.Aux
        };
    }

    // Action id: index (0..127) << 24 | the low 24 bits of seq.
    public static int Aid(int index, int seq)
    {
        return (index & 0x7F) << 24 | seq & 0xFFFFFF;
    }

    private struct Slot
    {
        public long Seq;
        public EventRecord Record;
    }
}
