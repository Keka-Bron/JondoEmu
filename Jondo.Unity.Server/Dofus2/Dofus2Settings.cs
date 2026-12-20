namespace Jondo.Unity.Server.Dofus2;

/// <summary>Fixed settings of the 2.x (Flash client) frontend.</summary>
internal static class Dofus2Settings
{
    /// <summary>The login port the 2.07 client reads from its config.xml (connection.port).</summary>
    public static int AuthPort { get; set; } = 444;

    /// <summary>The game port announced in SelectedServerDataMessage.</summary>
    public static int GamePort { get; set; } = 5557;

    /// <summary>Protocol build of the 2.07 client (build 2.7.6.62571, August 2012) (com.ankamagames.dofus.network.Metadata).</summary>
    public const uint ProtocolBuild = 1463;

    /// <summary>Server id shown in the 2.07 server list; it must exist in the client's Servers.d2o.</summary>
    public static uint ServerId { get; set; } = 1;

    /// <summary>
    /// Characters made in the 2.07 client are stored under this server id, apart from the 3.x
    /// ones: the 2012 world (maps, items, spells) is not the one of the Unity clients.
    /// </summary>
    public const int CharacterServerId = 2706;

    /// <summary>Breeds 1 to 14 (Feca to Zobal) exist in 2.07; the client tests bit (breed - 1).</summary>
    public const uint BreedMask = (1u << 14) - 1;

    public const int MaxCharacters = 5;
}
