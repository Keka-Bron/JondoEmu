using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Microsoft.Data.Sqlite;

namespace Jondo.Unity.Server.Handlers;

/// <summary>Out-of-combat lineage selection belongs to the selected character.</summary>
internal static class BreedLineageHandler
{
    internal static bool CanSelect(int breed, int requested, bool inFight)
        => !inFight && requested > 0 && BreedLineages.Resolve(breed, requested) != null;

    internal static async Task SelectAsync(GameSession session, CharacterLineageSetRequest request)
    {
#if JONDO_PROTOCOL_DECEMBER
        if (!session.IsInWorld || !session.HasCharacter) return;
        var character = DatabaseManager.GetCharacterById(session.CharacterId);
        if (character == null) return;
        if (CanSelect(character.Breed, request.LineageId, session.State.IsInFight))
        {
            using var connection = new SqliteConnection(DatabaseManager.WorldConnectionString);
            connection.Open();
            BreedLineages.Save(connection, character.Id, request.LineageId);
            character.LineageId = request.LineageId;
            await session.SendAsync(WardrobeMessages.LookChanged(character));
            await SlotLookHandler.RedrawAsync(session);
            Console.WriteLine($"[Lineage] {character.Name}: lineage {request.LineageId}.");
        }
        // Also restore the authoritative selection after a refused change.
        if (BreedLineages.Snapshot(character.Breed, character.LineageId) is { } snapshot)
            await session.SendAsync(snapshot);
#endif
    }
}
