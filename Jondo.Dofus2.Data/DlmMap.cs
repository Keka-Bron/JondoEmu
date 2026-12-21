using System.Text;

namespace Jondo.Dofus2.Data;

/// <summary>
/// A map file (.dlm) of the Flash client: header, display settings, fixtures, graphical layers
/// and the 560 cells with their movement and line-of-sight data. Version 7 maps may carry their
/// body XOR-encrypted with a key that the client gets from the server.
/// </summary>
public sealed class DlmMap
{
    public const int CellCount = 560;
    public const int MapWidth = 14;
    public const int CellHalfWidth = 43;
    public const double CellHalfHeight = 21.5;
    private const byte Header = 77;

    /// <summary>The map key of the 2.x clients (the bytes of this ASCII string).</summary>
    public static readonly byte[] DefaultDecryptionKey = Encoding.UTF8.GetBytes("649ae451ca33ec53bbcbcc33becf15f4");

    public int Version { get; private init; }
    public uint Id { get; private init; }
    public bool Encrypted { get; private init; }
    public int EncryptionVersion { get; private init; }
    public uint RelativeId { get; private init; }
    public int MapType { get; private init; }
    public int SubAreaId { get; private init; }
    public int TopNeighbourId { get; private init; }
    public int BottomNeighbourId { get; private init; }
    public int LeftNeighbourId { get; private init; }
    public int RightNeighbourId { get; private init; }
    public int ShadowBonusOnEntities { get; private init; }
    public sbyte BackgroundRed { get; private init; }
    public sbyte BackgroundGreen { get; private init; }
    public sbyte BackgroundBlue { get; private init; }
    public int BackgroundColor => (BackgroundRed & 0xFF) << 16 | (BackgroundGreen & 0xFF) << 8 | BackgroundBlue & 0xFF;
    public double ZoomScale { get; private init; } = 1;
    public short ZoomOffsetX { get; private init; }
    public short ZoomOffsetY { get; private init; }
    public bool UseLowPassFilter { get; private init; }
    public bool UseReverb { get; private init; }
    /// <summary>Sound preset; -1 when the map has no reverb.</summary>
    public int PresetId { get; private init; } = -1;
    public IReadOnlyList<MapFixture> BackgroundFixtures { get; private init; } = [];
    public IReadOnlyList<MapFixture> ForegroundFixtures { get; private init; } = [];
    /// <summary>The int before the ground CRC, skipped by the client.</summary>
    public int UnusedHeaderValue { get; private init; }
    public int GroundCrc { get; private init; }
    public IReadOnlyList<MapLayer> Layers { get; private init; } = [];
    public IReadOnlyList<CellData> Cells { get; private init; } = [];
    /// <summary>True when the cells do not all share one move zone.</summary>
    public bool IsUsingNewMovementSystem { get; private init; }
    /// <summary>Bytes left unread after parsing (0 for a well-formed file).</summary>
    public int UnconsumedBytes { get; private init; }

    public int BackgroundsCount => BackgroundFixtures.Count;
    public int ForegroundsCount => ForegroundFixtures.Count;

    /// <summary>Parses a map entry as stored in a d2p (zlib-compressed) or already inflated.</summary>
    public static DlmMap Parse(byte[] data, byte[]? decryptionKey = null) =>
        ParseRaw(Zlib.DecompressIfNeeded(data), decryptionKey ?? DefaultDecryptionKey);

    private static DlmMap ParseRaw(byte[] raw, byte[] key)
    {
        var outer = new DataReader(raw);
        if (outer.ReadByte() != Header)
            throw new InvalidDataException("Not a dlm map file.");
        var version = outer.ReadSByte();
        var id = outer.ReadUInt();

        var encrypted = false;
        var encryptionVersion = 0;
        var body = outer;
        if (version >= 7)
        {
            encrypted = outer.ReadBoolean();
            encryptionVersion = outer.ReadSByte();
            var dataLength = outer.ReadInt();
            if (encrypted)
            {
                if (key.Length == 0)
                    throw new InvalidOperationException("Map decryption key is empty.");
                var plain = outer.ReadBytes(dataLength);
                for (var i = 0; i < plain.Length; i++)
                    plain[i] ^= key[i % key.Length];
                body = new DataReader(plain);
            }
        }

        var relativeId = body.ReadUInt();
        var mapType = body.ReadSByte();
        var subAreaId = body.ReadInt();
        var top = body.ReadInt();
        var bottom = body.ReadInt();
        var left = body.ReadInt();
        var right = body.ReadInt();
        var shadowBonus = body.ReadInt();

        sbyte red = 0, green = 0, blue = 0;
        if (version >= 3)
        {
            red = body.ReadSByte();
            green = body.ReadSByte();
            blue = body.ReadSByte();
        }

        double zoomScale = 1;
        short zoomX = 0, zoomY = 0;
        if (version >= 4)
        {
            zoomScale = body.ReadUShort() / 100.0;
            zoomX = body.ReadShort();
            zoomY = body.ReadShort();
        }

        var lowPass = body.ReadSByte() == 1;
        var reverb = body.ReadSByte() == 1;
        var presetId = reverb ? body.ReadInt() : -1;

        var backgrounds = ReadFixtures(body);
        var foregrounds = ReadFixtures(body);

        var unused = body.ReadInt();
        var groundCrc = body.ReadInt();

        var layerCount = body.ReadSByte();
        var layers = new List<MapLayer>(Math.Max(0, (int)layerCount));
        for (var i = 0; i < layerCount; i++)
            layers.Add(MapLayer.Read(body, version));

        var cells = new CellData[CellCount];
        uint firstMoveZone = 0;
        var newMovement = false;
        for (var i = 0; i < CellCount; i++)
        {
            var cell = CellData.Read(body, i, version);
            cells[i] = cell;
            if (firstMoveZone == 0)
                firstMoveZone = cell.MoveZone;
            if (cell.MoveZone != firstMoveZone)
                newMovement = true;
        }

        var unconsumed = body.Remaining + (ReferenceEquals(body, outer) ? 0 : outer.Remaining);

        return new DlmMap
        {
            Version = version,
            Id = id,
            Encrypted = encrypted,
            EncryptionVersion = encryptionVersion,
            RelativeId = relativeId,
            MapType = mapType,
            SubAreaId = subAreaId,
            TopNeighbourId = top,
            BottomNeighbourId = bottom,
            LeftNeighbourId = left,
            RightNeighbourId = right,
            ShadowBonusOnEntities = shadowBonus,
            BackgroundRed = red,
            BackgroundGreen = green,
            BackgroundBlue = blue,
            ZoomScale = zoomScale,
            ZoomOffsetX = zoomX,
            ZoomOffsetY = zoomY,
            UseLowPassFilter = lowPass,
            UseReverb = reverb,
            PresetId = presetId,
            BackgroundFixtures = backgrounds,
            ForegroundFixtures = foregrounds,
            UnusedHeaderValue = unused,
            GroundCrc = groundCrc,
            Layers = layers,
            Cells = cells,
            IsUsingNewMovementSystem = newMovement,
            UnconsumedBytes = unconsumed,
        };
    }

    private static List<MapFixture> ReadFixtures(DataReader reader)
    {
        var count = reader.ReadSByte();
        var fixtures = new List<MapFixture>(Math.Max(0, (int)count));
        for (var i = 0; i < count; i++)
            fixtures.Add(MapFixture.Read(reader));
        return fixtures;
    }

    /// <summary>Column/row of a cell in the 14-wide staggered grid.</summary>
    public static (int X, int Y) CellCoords(int cellId) => (cellId % MapWidth, cellId / MapWidth);
}

/// <summary>A background or foreground picture of a map.</summary>
public sealed record MapFixture(
    int FixtureId, short OffsetX, short OffsetY, short Rotation, short XScale, short YScale,
    sbyte RedMultiplier, sbyte GreenMultiplier, sbyte BlueMultiplier, byte Alpha)
{
    /// <summary>The client's (sign-extended) OR of the three multipliers.</summary>
    public int Hue => (int)RedMultiplier | (int)GreenMultiplier | (int)BlueMultiplier;

    internal static MapFixture Read(DataReader r)
    {
        var id = r.ReadInt();
        var x = r.ReadShort();
        var y = r.ReadShort();
        var rotation = r.ReadShort();
        var xScale = r.ReadShort();
        var yScale = r.ReadShort();
        return new MapFixture(id, x, y, rotation, xScale, yScale, r.ReadSByte(), r.ReadSByte(), r.ReadSByte(), r.ReadByte());
    }
}

/// <summary>A graphical layer (0 ground, 1 additional ground, 2 decor) with the cells that hold elements.</summary>
public sealed record MapLayer(int LayerId, IReadOnlyList<LayerCell> Cells)
{
    public const int Ground = 0;
    public const int AdditionalGround = 1;
    public const int Decor = 2;

    internal static MapLayer Read(DataReader r, int mapVersion)
    {
        var layerId = r.ReadInt();
        var count = r.ReadShort();
        var cells = new List<LayerCell>(Math.Max(0, (int)count));
        for (var i = 0; i < count; i++)
            cells.Add(LayerCell.Read(r, mapVersion));
        return new MapLayer(layerId, cells);
    }
}

/// <summary>The elements drawn on one cell of a layer.</summary>
public sealed record LayerCell(short CellId, IReadOnlyList<MapElement> Elements)
{
    internal static LayerCell Read(DataReader r, int mapVersion)
    {
        var cellId = r.ReadShort();
        var count = r.ReadShort();
        var elements = new List<MapElement>(Math.Max(0, (int)count));
        for (var i = 0; i < count; i++)
        {
            var type = r.ReadSByte();
            elements.Add(type switch
            {
                GraphicalElement.TypeId => GraphicalElement.Read(r, mapVersion),
                SoundElement.TypeId => SoundElement.Read(r),
                _ => throw new InvalidDataException($"Unknown element type {type} on cell {cellId}."),
            });
        }
        return new LayerCell(cellId, elements);
    }
}

public abstract record MapElement;

/// <summary>A sprite placed on a cell; <see cref="ElementId"/> points into elements.ele.</summary>
public sealed record GraphicalElement(
    uint ElementId,
    sbyte HueRed, sbyte HueGreen, sbyte HueBlue,
    sbyte ShadowRed, sbyte ShadowGreen, sbyte ShadowBlue,
    double OffsetX, double OffsetY, double PixelOffsetX, double PixelOffsetY,
    sbyte Altitude, uint Identifier) : MapElement
{
    public const int TypeId = 2;

    internal static GraphicalElement Read(DataReader r, int mapVersion)
    {
        var elementId = r.ReadUInt();
        sbyte hr = r.ReadSByte(), hg = r.ReadSByte(), hb = r.ReadSByte();
        sbyte sr = r.ReadSByte(), sg = r.ReadSByte(), sb = r.ReadSByte();
        double offsetX, offsetY, pixelX, pixelY;
        if (mapVersion <= 4)
        {
            offsetX = r.ReadSByte();
            offsetY = r.ReadSByte();
            pixelX = offsetX * DlmMap.CellHalfWidth;
            pixelY = offsetY * DlmMap.CellHalfHeight;
        }
        else
        {
            pixelX = r.ReadShort();
            pixelY = r.ReadShort();
            offsetX = pixelX / DlmMap.CellHalfWidth;
            offsetY = pixelY / DlmMap.CellHalfHeight;
        }
        var altitude = r.ReadSByte();
        var identifier = r.ReadUInt();
        return new GraphicalElement(elementId, hr, hg, hb, sr, sg, sb, offsetX, offsetY, pixelX, pixelY, altitude, identifier);
    }
}

/// <summary>An ambient sound source placed on a cell.</summary>
public sealed record SoundElement(
    int SoundId, short BaseVolume, int FullVolumeDistance, int NullVolumeDistance,
    short MinDelayBetweenLoops, short MaxDelayBetweenLoops) : MapElement
{
    public const int TypeId = 33;

    internal static SoundElement Read(DataReader r) =>
        new(r.ReadInt(), r.ReadShort(), r.ReadInt(), r.ReadInt(), r.ReadShort(), r.ReadShort());
}

/// <summary>Movement, sight and map-change data of one of the 560 cells.</summary>
public sealed record CellData(int CellId, int Floor, byte LosMov, sbyte Speed, byte MapChangeData, byte MoveZone)
{
    /// <summary>A floor byte of -128 marks an empty cell: nothing else is stored for it.</summary>
    public const int EmptyFloor = -1280;

    public bool IsEmpty => Floor == EmptyFloor;
    public bool Mov => (LosMov & 0x01) != 0;
    public bool Los => (LosMov & 0x02) != 0;
    public bool NonWalkableDuringFight => (LosMov & 0x04) != 0;
    public bool Red => (LosMov & 0x08) != 0;
    public bool Blue => (LosMov & 0x10) != 0;
    public bool FarmCell => (LosMov & 0x20) != 0;
    public bool Visible => (LosMov & 0x40) != 0;
    public bool NonWalkableDuringRP => (LosMov & 0x80) != 0;

    internal static CellData Read(DataReader r, int cellId, int mapVersion)
    {
        var floor = r.ReadSByte() * 10;
        if (floor == EmptyFloor)
            return new CellData(cellId, floor, 3, 0, 0, 0);
        var losMov = r.ReadByte();
        var speed = r.ReadSByte();
        var mapChange = r.ReadByte();
        var moveZone = mapVersion > 5 ? r.ReadByte() : (byte)0;
        return new CellData(cellId, floor, losMov, speed, mapChange, moveZone);
    }
}
