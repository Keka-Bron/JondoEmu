using System.Globalization;
using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;

namespace Jondo.Unity.Server.Network;

internal static class ArenaMessages
{
    internal static ArenaType TypeFor(int mode) => mode switch
    {
        0 => ArenaType.OneVsOne,
        1 => ArenaType.TwoVsTwo,
        2 => ArenaType.ThreeVsThree,
        KoliseoHandler.JondoBotMode => ArenaType.Event,
        _ => throw new ArgumentOutOfRangeException(nameof(mode), mode, "Unknown arena mode."),
    };

    internal static ArenaStateModeResponse Modes()
    {
        var season = KoliseoLadder.Current();
        return new(KoliseoHandler.Modes.Select(mode =>
        {
            bool seasonal = !mode.Inner && mode.Open;
            return new ArenaStateMode(TypeFor(mode.Index), new ArenaStateModeConfiguration(
                mode.Inner, seasonal ? IsoDate(season.StartUtc) : "",
                seasonal ? IsoDate(season.StartUtc + KoliseoLadder.SeasonLength) : "", mode.TeamSize), mode.Open);
        }).ToArray());
    }

    private static string IsoDate(DateTime utc) => DateTime.SpecifyKind(utc, DateTimeKind.Utc)
        .ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture);

    // Queue notifications carry registration and step only, not the selected arena type.
    internal static readonly ArenaRegistrationStatusEvent Searching = new(true, ArenaRegistrationStep.Registered);
    internal static readonly ArenaRegistrationStatusEvent LeftQueue = new(false, ArenaRegistrationStep.Unregistered);
    internal static ArenaFightPropositionEvent Offer() => new(0, KoliseoOffers.Segundos, []);
    internal static TextInformationEvent Sanction(long epochSeconds) =>
        new(TextInformationType.TextInformationError, 503, [epochSeconds.ToString(CultureInfo.InvariantCulture)]);
    // Client guide 140, text 1120362. Info messages 326/327 take different parameters.
    internal const int MinimumLevel = 20;
    internal static TextInformationEvent BelowMinimumLevel(string? teammate)
    {
        string level = MinimumLevel.ToString(CultureInfo.InvariantCulture);
        return teammate == null
            ? new(TextInformationType.TextInformationError, 326, [level])
            : new(TextInformationType.TextInformationError, 327, [teammate, level]);
    }

    internal static TextInformationEvent StillBanned(int minutes) =>
        new(TextInformationType.TextInformationError, 642, [minutes.ToString(CultureInfo.InvariantCulture)]);
}
