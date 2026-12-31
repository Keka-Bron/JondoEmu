using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.World.Maps;
using Game = Jondo.Unity.Protocol.Game;

namespace Jondo.Unity.Server.Bots;

/// <summary>
/// Group play uses the same invitations, follow, fight joins, dungeon searches and door
/// replies as a client. A commitment keeps the bot online until the party is finished.
/// </summary>
internal sealed partial class SimulatedPlayer
{
    internal int PartyBreed => Session?.State.Breed ?? 0;
    private PlayerbotDungeonReserve.Assignment? _dungeonAssignment;
    private DateTime _nextDungeonSearch;
    private DateTime _dungeonFormingUntil;
    private DateTime _withoutHumanSince;
    private DateTime _nextPartyRoute;
    private DateTime _nextAutoFightActivation;
    private DateTime _nextReserveWalk;

    /// <summary>
    /// Native auto-join and ready switches must be on BEFORE the human clicks
    /// into a monster group. A late follow-loop poll can miss the placement phase.
    /// </summary>
    private async Task EnsurePartyFightOptionsAsync()
    {
        if (!IsPlayerbotManaged || _characterId == 0) return;
        if (!FightHandler.AutoJoinOn(_characterId))
            await SendAsync(new Game.FightAutoJoinActivationRequest());
        if (!FightHandler.AutoReadyOn(_characterId))
            await SendAsync(new Game.FightAutoReadyActivationRequest());
    }
    private int _readyCheckWorker;
    private int _invitationWorker;
    private int _knownParty;
    private long _knownPartyLeader;

    internal PlayerbotDungeonReserve.Assignment? DungeonAssignment => Volatile.Read(ref _dungeonAssignment);
    internal string PartyActivity { get; private set; } = "";
    internal int PartyLevel => Session?.State.CharacterLevel ?? 0;
    internal uint DungeonReserveOrder => unchecked((uint)_number * 2654435761u);

    internal bool IsReservedForParty => IsPlayerbotManaged
        && (HasPartyCommitment || PlayerbotDungeonReserve.IsStandby(_characterId));

    internal bool HasPartyCommitment => IsPlayerbotManaged && _characterId != 0
        && (DungeonAssignment != null || DateTime.UtcNow < _dungeonFormingUntil
            || Parties.Of(_characterId) != null || Matchmaking.SeekerOf(_characterId) != null
            || Matchmaking.MatchOf(_characterId) != null);

    internal bool CanReserveForDungeon => IsPlayerbotManaged && !_closed && !_leaving && Post == null
        && !HasPartyCommitment && _queuedSince == null && !KoliseoQueue.Waits(_characterId)
        && KoliseoOffers.Of(_characterId) == null && Session is { IsInWorld: true } session
        && !session.State.IsInFight && session.State.SpectatingFightId == 0
        && session.State.PendingMovementCellId < 0
        && session.State.Trade == null && session.State.Marketplace == null
        && session.State.OpenNpcShopId == 0 && session.State.OpenDialogueNpcId == 0
        && Matchmaking.BanLeft(_characterId, DateTime.UtcNow) <= TimeSpan.Zero;

    internal bool HasDungeonAdmission(DungeonManager.Dungeon dungeon, bool random = false)
    {
        var session = Session;
        if (session == null || !session.IsInWorld || session.State.IsInFight) return false;
        return MapManager.GetMapInfo(dungeon.FirstRoom) != null
            && Jail.HoldNotice(session) == null
            && GuildRaidManager.ClosedFloorNotice(_characterId, dungeon.FirstRoom, session.State.Language) == null
            && (random ? dungeon.FirstRoom != 0 && session.State.CharacterLevel >= dungeon.MinLevel
                       : DungeonHandler.CanEnterByMatch(session, dungeon));
    }

    internal bool ReserveDungeon(PlayerbotDungeonReserve.Assignment assignment)
    {
        if (!CanReserveForDungeon || Interlocked.CompareExchange(ref _dungeonAssignment, assignment, null) != null)
            return false;
        _leaving = false;
        _nextDungeonSearch = default;
        PartyActivity = $"Preparing dungeon {assignment.DungeonId} for {assignment.HumanLeaderId}";
        WakePlayerbot();
        return true;
    }

    internal async Task CancelDungeonReservationAsync()
    {
        Interlocked.Exchange(ref _dungeonAssignment, null);
        if (!_closed && !Parties.IsInParty(_characterId)
            && (Matchmaking.SeekerOf(_characterId) != null || Matchmaking.MatchOf(_characterId) != null))
            await SendAsync(new Game.DungeonMatchmakingStopSearchRequest());
        PartyActivity = "";
        WakePlayerbot();
    }

    private bool OnMatchmakingFrame(Game.GamePayload content)
    {
        switch (content)
        {
            case Game.DungeonMatchmakingReadyCheckEvent { Accepted: false }:
                QueueDungeonResponse();
                break;
            case Game.DungeonMatchmakingResultEvent { Result: Game.DungeonMatchmakingResultEventCaseFailure }:
            case Game.DungeonMatchmakingStopSearchResponse:
                _dungeonFormingUntil = default;
                break;
            case Game.DungeonMatchmakingReadyCheckEvent or Game.DungeonMatchmakingResultEvent
                or Game.DungeonMatchmakingSearchStartedEvent:
                break;
            default: return false;
        }
        WakePlayerbot();
        return true;
    }

    private bool OnPartyFrame(Game.GamePayload content)
    {
        switch (content)
        {
            case Game.PartyInvitationEvent invitation:
                QueueInvitationResponse(invitation.PartyId, invitation.FromPlayerId);
                return true;
            case Game.PartyJoinEvent or Game.PartyNewMemberEvent or Game.PartyDeletedEvent
                or Game.PartyInvitationCancelledForGuestEvent:
                WakePlayerbot();
                return true;
        }
        return false;
    }

    private void QueueInvitationResponse(int partyId, long host)
    {
        // An old frame can be followed by a withdrawn/replaced invitation. The action loop
        // retries the live pending invitation if a worker was already answering the old one.
        if (Interlocked.Exchange(ref _invitationWorker, 1) == 0)
            _ = AnswerPartyInvitationAsync(partyId, host);
        WakePlayerbot();
    }

    private void QueueDungeonResponse()
    {
        if (Interlocked.Exchange(ref _readyCheckWorker, 1) == 0)
            _ = AnswerDungeonOfferAsync();
        WakePlayerbot();
    }

    private async Task AnswerPartyInvitationAsync(int partyId, long offeredBy)
    {
        try
        {
            await Task.Delay(_dice.Next(350, 1000));
            var party = Parties.Get(partyId);
            var session = Session;
            if (_closed || session == null || party == null) return;
            long host;
            lock (party.Gate)
                if (!party.Pending.TryGetValue(_characterId, out host) || host != offeredBy) return;
            var inviter = SessionRegistry.FindByCharacter(host);
            if (inviter == null) return;
            if (!PlayerbotPartyRules.CanAcceptInvitation(session.State.CharacterLevel, inviter.State.CharacterLevel))
            {
                await SendAsync(new Game.PartyInvitationRefuseRequest(partyId));
                PartyActivity = "Invitation refused: at least five levels above the inviter";
                return;
            }

            // Finish a current fight naturally, but accept the invitation now. The party handler
            // supports that, and following resumes after the ordinary fight result.
            if (_queuedSince != null) await SendAsync(new Game.ArenaUnregisterRequest());
            if (DungeonAssignment != null || Matchmaking.SeekerOf(_characterId) != null)
                await CancelDungeonReservationAsync();
            _leaving = false;
            await SendAsync(new Game.PartyInvitationAcceptRequest(partyId));
            await EnsurePartyFightOptionsAsync();
            WakePlayerbot();
        }
        catch (Exception ex) { Program.LogDebug($"[Playerbots] {_name}: invitation: {ex.Message}"); }
        finally { Interlocked.Exchange(ref _invitationWorker, 0); }
    }

    private async Task AnswerDungeonOfferAsync()
    {
        try
        {
            await Task.Delay(_dice.Next(400, 1200));
            var offer = Matchmaking.MatchOf(_characterId);
            var session = Session;
            if (_closed || session == null || offer == null) return;
            var members = Matchmaking.Read(() => offer.Members.ToArray());
            var humans = members.Select(SessionRegistry.FindByCharacter)
                .Where(PlayerbotDungeonReserve.IsHuman).ToArray();
            // Cancelled human searches may leave bots in the ordinary queue. Never accept a
            // bot-only reserve match or a group whose changed level bracket is no longer valid.
            // The common queue can mix two searches between reservation and acceptance.
            // Check the actual roster, including humans, before confirming a reserve seat.
            if (humans.Length == 0 || DungeonManager.Get(offer.DungeonId) is not { } dungeon
                || (DungeonAssignment is { WithHealer: true } && !members.Any(id =>
                    PlayerbotPartyComposition.IsHealer(SessionRegistry.FindByCharacter(id)?.State.Breed ?? 0)))
                || !PlayerbotPartyRules.DungeonLevelFits(session.State.CharacterLevel,
                    humans.Min(other => other!.State.CharacterLevel), dungeon.MinLevel)
                || !HasDungeonAdmission(dungeon, offer.RandomFor(_characterId)))
            {
                await SendAsync(new Game.DungeonMatchmakingRefuseRequest());
                return;
            }
            if (Matchmaking.Read(() => offer.Accepted.Contains(_characterId))) return;
            _leaving = false;
            // The manager removes a fully accepted offer before its asynchronous FormAsync
            // creates the party. Preserve the commitment through that small gap.
            _dungeonFormingUntil = DateTime.UtcNow.AddSeconds(30);
            await SendAsync(new Game.DungeonMatchmakingAcceptRequest());
            PartyActivity = $"Ready for dungeon {offer.DungeonId}";
            WakePlayerbot();
        }
        catch (Exception ex) { Program.LogDebug($"[Playerbots] {_name}: dungeon offer: {ex.Message}"); }
        finally { Interlocked.Exchange(ref _readyCheckWorker, 0); }
    }

    /// <summary>
    /// Whether the person it is with has signed the party up for the Koliseo: it did not go in by itself, and it
    /// waits and fights at his side. Signing itself off took him out of the queue too, for a party waits as one.
    /// </summary>
    internal bool FightsKoliseoWithItsParty => _queuedSince == null && Parties.IsInParty(_characterId)
        && Parties.Of(_characterId) is { } party && PlayerbotDungeonReserve.HasHuman(Parties.MembersOf(party));

    /// <summary>True while group/reserve work owns this action turn.</summary>
    internal async Task<bool> TryPartyAsync(GameSession session, CancellationToken stop)
    {
        if (!IsPlayerbotManaged) return false;
        var now = DateTime.UtcNow;
        if (IsReservedForParty && !FightsKoliseoWithItsParty)
        {
            // Close a simultaneous autonomous registration/reservation race through the
            // ordinary cancellation packets before attempting the party's activity.
            if (KoliseoOffers.Of(_characterId) != null)
                await SendAsync(new Game.ArenaFightAnswerRequest(false));
            if (_queuedSince != null || KoliseoQueue.Waits(_characterId))
            {
                await SendAsync(new Game.ArenaUnregisterRequest());
                _queuedSince = null;
            }
        }
        var party = Parties.Of(_characterId);
        if (party != null && !Parties.IsInParty(_characterId))
        {
            long host;
            lock (party.Gate) party.Pending.TryGetValue(_characterId, out host);
            if (host != 0) QueueInvitationResponse(party.Id, host);
            return true;
        }

        if (party != null)
        {
            Interlocked.Exchange(ref _dungeonAssignment, null);
            _dungeonFormingUntil = default;
            var members = Parties.MembersOf(party);
            bool humanPresent = PlayerbotDungeonReserve.HasHuman(members);
            if (humanPresent) _withoutHumanSince = default;
            else if (_withoutHumanSince == default) _withoutHumanSince = now;
            else if (now - _withoutHumanSince > TimeSpan.FromMinutes(2) && !session.State.IsInFight)
            {
                // Reclaim orphaned reserve groups after humans leave. Ordinary bot social
                // parties are not dungeon reservations and are allowed to continue.
                if (Matchmaking.GroupOf(party.Id) != null)
                    await SendAsync(new Game.PartyLeaveRequest(party.Id));
                return true;
            }

            if (_knownParty != party.Id || _knownPartyLeader != party.LeaderId)
            {
                _knownParty = party.Id;
                _knownPartyLeader = party.LeaderId;
                await EnsurePartyFightOptionsAsync();
                _nextPartyRoute = default;
                foreach (long member in members)
                    if (member != _characterId && SessionRegistry.FindByCharacter(member) is { } companion)
                        await RememberCompanionAsync(companion);
            }
            if (!session.State.IsInFight && now >= _nextAutoFightActivation)
            {
                _nextAutoFightActivation = now.AddSeconds(5);
                await EnsurePartyFightOptionsAsync();
            }
            if (session.State.IsInFight) return true;

            long leaderId;
            bool following, allowed;
            lock (party.Gate)
            {
                leaderId = party.LeaderId;
                allowed = party.AutoFollowEnabled;
                following = party.AutoFollowers.Contains(_characterId);
            }
            if (leaderId == _characterId)
            {
                // A human may requeue behind the bots and become a member instead of leader.
                // Hand over through the ordinary leader action, never by mutating the party.
                var human = members.Select(SessionRegistry.FindByCharacter)
                    .FirstOrDefault(PlayerbotDungeonReserve.IsHuman);
                if (human != null && now >= _nextPartyRoute)
                {
                    _nextPartyRoute = now.AddSeconds(3);
                    await SendAsync(new Game.PartyAbdicateThroneRequest(human.CharacterId, party.Id));
                }
                PartyActivity = "Waiting for the party";
                return true;
            }
            var leader = SessionRegistry.FindByCharacter(leaderId);
            if (leader == null || !leader.IsInWorld) return true;
            if (allowed && !following && now >= _nextPartyRoute)
            {
                _nextPartyRoute = now.AddSeconds(3);
                await SendAsync(new Game.PartyFollowLeaderRequest());
            }

            // Always check the fight's original map, not the leader's current transport
            // state. This also handles a collision fight opening while the leader moves.
            var fight = FightHandler.FightOf(leaderId);
            if (fight != null && PlayerbotPartyRules.CanFollowIntoFight(fight)
                && fight.RoleplayMapId == session.State.MapId
                && FightHandler.WhyNotJoin(fight, leaderId, session.State, out _) == null)
            {
                await SendAsync(new Game.FightJoinRequest(leaderId, checked((int)fight.FightId)));
                PartyActivity = "Joining the party fight";
                return true;
            }

            if (Interlocked.Exchange(ref _calledToDoor, 0) is not 0 and var door && await DungeonCompany.ComeToDoorAsync(session, leader, door)) return true;

            // Where the leader is in a dungeon, or has just come out of one, it is at his side at once.
            if (PlayerbotDungeonReserve.IsHuman(leader) && await DungeonCompany.FollowAsync(session, leader))
            {
                PartyActivity = DungeonManager.OfRoom(session.State.MapId) != null ? "In the dungeon with the party" : "Kept out of the party's dungeon";
                return true;
            }

            if (!allowed || !following) return true;
            if (leader.State.MapId == session.State.MapId)
            {
                // Only move the formation in roleplay. Combat admission was
                // handled above and is restricted by upstream's PvM-only rule.
                if (!leader.State.IsInFight && now >= _nextPartyRoute)
                {
                    _nextPartyRoute = now.AddSeconds(3);
                    var walkable = WalkableOf(session.State.MapId);
                    var occupied = members.Where(id => id != _characterId)
                        .Select(SessionRegistry.FindByCharacter)
                        .Where(other => other != null && other.IsInWorld
                            && other.State.MapId == session.State.MapId)
                        .Select(other => other!.State.CellId).ToHashSet();
                    int formationCell = PlayerbotPartyFormation.CellFor(_characterId, leaderId,
                        leader.State.CellId, session.State.CellId, members, walkable, occupied);
                    if (formationCell >= 0 && formationCell != session.State.CellId)
                        await WalkToAsync(session, formationCell, stop);
                }
                return true;
            }

            if (now < _nextPartyRoute) return true;
            _nextPartyRoute = now.AddSeconds(2);
            var dungeon = DungeonManager.OfRoom(leader.State.MapId);
            if (dungeon != null && !dungeon.Rooms.Contains(session.State.MapId))
            {
                if (session.State.MapId == dungeon.EntranceMapId)
                    await EnterPartyDungeonAsync(session, dungeon, stop);
                else
                    await FollowOneMapAsync(session, dungeon.EntranceMapId, stop);
            }
            else
                await FollowOneMapAsync(session, leader.State.MapId, stop);
            return true;
        }

        _knownParty = 0;
        _knownPartyLeader = 0;
        _withoutHumanSince = default;
        if (Matchmaking.MatchOf(_characterId) != null)
        {
            QueueDungeonResponse();
            return true;
        }
        var assignment = DungeonAssignment;
        if (assignment != null)
        {
            if (PlayerbotOptions?.EnableDungeonReserve != true || !PlayerbotDungeonReserve.SearchStillNeeds(assignment))
            {
                if (now >= _dungeonFormingUntil) await CancelDungeonReservationAsync();
                return true;
            }
            if (Matchmaking.SeekerOf(_characterId) != null) return true;
            if (now < _dungeonFormingUntil || now < _nextDungeonSearch) return true;
            var dungeon = DungeonManager.Get(assignment.DungeonId);
            if (dungeon == null) { await CancelDungeonReservationAsync(); return true; }
            bool random = Matchmaking.SeekerOf(assignment.HumanLeaderId)?.RandomSearch == true;
            if (!random && !HasDungeonAdmission(dungeon))
            {
                var key = dungeon.Required.OrderBy(required => required.Count).FirstOrDefault();
                if (key.Item != 0)
                {
                    PartyActivity = $"Acquiring key {key.Item} x{Math.Max(1, key.Count)} for dungeon {dungeon.Id}";
                    await TryAcquireDungeonKeyAsync(session, key.Item, Math.Max(1, key.Count), stop);
                    if (!ReferenceEquals(DungeonAssignment, assignment)) return true;
                }
                if (!HasDungeonAdmission(dungeon))
                {
                    PartyActivity = $"Dungeon {dungeon.Id} blocked: key or access prerequisite unavailable";
                    _nextDungeonSearch = DateTime.UtcNow.AddSeconds(15);
                    return true;
                }
            }
            if (!ReferenceEquals(DungeonAssignment, assignment)
                || !PlayerbotDungeonReserve.SearchStillNeeds(assignment)) return true;
            _nextDungeonSearch = DateTime.UtcNow.AddSeconds(15);
            var search = MatchmakingHandler.ReservedSearch(dungeon, random);
            if (search == null) { await CancelDungeonReservationAsync(); return true; }
            await SendAsync(search);
            PartyActivity = $"Searching dungeon {dungeon.Id}";
            return true;
        }

        if (Matchmaking.SeekerOf(_characterId) != null || now < _dungeonFormingUntil) return true;
        if (!PlayerbotDungeonReserve.IsStandby(_characterId)) return false;
        PartyActivity = "Available for dungeon searches";
        if (now >= _nextReserveWalk)
        {
            _nextReserveWalk = now.AddSeconds(_dice.Next(20, 61));
            await WanderAsync(session, stop);
        }
        return true;
    }

    /// <summary>The dungeon door its party's leader has called it to while it was fighting; zero when none has.</summary>
    private long _calledToDoor;

    /// <summary>It leaves the fight it is in with nobody but bots and goes to the leader's door; false when people fight beside it.</summary>
    internal bool ComeToDoor(long door)
    {
        if (!FightsAmongBots()) return false;
        Volatile.Write(ref _calledToDoor, door);
        _nextPartyRoute = default;
        return true;
    }

    private bool FightsAmongBots() => FightHandler.FightOf(_characterId) is { } fight && fight.Reglas.EnfrenteHayMonstruos
        && SimulatedPlayers.OnlyBots(fight.Azul.Where(f => !f.IsMonster && !f.EsInvocado && f.Id > 0).Select(f => f.Id));

    /// <summary>A fight against monsters it was in by itself is given up when the party's leader is in a dungeon without it, or calls it to the door.</summary>
    private async Task QuitForThePartyAsync(GameSession session)
    {
        if (!IsPlayerbotManaged || DateTime.UtcNow < _nextPartyRoute || Parties.Of(_characterId) is not { } party
            || !Parties.IsInParty(_characterId)) return;
        var leader = SessionRegistry.FindByCharacter(party.LeaderId);
        if (!PlayerbotDungeonReserve.IsHuman(leader) || Volatile.Read(ref _calledToDoor) == 0 && !DungeonCompany.IsMissed(session, leader!)) return;
        if (!FightsAmongBots()) return;
        _nextPartyRoute = DateTime.UtcNow.AddSeconds(5);
        PartyActivity = "Leaving its fight for the party's dungeon";
        await SendAsync(new Game.ContextQuitRequest());
    }

    private async Task FollowOneMapAsync(GameSession session, long destination, CancellationToken stop)
    {
        if (destination == 0 || destination == session.State.MapId) return;
        // Replan after each map, because the human can change direction while we walk.
        var route = RouteTo(session.State.MapId, map => map == destination, maxMaps: ManagedRouteSearchLimit);
        if (route is not { Count: > 0 })
        {
            PartyActivity = $"Waiting for an accessible route to map {destination}";
            _nextPartyRoute = DateTime.UtcNow.AddSeconds(15);
            return;
        }
        PartyActivity = "Following the party";
        await TakeAsync(session, route[0], stop);
    }

    private async Task EnterPartyDungeonAsync(GameSession session, DungeonManager.Dungeon dungeon, CancellationToken stop)
    {
        if (!HasDungeonAdmission(dungeon))
        {
            var key = dungeon.Required.OrderBy(required => required.Count).FirstOrDefault();
            if (key.Item != 0) await TryAcquireDungeonKeyAsync(session, key.Item, Math.Max(1, key.Count), stop);
            if (!HasDungeonAdmission(dungeon))
            {
                PartyActivity = $"Dungeon {dungeon.Id} blocked: key or access prerequisite unavailable";
                _nextPartyRoute = DateTime.UtcNow.AddSeconds(15);
                return;
            }
        }

        Npcs.Spawn? guardian;
        using (SessionContext.Push(session))
            guardian = Npcs.Of(session.State.MapId).FirstOrDefault(npc => Npcs.VisibleNow(npc)
                && DungeonManager.AtEntrance(npc.MapId, npc.NpcId)?.Id == dungeon.Id
                && (DungeonDoor.For(npc.NpcId).Asks || DungeonHandler.NamesItsDoors(npc.NpcId, npc.MapId)));
        if (guardian == null)
        {
            PartyActivity = $"Dungeon {dungeon.Id}: no reachable entrance conversation";
            _nextPartyRoute = DateTime.UtcNow.AddSeconds(15);
            return;
        }

        await WalkNextToAsync(session, guardian.Cell, stop);
        long map = session.State.MapId;
        if (map != guardian.MapId || session.State.IsInFight) return;
        var door = DungeonDoor.For(guardian.NpcId);
        await SendAsync(new Game.NpcGenericActionRequest(Npcs.Talk, map, checked((int)guardian.ContextualId)));
        for (int round = 0; round < 4 && session.State.MapId == map; round++)
        {
            await Task.Delay(600, stop);
            if (session.State.OpenDialogueNpcId != guardian.NpcId) break;
            var offered = session.State.LastNpcReplies.ToArray();
            bool freeKeyring = dungeon.OnKeyring && HowMany(session, DungeonHandler.Keyring) > 0
                && DungeonKeyring.FreeEntryLeft(_characterId, dungeon.Id, DateTime.Now);
            long reply = offered.Contains(door.Resume) && door.Resume != 0 ? door.Resume
                : freeKeyring && offered.Contains(door.Keyring) ? door.Keyring
                : offered.Contains(door.Key) && door.Key != 0 ? door.Key
                : offered.FirstOrDefault(answer => door.Yes.Contains(answer));
            if (reply == 0) break;
            await SendAsync(new Game.NpcDialogReplyRequest(checked((int)reply)));
        }
        if (session.State.MapId == map && session.State.OpenDialogueNpcId == guardian.NpcId)
            await SendAsync(new Game.DialogLeaveRequest());
        PartyActivity = session.State.MapId != map ? "Entered with the party" : "Waiting at the dungeon door";
    }
}
