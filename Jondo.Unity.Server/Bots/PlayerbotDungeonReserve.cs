using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.ServerMods;

namespace Jondo.Unity.Server.Bots;

/// <summary>
/// Supplies real characters to human dungeon searches. Reservations do not add members, spend
/// keys or move characters; bots submit the ordinary matchmaking requests in their own turns.
/// </summary>
internal static class PlayerbotDungeonReserve
{
    /// <param name="WithHealer">The planned group has a healer, so a roster without one is not the planned group.</param>
    internal sealed record Assignment(long HumanLeaderId, int DungeonId, DateTime Since, bool WithHealer = false);
    private static readonly SemaphoreSlim Gate = new(1, 1);
    // A random search offers over a hundred dungeons: each pass weighs only the closest few.
    private const int DungeonsPerSearch = 10;
    private static volatile HashSet<long> _standby = new();
    private static volatile bool _enabled;
    private static string _status = "disabled";

    internal static string Status => Volatile.Read(ref _status);
    internal static bool IsStandby(long characterId) => _enabled && _standby.Contains(characterId);

    internal static bool IsHuman(GameSession? session)
        => session is { IsInWorld: true, HasTransport: true }
            && !SimulatedPlayers.IsSimulated(session.AccountId);

    internal static bool HasHuman(IEnumerable<long> members)
        => members.Any(id => IsHuman(SessionRegistry.FindByCharacter(id)));

    internal static bool SearchStillNeeds(Assignment assignment)
    {
        var seeker = Matchmaking.SeekerOf(assignment.HumanLeaderId);
        // A human already offered a full group needs no extra bots. Bots actually in that
        // offer are protected separately by MatchOf(bot), including the formation handoff.
        return seeker != null && seeker.Dungeons.Contains(assignment.DungeonId) && HasHuman(seeker.Members);
    }

    internal static async Task TickAsync(PlayerbotPopulationOptions options, CancellationToken stop)
    {
        if (!options.EnableDungeonReserve)
        {
            Shutdown();
            return;
        }
        if (!await Gate.WaitAsync(0, stop)) return;
        try
        {
            _enabled = true;
            var now = DateTime.UtcNow;
            var bots = SimulatedPlayers.ManagedBotsSnapshot().Where(bot => !bot.Finished).ToArray();
            int quota = PlayerbotPartyRules.ReserveSize(bots.Length, options.DungeonReservePercent);

            foreach (var bot in bots)
            {
                var assignment = bot.DungeonAssignment;
                if (assignment == null || Matchmaking.MatchOf(bot.CharacterId) != null
                    || Parties.IsInParty(bot.CharacterId)) continue;
                if (!SearchStillNeeds(assignment) || now - assignment.Since > TimeSpan.FromMinutes(5))
                    await bot.CancelDungeonReservationAsync();
            }

            var requests = Matchmaking.WaitingSeekers()
                .Where(seeker => HasHuman(seeker.Members)).OrderBy(seeker => seeker.Since).ToArray();
            int assigned = bots.Count(bot => bot.DungeonAssignment != null);
            int blocked = 0;
            var neededKeys = new HashSet<int>();
            var admissions = new Dictionary<(long Character, int Dungeon), bool?>();
            // The admission reads the bot's bag and keyring, so only under its session turn; a bot
            // whose turn is taken (null) is passed over this pass instead of being read mid-change.
            bool? Admission(SimulatedPlayer bot, DungeonManager.Dungeon dungeon)
            {
                var key = (bot.CharacterId, dungeon.Id);
                if (admissions.TryGetValue(key, out bool? can)) return can;
                var session = bot.Session;
                if (session == null || !session.UnoCadaVez.Wait(0)) return admissions[key] = null;
                try { return admissions[key] = bot.HasDungeonAdmission(dungeon); }
                finally { session.UnoCadaVez.Release(); }
            }
            bool CanEnter(SimulatedPlayer bot, DungeonManager.Dungeon dungeon) => Admission(bot, dungeon) == true;
            // Free characters are listed once per pass; those reserved below leave the list.
            var available = bots.Where(bot => bot.CanReserveForDungeon).ToList();

            foreach (var request in requests)
            {
                if (stop.IsCancellationRequested) break;
                if (now - request.Since < TimeSpan.FromSeconds(Math.Max(0, options.DungeonResponseSeconds))) continue;
                if (Matchmaking.SeekerOf(request.LeaderId) == null) continue;
                var humans = request.Members.Select(SessionRegistry.FindByCharacter).Where(IsHuman).ToArray();
                if (humans.Length == 0) continue;
                int humanLevel = humans.Min(session => session!.State.CharacterLevel);
                int already = bots.Count(bot => bot.DungeonAssignment?.HumanLeaderId == request.LeaderId);
                int missing = PlayerbotPartyRules.MissingPlaces(Matchmaking.GroupSize, request.Members.Count, already);
                if (missing == 0) continue;

                // Check eligibility once per pair per tick, over the offered dungeons closest to
                // the human's level and the one this search's bots already prepare.
                int preparing = bots.FirstOrDefault(bot => bot.DungeonAssignment?.HumanLeaderId == request.LeaderId)
                    ?.DungeonAssignment?.DungeonId ?? 0;
                var plans = request.Dungeons.Select(DungeonManager.Get)
                    .Where(dungeon => dungeon is { AutoGroup: true, FirstRoom: not 0 })
                    .OrderBy(dungeon => dungeon!.Id == preparing ? 0 : 1)
                    .ThenBy(dungeon => Math.Abs(dungeon!.OptimalLevel - humanLevel))
                    .Take(DungeonsPerSearch)
                    .Select(dungeon => new
                    {
                        Dungeon = dungeon!,
                        Candidates = available.Where(bot => PlayerbotPartyRules.DungeonLevelFits(
                                bot.PartyLevel, humanLevel, dungeon!.MinLevel) && Admission(bot, dungeon!) != null)
                            .OrderByDescending(bot => CanEnter(bot, dungeon!))
                            .ThenBy(bot => Math.Abs(bot.PartyLevel - humanLevel) / 4)
                            .ThenBy(_ => Random.Shared.Next()).ToArray()
                    })
                    .OrderByDescending(plan => plan.Candidates.Count(bot => CanEnter(bot, plan.Dungeon)) >= missing)
                    .ThenByDescending(plan => plan.Candidates.Count(bot => CanEnter(bot, plan.Dungeon)))
                    .ThenBy(plan => Math.Abs(plan.Dungeon.OptimalLevel - humanLevel)).ToArray();
                var plan = plans.FirstOrDefault(candidate => candidate.Candidates.Length > 0);
                if (plan == null) { blocked++; continue; }

                // Do not send another set to a different dungeon while the first prepares keys.
                int chosen = preparing != 0 ? preparing : plan.Dungeon.Id;
                plan = plans.FirstOrDefault(candidate => candidate.Dungeon.Id == chosen);
                if (plan == null) { blocked++; continue; }
                // The percentage is an idle standby target, never a cap on human missions.
                // Borrow any available character from the existing population when needed.
                int count = PlayerbotPartyRules.RecruitCount(Matchmaking.GroupSize,
                    request.Members.Count, already, plan.Candidates.Length);
                var existingBreeds = request.Members
                    .Select(SessionRegistry.FindByCharacter)
                    .Where(s => s != null)
                    .Select(s => s!.State.Breed)
                    .Concat(bots.Where(b => b.DungeonAssignment?.HumanLeaderId == request.LeaderId)
                        .Select(b => b.PartyBreed));
                // A bot-filled random group must include an actual healing class.
                // Prefer a specialist Eniripsa; keep tank and damage classes varied.
                var balanced = PlayerbotPartyComposition.Select(plan.Candidates, existingBreeds,
                    count, b => b.PartyBreed);
                bool withHealer = existingBreeds.Any(PlayerbotPartyComposition.IsHealer)
                    || balanced.Any(b => PlayerbotPartyComposition.IsHealer(b.PartyBreed));
                int taken = 0;
                foreach (var bot in balanced)
                {
                    if (Matchmaking.SeekerOf(request.LeaderId) == null) break;
                    if (!bot.ReserveDungeon(new Assignment(request.LeaderId, plan.Dungeon.Id, now, withHealer)))
                    {
                        // A concurrent claim of our first healer must not leave the damage slots committed alone.
                        if (taken == 0 && PlayerbotPartyComposition.IsHealer(bot.PartyBreed)
                            && !existingBreeds.Any(PlayerbotPartyComposition.IsHealer)) break;
                        continue;
                    }
                    available.Remove(bot);
                    assigned++;
                    taken++;
                    if (!CanEnter(bot, plan.Dungeon))
                        foreach (var key in plan.Dungeon.Required) neededKeys.Add(key.Item);
                }
                if (taken < missing) blocked++;
            }

            // Standby characters walk locally and avoid starting fights or another queue.
            var standby = new HashSet<long>();
            foreach (var bot in available.Where(bot => bot.CanReserveForDungeon).OrderBy(bot => bot.DungeonReserveOrder))
            {
                if (standby.Count >= quota) break;
                standby.Add(bot.CharacterId);
            }
            _standby = standby;
            var assignments = bots.Where(bot => bot.DungeonAssignment != null).ToArray();
            foreach (var bot in assignments)
            {
                var dungeon = DungeonManager.Get(bot.DungeonAssignment!.DungeonId);
                if (dungeon != null && !CanEnter(bot, dungeon))
                    foreach (var key in dungeon.Required) neededKeys.Add(key.Item);
            }
            Volatile.Write(ref _status,
                $"reserve {standby.Count}/{quota}; human searches {requests.Length}; assigned {assignments.Length}; "
                + $"unfilled searches {blocked}; needed key templates [{string.Join(",", neededKeys.Order())}]");
        }
        finally { Gate.Release(); }
    }

    internal static void Shutdown()
    {
        bool wasEnabled = _enabled;
        _enabled = false;
        _standby = new HashSet<long>();
        Volatile.Write(ref _status, "disabled");
        // Connected bots stop their ordinary queue on their next action turn. Committed
        // parties continue; disabling the reserve is not a dungeon surrender.
        if (wasEnabled)
            foreach (var bot in SimulatedPlayers.ManagedBotsSnapshot()) bot.WakePlayerbot();
    }
}
