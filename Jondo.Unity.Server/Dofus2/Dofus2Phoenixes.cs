using System.Text.Json;
using Jondo.Dofus2.Protocol;
using Jondo.Unity.Launcher;

namespace Jondo.Unity.Server.Dofus2;

/// <summary>Where the phoenix statues stand (content/dofus2/phoenixes.json): souls go to the nearest one.</summary>
internal static class Dofus2Phoenixes
{
    private const uint PhoenixLayer = 3;
    private static readonly Lazy<IReadOnlyList<(long Map, int Cell)>> All = new(Read);

    private static IReadOnlyList<(long, int)> Read()
    {
        try
        {
            var root = JsonDocument.Parse(File.ReadAllText(Paths.ContentFile("dofus2/phoenixes.json"))).RootElement;
            return root.GetProperty("phoenixes").EnumerateArray()
                .Select(p => (p.GetProperty("map").GetInt64(), p.GetProperty("cell").GetInt32())).ToList();
        }
        catch (Exception ex)
        {
            Dofus2Log.Warn("souls", $"the phoenixes could not be read: {ex.Message}");
            return [];
        }
    }

    /// <summary>The atlas' phoenix layer, the only one the client takes from the server.</summary>
    public static AtlasPointInformationsMessage Points() => new()
    {
        Type = new AtlasPointsInformations
        {
            Type = PhoenixLayer,
            Coords = All.Value.Where(p => Dofus2Maps.PlaceOf(p.Map) is not null).Select(p => new MapCoordinatesExtended
            {
                MapId = (int)p.Map, SubAreaId = (uint)Math.Max(0, Dofus2Maps.SubAreaOf(p.Map)),
                WorldX = Dofus2Maps.PlaceOf(p.Map)!.Value.X, WorldY = Dofus2Maps.PlaceOf(p.Map)!.Value.Y,
            }).ToList(),
        },
    };

    /// <summary>The nearest one of the same world by the map's coordinates, and the cell beside it.</summary>
    public static (long Map, int Cell)? Nearest(long mapId)
    {
        if (Dofus2Maps.PlaceOf(mapId) is not { } here) return null;
        return All.Value.Select(p => (p.Map, p.Cell, Place: Dofus2Maps.PlaceOf(p.Map))).Where(p => p.Place is not null)
            .OrderBy(p => p.Place!.Value.World == here.World ? 0 : 1)
            .ThenBy(p => Math.Abs(p.Place!.Value.X - here.X) + Math.Abs(p.Place!.Value.Y - here.Y))
            .Select(p => ((long, int)?)(p.Map, Dofus2Maps.NearestWalkable(p.Map, p.Cell))).FirstOrDefault();
    }
}
