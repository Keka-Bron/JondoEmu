using System.Globalization;
using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server.Managers;

namespace Jondo.Unity.Server.Network;

/// <summary>Copy mutable announcement lists under the lobby lock before sending any messages.</summary>
internal static class LobbyMessages
{
    private static string Date(DateTime utc) => utc.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture);

    internal static LobbyPlayerInfo Player(Lobbies.Player player) => new(player.CharacterId, Date(player.Since),
        player.Breed, player.Level, player.Uid, player.Sex == 1 ? Gender.Female : Gender.Male, player.Name);

    private static LobbyAnnouncement Announcement(Lobbies.Lobby lobby) => new(lobby.Type, lobby.ActivityId,
        lobby.GroupSize, lobby.AutoJoin, lobby.Uid, lobby.Successes.ToArray(), lobby.Tags.ToArray(), Date(lobby.Created),
        lobby.MinLevel, Player(lobby.Owner), lobby.Members.Select(Player).ToArray(), lobby.Description);

    internal static LobbyBoardResponse Board(long characterId)
    {
        var online = SessionRegistry.InWorld().Select(s => s.CharacterId).ToHashSet();
        var board = Lobbies.Read(() => new LobbyBoard(
            Lobbies.Board(online.Contains).Select(Announcement).ToArray(),
            Lobbies.AppliedBy(characterId).Select(l => new LobbyApplication(LobbyApplicationState.Pending, l.Uid)).ToArray()));
        return new(new LobbyBoardResponseCaseBoard(board));
    }

    internal static LobbyOwnAnnouncementResponse Mine(long characterId) => Lobbies.Read(() =>
        new LobbyOwnAnnouncementResponse(Lobbies.OwnedBy(characterId) is { } lobby
            ? new LobbyOwnedAnnouncement(lobby.Applicants.Select(Player).ToArray(), Announcement(lobby),
                lobby.Rejected.Select(Player).ToArray())
            : null));

    internal static LobbyCreateResponse Created(LobbyWriteResult result, Lobbies.Lobby? lobby, IReadOnlyList<long> partyIds)
    {
#if JONDO_MODERN_PROTOCOL
        if (lobby == null) return new(result, null, []);
        var announcement = Announcement(lobby);
        return new(result, announcement, partyIds.Except(announcement.Members.Select(m => m.CharacterId)).ToArray());
#else
        return new(result, lobby?.Uid ?? "");
#endif
    }

    internal static LobbyClearRejectedApplicantsResponse Cleared(IReadOnlyList<Lobbies.Player>? freed) => new(
        freed == null
            ? new LobbyClearRejectedApplicantsResponseCaseError(LobbyClearRejectedApplicantsError.NotOwned)
            : new LobbyClearRejectedApplicantsResponseCaseCleared(new(
                freed.Select(p => new LobbyClearApplicantResult(true, p.Uid)).ToArray())));
}
