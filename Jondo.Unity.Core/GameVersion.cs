namespace Jondo.Unity.Launcher;

/// <summary>Where Ankama's CDN keeps a client: the game, the branch of its releases, and the build of the version.</summary>
public sealed record CdnSource(string Game, string Release, string? Build = null);

/// <summary>
/// A version of the game the emulator is built for: the protocol its server speaks, the clients that speak it and
/// what the launcher does with them.
/// </summary>
/// <remarks>
/// The server is one code base compiled once per protocol (see docs/protocol-targets.md), so each version has an
/// executable of its own. What differs between them is written here as data; nothing else asks which one it is.
/// </remarks>
public sealed record GameVersion(string Key, string Protocol, IReadOnlyList<string> Clients, bool UsesClientMods)
{
    /// <summary>The version everything is written and played on.</summary>
    public static GameVersion Stable { get; } = new("stable", "3.6.10.10", ["3.6.10.11", "3.6.10.10"], UsesClientMods: true)
    {
        ZaapsFromAnywhere = true,
    };

    /// <summary>The newer client, still being tried. Its client is pointed at the emulator by its own settings, and its mods come in its own folder.</summary>
    public static GameVersion Experimental { get; } = new("experimental", "3.8.2.5", ["3.8.2.5"], UsesClientMods: false)
    {
        FreeTravel = true,
        ZaapsFromAnywhere = true,
    };

    // Its TeleportRequest carries three teleporter types and which one is the source is not known (no client to
    // read), so a trip with no window open stays refused there.
    private static GameVersion November { get; } = new("november", "3.8.1.2", ["3.8.1.2"], UsesClientMods: false)
    {
        FreeTravel = true,
    };

    /// <summary>
    /// The Flash client of August 2012 (build 2.7.6), called 2.07 everywhere so that it is not taken for the last
    /// Flash ones, the 2.7x. Every server answers it on ports of its own, so it never needs one of its own nor
    /// closes the one open. Its client is not on Ankama's servers any more: the player points at the copy they have.
    /// </summary>
    public static GameVersion Flash { get; } = new("flash", "2.07", ["2.07"], UsesClientMods: false)
    {
        IsFlash = true,
        ReleasedIn = "August 2012",
    };

    /// <summary>
    /// Wakfu, another game of the same world: its client is Java, and every server answers it on a port of its own,
    /// with the accounts of the emulator and characters apart.
    /// </summary>
    public static GameVersion Wakfu { get; } = new("wakfu", "Wakfu 1.94.3", ["1.94.3"], UsesClientMods: false)
    {
        IsWakfu = true,
        Cdn = new CdnSource("wakfu", "main", "1.94.3.5490.345"),
        FolderPrefix = "Cliente Wakfu ",
    };

    /// <summary>The file a Wakfu client's folder is known by: its settings.</summary>
    public const string WakfuContent = "config.properties";

    public bool IsWakfu { get; init; }

    /// <summary>Any server plays it, on ports of its own: it neither needs one of its own nor closes the one open.</summary>
    public bool PlayedByAnyServer => IsFlash || IsWakfu;

    public CdnSource Cdn { get; init; } = new("dofus", "dofus3");

    /// <summary>What the folder of a downloaded client is called, before its number.</summary>
    public string FolderPrefix { get; init; } = "Cliente ";

    /// <summary>The file a Flash client's folder is known by: the game itself, which AIR runs.</summary>
    public const string FlashContent = "DofusInvoker.swf";

    /// <summary>A Flash (AIR) client, played through the server's 2.x frontend rather than its own protocol.</summary>
    public bool IsFlash { get; init; }

    /// <summary>When its client came out, shown beside its number; empty for the current ones.</summary>
    public string ReleasedIn { get; init; } = "";

    /// <summary>Its number as the launcher shows it: «2.07 (August 2012)».</summary>
    public string Title => ReleasedIn.Length > 0 ? $"{Client} ({ReleasedIn})" : Client;

    /// <summary>
    /// Zaap, zaapi, kart, prism and anomaly trips cost nothing. From 3.8 the client has no price for them anywhere:
    /// no zaap price request or answer, no cost in the wire destination nor in the client's own destination model,
    /// and its autopilot dropped the price cache the 3.6 one kept.
    /// </summary>
    public bool FreeTravel { get; init; }

    /// <summary>
    /// A known zaap may be travelled to with no teleporter open: the 3.6 map menu and the 3.8.2.5 autopilot send the
    /// TeleportRequest straight away, with the Unknown5 teleporter type as its source.
    /// </summary>
    public bool ZaapsFromAnywhere { get; init; }

    /// <summary>The ones the launcher offers, the usual one first.</summary>
    public static IReadOnlyList<GameVersion> Offered { get; } = [Stable, Experimental, Flash, Wakfu];

    /// <summary>The one this build speaks.</summary>
    public static GameVersion Compiled =>
#if JONDO_PROTOCOL_DECEMBER
        Experimental;
#elif JONDO_PROTOCOL_3_8_1_2
        November;
#else
        Stable;
#endif

    /// <summary>The client to download for it, the newest it supports.</summary>
    public string Client => Clients[0];

    /// <summary>The folder of its own that its server has inside the emulator's: «Experimental 3.8.2.5».</summary>
    public string Folder => char.ToUpperInvariant(Key[0]) + Key[1..] + " " + Client;

    /// <summary>The key of the launcher's preferences that says where its client is: each version has its own.</summary>
    public string ClientPreference => this == Stable ? "cliente" : "cliente-" + Client;

    public bool Supports(string? clientVersion) => clientVersion != null && Clients.Contains(clientVersion);

    /// <summary>The offered version with that key, or the usual one when it is none of them.</summary>
    public static GameVersion ByKey(string? key)
        => Offered.FirstOrDefault(v => v.Key.Equals(key?.Trim(), StringComparison.OrdinalIgnoreCase)) ?? Stable;

    /// <summary>The offered version whose server speaks that protocol; null when none does.</summary>
    public static GameVersion? ByProtocol(string? protocol) => Offered.FirstOrDefault(v => v.Protocol == protocol);

    /// <summary>The offered version a client of that number belongs to; null when none does.</summary>
    public static GameVersion? ByClient(string? clientVersion) => Offered.FirstOrDefault(v => v.Supports(clientVersion));
}
