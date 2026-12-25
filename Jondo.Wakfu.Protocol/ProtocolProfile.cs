using System.Collections.Concurrent;
using System.Text.Json;

namespace Jondo.Wakfu.Protocol;

/// <summary>What one client version calls each of our messages: name to opcode, both ways.</summary>
public sealed class ProtocolProfile
{
    private static readonly ConcurrentDictionary<string, ProtocolProfile> Loaded = new();
    private readonly Dictionary<string, int> _toClient;
    private readonly Dictionary<string, int> _toServer;
    private readonly Dictionary<int, string> _named;

    private ProtocolProfile(ProfileFile file)
    {
        Version = file.Version;
        _toClient = file.ToClient.ToDictionary(row => row.Key, row => row.Value.Opcode);
        _toServer = file.ToServer.ToDictionary(row => row.Key, row => row.Value.Opcode);
        _named = _toServer.ToDictionary(row => row.Value, row => row.Key);
    }

    public string Version { get; }

    public IReadOnlyDictionary<string, int> ToClient => _toClient;

    public IReadOnlyDictionary<string, int> ToServer => _toServer;

    public static ProtocolProfile For(string version) => Loaded.GetOrAdd(version, Read);

    public int OpcodeOf(IToClient message) =>
        _toClient.TryGetValue(message.GetType().Name, out int opcode)
            ? opcode
            : throw new InvalidOperationException($"{message.GetType().Name} has no opcode in {Version}");

    /// <summary>The name of a message a client sent, or null for one nobody has named yet.</summary>
    public string? NameOf(int opcode) => _named.GetValueOrDefault(opcode);

    private static ProtocolProfile Read(string version)
    {
        using Stream stream = typeof(ProtocolProfile).Assembly.GetManifestResourceStream(version + ".json")
            ?? throw new NotSupportedException($"Wakfu {version} has no protocol profile");
        JsonSerializerOptions options = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };
        return new ProtocolProfile(JsonSerializer.Deserialize<ProfileFile>(stream, options)!);
    }

    private sealed record ProfileFile(
        string Version, Dictionary<string, ProfileRow> ToClient, Dictionary<string, ProfileRow> ToServer);

    private sealed record ProfileRow(int Opcode, string Class);
}
