using System.Text.Json;

namespace Jondo.Wakfu.Server.Data;

/// <summary>From which sides the client has a drawing of each kind of ours that is not drawn from them all: whoever faces another one is not seen.</summary>
public static class DrawnSides
{
    public const string File = "drawn_sides.json";

    /// <summary>The four ways that somebody looks in the world and in a fight.</summary>
    public const string Ways = "1357";

    /// <summary>Those of the four from which a kind can be seen; what has no drawing at all is not seen from any, and may look where it likes.</summary>
    public static string WaysOf(IReadOnlyDictionary<int, string> sides, int kind) =>
        sides.GetValueOrDefault(kind) is { } drawn && string.Concat(Ways.Where(drawn.Contains)) is { Length: > 0 } some ? some : Ways;

    /// <summary>The way somebody looks who would look another one: that one when it can be seen from it, or the one beside it.</summary>
    public static int Nearest(string ways, int wanted) =>
        new[] { wanted, (wanted + 2) % 8, (wanted + 6) % 8 }.Where(way => ways.Contains((char)('0' + way))).DefaultIfEmpty(ways[0] - '0').First();

    /// <summary>The sides of each kind, as the numbers of the directions one after another; without the file nobody is there.</summary>
    public static IReadOnlyDictionary<int, string> Load(string contentFolder) =>
        Path.Combine(contentFolder, File) is var file && System.IO.File.Exists(file) ? Read(System.IO.File.ReadAllText(file)) : new Dictionary<int, string>();

    internal static IReadOnlyDictionary<int, string> Read(string json) =>
        JsonSerializer.Deserialize<Dictionary<string, int[]>>(json)!.SelectMany(each => each.Value.Select(kind => (kind, each.Key))).ToDictionary(each => each.kind, each => each.Key);
}
