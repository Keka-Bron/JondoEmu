using Jondo.Dofus2.Protocol;

namespace Jondo.Unity.Server.Dofus2;

/// <summary>
/// The parties of the 2.x world: inviting by name, the invitation's details, accepting, refusing and cancelling,
/// leaving, kicking and handing the lead over, and the party's chat channel. A party lasts while it has two
/// members, or one member and somebody invited.
/// </summary>
internal static class Dofus2Parties
{
    private const string Tag = "parties";

    /// <summary>PartyTypeEnum: a plain party (not an arena team).</summary>
    private const uint Classical = 1;

    public const int MaxMembers = 8;

    /// <summary>The chat channel of the party (ChatActivableChannelsEnum).</summary>
    public const int PartyChannel = 4;

    private const uint PlayerNotFound = 1, PartyNotFound = 2, PartyFull = 3, PlayerBusy = 4, AlreadyInvited = 6;

    private sealed class Party(uint id, Dofus2Player leader)
    {
        public uint Id { get; } = id;
        public Dofus2Player Leader { get; set; } = leader;
        public List<Dofus2Player> Members { get; } = [leader];
        /// <summary>Who is invited, and by whom.</summary>
        public Dictionary<Dofus2Player, Dofus2Player> Guests { get; } = [];
        public bool Alive => Members.Count >= 2 || (Members.Count == 1 && Guests.Count > 0);
    }

    private static readonly object Gate = new();
    private static readonly Dictionary<uint, Party> Parties = [];
    private static uint _nextId;

    private static Party? Of(Dofus2Player player) =>
        Parties.Values.FirstOrDefault(p => p.Members.Contains(player));

    /// <summary>The party members of a character (itself included), or just itself.</summary>
    public static IReadOnlyList<Dofus2Player> MembersOf(Dofus2Player player)
    {
        lock (Gate) return Of(player)?.Members.ToList() ?? [player];
    }

    public static Task HandleAsync(Dofus2Player player, NetworkMessage message) => message switch
    {
        PartyInvitationRequestMessage invite => InviteAsync(player, invite.Name),
        PartyInvitationDetailsRequestMessage details => DetailsAsync(player, details.PartyId),
        PartyAcceptInvitationMessage accept => AcceptAsync(player, accept.PartyId),
        PartyRefuseInvitationMessage refuse => RefuseAsync(player, refuse.PartyId),
        PartyCancelInvitationMessage cancel => CancelAsync(player, cancel.PartyId, cancel.GuestId),
        PartyLeaveRequestMessage leave => LeaveAsync(player, leave.PartyId, kicker: null),
        PartyKickRequestMessage kick => KickAsync(player, kick.PartyId, kick.PlayerId),
        PartyAbdicateThroneMessage abdicate => AbdicateAsync(player, abdicate.PartyId, abdicate.PlayerId),
        _ => Task.CompletedTask,
    };

    public static bool Handles(NetworkMessage message) => message is PartyInvitationRequestMessage
        or PartyInvitationDetailsRequestMessage or PartyAcceptInvitationMessage or PartyRefuseInvitationMessage
        or PartyCancelInvitationMessage or PartyLeaveRequestMessage or PartyKickRequestMessage or PartyAbdicateThroneMessage;

    // ----- invitations ----------------------------------------------------------------------------------------

    private static async Task InviteAsync(Dofus2Player host, string name)
    {
        var guest = Dofus2World.Named(name);
        var sends = new List<(Dofus2Player To, NetworkMessage Message)>();
        lock (Gate)
        {
            var party = Of(host);
            uint? error = guest is null || guest == host ? PlayerNotFound
                : Of(guest) is not null ? PlayerBusy
                : party is not null && party.Guests.ContainsKey(guest) ? AlreadyInvited
                : party is not null && party.Members.Count + party.Guests.Count >= MaxMembers ? PartyFull
                : Parties.Values.Count(p => p.Guests.ContainsKey(guest)) >= 3 ? PlayerBusy
                : null;
            if (error is { } reason)
            {
                sends.Add((host, new PartyCannotJoinErrorMessage { PartyId = party?.Id ?? 0, Reason = reason }));
            }
            else
            {
                bool created = party is null;
                party ??= New(host);
                party.Guests[guest!] = host;
                if (created) sends.Add((host, JoinOf(party)));
                else foreach (var member in party.Members) sends.Add((member, new PartyNewGuestMessage { PartyId = party.Id, Guest = GuestOf(guest!, host) }));
                sends.Add((guest!, new PartyInvitationMessage
                {
                    PartyId = party.Id, PartyType = Classical, MaxParticipants = MaxMembers,
                    FromId = (uint)host.ActorId, FromName = host.Character.Name, ToId = (uint)guest!.ActorId,
                }));
                Dofus2Log.Info(Tag, $"{host.Character.Name} invites {guest.Character.Name} to party {party.Id}");
            }
        }
        await SendAllAsync(sends);
    }

    private static Party New(Dofus2Player leader)
    {
        var party = new Party(++_nextId, leader);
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
            else answer = new PartyInvitationDetailsMessage
            {
                PartyId = party.Id, PartyType = Classical, FromId = (uint)host.ActorId, FromName = host.Character.Name,
                LeaderId = (uint)party.Leader.ActorId,
                Members = party.Members.Select(InvitationMemberOf).ToList(),
                Guests = party.Guests.Select(g => GuestOf(g.Key, g.Value)).ToList(),
            };
        }
        await guest.Connection.SendAsync(answer);
    }

    private static async Task AcceptAsync(Dofus2Player guest, uint partyId)
    {
        var sends = new List<(Dofus2Player To, NetworkMessage Message)>();
        lock (Gate)
        {
            if (!Parties.TryGetValue(partyId, out var party) || !party.Guests.Remove(guest) || Of(guest) is not null)
            {
                sends.Add((guest, new PartyCannotJoinErrorMessage { PartyId = partyId, Reason = PartyNotFound }));
            }
            else
            {
                // Its other invitations lapse.
                foreach (var other in Parties.Values.Where(p => p.Guests.ContainsKey(guest)).ToList())
                    sends.AddRange(DropGuest(other, guest, canceler: null));
                var news = new PartyNewMemberMessage { PartyId = party.Id, MemberInformations = MemberOf(guest) };
                foreach (var member in party.Members) sends.Add((member, news));
                party.Members.Add(guest);
                sends.Add((guest, JoinOf(party)));
                Dofus2Log.Info(Tag, $"{guest.Character.Name} joins party {party.Id}");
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
                Dofus2Log.Info(Tag, $"{player.Character.Name} {(kicker is null ? "leaves" : "is kicked from")} party {party.Id}");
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
        return sends;
    }

    /// <summary>A character went away: its invitations lapse and it leaves its party.</summary>
    public static async Task Forget(Dofus2Player player)
    {
        var sends = new List<(Dofus2Player To, NetworkMessage Message)>();
        uint? partyId;
        lock (Gate)
        {
            foreach (var party in Parties.Values.Where(p => p.Guests.ContainsKey(player)).ToList())
                sends.AddRange(DropGuest(party, player, canceler: null));
            foreach (var party in Parties.Values.Where(p => p.Guests.ContainsValue(player) && !p.Members.Contains(player)).ToList())
                foreach (var guest in party.Guests.Where(g => g.Value == player).Select(g => g.Key).ToList())
                    sends.AddRange(DropGuest(party, guest, canceler: party.Leader));
            partyId = Of(player)?.Id;
        }
        await SendAllAsync(sends.Where(s => s.To != player));
        if (partyId is { } id) await LeaveAsync(player, id, kicker: null);
    }

    /// <summary>The party's life bars after a member's life changed.</summary>
    public static Task ShowLifeAsync(Dofus2Player player)
    {
        Party? party;
        lock (Gate) party = Of(player);
        if (party is null) return Task.CompletedTask;
        var light = new PartyUpdateLightMessage
        {
            PartyId = party.Id, Id = (uint)player.ActorId, LifePoints = (uint)Math.Max(0, player.Life), MaxLifePoints = (uint)player.MaxLife,
            Prospecting = (uint)Math.Max(0, player.Total("prospecting")), RegenRate = 10,
        };
        return Task.WhenAll(party.Members.ToList().Select(m => m.Connection.SendAsync(light)));
    }

    /// <summary>A member moved to another map: the party window shows where.</summary>
    public static Task ShowPlaceAsync(Dofus2Player player)
    {
        Party? party;
        lock (Gate) party = Of(player);
        if (party is null) return Task.CompletedTask;
        var update = new PartyUpdateMessage { PartyId = party.Id, MemberInformations = MemberOf(player) };
        return Task.WhenAll(party.Members.ToList().Where(m => m != player).Select(m => m.Connection.SendAsync(update)));
    }

    // ----- what the windows show ------------------------------------------------------------------------------

    private static PartyJoinMessage JoinOf(Party party) => new()
    {
        PartyId = party.Id, PartyType = Classical, PartyLeaderId = (uint)party.Leader.ActorId, MaxParticipants = MaxMembers,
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
            Prospecting = (uint)Math.Max(0, player.Total("prospecting")), RegenRate = 10,
            Initiative = (uint)Math.Max(0, player.Total("initiative")), PvpEnabled = false, AlignmentSide = 0,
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
