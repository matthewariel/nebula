#region

using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using NebulaScenarios.Contracts;
using UnityEngine;

#endregion

namespace NebulaScenarios.Agent;

// Blueprints as a player makes them: the copy tool over part of a factory, the paste tool, and the dismantle tool's
// area brush.
public static class Blueprints
{
    private static BlueprintData copied;
    private static int pastes;
    private static int pasted;

    public static Dictionary<int, int> Copy(int itemId, int index, float radius, int maxBuildings)
    {
        var factory = GameMain.localPlanet?.factory;
        var ids = Items.Entities(factory, itemId);
        if (index >= ids.Count)
        {
            return [];
        }
        var center = factory.entityPool[ids[index]].pos;
        var selected = Enumerable.Range(1, factory.entityCursor - 1)
            .Where(i => factory.entityPool[i].id == i && Copyable(factory.entityPool[i]) &&
                        (factory.entityPool[i].pos - center).sqrMagnitude <= radius * radius)
            .OrderBy(i => (factory.entityPool[i].pos - center).sqrMagnitude)
            .Take(maxBuildings)
            .ToList();
        // A sorter goes along only with both of its ends, as the copy tool wants it.
        var set = new HashSet<int>(selected);
        selected = selected.Where(i => factory.entityPool[i].inserterId == 0 || BothEnds(factory, i, set)).ToList();
        if (selected.Count == 0)
        {
            return [];
        }

        var controller = GameMain.mainPlayer.controller;
        var build = controller.actionBuild;
        controller.OpenBlueprintCopyMode(false);
        // Opening copy mode closes the build action, which drops its factory references until its next frame.
        build.SetFactoryReferences();
        var tool = build.blueprintCopyTool;
        tool.SetFactoryReferences();
        // The tool makes its blueprint when it opens, on its next frame, and drops it when it closes: a copy soon
        // after the last one would find none (NullReferenceException in BlueprintUtils.GenerateBlueprintData).
        tool.blueprint ??= BlueprintData.CreateNew();
        tool.selectedObjIds.Clear();
        selected.ForEach(i => tool.selectedObjIds.Add(i));
        // Sorters the copy tool would refuse (it then copies nothing) stay out.
        selected.Where(i => factory.entityPool[i].inserterId > 0 && !tool.CheckInserterDataLegal(i)).ToList()
            .ForEach(i => tool.selectedObjIds.Remove(i));
        tool.DetermineDivideLine();
        // What the tool's RefreshBlueprintData does, without its inspector panel.
        tool.GenerateGratBox();
        copied = tool.GenerateBlueprintData() && !tool.hasErrorInserterData ? tool.blueprint.Clone() : null;
        tool.ClearSelection();
        Leave(build);
        return copied == null
            ? []
            : copied.buildings.GroupBy(b => (int)b.itemId).ToDictionary(g => g.Key, g => g.Count());
    }

    // Opens paste mode with the copied blueprint; the tool is active from the next frame on.
    public static ActionResult Select()
    {
        if (copied == null)
        {
            return ActionResult.Of(Outcome.Missing, "nothing copied");
        }
        var controller = GameMain.mainPlayer.controller;
        controller.OpenBlueprintPasteMode(copied, "", false);
        return controller.actionBuild.blueprintMode == EBlueprintMode.Paste
            ? ActionResult.Of(Outcome.Done)
            : ActionResult.Of(Outcome.Rejected, "paste mode did not open");
    }

    public static ActionResult Paste(float east, float north)
    {
        var build = GameMain.mainPlayer.controller.actionBuild;
        var tool = build.blueprintPasteTool;
        if (!tool.active)
        {
            return ActionResult.Of(Outcome.Missing, $"paste mode is off (blueprint mode {build.blueprintMode})");
        }
        var before = pastes;
        using (var pointer = new Pointer(Pointer.Above(Surface.Offset(east, north))))
        {
            pointer.Hover(tool);
            pointer.Hover(tool);
            pointer.Press(tool);
            pointer.Release(tool);
        }
        if (pastes > before)
        {
            Leave(build);
            return ActionResult.Counted(pasted);
        }
        var refused = tool.bpPool.Take(tool.bpCursor).Where(p => p != null && p.condition != EBuildCondition.Ok)
            .Select(p => p.condition).Distinct().ToList();
        return ActionResult.Of(Outcome.Rejected,
            refused.Count > 0 ? string.Join(", ", refused) : $"cursor valid {tool.cursorValid}, paste result {tool.result}");
    }

    // One frame of the dismantle tool's area brush (largest size) held down at the point. Count: what it took in.
    // A drag is one call per frame: the host answers each dismantle before the brush comes back over the spot.
    public static ActionResult DismantleArea(float east, float north)
    {
        var build = GameMain.mainPlayer.controller.actionBuild;
        var tool = build.dismantleTool;
        if (build.activeTool != tool)
        {
            return ActionResult.Of(Outcome.Missing, $"build tool {build.activeTool?.GetType().Name ?? "none"} is active");
        }
        tool.cursorType = 1;
        tool.cursorSize = 11;
        using var pointer = new Pointer(Pointer.Above(Surface.Offset(east, north)));
        pointer.Hover(tool);
        var taken = tool.buildPreviews.Count(p => p.condition == EBuildCondition.Ok);
        pointer.Hold(tool);
        return ActionResult.Counted(taken);
    }

    public static Dictionary<string, int> CountNear(float east, float north, float radius)
    {
        var factory = GameMain.localPlanet?.factory;
        if (factory == null)
        {
            return new Dictionary<string, int> { ["entities"] = 0, ["prebuilds"] = 0 };
        }
        var center = Surface.Offset(east, north);
        var entities = Enumerable.Range(1, factory.entityCursor - 1)
            .Count(i => factory.entityPool[i].id == i && (factory.entityPool[i].pos - center).sqrMagnitude <= radius * radius);
        var prebuilds = Enumerable.Range(1, factory.prebuildCursor - 1)
            .Count(i => factory.prebuildPool[i].id == i && (factory.prebuildPool[i].pos - center).sqrMagnitude <= radius * radius);
        return new Dictionary<string, int> { ["entities"] = entities, ["prebuilds"] = prebuilds };
    }

    // Out of blueprint mode, back to plain walking; the build menu works again from there.
    private static void Leave(PlayerAction_Build build)
    {
        build.blueprintMode = EBlueprintMode.None;
        build.Close();
    }

    // Production buildings, belts, splitters, sorters and power poles; nothing that holds items for a player or
    // needs a vein, water or a star.
    private static bool Copyable(EntityData e)
    {
        var holds = e.stationId > 0 || e.storageId > 0 || e.tankId > 0 || e.minerId > 0 || e.labId > 0 || e.ejectorId > 0 ||
                    e.siloId > 0 || e.powerGenId > 0 || e.turretId > 0 || e.battleBaseId > 0;
        return !holds && (e.beltId > 0 || e.inserterId > 0 || e.assemblerId > 0 || e.splitterId > 0 || e.powerNodeId > 0);
    }

    private static bool BothEnds(PlanetFactory factory, int entityId, HashSet<int> set)
    {
        ref var inserter = ref factory.factorySystem.inserterPool[factory.entityPool[entityId].inserterId];
        return set.Contains(inserter.pickTarget) && set.Contains(inserter.insertTarget);
    }

    // Counts what a paste hands to the game (a client then asks the host, which builds the prebuilds everywhere).
    [HarmonyPatch(typeof(BuildTool_BlueprintPaste), nameof(BuildTool_BlueprintPaste.CreatePrebuilds))]
    public static class CreatePrebuilds_Patch
    {
        [HarmonyPrefix]
        [HarmonyPriority(Priority.First)]
        public static void Prefix(BuildTool_BlueprintPaste __instance)
        {
            pasted = __instance.bpCursor;
            pastes++;
        }
    }
}
