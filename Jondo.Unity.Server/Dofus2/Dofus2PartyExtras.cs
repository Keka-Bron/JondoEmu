using Jondo.Dofus2.Protocol;

namespace Jondo.Unity.Server.Dofus2;

/// <summary>
/// What a party does besides existing: following a member's moves on the map, staying loyal to it, and bringing the
/// others along into a dungeon.
/// </summary>
internal static partial class Dofus2Parties
{
    private const uint Loyal = 8;
    private const uint PartyFlag = CompassTypeEnum.COMPASS_TYPE_PARTY;

    /// <summary>How long the others have to say yes to a dungeon, in seconds.</summary>
    private const int OfferSeconds = 30;

    private static bool ExtraHandles(NetworkMessage message) => message is PartyFollowMemberRequestMessage
        or PartyStopFollowRequestMessage or PartyPledgeLoyaltyRequestMessage
        or TeleportBuddiesAnswerMessage or TeleportToBuddyAnswerMessage;

    private static Task HandleExtraAsync(Dofus2Player player, NetworkMessage message) => message switch
    {
        PartyFollowThisMemberRequestMessage all => FollowThisAsync(player, all.PartyId, all.PlayerId, all.Enabled),
        PartyFollowMemberRequestMessage one => FollowAsync(player, one.PartyId, one.PlayerId),
        PartyStopFollowRequestMessage stop => StopFollowingAsync(player, stop.PartyId),
        PartyPledgeLoyaltyRequestMessage pledge => PledgeAsync(player, pledge.PartyId, pledge.Loyal),
        TeleportBuddiesAnswerMessage buddies => CallBuddiesAsync(player, buddies.Accept),
        TeleportToBuddyAnswerMessage answer => JoinBuddyAsync(player, (int)answer.DungeonId, answer.BuddyId, answer.Accept),
        _ => Task.CompletedTask,
    };

    // ----- following ------------------------------------------------------------------------------------------

    private static NetworkMessage FlagOf(Dofus2Player followed)
    {
        var (x, y) = Dofus2Interactives.PositionOf(followed.MapId);
        return new CompassUpdatePartyMemberMessage { Type = PartyFlag, WorldX = x, WorldY = y, MemberId = (uint)followed.ActorId };
    }

    private static List<(Dofus2Player, NetworkMessage)> Follow(Party party, Dofus2Player follower, Dofus2Player followed)
    {
        var sends = Unfollow(party, follower);
        party.Followed[follower] = followed;
        sends.Add((follower, new PartyFollowStatusUpdateMessage { PartyId = party.Id, Success = true, FollowedId = (uint)followed.ActorId }));
        sends.Add((follower, FlagOf(followed)));
        return sends;
    }

    private static List<(Dofus2Player, NetworkMessage)> Unfollow(Party party, Dofus2Player follower) =>
        party.Followed.Remove(follower)
            ? [(follower, new PartyFollowStatusUpdateMessage { PartyId = party.Id, Success = true, FollowedId = 0 })]
            : [];

    private static async Task FollowAsync(Dofus2Player player, uint partyId, uint playerId)
    {
        List<(Dofus2Player, NetworkMessage)> sends;
        lock (Gate)
        {
            sends = Parties.TryGetValue(partyId, out var party) && party.Members.Contains(player)
                && party.Members.FirstOrDefault(m => (uint)m.ActorId == playerId && m != player) is { } followed
                ? Follow(party, player, followed)
                : [(player, new PartyFollowStatusUpdateMessage { PartyId = partyId, Success = false, FollowedId = 0 })];
        }
        await SendAllAsync(sends);
    }

    /// <summary>The leader has everybody follow a member, or stop.</summary>
    private static async Task FollowThisAsync(Dofus2Player leader, uint partyId, uint playerId, bool enabled)
    {
        var sends = new List<(Dofus2Player, NetworkMessage)>();
        lock (Gate)
        {
            if (Parties.TryGetValue(partyId, out var party) && party.Leader == leader
                && party.Members.FirstOrDefault(m => (uint)m.ActorId == playerId) is { } followed)
                foreach (var member in party.Members.Where(m => m != followed))
                {
                    if (enabled) sends.AddRange(Follow(party, member, followed));
                    else if (party.Followed.GetValueOrDefault(member) == followed) sends.AddRange(Unfollow(party, member));
                }
        }
        await SendAllAsync(sends);
    }

    private static async Task StopFollowingAsync(Dofus2Player player, uint partyId)
    {
        List<(Dofus2Player, NetworkMessage)> sends = [];
        lock (Gate)
        {
            if (Parties.TryGetValue(partyId, out var party)) sends = Unfollow(party, player);
        }
        await SendAllAsync(sends);
    }

    /// <summary>A member is gone: nobody follows it any more, nor it anybody.</summary>
    private static List<(Dofus2Player, NetworkMessage)> ForgetFollowing(Party party, Dofus2Player gone)
    {
        var sends = Unfollow(party, gone);
        foreach (var follower in party.Followed.Where(f => f.Value == gone).Select(f => f.Key).ToList())
            sends.AddRange(Unfollow(party, follower));
        return sends;
    }

    /// <summary>The flag moves with whom one follows.</summary>
    private static Task ShowFlagAsync(Dofus2Player player)
    {
        var sends = new List<(Dofus2Player, NetworkMessage)>();
        lock (Gate)
        {
            foreach (var party in Parties.Values.Where(p => p.Members.Contains(player)))
                foreach (var (follower, followed) in party.Followed)
                    if (followed == player) sends.Add((follower, FlagOf(player)));
        }
        return SendAllAsync(sends);
    }

    // ----- loyalty --------------------------------------------------------------------------------------------

    /// <summary>A loyal member's party is the only one: nobody else's invitations reach it.</summary>
    private static async Task PledgeAsync(Dofus2Player player, uint partyId, bool loyal)
    {
        var sends = new List<(Dofus2Player, NetworkMessage)>();
        lock (Gate)
        {
            if (Parties.TryGetValue(partyId, out var party) && party.Members.Contains(player))
            {
                if (loyal) party.Loyal.Add(player);
                else party.Loyal.Remove(player);
                if (loyal)
                    foreach (var other in Parties.Values.Where(p => p != party && p.Guests.ContainsKey(player)).ToList())
                        sends.AddRange(DropGuest(other, player, canceler: null));
                sends.Add((player, new PartyLoyaltyStatusMessage { PartyId = partyId, Loyal = loyal }));
            }
        }
        await SendAllAsync(sends);
    }

    private static bool IsLoyal(Dofus2Player player) => Parties.Values.Any(p => p.Loyal.Contains(player));

    // ----- the arena team -------------------------------------------------------------------------------------

    /// <summary>The arena team of a player, its leader first; only itself without one.</summary>
    public static IReadOnlyList<Dofus2Player> ArenaTeamOf(Dofus2Player player)
    {
        lock (Gate)
        {
            if (Of(player, Arena) is not { } party) return [player];
            return [party.Leader, .. party.Members.Where(m => m != party.Leader)];
        }
    }

    // ----- into a dungeon together ----------------------------------------------------------------------------

    /// <summary>Who is asked whether to call the others into its dungeon.</summary>
    private static readonly Dictionary<Dofus2Player, int> Asked = [];
    private static readonly Dictionary<(Dofus2Player Buddy, Dofus2Player Caller), int> Offers = [];

    /// <summary>A member has gone into a dungeon: it may call those it left outside.</summary>
    public static async Task OfferDungeonAsync(Dofus2Player player, int dungeonId)
    {
        lock (Gate)
        {
            if (Of(player) is not { } party || !party.Members.Any(m => m != player && Outside(m, dungeonId))) return;
            Asked[player] = dungeonId;
        }
        await player.Connection.SendAsync(new TeleportBuddiesMessage { DungeonId = (uint)dungeonId });
    }

    private static bool Outside(Dofus2Player player, int dungeonId) =>
        player.Fight is null && Dofus2Dungeons.Get(dungeonId) is { } dungeon && dungeon.Rooms.All(r => r.Map != player.MapId);

    private static async Task CallBuddiesAsync(Dofus2Player caller, bool accept)
    {
        var sends = new List<(Dofus2Player, NetworkMessage)>();
        int dungeonId;
        lock (Gate)
        {
            if (!Asked.Remove(caller, out dungeonId) || !accept || Of(caller) is not { } party) return;
            var others = party.Members.Where(m => m != caller).ToList();
            var able = others.Where(m => Outside(m, dungeonId) && !Dofus2Souls.IsDead(m) && Dofus2Dungeons.HasKeys(m, dungeonId)).ToList();
            var requested = new TeleportBuddiesRequestedMessage
            {
                DungeonId = (uint)dungeonId, InviterId = (uint)caller.ActorId,
                InvalidBuddiesIds = others.Except(able).Select(m => (uint)m.ActorId).ToList(),
            };
            foreach (var member in party.Members) sends.Add((member, requested));
            foreach (var buddy in able)
            {
                Offers[(buddy, caller)] = dungeonId;
                sends.Add((buddy, new TeleportToBuddyOfferMessage { DungeonId = (uint)dungeonId, BuddyId = (uint)caller.ActorId, TimeLeft = OfferSeconds }));
            }
        }
        await SendAllAsync(sends);
        _ = Task.Delay(TimeSpan.FromSeconds(OfferSeconds)).ContinueWith(_ => CloseOffersAsync(caller));
    }

    private static async Task JoinBuddyAsync(Dofus2Player buddy, int dungeonId, uint callerId, bool accept)
    {
        lock (Gate)
        {
            var offer = Offers.FirstOrDefault(o => o.Key.Buddy == buddy && (uint)o.Key.Caller.ActorId == callerId && o.Value == dungeonId);
            if (offer.Key.Buddy is null) return;
            Offers.Remove(offer.Key);
        }
        if (accept && Outside(buddy, dungeonId)) await Dofus2Dungeons.EnterAsync(buddy, dungeonId, called: true);
    }

    /// <summary>What a character offered, or was offered, no longer stands.</summary>
    private static Task CloseOffersAsync(Dofus2Player player)
    {
        var sends = new List<(Dofus2Player, NetworkMessage)>();
        lock (Gate)
        {
            Asked.Remove(player);
            foreach (var (key, dungeonId) in Offers.Where(o => o.Key.Caller == player || o.Key.Buddy == player).ToList())
            {
                Offers.Remove(key);
                if (key.Buddy != player || key.Caller == player)
                    sends.Add((key.Buddy, new TeleportToBuddyCloseMessage { DungeonId = (uint)dungeonId, BuddyId = (uint)key.Caller.ActorId }));
            }
        }
        return SendAllAsync(sends);
    }
}
