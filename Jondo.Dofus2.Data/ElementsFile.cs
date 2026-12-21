namespace Jondo.Dofus2.Data;

/// <summary>
/// elements.ele: the definitions of the graphical elements that maps place on their cells
/// (sprite id, origin, size, animation or entity look), plus the list of JPEG sprites.
/// </summary>
public sealed class ElementsFile
{
    private const byte Header = 69;

    private ElementsFile(int version, Dictionary<int, ElementData> elements, HashSet<int> jpgGfxIds, int unconsumed)
    {
        Version = version;
        Elements = elements;
        JpgGfxIds = jpgGfxIds;
        UnconsumedBytes = unconsumed;
    }

    public int Version { get; }
    public IReadOnlyDictionary<int, ElementData> Elements { get; }
    public IReadOnlySet<int> JpgGfxIds { get; }
    public int UnconsumedBytes { get; }

    public static ElementsFile Open(string path) => Parse(File.ReadAllBytes(path));

    public static ElementsFile Parse(byte[] data)
    {
        var r = new DataReader(Zlib.DecompressIfNeeded(data));
        if (r.ReadByte() != Header)
            throw new InvalidDataException("Not an elements.ele file.");
        int version = r.ReadSByte();
        var count = r.ReadUInt();
        var elements = new Dictionary<int, ElementData>((int)Math.Min(count, 1 << 20));
        for (var i = 0u; i < count; i++)
        {
            var id = r.ReadInt();
            var type = r.ReadSByte();
            elements[id] = ElementData.Read(r, id, type, version);
        }

        var jpg = new HashSet<int>();
        if (version >= 8)
        {
            var gfxCount = r.ReadInt();
            for (var i = 0; i < gfxCount; i++)
                jpg.Add(r.ReadInt());
        }
        return new ElementsFile(version, elements, jpg, r.Remaining);
    }

    public ElementData? Get(int id) => Elements.GetValueOrDefault(id);
}

public enum ElementKind
{
    Normal = 0,
    BoundingBox = 1,
    Animated = 2,
    Entity = 3,
    Particles = 4,
    Blended = 5,
}

public abstract record ElementData(int Id, ElementKind Kind)
{
    internal static ElementData Read(DataReader r, int id, int type, int version) => (ElementKind)type switch
    {
        ElementKind.Normal or ElementKind.BoundingBox => NormalElementData.Read(r, id, (ElementKind)type),
        ElementKind.Animated => AnimatedElementData.Read(r, id, version),
        ElementKind.Entity => EntityElementData.Read(r, id, version),
        ElementKind.Particles => new ParticlesElementData(id, r.ReadShort()),
        ElementKind.Blended => BlendedElementData.Read(r, id),
        _ => throw new InvalidDataException($"Unknown graphical element data type {type} for element {id}."),
    };
}

/// <summary>A static sprite (also used for bounding-box elements).</summary>
public record NormalElementData(
    int Id, ElementKind Kind, int GfxId, sbyte Height, bool HorizontalSymmetry,
    short OriginX, short OriginY, short SizeX, short SizeY) : ElementData(Id, Kind)
{
    internal static NormalElementData Read(DataReader r, int id, ElementKind kind) =>
        new(id, kind, r.ReadInt(), r.ReadSByte(), r.ReadBoolean(), r.ReadShort(), r.ReadShort(), r.ReadShort(), r.ReadShort());
}

public sealed record AnimatedElementData(NormalElementData Sprite, int MinDelay, int MaxDelay)
    : NormalElementData(Sprite with { Kind = ElementKind.Animated })
{
    internal static AnimatedElementData Read(DataReader r, int id, int version)
    {
        var sprite = NormalElementData.Read(r, id, ElementKind.Animated);
        // The client only stores the delays in version 4 files.
        return version == 4 ? new AnimatedElementData(sprite, r.ReadInt(), r.ReadInt()) : new AnimatedElementData(sprite, 0, 0);
    }
}

public sealed record BlendedElementData(NormalElementData Sprite, string BlendMode)
    : NormalElementData(Sprite with { Kind = ElementKind.Blended })
{
    internal static BlendedElementData Read(DataReader r, int id)
    {
        var sprite = NormalElementData.Read(r, id, ElementKind.Blended);
        return new BlendedElementData(sprite, r.ReadUTFBytes(r.ReadInt()));
    }
}

/// <summary>An animated character look placed as decor.</summary>
public sealed record EntityElementData(
    int Id, string EntityLook, bool HorizontalSymmetry, bool PlayAnimation, bool PlayAnimStatic,
    int MinDelay, int MaxDelay) : ElementData(Id, ElementKind.Entity)
{
    internal static EntityElementData Read(DataReader r, int id, int version)
    {
        var look = r.ReadUTFBytes(r.ReadInt());
        var symmetry = r.ReadBoolean();
        var playAnimation = version >= 7 && r.ReadBoolean();
        var playStatic = version >= 6 && r.ReadBoolean();
        int min = 0, max = 0;
        if (version >= 5)
        {
            min = r.ReadInt();
            max = r.ReadInt();
        }
        return new EntityElementData(id, look, symmetry, playAnimation, playStatic, min, max);
    }
}

public sealed record ParticlesElementData(int Id, short ScriptId) : ElementData(Id, ElementKind.Particles);
