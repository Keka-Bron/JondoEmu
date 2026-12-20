using Jondo.Dofus2.Data;

namespace Jondo.Unity.Server.Dofus2;

/// <summary>Map geometry of the 2.x world, read from the 2.07 client's own map files.</summary>
internal static class Dofus2Maps
{
    private static MapStore? _store;

    /// <summary>
    /// Where a new character appears: the way out of the Incarnam temple (map 1,3), an open
    /// map with neighbours on every side.
    /// </summary>
    public static (long MapId, int CellId) Start { get; } = (80216580, 300);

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

    private static readonly string[] ClientFolderNames = ["Cliente 2.07", "Client 2.07", "Cliente 2.7.6"];

    private static bool HasMaps(string folder) => File.Exists(Path.Combine(folder, "content", "maps", "maps0.d2p"));

    public static void Open(string clientFolder) => _store = new MapStore(clientFolder);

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
