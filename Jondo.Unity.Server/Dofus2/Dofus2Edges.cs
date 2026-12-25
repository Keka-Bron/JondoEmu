using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Jondo.Unity.Launcher;
using Jondo.Unity.Server.Managers;

namespace Jondo.Unity.Server.Dofus2;

/// <summary>
/// The borders whose neighbour in the client's map file is a map that does not exist, or a loose piece of scenery
/// that says nothing about what lies behind it: "edges" of content/dofus2/teleporters.json gives the real map on
/// that side and, when the border opposite is not where one arrives, the cell of arrival.
/// </summary>
internal static class Dofus2Edges
{
    internal readonly record struct Edge(long ToMap, int? ToCell);

    private static readonly Lazy<IReadOnlyDictionary<(long Map, long Neighbour), Edge>> Loaded = new(Load);

    internal static IReadOnlyDictionary<(long Map, long Neighbour), Edge> All => Loaded.Value;

    /// <summary>Where that border really leads, or null when the client's own neighbour stands.</summary>
    public static Edge? Of(long map, long neighbour) => All.TryGetValue((map, neighbour), out var edge) ? edge : null;

    private static Dictionary<(long, long), Edge> Load()
    {
        try
        {
            var root = JsonDocument.Parse(File.ReadAllText(Paths.ContentFile("dofus2/teleporters.json"))).RootElement;
            return root.GetProperty("edges").EnumerateArray().ToDictionary(
                e => (e.GetProperty("map").GetInt64(), e.GetProperty("neighbour").GetInt64()),
                e => new Edge(e.GetProperty("toMap").GetInt64(), e.TryGetProperty("toCell", out var cell) ? cell.GetInt32() : null));
        }
        catch (Exception ex)
        {
            Dofus2Log.Warn("Edges", $"the borders could not be read: {ex.Message}");
            return [];
        }
    }
}
