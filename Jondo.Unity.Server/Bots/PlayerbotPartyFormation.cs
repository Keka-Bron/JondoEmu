using System;
using System.Collections.Generic;
using System.Linq;
using Jondo.Unity.World.Maps;

namespace Jondo.Unity.Server.Bots;

/// <summary>Stable party slots on actual walkable cells; no bot shares the leader's tile.</summary>
internal static class PlayerbotPartyFormation
{
    internal static int CellFor(long character, long leader, int leaderCell, int ownCell,
        IEnumerable<long> partyMembers, IReadOnlySet<int> walkable, IReadOnlySet<int> occupiedByOthers)
    {
        if (!MapGeometry.IsValid(leaderCell) || walkable.Count == 0) return -1;
        var members = partyMembers.Where(id => id != leader).Distinct().Order().ToArray();
        int slot = Array.IndexOf(members, character);
        if (slot < 0) return -1;

        var ring = new HashSet<int>();
        var frontier = new[] { leaderCell };
        for (int depth = 1; depth <= 3; depth++)
        {
            frontier = frontier.SelectMany(MapGeometry.GetNeighbors)
                .Where(cell => cell != leaderCell && walkable.Contains(cell) && ring.Add(cell))
                .ToArray();
            if (ring.Count >= members.Length + 4) break;
        }

        // Every follower gets a different stable preferred cell. Current occupancy is only
        // a fallback check: transient movement must not reshuffle the whole party.
        var candidates = ring.OrderBy(cell => MapGeometry.Distance(leaderCell, cell))
            .ThenBy(cell => cell).ToArray();
        if (candidates.Length == 0) return -1;
        int ideal = slot % candidates.Length;
        if (!occupiedByOthers.Contains(candidates[ideal]) || candidates[ideal] == ownCell)
            return candidates[ideal];
        int reserved = Math.Min(members.Length, candidates.Length);
        // Keep all other members' preferred slots reserved. Otherwise each bot
        // dodges into the next bot's designated tile, creating perpetual shuffling.
        for (int offset = 1; offset < candidates.Length; offset++)
        {
            int alternativeIndex = (ideal + offset) % candidates.Length;
            if (alternativeIndex < reserved) continue;
            int alternative = candidates[alternativeIndex];
            if (!occupiedByOthers.Contains(alternative) || alternative == ownCell)
                return alternative;
        }
        // An overcrowded room must not force a bot onto somebody else's sprite.
        return ownCell == leaderCell ? -1 : ownCell;
    }
}
