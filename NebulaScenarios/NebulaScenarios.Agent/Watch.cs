#region

using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using NebulaScenarios.Contracts;
using NebulaWorld;
using UnityEngine;

#endregion

namespace NebulaScenarios.Agent;

// Which game changes become events. Build changes come from postfixes on the factory's add and remove calls, filtered
// by the build watches; storages, stations and the inventory are compared once per frame; other players' positions
// are sampled 10 times a second. Watches change only on the main thread; the lists are replaced, never changed, so
// a factory call on another thread reads a whole list.
public static class Watches
{
    public const int MaxItemWatches = 32;
    private const long RemoteIntervalNs = 100_000_000;

    private static BuildWatch[] builds = [];
    private static ItemWatch[] items = [];
    private static RemoteWatch[] remotes = [];
    private static int nextId = 1;
    private static long lastRemoteNs;

    // Server mode: every build change on every planet, as the host applies it (watch id -1, not ended by Unwatch 0).
    public static void WatchAllBuilds()
    {
        builds = [.. builds, new BuildWatch(-1, -1, false, default, 0)];
    }

    public static WatchResult Add(Watch watch)
    {
        var kind = watch.Kind?.ToLowerInvariant() ?? "";
        var localPlanet = GameMain.localPlanet?.id ?? 0;
        var planetId = watch.PlanetId == 0 ? localPlanet : watch.PlanetId;
        var hasCentre = watch.Centre is { Length: 3 };
        var centre = hasCentre ? new Vector3(watch.Centre[0], watch.Centre[1], watch.Centre[2]) : default;
        var result = new WatchResult { Id = nextId++, Kind = kind, PlanetId = planetId };
        switch (kind)
        {
            case "build":
                if (planetId == 0)
                {
                    throw new ArgumentException("build watch: not on a planet; give PlanetId");
                }
                builds = [.. builds, new BuildWatch(result.Id, planetId, hasCentre, centre, watch.RadiusM)];
                break;
            case "storages":
            case "stations":
            {
                var factory = GameMain.galaxy.PlanetById(planetId)?.factory ??
                              throw new ArgumentException($"{kind} watch: planet {planetId} has no factory here");
                var stations = kind == "stations";
                var ids = watch.Ids is { Length: > 0 }
                    ? watch.Ids.ToList()
                    : hasCentre
                        ? Near(factory, stations, centre, watch.RadiusM)
                        : throw new ArgumentException($"{kind} watch needs Ids or Centre and RadiusM");
                if (items.Length + ids.Count > MaxItemWatches)
                {
                    throw new ArgumentException($"{kind} watch: {items.Length} storages and stations watched already, " +
                                                $"{ids.Count} more is over {MaxItemWatches}");
                }
                var added = ids.Select(id => new ItemWatch(result.Id, stations ? Ev.Station : Ev.Storage, planetId, id)).ToList();
                foreach (var w in added)
                {
                    w.Sample();
                    w.Commit();
                    result.Counts[$"{(stations ? "station" : "storage")} {w.ObjectId}"] = w.Counts();
                }
                items = [.. items, .. added];
                result.Ids = ids;
                break;
            }
            case "inventory":
            {
                if (items.Length + 1 > MaxItemWatches)
                {
                    throw new ArgumentException($"inventory watch: {MaxItemWatches} storages and stations watched already");
                }
                var w = new ItemWatch(result.Id, Ev.Inventory, 0, 0);
                w.Sample();
                w.Commit();
                result.Counts["inventory"] = w.Counts();
                items = [.. items, w];
                break;
            }
            case "remote":
                remotes = [.. remotes, new RemoteWatch(result.Id, watch.Ids is { Length: > 0 } ? (int[])watch.Ids.Clone() : null)];
                result.Ids = watch.Ids?.ToList() ?? [];
                break;
            default:
                throw new ArgumentException($"unknown watch kind '{watch.Kind}' (build, storages, stations, inventory, remote)");
        }
        return result;
    }

    public static void Remove(int id)
    {
        builds = builds.Where(w => w.Id < 0 || id != 0 && w.Id != id).ToArray();
        items = items.Where(w => id != 0 && w.Id != id).ToArray();
        remotes = remotes.Where(w => id != 0 && w.Id != id).ToArray();
    }

    // Once per frame on the main thread.
    public static void OnFrame(long nowNs)
    {
        var list = items;
        for (var i = 0; i < list.Length; i++)
        {
            list[i].Sample();
            list[i].EmitChanges();
            list[i].Commit();
        }
        var remoteList = remotes;
        if (remoteList.Length > 0 && nowNs - lastRemoteNs >= RemoteIntervalNs && Multiplayer.IsActive &&
            Multiplayer.Session.World != null)
        {
            lastRemoteNs = nowNs;
            SampleRemotes(remoteList);
        }
    }

    private static void SampleRemotes(RemoteWatch[] list)
    {
        using (Multiplayer.Session.World.GetRemotePlayersModels(out var models))
        {
            foreach (var pair in models)
            {
                var wanted = false;
                foreach (var w in list)
                {
                    wanted |= w.Ids == null || Array.IndexOf(w.Ids, (int)pair.Key) >= 0;
                }
                var movement = pair.Value?.Movement;
                if (!wanted || movement == null || pair.Value.PlayerTransform == null)
                {
                    continue;
                }
                var last = movement.GetLastPosition();
                Events.Emit(Ev.RemotePos, movement.localPlanetId, pair.Value.PlayerTransform.position, 0, pair.Key, last.Timestamp);
            }
        }
    }

    public static bool BuildWatched(int planetId, Vector3 pos)
    {
        var list = builds;
        for (var i = 0; i < list.Length; i++)
        {
            if (list[i].Matches(planetId, pos))
            {
                return true;
            }
        }
        return false;
    }

    private static List<int> Near(PlanetFactory factory, bool stations, Vector3 centre, float radius)
    {
        var ids = new List<int>();
        for (var i = 1; i < factory.entityCursor; i++)
        {
            ref var entity = ref factory.entityPool[i];
            var objId = stations ? entity.stationId : entity.storageId;
            if (entity.id == i && objId > 0 && (entity.pos - centre).sqrMagnitude <= radius * radius)
            {
                ids.Add(objId);
            }
        }
        return ids;
    }

    private readonly struct BuildWatch(int id, int planetId, bool hasCentre, Vector3 centre, float radius)
    {
        public int Id { get; } = id;

        public bool Matches(int planet, Vector3 pos)
        {
            return (planetId < 0 || planet == planetId) &&
                   (!hasCentre || (pos - centre).sqrMagnitude <= radius * radius);
        }
    }

    private sealed class RemoteWatch(int id, int[] ids)
    {
        public int Id { get; } = id;
        // null: every other player
        public int[] Ids { get; } = ids;
    }

    // Item counts of one storage box, station or the inventory, kept in fixed arrays (no allocation per frame):
    // what the last frame saw and what this frame sees, by item.
    private sealed class ItemWatch(int id, Ev ev, int planetId, int objectId)
    {
        private const int Slots = 128;
        private readonly int[] lastItems = new int[Slots], lastCounts = new int[Slots];
        private readonly int[] nowItems = new int[Slots], nowCounts = new int[Slots];
        private int lastN, nowN;
        private Vector3 pos;

        public int Id { get; } = id;
        public int ObjectId { get; } = objectId;

        public void Sample()
        {
            nowN = 0;
            switch (ev)
            {
                case Ev.Inventory:
                {
                    var package = GameMain.mainPlayer?.package;
                    if (package != null)
                    {
                        AddGrids(package.grids, package.size);
                    }
                    pos = GameMain.mainPlayer?.position ?? default;
                    break;
                }
                case Ev.Storage:
                {
                    var factory = GameMain.galaxy.PlanetById(planetId)?.factory;
                    var pool = factory?.factoryStorage?.storagePool;
                    var storage = pool != null && ObjectId < pool.Length ? pool[ObjectId] : null;
                    if (storage != null && storage.id == ObjectId)
                    {
                        AddGrids(storage.grids, storage.size);
                        pos = factory.entityPool[storage.entityId].pos;
                    }
                    break;
                }
                case Ev.Station:
                {
                    var factory = GameMain.galaxy.PlanetById(planetId)?.factory;
                    var pool = factory?.transport?.stationPool;
                    var station = pool != null && ObjectId < pool.Length ? pool[ObjectId] : null;
                    if (station?.storage != null && station.id == ObjectId)
                    {
                        foreach (var store in station.storage)
                        {
                            Add(store.itemId, store.count);
                        }
                        pos = factory.entityPool[station.entityId].pos;
                    }
                    break;
                }
            }
        }

        public void EmitChanges()
        {
            for (var i = 0; i < nowN; i++)
            {
                var before = Find(lastItems, lastCounts, lastN, nowItems[i]);
                if (before != nowCounts[i])
                {
                    Emit(nowItems[i], nowCounts[i], before);
                }
            }
            for (var i = 0; i < lastN; i++)
            {
                if (Find(nowItems, nowCounts, nowN, lastItems[i]) == 0 && lastCounts[i] != 0)
                {
                    Emit(lastItems[i], 0, lastCounts[i]);
                }
            }
        }

        public void Commit()
        {
            Array.Copy(nowItems, lastItems, nowN);
            Array.Copy(nowCounts, lastCounts, nowN);
            lastN = nowN;
        }

        public Dictionary<int, int> Counts()
        {
            var counts = new Dictionary<int, int>();
            for (var i = 0; i < lastN; i++)
            {
                counts[lastItems[i]] = lastCounts[i];
            }
            return counts;
        }

        // id: the storage or station, proto: the item, value: its count now, aux: the count before.
        private void Emit(int item, int count, int before)
        {
            var planet = ev == Ev.Inventory ? GameMain.localPlanet?.id ?? 0 : planetId;
            Events.Emit(ev, planet, pos, item, ObjectId, count, 0, before);
        }

        private void AddGrids(StorageComponent.GRID[] grids, int size)
        {
            for (var i = 0; i < size && i < grids.Length; i++)
            {
                Add(grids[i].itemId, grids[i].count);
            }
        }

        private void Add(int item, int count)
        {
            if (item <= 0 || count == 0)
            {
                return;
            }
            for (var i = 0; i < nowN; i++)
            {
                if (nowItems[i] == item)
                {
                    nowCounts[i] += count;
                    return;
                }
            }
            if (nowN < Slots)
            {
                nowItems[nowN] = item;
                nowCounts[nowN++] = count;
            }
        }

        private static int Find(int[] itemIds, int[] counts, int n, int item)
        {
            for (var i = 0; i < n; i++)
            {
                if (itemIds[i] == item)
                {
                    return counts[i];
                }
            }
            return 0;
        }
    }
}

// Prebuilds and buildings as this peer adds and removes them: a player's click on a host, the host's echo on a client,
// a drone finishing a building (the prebuild goes, the entity comes).
[HarmonyPatch(typeof(PlanetFactory))]
public static class BuildEvents_Patch
{
    [HarmonyPostfix]
    [HarmonyPatch(nameof(PlanetFactory.AddPrebuildDataWithComponents))]
    public static void AddPrebuild_Postfix(PlanetFactory __instance, int __result)
    {
        if (__result <= 0 || __instance.prebuildPool == null || __result >= __instance.prebuildPool.Length)
        {
            return;
        }
        ref var prebuild = ref __instance.prebuildPool[__result];
        if (Watches.BuildWatched(__instance.planetId, prebuild.pos))
        {
            Events.Emit(Ev.PrebuildAdd, __instance.planetId, prebuild.pos, prebuild.protoId, __result);
        }
    }

    [HarmonyPostfix]
    [HarmonyPatch(nameof(PlanetFactory.AddEntityDataWithComponents))]
    public static void AddEntity_Postfix(PlanetFactory __instance, int __result, int prebuildId)
    {
        if (__result <= 0 || __instance.entityPool == null || __result >= __instance.entityPool.Length)
        {
            return;
        }
        ref var entity = ref __instance.entityPool[__result];
        if (Watches.BuildWatched(__instance.planetId, entity.pos))
        {
            // value: the prebuild it came from (0: built at once)
            Events.Emit(Ev.EntityAdd, __instance.planetId, entity.pos, entity.protoId, __result, prebuildId);
        }
    }

    // Before the removal clears the slot: what it was and where.
    [HarmonyPrefix]
    [HarmonyPatch(nameof(PlanetFactory.RemovePrebuildWithComponents))]
    public static void RemovePrebuild_Prefix(PlanetFactory __instance, int id)
    {
        if (id <= 0 || __instance.prebuildPool == null || id >= __instance.prebuildPool.Length)
        {
            return;
        }
        ref var prebuild = ref __instance.prebuildPool[id];
        if (prebuild.id == id && Watches.BuildWatched(__instance.planetId, prebuild.pos))
        {
            Events.Emit(Ev.PrebuildRemove, __instance.planetId, prebuild.pos, prebuild.protoId, id);
        }
    }

    [HarmonyPrefix]
    [HarmonyPatch(nameof(PlanetFactory.RemoveEntityWithComponents))]
    public static void RemoveEntity_Prefix(PlanetFactory __instance, int id)
    {
        if (id <= 0 || __instance.entityPool == null || id >= __instance.entityPool.Length)
        {
            return;
        }
        ref var entity = ref __instance.entityPool[id];
        if (entity.id == id && Watches.BuildWatched(__instance.planetId, entity.pos))
        {
            Events.Emit(Ev.EntityRemove, __instance.planetId, entity.pos, entity.protoId, id);
        }
    }
}
