using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Xunit;
using Slice = Jondo.Unity.Protocol.Game.DungeonMatchmakingLevelSlice;
using Refusal = Jondo.Unity.Protocol.Game.DungeonMatchmakingSearchRefusalReason;

namespace Jondo.Unity.Tests.World;

[Collection("lobbies")]
public sealed class MatchmakingTests : IDisposable
{
    public MatchmakingTests()
    {
        Matchmaking.Clear();
        if (!DungeonManager.IsLoaded) DungeonManager.Initialize();
    }

    public void Dispose() => Matchmaking.Clear();

    private static Matchmaking.Seeker Seeker(DateTime since, int[] dungeons, params long[] members)
        => new() { LeaderId = members[0], Members = members.ToList(), Dungeons = dungeons.ToList(), Since = since };

    private static DungeonMatchmakingSearchRequest Classic(params int[] ids) =>
        new(new DungeonMatchmakingSearchRequestCaseClassic(new(ids)));

    private static Refusal Refused(MatchmakingClient player, int uid = -9) =>
        Assert.IsType<DungeonMatchmakingSearchResponseCaseRefused>(player.Next<DungeonMatchmakingSearchResponse>(uid).Result).Value.Reason;

    private static void Started(MatchmakingClient player, params int[] dungeons)
    {
        var started = player.Next<DungeonMatchmakingSearchStartedEvent>();
        Assert.Equal(dungeons, Assert.IsType<DungeonMatchmakingSearchStartedEventCaseActive>(started.Search).Value.DungeonIds);
#if JONDO_MODERN_PROTOCOL
        Assert.Null(started.EstimatedWaitSeconds);
#else
        Assert.Equal(0L, started.EstimatedWaitSeconds);
#endif
    }

    private static void Failed(MatchmakingClient player, bool resume)
    {
        var result = player.Next<DungeonMatchmakingResultEvent>().Result;
        Assert.Equal(resume, Assert.IsType<DungeonMatchmakingResultEventCaseFailure>(result).Value.ContinueSearch);
    }

    [Fact]
    public async Task The_window_lists_available_dungeons_and_search_checks_entry_and_keys()
    {
        using var guest = new MatchmakingClient(0, inWorld: false);
        await guest.Send(new DungeonMatchmakingAvailableDungeonsRequest());
        guest.Quiet();
        using var player = new MatchmakingClient(1);
        Matchmaking.Join(Seeker(DateTime.UtcNow, [141, 3], 9_100_000_001));
        await player.Send(new DungeonMatchmakingAvailableDungeonsRequest(), int.MinValue);
        var state = player.Next<DungeonMatchmakingAvailableDungeonsResponse>(int.MinValue);
        Assert.Null(state.BanSeconds);
        Assert.Equal(DungeonManager.All.Values.Where(d => d.AutoGroup && d.FirstRoom != 0).Select(d => d.Id).Order(),
            state.Dungeons.Select(d => d.DungeonId));
        Assert.All(state.Dungeons, d => Assert.Equal(
            AnomalyHandler.ZoneBonusAt(DungeonManager.Get(d.DungeonId).FirstRoom), d.AnomalyPercentage));
        Assert.Contains(state.Dungeons, d => d.DungeonId == 141);
        await player.Send(new DungeonMatchmakingSearchRequest(new DungeonMatchmakingSearchRequestCaseNone()));
        Assert.Equal(Refusal.InvalidRequest, Refused(player));
        await player.Send(new DungeonMatchmakingSearchRequest(new DungeonMatchmakingSearchRequestCaseRandom(new([Slice.Unknown0]))));
        Assert.Equal(Refusal.EmptySlice, Refused(player));
        await player.Send(Classic(8), 0);
        Assert.Equal(Refusal.KeyMissing, Refused(player, 0));
        player.Session.State.CharacterLevel = 1;
        await player.Send(Classic(8));
        Assert.Equal(Refusal.BadRequiredLevel, Refused(player));
        Assert.Null(Matchmaking.SeekerOf(player.Id));
        await player.Send(new DungeonMatchmakingAcceptRequest(), 0);
        Assert.Equal(DungeonMatchmakingAcceptResult.NoWaitingInvitation, player.Next<DungeonMatchmakingAcceptResponse>(0).Result);
    }

    [Fact]
    public void Random_search_honours_the_selected_optimal_level_bands()
    {
        static bool Matches(int optimal, params Slice[] choices) => MatchmakingHandler.MatchesRandomTier(
            new DungeonManager.Dungeon { MinLevel = 1, OptimalLevel = optimal }, choices);
        Slice[] low = [Slice.Slice1, Slice.Slice2, Slice.Slice3];
        Assert.False(Matches(0, Slice.Unknown0));
        Assert.True(Matches(1, low));
        Assert.True(Matches(20, low));
        Assert.True(Matches(40, low));
        Assert.True(Matches(60, low));
        Assert.False(Matches(61, low));
        Assert.False(Matches(200, low));
        Assert.False(Matches(200, Slice.Slice7));
#if !JONDO_PROTOCOL_DECEMBER
        Assert.True(Matches(200, Slice.Slice10));
#endif
    }

    [Fact]
    public async Task Party_search_starts_before_reply_and_only_the_caller_receives_a_stop_response()
    {
        using var leader = new MatchmakingClient(1);
        using var other = new MatchmakingClient(2);
        leader.PartyWith(other);
        leader.GiveKey();
        await other.Send(Classic(8));
        Assert.Equal(Refusal.NotLeader, Refused(other));
        await leader.Send(Classic(8, 8, -1), 0);
        Started(leader, 8);
        Started(other, 8);
        var accepted = Assert.IsType<DungeonMatchmakingSearchResponseCaseAccepted>(leader.Next<DungeonMatchmakingSearchResponse>(0).Result);
        Assert.Null(accepted.Value.EstimatedWaitSeconds);
        Assert.Equal(new[] { leader.Id, other.Id }, Matchmaking.SeekerOf(other.Id).Members);
        await other.Send(new DungeonMatchmakingStopSearchRequest(), int.MinValue);
        Assert.Equal(DungeonMatchmakingStopReason.Stopped, other.Next<DungeonMatchmakingStopSearchResponse>(int.MinValue).Reason);
        Failed(leader, false);
        other.Quiet();
        leader.Quiet();
        Assert.Null(Matchmaking.SeekerOf(leader.Id));
    }

    [Fact]
    public async Task Ready_check_is_personal_and_refusal_requeues_only_the_other_search()
    {
        using var a = new MatchmakingClient(1);
        using var b = new MatchmakingClient(2);
        a.GiveKey();
        var now = DateTime.UtcNow;
        var first = Seeker(now, [8, 141], a.Id);
        Matchmaking.Join(first);
        Matchmaking.Join(Seeker(now, [8], b.Id));
        var offer = Matchmaking.TryMatch(2, now);
        await MatchmakingHandler.TellReadyCheckAsync(offer, now.AddSeconds(1));
        foreach (var viewer in new[] { a, b })
        {
            var ready = viewer.Next<DungeonMatchmakingReadyCheckEvent>();
            Assert.False(ready.Accepted);
            Assert.Equal(59, ready.SecondsRemaining);
            Assert.Equal(8, ready.DungeonId);
            Assert.Equal(new DungeonMatchmakingParticipant(DungeonMatchmakingParticipantStatus.Waiting, Gender.Female, 2), ready.Participants[0]);
            Assert.Equal(new DungeonMatchmakingParticipant(DungeonMatchmakingParticipantStatus.Waiting, Gender.Male, 3), ready.Participants[1]);
        }
        await a.Send(new DungeonMatchmakingAcceptRequest(), -23);
        var updated = a.Next<DungeonMatchmakingReadyCheckEvent>();
        Assert.True(updated.Accepted);
        Assert.Equal(DungeonMatchmakingParticipantStatus.Accepted, updated.Participants[0].Status);
        Assert.False(b.Next<DungeonMatchmakingReadyCheckEvent>().Accepted);
        Assert.Equal(DungeonMatchmakingAcceptResult.Success, a.Next<DungeonMatchmakingAcceptResponse>(-23).Result);
        await b.Send(new DungeonMatchmakingRefuseRequest());
        Failed(b, false);
        Failed(a, true);
        Started(a, 8, 141);
        Assert.Same(first, Matchmaking.SeekerOf(a.Id));
        Assert.Null(Matchmaking.SeekerOf(b.Id));
        b.Quiet();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Expiration_and_disconnect_end_the_offer_and_restore_the_accepted_search(bool disconnected)
    {
        using var a = new MatchmakingClient(1);
        using var b = new MatchmakingClient(2);
        var now = DateTime.UtcNow;
        Matchmaking.Join(Seeker(now, [8], a.Id));
        Matchmaking.Join(Seeker(now, [8], b.Id));
        var offer = Matchmaking.TryMatch(2, now);
        Assert.False(Matchmaking.Accept(a.Id).AllAccepted);
        Assert.False(Matchmaking.Join(Seeker(now, [9], a.Id)));
        await MatchmakingHandler.ExpireAsync(offer.Deadline.AddSeconds(-1));
        a.Quiet();
        if (disconnected) await PartyHandler.DisconnectedAsync(b.Id);
        else await MatchmakingHandler.ExpireAsync(offer.Deadline);
        Failed(a, true);
        Started(a, 8);
        if (!disconnected) Failed(b, false);
        b.Quiet();
        Assert.Null(Matchmaking.MatchOf(a.Id));
        Assert.NotNull(Matchmaking.SeekerOf(a.Id));
        Assert.Null(Matchmaking.SeekerOf(b.Id));
    }

    [Fact]
    public async Task Busy_newcomer_cancels_formation_before_anyone_joins_and_releases_other_turns()
    {
        using var a = new MatchmakingClient(1);
        using var b = new MatchmakingClient(2);
        a.GiveKey();
        b.GiveKey();
        var now = DateTime.UtcNow;
        Matchmaking.Join(Seeker(now, [8], a.Id));
        Matchmaking.Join(Seeker(now, [8], b.Id));
        var offer = Matchmaking.TryMatch(2, now);
        Matchmaking.Accept(a.Id);
        Assert.True(Matchmaking.Accept(b.Id).AllAccepted);

        using var busy = await b.Session.EnterTurnAsync();
        await MatchmakingHandler.FormAsync(offer, TimeSpan.Zero).WaitAsync(TimeSpan.FromSeconds(5));
        foreach (var client in new[] { a, b })
        {
            Failed(client, false);
            client.Quiet();
            client.AssertKeyKept();
            Assert.Null(Parties.Of(client.Id));
            Assert.Null(Matchmaking.SeekerOf(client.Id));
        }
        using var released = await a.Session.TryEnterTurnAsync(TimeSpan.Zero);
        Assert.NotNull(released);
        Assert.Null(await b.Session.TryEnterTurnAsync(TimeSpan.Zero));
    }

    [Fact]
    public async Task Formation_waits_for_the_last_packet_then_preserves_queue_order_and_releases_turns()
    {
        long room = DungeonManager.Get(8)!.FirstRoom;
        if (MapManager.GetMapInfo(room) == null) MapManager.Initialize();
        using var leader = new MatchmakingClient(2);
        using var other = new MatchmakingClient(1);
        leader.GiveKey();
        other.GiveKey();
        var now = DateTime.UtcNow;
        Matchmaking.Join(Seeker(now, [8], leader.Id));
        Matchmaking.Join(Seeker(now.AddSeconds(1), [8], other.Id));
        var offer = Matchmaking.TryMatch(2, now);
        Matchmaking.Accept(other.Id);
        Assert.True(Matchmaking.Accept(leader.Id).AllAccepted);

        Task formation;
        using (await leader.Session.EnterTurnAsync())
        {
            formation = MatchmakingHandler.FormAsync(offer, TimeSpan.FromSeconds(5));
            Assert.False(formation.IsCompleted);
            Assert.Null(Parties.Of(other.Id));
            leader.Session.State.CellId = 217;
        }
        await formation.WaitAsync(TimeSpan.FromSeconds(5));
        var party = Assert.IsType<Parties.Party>(Parties.Of(leader.Id));
        Assert.Equal(leader.Id, party.LeaderId);
        Assert.Equal(217, Matchmaking.GroupOf(party.Id)!.CameFrom[leader.Id].CellId);
        foreach (var client in new[] { leader, other })
        {
            var roster = client.Next<PartyJoinEvent>();
            Assert.Equal(leader.Id, roster.LeaderId);
            Assert.Equal(new[] { leader.Id, other.Id }, roster.Members.Select(m => m.Id));
            Assert.True(client.Next<PartyFollowLeaderEnabledEvent>().Enabled);
            var result = client.Next<DungeonMatchmakingResultEvent>().Result;
            Assert.Equal(8, Assert.IsType<DungeonMatchmakingResultEventCaseSuccess>(result).Value.DungeonId);
            using var turn = await client.Session.TryEnterTurnAsync(TimeSpan.Zero);
            Assert.NotNull(turn);
            client.AssertAdmitted(room);
        }
    }

    [Fact]
    public async Task Completing_an_existing_group_only_asks_and_moves_the_newcomer()
    {
        using var leader = new MatchmakingClient(1);
        using var member = new MatchmakingClient(2);
        using var newcomer = new MatchmakingClient(3);
        long room = DungeonManager.Get(8)!.Rooms[1];
        if (MapManager.GetMapInfo(room) == null) MapManager.Initialize();
        leader.Session.State.MapId = room;
        member.Session.State.MapId = room;
        leader.GiveKey();
        member.GiveKey();
        newcomer.GiveKey();
        var party = leader.PartyWith(member);
        Matchmaking.Made(party.Id, 8, new Dictionary<long, (long, int)> { [leader.Id] = (1, 1), [member.Id] = (1, 2), [99] = (1, 3) });
        await leader.Send(new DungeonMatchmakingSearchRequest(new DungeonMatchmakingSearchRequestCasePartyCompletion(new())));
        Started(leader, 8);
        Started(member, 8);
        Assert.IsType<DungeonMatchmakingSearchResponseCaseAccepted>(leader.Next<DungeonMatchmakingSearchResponse>(-9).Result);
        Matchmaking.Join(Seeker(DateTime.UtcNow, [8], newcomer.Id));
        var offer = Matchmaking.TryMatch(3, DateTime.UtcNow);
        await MatchmakingHandler.TellReadyCheckAsync(offer, DateTime.UtcNow);
        var ready = newcomer.Next<DungeonMatchmakingReadyCheckEvent>();
        Assert.Equal(2, ready.Participants.Count(p => p.Status == DungeonMatchmakingParticipantStatus.Accepted));
        await newcomer.Send(new DungeonMatchmakingAcceptRequest());
        Assert.True(newcomer.Next<DungeonMatchmakingReadyCheckEvent>().Accepted);
        Assert.Equal(DungeonMatchmakingAcceptResult.Success, newcomer.Next<DungeonMatchmakingAcceptResponse>(-9).Result);
        foreach (var client in new[] { newcomer, leader, member })
        {
            var roster = await client.WaitFor<PartyJoinEvent>();
            Assert.Equal(party.Id, roster.PartyId);
            Assert.Equal(new[] { leader.Id, member.Id, newcomer.Id }, roster.Members.Select(m => m.Id));
            if (client == newcomer) Assert.True((await client.WaitFor<PartyFollowLeaderEnabledEvent>()).Enabled);
        }
        var success = Assert.IsType<DungeonMatchmakingResultEventCaseSuccess>((await newcomer.WaitFor<DungeonMatchmakingResultEvent>()).Result);
        Assert.Equal(8, success.Value.DungeonId);
        // The worker announces success before admission, and releases this turn after the checkpoint.
        using var turn = await newcomer.Session.TryEnterTurnAsync(TimeSpan.FromSeconds(5));
        Assert.NotNull(turn);
        newcomer.AssertAdmitted(room);
        leader.AssertKeyKept();
        member.AssertKeyKept();
        Assert.Equal(room, leader.Session.MapId);
        Assert.Equal(room, member.Session.MapId);
        Assert.Same(party, Parties.Of(newcomer.Id));
        Assert.Contains(newcomer.Id, Matchmaking.GroupOf(party.Id)!.CameFrom.Keys);
        leader.Quiet();
        member.Quiet();
    }

    [Fact]
    public void A_group_is_made_of_the_longest_waiting()
    {
        var t = DateTime.UtcNow;
        Matchmaking.Join(Seeker(t, [1, 2], 1));
        Matchmaking.Join(Seeker(t.AddSeconds(1), [2], 2, 3));
        Matchmaking.Join(Seeker(t.AddSeconds(2), [3], 5));
        Assert.Null(Matchmaking.TryMatch(4, t));
        Assert.Equal(3, Matchmaking.Waiting()[2]);
        Matchmaking.Join(Seeker(t.AddSeconds(3), [2], 8, 9, 10));
        Assert.Null(Matchmaking.TryMatch(4, t));
        Matchmaking.Join(Seeker(t.AddSeconds(4), [2, 3], 6));
        var match = Matchmaking.TryMatch(4, t);
        Assert.Equal(2, match.DungeonId);
        Assert.Equal(new long[] { 1, 2, 3, 6 }, match.Members);
        Assert.Equal(t.AddSeconds(Matchmaking.ConfirmSeconds), match.Deadline);
        Assert.Same(match, Matchmaking.MatchOf(3));
        Assert.Null(Matchmaking.SeekerOf(1));
        Assert.NotNull(Matchmaking.SeekerOf(8));
        Matchmaking.Join(Seeker(t.AddSeconds(5), [3], 7));
        Assert.Null(Matchmaking.TryMatch(2, t, id => id != 5));
        Assert.Null(Matchmaking.SeekerOf(5));
    }

    [Fact]
    public void Two_existing_groups_are_not_combined_and_only_newcomers_need_to_accept()
    {
        var t = DateTime.UtcNow;
        Matchmaking.Join(new Matchmaking.Seeker { LeaderId = 1, Members = [1, 2], Dungeons = [9], Since = t, CompletingParty = 70 });
        Matchmaking.Join(new Matchmaking.Seeker { LeaderId = 3, Members = [3], Dungeons = [9], Since = t.AddSeconds(1), CompletingParty = 71 });
        Matchmaking.Join(Seeker(t.AddSeconds(2), [9], 4));
        Assert.Null(Matchmaking.TryMatch(4, t));
        Matchmaking.Join(Seeker(t.AddSeconds(3), [9, 5], 5));
        var match = Matchmaking.TryMatch(4, t);
        Assert.Equal(new long[] { 1, 2, 4, 5 }, match.Members);
        Assert.Equal(70, match.Completing!.CompletingParty);
        Assert.True(match.AlreadyIn(2));
        Assert.False(match.AlreadyIn(4));
        Assert.False(Matchmaking.Accept(4).AllAccepted);
        Assert.True(Matchmaking.Accept(5).AllAccepted);
        Assert.NotNull(Matchmaking.SeekerOf(3));
    }

    [Theory]
    [InlineData(30, 50, true)]
    [InlineData(30, 51, false)]
    public void Random_search_keeps_the_twenty_level_band(int level, int optimal, bool eligible)
    {
        var dungeon = new DungeonManager.Dungeon { MinLevel = 10, OptimalLevel = optimal };
        Assert.Equal(eligible, MatchmakingHandler.FitsGroupLevel(dungeon, level, randomSearch: true));
    }

    [Theory]
    [InlineData(10, 10, 20, true)]
    [InlineData(20, 10, 30, true)]
#if JONDO_MODERN_PROTOCOL
    [InlineData(30, 10, 50, true)]
#else
    [InlineData(30, 10, 40, true)]
    [InlineData(30, 10, 41, false)]
    [InlineData(30, 10, 50, false)]
#endif
    [InlineData(20, 10, 200, false)]
    [InlineData(30, 10, 200, false)]
    [InlineData(100, 10, 200, false)]
    [InlineData(200, 10, 200, true)]
    [InlineData(20, 30, 30, false)]
    public void Group_search_rejects_dungeons_far_above_the_players_selected_level_range(
        int playerLevel, int minimum, int optimal, bool eligible)
    {
        var dungeon = new DungeonManager.Dungeon { MinLevel = minimum, OptimalLevel = optimal };
        Assert.Equal(eligible, MatchmakingHandler.FitsGroupLevel(dungeon, playerLevel));
    }

    [Fact]
    public void The_group_size_follows_the_settings()
    {
        var previous = ServerSettings.Current;
        try
        {
            ServerSettings.UseForTests(new ServerSettings());
            Assert.Equal(4, Matchmaking.GroupSize);
            ServerSettings.UseForTests(new ServerSettings { MatchmakingGroupSize = 2 });
            Assert.Equal(2, Matchmaking.GroupSize);
            ServerSettings.UseForTests(new ServerSettings { MatchmakingGroupSize = 9 });
            Assert.Equal(4, Matchmaking.GroupSize);
        }
        finally { ServerSettings.UseForTests(previous); }
    }
}
