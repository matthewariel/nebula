using NebulaScenarios.Agent;

namespace NebulaScenarios.Tests;

[TestClass]
public class EventRingTests
{
    private static EventRecord Record(Ev ev, int id, long value = 0)
    {
        return new EventRecord { Ev = ev, Id = id, Value = value, SwNs = 1000 + id };
    }

    [TestMethod]
    public void Take_ReturnsEventsAfterSeq_InOrder_WithoutRemovingThem()
    {
        var ring = new EventRing(16);
        for (var i = 1; i <= 5; i++)
        {
            ring.Write(Record(Ev.PrebuildAdd, i));
        }

        var batch = ring.Take(2, 0);

        CollectionAssert.AreEqual(new long[] { 3, 4, 5 }, batch.Events.Select(e => e.Seq).ToArray());
        Assert.AreEqual(5, batch.NextSeq);
        Assert.AreEqual(5, batch.HeadSeq);
        Assert.AreEqual(0, batch.Dropped);
        Assert.AreEqual("prebuild_add", batch.Events[0].Ev);
        // A retry with the same AfterSeq gets the same events.
        Assert.AreEqual(3, ring.Take(2, 0).Events.Count);
    }

    [TestMethod]
    public void Take_Max_LimitsTheBatch_AndNextSeqContinues()
    {
        var ring = new EventRing(16);
        for (var i = 1; i <= 10; i++)
        {
            ring.Write(Record(Ev.Storage, i));
        }

        var first = ring.Take(0, 4);
        var second = ring.Take(first.NextSeq, 100);

        Assert.AreEqual(4, first.Events.Count);
        Assert.AreEqual(4, first.NextSeq);
        CollectionAssert.AreEqual(Enumerable.Range(5, 6).Select(i => (long)i).ToArray(), second.Events.Select(e => e.Seq).ToArray());
    }

    [TestMethod]
    public void Take_ReaderTooFarBehind_CountsDropped()
    {
        var ring = new EventRing(8);
        for (var i = 1; i <= 20; i++)
        {
            ring.Write(Record(Ev.Hitch, i));
        }

        var batch = ring.Take(0, 0);

        Assert.AreEqual(12, batch.Dropped);
        CollectionAssert.AreEqual(Enumerable.Range(13, 8).Select(i => (long)i).ToArray(), batch.Events.Select(e => e.Seq).ToArray());
        Assert.AreEqual(13, batch.Events[0].Id);
    }

    [TestMethod]
    public void Take_Empty_And_AfterRestart()
    {
        var ring = new EventRing(8);
        var empty = ring.Take(0, 0);
        Assert.AreEqual(0, empty.Events.Count);
        Assert.AreEqual(0, empty.NextSeq);

        ring.Write(Record(Ev.AgentStart, 1));
        // A reader that was at seq 500 of an earlier agent process starts over.
        var restarted = ring.Take(500, 0);
        Assert.AreEqual(1, restarted.Events.Count);
        Assert.AreEqual(1, restarted.HeadSeq);
    }

    [TestMethod]
    public void ToContract_MapsEveryField()
    {
        var ring = new EventRing(8);
        ring.Write(new EventRecord
        {
            Ev = Ev.BarrierReach, HasPos = true, X = 1, Y = 2, Z = 3, Aid = EventRing.Aid(2, 17), SwNs = 11, Utc = 12, Frame = 13,
            Tick = 14, Planet = 103, Proto = 2, Id = 17, Value = 99, Aux = 2
        });

        var e = ring.Take(0, 0).Events.Single();

        Assert.AreEqual("barrier_reach", e.Ev);
        Assert.AreEqual(2 << 24 | 17, e.Aid);
        CollectionAssert.AreEqual(new[] { 1f, 2f, 3f }, e.Pos);
        Assert.AreEqual((11L, 12L, 13, 14L, 103, 2, 17, 99L, 2), (e.SwNs, e.Utc, e.Frame, e.Tick, e.Planet, e.Proto, e.Id, e.Value, e.Aux));
    }

    [TestMethod]
    public void Names_CoverEveryKind()
    {
        var kinds = Enum.GetValues<Ev>();
        Assert.AreEqual(kinds.Length, EventRing.Names.Length);
        Assert.AreEqual(kinds.Length, EventRing.Names.Distinct().Count());
        Assert.AreEqual("host_factory_sent", EventRing.Names[(int)Ev.HostFactorySent]);
        Assert.AreEqual("sim_stall", EventRing.Names[(int)Ev.SimStall]);
    }

    [TestMethod]
    public void Aid_PacksIndexAndSequence()
    {
        Assert.AreEqual(0x03000001, EventRing.Aid(3, 1));
        Assert.AreEqual(0x7F000000 | 0xFFFFFF, EventRing.Aid(127, -1));
        Assert.AreEqual(0x01000000, EventRing.Aid(1, 0x1000000));
    }

    [TestMethod]
    public void ConcurrentWriters_AndReader_LoseNothingWithinCapacity()
    {
        var ring = new EventRing(1 << 16);
        const int writers = 4, each = 10_000;
        var seen = new List<long>();
        var done = 0;
        var reader = Task.Run(() =>
        {
            long after = 0;
            while (Volatile.Read(ref done) < writers || after < ring.Head)
            {
                var batch = ring.Take(after, 1000);
                Assert.AreEqual(0, batch.Dropped);
                seen.AddRange(batch.Events.Select(e => e.Seq));
                foreach (var e in batch.Events)
                {
                    // Every event is whole: its value was written together with its id.
                    Assert.AreEqual(e.Id * 3L, e.Value);
                }
                after = batch.NextSeq;
            }
        });
        Parallel.For(0, writers, w =>
        {
            for (var i = 0; i < each; i++)
            {
                var id = w * each + i;
                ring.Write(new EventRecord { Ev = Ev.Storage, Id = id, Value = id * 3L });
            }
            Interlocked.Increment(ref done);
        });
        reader.Wait();

        CollectionAssert.AreEqual(Enumerable.Range(1, writers * each).Select(i => (long)i).ToArray(), seen.ToArray());
    }
}
