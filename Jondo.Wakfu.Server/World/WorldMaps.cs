using System.Collections.Concurrent;
using System.IO.Compression;
using Jondo.Wakfu.Protocol.Messages;

namespace Jondo.Wakfu.Server.World;

/// <summary>A place to stand: a world (the client calls it an instance), a cell and how high it is.</summary>
public readonly record struct Place(long World, int X, int Y, short Altitude)
{
    /// <summary>Some worlds are made anew for each party or each owner; 0 is the one of everybody.</summary>
    public long Copy { get; init; }

    /// <summary>Whether two could meet: the same world, and the same copy of it.</summary>
    public bool IsWith(Place other) => (World, Copy) == (other.World, other.Copy);

    /// <summary>A cell written as the client does, <c>{x,y,z}</c>, and its world; null when it is not one.</summary>
    public static Place? Read(IReadOnlyList<string> values)
    {
        if (values.Count < 2 || !int.TryParse(values[1], out int world))
            return null;
        int[] cell = [.. values[0].Trim('{', '}', ' ').Split(',').Select(each => int.TryParse(each, out int number) ? number : 0)];
        return cell.Length == 3 ? new Place(world, cell[0], cell[1], (short)cell[2]) : null;
    }
}

/// <summary>The ground of every world, read from the client's own archives as it is needed.</summary>
public sealed class WorldMaps(string clientFolder)
{
    private readonly string _folder = Path.Combine(clientFolder, "contents", "maps", "tplg");
    private readonly ConcurrentDictionary<long, IReadOnlyDictionary<(int, int), MapBlock>> _worlds = new();

    /// <summary>The ground of the worlds that their owners make; null for those of the client's maps.</summary>
    public Func<long, int, int, IEnumerable<Ground>?> Made { get; set; } = (_, _, _) => null;

    /// <summary>The worlds that the client can enter; null where its folder has no list of them.</summary>
    private readonly Lazy<IReadOnlyDictionary<long, Data.ListedWorld>?> _listed = new(() => File.Exists(Path.Combine(clientFolder, "contents", "maps", "data.jar"))
        ? Data.Territory.Listed(clientFolder) : null);

    /// <summary>Whether players can be in a world: the client has its maps and, in its list, the world itself.</summary>
    public bool Exists(long world) => File.Exists(ArchiveOf(world)) && _listed.Value?.ContainsKey(world) != false;

    /// <summary>Whether a world is a field of the battles: the client stays black in it when it has been told of no battle there.</summary>
    public bool IsField(long world) => _listed.Value?.GetValueOrDefault(world)?.IsField == true;

    /// <summary>Every floor of a cell; none where the world has nothing.</summary>
    public IEnumerable<Ground> At(long world, int x, int y) =>
        Made(world, x, y) ?? (BlocksOf(world).TryGetValue((SquareOf(x), SquareOf(y)), out MapBlock? block)
            ? block.At(x, y)
            : []);

    /// <summary>What there is to see in a cell, also where nobody can go.</summary>
    public IEnumerable<Ground> SeenAt(long world, int x, int y) =>
        Made(world, x, y) ?? (BlocksOf(world).TryGetValue((SquareOf(x), SquareOf(y)), out MapBlock? block)
            ? block.SeenAt(x, y)
            : []);

    public (int X, int Y) MiddleOf(long world)
    {
        IReadOnlyDictionary<(int, int), MapBlock> blocks = BlocksOf(world);
        return blocks.Count == 0 ? (0, 0) : ((int)blocks.Values.Average(block => block.X), (int)blocks.Values.Average(block => block.Y));
    }

    public bool CanStand(Place place) =>
        At(place.World, place.X, place.Y).Any(ground => ground.Walkable && ground.Altitude == place.Altitude);

    /// <summary>How much somebody climbs or drops in a step.</summary>
    private const int Climb = 2;

    /// <summary>The places one step away, along the four straight ways. Nobody goes into the water from the land.</summary>
    public IEnumerable<(Step Step, Place Place)> Steps(Place from)
    {
        Ground[] here = [.. At(from.World, from.X, from.Y)];
        int own = Array.FindIndex(here, ground => ground.Walkable && ground.Altitude == from.Altitude);
        for (byte way = 1; way < 8; way += 2)
        {
            (int dx, int dy) = new Step(way, 0).Way;
            Ground[] there = [.. At(from.World, from.X + dx, from.Y + dy)];
            foreach (Ground ground in there)
                if (ground.Walkable && Math.Abs(ground.Altitude - from.Altitude) <= Climb
                    && (own < 0 || (here[own].IsWater || !ground.IsWater) && Ground.IsStep(here, here[own], there, ground) && Ground.AreJoined(here[own], ground)))
                {
                    yield return (new Step(way, (sbyte)(ground.Altitude - from.Altitude)),
                        @from with { X = from.X + dx, Y = from.Y + dy, Altitude = ground.Altitude });
                    break;
                }
        }
    }

    /// <summary>Where players come into a world from others, or from elsewhere in it.</summary>
    public Func<long, IEnumerable<Place>> Arrivals { get; set; } = _ => [];

    /// <summary>The pieces of ground that nobody can walk to from where players come in: all the floors of each, by any of them.</summary>
    private readonly ConcurrentDictionary<long, IReadOnlyDictionary<Place, IReadOnlyList<Place>>> _apart = new();

    /// <summary>Ours: a piece with fewer floors is no room that a story may take somebody to, but the top of a wall or what is under a stair.</summary>
    private const int Room = 17;

    /// <summary>Whether players can walk to a place, or swim to it, from where they come into its world.</summary>
    public bool IsReached(Place place) => !ApartIn(place.World).ContainsKey(place with { Copy = 0 });

    /// <summary>Whether a place is of a piece of ground that is too small to be anywhere, and that nobody gets to.</summary>
    public bool IsNook(Place place) => ApartIn(place.World).TryGetValue(place with { Copy = 0 }, out IReadOnlyList<Place>? piece) && piece.Count < Room;

    /// <summary>Whether two places are of the same piece of ground, of those that nobody gets to.</summary>
    public bool AreTogether(Place one, Place other) => ApartIn(one.World).TryGetValue(one with { Copy = 0 }, out IReadOnlyList<Place>? piece)
        && ApartIn(other.World).TryGetValue(other with { Copy = 0 }, out IReadOnlyList<Place>? same) && piece == same;

    /// <summary>Whether the maps let monsters stand there.</summary>
    public bool IsForMonsters(Place place) =>
        At(place.World, place.X, place.Y).Any(ground => ground.Walkable && ground.Altitude == place.Altitude && ground.IsForMonsters);

    /// <summary>Whether it is a place in the water, where somebody could only swim.</summary>
    public bool IsWater(Place place) =>
        At(place.World, place.X, place.Y).Any(ground => ground.Walkable && ground.Altitude == place.Altitude && ground.IsWater);

    /// <summary>Whether the maps let something grow there, on dry land.</summary>
    public bool IsForResources(Place place) =>
        At(place.World, place.X, place.Y).Any(ground => ground.Walkable && ground.Altitude == place.Altitude && ground is { IsForResources: true, IsWater: false });

    private IReadOnlyDictionary<Place, IReadOnlyList<Place>> ApartIn(long world) => _apart.GetOrAdd(world, FindApart);

    private Dictionary<Place, IReadOnlyList<Place>> FindApart(long world)
    {
        Dictionary<(int X, int Y), Ground[]> floors = [];
        foreach (MapBlock block in BlocksOf(world).Values)
            for (int x = block.X; x < block.X + MapBlock.Side; x++)
                for (int y = block.Y; y < block.Y + MapBlock.Side; y++)
                    if (block.At(x, y).ToArray() is { Length: > 0 } some)
                        floors[(x, y)] = some;

        Dictionary<Place, List<Place>> pieces = [];
        foreach (var ((x, y), some) in floors)
            foreach (Ground first in some.Where(ground => ground.Walkable))
            {
                List<Place> piece = [new Place(world, x, y, first.Altitude)];
                if (!pieces.TryAdd(piece[0], piece))
                    continue;
                for (int at = 0; at < piece.Count; at++)
                {
                    Place place = piece[at];
                    Ground[] here = floors[(place.X, place.Y)];
                    Ground from = here.First(ground => ground.Walkable && ground.Altitude == place.Altitude);
                    foreach (var (dx, dy) in new[] { (1, 0), (-1, 0), (0, 1), (0, -1) })
                        if (floors.TryGetValue((place.X + dx, place.Y + dy), out Ground[]? there))
                            foreach (Ground to in there)
                                if (Ground.IsStep(here, from, there, to) && Ground.AreJoined(from, to)
                                    && new Place(world, place.X + dx, place.Y + dy, to.Altitude) is var next && pieces.TryAdd(next, piece))
                                    piece.Add(next);
                }
            }

        const int beside = 3;                            // what brings players may itself be where nobody stands
        HashSet<List<Place>> reached = [];
        foreach (Place arrival in Arrivals(world))
            if (pieces.TryGetValue(arrival with { Copy = 0 }, out List<Place>? own))
                reached.Add(own);
            else if (Around(arrival, beside).Select(pieces.GetValueOrDefault).OfType<List<Place>>().MaxBy(piece => piece.Count) is { } near)
                reached.Add(near);
        if (reached.Count == 0)                          // nobody says where they come in: any room may be the one
            reached.UnionWith(pieces.Values.Where(piece => piece.Count >= Room));
        return pieces.Where(each => !reached.Contains(each.Value)).ToDictionary(each => each.Key, each => (IReadOnlyList<Place>)each.Value);
    }

    private IEnumerable<Place> Around(Place middle, int reach)
    {
        for (int x = middle.X - reach; x <= middle.X + reach; x++)
            for (int y = middle.Y - reach; y <= middle.Y + reach; y++)
                foreach (Ground ground in At(middle.World, x, y))
                    if (ground.Walkable)
                        yield return new Place(middle.World, x, y, ground.Altitude);
    }

    /// <summary>The nearest place somebody can stand on around a cell, or null in a world without any.</summary>
    /// <param name="fits">What else is asked of it; nothing when it is not said.</param>
    public Place? Nearest(long world, int x, int y, int reach = 200, Func<Place, bool>? fits = null)
    {
        for (int far = 0; far <= reach; far++)
            for (int dx = -far; dx <= far; dx++)
                for (int dy = -far; dy <= far; dy++)
                {
                    if (Math.Max(Math.Abs(dx), Math.Abs(dy)) != far)
                        continue;
                    foreach (Ground ground in At(world, x + dx, y + dy))
                        if (ground.Walkable && new Place(world, x + dx, y + dy, ground.Altitude) is var place && fits?.Invoke(place) != false)
                            return place;
                }

        return null;
    }

    public IReadOnlyDictionary<(int, int), MapBlock> BlocksOf(long world) => _worlds.GetOrAdd(world, Read);

    private static int SquareOf(int cell) => (int)Math.Floor(cell / (double)MapBlock.Side);

    private string ArchiveOf(long world) => Path.Combine(_folder, $"{world}.jar");

    private IReadOnlyDictionary<(int, int), MapBlock> Read(long world)
    {
        Dictionary<(int, int), MapBlock> blocks = [];
        if (!Exists(world))
            return blocks;

        using ZipArchive archive = ZipFile.OpenRead(ArchiveOf(world));
        foreach (ZipArchiveEntry entry in archive.Entries)
        {
            string[] name = entry.FullName.Split('_');
            if (name.Length != 2 || !int.TryParse(name[0], out int x) || !int.TryParse(name[1], out int y))
                continue;
            using Stream stream = entry.Open();
            using var bytes = new MemoryStream();
            stream.CopyTo(bytes);
            try
            {
                blocks[(x, y)] = MapBlock.Read(bytes.ToArray());
            }
            catch (InvalidDataException)
            {
                // A few abandoned worlds still carry squares of an older format, which the client does not read either.
            }
        }

        return blocks;
    }
}
