using System.Text.Json;

namespace Jondo.Wakfu.Server.Data;

/// <summary>From which sides the client has a drawing of each kind of ours that is not drawn from them all: whoever faces another one is not seen.</summary>
public static class DrawnSides
{
    public const string File = "drawn_sides.json";

    /// <summary>The sides of each kind, as the numbers of the directions one after another; without the file nobody is there.</summary>
    public static IReadOnlyDictionary<int, string> Load(string contentFolder) =>
        Path.Combine(contentFolder, File) is var file && System.IO.File.Exists(file) ? Read(System.IO.File.ReadAllText(file)) : new Dictionary<int, string>();

    internal static IReadOnlyDictionary<int, string> Read(string json) =>
        JsonSerializer.Deserialize<Dictionary<string, int[]>>(json)!.SelectMany(each => each.Value.Select(kind => (kind, each.Key))).ToDictionary(each => each.kind, each => each.Key);
}
