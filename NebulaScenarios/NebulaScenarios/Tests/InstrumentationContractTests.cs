using NebulaScenarios.Contracts;
using Newtonsoft.Json.Linq;

namespace NebulaScenarios.Tests;

// The instrumentation commands as the Python runner sends them and reads their replies (dsp-lab client/eventlog.py):
// the JSON names are the contract, see dsp-data/research/2026-12-19-agent-contracts.md.
[TestClass]
public class InstrumentationContractTests
{
    private static T RoundTrip<T>(T command) where T : Command
    {
        var (id, read) = Wire.ReadRequest(Wire.WriteRequest(7, command));
        Assert.AreEqual(7, id);
        return (T)read;
    }

    private static JObject Reply(object result)
    {
        return (JObject)JObject.Parse(Wire.WriteReply(3, result))["result"]!;
    }

    [TestMethod]
    public void Requests_RoundTrip()
    {
        Assert.AreEqual(41L, RoundTrip(new TakeEvents { AfterSeq = 41, Max = 100 }).AfterSeq);
        Assert.AreEqual(5, RoundTrip(new SetClientIndex { Index = 5 }).Index);
        Assert.AreEqual(9, RoundTrip(new Unwatch { Id = 9 }).Id);
        Assert.IsInstanceOfType<GetClock>(RoundTrip(new GetClock()));
        Assert.IsInstanceOfType<GetFrameStats>(RoundTrip(new GetFrameStats()));
        Assert.IsInstanceOfType<GetAgentInfo>(RoundTrip(new GetAgentInfo()));

        var watch = RoundTrip(new Watch { Kind = "storages", PlanetId = 103, Centre = [1f, 2f, 3f], RadiusM = 30, Ids = [4, 5] });
        Assert.AreEqual("storages", watch.Kind);
        Assert.AreEqual(103, watch.PlanetId);
        CollectionAssert.AreEqual(new[] { 1f, 2f, 3f }, watch.Centre);
        Assert.AreEqual(30f, watch.RadiusM);
        CollectionAssert.AreEqual(new[] { 4, 5 }, watch.Ids);

        var inventory = RoundTrip(new SetInventory { Items = new() { [1101] = 100, [2001] = 0 }, ClearOthers = true, Aid = 77 });
        Assert.AreEqual(100, inventory.Items[1101]);
        Assert.AreEqual(0, inventory.Items[2001]);
        Assert.IsTrue(inventory.ClearOthers);
        Assert.AreEqual(77, inventory.Aid);
    }

    [TestMethod]
    public void PythonRequests_AsTheDriverWritesThem()
    {
        // agent_driver.py: json.dumps({"id": n, "type": type_, "body": body})
        var (_, watch) = Wire.ReadRequest("""{"id": 1, "type": "Watch", "body": {"Kind": "build", "PlanetId": 0, "Centre": [1.5, 200.0, 3.0], "RadiusM": 30}}""");
        Assert.AreEqual("build", ((Watch)watch).Kind);
        Assert.IsNull(((Watch)watch).Ids);

        var (_, inventory) = Wire.ReadRequest("""{"id": 2, "type": "SetInventory", "body": {"Items": {"1101": 30}, "ClearOthers": false}}""");
        Assert.AreEqual(30, ((SetInventory)inventory).Items[1101]);

        var (_, take) = Wire.ReadRequest("""{"id": 3, "type": "TakeEvents", "body": {"AfterSeq": 9007199254740}}""");
        Assert.AreEqual(9007199254740L, ((TakeEvents)take).AfterSeq);
        Assert.AreEqual(0, ((TakeEvents)take).Max);
    }

    [TestMethod]
    public void OldRequests_WithoutAid_StillRead()
    {
        // Runners from before the exec stamps send no Aid.
        var (_, click) = Wire.ReadRequest("""{"id": 1, "type": "ClickBuild", "body": {"East": 5.0, "North": -2.5}}""");
        Assert.AreEqual(5f, ((ClickBuild)click).East);
        Assert.AreEqual(0, ((ClickBuild)click).Aid);
        var (_, travel) = Wire.ReadRequest("""{"id": 2, "type": "TravelToPlanet", "body": {"PlanetId": 204}}""");
        Assert.AreEqual(204, ((TravelToPlanet)travel).PlanetId);
        var (_, barrier) = Wire.ReadRequest("""{"id": 3, "type": "SendBarrier", "body": {"Id": 12}}""");
        Assert.AreEqual(12, ((SendBarrier)barrier).Id);
    }

    [TestMethod]
    public void ActionCommands_CarryAid()
    {
        Assert.AreEqual(1, RoundTrip(new ClickBuild { Aid = 1 }).Aid);
        Assert.AreEqual(2, RoundTrip(new DismantleAt { Aid = 2 }).Aid);
        Assert.AreEqual(3, RoundTrip(new MoveStorage { Aid = 3 }).Aid);
        Assert.AreEqual(4, RoundTrip(new PutOnBelts { Aid = 4 }).Aid);
        Assert.AreEqual(5, RoundTrip(new PasteBlueprint { Aid = 5 }).Aid);
        Assert.AreEqual(6, RoundTrip(new TravelToPlanet { Aid = 6 }).Aid);
        Assert.AreEqual(7, RoundTrip(new DismantleArea { Aid = 7 }).Aid);
        Assert.AreEqual(8, RoundTrip(new ClickObject { Aid = 8 }).Aid);
        Assert.AreEqual(9, RoundTrip(new DropItems { Aid = 9 }).Aid);
        Assert.AreEqual(10, RoundTrip(new PickUpItems { Aid = 10 }).Aid);
    }

    [TestMethod]
    public void SocketThreadCommands_AreMarked()
    {
        var marked = typeof(Command).Assembly.GetTypes()
            .Where(t => typeof(ISocketThreadCommand).IsAssignableFrom(t) && !t.IsInterface)
            .Select(t => t.Name).OrderBy(n => n).ToList();
        CollectionAssert.AreEqual(new[] { "GetAgentInfo", "GetClock", "GetFrameStats", "TakeEvents" }, marked);
    }

    [TestMethod]
    public void ActionResult_HasExecStamps()
    {
        var json = Reply(new ActionResult { Outcome = Outcome.Rejected, Reason = "x", Count = 2, Aid = 0x01000005, ExecSwNs = 123456789012, ExecNs = 1500, Frame = 99, Tick = 1234567 });
        Assert.AreEqual(1, (int)json["Outcome"]!);
        Assert.AreEqual(0x01000005, (int)json["Aid"]!);
        Assert.AreEqual(123456789012L, (long)json["ExecSwNs"]!);
        Assert.AreEqual(1500L, (long)json["ExecNs"]!);
        Assert.AreEqual(99, (int)json["Frame"]!);
        Assert.AreEqual(1234567L, (long)json["Tick"]!);
        // An old runner reads only these.
        var (_, result) = Wire.ReadReply(Wire.WriteReply(3, new ActionResult { Count = 2 }));
        Assert.AreEqual(2, ((ActionResult)result(typeof(ActionResult))).Count);
    }

    [TestMethod]
    public void EventBatch_UsesTheLogFieldNames()
    {
        var batch = new EventBatch
        {
            ClientIndex = 2, HeadSeq = 10, NextSeq = 10, Dropped = 0,
            Events =
            [
                new AgentEvent { Seq = 10, Ev = "prebuild_add", Aid = 0, SwNs = 5_000_000_000, Utc = 1_766_000_000_000_000, Frame = 7, Tick = 8,
                    Planet = 103, Pos = [1f, 2f, 3f], Proto = 2101, Id = 44, Value = 0, Aux = 0 },
                new AgentEvent { Seq = 9, Ev = "hitch", Value = 150_000_000 }
            ]
        };
        var json = Reply(batch);
        Assert.AreEqual(2, (int)json["ClientIndex"]!);
        Assert.AreEqual(10L, (long)json["HeadSeq"]!);
        Assert.AreEqual(10L, (long)json["NextSeq"]!);
        Assert.AreEqual(0L, (long)json["Dropped"]!);
        var first = (JObject)json["Events"]![0]!;
        CollectionAssert.AreEqual(new[] { "seq", "ev", "aid", "sw_ns", "utc", "frame", "tick", "planet", "pos", "proto", "id", "value", "aux" },
            first.Properties().Select(p => p.Name).ToArray());
        Assert.AreEqual("prebuild_add", (string)first["ev"]!);
        Assert.AreEqual(5_000_000_000L, (long)first["sw_ns"]!);
        CollectionAssert.AreEqual(new[] { 1f, 2f, 3f }, first["pos"]!.ToObject<float[]>());
        Assert.AreEqual(JTokenType.Null, json["Events"]![1]!["pos"]!.Type);

        var (_, back) = Wire.ReadReply(Wire.WriteReply(3, batch));
        var read = (EventBatch)back(typeof(EventBatch));
        Assert.AreEqual(44, read.Events[0].Id);
        Assert.AreEqual(2101, read.Events[0].Proto);
    }

    [TestMethod]
    public void Clock_FrameStats_Watch_AgentInfo_Replies()
    {
        var clock = Reply(new Clock { SwNs = 1, UtcUs = 2, Frame = 3, Tick = 4, FrameSwNs = 5, SwFrequency = 10_000_000, ClientIndex = 6 });
        CollectionAssert.AreEquivalent(new[] { "SwNs", "UtcUs", "Frame", "Tick", "FrameSwNs", "SwFrequency", "ClientIndex" },
            clock.Properties().Select(p => p.Name).ToArray());

        var stats = Reply(new FrameStats { Frames = 100, Hist = new long[17], HistEdgesMs = [5, 10], Ups = 59.5 });
        Assert.AreEqual(59.5, (double)stats["Ups"]!);
        Assert.AreEqual(17, ((JArray)stats["Hist"]!).Count);
        foreach (var name in new[] { "SwNs", "Frame", "Tick", "Frames", "Ticks", "InGameNs", "FrameNsMax", "Hitches", "Stalls", "StallNs", "StallNowNs" })
        {
            Assert.IsNotNull(stats[name], name);
        }

        var watch = Reply(new WatchResult { Id = 3, Kind = "storages", PlanetId = 103, Ids = [12], Counts = new() { ["storage 12"] = new() { [1101] = 50 } } });
        Assert.AreEqual(50, (int)watch["Counts"]!["storage 12"]!["1101"]!);

        var info = Reply(new AgentInfo { Version = "0.2.0", Mode = "server", Features = ["events-v1"] });
        Assert.AreEqual("server", (string)info["Mode"]!);
        Assert.AreEqual(JTokenType.Null, info["EventFile"]!.Type);
    }
}
