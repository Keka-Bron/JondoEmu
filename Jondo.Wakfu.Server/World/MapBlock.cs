using System.Buffers.Binary;

namespace Jondo.Wakfu.Server.World;

/// <summary>One floor of a cell: how high it is, how thick, and whether somebody can stand on it.</summary>
public readonly record struct Ground(short Altitude, byte Height, bool Hollow, sbyte Cost, byte Murmur, short Properties)
{
    public const sbyte Blocked = -1;

    /// <summary>Whether one sees through it, which is not the same as going through it.</summary>
    public bool SeenThrough { get; init; }

    public bool Walkable => !Hollow && Cost != Blocked;

    /// <summary>
    /// Marks of the client's maps. Its own tools call the first two "mobosteryl" and "resourcesteryl" (Zq.ba): no monster
    /// goes there, as on roads, before doors and in all the water, and nothing grows there. In the water somebody only
    /// swims, with the relic for it: that of the coasts and that of the island of the Bellaphones (Ss.a and Ss.b).
    /// </summary>
    private const short NoFight = 1, NoMonsters = 2, NoResources = 32, Shallows = 512, OtherShallows = 1024;

    /// <summary>
    /// No fight goes there. The client has no name for this mark: all the water has it, the inside of every house, its doors and what is before them, and no
    /// room of a dungeon where one fights.
    /// </summary>
    public bool NoFights => (Properties & NoFight) != 0;

    /// <summary>Whether it is inside of a building.</summary>
    public bool IsInside => (Murmur & 128) != 0;

    public bool IsForMonsters => (Properties & NoMonsters) == 0;
    public bool IsForResources => (Properties & NoResources) == 0;
    public bool IsWater => (Properties & (Shallows | OtherShallows)) != 0;

    /// <summary>How much anybody climbs or drops in one step, and how much room there has to be over its cell (eKt.bvd and bcb of the client).</summary>
    public const int Climb = 4, Tall = 6;

    /// <summary>Between two floors with this mark a step may be of any height.</summary>
    private const short AnyStep = 64;

    /// <summary>Whether one step goes from a floor of a cell to a floor of the next one: what the client lets its player do (Sr.a of the client).</summary>
    /// <param name="here">All the floors of the first cell, and all those of the second in <paramref name="there"/>.</param>
    public static bool IsStep(IReadOnlyList<Ground> here, Ground from, IReadOnlyList<Ground> there, Ground to)
    {
        if (!to.Walkable || Math.Abs(to.Altitude - from.Altitude) > Climb && (from.Properties & to.Properties & AnyStep) == 0)
            return false;
        return IsOpen(there, to.Altitude, Math.Max(to.Altitude, from.Altitude) + Tall) && (to.Altitude <= from.Altitude || IsOpen(here, from.Altitude, to.Altitude + Tall));
    }

    /// <summary>
    /// Whether the client goes between two floors for the building and the storey each is of: inside and outside only meet
    /// at a way in (Sr.a of two cells).
    /// </summary>
    public static bool AreJoined(Ground one, Ground other)
    {
        const int storey = 48, side = 192, wayIn = 64, inside = 128, building = 15, allButBuilding = -208;
        int here = (sbyte)one.Murmur, there = (sbyte)other.Murmur;
        if (here == there)
            return true;
        if ((here & storey) != (there & storey) && ((here | there) & storey) != storey)
            return false;
        if ((here & allButBuilding) == (there & allButBuilding))
            return true;
        bool same = (here & building) == (there & building);
        return ((here & side), (there & side)) switch
        {
            (0 or wayIn, 0 or wayIn) => true,
            (0, _) or (_, 0) or (inside, wayIn) or (wayIn, inside) => false,
            _ => same,
        };
    }

    /// <summary>Whether nothing solid hangs over a floor lower than some altitude.</summary>
    private static bool IsOpen(IReadOnlyList<Ground> floors, short over, int upTo)
    {
        foreach (Ground each in floors)
            if (each.Altitude > over && !each.Hollow && each.Altitude - each.Height < upTo)
                return false;
        return true;
    }
}

/// <summary>
/// A square of 18 by 18 cells of a world, as the client keeps it in its topology archives (little endian, unlike the
/// wire). There are six ways of writing one, from a square that is all the same to one with several floors in a cell.
/// </summary>
public sealed class MapBlock
{
    public const int Side = 18;
    private const int Cells = Side * Side;

    private readonly byte[]? _closed;
    private readonly Ground[] _grounds;
    private readonly int[]? _groundOfCell;
    private readonly Dictionary<int, List<int>>? _floors;

    private MapBlock(int x, int y, byte[]? closed, Ground[] grounds, int[]? groundOfCell, Dictionary<int, List<int>>? floors)
    {
        X = x;
        Y = y;
        _closed = closed;
        _grounds = grounds;
        _groundOfCell = groundOfCell;
        _floors = floors;
    }

    /// <summary>The first cell of the square.</summary>
    public int X { get; }

    public int Y { get; }

    /// <summary>Every floor of a cell given in world coordinates; none when the cell is closed.</summary>
    public IEnumerable<Ground> At(int x, int y)
    {
        int cell = CellOf(x, y);
        return _closed is not null && (_closed[cell >> 3] & (0x80 >> (cell & 7))) != 0 ? [] : FloorsOf(cell);
    }

    /// <summary>What there is to see in a cell: as in the client, whether somebody can go into it does not matter, only how high it is.</summary>
    public IEnumerable<Ground> SeenAt(int x, int y) => FloorsOf(CellOf(x, y));

    private int CellOf(int x, int y) => x < X || y < Y || x >= X + Side || y >= Y + Side
        ? throw new ArgumentOutOfRangeException(nameof(x), $"({x}, {y}) is not in the square of ({X}, {Y})")
        : (y - Y) * Side + (x - X);

    private IEnumerable<Ground> FloorsOf(int cell)
    {
        if (_floors is not null && _floors.TryGetValue(cell, out List<int>? floors))
            return floors.Select(floor => _grounds[floor]);
        return [_grounds[_groundOfCell?[cell] ?? 0]];
    }

    /// <summary>How high a cell is where nobody gets, such as the water: its square says it all the same.</summary>
    public short HeightAt(int x, int y)
    {
        int cell = (y - Y) * Side + (x - X);
        return _floors?.GetValueOrDefault(cell) is { } floors ? floors.Select(floor => _grounds[floor].Altitude).DefaultIfEmpty().First() : _grounds[_groundOfCell?[cell] ?? 0].Altitude;
    }

    public static MapBlock Read(ReadOnlySpan<byte> bytes)
    {
        var reader = new Reader(bytes);
        MapBlock block = Read(ref reader);
        if (reader.Left != 0)
            throw new InvalidDataException($"a map square with {reader.Left} bytes too many");
        int known = block._grounds.Length;
        if (block._groundOfCell?.Any(ground => ground >= known) == true
            || block._floors?.Values.Any(floors => floors.Any(floor => floor >= known)) == true)
            throw new InvalidDataException("a map square points at a ground it does not have");
        return block;
    }

    private static MapBlock Read(ref Reader reader)
    {
        int kind = reader.Byte() & 0x0F;
        int x = reader.Short() * Side;
        int y = reader.Short() * Side;
        short altitude = reader.Short();
        if (kind == 0)
            return new MapBlock(x, y, null, [reader.Flat(altitude)], null, null);

        byte[] closed = reader.Raw((Cells + 7) / 8);
        switch (kind)
        {
            case 1:
                return new MapBlock(x, y, closed, reader.Many(Cells, altitude), Straight(), null);
            case 2:
            {
                Ground[] grounds = reader.Many(reader.Byte(), altitude);
                uint[] words = reader.Ints(reader.Byte());
                return new MapBlock(x, y, closed, grounds, Unpack(words, grounds.Length), null);
            }
            case 3:
                return new MapBlock(x, y, closed, reader.Many(Cells, null), Straight(), null);
            case 4:
            {
                Ground[] grounds = reader.Many(reader.Byte(), null);
                ulong[] words = reader.Longs(reader.Byte());
                return new MapBlock(x, y, closed, grounds, Unpack(words, grounds.Length), null);
            }
            case 5:
            {
                Ground[] grounds = reader.Many(reader.Byte(), null);
                // Zero stands for a cell with several floors, so every number is one ahead.
                int[] numbers = Unpack(reader.Longs(reader.Byte()), grounds.Length + 1);
                Dictionary<int, List<int>> floors = [];
                foreach (uint entry in reader.Ints(reader.UShort()))
                {
                    int cell = (int)(entry >> 8 & 0xFF) * Side + (int)(entry & 0xFF);
                    if (!floors.TryGetValue(cell, out List<int>? list))
                        floors[cell] = list = [];
                    list.Add((int)(entry >> 16));
                }

                for (int cell = 0; cell < Cells; cell++)
                {
                    if (numbers[cell] == 0)
                        floors.TryAdd(cell, []);
                    else
                    {
                        floors.Remove(cell);
                        numbers[cell]--;
                    }
                }

                return new MapBlock(x, y, closed, grounds, numbers, floors);
            }
            default:
                throw new InvalidDataException($"a map square of kind {kind}");
        }
    }

    private static int[] Straight()
    {
        int[] same = new int[Cells];
        for (int cell = 0; cell < Cells; cell++)
            same[cell] = cell;
        return same;
    }

    private static int[] Unpack(uint[] words, int values) =>
        Unpack(values, 32, words.Length, word => words[word]);

    private static int[] Unpack(ulong[] words, int values) =>
        Unpack(values, 64, words.Length, word => words[word]);

    /// <summary>Numbers packed with just the bits they need; none of them straddles two words.</summary>
    private static int[] Unpack(int values, int wordSize, int words, Func<int, ulong> word)
    {
        int bits = 0;
        while (1 << bits < values)
            bits++;
        int[] numbers = new int[Cells];
        if (bits == 0)
            return numbers;
        int perWord = wordSize / bits;
        if (words * perWord < Cells)
            throw new InvalidDataException($"{words} words do not number {Cells} cells");
        for (int cell = 0; cell < Cells; cell++)
            numbers[cell] = (int)(word(cell / perWord) >> bits * (cell % perWord) & (1UL << bits) - 1);
        return numbers;
    }

    private ref struct Reader(ReadOnlySpan<byte> bytes)
    {
        private ReadOnlySpan<byte> _left = bytes;

        public readonly int Left => _left.Length;

        public byte Byte() => Raw(1)[0];

        public short Short() => BinaryPrimitives.ReadInt16LittleEndian(Raw(2));

        public ushort UShort() => BinaryPrimitives.ReadUInt16LittleEndian(Raw(2));

        public byte[] Raw(int count)
        {
            if (count > _left.Length)
                throw new InvalidDataException($"a map square ends {count - _left.Length} bytes short");
            byte[] taken = _left[..count].ToArray();
            _left = _left[count..];
            return taken;
        }

        public uint[] Ints(int count)
        {
            uint[] words = new uint[count];
            for (int at = 0; at < count; at++)
                words[at] = BinaryPrimitives.ReadUInt32LittleEndian(Raw(4));
            return words;
        }

        public ulong[] Longs(int count)
        {
            ulong[] words = new ulong[count];
            for (int at = 0; at < count; at++)
                words[at] = BinaryPrimitives.ReadUInt64LittleEndian(Raw(8));
            return words;
        }

        public Ground Flat(short altitude) =>
            new(altitude, 0, false, (sbyte)Byte(), Byte(), Short());

        /// <summary>Grounds that share an altitude, or that each bring their own with their height and flags.</summary>
        public Ground[] Many(int count, short? altitude)
        {
            Ground[] grounds = new Ground[count];
            for (int at = 0; at < count; at++)
            {
                Ground flat = Flat(altitude ?? 0);
                grounds[at] = altitude is not null
                    ? flat
                    : Hollowed(flat with { Altitude = Short(), Height = Byte() }, Byte());
            }

            return grounds;
        }

        private static Ground Hollowed(Ground ground, byte flags) => ground with { Hollow = (flags & 1) != 0, SeenThrough = (flags & 2) != 0 };
    }
}
