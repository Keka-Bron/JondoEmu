using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server.Bots;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;

namespace Jondo.Unity.Server.Handlers;

/// <summary>The party search board, its announcements and private application decisions.</summary>
internal static class LobbyHandler
{
    internal static async Task<bool> TryHandleAsync(GameSession session, GameRequest request, int uid)
    {
        if (request is not (LobbyBoardRequest or LobbyCloseBoardRequest or LobbyOwnAnnouncementRequest
            or LobbyCreateRequest or LobbyEditRequest or LobbyDeleteRequest or LobbyApplyRequest or LobbyLeaveRequest
            or LobbyAnswerApplicationRequest or LobbyClearRejectedApplicantsRequest)) return false;
        if (!GameEntryDispatch.IsAllowed(session, request)) return true;

        switch (request)
        {
            case LobbyBoardRequest:
                session.WatchingLobbyBoard = true;
                await session.SendAsync(LobbyMessages.Board(session.CharacterId), uid);
                break;
            case LobbyCloseBoardRequest:
                session.WatchingLobbyBoard = false;
                break;
            case LobbyOwnAnnouncementRequest:
                await session.SendAsync(LobbyMessages.Mine(session.CharacterId), uid);
                break;
            case LobbyCreateRequest create: await PostAsync(session, create, uid); break;
            case LobbyEditRequest edit: await EditAsync(session, edit, uid); break;
            case LobbyDeleteRequest delete: await DeleteAsync(session, delete.LobbyUid, uid); break;
            case LobbyApplyRequest apply: await ApplyAsync(session, apply.LobbyUid, uid); break;
            case LobbyLeaveRequest leave: await LeaveAsync(session, leave.LobbyUid, uid); break;
            case LobbyAnswerApplicationRequest answer: await AnswerAsync(session, answer, uid); break;
            case LobbyClearRejectedApplicantsRequest clear:
                await session.SendAsync(LobbyMessages.Cleared(Lobbies.Free(session.CharacterId, clear.PlayerUids)), uid);
                break;
        }
        return true;
    }

    internal static Lobbies.Player Player(GameSession session) => new(session.CharacterId, Lobbies.UidOf(session.CharacterId),
        session.State.CharacterName, session.State.Breed, session.State.CharacterLevel, session.State.Sex, DateTime.UtcNow);

    private static Task NotifyAsync(Lobbies.Lobby lobby, GameEvent message, long? departing = null)
    {
        var people = Lobbies.Read(() => lobby.Members.Concat(lobby.Applicants).Select(p => p.CharacterId).ToHashSet());
        if (departing is long id) people.Add(id);
        var audience = SessionRegistry.InWorld().Where(s => s.WatchingLobbyBoard || people.Contains(s.CharacterId)).ToArray();
        return SessionRegistry.SendToAsync(audience, message);
    }

    private static Task TellAsync(long characterId, GameEvent message) =>
        SessionRegistry.FindByCharacter(characterId) is { IsInWorld: true } recipient
            ? SessionRegistry.SendToAsync([recipient], message)
            : Task.CompletedTask;

    internal static Task MemberJoinedAsync(Lobbies.Lobby lobby, Lobbies.Player player) =>
        NotifyAsync(lobby, new LobbyMemberJoinedEvent(LobbyMessages.Player(player), lobby.Uid));

    internal static Task MemberLeftAsync(Lobbies.Lobby lobby, Lobbies.Player player) =>
        NotifyAsync(lobby, new LobbyMemberLeftEvent(lobby.Uid, player.Uid), player.CharacterId);

    private static async Task FormNativeLobbyPartyAsync(Lobbies.Lobby lobby, Lobbies.Player member)
    {
        if (lobby.Type != 1 || !SimulatedPlayers.HasActiveLobbyBots(lobby.Uid)) return;
        if (SessionRegistry.FindByCharacter(lobby.Owner.CharacterId)?.IsInWorld != true
            || SessionRegistry.FindByCharacter(member.CharacterId)?.IsInWorld != true) return;
        var owned = Parties.Of(lobby.Owner.CharacterId);
        if (owned != null && owned.LeaderId != lobby.Owner.CharacterId) return;
        if (Parties.Of(member.CharacterId) != null) return;
        try { await PartyHandler.FormAsync([lobby.Owner.CharacterId, member.CharacterId]); }
        catch (Exception ex) { Console.WriteLine("[Lobbies] Native party join: " + ex.Message); }
    }

    private static async Task PostAsync(GameSession session, LobbyCreateRequest request, int uid)
    {
        var owner = Player(session);
        long[]? partyIds = [];
#if JONDO_MODERN_PROTOCOL
        if (request.AddGroupMembers && Parties.Of(owner.CharacterId) is { } party)
        {
            lock (party.Gate)
                partyIds = party.LeaderId == owner.CharacterId
                    ? party.Members.Where(id => id != owner.CharacterId).ToArray() : null;
            if (partyIds == null)
            {
                await session.SendAsync(new LobbyCreateResponse(LobbyWriteResult.InvalidAuthor, null, []), uid);
                return;
            }
        }
#endif
        var members = partyIds.Select(SessionRegistry.FindByCharacter).OfType<GameSession>()
            .Where(s => s.IsInWorld).Select(Player).ToArray();
        var spec = new Lobbies.Spec(request.ActivityType, request.ActivityId, request.GroupSize, request.AutoJoin,
            request.TagIds, request.AchievementIds, request.MinimumLevel, request.Description);
        var (response, lobby) = Lobbies.Read(() =>
        {
            var (result, created) = Lobbies.Create(owner, spec, request.ClearApplications, members);
            return (LobbyMessages.Created(result, created, partyIds), created);
        });
        await session.SendAsync(response, uid);
        if (lobby == null) return;
        Console.WriteLine($"[Lobbies] {owner.Name} posts a party search: kind {lobby.Type}, activity {lobby.ActivityId}, " +
                          $"{lobby.GroupSize} players{(lobby.AutoJoin ? ", open" : "")}.");
        SimulatedPlayers.StartLobbyBots(lobby);
    }

    private static async Task EditAsync(GameSession session, LobbyEditRequest request, int uid)
    {
        var (result, lobby) = Lobbies.Edit(session.CharacterId, request.TagIds, request.Description);
        await session.SendAsync(new LobbyEditResponse(result), uid);
        if (lobby != null) await NotifyAsync(lobby, new LobbyEditedEvent(lobby.Uid, request.Description, request.TagIds));
    }

    private static async Task DeleteAsync(GameSession session, string lobbyUid, int uid)
    {
        var (result, lobby) = Lobbies.Delete(session.CharacterId, lobbyUid);
        if (lobby != null) await RemovedAsync(lobby);
        await session.SendAsync(new LobbyDeleteResponse(result), uid);
    }

    internal static Task DisconnectedAsync(long characterId)
    {
        if (!Jondo.Unity.Protocol.Game.Wire.GameCodec.JondoVersion.StartsWith("3.6.", StringComparison.Ordinal)
            || Lobbies.OwnedBy(characterId) is not { } owned) return Task.CompletedTask;
        var (_, lobby) = Lobbies.Delete(characterId, owned.Uid);
        return lobby == null ? Task.CompletedTask : RemovedAsync(lobby);
    }

    private static Task RemovedAsync(Lobbies.Lobby lobby)
    {
        SimulatedPlayers.StopLobbyBots(lobby.Uid);
        return NotifyAsync(lobby, new LobbyRemovedEvent(lobby.Uid));
    }

    private static async Task ApplyAsync(GameSession session, string lobbyUid, int uid)
    {
        var player = Player(session);
        var target = Lobbies.ByUid(lobbyUid);
        if (target is { IsFull: true } && player.Level >= target.MinLevel
            && target.Owner.CharacterId != player.CharacterId && !SimulatedPlayers.IsSimulated(session.AccountId))
            await SimulatedPlayers.YieldLobbySeatAsync(lobbyUid);

        var (result, lobby) = Lobbies.Apply(player, lobbyUid);
        if (result == LobbyApplyResult.Joined && lobby != null)
        {
            await FormNativeLobbyPartyAsync(lobby, player);
            await MemberJoinedAsync(lobby, player);
            await session.SendAsync(new LobbyJoinConfirmedEvent());
        }
        else if (result == LobbyApplyResult.Pending && lobby != null)
            await TellAsync(lobby.Owner.CharacterId, new LobbyApplicationReceivedEvent(LobbyMessages.Player(player)));
        await session.SendAsync(new LobbyApplyResponse(result), uid);
    }

    private static async Task LeaveAsync(GameSession session, string lobbyUid, int uid)
    {
        var (result, lobby, player, member) = Lobbies.Leave(session.CharacterId, lobbyUid);
        if (lobby != null && player != null)
        {
            if (member)
            {
                if (SimulatedPlayers.HasActiveLobbyBots(lobbyUid) && Parties.Of(session.CharacterId) is { } party
                    && party.LeaderId == lobby.Owner.CharacterId)
                    await PartyHandler.PutOutAsync(party, session.CharacterId);
                await MemberLeftAsync(lobby, player);
            }
            else await TellAsync(lobby.Owner.CharacterId, new LobbyApplicationWithdrawnEvent(LobbyMessages.Player(player)));
        }
        await session.SendAsync(new LobbyLeaveResponse(result), uid);
    }

    private static async Task AnswerAsync(GameSession session, LobbyAnswerApplicationRequest request, int uid)
    {
        var (result, lobby, applicant) = Lobbies.Answer(session.CharacterId, request.PlayerUid, request.Accepted);
        await session.SendAsync(new LobbyAnswerApplicationResponse(result), uid);
        if (result is not (LobbyAnswerApplicationResult.Accepted or LobbyAnswerApplicationResult.Rejected)
            || lobby == null || applicant == null) return;

        bool accepted = result == LobbyAnswerApplicationResult.Accepted;
        await TellAsync(applicant.CharacterId, new LobbyApplicationAnsweredEvent(lobby.Uid, accepted));
        if (accepted)
        {
            await FormNativeLobbyPartyAsync(lobby, applicant);
            await MemberJoinedAsync(lobby, applicant);
        }
    }
}
