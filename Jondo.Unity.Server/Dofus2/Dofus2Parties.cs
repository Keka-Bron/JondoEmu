using Jondo.Dofus2.Protocol;

namespace Jondo.Unity.Server.Dofus2;

/// <summary>
/// The parties of the 2.x world: inviting by name, the invitation's details, accepting, refusing and cancelling,
/// leaving, kicking and handing the lead over, and the party's chat channel. A party lasts while it has two
/// members, or one member and somebody invited.
/// </summary>
internal static partial class Dofus2Parties
{
    private const string Tag = "parties";

    /// <summary>PartyTypeEnum: a plain party, one made for a dungeon, an arena team.</summary>
    private const uint Classical = 1, ForDungeon = 2, Arena = 3;

    public const int MaxMembers = 8;
    private const int ArenaMembers = 3;

    /// <summary>The chat channel of the party (ChatActivableChannelsEnum).</summary>
    public const int PartyChannel = 4;

    private const uint PlayerNotFound = 1, PartyNotFound = 2, PartyFull = 3, PlayerBusy = 4, AlreadyInvited = 6;

    private sealed class Party(uint id, Dofus2Player leader, uint type)
    {
        public uint Id { get; } = id;
        public uint Type { get; } = type;
        public int Most => Type == Arena ? ArenaMembers : MaxMembers;
        public Dofus2Player Leader { get; set; } = leader;
        public List<Dofus2Player> Members { get; } = [leader];
        /// <summary>Who is invited, and by whom.</summary>
        public Dictionary<Dofus2Player, Dofus2Player> Guests { get; } = [];
        /// <summary>The dungeon each guest was invited for, those that were.</summary>
        public Dictionary<Dofus2Player, int> Dungeons { get; } = [];
        /// <summary>Who follows whom.</summary>
        public Dictionary<Dofus2Player, Dofus2Player> Followed { get; } = [];
        public HashSet<Dofus2Player> Loyal { get; } = [];
        public bool Alive => Members.Count >= 2 || (Members.Count == 1 && Guests.Count > 0);
    }

    private static readonly object Gate = new();
    private static readonly Dictionary<uint, Party> Parties = [];
    private static uint _nextId;

    /// <summary>One can be in a party and in an arena team at once.</summary>
    private static Party? Of(Dofus2Player player, uint type = Classical) =>
        Parties.Values.FirstOrDefault(p => p.Type == Arena == (type == Arena) && p.Members.Contains(player));

    /// <summary>The party members of a character (itself included), or just itself.</summary>
    public static IReadOnlyList<Dofus2Player> MembersOf(Dofus2Player player)
    {
        lock (Gate) return Of(player)?.Members.ToList() ?? [player];
    }

    public static Task HandleAsync(Dofus2Player player, NetworkMessage message) => message switch
    {
        PartyInvitationDungeonRequestMessage dungeon => InviteAsync(player, dungeon.Name, ForDungeon, (int)dungeon.DungeonId),
        PartyInvitationArenaRequestMessage arena => InviteAsync(player, arena.Name, Arena),
        PartyInvitationRequestMessage invite => InviteAsync(player, invite.Name),
        PartyInvitationDetailsRequestMessage details => DetailsAsync(player, details.PartyId),
        PartyAcceptInvitationMessage accept => AcceptAsync(player, accept.PartyId),
        PartyRefuseInvitationMessage refuse => RefuseAsync(player, refuse.PartyId),
        PartyCancelInvitationMessage cancel => CancelAsync(player, cancel.PartyId, cancel.GuestId),
        PartyLeaveRequestMessage leave => LeaveAsync(player, leave.PartyId, kicker: null),
        PartyKickRequestMessage kick => KickAsync(player, kick.PartyId, kick.PlayerId),
        PartyAbdicateThroneMessage abdicate => AbdicateAsync(player, abdicate.PartyId, abdicate.PlayerId),
        _ => HandleExtraAsync(player, message),
    };

    public static bool Handles(NetworkMessage message) => ExtraHandles(message) || message is PartyInvitationRequestMessage
        or PartyInvitationDetailsRequestMessage or PartyAcceptInvitationMessage or PartyRefuseInvitationMessage
        or PartyCancelInvitationMessage or PartyLeaveRequestMessage or PartyKickRequestMessage or PartyAbdicateThroneMessage;

    // ----- invitations ----------------------------------------------------------------------------------------

    private static async Task InviteAsync(Dofus2Player host, string name, uint type = Classical, int dungeonId = 0)
    {
        var guest = Dofus2World.Named(name);
        var sends = new List<(Dofus2Player To, NetworkMessage Message)>();
        lock (Gate)
        {
            var party = Of(host, type);
            uint? error = guest is null || guest == host ? PlayerNotFound
                : IsLoyal(guest) ? Loyal
                : Of(guest, type) is not null ? PlayerBusy
                : party is not null && party.Guests.ContainsKey(guest) ? AlreadyInvited
                : party is not null && party.Members.Count + party.Guests.Count >= party.Most ? PartyFull
                : Parties.Values.Count(p => p.Guests.ContainsKey(guest)) >= 3 ? PlayerBusy
                : null;
            if (error is { } reason)
            {
                sends.Add((host, new PartyCannotJoinErrorMessage { PartyId = party?.Id ?? 0, Reason = reason }));
            }
            else
            {
                bool created = party is null;
                party ??= New(host, type);
                party.Guests[guest!] = host;
                if (dungeonId > 0) party.Dungeons[guest!] = dungeonId;
                if (created) sends.Add((host, JoinOf(party)));
                else foreach (var member in party.Members) sends.Add((member, new PartyNewGuestMessage { PartyId = party.Id, Guest = GuestOf(guest!, host) }));
                var invitation = dungeonId > 0 ? new PartyInvitationDungeonMessage { DungeonId = (uint)dungeonId } : new PartyInvitationMessage();
                (invitation.PartyId, invitation.PartyType, invitation.MaxParticipants) = (party.Id, party.Type, (uint)party.Most);
                (invitation.FromId, invitation.FromName, invitation.ToId) = ((uint)host.ActorId, host.Character.Name, (uint)guest!.ActorId);
                sends.Add((guest, invitation));
                Dofus2Log.Info(Tag, $"character {host.Character.Id} invites character {guest.Character.Id} to party {party.Id}");
            }
        }
        await SendAllAsync(sends);
    }

    private static Party New(Dofus2Player leader, uint type)
    {
        var party = new Party(++_nextId, leader, type);
        Parties[party.Id] = party;
        return party;
    }

    private static async Task DetailsAsync(Dofus2Player guest, uint partyId)
    {
        NetworkMessage answer;
        lock (Gate)
        {
            if (!Parties.TryGetValue(partyId, out var party) || !party.Guests.TryGetValue(guest, out var host))
                answer = new PartyCannotJoinErrorMessage { PartyId = partyId, Reason = PartyNotFound };
            else
            {
                var details = party.Dungeons.TryGetValue(guest, out int dungeonId)
                    ? new PartyInvitationDungeonDetailsMessage
                    {
                        DungeonId = (uint)dungeonId,
                        PlayersDungeonReady = party.Members.Concat(party.Guests.Keys).Select(p => Dofus2Dungeons.HasKeys(p, dungeonId)).ToList(),
                    }
                    : new PartyInvitationDetailsMessage();
                (details.PartyId, details.PartyType, details.LeaderId) = (party.Id, party.Type, (uint)party.Leader.ActorId);
                (details.FromId, details.FromName) = ((uint)host.ActorId, host.Character.Name);
                details.Members = party.Members.Select(InvitationMemberOf).ToList();
                details.Guests = party.Guests.Select(g => GuestOf(g.Key, g.Value)).ToList();
                answer = details;
            }
        }
        await guest.Connection.SendAsync(answer);
    }

    private static async Task AcceptAsync(Dofus2Player guest, uint partyId)
    {
        var sends = new List<(Dofus2Player To, NetworkMessage Message)>();
        lock (Gate)
        {
            if (!Parties.TryGetValue(partyId, out var party) || !party.Guests.ContainsKey(guest)
                || Of(guest, party.Type) is not null)
            {
                sends.Add((guest, new PartyCannotJoinErrorMessage { PartyId = partyId, Reason = PartyNotFound }));
            }
            else
            {
                party.Guests.Remove(guest);
                party.Dungeons.Remove(guest);
                // Its other invitations of the kind lapse.
                foreach (var other in Parties.Values.Where(p => p.Type == Arena == (party.Type == Arena) && p.Guests.ContainsKey(guest)).ToList())
                    sends.AddRange(DropGuest(other, guest, canceler: null));
                var news = new PartyNewMemberMessage { PartyId = party.Id, MemberInformations = MemberOf(guest) };
                foreach (var member in party.Members) sends.Add((member, news));
                party.Members.Add(guest);
                sends.Add((guest, JoinOf(party)));
                Dofus2Log.Info(Tag, $"character {guest.Character.Id} joins party {party.Id}");
            }
        }
        await SendAllAsync(sends);
    }

    private static async Task RefuseAsync(Dofus2Player guest, uint partyId)
    {
        var sends = new List<(Dofus2Player To, NetworkMessage Message)>();
        lock (Gate)
        {
            if (Parties.TryGetValue(partyId, out var party) && party.Guests.ContainsKey(guest))
                sends.AddRange(DropGuest(party, guest, canceler: null));
        }
        await SendAllAsync(sends);
    }

    private static async Task CancelAsync(Dofus2Player member, uint partyId, uint guestId)
    {
        var sends = new List<(Dofus2Player To, NetworkMessage Message)>();
        lock (Gate)
        {
            if (Parties.TryGetValue(partyId, out var party) && party.Members.Contains(member)
                && party.Guests.Keys.FirstOrDefault(g => (uint)g.ActorId == guestId) is { } guest)
                sends.AddRange(DropGuest(party, guest, canceler: member));
        }
        await SendAllAsync(sends);
    }

    /// <summary>An invitation ends: refused (no canceler) or cancelled by a member. The party may end with it.</summary>
    private static List<(Dofus2Player, NetworkMessage)> DropGuest(Party party, Dofus2Player guest, Dofus2Player? canceler)
    {
        var sends = new List<(Dofus2Player, NetworkMessage)>();
        party.Guests.Remove(guest);
        party.Dungeons.Remove(guest);
        if (canceler is null)
        {
            foreach (var member in party.Members)
                sends.Add((member, new PartyRefuseInvitationNotificationMessage { PartyId = party.Id, GuestId = (uint)guest.ActorId }));
        }
        else
        {
            sends.Add((guest, new PartyInvitationCancelledForGuestMessage { PartyId = party.Id, CancelerId = (uint)canceler.ActorId }));
            foreach (var member in party.Members)
                sends.Add((member, new PartyCancelInvitationNotificationMessage
                {
                    PartyId = party.Id, CancelerId = (uint)canceler.ActorId, GuestId = (uint)guest.ActorId,
                }));
        }
        sends.AddRange(EndIfEmpty(party));
        return sends;
    }

    // ----- members --------------------------------------------------------------------------------------------

    private static async Task LeaveAsync(Dofus2Player player, uint partyId, Dofus2Player? kicker)
    {
        var sends = new List<(Dofus2Player To, NetworkMessage Message)>();
        lock (Gate)
        {
            if (Parties.TryGetValue(partyId, out var party) && party.Members.Remove(player))
            {
                party.Loyal.Remove(player);
                sends.AddRange(ForgetFollowing(party, player));
                sends.Add((player, kicker is null
                    ? new PartyLeaveMessage { PartyId = party.Id }
                    : new PartyKickedByMessage { PartyId = party.Id, KickerId = (uint)kicker.ActorId }));
                foreach (var member in party.Members)
                    sends.Add((member, new PartyMemberRemoveMessage { PartyId = party.Id, LeavingPlayerId = (uint)player.ActorId }));
                // Whom it had invited stays invited, by the leader now.
                foreach (var guest in party.Guests.Where(g => g.Value == player).Select(g => g.Key).ToList())
                    party.Guests[guest] = party.Members.FirstOrDefault() ?? player;
                if (party.Leader == player && party.Members.Count > 0)
                {
                    party.Leader = party.Members[0];
                    foreach (var member in party.Members)
                        sends.Add((member, new PartyLeaderUpdateMessage { PartyId = party.Id, PartyLeaderId = (uint)party.Leader.ActorId }));
                }
                sends.AddRange(EndIfEmpty(party));
                Dofus2Log.Info(Tag, $"character {player.Character.Id} {(kicker is null ? "leaves" : "is kicked from")} party {party.Id}");
            }
        }
        await SendAllAsync(sends);
    }

    private static Task KickAsync(Dofus2Player leader, uint partyId, uint playerId)
    {
        Dofus2Player? kicked;
        lock (Gate)
        {
            kicked = Parties.TryGetValue(partyId, out var party) && party.Leader == leader
                ? party.Members.FirstOrDefault(m => (uint)m.ActorId == playerId && m != leader)
                : null;
        }
        return kicked is null ? Task.CompletedTask : LeaveAsync(kicked, partyId, kicker: leader);
    }

    private static async Task AbdicateAsync(Dofus2Player leader, uint partyId, uint playerId)
    {
        var sends = new List<(Dofus2Player To, NetworkMessage Message)>();
        lock (Gate)
        {
            if (Parties.TryGetValue(partyId, out var party) && party.Leader == leader
                && party.Members.FirstOrDefault(m => (uint)m.ActorId == playerId) is { } heir)
            {
                party.Leader = heir;
                foreach (var member in party.Members)
                    sends.Add((member, new PartyLeaderUpdateMessage { PartyId = party.Id, PartyLeaderId = (uint)heir.ActorId }));
            }
        }
        await SendAllAsync(sends);
    }

    /// <summary>A party with nobody left to play with ends: its last member and its guests are told.</summary>
    private static List<(Dofus2Player, NetworkMessage)> EndIfEmpty(Party party)
    {
        var sends = new List<(Dofus2Player, NetworkMessage)>();
        if (party.Alive) return sends;
        Parties.Remove(party.Id);
        foreach (var member in party.Members) sends.Add((member, new PartyDeletedMessage { PartyId = party.Id }));
        foreach (var guest in party.Guests.Keys)
            sends.Add((guest, new PartyInvitationCancelledForGuestMessage { PartyId = party.Id, CancelerId = (uint)party.Leader.ActorId }));
        party.Members.Clear();
        party.Guests.Clear();
        party.Followed.Clear();
        party.Loyal.Clear();
        return sends;
    }

    /// <summary>A character went away: its invitations lapse and it leaves its party.</summary>
    public static async Task Forget(Dofus2Player player)
    {
        var sends = new List<(Dofus2Player To, NetworkMessage Message)>();
        List<uint> partyIds;
        await CloseOffersAsync(player);
        lock (Gate)
        {
            foreach (var party in Parties.Values.Where(p => p.Guests.ContainsKey(player)).ToList())
                sends.AddRange(DropGuest(party, player, canceler: null));
            foreach (var party in Parties.Values.Where(p => p.Guests.ContainsValue(player) && !p.Members.Contains(player)).ToList())
                foreach (var guest in party.Guests.Where(g => g.Value == player).Select(g => g.Key).ToList())
                    sends.AddRange(DropGuest(party, guest, canceler: party.Leader));
            partyIds = Parties.Values.Where(p => p.Members.Contains(player)).Select(p => p.Id).ToList();
        }
        await SendAllAsync(sends.Where(s => s.To != player));
        foreach (uint id in partyIds) await LeaveAsync(player, id, kicker: null);
    }

    /// <summary>The party's life bars after a member's life changed.</summary>
    public static Task ShowLifeAsync(Dofus2Player player)
    {
        Party? party;
        List<Dofus2Player> members;
        lock (Gate) members = (party = Of(player))?.Members.ToList() ?? [];
        if (party is null) return Task.CompletedTask;
        var light = new PartyUpdateLightMessage
        {
            PartyId = party.Id, Id = (uint)player.ActorId, LifePoints = (uint)Math.Max(0, player.Life), MaxLifePoints = (uint)player.MaxLife,
            Prospecting = (uint)Math.Max(0, player.Total("prospecting")), RegenRate = (uint)player.Rest.Rate,
        };
        return Task.WhenAll(members.Select(m => m.Connection.SendAsync(light)));
    }

    /// <summary>A member moved to another map: the party window shows where.</summary>
    public static Task ShowPlaceAsync(Dofus2Player player)
    {
        Party? party;
        List<Dofus2Player> members;
        lock (Gate) members = (party = Of(player))?.Members.ToList() ?? [];
        if (party is null) return ShowFlagAsync(player);
        var update = new PartyUpdateMessage { PartyId = party.Id, MemberInformations = MemberOf(player) };
        return Task.WhenAll(members.Where(m => m != player).Select(m => m.Connection.SendAsync(update)).Append(ShowFlagAsync(player)));
    }

    // ----- what the windows show ------------------------------------------------------------------------------

    private static PartyJoinMessage JoinOf(Party party) => new()
    {
        PartyId = party.Id, PartyType = party.Type, PartyLeaderId = (uint)party.Leader.ActorId, MaxParticipants = (uint)party.Most,
        Members = party.Members.Select(MemberOf).ToList(),
        Guests = party.Guests.Select(g => GuestOf(g.Key, g.Value)).ToList(),
        Restricted = false,
    };

    private static PartyMemberInformations MemberOf(Dofus2Player player)
    {
        var (x, y) = Dofus2Interactives.PositionOf(player.MapId);
        return new PartyMemberInformations
        {
            Id = (uint)player.ActorId, Level = (uint)player.Level, Name = player.Character.Name, EntityLook = Dofus2World.LookOf(player),
            Breed = player.Character.Breed, Sex = player.Character.Sex == 1,
            LifePoints = (uint)Math.Max(0, player.Life), MaxLifePoints = (uint)player.MaxLife,
            Prospecting = (uint)Math.Max(0, player.Total("prospecting")), RegenRate = (uint)player.Rest.Rate,
            Initiative = (uint)Math.Max(0, player.Total("initiative")), PvpEnabled = Dofus2Alignment.ExtendedOf(player).PvpEnabled,
            AlignmentSide = Dofus2Alignment.SideOf(player),
            WorldX = x, WorldY = y, MapId = (int)player.MapId, SubAreaId = (uint)Dofus2Maps.SubAreaOf(player.MapId),
        };
    }

    private static PartyInvitationMemberInformations InvitationMemberOf(Dofus2Player player)
    {
        var (x, y) = Dofus2Interactives.PositionOf(player.MapId);
        return new PartyInvitationMemberInformations
        {
            Id = (uint)player.ActorId, Level = (uint)player.Level, Name = player.Character.Name, EntityLook = Dofus2World.LookOf(player),
            Breed = player.Character.Breed, Sex = player.Character.Sex == 1,
            WorldX = x, WorldY = y, MapId = (int)player.MapId, SubAreaId = (uint)Dofus2Maps.SubAreaOf(player.MapId),
        };
    }

    private static PartyGuestInformations GuestOf(Dofus2Player guest, Dofus2Player host) => new()
    {
        GuestId = (uint)guest.ActorId, HostId = (uint)host.ActorId, Name = guest.Character.Name,
        GuestLook = Dofus2World.LookOf(guest), Breed = guest.Character.Breed, Sex = guest.Character.Sex == 1,
    };

    private static Task SendAllAsync(IEnumerable<(Dofus2Player To, NetworkMessage Message)> sends) =>
        Task.WhenAll(sends.GroupBy(s => s.To).Select(g => g.Key.Connection.SendAsync([.. g.Select(s => s.Message)])));
}
