using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using Jondo.Unity.World.Content;

namespace Jondo.Unity.Server.Managers
{
    internal static class GuildRaidFirstFloor
    {
        private const int Madrepire = 8324;
        private const int Kokayou = 8365;

        // The first floor has eighteen groups of one to six monsters across its five underwater maps.
        // The two surface maps and the fight arenas are not part of the objective.
        private static readonly (long Map, int[] GroupSizes)[] Layout =
        {
            (239080206, [2, 3, 5, 6]), // [2,2]
            (239080717, [2, 4, 5]),    // [3,3]
            (239080718, [1, 2, 4, 6]), // [3,2]
            (239081229, [1, 4, 5, 6]), // [4,3]
            (239081230, [2, 3, 5]),    // [4,2]
        };

        private static readonly ConditionalWeakTable<RaidInstance, HashSet<long>> Encounters = new();

        internal static void Populate(RaidInstance raid, int subArea)
        {
            foreach (long map in DatabaseManager.MapsOfSubArea(subArea))
                MobSpawnManager.ClearMap(map);

            var groups = new HashSet<long>();
            foreach (var (map, sizes) in Layout)
            foreach (int size in sizes)
            {
                var members = Enumerable.Range(0, size).Select(_ =>
                    (Random.Shared.Next(2) == 0 ? Madrepire : Kokayou, 0));
                if (MobSpawnManager.SpawnComposed(map, members) is { } group)
                    groups.Add(group.MobId);
            }
            Encounters.Add(raid, groups);
        }

        internal static bool WasLastEncounter(RaidInstance raid, long defeatedGroup)
        {
            if (!Encounters.TryGetValue(raid, out var groups)) return false;
            lock (groups) return groups.Remove(defeatedGroup) && groups.Count == 0;
        }
    }
}
