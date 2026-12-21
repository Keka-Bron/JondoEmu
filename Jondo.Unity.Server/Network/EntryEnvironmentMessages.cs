using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server.Managers;

namespace Jondo.Unity.Server.Network;

/// <summary>Current server travel catalogue and calendar, with injectable sources for entry.</summary>
internal sealed class EntryEnvironmentMessages(Func<long, IEnumerable<long>> destinations, Func<int?> dateId,
                                               Action<string> log, Func<long, long, bool>? recordDiscovery = null)
{
    internal static EntryEnvironmentMessages Live { get; } = new(ZaapDiscoveries.KnownMaps,
        () => Almanax.Today()?.Id, Console.WriteLine, (id, map) => ZaapDiscoveries.Discover(id, map));

    // Each hjk replaces the client's known list. Always send the complete character snapshot.
    internal ZaapKnownListEvent Zaaps(long characterId) => new(destinations(characterId).ToArray());

    internal AlmanachCalendarDateEvent? Calendar()
    {
        if (dateId() is int id) return new(id);
        log("[World] Almanax calendar unavailable for the current day; calendar event omitted.");
        return null;
    }

    internal Task SendKnownAsync(GameSession session) => session.SendAsync(Zaaps(session.CharacterId));

    /// <summary>
    /// A zaap is memorised by arriving on its map; the player is told so in the chat, as the real
    /// server does («Acabas de memorizar un nuevo zaap.», information message 24), and then gets
    /// the known list. An arrival that teaches nothing sends neither: the captures show no hjk
    /// across hundreds of map changes, and the notice followed by the list, in that order, on
    /// the map where a zaap was memorised.
    /// </summary>
    internal async Task RecordArrivalAsync(GameSession session, long mapId)
    {
        if (recordDiscovery?.Invoke(session.CharacterId, mapId) != true) return;
        await session.SendAsync(ZaapMemorized());
        await SendKnownAsync(session);
    }

    internal static TextInformationEvent ZaapMemorized()
        => new(TextInformationType.TextInformationMessage, Handlers.ZaapTravelHandler.ZaapMemorized, []);

    internal static Task SendDiscoveredAsync(GameSession session, long mapId) => Live.RecordArrivalAsync(session, mapId);
}
