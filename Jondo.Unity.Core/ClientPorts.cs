namespace Jondo.Unity.Launcher
{
    /// <summary>Fixed loopback endpoints used by Dofus and its mods, before any public-port relay.</summary>
    public static class ClientPorts
    {
        public const int Game = 5555;
        public const int GameNode = 5556;
        public const int Chat = 6337;
        public const int Haapi = 8888;
        public const int Zaap = 15881;
        // Official destinations intercepted by JondoFix, not the local redirection targets.
        public const int OfficialGame = 5555;
        public const int OfficialGameTls = 443;
        public static string HaapiUrl => "http://127.0.0.1:" + Haapi;
        public static string ApiUrl => HaapiUrl + "/api/";
        public static string ConfigUrl => HaapiUrl + "/config/dofus3.json";
    }
}
