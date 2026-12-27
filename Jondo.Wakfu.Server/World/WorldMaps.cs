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

    public bool Exists(long world) => File.Exists(ArchiveOf(world));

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

    /// <summary>The places one step away, along the four straight ways.</summary>
    public IEnumerable<(Step Step, Place Place)> Steps(Place from)
    {
        for (byte way = 1; way < 8; way += 2)
        {
            (int dx, int dy) = new Step(way, 0).Way;
            foreach (Ground ground in At(from.World, from.X + dx, from.Y + dy))
                if (ground.Walkable && Math.Abs(ground.Altitude - from.Altitude) <= Climb)
                {
                    yield return (new Step(way, (sbyte)(ground.Altitude - from.Altitude)),
                        @from with { X = from.X + dx, Y = from.Y + dy, Altitude = ground.Altitude });
                    break;
                }
        }
    }

    /// <summary>The nearest place somebody can stand on around a cell, or null in a world without any.</summary>
    public Place? Nearest(long world, int x, int y, int reach = 200)
    {
        for (int far = 0; far <= reach; far++)
            for (int dx = -far; dx <= far; dx++)
                for (int dy = -far; dy <= far; dy++)
                {
                    if (Math.Max(Math.Abs(dx), Math.Abs(dy)) != far)
                        continue;
                    foreach (Ground ground in At(world, x + dx, y + dy))
                        if (ground.Walkable)
                            return new Place(world, x + dx, y + dy, ground.Altitude);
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
