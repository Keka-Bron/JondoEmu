using System.Text.Json;
using Jondo.Unity.Launcher;

namespace Jondo.Unity.Server.Mods;

/// <summary>
/// The games a mod is for, as the <c>games</c> of its manifest names them: <c>dofus-3.6</c>, <c>dofus-3.8</c>, <c>dofus-2.07</c>, <c>wakfu</c>,
/// and <c>dofus</c> for both versions of Unity. One that says none, or none that is known here, is for those two: all there were before it could be said.
/// </summary>
internal static class ModGames
{
    private const string Unity = "dofus";

    internal static string NameOf(GameVersion game) => game.IsWakfu ? "wakfu" : Unity + "-" + string.Join('.', game.Client.Split('.').Take(2));

    /// <summary>What a manifest says: one name or several. Null when it says nothing.</summary>
    internal static string[]? Read(JsonElement manifest) => manifest.ValueKind != JsonValueKind.Object || !manifest.TryGetProperty("games", out var games) ? null
        : games.ValueKind switch
        {
            JsonValueKind.String => [games.GetString()!.Trim()],
            JsonValueKind.Array => [.. games.EnumerateArray().Where(each => each.ValueKind == JsonValueKind.String).Select(each => each.GetString()!.Trim())],
            _ => null,
        };

    /// <summary>What the manifest beside a client DLL says (<c>Name.manifest.json</c>).</summary>
    internal static string[]? OfClientFile(string dll)
    {
        try
        {
            string manifest = Path.ChangeExtension(dll, ".manifest.json");
            if (!File.Exists(manifest)) return null;
            using var document = JsonDocument.Parse(File.ReadAllBytes(manifest));
            return Read(document.RootElement);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { return null; }
    }

    internal static bool IsFor(string[]? games, GameVersion game)
    {
        var known = games?.Where(name => Names.Contains(name)).ToArray();
        return known is not { Length: > 0 } ? !game.PlayedByAnyServer
            : known.Contains(NameOf(game), StringComparer.OrdinalIgnoreCase) || !game.PlayedByAnyServer && known.Contains(Unity, StringComparer.OrdinalIgnoreCase);
    }

    private static readonly HashSet<string> Names = new([Unity, .. GameVersion.Offered.Select(NameOf)], StringComparer.OrdinalIgnoreCase);

    /// <summary>Whether a mod in the folder of a server is listed under a game. One that is for none of those the server plays stays with its Dofus: it is on or off all the same.</summary>
    /// <param name="server">The version that the server is built for.</param>
    internal static bool IsListed(string[]? games, GameVersion game, GameVersion server) => IsFor(games, game)
        || game == server && !IsFor(games, server) && !GameVersion.Offered.Any(each => each.PlayedByAnyServer && IsFor(games, each));
}
