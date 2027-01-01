using System.IO.Compression;

namespace Jondo.Wakfu.Server.Data;

/// <summary>A world of the client's list: its territories, and whether it is a field of the battles, which the client only opens once it knows of the battle there.</summary>
public sealed record ListedWorld(IReadOnlyList<Territory> Lands, bool IsField);

/// <summary>A piece of a world with its own life: which squares of the map are of it, and what lives and grows there.</summary>
/// <param name="Id">Its number, which is also that of its name.</param>
public sealed record Territory(int Id, long World, int MinLevel, int MaxLevel)
{
    public IReadOnlySet<(int X, int Y)> Squares { get; init; } = new HashSet<(int, int)>();
    public IReadOnlyList<int> Resources { get; init; } = [];

    public bool Has(World.Place place) => place.World == World && Squares.Contains((SquareOf(place.X), SquareOf(place.Y)));

    private static int SquareOf(int cell) => (int)Math.Floor(cell / (double)Server.World.MapBlock.Side);

    public IReadOnlyList<int> Families { get; init; } = [];

    /// <summary>How many it has of each kind of resources, at the fewest and at the most ("resourceBalancing" is what the client calls it).</summary>
    public IReadOnlyDictionary<int, (int Fewest, int Most)> Amounts { get; init; } = new Dictionary<int, (int, int)>();

    /// <summary>All of them, from the client's list of worlds (<c>contents/maps/data.jar</c>, <c>worlds.lib</c>).</summary>
    public static IReadOnlyList<Territory> All(string clientFolder) => [.. Listed(clientFolder).SelectMany(world => world.Value.Lands)];

    /// <summary>
    /// The worlds of that list, each with its territories, also those that have none. The client has the maps of over two hundred more, from
    /// older versions of the game, but it cannot enter a world that is not in the list: it stays black for good.
    /// </summary>
    public static IReadOnlyDictionary<long, ListedWorld> Listed(string clientFolder)
    {
        string file = Path.Combine(clientFolder, "contents", "maps", "data.jar");
        using ZipArchive archive = ZipFile.OpenRead(file);
        using Stream packed = (archive.GetEntry("worlds.lib") ?? throw new InvalidDataException($"{file} has no list of worlds")).Open();
        using var bytes = new MemoryStream();
        packed.CopyTo(bytes);
        bytes.Position = 0;
        using var reader = new BinaryReader(bytes);
        Dictionary<long, ListedWorld> all = [];
        for (int left = reader.ReadInt16(); left > 0; left--)
        {
            (long world, ListedWorld own) = ReadWorld(reader);
            all[world] = own;
        }
        return all;
    }

    private static (long World, ListedWorld Own) ReadWorld(BinaryReader reader)
    {
        long world = reader.ReadInt64();
        Skip(reader, 8 + 4 + 4 + 4);                     // the world around it and its colours
        Skip(reader, reader.ReadSByte() * (2 + 1 + 3 * 4));
        const int before = 3, after = 7 + 1 + 4 + 1 + 1 + 2;
        Skip(reader, before);
        bool isField = reader.ReadByte() != 0;
        Skip(reader, after);
        List<Territory> own = [.. Many(reader.ReadByte(), () =>
        {
            int id = reader.ReadInt32();
            HashSet<(int, int)> squares = [.. Many(reader.ReadInt32(), () => reader.ReadInt32()).Select(both => (both >> 16, (int)(short)both))];
            short lowest = reader.ReadInt16(), highest = reader.ReadInt16();
            reader.ReadInt32();
            return new Territory(id, world, lowest, highest) { Squares = squares };
        })];
        var lives = Many(reader.ReadByte(), () =>
        {
            int id = reader.ReadInt32();
            Skip(reader, 1 + 1);
            Skip(reader, 2 + 2);                         // the most of all of them together, and from how many on it is stasis
            var amounts = Many(reader.ReadByte(), () => (Kind: reader.ReadInt32(), (reader.ReadInt32(), reader.ReadInt32())));
            Skip(reader, 2 + 2);                         // and the same of its monsters
            Skip(reader, reader.ReadByte() * 3 * 4);

            var parts = Many(reader.ReadInt32(), () =>
            {
                reader.ReadInt32();
                return (Resources: Many(reader.ReadInt32(), reader.ReadInt32), Families: Many(reader.ReadInt32(), reader.ReadInt32));
            });
            return (id, Amounts: amounts.GroupBy(each => each.Kind).ToDictionary(same => same.Key, same => same.First().Item2), Resources: parts.SelectMany(part => part.Resources).Distinct().ToArray(), Families: parts.SelectMany(part => part.Families).Distinct().ToArray());
        }).ToDictionary(each => each.id);
        return (world, new ListedWorld([.. own.Select(each => lives.TryGetValue(each.Id, out var life) ? each with { Resources = life.Resources, Families = life.Families, Amounts = life.Amounts } : each)], isField));
    }

    private static void Skip(BinaryReader reader, int count) => reader.BaseStream.Position += count;

    private static T[] Many<T>(int count, Func<T> one)
    {
        var all = new T[count];
        for (int at = 0; at < count; at++)
            all[at] = one();
        return all;
    }
}
