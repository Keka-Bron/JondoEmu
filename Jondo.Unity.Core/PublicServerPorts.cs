using System.Globalization;

namespace Jondo.Unity.Launcher;

/// <summary>Ports visible to the launcher after Docker publishing or NAT forwarding.</summary>
public sealed record PublicServerPorts
{
    public int Game { get; init; } = ServerPorts.Game;
    public int GameNode { get; init; } = ServerPorts.GameNode;
    public int Chat { get; init; } = ServerPorts.Chat;
    public int Haapi { get; init; } = ServerPorts.Haapi;
    public int Zaap { get; init; } = ServerPorts.Zaap;
    public static PublicServerPorts Default { get; } = new();

    public static int Parse(string? value, int defaultPort, string name)
    {
        if (string.IsNullOrWhiteSpace(value)) return defaultPort;
        if (!int.TryParse(value.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out int port)
            || port < 1 || port > 65535)
            throw new ArgumentException($"{name}: expected a port between 1 and 65535.");
        return port;
    }

    public void Validate()
    {
        foreach (var route in Routes(true))
            if (route.PublicPort < 1 || route.PublicPort > 65535)
                throw new ArgumentException($"Invalid public port: {route.PublicPort}.");
        if (Routes(true).Select(r => r.PublicPort).Distinct().Count() != 5)
            throw new ArgumentException("Each service needs a different public TCP port.");
    }

    public (int LocalPort, int PublicPort)[] Routes(bool includeChat)
        => includeChat
            ? [(ClientPorts.Game, Game), (ClientPorts.GameNode, GameNode), (ClientPorts.Chat, Chat),
                (ClientPorts.Haapi, Haapi), (ClientPorts.Zaap, Zaap)]
            : [(ClientPorts.Game, Game), (ClientPorts.GameNode, GameNode),
                (ClientPorts.Haapi, Haapi), (ClientPorts.Zaap, Zaap)];

    public Uri HaapiUri(string host) => new UriBuilder(Uri.UriSchemeHttp, host, Haapi).Uri;
}
