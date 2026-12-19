#region

using System;
using System.Collections.Generic;
using System.Linq;
using NebulaScenarios.Contracts;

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

    // The globe map's teleport to a point of the local planet.
    public static void TeleportTo(float[] position)
    {
        if (GameMain.mainPlayer.planetData == null || position is not { Length: 3 })
        {
            throw new InvalidOperationException("The local player is not on a planet, or no [x, y, z] given");
        }
        UIRoot.instance.uiGame.globemap.LocalPlanetTeleport(new UnityEngine.Vector3(position[0], position[1], position[2]));
    }

    // Exact counts in the inventory: the difference added or taken per item; with clearOthers every other item taken
    // out too. Count: items moved in and out.
    public static ActionResult SetInventory(Dictionary<int, int> items, bool clearOthers)
    {
        var player = GameMain.mainPlayer ?? throw new InvalidOperationException("No local player");
        var package = player.package;
        items ??= [];
        var moved = 0;
        var notFitting = new List<string>();
        if (clearOthers)
        {
            var others = package.grids.Take(package.size).Select(g => g.itemId)
                .Where(id => id > 0 && !items.ContainsKey(id)).Distinct().ToList();
            foreach (var itemId in others)
            {
                moved += package.TakeItem(itemId, package.GetItemCount(itemId), out _);
            }
        }
        foreach (var pair in items)
        {
            if (LDB.items.Select(pair.Key) == null)
            {
                return ActionResult.Of(Outcome.Missing, $"no item {pair.Key}");
            }
            var have = package.GetItemCount(pair.Key);
            var want = Math.Max(0, pair.Value);
            if (want > have)
            {
                var added = package.AddItemStacked(pair.Key, want - have, 0, out _);
                moved += added;
                if (added < want - have)
                {
                    notFitting.Add($"{pair.Key}: {have + added} of {want} (inventory full)");
                }
            }
            else if (want < have)
            {
                moved += package.TakeItem(pair.Key, have - want, out _);
            }
        }
        return notFitting.Count == 0
            ? ActionResult.Counted(moved)
            : new ActionResult { Outcome = Outcome.Rejected, Reason = string.Join(", ", notFitting), Count = moved };
    }
}
