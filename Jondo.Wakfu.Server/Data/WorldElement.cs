using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.IO.Compression;
using System.Text;
using Jondo.Wakfu.Protocol.Wire;

namespace Jondo.Wakfu.Server.Data;

/// <summary>What something to use in a world is, by the client's own numbers; the ones the server cares for.</summary>
public enum ElementKind : short
{
    Trigger = 2,
    StopTrigger = 3,
    Stool = 4,
    ZoneTrigger = 6,
    CraftTable = 8,
    Door = 12,

    /// <summary>The statue a soul is linked to, to come back to life beside it.</summary>
    Phoenix = 16,
    LootChest = 19,
    Generic = 21,
    BoatBoard = 24,
    Zaap = 26,
    GuildCounter = 30,
    Activable = 39,
    RecycleMachine = 32,
    MarketBoard = 40,

    /// <summary>What locks a haven bag, which is in it.</summary>
    HavenLock = 44,
    StreetLight = 45,
    PictureBoard = 46,
    Drago = 47,
    Boat = 48,
    Cannon = 49,
    Offering = 50,
    Teleporter = 51,
    AccountChest = 56,
    DialogMachine = 58,
    ExchangeMachine = 59,
    GuildChest = 60,
    GuildLadder = 61,
    RewardDisplay = 63,
    GameCollection = 69,
    ZaapOutOnly = 70,
    NationBoard = 75,
    ArtisansBook = 80,
    RiftEntrance = 83,
    Stele = 84,

    /// <summary>What takes to the ranches from a haven bag, the chest with what the creatures of a ranch give, and the door of each of them.</summary>
    HavenTeleporter = 88,
    RanchZaap = 85,
    RanchChest = 86,
    RanchDoor = 87,
    EnchantingTable = 78,

    /// <summary>Where the demonic pacts are offered, and where what they give is taken out.</summary>
    BattleEntrance = 76,
    PactBoard = 81,
    PactAltar = 82,

    /// <summary>The board of each building of a haven world, its way out, what turns items into resources and the ways in that other worlds have.</summary>
    Dummy = 65,
    Bookcase = 66,
    HavenBoard = 67,
    HavenExit = 72,
    HavenCollector = 73,
    HavenEntrance = 77,
}

/// <summary>Something to use that the client's own maps have: the client knows how it looks and where it is.</summary>
public sealed record WorldElement(long Id, ElementKind Kind, int X, int Y, short Altitude)
{
    /// <summary>What it was made with; for a teleporter, its row in the table.</summary>
    public string Parameter { get; init; } = "";

    public short State { get; init; }
    public bool Visible { get; init; }
    public bool Usable { get; init; }
    public bool Blocks { get; init; }
    public byte Direction { get; init; }

    /// <summary>The sides from which the client lets it be used: 1 in front, 2 behind, 4 left, 8 right and 256 its own cell (Ra).</summary>
    public short Sides { get; init; }

    /// <summary>What it is drawn with, by the client's table of views.</summary>
    public IReadOnlyList<int> Views { get; init; } = [];

    /// <summary>The client makes it by itself as it loads the map; nobody has to say it is there.</summary>
    public bool FromTheClient { get; init; }

    /// <summary>The cells that set it off besides its own, for the ones that are stepped on.</summary>
    public IReadOnlyList<(int X, int Y, short Altitude)> Cells { get; init; } = [];
}

/// <summary>The things to use of every world, from the client's archives (<c>contents/maps/env</c>), as they are needed.</summary>
public sealed class WorldElements(string clientFolder)
{
    private const int DescriptionPart = 1;

    private readonly string _folder = Path.Combine(clientFolder, "contents", "maps", "env");
    private readonly ConcurrentDictionary<long, (IReadOnlyDictionary<long, WorldElement> Elements, IReadOnlyDictionary<(int, int), Soils> Soils)> _worlds = new();

    /// <summary>The kind of ground of each cell of a square: a few of them, and which one each cell has.</summary>
    private sealed record Soils(short[] Kinds, byte[] Which)
    {
        public short At(int cell)
        {
            if (Kinds.Length < 2)
                return Kinds.FirstOrDefault();
            int each = Kinds.Length switch { 2 => 8, <= 4 => 4, _ => 2 }, bits = 8 / each;
            return Kinds[(Which[cell / each] >> (cell % each * bits)) & ((1 << bits) - 1)];
        }
    }

    public IReadOnlyDictionary<long, WorldElement> Of(long world) => _worlds.GetOrAdd(world, Read).Elements;

    /// <summary>The kind of ground of a cell; 0 is none that anything grows in.</summary>
    public int SoilAt(long world, int x, int y)
    {
        const int side = 18;
        (int X, int Y) square = ((int)Math.Floor(x / (double)side), (int)Math.Floor(y / (double)side));
        return _worlds.GetOrAdd(world, Read).Soils.GetValueOrDefault(square)?.At(x - square.X * side + (y - square.Y * side) * side) ?? 0;
    }

    public IEnumerable<long> Worlds() =>
        Directory.EnumerateFiles(_folder, "*.jar").Select(file => long.Parse(Path.GetFileNameWithoutExtension(file))).Order();

    private (IReadOnlyDictionary<long, WorldElement>, IReadOnlyDictionary<(int, int), Soils>) Read(long world)
    {
        Dictionary<long, WorldElement> elements = [];
        Dictionary<(int, int), Soils> soils = [];
        string file = Path.Combine(_folder, $"{world}.jar");
        if (!File.Exists(file))
            return (elements, soils);

        using ZipArchive archive = ZipFile.OpenRead(file);
        foreach (ZipArchiveEntry entry in archive.Entries)
        {
            if (SquareOf(entry.FullName) is not { } square)
                continue;
            using Stream stream = entry.Open();
            using var bytes = new MemoryStream();
            stream.CopyTo(bytes);
            try
            {
                IEnumerable<WorldElement> all = ReadSquare(bytes.ToArray(), out Soils ground);
                foreach (WorldElement element in all)
                    elements[element.Id] = element;
                if (ground.Kinds.Length > 0)
                    soils[square] = ground;
            }
            catch (Exception e) when (e is InvalidDataException or IndexOutOfRangeException or ArgumentException)
            {
                // A few abandoned worlds carry squares of an older format, as they do of ground.
            }
        }

        return (elements, soils);
    }

    private static (int, int)? SquareOf(string name) =>
        name.Split('_') is [var x, var y] && int.TryParse(x, out int column) && int.TryParse(y, out int row) ? (column, row) : null;

    /// <summary>A square of map: its particles, sounds and moods are skipped to get to the things to use.</summary>
    /// <param name="soils">The kinds of its ground.</param>
    private static IEnumerable<WorldElement> ReadSquare(byte[] bytes, out Soils soils)
    {
        const int particle = 4 + 4 + 1 + 4 + 4, sound = 4 + 4;
        var reader = new Reader(bytes);
        reader.Skip(1 + 2 + 2);
        reader.Skip(reader.Byte() * particle);
        reader.Skip(reader.Byte() * sound);
        if (reader.Byte() is var moods and > 0)
        {
            reader.Skip(moods * sizeof(int));
            reader.Skip(reader.Byte());
        }

        var elements = new WorldElement?[reader.Byte()];
        for (int at = 0; at < elements.Length; at++)
        {
            long id = reader.Long();
            var kind = (ElementKind)reader.Short();
            int[] views = new int[reader.Byte()];
            for (int view = 0; view < views.Length; view++)
                views[view] = reader.Int();
            byte[] data = reader.Take((ushort)reader.Short());
            bool own = (reader.Byte() & 0x80) != 0;
            reader.Skip(sizeof(short));
            elements[at] = Describe(id, kind, data) is { } element ? element with { FromTheClient = own, Views = views } : null;
        }

        soils = ReadSoils(reader);
        return elements.OfType<WorldElement>();
    }

    /// <summary>What comes after the things to use; the squares of older formats end before it.</summary>
    private static Soils ReadSoils(Reader reader)
    {
        try
        {
            return ReadRest(reader);
        }
        catch (InvalidDataException)
        {
            return new Soils([], []);
        }
    }

    private static Soils ReadRest(Reader reader)
    {
        for (int left = reader.Byte(); left > 0; left--)  // things that only move
        {
            reader.Skip(4 + 4 + 4 + 2 + 1 + 1 + 1);
            for (int text = 0; text < 2; text++)
                while (reader.Byte() != 0)
                {
                }
        }

        var kinds = new short[reader.Byte()];
        for (int at = 0; at < kinds.Length; at++)
            kinds[at] = reader.Short();
        return new Soils(kinds, kinds.Length > 1 ? reader.Take(reader.Byte()) : []);
    }

    private static WorldElement? Describe(long id, ElementKind kind, byte[] data)
    {
        if (data.Length == 0 || !SerialParts.Unpack(data).TryGetValue(DescriptionPart, out byte[]? part))
            return null;
        var body = new WireReader(part);
        body.Short();
        int x = body.Int(), y = body.Int();
        short altitude = body.Short(), state = body.Short();
        bool visible = body.Bool(), usable = body.Bool();
        byte direction = body.Byte();
        short sides = body.Short();
        var cells = new (int, int, short)[body.Short()];
        for (int at = 0; at < cells.Length; at++)
            cells[at] = (body.Int(), body.Int(), body.Short());
        string parameter = Encoding.UTF8.GetString(body.Raw((ushort)body.Short()));
        body.Raw(body.Byte());
        body.Int();
        bool blocks = body.Left >= 2 && body.Bool();
        return new WorldElement(id, kind, x, y, altitude)
        {
            Parameter = parameter, State = state, Visible = visible, Usable = usable, Blocks = blocks,
            Direction = direction, Sides = sides, Cells = cells,
        };
    }

    /// <summary>Little endian, as every file of the client is; what an element says of itself is not.</summary>
    private sealed class Reader(byte[] bytes)
    {
        private int _position;

        public byte Byte() => Next(1)[0];

        public short Short() => BinaryPrimitives.ReadInt16LittleEndian(Next(sizeof(short)));

        public int Int() => BinaryPrimitives.ReadInt32LittleEndian(Next(sizeof(int)));

        public long Long() => BinaryPrimitives.ReadInt64LittleEndian(Next(sizeof(long)));

        public byte[] Take(int count) => Next(count).ToArray();

        public void Skip(int count) => _position += count;

        private ReadOnlySpan<byte> Next(int count)
        {
            if (count > bytes.Length - _position)
                throw new InvalidDataException($"{count} bytes wanted, {bytes.Length - _position} left");
            _position += count;
            return bytes.AsSpan(_position - count, count);
        }
    }
}
