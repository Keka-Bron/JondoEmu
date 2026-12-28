using System.Net;
using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Server.World;

namespace Jondo.Wakfu.Server;

public sealed record WakfuSettings
{
    /// <summary>Only enable with a launcher pointing both store URLs to an isolated local catalog.</summary>
    public bool PreviewShop { get; init; }
    public Shop.ShopWallet? Store { get; init; }

    /// <summary>One port for both halves: the client leaves the login and comes back to the same place for the world.</summary>
    public int Port { get; init; } = 5558;

    /// <summary>Which address of the machine it listens on; only the machine itself unless told otherwise.</summary>
    public IPAddress Address { get; init; } = IPAddress.Loopback;

    public string ClientVersion { get; init; } = "1.94.3";

    /// <summary>The selection screen looks up its tile and both background sizes by this number.
    /// The 1.94.3 client ships the full set for 9. The name and endpoint are still supplied locally.</summary>
    public int ServerId { get; init; } = 9;

    public string ServerName { get; init; } = "Jondo";

    public Community Community { get; init; } = Community.International;

    /// <summary>Where what the client does not know is written: the places of the monsters and what the NPCs answer.</summary>
    public string ContentFolder { get; init; } = Path.Combine(AppContext.BaseDirectory, "wakfu");

    /// <summary>What the operator changes, as it stands each time it is asked for.</summary>
    public Func<WakfuRules> Rules { get; init; } = () => new WakfuRules();

    /// <summary>Where a new character opens its eyes: the Celestial Island, which teaches how to play.</summary>
    public Place Start { get; init; } = new(1385, 27, 1, 1);

    /// <summary>Ours: where one that wants no lessons does, at the start of the Astrub prologue.</summary>
    public Place StartWithoutTutorial { get; init; } = new(895, 0, 0, 0);
}
