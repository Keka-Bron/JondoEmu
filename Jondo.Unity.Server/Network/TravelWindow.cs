using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server.Managers;

namespace Jondo.Unity.Server.Network;

// A selection belongs to the menu actually opened on this map. In the anomaly tab the
// selection is a subarea; everywhere else it is a map, even when the numbers coincide.
internal sealed record TravelOption(long MapId, int SubAreaId, int Level, long Cost, int Kind = 0, int? MinutesLeft = null);

internal sealed record TravelWindow(long Map, int Teleporter, IReadOnlyList<TravelOption> Destinations)
{
    internal TravelOption? Find(int kind, long choice) => Destinations.FirstOrDefault(d => d.Kind == kind &&
        (kind == Anomalies.Kind ? d.SubAreaId : d.MapId) == choice);

    internal static async Task ShowAsync(GameSession session, int teleporter, long? saved,
        IReadOnlyList<TravelOption> destinations, Interactives.Element? source = null, int skill = 0)
    {
#if !JONDO_PROTOCOL_3_8_1_2
        var entries = destinations.Select(d => new TeleportDestination(d.Level, checked((int)d.Cost), d.MapId, d.SubAreaId,
            d.MinutesLeft is int remaining ? new TeleportDestinationCaseAnomaly(new(remaining, Handlers.AnomalyHandler.AnomalyZoneBonus)) : new TeleportDestinationCaseNone(),
            (TeleporterType)d.Kind)).ToArray();
        session.State.TravelWindow = new(session.MapId, teleporter, destinations);
        await session.SendAsync(new TeleportDestinationsEvent(saved, entries, (TeleporterType)teleporter));
        // Opening the menu completes the click. Release now, while still on the source map,
        // even if the player later cancels or leaves by a different route.
        if (source is { } element)
            await InteractiveUseMessages.ReleaseAsync(session, element.Id, skill, element.Cell, Interactives.TypeOfGfx(element.Gfx));
#else
        // Destination kinds are mapped, but fares are not. Dispatch keeps these windows closed.
        await Task.CompletedTask;
#endif
    }
}
