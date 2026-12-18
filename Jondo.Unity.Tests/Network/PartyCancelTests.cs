using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.Tests.Economy;
using Xunit;

namespace Jondo.Unity.Tests.Network;

public sealed class PartyCancelTests
{
    [Fact]
    public async Task Only_the_leader_or_inviter_can_withdraw_and_every_member_sees_the_correct_guest()
    {
        const long leader = 9_300_000_011, member = leader + 1, guest = leader + 2;
        await using var lead = await ClientPipe.OpenAsync(leader, leader, 42);
        await using var inside = await ClientPipe.OpenAsync(member, member, 42);
        await using var invited = await ClientPipe.OpenAsync(guest, guest, 42);
        var party = Parties.Create(leader);
        try
        {
            Assert.True(Parties.Invite(party, member, leader));
            Assert.True(Parties.Accept(party, member));
            Assert.True(Parties.Invite(party, guest, leader));
            var cancel = new PartyInvitationCancelRequest(party.Id, guest);
            await inside.DispatchAsync(cancel, new(inside.Session, new GameEntryBackend()));
            Assert.True(party.Pending.ContainsKey(guest));
            await lead.DispatchAsync(cancel, new(lead.Session, new GameEntryBackend()));
            Assert.Equal(party.Id, (await invited.NextEvent<PartyInvitationCancelledForGuestEvent>()).PartyId);
            var expected = new PartyInvitationCancelledEvent(party.Id, guest, leader);
            Assert.Equal(expected, await inside.NextEvent<PartyInvitationCancelledEvent>());
            Assert.Equal(expected, await lead.NextEvent<PartyInvitationCancelledEvent>());
            Assert.Null(Parties.Of(guest));
            await invited.Quiet();
        }
        finally { Parties.Dissolve(party); }
    }

    [Fact]
    public async Task Loyalty_is_private_and_refusal_only_dissolves_after_the_last_invitation()
    {
        const long leader = 9_300_000_021, first = leader + 1, second = leader + 2;
        await using var lead = await ClientPipe.OpenAsync(leader, leader, 42);
        await using var a = await ClientPipe.OpenAsync(first, first, 42);
        await using var b = await ClientPipe.OpenAsync(second, second, 42);
        var party = Parties.Create(leader);
        try
        {
            Assert.True(Parties.Invite(party, first, leader));
            Assert.True(Parties.Invite(party, second, leader));
            var entry = new GameEntryService(lead.Session, new GameEntryBackend());
            foreach (bool loyal in new[] { true, false })
            {
                await lead.DispatchAsync(new PartyPledgeLoyaltyRequest(party.Id, loyal), entry);
                Assert.Equal(new PartyLoyaltyStatusEvent(loyal, party.Id), await lead.NextEvent<PartyLoyaltyStatusEvent>());
                Assert.Equal(loyal, party.Loyal.Contains(leader));
            }
            foreach (var guest in new[] { a, b })
            {
                Assert.Same(party, Parties.Of(guest.Session.CharacterId));
                await guest.DispatchAsync(new PartyInvitationRefuseRequest(party.Id), new(guest.Session, new GameEntryBackend()));
                Assert.Equal(party.Id, (await guest.NextEvent<PartyInvitationCancelledForGuestEvent>()).PartyId);
                Assert.Equal(guest.Session.CharacterId, (await lead.NextEvent<PartyInvitationRefusedEvent>()).GuestId);
            }
            Assert.Equal(party.Id, (await lead.NextEvent<PartyDeletedEvent>()).PartyId);
            Assert.Null(Parties.Of(leader));
        }
        finally { Parties.Dissolve(party); }
    }
}
