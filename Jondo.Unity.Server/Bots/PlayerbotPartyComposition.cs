using System;
using System.Collections.Generic;
using System.Linq;

namespace Jondo.Unity.Server.Bots;

/// <summary>
/// Role composition for native random dungeon recruitment. The strongest available
/// healer is chosen before filling damage slots; owners and accepted party members
/// are never replaced. Input order is the existing access/level priority.
/// </summary>
internal static class PlayerbotPartyComposition
{
    internal static bool IsHealer(int breed) => breed is 7 or 15;
    internal static bool IsFrontliner(int breed) => breed is 1 or 11 or 12 or 14 or 18;

    // Eniripsa first, then Foggernaut. A Sadida without direct heals cannot fill this seat.
    private static int HealerRank(int breed) => breed switch
    {
        7 => 0,
        15 => 1,
        _ => int.MaxValue,
    };

    // Rotate within a role between searches. We can only choose a new class for a
    // vacant bot account. Never rewrite a saved character to fill a missing role.
    internal static int[] LobbyPreference(IReadOnlyList<int> breeds, int[] party, int rotation)
    {
        if (!party.Any(IsHealer))
            return breeds.Where(IsHealer).OrderBy(HealerRank).ToArray();
        bool needFront = !party.Any(IsFrontliner);
        // Every third search has a flexible damage slot so close-range classes also rotate in.
        bool needRange = !party.Any(IsRanged) && rotation % 3 != 0;
        int Rank(int breed)
        {
            if (needFront && IsFrontliner(breed)) return 0;
            if (needRange && IsRanged(breed)) return 1;
            return IsHealer(breed) ? 3 : 2;
        }
        // Rotate each tier separately so sparse classes are not biased by class id gaps.
        return breeds.Distinct().GroupBy(b => (Copies: party.Count(p => p == b), Role: Rank(b)))
            .OrderBy(g => g.Key.Copies).ThenBy(g => g.Key.Role)
            .SelectMany(g => {
                var group = g.OrderBy(b => b).ToArray();
                // Do not skip classes when the size of a tier is divisible by three.
                int turn = !party.Any(IsFrontliner) && g.Key.Role == 0 ? rotation
                    : rotation % 3 == 0 ? rotation / 3 : rotation - rotation / 3;
                int start = (int)((uint)turn % (uint)group.Length);
                return group.Skip(start).Concat(group.Take(start));
            }).ToArray();
    }

    private static bool IsRanged(int breed) => breed is 2 or 3 or 9 or 13 or 17 or 20;

    internal static IReadOnlyList<T> Select<T>(IEnumerable<T> orderedCandidates,
        IEnumerable<int> existingBreeds, int slots, Func<T, int> breedOf) where T : class
    {
        if (slots <= 0) return Array.Empty<T>();
        var candidates = orderedCandidates.ToList();
        var party = existingBreeds.ToList();
        var result = new List<T>(slots);

        void Take(T bot)
        {
            result.Add(bot);
            party.Add(breedOf(bot));
            candidates.Remove(bot);
        }

        // A healer comes first when one can be had. It is a preference, not a condition: with no healer of
        // the level bracket the group still forms, or the player's search would wait for ever.
        if (!party.Any(IsHealer))
        {
            var healer = candidates
                .Select((bot, index) => (bot, index))
                .Where(x => IsHealer(breedOf(x.bot)))
                .OrderBy(x => HealerRank(breedOf(x.bot)))
                .ThenBy(x => x.index)
                .Select(x => x.bot).FirstOrDefault();
            if (healer != null) Take(healer);
        }

        if (result.Count < slots && !party.Any(IsFrontliner))
        {
            var tank = candidates.FirstOrDefault(b => IsFrontliner(breedOf(b)));
            if (tank != null) Take(tank);
        }

        // Fill remaining spaces without stacking the same class. Keep the
        // pre-ranked dungeon-access and level ordering as the final tiebreaker.
        while (result.Count < slots && candidates.Count > 0)
        {
            var chosen = candidates
                .Select((bot, index) => (bot, index))
                .OrderBy(x => party.Count(p => p == breedOf(x.bot)))
                .ThenBy(x => IsHealer(breedOf(x.bot)) ? 1 : 0)
                .ThenBy(x => x.index)
                .First().bot;
            Take(chosen);
        }

        return result;
    }
}
