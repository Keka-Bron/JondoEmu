using System.Diagnostics;
using Jondo.Unity.Server.Mods;
using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Refusal = Jondo.Unity.Protocol.Game.DungeonMatchmakingSearchRefusalReason;
using Acceptance = Jondo.Unity.Protocol.Game.DungeonMatchmakingAcceptResult;
using Slice = Jondo.Unity.Protocol.Game.DungeonMatchmakingLevelSlice;

namespace Jondo.Unity.Server.Handlers;

/// <summary>Dungeon search, ready checks, group admission and votes.</summary>
public static class MatchmakingHandler
{
    private static Timer? _ticker;
    private static readonly object TickerLock = new();
    private static readonly TimeSpan TurnTimeout = TimeSpan.FromSeconds(10);
    private static int _ticking;

    internal static async Task<bool> TryHandleAsync(GameSession session, GameRequest request, int uid)
    {
        if (request is not (DungeonMatchmakingAvailableDungeonsRequest or DungeonMatchmakingSearchRequest
            or DungeonMatchmakingStopSearchRequest or DungeonMatchmakingAcceptRequest or DungeonMatchmakingRefuseRequest
            or DungeonMatchmakingSurrenderRequest or DungeonMatchmakingKickRefuseRequest)) return false;
        if (!GameEntryDispatch.IsAllowed(session, request)) return true;

        switch (request)
        {
            case DungeonMatchmakingAvailableDungeonsRequest:
                var ids = SearchDungeons().Select(d => d.Id).Distinct().Order();
                var ban = Matchmaking.BanLeft(session.CharacterId, DateTime.UtcNow);
                await session.SendAsync(new DungeonMatchmakingAvailableDungeonsResponse(
                    ids.Select(id => new DungeonMatchmakingAvailableDungeon(id, AnomalyPercentage: AnomalyHandler.ZoneBonusAt(DungeonManager.Get(id).FirstRoom))).ToArray(),
                    ban > TimeSpan.Zero ? Seconds(ban) : null), uid);
                break;
            case DungeonMatchmakingSearchRequest search: await SearchAsync(session, search.Search, uid); break;
            case DungeonMatchmakingStopSearchRequest: await StopAsync(session, uid); break;
            case DungeonMatchmakingAcceptRequest: await AcceptAsync(session, uid); break;
            case DungeonMatchmakingRefuseRequest: await DeclineAsync(session.CharacterId); break;
            case DungeonMatchmakingSurrenderRequest vote: await SurrenderAsync(session, vote.Accepted); break;
            case DungeonMatchmakingKickRefuseRequest:
                if (Parties.Of(session.CharacterId) is { } party && Parties.IsInParty(session.CharacterId))
                    await KickBallotAsync(session, party, 0, false);
                break;
        }
        return true;
    }

    private static long Seconds(TimeSpan remaining) => Math.Max(1, (long)Math.Ceiling(remaining.TotalSeconds));

    private static Task TellAsync(long characterId, GameEvent message) =>
        SessionRegistry.FindByCharacter(characterId) is { IsInWorld: true } recipient
            ? SessionRegistry.SendToAsync([recipient], message) : Task.CompletedTask;

    private static async Task TellAllAsync(IEnumerable<long> members, GameEvent message)
    {
        foreach (long member in members) await TellAsync(member, message);
    }

    private static void EnsureTicking()
    {
        lock (TickerLock)
        {
            if (_ticker != null) return;
            // A process-wide timer must not retain the session that first queued.
            using var flow = ExecutionContext.SuppressFlow();
            _ticker = new Timer(static state => _ = TickAsync(), null, TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(5));
        }
    }

    private static async Task TickAsync()
    {
        if (Interlocked.Exchange(ref _ticking, 1) == 1) return;
        try
        {
            await ExpireAsync(DateTime.UtcNow);
            await TryMatchAsync(DateTime.UtcNow);
            await ExpireVotesAsync(DateTime.UtcNow);
        }
        catch (Exception ex) { Console.WriteLine($"[Matchmaking] Search tick failed: {ex.Message}"); }
        finally { Interlocked.Exchange(ref _ticking, 0); }
    }

    private static IEnumerable<DungeonManager.Dungeon> SearchDungeons() =>
        DungeonManager.All.Values.Where(d => d.AutoGroup && d.FirstRoom != 0);

    // A low entrance minimum alone is unsafe: some such dungeons are intended for level 200.
    public static bool FitsGroupLevel(DungeonManager.Dungeon? dungeon, int lowestMemberLevel, bool randomSearch = false) =>
        dungeon != null && lowestMemberLevel > 0 && dungeon.MinLevel <= lowestMemberLevel
        && dungeon.OptimalLevel <= Math.Min(200, lowestMemberLevel + (randomSearch || !IsClassic36 ? 20 : 10));

    private static bool IsClassic36 => Jondo.Unity.Protocol.Game.Wire.GameCodec.JondoVersion.StartsWith("3.6.", StringComparison.Ordinal);

    // Preserve the server's 20-level bands. Do not widen December's seventh choice to level 200.
    internal static bool MatchesRandomTier(DungeonManager.Dungeon dungeon, IReadOnlyList<Slice> requested)
    {
        Slice tier = RandomTier(dungeon);
        return tier != Slice.Unknown0 && requested.Contains(tier);
    }

    // A reserve player volunteering for a random seeker should use the same
    // public queue and key rules. A classic reservation still names one dungeon.
    internal static DungeonMatchmakingSearchRequest? ReservedSearch(DungeonManager.Dungeon dungeon, bool random)
    {
        if (!random) return new(new DungeonMatchmakingSearchRequestCaseClassic(new([dungeon.Id])));
        var tier = RandomTier(dungeon);
        if (tier == Slice.Unknown0) return null;
        return new(new DungeonMatchmakingSearchRequestCaseRandom(new([tier])));
    }

    private static Slice RandomTier(DungeonManager.Dungeon dungeon)
        => dungeon.OptimalLevel switch
        {
            <= 0 => Slice.Unknown0,
            <= 20 => Slice.Slice1,
            <= 40 => Slice.Slice2,
            <= 60 => Slice.Slice3,
            <= 80 => Slice.Slice4,
            <= 100 => Slice.Slice5,
            <= 120 => Slice.Slice6,
            <= 140 => Slice.Slice7,
#if JONDO_PROTOCOL_DECEMBER
            _ => Slice.Unknown0,
#else
            <= 160 => Slice.Slice8,
            <= 180 => Slice.Slice9,
            _ => Slice.Slice10,
#endif
        };

    private static DungeonMatchmakingSearchStartedEvent Started(Matchmaking.Seeker seeker) => new(
        new DungeonMatchmakingSearchStartedEventCaseActive(new(seeker.Dungeons.ToArray())),
#if JONDO_MODERN_PROTOCOL
        EstimatedWaitSeconds: null);
#else
        EstimatedWaitSeconds: 0);
#endif

    private static GameSession? AttachedHero(long id, out long controller)
    {
        controller = 0;
        if (FightParticipants.Policy?.FindParticipant(id) is not { } link
            || link.Session is not GameSession hero || link.Session.HasClient || hero.CharacterId != id
            || SessionRegistry.FindByCharacter(link.ControllerId) is not { IsInWorld: true } owner
            || owner.Stream == null || owner.AccountId != hero.AccountId || Parties.Of(id) is not { } party
            || Parties.Of(link.ControllerId) != party) return null;
        controller = link.ControllerId;
        return hero;
    }

    private static async Task SearchAsync(GameSession session, DungeonMatchmakingSearchRequestCase search, int uid)
    {
        Task Refuse(Refusal reason) => session.SendAsync(new DungeonMatchmakingSearchResponse(
            new DungeonMatchmakingSearchResponseCaseRefused(new(reason))), uid);

        long who = session.CharacterId;
        var party = Parties.IsInParty(who) ? Parties.Of(who) : null;
        if (party != null && party.LeaderId != who) { await Refuse(Refusal.NotLeader); return; }
        if (search is DungeonMatchmakingSearchRequestCaseNone) { await Refuse(Refusal.InvalidRequest); return; }
        var members = party == null ? new List<long> { who } : Parties.MembersOf(party).ToList();
        var now = DateTime.UtcNow;
        var banned = members.Max(m => Matchmaking.BanLeft(m, now));
        if (banned > TimeSpan.Zero)
        {
            await session.SendAsync(new DungeonMatchmakingSearchResponse(
                new DungeonMatchmakingSearchResponseCaseBanned(new(Seconds(banned)))), uid);
            return;
        }

        List<int> dungeons;
        int completing = 0;
        bool randomSearch = search is DungeonMatchmakingSearchRequestCaseRandom;
        if (randomSearch && party != null) { await Refuse(Refusal.InvalidRequest); return; }
        if (search is DungeonMatchmakingSearchRequestCasePartyCompletion)
        {
            if (party == null || Matchmaking.GroupOf(party.Id) is not { } group || DungeonManager.Get(group.DungeonId) == null)
            {
                await Refuse(Refusal.InvalidRequest);
                return;
            }
            if (members.Count >= Math.Min(group.Size, Matchmaking.GroupSize)) { await Refuse(Refusal.NoDungeonLeft); return; }
            dungeons = [group.DungeonId];
            completing = party.Id;
        }
        else
        {
            IEnumerable<DungeonManager.Dungeon> selected = search switch
            {
                DungeonMatchmakingSearchRequestCaseClassic classic => classic.Value.DungeonIds.Distinct()
                    .Select(DungeonManager.Get).OfType<DungeonManager.Dungeon>().Where(d => d.AutoGroup && d.FirstRoom != 0),
                DungeonMatchmakingSearchRequestCaseRandom random => SearchDungeons().Where(d => MatchesRandomTier(d, random.Value.LevelSlices)),
                _ => [],
            };
            var offered = selected.ToList();
            if (offered.Count == 0) { await Refuse(Refusal.EmptySlice); return; }
            int lowest = members.Min(id => SessionRegistry.FindByCharacter(id)?.State.CharacterLevel
                ?? DatabaseManager.GetCharacterById(id)?.Level ?? 0);
            var levelled = offered.Where(d => FitsGroupLevel(d, lowest, randomSearch)).ToList();
            if (levelled.Count == 0) { await Refuse(Refusal.BadRequiredLevel); return; }
            dungeons = levelled.Where(d => randomSearch || DungeonHandler.CanEnterByMatch(session, d)).Select(d => d.Id).ToList();
            if (dungeons.Count == 0) { await Refuse(Refusal.KeyMissing); return; }
            if (members.Count >= Matchmaking.GroupSize) { await Refuse(Refusal.NoDungeonLeft); return; }
        }

        var controllers = new Dictionary<long, long>();
        foreach (var id in members)
            if (AttachedHero(id, out var owner) != null && members.Contains(owner))
                controllers[id] = owner;
        var seeker = new Matchmaking.Seeker { RandomSearch = randomSearch, HeroControllers = controllers, LeaderId = who, Members = members, Dungeons = dungeons, CompletingParty = completing };
        if (!Matchmaking.Join(seeker)) { await Refuse(Refusal.InvalidRequest); return; }
        await TellAllAsync(members, Started(seeker));
        await session.SendAsync(new DungeonMatchmakingSearchResponse(new DungeonMatchmakingSearchResponseCaseAccepted(new())), uid);
        EnsureTicking();
        await TryMatchAsync(DateTime.UtcNow);
    }

    private static DungeonMatchmakingResultEvent Failed(bool resume) =>
        new(new DungeonMatchmakingResultEventCaseFailure(new(ContinueSearch: resume)));

    private static async Task StopAsync(GameSession session, int uid)
    {
        var (queued, offer) = Matchmaking.Cancel(session.CharacterId);
        if (offer != null) await FailedOfferAsync(offer, session.CharacterId);
        await session.SendAsync(new DungeonMatchmakingStopSearchResponse(DungeonMatchmakingStopReason.Stopped), uid);
        if (queued != null) await TellAllAsync(queued.Members.Where(id => id != session.CharacterId), Failed(false));
    }

    internal static async Task DisconnectedAsync(long who)
    {
        var (queued, offer) = Matchmaking.Cancel(who);
        if (offer != null) await FailedOfferAsync(offer, who, disconnected: true);
        if (queued != null) await TellAllAsync(queued.Members.Where(id => id != who), Failed(false));
    }

    internal static async Task TellReadyCheckAsync(Matchmaking.Match match, DateTime now)
    {
        var accepted = Matchmaking.Read(() => match.Accepted.ToHashSet());
        var participants = match.Members.Select(id =>
        {
            var state = (SessionRegistry.FindByCharacter(id) ?? AttachedHero(id, out _))?.State;
            return new DungeonMatchmakingParticipant(accepted.Contains(id)
                ? DungeonMatchmakingParticipantStatus.Accepted : DungeonMatchmakingParticipantStatus.Waiting,
                state?.Sex == 1 ? Gender.Female : Gender.Male, state?.Breed ?? 0);
        }).ToArray();
        long remaining = Math.Max(0, (long)Math.Floor((match.Deadline - now).TotalSeconds));
        foreach (long id in match.Members.Where(id => !match.AlreadyIn(id)))
            await TellAsync(id, new DungeonMatchmakingReadyCheckEvent(participants, remaining, accepted.Contains(id), match.DungeonId));
    }

    private static async Task TryMatchAsync(DateTime now)
    {
        while (Matchmaking.TryMatch(Matchmaking.GroupSize, now,
            id => SessionRegistry.FindByCharacter(id)?.IsInWorld == true || AttachedHero(id, out _) != null) is { } match)
            await TellReadyCheckAsync(match, now);
    }

    private static async Task AcceptAsync(GameSession session, int uid)
    {
        Task Answer(Acceptance result) => session.SendAsync(new DungeonMatchmakingAcceptResponse(result), uid);
        long who = session.CharacterId;
        var offer = Matchmaking.MatchOf(who);
        if (offer == null || offer.AlreadyIn(who)) { await Answer(Acceptance.NoWaitingInvitation); return; }
        var dungeon = DungeonManager.Get(offer.DungeonId);
        int level = session.State.CharacterLevel;
        var refusal = session.State.IsInFight ? Acceptance.PlayerOccupied
            : !FitsGroupLevel(dungeon, level, offer.RandomFor(who)) ? Acceptance.DungeonCriterion
            : !offer.RandomFor(who) && !DungeonHandler.CanEnterByMatch(session, dungeon) ? Acceptance.KeyNeeded
            : Acceptance.Success;
        if (refusal != Acceptance.Success)
        {
            await Answer(refusal);
            await DeclineAsync(who, offer);
            return;
        }

        var (match, all) = Matchmaking.Accept(who, offer);
        if (match == null) { await Answer(Acceptance.NoWaitingInvitation); return; }
        await TellReadyCheckAsync(match, DateTime.UtcNow);
        await Answer(Acceptance.Success);
        if (all) _ = Task.Run(() => FormAsync(match, TurnTimeout));
    }

    private static Task DeclineAsync(long who, Matchmaking.Match? expected = null) =>
        Matchmaking.Refuse(who, expected) is { } match ? FailedOfferAsync(match, who) : Task.CompletedTask;

    // Only the stop requester has a correlation ID. Peers learn whether they remain
    // queued through the failure case, followed by their active search if requeued.
    private static async Task FailedOfferAsync(Matchmaking.Match match, long? declined, bool disconnected = false)
    {
        foreach (var seeker in match.Seekers)
        {
            bool resume = declined is long who ? !seeker.Members.Contains(who) : seeker.Members.All(match.Accepted.Contains);
            foreach (long member in seeker.Members)
            {
                if (disconnected && member == declined) continue;
                await TellAsync(member, Failed(resume));
                if (resume) await TellAsync(member, Started(seeker));
            }
        }
    }

    internal static async Task ExpireAsync(DateTime now)
    {
        foreach (var match in Matchmaking.Expire(now)) await FailedOfferAsync(match, null);
    }

    internal static async Task FormAsync(Matchmaking.Match match, TimeSpan timeout)
    {
        try
        {
            // Acceptance removed the offer from the queue. A failed reservation ends
            // the search for everyone; send only after releasing any turns we got.
            if (!await TryFormAsync(match, timeout)) await TellAllAsync(match.Members, Failed(false));
        }
        catch (Exception ex) { Console.WriteLine($"[Matchmaking] The group could not be made: {ex.Message}"); }
    }

    private static async Task<bool> TryFormAsync(Matchmaking.Match match, TimeSpan timeout)
    {
        // Dungeon admission moves and charges followers under their controller's turn.
        var heroes = match.Seekers.SelectMany(s => s.HeroControllers).ToDictionary();
        var newcomers = match.Members.Where(m => !match.AlreadyIn(m) && !heroes.ContainsKey(m)).ToArray();
        var reserved = new Dictionary<long, (GameSession Session, IDisposable Turn)>();
        try
        {
            // One deadline for the whole group. Acquire in a consistent order, but
            // keep the original member order for party leadership and admission.
            var elapsed = Stopwatch.StartNew();
            foreach (long id in newcomers.Order())
            {
                var session = SessionRegistry.FindByCharacter(id);
                if (session == null) return false;
                var remaining = timeout - elapsed.Elapsed;
                var turn = await session.TryEnterTurnAsync(remaining > TimeSpan.Zero ? remaining : TimeSpan.Zero);
                if (turn == null)
                {
                    Console.WriteLine($"[Matchmaking] Match {match.Id} cancelled waiting for {id}'s turn.");
                    return false;
                }
                reserved.Add(id, (session, turn));
            }

            var dungeon = DungeonManager.Get(match.DungeonId);
            if (dungeon == null) return false;
            var completing = match.Completing;
            var cameFrom = new Dictionary<long, (long MapId, int CellId)>();
            foreach (long id in newcomers)
            {
                var player = reserved[id].Session;
                if (!player.IsInWorld || player.CharacterId != id || SessionRegistry.FindByCharacter(id) != player
                    || player.State.IsInFight || !FitsGroupLevel(dungeon, player.State.CharacterLevel, match.RandomFor(id))) return false;
                if (!match.RandomFor(id) && !DungeonHandler.CanEnterByMatch(player, dungeon)) return false;
                cameFrom[id] = (player.MapId, player.State.CellId);
            }

            foreach (var (id, owner) in heroes)
            {
                if (AttachedHero(id, out var current) is not { } hero || current != owner) return false;
                if (match.AlreadyIn(id)) continue;
                if (!reserved.ContainsKey(owner) || hero.State.IsInFight
                    || !FitsGroupLevel(dungeon, hero.State.CharacterLevel)
                    || !DungeonHandler.CanEnterByMatch(hero, dungeon)) return false;
                cameFrom[id] = (hero.MapId, hero.State.CellId);
            }

            long room = 0;
            if (completing != null)
            {
                long leaderMap = SessionRegistry.FindByCharacter(completing.LeaderId)?.MapId ?? 0;
                if (dungeon.Rooms.Contains(leaderMap)) room = leaderMap;
            }
            var party = await PartyHandler.FormAsync(match.Members.ToList());
            if (completing != null) Matchmaking.Joined(party.Id, cameFrom);
            else Matchmaking.Made(party.Id, match.DungeonId, cameFrom);

            var success = new DungeonMatchmakingResultEvent(new DungeonMatchmakingResultEventCaseSuccess(new(match.DungeonId)));
            foreach (long id in newcomers)
            {
                var (session, turn) = reserved[id];
                reserved.Remove(id);
                using var admission = turn;
                await session.SendAsync(success);
                bool randomEntry = match.RandomFor(id);
                if (await DungeonHandler.EnterByMatchAsync(session, dungeon, room, randomEntry) && randomEntry)
                {
                    Matchmaking.MarkMercenary(party.Id, id);
                    await AlterationHandler.RefreshMercenaryAsync(session);
                }
            }
            return true;
        }
        finally
        {
            foreach (var reservation in reserved.Values) reservation.Turn.Dispose();
        }
    }

    internal static bool IsFull(Parties.Party party) => Matchmaking.GroupOf(party.Id) is { } group
        && Parties.MembersOf(party).Count >= group.Size;

    private static bool[] Ballots(Matchmaking.Vote vote) => Matchmaking.Read(() => vote.Ballots.Select(b => b.Yes).ToArray());

    private static async Task SurrenderAsync(GameSession session, bool yes)
    {
        long who = session.CharacterId;
        if (Parties.Of(who) is not { } party || !Parties.IsInParty(who) || Matchmaking.GroupOf(party.Id) is not { } group) return;
        var members = Parties.MembersOf(party);
        if (Matchmaking.Read(() => group.Surrender == null) && members.Any(id => SessionRegistry.FindByCharacter(id)?.State.IsInFight == true))
        {
            await session.SendAsync(new DungeonMatchmakingSurrenderResultEvent(DungeonMatchmakingSurrenderResult.NotFavorable));
            return;
        }
        var now = DateTime.UtcNow;
        var (what, vote, result, wait) = Matchmaking.VoteSurrender(party.Id, who, yes, members, now);
        if (what == Matchmaking.Ballot.Cooldown)
        {
            await session.SendAsync(new DungeonMatchmakingSurrenderCooldownEvent(Seconds(wait)));
            return;
        }
        if (what == Matchmaking.Ballot.Refused || vote == null) return;
        await TellAllAsync(members, new DungeonMatchmakingSurrenderVoteEvent(Ballots(vote),
            Math.Max(0, (long)Math.Ceiling((vote.Deadline - now).TotalSeconds))));
        if (result != null) await SurrenderOverAsync(party, group, result.Value);
    }

    private static async Task SurrenderOverAsync(Parties.Party party, Matchmaking.Group group, Matchmaking.Outcome outcome)
    {
        var members = Parties.MembersOf(party);
        await TellAllAsync(members, new DungeonMatchmakingSurrenderResultEvent(outcome switch
        {
            Matchmaking.Outcome.Favorable => DungeonMatchmakingSurrenderResult.Favorable,
            Matchmaking.Outcome.NotFavorable => DungeonMatchmakingSurrenderResult.NotFavorable,
            Matchmaking.Outcome.Expired => DungeonMatchmakingSurrenderResult.Expired,
            _ => throw new ArgumentOutOfRangeException(nameof(outcome)),
        }));
        if (outcome != Matchmaking.Outcome.Favorable) return;
        var back = Matchmaking.Read(() => members.ToDictionary(id => id, id => group.CameFrom.GetValueOrDefault(id)));
        Matchmaking.Disband(party.Id);
        await PartyHandler.BreakUpAsync(party);
        _ = Task.Run(async () =>
        {
            foreach (var (member, from) in back) await SendBackAsync(member, from, group.DungeonId);
        });
    }

    private static async Task SendBackAsync(long characterId, (long MapId, int CellId) from, int dungeonId)
    {
        var session = SessionRegistry.FindByCharacter(characterId);
        if (session is not { HasTransport: true } || from.MapId == 0 || DungeonManager.Get(dungeonId) is not { } dungeon) return;
        using var turn = await session.TryEnterTurnAsync(TurnTimeout);
        if (turn == null)
        {
            Console.WriteLine($"[Matchmaking] Timed out returning {characterId} from dungeon {dungeonId}.");
            return;
        }
        try
        {
            if (!session.IsInWorld || session.CharacterId != characterId || SessionRegistry.FindByCharacter(characterId) != session
                || !dungeon.Rooms.Contains(session.MapId) || session.State.IsInFight) return;
            await TeleportHandler.ToMapAsync(session, from.MapId, from.CellId);
        }
        catch (Exception ex) { Console.WriteLine($"[Matchmaking] {characterId} could not be sent back: {ex.Message}"); }
    }

    internal static async Task KickBallotAsync(GameSession session, Parties.Party party, long target, bool yes)
    {
        var now = DateTime.UtcNow;
        var members = Parties.MembersOf(party);
        var (what, vote, result, wait) = Matchmaking.VoteKick(party.Id, session.CharacterId, target, yes, members, now);
        if (what == Matchmaking.Ballot.Cooldown)
        {
            await session.SendAsync(new DungeonMatchmakingKickCooldownEvent(Seconds(wait)));
            return;
        }
        if (what == Matchmaking.Ballot.Refused || vote == null) return;
        await TellAllAsync(members, new DungeonMatchmakingKickVoteEvent(Ballots(vote), vote.Target,
            Math.Max(0, (long)Math.Ceiling((vote.Deadline - now).TotalMilliseconds))));
        if (result != null && Matchmaking.GroupOf(party.Id) is { } group)
            await KickOverAsync(party, group, vote.Target, result.Value);
    }

    private static async Task KickOverAsync(Parties.Party party, Matchmaking.Group group, long target, Matchmaking.Outcome outcome)
    {
        await TellAllAsync(Parties.MembersOf(party), new DungeonMatchmakingKickResultEvent(target, outcome switch
        {
            Matchmaking.Outcome.Favorable => DungeonMatchmakingKickResult.Favorable,
            Matchmaking.Outcome.NotFavorable => DungeonMatchmakingKickResult.NotFavorable,
            Matchmaking.Outcome.Expired => DungeonMatchmakingKickResult.Expired,
            _ => throw new ArgumentOutOfRangeException(nameof(outcome)),
        }));
        if (outcome != Matchmaking.Outcome.Favorable) return;
        if (!ServerSettings.Current.DisableDungeonSearchPenalties &&
            Matchmaking.Mercenary(party.Id, target, group.DungeonId, finish: true))
            MercenaryRewards.SpendSlot(target);
        Matchmaking.Ban(target, DateTime.UtcNow.AddSeconds(Matchmaking.BanSeconds));
        var from = Matchmaking.Read(() => group.CameFrom.GetValueOrDefault(target));
        await PartyHandler.PutOutAsync(party, target);
        _ = Task.Run(() => SendBackAsync(target, from, group.DungeonId));
    }

    internal static async Task LeftAsync(Parties.Party party, long who, bool dissolved, bool penalised)
    {
        var group = Matchmaking.GroupOf(party.Id);
        if (group == null) return;
        var now = DateTime.UtcNow;
        if (penalised && !ServerSettings.Current.DisableDungeonSearchPenalties)
        {
            Matchmaking.Ban(who, now.AddSeconds(Matchmaking.BanSeconds));
            await TellAsync(who, new DungeonMatchmakingLeavePenaltyEvent(Matchmaking.BanSeconds));
        }
        if (dissolved) { Matchmaking.Disband(party.Id); return; }
        foreach (var (vote, kick, result) in Matchmaking.Left(party.Id, who, now))
        {
            if (kick) await KickOverAsync(party, group, vote.Target, result);
            else await SurrenderOverAsync(party, group, result);
        }
    }

    internal static async Task ExpireVotesAsync(DateTime now)
    {
        foreach (var (group, vote, kick) in Matchmaking.ExpireVotes(now))
        {
            var party = Parties.Get(group.PartyId);
            if (party == null) { Matchmaking.Disband(group.PartyId); continue; }
            if (kick) await KickOverAsync(party, group, vote.Target, Matchmaking.Outcome.Expired);
            else await SurrenderOverAsync(party, group, Matchmaking.Outcome.Expired);
        }
    }
}
