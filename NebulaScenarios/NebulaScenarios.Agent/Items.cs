#region

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using HarmonyLib;
using NebulaScenarios.Contracts;
using UnityEngine;

#endregion

namespace NebulaScenarios.Agent;

// Items in bulk, as a player moves them: storage windows, throwing stacks away, picking them up, belts.
public static class Items
{
    private static readonly AccessTools.FieldRef<UIStorageGrid, StorageComponent> gridStorage =
        AccessTools.FieldRefAccess<UIStorageGrid, StorageComponent>("storage");

    public static ActionResult OpenBuildingAt(float east, float north)
    {
        var factory = GameMain.localPlanet?.factory;
        if (factory == null)
        {
            return ActionResult.Of(Outcome.Missing, "no factory on the local planet");
        }
        var point = Surface.Offset(east, north);
        var best = Enumerable.Range(1, factory.entityCursor - 1).Where(i => factory.entityPool[i].id == i)
            .OrderBy(i => (factory.entityPool[i].pos - point).sqrMagnitude).FirstOrDefault();
        if (best == 0 || (factory.entityPool[best].pos - point).sqrMagnitude > 9f)
        {
            return ActionResult.Of(Outcome.Missing, "no building within 3 m of the point");
        }
        var inspect = GameMain.mainPlayer.controller.actionInspect;
        inspect.SetInspectee(EObjectType.None, best);
        return inspect.inspectId == best
            ? ActionResult.Of(Outcome.Done)
            : ActionResult.Of(Outcome.Rejected, "the building is out of reach");
    }

    // The storage window's box once its contents are shown; a client waits for the host's copy first ("Loading...").
    public static int StorageShown()
    {
        var window = UIRoot.instance?.uiGame?.storageWindow;
        return window != null && window.active && window.storageId > 0 && gridStorage(window.storageUI) != null &&
               window.titleText.text != "Loading..."
            ? window.storageId
            : 0;
    }

    public static ActionResult MoveStorage(bool toStorage)
    {
        if (StorageShown() == 0)
        {
            return ActionResult.Of(Outcome.Missing, "no storage window shows its contents");
        }
        var player = GameMain.mainPlayer;
        var box = UIRoot.instance.uiGame.storageWindow.storageUI;
        var inventory = UIRoot.instance.uiGame.inventoryWindow?.inventory;
        var before = Total(player.package);
        string how;
        if (inventory != null && inventory.active && gridStorage(inventory) == player.package)
        {
            // The window's transfer: every slot of one side, stacked into the other.
            (toStorage ? inventory : box).TransferToOther(toStorage ? box : inventory, player);
            how = "inventory window";
        }
        else
        {
            // Headless the inventory window may be shut; the same moves through the storages themselves.
            Transfer(toStorage ? player.package : gridStorage(box), toStorage ? gridStorage(box) : player.package);
            how = "storages";
        }
        return ActionResult.Counted(Math.Abs(Total(player.package) - before), how);
    }

    public static ActionResult Drop(int itemId, int stacks)
    {
        var item = LDB.items.Select(itemId);
        if (item == null)
        {
            return ActionResult.Of(Outcome.Missing, $"no item {itemId}");
        }
        var player = GameMain.mainPlayer;
        var thrown = 0;
        for (var i = 0; i < stacks; i++)
        {
            var count = player.package.TakeItem(itemId, item.StackSize, out var inc);
            if (count <= 0)
            {
                break;
            }
            player.ThrowTrash(itemId, count, inc, 0);
            thrown += count;
        }
        return thrown > 0
            ? ActionResult.Counted(thrown)
            : ActionResult.Of(Outcome.Rejected, $"no item {itemId} in the inventory");
    }

    // What the pick-up key does with the piles near the mecha: they fly to it and land in the inventory.
    public static ActionResult PickUp(float radius)
    {
        var planet = GameMain.localPlanet;
        if (planet == null)
        {
            return ActionResult.Of(Outcome.Missing, "not on a planet");
        }
        var container = GameMain.data.trashSystem.container;
        var player = GameMain.mainPlayer.position;
        var picked = 0;
        for (var i = 0; i < container.trashCursor; i++)
        {
            ref var trash = ref container.trashObjPool[i];
            if (trash.item <= 0 || trash.expire >= 0 || container.trashDataPool[i].landPlanetId != planet.astroId ||
                (trash.rPos - player).sqrMagnitude > radius * radius)
            {
                continue;
            }
            trash.expire = 35;
            picked++;
        }
        return picked > 0 ? ActionResult.Counted(picked) : ActionResult.Of(Outcome.Missing, $"nothing lying within {radius:F0} m");
    }

    public static ActionResult MoveToBelt(int itemId)
    {
        var factory = GameMain.localPlanet?.factory;
        if (factory == null)
        {
            return ActionResult.Of(Outcome.Missing, "no factory on the local planet");
        }
        var player = GameMain.mainPlayer.position;
        var belts = Belts(factory, itemId).OrderBy(id => (factory.entityPool[id].pos - player).sqrMagnitude).ToList();
        if (belts.Count == 0)
        {
            return ActionResult.Of(Outcome.Missing, $"no belt carries item {itemId}");
        }
        // Beside a belt with room at its spot (a line that is not backed up), else the nearest one.
        var best = belts.FirstOrDefault(id => HasRoom(factory, id));
        best = best == 0 ? belts[0] : best;
        var pos = factory.entityPool[best].pos;
        UIRoot.instance.uiGame.globemap.LocalPlanetTeleport(pos + Side(pos) * 3f);
        return ActionResult.Of(Outcome.Done);
    }

    public static ActionResult PutOnBelts(int itemId, int count, float radius)
    {
        var factory = GameMain.localPlanet?.factory;
        if (factory == null)
        {
            return ActionResult.Of(Outcome.Missing, "no factory on the local planet");
        }
        var player = GameMain.mainPlayer;
        var near = Belts(factory, itemId).Where(id => (factory.entityPool[id].pos - player.position).sqrMagnitude <= radius * radius)
            .ToList();
        if (near.Count == 0)
        {
            return ActionResult.Of(Outcome.Missing, $"no belt with item {itemId} within {radius:F0} m");
        }
        var taken = player.package.TakeItem(itemId, Math.Min(count, near.Count), out var inc);
        if (taken <= 0)
        {
            return ActionResult.Of(Outcome.Rejected, $"no item {itemId} in the inventory");
        }
        var incEach = (byte)Mathf.Clamp(inc / taken, 0, 10);
        var put = 0;
        foreach (var entityId in near)
        {
            if (put == taken)
            {
                break;
            }
            // What the belt window does for each item while its put button is held.
            if (factory.cargoTraffic.PutItemOnBelt(factory.entityPool[entityId].beltId, itemId, incEach))
            {
                put++;
            }
        }
        if (put < taken)
        {
            player.package.AddItemStacked(itemId, taken - put, 0, out _);
        }
        return ActionResult.Counted(put, $"{near.Count} belts in reach");
    }

    public static Dictionary<string, string> StoragesNear(float[] position, float radius)
    {
        var result = new Dictionary<string, string>();
        var factory = GameMain.localPlanet?.factory;
        if (factory == null || position is not { Length: 3 })
        {
            return result;
        }
        var center = new Vector3(position[0], position[1], position[2]);
        for (var i = 1; i < factory.entityCursor; i++)
        {
            ref var entity = ref factory.entityPool[i];
            if (entity.id != i || entity.storageId <= 0 || (entity.pos - center).sqrMagnitude > radius * radius)
            {
                continue;
            }
            var storage = factory.factoryStorage.storagePool[entity.storageId];
            var counts = new SortedDictionary<int, int>();
            foreach (var grid in storage?.grids ?? [])
            {
                if (grid.itemId > 0 && grid.count > 0)
                {
                    counts[grid.itemId] = (counts.TryGetValue(grid.itemId, out var n) ? n : 0) + grid.count;
                }
            }
            var at = string.Format(CultureInfo.InvariantCulture, "box at ({0:F1}, {1:F1}, {2:F1})", entity.pos.x, entity.pos.y,
                entity.pos.z);
            result[at] = string.Join(" ", counts.Select(pair => $"{pair.Key}:{pair.Value}"));
        }
        return result;
    }

    public static List<int> Entities(PlanetFactory factory, int itemId)
    {
        return factory == null
            ? []
            : Enumerable.Range(1, factory.entityCursor - 1)
                .Where(i => factory.entityPool[i].id == i && factory.entityPool[i].protoId == itemId)
                .ToList();
    }

    // Entity ids of the belts that carry ItemId: some cargo of it within CarryReach of the belt's own spot on its path.
    // Not only the belts with that cargo right at their spot: that spot is taken, so nothing could be put there.
    private const int CarryReach = 40;

    private static IEnumerable<int> Belts(PlanetFactory factory, int itemId)
    {
        var traffic = factory.cargoTraffic;
        for (var i = 1; i < factory.entityCursor; i++)
        {
            ref var entity = ref factory.entityPool[i];
            if (entity.id != i || entity.beltId <= 0)
            {
                continue;
            }
            ref var belt = ref traffic.beltPool[entity.beltId];
            var path = traffic.GetCargoPath(belt.segPathId);
            if (path != null && Carries(path, belt.segIndex + belt.segPivotOffset, itemId))
            {
                yield return i;
            }
        }
    }

    // Room for one more cargo at the belt's spot: the 10 buffer bytes TryInsertItem needs there are free.
    private static bool HasRoom(PlanetFactory factory, int entityId)
    {
        var traffic = factory.cargoTraffic;
        ref var belt = ref traffic.beltPool[factory.entityPool[entityId].beltId];
        var path = traffic.GetCargoPath(belt.segPathId);
        var index = belt.segIndex + belt.segPivotOffset;
        if (path == null || index < 5 || index + 5 >= path.pathLength)
        {
            return false;
        }
        for (var at = index - 4; at <= index + 5; at++)
        {
            if (path.GetCargoAtIndex(at, out _, out _, out _))
            {
                return false;
            }
        }
        return true;
    }

    private static bool Carries(CargoPath path, int index, int itemId)
    {
        // Cargo is 10 buffer bytes long (head 250 and the bytes around it), so every 5th byte meets each cargo.
        for (var at = Math.Max(5, index - CarryReach); at < Math.Min(path.pathLength, index + CarryReach); at += 5)
        {
            if (path.GetCargoAtIndex(at, out var cargo, out _, out _) && cargo.item == itemId)
            {
                return true;
            }
        }
        return false;
    }

    private static void Transfer(StorageComponent from, StorageComponent to)
    {
        for (var i = 0; i < from.size; i++)
        {
            int itemId = 0, count = 0;
            from.TakeItemFromGrid(i, ref itemId, ref count, out var inc);
            if (count <= 0)
            {
                continue;
            }
            var moved = to.AddItemStacked(itemId, count, inc, out var remainInc);
            if (moved < count)
            {
                from.AddItem(itemId, count - moved, i, 1, remainInc, out _);
            }
        }
    }

    private static int Total(StorageComponent storage)
    {
        return storage.grids.Take(storage.size).Sum(grid => grid.count);
    }

    // A horizontal direction at a point on the planet.
    public static Vector3 Side(Vector3 pos)
    {
        var up = pos.normalized;
        var side = Vector3.Cross(up, Vector3.up).normalized;
        return side.sqrMagnitude < 0.5f ? Vector3.Cross(up, Vector3.right).normalized : side;
    }
}
