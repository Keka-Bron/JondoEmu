using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.Tests.Economy;
using Xunit;

namespace Jondo.Unity.Tests.Network;

public sealed class PartyDetailsTests
{
    [Fact]
    public async Task Before_entering_the_world_party_requests_are_consumed_without_side_effects()
    {
        const long id = 9_300_000_004;
        await using var waiting = await ClientPipe.OpenAsync(id, id, 42, "Party-Waiting", enterWorld: false);
        await using var guest = await ClientPipe.OpenAsync(id + 1, id + 1, 42, "Party-Ready");
        var entry = new GameEntryService(waiting.Session, new GameEntryBackend());
        await waiting.DispatchAsync(new PartyInvitationRequest(new(new PlayerSearchCaseSearchByCharacterName(new("Party-Ready"))), PartyType.Classical), entry);
        await waiting.DispatchAsync(new PartyFollowLeaderRequest(), entry);
        Assert.Null(Parties.Of(id));
        Assert.Null(Parties.Of(id + 1));
        await waiting.Quiet();
    }

    [Fact]
    public async Task Invite_details_join_promotion_and_leave_use_the_owning_sessions()
    {
        const long leader = 9_300_000_001, guest = leader + 1, stranger = leader + 2;
        await using var host = await ClientPipe.OpenAsync(leader, leader, 42, "Party-Host");
        await using var invited = await ClientPipe.OpenAsync(guest, guest, 42, "Party-Guest");
        await using var other = await ClientPipe.OpenAsync(stranger, stranger, 42, "Party-Other");
        var hostEntry = new GameEntryService(host.Session, new GameEntryBackend());
        var guestEntry = new GameEntryService(invited.Session, new GameEntryBackend());
        var otherEntry = new GameEntryService(other.Session, new GameEntryBackend());
        using var unrelated = SessionContext.Push(other.Session);
        try
        {
            await host.DispatchAsync(new PartyInvitationRequest(new(new PlayerSearchCaseSearchByAccount(new("Party-Guest", "0042"))), PartyType.Classical), hostEntry);
            Assert.Null(Parties.Of(leader));
            await host.DispatchAsync(new PartyInvitationRequest(new(new PlayerSearchCaseSearchByCharacterName(new("Party-Guest"))), PartyType.Classical), hostEntry);
            var roster = await host.NextEvent<PartyJoinEvent>();
            Assert.Equal(leader, Assert.Single(roster.Members).Id);
            Assert.True(roster.Restricted);
            Assert.Equal(Parties.MaxMembers, roster.MaxParticipants);
            int id = roster.PartyId;
            Assert.True((await host.NextEvent<PartyFollowLeaderEnabledEvent>()).Enabled);
            Assert.Equal(id, (await host.NextEvent<PartyNewGuestEvent>()).PartyId);
            Assert.Equal(new PartyInvitationEvent(leader, id, PartyType.Classical, "Party-Host"), await invited.NextEvent<PartyInvitationEvent>());

            var ask = new PartyInvitationDetailsRequest(id);
            await other.DispatchAsync(ask, otherEntry);
            await other.DispatchAsync(new PartyLeaveRequest(id), otherEntry);
            await invited.DispatchAsync(ask, guestEntry, -5);
            var details = await invited.NextEvent<PartyInvitationDetailsEvent>();
            Assert.Equal((id, PartyType.Classical, leader, "Party-Host"), (details.PartyId, details.PartyType, details.LeaderId, details.FromPlayerName));
            Assert.Equal(leader, Assert.Single(details.Members).Id);
            await invited.DispatchAsync(new PartyInvitationAcceptRequest(id), guestEntry);
            Assert.Equal(new[] { leader, guest }, (await invited.NextEvent<PartyJoinEvent>()).Members.Select(m => m.Id));
            Assert.True((await invited.NextEvent<PartyFollowLeaderEnabledEvent>()).Enabled);
            Assert.Equal(guest, (await host.NextEvent<PartyNewMemberEvent>()).Member!.Id);

            await invited.DispatchAsync(new PartyAbdicateThroneRequest(leader, id), guestEntry);
            await host.DispatchAsync(new PartyFollowLeaderEnableRequest(true), hostEntry);
            Assert.True((await host.NextEvent<PartyFollowLeaderEnabledEvent>()).Enabled);
            Assert.True((await invited.NextEvent<PartyFollowLeaderEnabledEvent>()).Enabled);
            await host.DispatchAsync(new PartyAbdicateThroneRequest(guest, id), hostEntry);
            Assert.False((await host.NextEvent<PartyFollowLeaderEnabledEvent>()).Enabled);
            foreach (var client in new[] { host, invited })
                Assert.Equal(new PartyLeaderUpdateEvent(guest, id), await client.NextEvent<PartyLeaderUpdateEvent>());
            Assert.True((await host.NextEvent<PartyFollowLeaderEnabledEvent>()).Enabled);
            Assert.True((await invited.NextEvent<PartyFollowLeaderEnabledEvent>()).Enabled);
            await invited.DispatchAsync(new PartyLeaveRequest(id), guestEntry);
            Assert.Equal(id, (await invited.NextEvent<PartyLeaveEvent>()).PartyId);
            Assert.Equal(id, (await host.NextEvent<PartyDeletedEvent>()).PartyId);
            Assert.Null(Parties.Of(leader));
            await other.Quiet();
        }
        finally { if (Parties.Of(leader) is { } party) Parties.Dissolve(party); }
    }

    [Fact]
    public async Task Portrait_refresh_uses_the_members_own_stats_and_disconnect_promotes_in_join_order()
    {
        const long account = 9_300_000_031, leader = account + 1, next = account + 2;
        long id = DatabaseManager.CreateCharacter(account, 1, "Party-Portrait", 11, 0, 1,
            [-1, -1, -1, -1, -1], 191105026, 120, 0, 0, []);
        Assert.True(id > 0);
        var party = Parties.Create(leader);
        try
        {
            await using var viewer = await ClientPipe.OpenAsync(next, next, 42, "Party-Viewer");
            await using var member = await ClientPipe.OpenAsync(account, id, 42, "Party-Portrait");
            Assert.True(Parties.Invite(party, next, leader));
            Assert.True(Parties.Accept(party, next));
            Assert.True(Parties.Invite(party, id, next));
            await member.DispatchAsync(new PartyInvitationDetailsRequest(party.Id), new(member.Session, new GameEntryBackend()));
            var details = await member.NextEvent<PartyInvitationDetailsEvent>();
            Assert.Equal("Party-Viewer", details.FromPlayerName);
            var guest = Assert.Single(details.Guests);
            Assert.Equal((id, next, 11), (guest.PlayerId, guest.HostId, guest.Breed));
            Assert.NotNull(guest.Look);
            Assert.True(Parties.Accept(party, id));
            member.Session.State.CharacterLevel = 77;
            member.Session.State.StatChance = 90;
            using var observer = SessionContext.Push(viewer.Session);
            await PartyHandler.RefreshMemberLifeAsync(id);
            var roster = await viewer.NextEvent<PartyJoinEvent>();
            var basic = Assert.IsType<CharacterComplementCaseCharacterBasicInformation>(roster.Members.Single(m => m.Id == id).ComplementCase).Value;
            Assert.Equal(77, basic.Level);
            var look = Assert.IsType<CharacterBasicInformationComplementCaseCharacterLook>(basic.ComplementCase).Value;
            Assert.Equal(11, look.BreedId);
            var traits = Assert.IsType<CharacterLookComplementCaseBaseInformation>(look.ComplementCase).Value;
            var info = Assert.IsType<CharacterBaseInformationComplementCasePartyMemberInformation>(traits.ComplementCase).Value;
            Assert.Equal(5, info.CommonsInformation!.RegenRate);
            Assert.Equal(109, info.CommonsInformation.Prospecting);
            Assert.Equal(90, info.Initiative);
            Assert.Equal(Math.Max(1, member.Session.Combat.GetPlayerMaxHp()), info.CommonsInformation.MaxLifePoints);
            Assert.Same(viewer.Session, SessionContext.Current);
            await PartyHandler.DisconnectedAsync(leader);
            Assert.Equal(next, (await viewer.NextEvent<PartyLeaderUpdateEvent>()).PartyLeaderId);
            Assert.Equal(new[] { next, id }, (await viewer.NextEvent<PartyJoinEvent>()).Members.Select(m => m.Id));
        }
        finally
        {
            Parties.Dissolve(party);
            DatabaseManager.DeleteCharacter(id, account);
        }
    }
}
