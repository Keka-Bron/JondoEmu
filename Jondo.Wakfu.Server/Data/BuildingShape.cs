using System.Buffers.Binary;
using System.IO.Compression;

namespace Jondo.Wakfu.Server.Data;

/// <summary>The cells that one look of a building takes, and those of them that can be walked on (<c>contents/hm/hm.jar!/buildings.lib</c>).</summary>
/// <param name="Bare">The cells in which it leaves the floor as it was.</param>
/// <param name="X">Where its first cell is, from the cell the building is put on.</param>
public sealed record BuildingShape(int Id, int X, int Y, int Width, int Height, IReadOnlySet<(int X, int Y)> Open, IReadOnlySet<(int X, int Y)> Bare)
{
    private const int Side = World.MapBlock.Side, ClosedBytes = (Side * Side + 7) / 8;

    /// <summary>What there is in each cell that it changes, closed or not.</summary>
    public required IReadOnlyDictionary<(int X, int Y), IReadOnlyList<World.Ground>> Grounds { get; init; }

    public static IReadOnlyDictionary<int, BuildingShape> All(string clientFolder)
    {
        string file = Path.Combine(clientFolder, "contents", "hm", "hm.jar");
        if (!File.Exists(file))
            return new Dictionary<int, BuildingShape>();
        using ZipArchive archive = ZipFile.OpenRead(file);
        using Stream packed = archive.GetEntry("buildings.lib")!.Open();
        using var bytes = new MemoryStream();
        packed.CopyTo(bytes);
        var reader = new Reader(bytes.ToArray());
        return Enumerable.Range(0, reader.Int()).Select(_ => Read(reader)).ToDictionary(shape => shape.Id);
    }

    public IEnumerable<(int X, int Y)> CellsAt(int x, int y)
    {
        for (int dx = 0; dx < Width; dx++)
            for (int dy = 0; dy < Height; dy++)
                yield return (x + X + dx, y + Y + dy);
    }

    /// <summary>Whether a cell can be walked on, of a building put on another one; null when the building has nothing to say of it.</summary>
    public bool? CanWalk(int x, int y, int cellX, int cellY) => (cellX - x - X, cellY - y - Y) is var at && at.Item1 >= 0 && at.Item2 >= 0 && at.Item1 < Width && at.Item2 < Height && !Bare.Contains(at)
        ? Open.Contains(at) : null;

    private static BuildingShape Read(Reader reader)
    {
        int id = reader.Int();
        reader.Skip(1);
        int x = reader.Short(), y = reader.Short();
        reader.Skip(2);
        byte[] closed = reader.Raw(ClosedBytes);
        var grounds = new World.Ground[reader.Byte()];
        for (int at = 0; at < grounds.Length; at++)
        {
            var cost = (sbyte)reader.Byte();
            byte murmur = reader.Byte();
            short properties = reader.Short(), altitude = reader.Short();
            grounds[at] = new World.Ground(altitude, reader.Byte(), (reader.Byte() & 1) != 0, cost, murmur, properties);
        }

        var words = new ulong[reader.Byte()];
        for (int at = 0; at < words.Length; at++)
            words[at] = reader.Long();
        ILookup<int, int> floors = Enumerable.Range(0, reader.UShort()).Select(_ => (uint)reader.Int()).ToList()
            .ToLookup(entry => (int)(entry >> 8 & 0xFF) * Side + (int)(entry & 0xFF), entry => (int)(entry >> 16));
        int width = reader.Byte(), height = reader.Byte();

        for (int parts = reader.UShort(); parts > 0; parts--)
        {
            reader.Skip(4 + 5 + 4 + 2 + 1);
            if (reader.Byte() != 0)
                reader.Skip(3);
        }

        reader.Skip(reader.UShort() * (1 + 3 * 4));
        reader.Skip(2);
        reader.Skip(reader.UShort() * 4);
        for (int anchors = reader.Byte(); anchors > 0; anchors--)
        {
            reader.Skip(2);
            reader.Skip(reader.UShort() * 2);
        }

        HashSet<(int, int)> open = [], bare = [];
        Dictionary<(int, int), IReadOnlyList<World.Ground>> all = [];
        for (int dx = 0; dx < width; dx++)
            for (int dy = 0; dy < height; dy++)
            {
                int cell = dy * Side + dx, number = NumberOf(words, grounds.Length + 1, dy * width + dx);
                if (number > 0 && grounds[number - 1].Altitude == short.MinValue)
                {
                    bare.Add((dx, dy));
                    continue;
                }

                bool shut = (closed[cell >> 3] & (0x80 >> (cell & 7))) != 0;
                all[(dx, dy)] = [.. (number > 0 ? [grounds[number - 1]] : floors[cell].Select(floor => grounds[floor])).Select(ground => shut ? ground with { Cost = World.Ground.Blocked } : ground)];
                if (all[(dx, dy)].Any(ground => ground.Walkable))
                    open.Add((dx, dy));
            }

        return new BuildingShape(id, x, y, width, height, open, bare) { Grounds = all };
    }

    private static int NumberOf(ulong[] words, int values, int cell)
    {
        int bits = 0;
        while (1 << bits < values)
            bits++;
        if (bits == 0 || words.Length == 0)
            return 0;
        int perWord = 64 / bits;
        return (int)(words[cell / perWord] >> bits * (cell % perWord) & (1UL << bits) - 1);
    }

    /// <summary>Little endian, as every file of the client is.</summary>
    internal sealed class Reader(byte[] bytes)
    {
        private int _at;

        public byte[] Raw(int count) => bytes.AsSpan((_at += count) - count, count).ToArray();

        public void Skip(int count) => _at += count;

        public byte Byte() => bytes[_at++];

        public short Short() => BinaryPrimitives.ReadInt16LittleEndian(Raw(2));

        public ushort UShort() => BinaryPrimitives.ReadUInt16LittleEndian(Raw(2));

        public int Int() => BinaryPrimitives.ReadInt32LittleEndian(Raw(4));

        public ulong Long() => BinaryPrimitives.ReadUInt64LittleEndian(Raw(8));
    }
}
