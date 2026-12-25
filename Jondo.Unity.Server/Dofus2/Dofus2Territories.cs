using Jondo.Dofus2.Data;

namespace Jondo.Unity.Server.Dofus2;

/// <summary>
/// What the client's maps and areas say about collectors and prisms: which maps take a collector, which territories
/// (subareas) can be conquered, and the villages, held by whoever holds the territory of their prism room.
/// </summary>
internal static class Dofus2Territories
{
    /// <summary>Bits of MapPositions' capabilities (MapPosition.as).</summary>
    private const int AggressionBit = 2, CollectorBit = 64;

    /// <summary>The cities are their side's own and Incarnam is nobody's.</summary>
    public const int BontaArea = 7, BrakmarArea = 11, IncarnamArea = 45;

    /// <summary>The villages with a "Prisma" room (SubAreas.d2o, by name): the village's area, the territory of its room.</summary>
    public static IReadOnlyDictionary<int, int> Villages { get; } =
        new Dictionary<int, int> { [13] = 63, [14] = 81, [20] = 122, [21] = 123, [22] = 121, [23] = 120, [47] = 477 };

    private static HashSet<long> _collectors = [];
    private static HashSet<long> _prisms = [];
    private static Dictionary<int, int> _areas = [];
    private static List<int> _conquerable = [];

    /// <summary>Every subarea, those of the cities included.</summary>
    public static IEnumerable<int> SubAreas => _areas.Keys;

    /// <summary>The territories a prism can hold, in the order of their ids.</summary>
    public static IReadOnlyList<int> Conquerable => _conquerable;

    public static bool TakesCollector(long mapId) => _collectors.Contains(mapId);

    /// <summary>Outdoors and where aggressions are allowed, or in a village's prism room.</summary>
    public static bool TakesPrism(long mapId) => _prisms.Contains(mapId);

    public static int AreaOf(int subArea) => _areas.GetValueOrDefault(subArea, -1);

    /// <summary>The side that holds a territory without a prism: its city's, or none.</summary>
    public static int CityOf(int subArea) => AreaOf(subArea) switch
    {
        BontaArea => Dofus2Alignment.Bonta, BrakmarArea => Dofus2Alignment.Brakmar, _ => Dofus2Alignment.Neutral,
    };

    public static int HolderOf(int subArea) => Dofus2GuildStore.PrismIn(subArea)?.Side ?? CityOf(subArea);

    /// <summary>What part of the territories a side holds, of the whole world or of one area, in percent.</summary>
    public static int BalanceOf(int side, int? area = null)
    {
        var all = _conquerable.Where(s => area is null || AreaOf(s) == area).ToList();
        return side == Dofus2Alignment.Neutral || all.Count == 0 ? 0 : 100 * all.Count(s => HolderOf(s) == side) / all.Count;
    }

    /// <summary>
    /// A village's heart opens to the side that holds more than half of the territories around it (those of its area).
    /// Any other territory is open to everybody.
    /// </summary>
    public static bool HeartOpensTo(int side, int subArea)
    {
        int area = AreaOf(subArea);
        if (Villages.GetValueOrDefault(area) != subArea) return true;
        var around = _conquerable.Where(s => AreaOf(s) == area && s != subArea).ToList();
        return around.Count == 0 || around.Count(s => HolderOf(s) == side) * 2 > around.Count;
    }

    public static void Open(string clientFolder)
    {
        if (_areas.Count > 0) return;
        IEnumerable<IReadOnlyDictionary<string, object?>> Rows(string file) =>
            D2oFile.Open(Path.Combine(clientFolder, "data", "common", file + ".d2o")).ReadAll().Select(r => (IReadOnlyDictionary<string, object?>)r);
        var areas = Rows("SubAreas").ToDictionary(r => Convert.ToInt32(r["id"]), r => Convert.ToInt32(r["areaId"]));
        var rooms = Villages.Values.ToHashSet();
        var conquerable = new HashSet<int>();
        foreach (var map in Rows("MapPositions"))
        {
            long id = Convert.ToInt64(map["id"]);
            int bits = Convert.ToInt32(map["capabilities"]), subArea = Convert.ToInt32(map["subAreaId"]);
            if ((bits & CollectorBit) != 0) _collectors.Add(id);
            if (!areas.TryGetValue(subArea, out int area) || area is BontaArea or BrakmarArea or IncarnamArea) continue;
            if (!rooms.Contains(subArea) && ((bits & AggressionBit) == 0 || !Convert.ToBoolean(map["outdoor"]))) continue;
            _prisms.Add(id);
            conquerable.Add(subArea);
        }
        _conquerable = [.. conquerable.Order()];
        _areas = areas;
    }
}
