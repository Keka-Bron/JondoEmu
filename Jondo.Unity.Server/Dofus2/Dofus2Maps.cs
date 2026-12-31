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
    /// build number) folder next to the emulator, else the one the launcher plays, wherever the player has it.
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
        return Launcher.ClientInstallation.Find(Launcher.GameVersion.Flash) is { } known && HasMaps(known.Root) ? known.Root : null;
    }

    // "Dofus 2.07" is where the launcher puts the client beside the server of an installation.
    private static readonly string[] ClientFolderNames = ["Dofus 2.07", "Cliente 2.07", "Client 2.07", "Cliente 2.7.6"];

    private static bool HasMaps(string folder) => File.Exists(Path.Combine(folder, "content", "maps", "maps0.d2p"));

    public static void Open(string clientFolder)
    {
        _store = new MapStore(clientFolder);
        _places = D2oFile.Open(Path.Combine(clientFolder, "data", "common", "MapPositions.d2o")).ReadAll().ToDictionary(
            p => Convert.ToInt64(p["id"]),
            p => new Place(Convert.ToInt32(p["posX"]), Convert.ToInt32(p["posY"]),
                Convert.ToBoolean(p.GetValueOrDefault("outdoor") ?? false), Convert.ToInt32(p.GetValueOrDefault("worldMap") ?? -1),
                (Convert.ToInt32(p.GetValueOrDefault("capabilities") ?? 0) & AllowAggression) != 0,
                (Convert.ToInt32(p.GetValueOrDefault("capabilities") ?? 0) & AllowHumanVendor) != 0,
                Convert.ToInt32(p.GetValueOrDefault("capabilities") ?? 0)));
        _at = _places.ToLookup(p => (p.Value.X, p.Value.Y), p => p.Key);
    }

    // ----- where a map is ------------------------------------------------------------------------------------

    /// <summary>The bit of a map position's capabilities that lets players assault each other there.</summary>
    private const int AllowAggression = 2;

    /// <summary>MapPositions capability: a character may leave its shop there.</summary>
    private const int AllowHumanVendor = 32;

    /// <summary>A map's coordinates and world map (-1 for interiors), from the client's MapPositions.d2o.</summary>
    public readonly record struct Place(int X, int Y, bool Outdoor, int World, bool Aggression = false, bool Merchants = false, int Capabilities = 0);

    private const int MainWorld = 1;

    /// <summary>Scenery maps have a handful of cells one can stand on; the smallest real room has more.</summary>
    private const int SceneryCells = 40;

    private static Dictionary<long, Place> _places = [];
    private static ILookup<(int X, int Y), long> _at = Array.Empty<long>().ToLookup(_ => (0, 0));

    public static Place? PlaceOf(long mapId) => _places.TryGetValue(mapId, out var place) ? place : null;

    /// <summary>One of the bits of the client's MapPosition.capabilities.</summary>
    public static bool Allows(long mapId, int capability) => PlaceOf(mapId) is { } place && (place.Capabilities & capability) != 0;

    /// <summary>Whether one may assault anybody there, by the client's own data.</summary>
    public static bool AllowsAggression(long mapId) => PlaceOf(mapId) is { Aggression: true };

    public static bool AllowsMerchants(long mapId) => PlaceOf(mapId) is { Merchants: true };

    private static int WalkableCells(long mapId) => Get(mapId)?.Cells.Count(c => c.Mov) ?? 0;

    internal static IEnumerable<long> InSubAreas(HashSet<int> subAreas) => _places.Keys.Where(m => subAreas.Contains(SubAreaOf(m)));

    /// <summary>The world map a map belongs to; an interior has the one of the streets of its subarea.</summary>
    internal static int WorldOf(long mapId)
    {
        if (PlaceOf(mapId) is { World: >= 0 } place) return place.World;
        int subArea = SubAreaOf(mapId);
        foreach (var (id, other) in _places)
            if (other is { Outdoor: true, World: >= 0 } && SubAreaOf(id) == subArea) return other.World;
        return MainWorld;
    }

    /// <summary>
    /// The map at some coordinates as seen from another map: the same world map first, then the main one, then the
    /// rest, and interiors last. Null when the client has no map there.
    /// </summary>
    public static long? MapAt(int x, int y, long from)
    {
        int world = WorldOf(from);
        return _at[(x, y)].Where(id => Exists(id) && !Dofus2Tutorial.Is(id))
            .Select(id => (Id: id, Place: _places[id], Cells: WalkableCells(id)))
            .Where(m => m.Cells > 0 && (m.Place.Outdoor || m.Cells >= SceneryCells))
            .OrderByDescending(m => m.Place is { Outdoor: true, World: >= 0 })
            .ThenByDescending(m => m.Place.World == world)
            .ThenByDescending(m => m.Place.World == MainWorld)
            .ThenByDescending(m => m.Cells).ThenBy(m => m.Id)
            .Select(m => (long?)m.Id).FirstOrDefault();
    }

    /// <summary>
    /// Whether a street map's neighbour is only scenery: the client's files link some edges to loose pieces of
    /// interiors with a few cells, which were never meant to be walked.
    /// </summary>
    public static bool IsScenery(long mapId, long neighbour) =>
        PlaceOf(mapId) is { Outdoor: true, World: >= 0 } && PlaceOf(neighbour) is { Outdoor: false, World: < 0 }
        && WalkableCells(neighbour) < SceneryCells;

    /// <summary>
    /// The street map a piece of scenery leads on to in the same direction, as between the parts of the Incarnam
    /// temple; null when there is nothing but scenery that way.
    /// </summary>
    public static long? BeyondScenery(long scenery, int dx, int dy)
    {
        var (top, bottom, left, right) = Neighbours(scenery);
        long next = dx > 0 ? right : dx < 0 ? left : dy > 0 ? bottom : top;
        return Exists(next) && PlaceOf(next) is { Outdoor: true, World: >= 0 } && !Dofus2Tutorial.Is(next) ? next : null;
    }

    /// <summary>The street map beside another on the same world map, by its coordinates.</summary>
    public static long? OutdoorNextTo(long mapId, int dx, int dy)
    {
        if (PlaceOf(mapId) is not { } here) return null;
        return _at[(here.X + dx, here.Y + dy)]
            .Where(id => _places[id] is { Outdoor: true } p && p.World == here.World && WalkableCells(id) >= SceneryCells && !Dofus2Tutorial.Is(id))
            .Order().Select(id => (long?)id).FirstOrDefault();
    }

    /// <summary>The map file itself, or null when the client has no such map.</summary>
    public static DlmMap? Map(long mapId) => Get(mapId);

    private static DlmMap? Get(long mapId) =>
        _store is not null && mapId is > 0 and <= uint.MaxValue && _store.Contains((uint)mapId) ? _store.GetMap((uint)mapId) : null;

    /// <summary>Every map of MapPositions.d2o the client has a file for.</summary>
    internal static IReadOnlyList<long> AllMaps() => _places.Keys.Where(Exists).Order().ToList();

    public static bool Exists(long mapId) => Get(mapId) is not null;

    public static int SubAreaOf(long mapId) => _store?.SubAreaOf(mapId) ?? 0;

    public static (long Top, long Bottom, long Left, long Right) Neighbours(long mapId) =>
        Get(mapId) is { } map
            ? (map.TopNeighbourId, map.BottomNeighbourId, map.LeftNeighbourId, map.RightNeighbourId)
            : (0, 0, 0, 0);

    /// <summary>A cell a character can stand on outside fights.</summary>
    public static bool IsWalkable(long mapId, int cellId) =>
        Get(mapId) is { } map && cellId is >= 0 and < 560 && map.Cells[cellId] is { Mov: true, NonWalkableDuringRP: false };

    /// <summary>The map's own cell lets sight through (a wall does not); a map not known hides nothing.</summary>
    public static bool LetsSightThrough(long mapId, int cellId) => Get(mapId)?.Cells[cellId].Los != false;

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

    /// <summary>
    /// Every cell of a walk told by its corners, as the client compresses it (MovementPath.compress): straight lines
    /// in the eight directions between one and the next. Null when nobody could walk it: a leg that is no straight
    /// line, or a cell past the first with no floor. The first cell is not looked at, a character may start anywhere.
    /// </summary>
    public static List<int>? WalkOf(long mapId, IReadOnlyList<int> corners)
    {
        if (Get(mapId) is not { } map || corners.Count == 0 || corners.Any(c => c is < 0 or >= 560)) return null;
        var walk = new List<int> { corners[0] };
        foreach (int corner in corners.Skip(1))
        {
            var (x, y) = Point(walk[^1]);
            var (toX, toY) = Point(corner);
            int dx = toX - x, dy = toY - y, steps = Math.Max(Math.Abs(dx), Math.Abs(dy));
            if (dx != 0 && dy != 0 && Math.Abs(dx) != Math.Abs(dy)) return null;
            for (int step = 1; step <= steps; step++)
            {
                int cell = CellAt(x + Math.Sign(dx) * step, y + Math.Sign(dy) * step);
                if (cell < 0 || !map.Cells[cell].Mov) return null;
                walk.Add(cell);
            }
        }
        return walk;
    }

    /// <summary>The cells one can walk to from a cell without cutting a corner.</summary>
    public static HashSet<int> Reachable(long mapId, int from)
    {
        var seen = new HashSet<int> { from };
        var queue = new Queue<int>(seen);
        while (queue.TryDequeue(out int cell))
        {
            var (x, y) = Point(cell);
            foreach (int next in new[] { CellAt(x + 1, y), CellAt(x - 1, y), CellAt(x, y + 1), CellAt(x, y - 1) })
                if (next >= 0 && IsWalkable(mapId, next) && seen.Add(next)) queue.Enqueue(next);
        }
        return seen;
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
