using System.Buffers.Binary;
using System.Collections;
using System.Collections.Concurrent;
using System.IO.Compression;
using Jondo.Wakfu.Protocol.Messages;

namespace Jondo.Wakfu.Server.World;

/// <summary>
/// Which cells are drawn together. All that the client draws is of some group, such as the inside of a house or the street, and
/// from the one where its player stands it hides all those that are not seen from there, start cells and fighters among them
/// (ZJ.b and Wj.aV of the client). It is in its drawings of the worlds (<c>contents/maps/gfx</c>), little endian.
/// </summary>
public sealed class WorldRooms(string clientFolder)
{
    private const string Seen = "groups.lib";

    /// <summary>What there is of a drawing after its height: its thickness, its order, four marks in a byte and which picture it is.</summary>
    private const int Drawn = 1 + 1 + 1 + sizeof(int);

    private readonly string _folder = Path.Combine(clientFolder, "contents", "maps", "gfx");
    private readonly ConcurrentDictionary<long, World> _worlds = new();

    /// <summary>The squares of a world are read as they are needed: some worlds have hundreds.</summary>
    private sealed class World
    {
        public int Groups { get; init; }
        public BitArray Seen { get; init; } = new(0);
        public ConcurrentDictionary<(int, int), IReadOnlyDictionary<Cell, int[]>> Squares { get; } = new();
    }

    /// <summary>
    /// Whether somebody who stands in a cell sees all that there is in another one; also when nothing is known of one of them.
    /// Of a doorway one can see the grass from inside and not the ground, nor who stands on it.
    /// </summary>
    public bool IsSeen(long world, Cell from, Cell to) =>
        GroupsOf(world, from) is not { } here || GroupsOf(world, to) is not { } there || here == there || there.All(other => here.Any(own => IsSeen(_worlds[world], own, other)));

    /// <summary>
    /// Those of some cells that whoever stands in any of them sees: the ones seen from the first of some places that is not
    /// between two rooms, as a threshold is, from which one sees what those on either side of it do not.
    /// </summary>
    public IReadOnlyList<Cell> Together(long world, IReadOnlyList<Cell> cells, params ReadOnlySpan<Cell> from)
    {
        bool Mutual(Cell one, Cell other) => IsSeen(world, one, other) && IsSeen(world, other, one);
        IReadOnlyList<Cell>? most = null;
        foreach (Cell each in from)
        {
            Cell[] seen = [.. cells.Where(cell => Mutual(each, cell))];
            Cell[] kinds = [.. seen.DistinctBy(cell => string.Join(' ', GroupsOf(world, cell) ?? []))];
            if (kinds.All(one => kinds.All(other => Mutual(one, other))))
                return seen;
            foreach (Cell kind in kinds)
                if (cells.Where(cell => Mutual(kind, cell)).ToArray() is var some && kinds.Where(some.Contains).ToArray() is var left
                    && left.All(one => left.All(other => Mutual(one, other))) && some.Length > (most?.Count ?? 0))
                    most = some;
        }

        return most ?? cells;
    }

    private static bool IsSeen(World world, int from, int to)
    {
        if (from == to)
            return true;
        if (from == 0)
            return to <= 0;
        int at = Math.Abs(from) * world.Groups + Math.Abs(to);
        return at >= world.Seen.Length || world.Seen[at];
    }

    /// <summary>The groups of what is drawn in a cell at its height: one, or more where a threshold or a carpet is over the ground; null when there is nothing.</summary>
    internal int[]? GroupsOf(long world, Cell cell)
    {
        World here = _worlds.GetOrAdd(world, Read);
        // These squares are of the screen, not of the ground: where a cell is drawn says its own, or one beside it for what is on the edge.
        int column = (int)Math.Floor((cell.X - cell.Y) * HalfWide / Width), row = (int)Math.Floor((cell.Altitude * Step - (cell.X + cell.Y) * HalfHigh) / Height);
        foreach (var (dx, dy) in Near)
            if (here.Squares.GetOrAdd((column + dx, row + dy), at => ReadSquare(world, at)).TryGetValue(cell, out int[]? groups))
                return groups;
        return null;
    }

    /// <summary>Half of a cell as it is drawn, what one of altitude rises it, and a square of the screen (ZZ of the client).</summary>
    private const double HalfWide = 43, HalfHigh = 21.5, Step = 10, Width = 1024, Height = 576;
    private static readonly (int X, int Y)[] Near = [(0, 0), (0, 1), (0, -1), (1, 0), (-1, 0), (1, 1), (1, -1), (-1, 1), (-1, -1)];

    private string ArchiveOf(long world) => Path.Combine(_folder, $"{world}.jar");

    private World Read(long world)
    {
        if (Bytes(world, Seen) is not { } bytes)
            return new World();
        var reader = new Reader(bytes);
        int groups = reader.UShort() + 1;                                       // the highest of their numbers, and how many there are
        var seen = new BitArray(groups * groups);
        for (int count = reader.UShort(); count > 0; count--)
        {
            int from = Math.Abs((int)reader.Short());
            for (int left = reader.Short(); left > 0; left--)
                if (from * groups + Math.Abs((int)reader.Short()) is var at && at < seen.Length)
                    seen[at] = true;
        }

        return new World { Groups = groups, Seen = seen };
    }

    private IReadOnlyDictionary<Cell, int[]> ReadSquare(long world, (int X, int Y) square)
    {
        Dictionary<Cell, HashSet<int>> cells = [];
        if (Bytes(world, $"{square.X}_{square.Y}") is { } bytes)
        {
            var reader = new Reader(bytes);
            reader.Skip(2 * (2 * sizeof(int) + sizeof(short)));                 // how far it goes
            int[] groups = new int[reader.UShort()];
            for (int at = 0; at < groups.Length; at++)
            {
                groups[at] = reader.Int();
                reader.Skip(1 + sizeof(int));
            }

            for (int left = reader.UShort(); left > 0; left--)                  // the colours: three parts, how clear, and both again at the other end
            {
                int kind = reader.Byte(), size = ((kind & 1) != 0 ? 3 : 0) + ((kind & 2) != 0 ? 1 : 0);
                reader.Skip((kind & 4) != 0 ? 2 * size : size);
            }

            int firstX = reader.Int(), firstY = reader.Int();
            for (int left = reader.UShort(); left > 0; left--)
            {
                (int x0, int x1, int y0, int y1) = (firstX + reader.Byte(), firstX + reader.Byte(), firstY + reader.Byte(), firstY + reader.Byte());
                for (int x = x0; x < x1; x++)
                    for (int y = y0; y < y1; y++)
                        for (int things = reader.Byte(); things > 0; things--)
                        {
                            var cell = new Cell(x, y, reader.Short());
                            reader.Skip(Drawn);
                            int group = groups[reader.UShort()];
                            reader.Skip(sizeof(short));
                            if (!cells.TryGetValue(cell, out HashSet<int>? known))
                                cells[cell] = known = [];
                            known.Add(group);
                        }
            }
        }

        return cells.ToDictionary(each => each.Key, each => each.Value.Order().ToArray());
    }

    private byte[]? Bytes(long world, string name)
    {
        if (!File.Exists(ArchiveOf(world)))
            return null;
        using ZipArchive archive = ZipFile.OpenRead(ArchiveOf(world));
        if (archive.GetEntry(name) is not { } entry)
            return null;
        using Stream stream = entry.Open();
        using var bytes = new MemoryStream();
        stream.CopyTo(bytes);
        return bytes.ToArray();
    }

    private sealed class Reader(byte[] bytes)
    {
        private int _position;

        public byte Byte() => Next(1)[0];
        public short Short() => BinaryPrimitives.ReadInt16LittleEndian(Next(sizeof(short)));
        public ushort UShort() => BinaryPrimitives.ReadUInt16LittleEndian(Next(sizeof(ushort)));
        public int Int() => BinaryPrimitives.ReadInt32LittleEndian(Next(sizeof(int)));
        public void Skip(int count) => Next(count);
        public int Left => bytes.Length - _position;

        private ReadOnlySpan<byte> Next(int count)
        {
            if (count > Left)
                throw new InvalidDataException($"{count} bytes wanted of a drawing, {Left} left");
            _position += count;
            return bytes.AsSpan(_position - count, count);
        }
    }
}
