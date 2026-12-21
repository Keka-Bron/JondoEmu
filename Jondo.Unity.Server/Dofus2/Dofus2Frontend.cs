namespace Jondo.Unity.Server.Dofus2;

/// <summary>
/// Starts the Dofus 2.x (Flash client) frontend next to the 3.x one: a login port and a game
/// port with the 2.x protocol, sharing the accounts of the server. It needs the 2.07 client's
/// map files; without them it stays off and says why.
/// </summary>
public static class Dofus2Frontend
{
    public static bool Running { get; private set; }

    public static void Start(string? clientFolder = null)
    {
        var client = clientFolder ?? Dofus2Maps.FindClient();
        if (client is null)
        {
            Dofus2Log.Info("frontend", "no Dofus 2.07 client found (set JONDO_FLASH_CLIENT to its folder): 2.x frontend off");
            return;
        }
        try
        {
            Dofus2Maps.Open(client);
            Dofus2Spells.Open(client);
            Dofus2SpellRows.Register();
            Dofus2Monsters.Open(client);
            Dofus2Dungeons.Open();
            Dofus2Items.Open(client);
            Dofus2Arena.Open(client);
            Dofus2Interactives.Open(client);
            Dofus2Quests.Open(client);
            Dofus2Npcs.Open(client);
            Dofus2Shops.Open();
            Dofus2Auth.Listener.Start();
            Dofus2Game.Listener.Start();
            Running = true;
            Dofus2Log.Info("frontend", $"Dofus 2.07 frontend ready with the client at {client}");
        }
        catch (Exception ex)
        {
            Dofus2Log.Warn("frontend", $"2.x frontend off: {ex.Message}");
        }
    }
}
