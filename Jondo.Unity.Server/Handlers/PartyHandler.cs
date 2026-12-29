using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Mods;
using Jondo.Unity.Server.Network;
using Jondo.Unity.ServerMods;
using Party = Jondo.Unity.Server.Managers.Parties.Party;

namespace Jondo.Unity.Server.Handlers;

public static class PartyHandler
{
    internal static async Task<bool> TryHandleAsync(GameSession session, GameRequest request, int uid)
    {
        if (request is not (PartyInvitationRequest or PartyInvitationAcceptRequest or PartyInvitationRefuseRequest
            or PartyInvitationCancelRequest or PartyInvitationDetailsRequest or PartyLeaveRequest or PartyKickRequest
            or PartyAbdicateThroneRequest or PartyPledgeLoyaltyRequest or PartyFollowLeaderEnableRequest
            or PartyFollowLeaderRequest or PartyUnfollowLeaderRequest or PartyFollowMemberRequest
            or PartyStopFollowMemberRequest)) return false;
        if (!GameEntryDispatch.IsAllowed(session, request)) return true;

        switch (request)
        {
            case PartyInvitationRequest { Target.PlayerSearchCase: PlayerSearchCaseSearchByCharacterName name }:
                await InviteAsync(session, name.Value.Name);
                break;
            case PartyInvitationAcceptRequest accept: await AcceptAsync(session, accept.PartyId); break;
            case PartyInvitationRefuseRequest refuse: await RefuseAsync(session, refuse.PartyId); break;
            case PartyInvitationCancelRequest cancel: await CancelInvitationAsync(session, cancel.PartyId, cancel.GuestId); break;
            case PartyInvitationDetailsRequest details:
                if (Parties.Get(details.PartyId) is { } party && PartyMessages.Details(party, session.CharacterId) is { } info)
                    await session.SendAsync(info);
                break;
            case PartyLeaveRequest leave: await LeaveAsync(session, leave.PartyId); break;
            case PartyKickRequest kick: await KickAsync(session, kick); break;
            case PartyAbdicateThroneRequest promote: await PromoteAsync(session, promote.PartyId, promote.PlayerId); break;
            case PartyPledgeLoyaltyRequest pledge: await PledgeLoyaltyAsync(session, pledge.PartyId, pledge.Loyal); break;
            case PartyFollowLeaderEnableRequest enable: await PartyFollowHandler.LeaderSwitchAsync(session, enable.Enabled); break;
            case PartyFollowLeaderRequest: await PartyFollowHandler.FollowAsync(session, uid); break;
            case PartyUnfollowLeaderRequest: await PartyFollowHandler.UnfollowAsync(session, uid); break;
            case PartyFollowMemberRequest follow: await PartyFollowHandler.TrackAsync(session, follow.PartyId, follow.PlayerId, true); break;
            case PartyStopFollowMemberRequest stop: await PartyFollowHandler.TrackAsync(session, stop.PartyId, stop.PlayerId, false); break;
        }
        return true;
    }

    private static Task BroadcastAsync(IEnumerable<long> members, GameEvent message, long except = 0)
        => SessionRegistry.SendToAsync(members.Where(id => id != except).Select(SessionRegistry.FindByCharacter)
            .OfType<GameSession>().ToArray(), message);

    private static async Task InviteAsync(GameSession actor, string target)
    {
        long host = actor.CharacterId;
        if (string.IsNullOrWhiteSpace(target) || string.Equals(target, actor.State.CharacterName, StringComparison.OrdinalIgnoreCase)) return;
        var party = Parties.Of(host);
        if (party != null && !Parties.IsInParty(host)) return;

        // A companion has no socket: route to the player controlling it, except for one's own companion.
        var guest = SessionRegistry.FindByName(target);
        if (guest == null && ServerModHooks.Get<IPartyMembershipPolicy>()?.PartyInviteRecipient(target) is > 0 and var recipient)
            guest = SessionRegistry.FindByCharacter(recipient);
        if (guest == null || guest.CharacterId == host || !ChatStatusHandler.TakesInvitations(guest)) return;
        long id = guest.CharacterId;
        if (Parties.IsInParty(id) && !IsCompanionOnlyParty(id)) return;

        // The first invitation creates the party before the invitee answers.
        bool fresh = party == null;
        party ??= Parties.Create(host);
        if (Parties.IsInParty(id)) await DisbandCompanionPartyAsync(guest);
        if (!Parties.Invite(party, id, host))
        {
            if (fresh) Parties.Dissolve(party);
            await RejoinCompanionPartyAsync(guest);
            return;
        }

        if (fresh) await SendPartyAsync(actor, party.Id);
        await actor.SendAsync(new PartyNewGuestEvent(party.Id, PartyMessages.Guest(id, host)));
        await guest.SendAsync(new PartyInvitationEvent(host, party.Id, PartyType.Classical, actor.State.CharacterName));
    }

    private static async Task AcceptAsync(GameSession actor, int partyId)
    {
        var party = Parties.Of(actor.CharacterId);
        if (party == null || party.Id != partyId || !Parties.Accept(party, actor.CharacterId)) return;
        var roster = PartyMessages.Snapshot(party);
        await actor.SendAsync(roster);
        await PartyFollowHandler.SyncPermissionAsync(actor, party);
        var joined = roster.Members.FirstOrDefault(m => m.Id == actor.CharacterId);
        if (joined != null)
            await BroadcastAsync(roster.Members.Select(m => m.Id), new PartyNewMemberEvent(partyId, joined), joined.Id);
        await RejoinCompanionPartyAsync(actor);
    }

    private static async Task RefuseAsync(GameSession actor, int partyId)
    {
        var party = Parties.Of(actor.CharacterId);
        if (party == null || party.Id != partyId) return;
        long host = Parties.Refuse(party, actor.CharacterId);
        if (host == 0) return;
        await actor.SendAsync(new PartyInvitationCancelledForGuestEvent(partyId));
        if (SessionRegistry.FindByCharacter(host) is { } inviter)
            await inviter.SendAsync(new PartyInvitationRefusedEvent(actor.CharacterId, partyId));
        await DissolveIfAloneAsync(party);
        await RejoinCompanionPartyAsync(actor);
    }

    private static async Task CancelInvitationAsync(GameSession actor, int partyId, long guestId)
    {
        var party = Parties.Of(actor.CharacterId);
        if (party == null || party.Id != partyId) return;
        lock (party.Gate)
        {
            if (!party.Members.Contains(actor.CharacterId) || !party.Pending.TryGetValue(guestId, out long host)
                || (host != actor.CharacterId && party.LeaderId != actor.CharacterId)) return;
            Parties.Refuse(party, guestId);
        }
        await CloseInvitationAsync(partyId, guestId);
        await BroadcastAsync(Parties.MembersOf(party), new PartyInvitationCancelledEvent(partyId, guestId, actor.CharacterId));
        await DissolveIfAloneAsync(party);
    }

    private static async Task CloseInvitationAsync(int partyId, long guestId)
    {
        if (SessionRegistry.FindByCharacter(guestId) is not { } guest) return;
        await guest.SendAsync(new PartyInvitationCancelledForGuestEvent(partyId));
        await RejoinCompanionPartyAsync(guest);
    }

    private static Task DissolveIfAloneAsync(Party party)
    {
        long[] remaining;
        lock (party.Gate)
        {
            if (party.Members.Count > 1 || party.Pending.Count != 0) return Task.CompletedTask;
            remaining = party.Members.ToArray();
            Parties.Dissolve(party);
        }
        return BroadcastAsync(remaining, new PartyDeletedEvent(party.Id));
    }

    private static async Task PledgeLoyaltyAsync(GameSession actor, int partyId, bool loyal)
    {
        var party = Parties.Of(actor.CharacterId);
        if (party == null || party.Id != partyId) return;
        lock (party.Gate)
        {
            if (!party.Members.Contains(actor.CharacterId)) return;
            if (loyal) party.Loyal.Add(actor.CharacterId);
            else party.Loyal.Remove(actor.CharacterId);
        }
        await actor.SendAsync(new PartyLoyaltyStatusEvent(loyal, partyId));
    }

    private static async Task PromoteAsync(GameSession actor, int partyId, long next)
    {
        var party = Parties.Of(actor.CharacterId);
        if (party == null || party.Id != partyId || party.LeaderId != actor.CharacterId) return;
        if (ServerModHooks.Get<IPartyMembershipPolicy>()?.CanLeadParty(next) == false) return;
        if (!Parties.Promote(party, next)) return;
        await actor.SendAsync(new PartyFollowLeaderEnabledEvent(false));
        await BroadcastAsync(Parties.MembersOf(party), new PartyLeaderUpdateEvent(next, partyId));
        await PartyFollowHandler.LeaderChangedAsync(party);
    }

    private static async Task KickAsync(GameSession actor, PartyKickRequest request)
    {
        var (partyId, target) = request;
        var party = Parties.Of(actor.CharacterId);
        if (party == null || party.Id != partyId || target == 0 || !Parties.IsInParty(actor.CharacterId)) return;
        if (Matchmaking.GroupOf(partyId) != null)
        {
            await MatchmakingHandler.KickBallotAsync(actor, party, target, true);
            return;
        }
        if (party.LeaderId != actor.CharacterId || target == actor.CharacterId) return;
        // Kicking a pending guest withdraws the invitation rather than removing a member.
        if (Parties.Refuse(party, target) != 0)
        {
            await CloseInvitationAsync(partyId, target);
            await actor.SendAsync(new PartyInvitationRefusedEvent(target, partyId));
            await DissolveIfAloneAsync(party);
            return;
        }
        if (ServerModHooks.Get<IPartyMembershipPolicy>()?.ReleaseKickedFollower(actor.CharacterId, target) == true) return;
        await PutOutAsync(party, target);
    }

    private static async Task LeaveAsync(GameSession actor, int partyId)
    {
        var party = Parties.Of(actor.CharacterId);
        if (party == null || party.Id != partyId || !Parties.IsInParty(actor.CharacterId)) return;
        await DepartAsync(party, actor.CharacterId, actor, MatchmakingHandler.IsFull(party));
    }

    internal static async Task<bool> PutOutAsync(Party party, long who)
    {
        if (!Parties.MembersOf(party).Contains(who)) return false;
        await DepartAsync(party, who, SessionRegistry.FindByCharacter(who), penalised: false);
        return true;
    }

    private static async Task DepartAsync(Party party, long who, GameSession? departing, bool penalised)
    {
        await (ServerModHooks.Get<IPartyMembershipPolicy>()?.LeavePartyAsync(party.Id, who) ?? Task.CompletedTask);
        var result = Parties.Leave(party, who);
        await PartyFollowHandler.RemoveMarkersAsync(result.Removed);
        if (departing != null) await departing.SendAsync(new PartyLeaveEvent(party.Id));
        await AnnounceGoneAsync(party, result);
        await MatchmakingHandler.LeftAsync(party, who, result.Dissolved, penalised);
        if (departing != null) await RejoinCompanionPartyAsync(departing);
    }

    public static async Task DisconnectedAsync(long characterId)
    {
        await LobbyHandler.DisconnectedAsync(characterId);
        await MatchmakingHandler.DisconnectedAsync(characterId);
        var party = Parties.Of(characterId);
        if (party == null) return;
        long host = Parties.Refuse(party, characterId);
        if (host != 0)
        {
            if (SessionRegistry.FindByCharacter(host) is { } inviter)
                await inviter.SendAsync(new PartyInvitationRefusedEvent(characterId, party.Id));
            await DissolveIfAloneAsync(party);
            return;
        }
        var result = Parties.Leave(party, characterId);
        await PartyFollowHandler.RemoveMarkersAsync(result.Removed);
        await AnnounceGoneAsync(party, result);
        await MatchmakingHandler.LeftAsync(party, characterId, result.Dissolved, penalised: false);
    }

    private static async Task AnnounceGoneAsync(Party party, Parties.Departure result)
    {
        if (result.Dissolved)
        {
            await BroadcastAsync(result.Remaining, new PartyDeletedEvent(party.Id));
            return;
        }
        if (result.NewLeader != 0)
            await BroadcastAsync(result.Remaining, new PartyLeaderUpdateEvent(result.NewLeader, party.Id));
        await BroadcastAsync(result.Remaining, PartyMessages.Snapshot(party));
        if (result.NewLeader != 0) await PartyFollowHandler.LeaderChangedAsync(party);
    }

    internal static async Task BreakUpAsync(Party party)
    {
        var members = Parties.MembersOf(party);
        await PartyFollowHandler.RemoveMarkersAsync(Parties.Dissolve(party));
        await BroadcastAsync(members, new PartyDeletedEvent(party.Id));
    }

    // Companions have no client of their own. A fresh roster goes to their master.
    internal static async Task AddMemberAsync(GameSession master, long memberId, int? partyId)
    {
        var party = partyId is int id ? Parties.Get(id) : Parties.Create(master.CharacterId);
        if (party == null) return;
        if (!Parties.Invite(party, memberId, master.CharacterId) || !Parties.Accept(party, memberId))
        {
            if (partyId == null) Parties.Dissolve(party);
            else Parties.Refuse(party, memberId);
            return;
        }
        if (partyId == null) await SendPartyAsync(master, party.Id);
        else await BroadcastAsync(Parties.MembersOf(party), new PartyNewMemberEvent(party.Id, PartyMessages.Member(memberId)), memberId);
    }

    internal static async Task RemoveMemberAsync(long memberId)
    {
        var party = Parties.Of(memberId);
        if (party == null) return;
        if (Parties.IsInParty(memberId)) await PutOutAsync(party, memberId);
        else Parties.Refuse(party, memberId);
    }

    private static Task RejoinCompanionPartyAsync(GameSession master)
        => ServerModHooks.Get<IPartyMembershipPolicy>()?.JoinPartyAsync(master) ?? Task.CompletedTask;

    private static bool IsCompanionOnlyParty(long characterId)
    {
        var party = Parties.Of(characterId);
        if (party == null) return false;
        var members = Parties.MembersOf(party);
        return ServerModHooks.Get<IPartyMembershipPolicy>()?.OwnsParty(characterId, members) ?? members.All(member => member == characterId);
    }

    private static async Task DisbandCompanionPartyAsync(GameSession master)
    {
        var party = Parties.Of(master.CharacterId);
        if (party == null || !IsCompanionOnlyParty(master.CharacterId)) return;
        await PartyFollowHandler.RemoveMarkersAsync(Parties.Dissolve(party));
        await master.SendAsync(new PartyDeletedEvent(party.Id));
    }

    internal static async Task PromoteAndNotifyAsync(GameSession session, int partyId)
    {
        var party = Parties.Get(partyId);
        if (party == null || !Parties.Promote(party, session.CharacterId)) return;
        await BroadcastAsync(Parties.MembersOf(party), new PartyLeaderUpdateEvent(session.CharacterId, partyId), session.CharacterId);
        await PartyFollowHandler.LeaderChangedAsync(party);
    }

    internal static async Task SendPartyAsync(GameSession session, int partyId)
    {
        if (Parties.Get(partyId) is not { } party) return;
        await session.SendAsync(PartyMessages.Snapshot(party));
        await PartyFollowHandler.SyncPermissionAsync(session, party);
    }

    internal static Task RefreshMemberLifeAsync(long characterId)
        => Parties.Of(characterId) is { } party && Parties.IsInParty(characterId) ? SendRosterAsync(party) : Task.CompletedTask;

    private static Task SendRosterAsync(Party party)
    {
        var roster = PartyMessages.Snapshot(party);
        return BroadcastAsync(roster.Members.Select(m => m.Id), roster);
    }

    /// <summary>Lobby and dungeon formation send the complete roster to every participant.</summary>
    internal static async Task<Party> FormAsync(IReadOnlyList<long> members)
    {
        var existing = members.Select(Parties.Of).FirstOrDefault(p => p != null && members.Contains(p.LeaderId));
        var party = existing ?? Parties.Create(members[0]);
        var joined = new List<long>();
        if (existing == null) joined.Add(party.LeaderId);
        foreach (long member in members)
        {
            if (Parties.IsInParty(member) && Parties.Of(member) == party) continue;
            if (Parties.Invite(party, member, party.LeaderId) && Parties.Accept(party, member)) joined.Add(member);
        }
        await SendRosterAsync(party);
        foreach (long id in joined)
            if (SessionRegistry.FindByCharacter(id) is { } session)
                await PartyFollowHandler.SyncPermissionAsync(session, party);
        return party;
    }
}
