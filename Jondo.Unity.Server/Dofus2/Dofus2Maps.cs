using Jondo.Dofus2.Data;

namespace Jondo.Unity.Server.Dofus2;

/// <summary>Map geometry of the 2.x world, read from the 2.07 client's own map files.</summary>
internal static class Dofus2Maps
{
    private static MapStore? _store;

    /// <summary>
    /// Where a new character appears: in the Incarnam temple (map -3,1, subarea "Temple"), in
    /// front of the statue.
    /// </summary>
    public static (long MapId, int CellId) Start { get; } = (81269763, 314);

    /// <summary>
    /// The 2.07 client folder: JONDO_FLASH_CLIENT, else a "Cliente 2.07" (or "Cliente 2.7.6", its
    /// build number) folder next to the emulator.
    /// </summary>
    public static string? FindClient()
    {
        var fromEnv = Environment.GetEnvironmentVariable("JONDO_FLASH_CLIENT");
        if (!string.IsNullOrWhiteSpace(fromEnv) && HasMaps(fromEnv)) return Path.GetFullPath(fromEnv);
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            foreach (var name in ClientFolderNames)
            {
                var candidate = Path.Combine(dir.FullName, name);
                if (HasMaps(candidate)) return candidate;
            }
        }
        return null;
    }

    // "Dofus 2.07" is where the launcher puts the client beside the server of an installation.
    private static readonly string[] ClientFolderNames = ["Dofus 2.07", "Cliente 2.07", "Client 2.07", "Cliente 2.7.6"];

    private static bool HasMaps(string folder) => File.Exists(Path.Combine(folder, "content", "maps", "maps0.d2p"));

    public static void Open(string clientFolder) => _store = new MapStore(clientFolder);

    /// <summary>The map file itself, or null when the client has no such map.</summary>
    public static DlmMap? Map(long mapId) => Get(mapId);

    private static DlmMap? Get(long mapId) =>
        _store is not null && mapId is > 0 and <= uint.MaxValue && _store.Contains((uint)mapId) ? _store.GetMap((uint)mapId) : null;

    public static bool Exists(long mapId) => Get(mapId) is not null;

    public static int SubAreaOf(long mapId) => Get(mapId)?.SubAreaId ?? 0;

    public static (long Top, long Bottom, long Left, long Right) Neighbours(long mapId) =>
        Get(mapId) is { } map
            ? (map.TopNeighbourId, map.BottomNeighbourId, map.LeftNeighbourId, map.RightNeighbourId)
            : (0, 0, 0, 0);

    /// <summary>A cell a character can stand on outside fights.</summary>
    public static bool IsWalkable(long mapId, int cellId) =>
        Get(mapId) is { } map && cellId is >= 0 and < 560 && map.Cells[cellId] is { Mov: true, NonWalkableDuringRP: false };

    /// <summary>A cell a fighter can stand on.</summary>
    public static bool IsWalkableInFight(long mapId, int cellId) =>
        Get(mapId) is { } map && cellId is >= 0 and < 560 && map.Cells[cellId] is { Mov: true, NonWalkableDuringFight: false };

    /// <summary>The placement cells the map itself draws: red for the challengers, blue for the defenders.</summary>
    public static (List<int> Red, List<int> Blue) PlacementCells(long mapId) =>
        Get(mapId) is { } map
            ? (map.Cells.Where(c => c.Red).Select(c => c.CellId).ToList(), map.Cells.Where(c => c.Blue).Select(c => c.CellId).ToList())
            : ([], []);

    /// <summary>A cell that leads to another map.</summary>
    public static bool IsMapChange(long mapId, int cellId) =>
        Get(mapId) is { } map && cellId is >= 0 and < 560 && map.Cells[cellId].MapChangeData != 0;

    /// <summary>
    /// A cell's coordinates as the client's MapPoint has them: x grows down-right and y up-right, so the four
    /// neighbours a fighter can step to are (x±1, y) and (x, y±1).
    /// </summary>
    public static (int X, int Y) Point(int cellId)
    {
        int row = cellId / 28, rest = cellId % 28;
        return rest < 14 ? (row + rest, -row + rest) : (row + 1 + rest - 14, -row + rest - 14);
    }

    /// <summary>The cell at MapPoint coordinates, or -1 off the map.</summary>
    public static int CellAt(int x, int y)
    {
        int twiceRow = x - y;
        if (twiceRow < 0) return -1;
        int row = twiceRow >> 1, column = y + row;
        if (column is < 0 or >= 14 || row >= 20) return -1;
        return row * 28 + ((twiceRow & 1) == 1 ? 14 : 0) + column;
    }

    public static int Distance(int a, int b)
    {
        var (ax, ay) = Point(a);
        var (bx, by) = Point(b);
        return Math.Abs(ax - bx) + Math.Abs(ay - by);
    }

    /// <summary>The direction from one cell to the next, as the client numbers them (0 right ... 7 up-right).</summary>
    public static int Direction(int from, int to)
    {
        var (ax, ay) = Point(from);
        var (bx, by) = Point(to);
        return (Math.Sign(bx - ax), Math.Sign(by - ay)) switch
        {
            (1, 1) => 0, (1, 0) => 1, (1, -1) => 2, (0, -1) => 3,
            (-1, -1) => 4, (-1, 0) => 5, (-1, 1) => 6, _ => 7,
        };
    }

    /// <summary>The walkable cell closest to <paramref name="cellId"/> on the 14 x 40 grid.</summary>
    public static int NearestWalkable(long mapId, int cellId)
    {
        if (Get(mapId) is not { } map) return Math.Clamp(cellId, 0, 559);
        var (x0, y0) = DlmMap.CellCoords(Math.Clamp(cellId, 0, 559));
        int best = -1, bestDistance = int.MaxValue;
        for (int cell = 0; cell < 560; cell++)
        {
            if (map.Cells[cell] is not { Mov: true, NonWalkableDuringRP: false }) continue;
            var (x, y) = DlmMap.CellCoords(cell);
            int distance = Math.Abs(x - x0) * 2 + Math.Abs(y - y0);
            if (distance < bestDistance) (best, bestDistance) = (cell, distance);
        }
        return best < 0 ? cellId : best;
    }
}
