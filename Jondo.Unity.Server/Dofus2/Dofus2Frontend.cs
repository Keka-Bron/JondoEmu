namespace Jondo.Unity.Server.Dofus2;

/// <summary>
/// Starts the Dofus 2.x (Flash client) frontend next to the 3.x one: a login port and a game
/// port with the 2.x protocol, sharing the accounts of the server. It needs the 2.07 client's
/// map files; without them it stays off and says why.
/// </summary>
public static class Dofus2Frontend
{
    public static bool Running { get; private set; }

    /// <summary>How often a server started before the client was installed looks for it again.</summary>
    internal static readonly TimeSpan LookAgainEvery = TimeSpan.FromSeconds(20);

    public static void Start(string? clientFolder = null)
    {
        var client = clientFolder ?? Dofus2Maps.FindClient();
        if (client is null)
        {
            // The launcher installs the 2.07 client while the server is already running, so a
            // missing client is waited for instead of leaving the 2.x ports shut until a restart.
            Dofus2Log.Info("frontend", "no Dofus 2.07 client found yet (set JONDO_FLASH_CLIENT to its folder): 2.x frontend waits for it");
            _ = Task.Run(WaitForClientAsync);
            return;
        }
        Open(client);
    }

    private static async Task WaitForClientAsync()
    {
        while (!Running)
        {
            await Task.Delay(LookAgainEvery);
            // A client still being unpacked can fail to open: it is tried again on the next round.
            if (Dofus2Maps.FindClient() is { } client && Open(client, quiet: _warned)) return;
        }
    }

    private static bool _warned;

    private static bool Open(string client, bool quiet = false)
    {
        try
        {
            Dofus2Maps.Open(client);
            Dofus2Spells.Open(client);
            Dofus2SpellRows.Register();
            Dofus2Monsters.Open(client);
            Dofus2Dungeons.Open();
            Dofus2Challenges.Open(client);
            Dofus2Items.Open(client);
            Dofus2Arena.Open(client);
            Dofus2Interactives.Open(client);
            Dofus2EstateData.Open(client);
            Dofus2JobData.Open(client);
            Dofus2Quests.Open(client);
            Dofus2Npcs.Open(client);
            Dofus2Shops.Open();
            Dofus2BidHouses.Open();
            Dofus2Social.Open(client);
            Dofus2Auth.Open(client);
            Dofus2Reports.Open(client);
            Dofus2Auth.Listener.Start();
            Dofus2Game.Listener.Start();
            if (!Running) _ = Program.ShutdownRequested.ContinueWith(_ => Dofus2StaffDesk.SayGoodbyeAsync(), TaskScheduler.Default);
            Running = true;
            Dofus2Log.Info("frontend", $"Dofus 2.07 frontend ready with the client at {client}");
            Dofus2Bots.Open();
        }
        catch (Exception ex)
        {
            if (!quiet) Dofus2Log.Warn("frontend", $"2.x frontend off: {ex.Message}");
            _warned = true;
        }
        return Running;
    }
}
