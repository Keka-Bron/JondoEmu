using Jondo.Wakfu.Protocol.Wire;

namespace Jondo.Wakfu.Protocol.Messages;

public enum Community
{
    French = 0,
    British = 1,
    International = 2,
    German = 3,
    Spanish = 4,
    Russian = 5,
    Portuguese = 6,
}

public enum ServerPopulation
{
    Unknown = 0,
    Low = 1,
    Medium = 2,
    High = 3,
}

public enum ServerKind
{
    Classical = 0,
    Beta = 1,
    Demo = 2,
    NeoServer = 3,
    Custom = 4,
}

/// <summary>Settings of a world the client reads by number.</summary>
public enum WorldProperty
{
    CalendarDelta = 2,
    CalendarTimezone = 3,
    ServerLanguage = 5,
    Ssl = 6,
    ShopEnabled = 15,
    FreeCharacterSlots = 16,
    BetaCheck = 20,
    DefaultLevel = 30,
    LevelCap = 31,
    CommunityCheck = 208,
}

/// <summary>A row of the server choice: its name, where it listens and how full it is.</summary>
public sealed record GameServer(int Id, string Name, Community Community, string Host, IReadOnlyList<int> Ports)
{
    /// <summary>The number of the picture on its tile, among those the client has; the one behind it goes by the server's own number.</summary>
    public int Picture { get; init; }

    public ServerPopulation Population { get; init; } = ServerPopulation.Low;

    public ServerKind Kind { get; init; } = ServerKind.Classical;

    public void Write(WireWriter writer)
    {
        // No parent server, no names by language and no second community.
        writer.Int(Id).Bool(false).ShortText(Name).Byte(0).Int((int)Community).Bool(false);
        writer.LongText(Host).Int(Ports.Count);
        foreach (int port in Ports)
            writer.Int(port);
        writer.Bool(false).Int((int)Population).Byte((int)Kind).Int(Picture).Byte(0);
    }
}

/// <summary>What the client checks before it lets a server be chosen: its version and its settings.</summary>
public sealed record WorldInfo(int ServerId, byte[] Version, IReadOnlyDictionary<WorldProperty, string> Properties)
{
    public bool Locked { get; init; }

    public void Write(WireWriter writer)
    {
        WireWriter properties = new WireWriter().Int(Properties.Count);
        foreach ((WorldProperty property, string value) in Properties)
            properties.Short((int)property).LongText(value);
        writer.Int(ServerId).Block(Version).Block(properties.ToArray()).Bool(Locked);
    }
}

public sealed record ServerList(IReadOnlyList<GameServer> Servers, IReadOnlyList<WorldInfo> Worlds) : IToClient
{
    public void Write(WireWriter writer)
    {
        writer.Int(Servers.Count);
        foreach (GameServer server in Servers)
            server.Write(writer);
        writer.Int(Worlds.Count);
        foreach (WorldInfo world in Worlds)
            world.Write(writer);
        writer.Byte(0);
    }
}

/// <summary>How many characters the account has on each server.</summary>
public sealed record CharacterCounts(IReadOnlyDictionary<int, int> ByServer) : IToClient
{
    public void Write(WireWriter writer)
    {
        writer.Byte(ByServer.Count);
        foreach ((int server, int count) in ByServer)
            writer.Int(server).Short(count);
    }
}
