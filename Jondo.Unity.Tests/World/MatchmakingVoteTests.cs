using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Xunit;

namespace Jondo.Unity.Tests.World;

[Collection("lobbies")]
public sealed class MatchmakingVoteTests : IDisposable
{
    public MatchmakingVoteTests() => Matchmaking.Clear();
    public void Dispose() => Matchmaking.Clear();

    private static Matchmaking.Group Group(int partyId, params long[] members)
        => Matchmaking.Made(partyId, 141, members.ToDictionary(m => m, m => (100L + m, 300)));

    [Fact]
    public void Giving_up_needs_everybody_and_a_no_waits_its_cooldown()
    {
        Group(7, 1, 2, 3);
        var members = new long[] { 1, 2, 3 };
        var now = DateTime.UtcNow;
        Assert.Equal(Matchmaking.Ballot.Refused, Matchmaking.VoteSurrender(7, 1, false, members, now).What);
        var started = Matchmaking.VoteSurrender(7, 1, true, members, now);
        Assert.Equal(Matchmaking.Ballot.Started, started.What);
        Assert.Null(started.Result);
        Assert.Equal(Matchmaking.Ballot.Refused, Matchmaking.VoteSurrender(7, 1, true, members, now).What);
        Assert.Null(Matchmaking.VoteSurrender(7, 2, true, members, now).Result);
        Assert.Equal(Matchmaking.Outcome.Favorable, Matchmaking.VoteSurrender(7, 3, true, members, now).Result);
        Matchmaking.VoteSurrender(7, 1, true, members, now);
        Assert.Equal(Matchmaking.Outcome.NotFavorable, Matchmaking.VoteSurrender(7, 2, false, members, now).Result);
        var later = Matchmaking.VoteSurrender(7, 3, true, members, now.AddSeconds(10));
        Assert.Equal(Matchmaking.Ballot.Cooldown, later.What);
        Assert.Equal(TimeSpan.FromSeconds(Matchmaking.VoteCooldownSeconds - 10), later.Wait);
        Assert.Equal(Matchmaking.Ballot.Started,
            Matchmaking.VoteSurrender(7, 3, true, members, now.AddSeconds(Matchmaking.VoteCooldownSeconds)).What);
        Assert.Equal(Matchmaking.Ballot.Refused, Matchmaking.VoteSurrender(8, 1, true, members, now).What);
    }

    [Fact]
    public void Putting_out_is_everybody_else_s_yes()
    {
        Group(9, 1, 2, 3, 4);
        var members = new long[] { 1, 2, 3, 4 };
        var now = DateTime.UtcNow;
        Assert.Equal(Matchmaking.Ballot.Refused, Matchmaking.VoteKick(9, 1, 1, true, members, now).What);
        Assert.Equal(Matchmaking.Ballot.Refused, Matchmaking.VoteKick(9, 1, 5, true, members, now).What);
        var started = Matchmaking.VoteKick(9, 1, 4, true, members, now);
        Assert.Equal(Matchmaking.Ballot.Started, started.What);
        Assert.Equal(new long[] { 1, 2, 3 }, started.Vote!.Voters);
        Assert.Equal(Matchmaking.Ballot.Refused, Matchmaking.VoteKick(9, 4, 4, true, members, now).What);
        Assert.Equal(Matchmaking.Ballot.Refused, Matchmaking.VoteKick(9, 2, 3, true, members, now).What);
        Assert.Null(Matchmaking.VoteKick(9, 2, 4, true, members, now).Result);
        Assert.Equal(Matchmaking.Outcome.Favorable, Matchmaking.VoteKick(9, 3, 0, true, members, now).Result);
        Matchmaking.VoteKick(9, 1, 4, true, members, now);
        Assert.Equal(Matchmaking.Outcome.NotFavorable, Matchmaking.VoteKick(9, 2, 0, false, members, now).Result);
        Assert.Equal(TimeSpan.FromSeconds(Matchmaking.VoteCooldownSeconds), Matchmaking.KickCooldown(9, now));
        Assert.Equal(Matchmaking.Ballot.Cooldown, Matchmaking.VoteKick(9, 3, 4, true, members, now).What);
    }

    [Fact]
    public async Task Votes_expire_and_a_departure_can_settle_them()
    {
        using var a = new MatchmakingClient(1);
        using var b = new MatchmakingClient(2);
        using var c = new MatchmakingClient(3);
        var party = a.PartyWith(b, c);
        var group = Group(party.Id, a.Id, b.Id, c.Id);
        var members = Parties.MembersOf(party);
        var now = DateTime.UtcNow;
        Matchmaking.VoteSurrender(party.Id, a.Id, true, members, now);
        Matchmaking.VoteKick(party.Id, b.Id, c.Id, true, members, now);
        Assert.Empty(Matchmaking.ExpireVotes(now.AddSeconds(Matchmaking.VoteSeconds - 1)));
        await MatchmakingHandler.ExpireVotesAsync(now.AddSeconds(Matchmaking.VoteSeconds));
        foreach (var client in new[] { a, b, c })
        {
            Assert.Equal(DungeonMatchmakingSurrenderResult.Expired, client.Next<DungeonMatchmakingSurrenderResultEvent>().Result);
            Assert.Equal(new DungeonMatchmakingKickResultEvent(c.Id, DungeonMatchmakingKickResult.Expired), client.Next<DungeonMatchmakingKickResultEvent>());
        }
        now = now.AddHours(1);
        Matchmaking.VoteSurrender(party.Id, a.Id, true, members, now);
        Matchmaking.VoteSurrender(party.Id, b.Id, true, members, now);
        Assert.Null(Matchmaking.VoteKick(party.Id, a.Id, c.Id, true, members, now).Result);
        Parties.Leave(party, c.Id);
        await MatchmakingHandler.LeftAsync(party, c.Id, dissolved: false, penalised: false);
        Assert.Equal(DungeonMatchmakingKickResult.Expired, a.Next<DungeonMatchmakingKickResultEvent>().Result);
        Assert.Equal(DungeonMatchmakingSurrenderResult.Favorable, a.Next<DungeonMatchmakingSurrenderResultEvent>().Result);
        Assert.Null(group.Kick);
        Assert.Equal(TimeSpan.Zero, Matchmaking.BanLeft(c.Id, now));
        Assert.Null(Matchmaking.GroupOf(party.Id));
    }

    [Fact]
    public async Task Surrender_is_private_during_combat_and_a_negative_ballot_starts_the_cooldown()
    {
        using var a = new MatchmakingClient(1);
        using var b = new MatchmakingClient(2);
        var party = a.PartyWith(b);
        var group = Group(party.Id, a.Id, b.Id);
        b.Session.State.IsInFight = true;
        await a.Send(new DungeonMatchmakingSurrenderRequest(true));
        Assert.Equal(DungeonMatchmakingSurrenderResult.NotFavorable, a.Next<DungeonMatchmakingSurrenderResultEvent>().Result);
        b.Quiet();
        Assert.Null(group.Surrender);
        b.Session.State.IsInFight = false;
        await a.Send(new DungeonMatchmakingSurrenderRequest(true));
        await b.Send(new DungeonMatchmakingSurrenderRequest(false));
        foreach (var client in new[] { a, b })
        {
            var first = client.Next<DungeonMatchmakingSurrenderVoteEvent>();
            Assert.Equal(new[] { true }, first.Votes);
            Assert.Equal(60, first.SecondsRemaining);
            Assert.Equal(new[] { true, false }, client.Next<DungeonMatchmakingSurrenderVoteEvent>().Votes);
            Assert.Equal(DungeonMatchmakingSurrenderResult.NotFavorable, client.Next<DungeonMatchmakingSurrenderResultEvent>().Result);
        }
        await a.Send(new DungeonMatchmakingSurrenderRequest(true));
        Assert.InRange(a.Next<DungeonMatchmakingSurrenderCooldownEvent>().SecondsRemaining, 1, 120);
        b.Quiet();
    }

    [Fact]
    public async Task Kick_refusal_reports_the_target_and_only_the_caller_gets_the_cooldown()
    {
        using var a = new MatchmakingClient(1);
        using var b = new MatchmakingClient(2);
        using var c = new MatchmakingClient(3);
        var party = a.PartyWith(b, c);
        Group(party.Id, a.Id, b.Id, c.Id);
        await a.Send(new PartyKickRequest(party.Id, c.Id));
        await b.Send(new DungeonMatchmakingKickRefuseRequest());
        foreach (var client in new[] { a, b, c })
        {
            var vote = client.Next<DungeonMatchmakingKickVoteEvent>();
            Assert.Equal(60_000, vote.MillisecondsRemaining);
            Assert.Equal(c.Id, vote.PlayerId);
            Assert.Equal(new[] { true, false }, client.Next<DungeonMatchmakingKickVoteEvent>().Votes);
            Assert.Equal(new DungeonMatchmakingKickResultEvent(c.Id, DungeonMatchmakingKickResult.NotFavorable),
                client.Next<DungeonMatchmakingKickResultEvent>());
        }
        await a.Send(new PartyKickRequest(party.Id, c.Id));
        Assert.InRange(a.Next<DungeonMatchmakingKickCooldownEvent>().SecondsRemaining, 1, 120);
        b.Quiet();
        c.Quiet();
        Assert.Same(party, Parties.Of(c.Id));
    }

    [Fact]
    public async Task A_unanimous_kick_includes_the_target_in_the_result_and_bars_their_next_search()
    {
        using var a = new MatchmakingClient(1);
        using var b = new MatchmakingClient(2);
        using var c = new MatchmakingClient(3);
        var party = a.PartyWith(b, c);
        Group(party.Id, a.Id, b.Id, c.Id);
        await a.Send(new PartyKickRequest(party.Id, c.Id));
        await b.Send(new PartyKickRequest(party.Id, c.Id));
        foreach (var client in new[] { a, b, c })
        {
            Assert.Equal(new[] { true }, client.Next<DungeonMatchmakingKickVoteEvent>().Votes);
            Assert.Equal(new[] { true, true }, client.Next<DungeonMatchmakingKickVoteEvent>().Votes);
            Assert.Equal(new DungeonMatchmakingKickResultEvent(c.Id, DungeonMatchmakingKickResult.Favorable),
                client.Next<DungeonMatchmakingKickResultEvent>());
        }
        Assert.DoesNotContain(c.Id, Parties.MembersOf(party));
        Assert.Equal(party.Id, c.Next<PartyLeaveEvent>().PartyId);
        foreach (var client in new[] { a, b })
            Assert.Equal(new[] { a.Id, b.Id }, client.Next<PartyJoinEvent>().Members.Select(m => m.Id));
        await c.Send(new DungeonMatchmakingSearchRequest(new DungeonMatchmakingSearchRequestCaseRandom(new([]))), 0);
        var ban = Assert.IsType<DungeonMatchmakingSearchResponseCaseBanned>(c.Next<DungeonMatchmakingSearchResponse>(0).Result);
        Assert.InRange(ban.Value.SecondsRemaining, 3540, 3600);
        Assert.False(MatchmakingHandler.IsFull(party));
        var left = Parties.Leave(party, b.Id);
        await MatchmakingHandler.LeftAsync(party, b.Id, left.Dissolved, penalised: false);
        b.Quiet();
        Assert.Equal(TimeSpan.Zero, Matchmaking.BanLeft(b.Id, DateTime.UtcNow));
        Assert.Null(Matchmaking.GroupOf(party.Id));
    }

    [Fact]
    public async Task Ordinary_party_kicks_require_the_leader_and_do_not_start_a_vote()
    {
        using var a = new MatchmakingClient(1);
        using var b = new MatchmakingClient(2);
        using var c = new MatchmakingClient(3);
        var party = a.PartyWith(b);
        Assert.True(Parties.Invite(party, c.Id, a.Id));
        await b.Send(new PartyKickRequest(party.Id, a.Id));
        await c.Send(new PartyKickRequest(party.Id, b.Id));
        await a.Send(new PartyKickRequest(party.Id + 1, b.Id));
        Assert.Equal(new[] { a.Id, b.Id }, Parties.MembersOf(party));
        await a.Send(new PartyKickRequest(party.Id, c.Id));
        Assert.Null(Parties.Of(c.Id));
        Assert.Equal(party.Id, c.Next<PartyInvitationCancelledForGuestEvent>().PartyId);
        Assert.Equal(new PartyInvitationRefusedEvent(c.Id, party.Id), a.Next<PartyInvitationRefusedEvent>());
        await a.Send(new PartyKickRequest(party.Id, b.Id));
        Assert.Equal(party.Id, b.Next<PartyLeaveEvent>().PartyId);
        Assert.Equal(party.Id, a.Next<PartyDeletedEvent>().PartyId);
        Assert.Null(Parties.Of(b.Id));
        Assert.Equal(TimeSpan.Zero, Matchmaking.BanLeft(b.Id, DateTime.UtcNow));
        a.Quiet();
        b.Quiet();
    }

    [Fact]
    public async Task Giving_up_together_breaks_the_group_up_for_free()
    {
        using var a = new MatchmakingClient(1);
        using var b = new MatchmakingClient(2);
        var party = a.PartyWith(b);
        Group(party.Id, a.Id, b.Id);
        await a.Send(new DungeonMatchmakingSurrenderRequest(true));
        await b.Send(new DungeonMatchmakingSurrenderRequest(true));
        foreach (var client in new[] { a, b })
        {
            client.Next<DungeonMatchmakingSurrenderVoteEvent>();
            Assert.Equal(new[] { true, true }, client.Next<DungeonMatchmakingSurrenderVoteEvent>().Votes);
            Assert.Equal(DungeonMatchmakingSurrenderResult.Favorable, client.Next<DungeonMatchmakingSurrenderResultEvent>().Result);
            Assert.Equal(party.Id, client.Next<PartyDeletedEvent>().PartyId);
            Assert.False(Parties.IsInParty(client.Id));
            Assert.Equal(TimeSpan.Zero, Matchmaking.BanLeft(client.Id, DateTime.UtcNow));
        }
        Assert.Null(Matchmaking.GroupOf(party.Id));
    }

    [Fact]
    public async Task Leaving_a_full_group_costs_the_search_an_hour()
    {
        using var a = new MatchmakingClient(1);
        using var b = new MatchmakingClient(2);
        using var c = new MatchmakingClient(3);
        var party = a.PartyWith(b, c);
        Group(party.Id, a.Id, b.Id, c.Id);
        await c.Send(new PartyLeaveRequest(party.Id));
        Assert.Equal(party.Id, c.Next<PartyLeaveEvent>().PartyId);
        foreach (var client in new[] { a, b })
            Assert.Equal(new[] { a.Id, b.Id }, client.Next<PartyJoinEvent>().Members.Select(m => m.Id));
        Assert.Equal(3600, c.Next<DungeonMatchmakingLeavePenaltyEvent>().SecondsRemaining);
        Assert.True(Matchmaking.BanLeft(c.Id, DateTime.UtcNow) > TimeSpan.FromMinutes(59));
        Assert.NotNull(Matchmaking.GroupOf(party.Id));
        a.Quiet();
        b.Quiet();
    }
}
