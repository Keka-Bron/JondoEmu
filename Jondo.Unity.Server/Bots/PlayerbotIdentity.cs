using System;

namespace Jondo.Unity.Server.Bots;

/// <summary>
/// A stable, player-like in-world character name, separate from the historical bot account login.
/// The affine shuffle scatters adjacent bot IDs across 25 initials and avoids obvious numbered swarms.
/// </summary>
internal static class PlayerbotIdentity
{
    private static readonly string[] Starts =
    [
        "Ael", "Bel", "Cal", "Dar", "Ely", "Fen", "Gal", "Hal", "Iri", "Jar",
        "Kel", "Lor", "Mel", "Ner", "Ori", "Pel", "Ral", "Sel", "Tal", "Uln",
        "Val", "Wel", "Xel", "Yra", "Zel"
    ];

    private static readonly string[] Middles =
    [
        "an", "ar", "el", "en", "er", "ia", "il", "in", "ir", "is",
        "la", "le", "li", "lo", "na", "ne", "or", "ra", "ri", "va"
    ];

    private static readonly string[] Ends =
    [
        "den", "dor", "len", "lin", "lor", "mar", "mir", "nis", "nor", "ran",
        "ren", "ria", "rin", "ron", "sar", "sel", "tar", "ven", "vin", "wyn"
    ];

    internal const int Maximum = 10_000;

    internal static string NameOf(int number)
    {
        if (number is < 1 or > Maximum + 64) throw new ArgumentOutOfRangeException(nameof(number));
        // Ephemeral dungeon-room companions intentionally live outside the roaming population's
        // 1..10,000 identity space. They still enter via normal character creation and must
        // therefore have valid, stable names instead of throwing during the login handshake.
        if (number > Maximum) return SimulatedPlayers.NameOf(number);
        // 2971 is coprime to 10,000, so every ordinary ID gets one different name.
        int n = (int)(((long)(number - 1) * 2971 + 6167) % Maximum);
        return Starts[n / 400] + Middles[n / 20 % 20] + Ends[n % 20];
    }

    /// <summary>Used only if a real player has already taken the preferred fantasy name.</summary>
    internal static string Alternative(int number, int suffix = 0)
        => NameOf(number) + "-" + (char)('a' + Math.Clamp(suffix, 0, 25));
}
