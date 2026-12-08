using Jondo.Unity.Protocol.Game;

namespace Jondo.Unity.Server.Network;

/// <summary>Selection-screen entry, before a character or world context is bound.</summary>
internal static class SelectionBootstrapMessages
{
    internal static async Task SendAsync(GameSession session, IReadOnlyList<DbCharacter> characters,
        bool withList, CharacterListMessages messages)
    {
        await session.SendAsync(new AuthenticationTicketAcceptedEvent());
        if (withList) await SendListAsync(session, characters, messages);
        await session.SendAsync(new ServerSessionReadyEvent());
    }

    internal static Task SendListAsync(GameSession session, IReadOnlyList<DbCharacter> characters,
        CharacterListMessages messages)
        => session.SendAsync(messages.SelectionSnapshot(characters
            .Where(character => character.AccountId == session.AccountId && character.ServerId == session.ServerId).ToArray()));
}
