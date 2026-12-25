namespace Jondo.Unity.Launcher;

/// <summary>Internal server listeners. NAT and Docker mappings must not change these ports.</summary>
public static class ServerPorts
{
    public const int Game = 5555;
    public const int GameNode = 5556;
    public const int Chat = 6337;
    public const int Haapi = 8888;
    public const int Zaap = 15881;
    public const int Wakfu = 5558;
}
