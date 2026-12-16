using NebulaScenarios.Contracts;
using Reqnroll;

namespace NebulaScenarios.Steps;

[Binding]
public class FactorySteps(Game game)
{
    private static readonly TimeSpan toolTimeout = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan buildTimeout = TimeSpan.FromMinutes(1);

    // A tech, or the tech that unlocks an item.
    [Given("^the (.+) is unlocked$")]
    [When("^the (.+) is unlocked$")]
    public async Task GivenIsUnlocked(string name)
    {
        if (Protos.Techs.Has(name))
        {
            var unlocked = await game.Host.Send(new UnlockTech { TechId = Protos.Techs.Id(name) });
            Console.WriteLine($"unlocked tech {unlocked}");
        }
        else
        {
            await game.Host.Send(new UnlockItem { ItemId = Protos.Items.Id(name) });
        }
        await game.PassBarrier();
    }

    [Given("^(host|client [A-Z]) has (\\d+) (.+)$")]
    public async Task GivenPeerHas(string peer, int count, string item)
    {
        var added = await game.Peer(peer).Send(new GiveItems { ItemId = Protos.Items.Id(item), Count = count });
        Assert.AreEqual(count, added, $"{peer} has no room for {count} {item}");
    }

    [When("^(host|client [A-Z]) builds an? (.+) (\\d+) m (east|north|west|south)$")]
    public async Task WhenPeerBuilds(string peer, string item, int meters, string direction)
    {
        var instance = game.Peer(peer);
        var itemId = Protos.Items.Id(item);
        await instance.Do(new SelectBuilding { ItemId = itemId }, $"{peer} selects {item}");
        await instance.WaitFor(s => s.HandItem == itemId && s.Tool == "BuildTool_Click", toolTimeout, "build tool");
        var (east, north) = Compass.Offset(meters, direction);
        await instance.Do(new ClickBuild { East = east, North = north }, $"{peer} builds {item}");
    }

    [Given("^(host|client [A-Z]) has built an? (.+) (\\d+) m (east|north|west|south)$")]
    public async Task GivenPeerHasBuilt(string peer, string item, int meters, string direction)
    {
        await WhenPeerBuilds(peer, item, meters, direction);
        await ThenAllPrebuildsAreBuilt();
    }

    // The first one by entity id on their planet
    [When("^(host|client [A-Z]) dismantles the (.+)$")]
    public async Task WhenPeerDismantles(string peer, string item)
    {
        collectionsBefore = await Collections();
        await ClickObject(peer, item, new SelectDismantle(), "BuildTool_Dismantle", "dismantles");
    }

    // Into the first one by entity id on their planet, as the storage window's transfer does
    [Given("^(host|client [A-Z]) has put (\\d+) (.+) into the (.+)$")]
    public async Task GivenPeerHasPut(string peer, int count, string item, string building)
    {
        var added = await game.Peer(peer).Send(new PutInStorage
        {
            ItemId = Protos.Items.Id(item), Count = count, BuildingItemId = Protos.Items.Id(building)
        });
        Assert.AreEqual(count, added, $"{peer} put {added} of {count} {item} into the {building}");
    }

    // Storage boxes on the planet the peers share; each peer's own view
    [Given("^every peer sees (\\d+) (.+) in the (.+)$")]
    [Then("^every peer sees (\\d+) (.+) in the (.+)$")]
    public async Task ThenEveryPeerSees(int count, string item, string building)
    {
        await game.PassBarrier();
        var expected = $"item {Protos.Items.Id(item)} x{count}";
        foreach (var peer in game.Peers)
        {
            var storages = (await peer.Send(new GetSnapshot())).Areas.Values
                .SelectMany(a => a.Where(e => e.Key.StartsWith("storage "))).Select(e => e.Value).ToList();
            Assert.AreEqual(1, storages.Count, $"storages at {peer.Name}: {string.Join(", ", storages)}");
            Assert.AreEqual(expected, storages[0], $"contents of the {building} at {peer.Name}");
        }
    }

    // Informational: what each peer collected since the last dismantle. A forced full collection shows as one more;
    // the game also collects on its own, so this is printed, not checked.
    [Then("the garbage collections since the dismantle are reported")]
    public async Task ThenCollectionsAreReported()
    {
        await game.PassBarrier();
        var after = await Collections();
        foreach (var (name, count) in after)
        {
            Console.WriteLine($"{name}: {count - collectionsBefore.GetValueOrDefault(name)} garbage collection(s) since the dismantle");
        }
    }

    private Dictionary<string, int> collectionsBefore = [];

    private async Task<Dictionary<string, int>> Collections()
    {
        var statuses = await Task.WhenAll(game.Peers.Select(async p => (p.Name, (await p.Send(new GetStatus())).Collections)));
        return statuses.ToDictionary(s => s.Name, s => s.Collections);
    }

    // By one grade; the first one by entity id on their planet
    [When("^(host|client [A-Z]) upgrades the (.+)$")]
    public async Task WhenPeerUpgrades(string peer, string item)
    {
        await ClickObject(peer, item, new SelectUpgrade(), "BuildTool_Upgrade", "upgrades");
    }

    // On every peer's local planet
    [Then("^there (?:is|are) (\\d+) (.+)$")]
    public async Task ThenThereAre(int count, string item)
    {
        await game.PassBarrier();
        var itemId = Protos.Items.Id(item);
        foreach (var peer in game.Peers)
        {
            Assert.AreEqual(count, (await peer.Send(new GetBuildings())).GetValueOrDefault(itemId), $"{item} at {peer.Name}");
        }
    }

    // Construction drones turn the prebuilds into buildings.
    [Then("all prebuilds are built")]
    public async Task ThenAllPrebuildsAreBuilt()
    {
        await game.PassBarrier();
        var until = DateTime.UtcNow + buildTimeout;
        while (true)
        {
            var snapshots = await Task.WhenAll(game.Peers.Select(p => p.Send(new GetSnapshot())));
            var left = snapshots.SelectMany(s => s.Areas.Values).SelectMany(a => a.Keys).Count(k => k.StartsWith("prebuild"));
            if (left == 0)
            {
                return;
            }
            if (DateTime.UtcNow > until)
            {
                Assert.Fail($"{left} prebuilds left after {buildTimeout}");
            }
            await Task.Delay(1000);
        }
    }

    private async Task ClickObject(string peer, string item, Command<ActionResult> select, string tool, string verb)
    {
        var instance = game.Peer(peer);
        await instance.Do(select, $"{peer} selects {tool}");
        await instance.WaitFor(s => s.Tool == tool, toolTimeout, tool);
        await instance.Do(new ClickObject { ItemId = Protos.Items.Id(item) }, $"{peer} {verb} {item}");
    }
}
