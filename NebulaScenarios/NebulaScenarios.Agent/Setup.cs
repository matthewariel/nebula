#region

using System;
using System.Linq;

#endregion

namespace NebulaScenarios.Agent;

// Setup shortcuts: write the game state directly, like the sandbox tools do.
public static class Setup
{
    public static int GiveItems(int itemId, int count)
    {
        _ = LDB.items.Select(itemId) ?? throw new ArgumentException($"No item {itemId}");
        return GameMain.mainPlayer.TryAddItemToPackage(itemId, count, 0, false);
    }

    public static int PutInStorage(int itemId, int count, int buildingItemId, int index)
    {
        var factory = GameMain.localPlanet?.factory ?? throw new InvalidOperationException("No local planet");
        var storageIds = Enumerable.Range(1, factory.entityCursor - 1)
            .Where(i => factory.entityPool[i].id == i && factory.entityPool[i].protoId == buildingItemId &&
                        factory.entityPool[i].storageId > 0)
            .Select(i => factory.entityPool[i].storageId)
            .ToList();
        if (index >= storageIds.Count)
        {
            throw new ArgumentException($"{storageIds.Count} buildings of item {buildingItemId} with a storage on the local planet");
        }
        var storage = factory.factoryStorage.storagePool[storageIds[index]];
        var package = GameMain.mainPlayer.package;
        // As the window's transfer: out of the inventory, then stacked into the other storage; the rest goes back.
        var taken = package.TakeItem(itemId, count, out var inc);
        var added = storage.AddItemStacked(itemId, taken, inc, out var remainInc);
        if (added < taken)
        {
            package.AddItemStacked(itemId, taken - added, remainInc, out _);
        }
        return added;
    }

    public static void UnlockItem(int itemId)
    {
        var history = GameMain.history;
        if (history.ItemUnlocked(itemId))
        {
            return;
        }
        var item = LDB.items.Select(itemId) ?? throw new ArgumentException($"No item {itemId}");
        var recipes = item.recipes.Select(recipe => recipe.ID).ToList();
        var tech = LDB.techs.dataArray.FirstOrDefault(t => t.Published && t.UnlockRecipes.Any(recipes.Contains)) ??
                   throw new ArgumentException($"No tech unlocks item {itemId}");
        // What the sandbox tech tree does
        history.UnlockTechUnlimitedWithAllPre(tech.ID);
    }

    public static string UnlockTech(int techId)
    {
        var tech = LDB.techs.Select(techId) ?? throw new ArgumentException($"No tech {techId}");
        GameMain.history.UnlockTechUnlimitedWithAllPre(techId);
        return tech.name;
    }

    // The globe map's teleport; the player lands after a short fall.
    public static void MovePlayer(float east, float north)
    {
        var player = GameMain.mainPlayer;
        if (player.planetData == null)
        {
            throw new InvalidOperationException("The local player is not on a planet");
        }
        UIRoot.instance.uiGame.globemap.LocalPlanetTeleport(Surface.Offset(east, north).normalized * player.position.magnitude);
    }
}
