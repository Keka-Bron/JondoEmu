using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;

namespace Jondo.Unity.Server.Handlers;

/// <summary>Party compass markers and client-driven walking after the leader.</summary>
public static class PartyFollowHandler
{
    internal readonly record struct Delivery(long To, GameFrame Frame)
    {
        internal Delivery(long to, GameEvent message) : this(to, new GameFrame(message)) { }
        internal Delivery(long to, GameResponse response, int uid) : this(to, new GameFrame(response, uid)) { }
    }

    // The party arrow and the world-map marker are separate events. Neither starts the autopilot.
    internal static async Task TrackAsync(GameSession actor, int partyId, long target, bool active)
    {
        var party = Parties.Of(actor.CharacterId);
        Parties.Marker? marker = null;
        if (party != null && party.Id == partyId && target > 0)
        {
            if (!active) marker = Parties.Untrack(party, actor.CharacterId, target);
            else if ((SessionRegistry.FindByCharacter(target) ?? CompanionSessions.SessionOf(target)) is { } member
                     && MapManager.GetMapInfo(member.MapId) is { } map)
                marker = Parties.Track(party, actor.CharacterId, target, map);
        }
        await actor.SendAsync(new PartyFollowStatusUpdateEvent(target, marker.HasValue, marker.HasValue && active));
        if (marker is { } found) await actor.SendAsync(Compass(found, active));
    }

    private static CompassUpdateEvent Compass(Parties.Marker marker, bool active)
        => new(CompassType.Party, new(marker.X, marker.Y),
            new CompassUpdateEventCasePartyMember(new(marker.Target, active)));

    internal static Task RemoveMarkersAsync(Parties.Marker[] removed)
    {
        if (removed.Length == 0) return Task.CompletedTask;
        var plan = new List<Delivery>();
        foreach (var marker in removed)
        {
            plan.Add(new(marker.Viewer, new PartyFollowStatusUpdateEvent(marker.Target, true, false)));
            // The client looks up the member and reads the coordinates even on removal.
            plan.Add(new(marker.Viewer, Compass(marker, false)));
        }
        return DeliverAsync(null, plan);
    }

    internal static async Task MapChangedAsync(GameSession session)
    {
        await LeaderMovedAsync(session);
        if (Parties.Of(session.CharacterId) is not { } party || MapManager.GetMapInfo(session.MapId) is not { } map) return;
        var updates = Parties.UpdateMarkers(party, session.CharacterId, map);
        if (updates.Length != 0)
            await DeliverAsync(null, updates.Select(m => new Delivery(m.Viewer, Compass(m, true))).ToList());
    }

    // Only the leader's movement drives walking. The client must first receive permission;
    // if its own autofollow preference is set, that event prompts a follow request.
    internal static Task SyncPermissionAsync(GameSession member, Parties.Party party)
    {
        bool enabled;
        lock (party.Gate)
        {
            if (!party.Members.Contains(member.CharacterId)) return Task.CompletedTask;
            enabled = party.AutoFollowEnabled;
            party.TravelStopped.Remove(member.CharacterId);
        }
        return member.SendAsync(new PartyFollowLeaderEnabledEvent(enabled));
    }

    internal static Task LeaderSwitchAsync(GameSession actor, bool enabled)
        => DeliverAsync(actor, PlanLeaderSwitch(actor.CharacterId, enabled));

    internal static List<Delivery> PlanLeaderSwitch(long leaderId, bool on)
    {
        var party = Parties.Of(leaderId);
        if (party == null) return [];
        lock (party.Gate)
        {
            if (party.LeaderId != leaderId) return [];
            party.AutoFollowEnabled = on;
            party.TravelStopped.Clear();
            if (!on)
            {
                party.AwaitingStop.UnionWith(party.AutoFollowers);
                party.AutoFollowers.Clear();
            }
            return PermissionPlan(party);
        }
    }

    // The leader's shortcut toggles the last permission received by that client.
    private static List<Delivery> PermissionPlan(Parties.Party party)
        => party.Members.Select(id => new Delivery(id, new PartyFollowLeaderEnabledEvent(party.AutoFollowEnabled))).ToList();

    internal static Task LeaderChangedAsync(Parties.Party party)
    {
        List<Delivery> plan;
        lock (party.Gate) plan = PermissionPlan(party);
        return DeliverAsync(null, plan);
    }

    private static TextInformationEvent Notice(int id, string name)
        => new(TextInformationType.TextInformationMessage, id, [name ?? ""]);

    public sealed record LeaderView(long Id, string Name, long MapId, int CellId, MapInfo? Map)
    {
        public static LeaderView Of(GameSession session)
            => new(session.CharacterId, session.State.CharacterName, session.MapId, session.State.CellId,
                MapManager.GetMapInfo(session.MapId));
    }

    internal static Task FollowAsync(GameSession actor, int uid)
        => DeliverAsync(actor, PlanFollow(actor.CharacterId, actor.State.CharacterName, uid, Live));

    internal static List<Delivery> PlanFollow(long memberId, string memberName, int requestId,
        Func<long, LeaderView?> leaderOf)
    {
        var plan = new List<Delivery>();
        var party = Parties.Follow(memberId, out bool isNew, out bool resume);
        var leader = party == null ? null : leaderOf(party.LeaderId);
        if (leader != null)
        {
            if (resume) plan.Add(new(memberId, new PartyFollowLeaderEnabledEvent(true)));
            plan.Add(new(memberId, Notice(1662, leader.Name)));
            if (leader.MapId > 0) plan.Add(new(memberId, Position(leader)));
        }
        plan.Add(new(memberId, new PartyFollowResponse(), requestId));
        if (leader != null && isNew) plan.Add(new(leader.Id, Notice(1663, memberName)));
        return plan;
    }

    internal static Task UnfollowAsync(GameSession actor, int uid)
        => DeliverAsync(actor, PlanUnfollow(actor.CharacterId, actor.State.CharacterName, uid, Live));

    internal static List<Delivery> PlanUnfollow(long memberId, string memberName, int requestId,
        Func<long, LeaderView?> leaderOf)
    {
        var plan = new List<Delivery>();
        long followed = Parties.Unfollow(memberId);
        var leader = followed == 0 ? null : leaderOf(followed);
        if (leader != null)
        {
            plan.Add(new(memberId, Notice(1661, leader.Name)));
            plan.Add(new(memberId, new PartyFollowEndedEvent(memberId)));
        }
        plan.Add(new(memberId, new PartyUnfollowResponse(), requestId));
        if (leader != null) plan.Add(new(leader.Id, Notice(1664, memberName)));
        return plan;
    }

    // On a walk this follows the movement broadcast; on a transition it follows removal
    // from the old map. The client walks to the destination with ordinary movement requests.
    public static Task LeaderMovedAsync(GameSession leader)
    {
        if (leader.CharacterId <= 0 || leader.MapId <= 0) return Task.CompletedTask;
        var followers = Parties.FollowersOf(leader.CharacterId);
        return followers.Count == 0 ? Task.CompletedTask : DeliverAsync(null, PlanLeaderMoved(LeaderView.Of(leader), followers));
    }

    internal static PartyLeaderPositionEvent Position(LeaderView leader)
        => new(PartyMessages.Coordinates(leader.MapId, leader.Map), leader.CellId);

    internal static List<Delivery> PlanLeaderMoved(LeaderView leader, IReadOnlyList<long>? followers = null)
    {
        if (leader.MapId <= 0) return [];
        var where = Position(leader);
        return (followers ?? Parties.FollowersOf(leader.Id)).Select(id => new Delivery(id, where)).ToList();
    }

    // A zaap interrupts active walks before the old map's removal announcement. It does
    // not change the leader's preference or interrupt tracking on the world map.
    public static Task LeaderTravelledAsync(GameSession leader)
        => DeliverAsync(null, PlanLeaderTravelled(leader.CharacterId));

    internal static List<Delivery> PlanLeaderTravelled(long leaderId)
    {
        var party = Parties.Of(leaderId);
        if (party == null) return [];
        lock (party.Gate)
        {
            if (party.LeaderId != leaderId) return [];
            var plan = party.AutoFollowers.Select(id => new Delivery(id, new PartyFollowLeaderEnabledEvent(false))).ToList();
            party.TravelStopped.UnionWith(party.AutoFollowers);
            party.AwaitingStop.UnionWith(party.AutoFollowers);
            party.AutoFollowers.Clear();
            return plan;
        }
    }

    private static LeaderView? Live(long characterId)
    {
        var session = SessionRegistry.FindByCharacter(characterId);
        if (session != null && session.IsInWorld) return LeaderView.Of(session);
        var character = DatabaseManager.GetCharacterById(characterId);
        return character == null ? null : new LeaderView(characterId, character.Name, 0, 0, null);
    }

    private static async Task DeliverAsync(GameSession? requester, List<Delivery> plan)
    {
        foreach (var delivery in plan)
        {
            try
            {
                var recipient = requester?.CharacterId == delivery.To ? requester : SessionRegistry.FindByCharacter(delivery.To);
                if (recipient == null) continue;
                if (delivery.Frame.Content is GameEvent message) await recipient.SendAsync(message);
                else if (delivery.Frame is { Content: GameResponse response, Uid: int uid })
                    await recipient.SendAsync(response, uid);
            }
            catch (Exception ex)
            {
                Program.LogDebug($"[Party] Could not send to {delivery.To}: {ex.Message}");
            }
        }
    }
}
