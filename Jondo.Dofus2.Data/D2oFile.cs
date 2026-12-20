namespace Jondo.Dofus2.Data;

/// <summary>
/// A game data file (.d2o): self-describing class definitions followed by serialized objects
/// and an id index. Objects come back as dictionaries keyed by field name, with the class name
/// under <see cref="ClassKey"/>; vectors are lists and nested objects are dictionaries. i18n
/// fields hold the text id (an int) to look up in a <see cref="D2iFile"/>.
/// </summary>
public sealed class D2oFile
{
    public const string ClassKey = "__class";
    private const string Magic = "D2O";
    private const string SignedHeader = "AKSF";
    private const int NullObject = unchecked((int)0xAAAAAAAA);

    private readonly byte[] _data;
    private readonly int _contentOffset;
    private readonly int _indexPosition;
    private readonly Dictionary<int, int> _index;
    private readonly List<int> _ids;
    private readonly int _storedObjects;
    private readonly Dictionary<int, D2oClassDefinition> _classes;

    private D2oFile(string moduleName, byte[] data, int contentOffset, int indexPosition,
        Dictionary<int, int> index, List<int> ids, int storedObjects, Dictionary<int, D2oClassDefinition> classes)
    {
        _storedObjects = storedObjects;
        ModuleName = moduleName;
        _data = data;
        _contentOffset = contentOffset;
        _indexPosition = indexPosition;
        _index = index;
        _ids = ids;
        _classes = classes;
    }

    /// <summary>File name without extension (the client's module name), e.g. "Breeds".</summary>
    public string ModuleName { get; }

    public IReadOnlyDictionary<int, D2oClassDefinition> Classes => _classes;

    /// <summary>Object ids in index order.</summary>
    public IReadOnlyList<int> Ids => _ids;

    public int Count => _ids.Count;

    public static D2oFile Open(string path) =>
        Parse(File.ReadAllBytes(path), Path.GetFileNameWithoutExtension(path));

    public static D2oFile Parse(byte[] data, string moduleName = "")
    {
        var r = new DataReader(data);
        var contentOffset = 0;
        if (r.ReadAscii(Magic.Length) != Magic)
        {
            r.Position = 0;
            if (r.ReadUTF() != SignedHeader)
                throw new InvalidDataException("Malformed game data file.");
            r.ReadShort(); // signature format version
            var signatureLength = r.ReadInt();
            r.Position += signatureLength;
            contentOffset = r.Position;
            if (r.ReadAscii(Magic.Length) != Magic)
                throw new InvalidDataException("Malformed game data file.");
        }

        var indexPosition = contentOffset + r.ReadInt();
        r.Position = indexPosition;
        var indexLength = r.ReadInt();
        var index = new Dictionary<int, int>(indexLength / 8);
        var ids = new List<int>(indexLength / 8);
        for (var i = 0; i < indexLength; i += 8)
        {
            var key = r.ReadInt();
            var pointer = r.ReadInt();
            if (index.TryAdd(key, contentOffset + pointer))
                ids.Add(key);
            else
                index[key] = contentOffset + pointer;
        }

        var classes = new Dictionary<int, D2oClassDefinition>();
        var classCount = r.ReadInt();
        for (var i = 0; i < classCount; i++)
        {
            var classId = r.ReadInt();
            var name = r.ReadUTF();
            var package = r.ReadUTF();
            var fieldCount = r.ReadInt();
            var fields = new List<D2oField>(fieldCount);
            for (var f = 0; f < fieldCount; f++)
            {
                var fieldName = r.ReadUTF();
                fields.Add(new D2oField(fieldName, D2oFieldType.Read(r)));
            }
            classes[classId] = new D2oClassDefinition(classId, name, package, fields);
        }

        return new D2oFile(moduleName, data, contentOffset, indexPosition, index, ids, indexLength / 8, classes);
    }

    public bool Contains(int id) => _index.ContainsKey(id);

    public Dictionary<string, object?>? GetObject(int id)
    {
        if (!_index.TryGetValue(id, out var position))
            return null;
        var r = new DataReader(_data) { Position = position };
        return ReadClassInstance(r, r.ReadInt());
    }

    /// <summary>Every object, read one after another from the start of the data block.</summary>
    public IEnumerable<Dictionary<string, object?>> ReadAll()
    {
        var r = new DataReader(_data) { Position = _contentOffset + Magic.Length + 4 };
        for (var i = 0; i < _storedObjects; i++)
            yield return ReadClassInstance(r, r.ReadInt());
    }

    /// <summary>
    /// Reads every object in sequence and returns the number of bytes between the last object
    /// and the index (0 when the class definitions describe the data exactly).
    /// </summary>
    public int CheckLayout()
    {
        var r = new DataReader(_data) { Position = _contentOffset + Magic.Length + 4 };
        for (var i = 0; i < _storedObjects; i++)
            ReadClassInstance(r, r.ReadInt());
        return _indexPosition - r.Position;
    }

    private Dictionary<string, object?> ReadClassInstance(DataReader r, int classId)
    {
        if (!_classes.TryGetValue(classId, out var definition))
            throw new InvalidDataException($"Unknown class {classId} in {ModuleName}.d2o at {r.Position - 4}.");
        var result = new Dictionary<string, object?>(definition.Fields.Count + 1, StringComparer.Ordinal)
        {
            [ClassKey] = definition.Name,
        };
        foreach (var field in definition.Fields)
            result[field.Name] = ReadValue(r, field.Type);
        return result;
    }

    private object? ReadValue(DataReader r, D2oFieldType type)
    {
        switch (type.Kind)
        {
            case D2oFieldKind.Int: return r.ReadInt();
            case D2oFieldKind.Boolean: return r.ReadBoolean();
            case D2oFieldKind.String: return r.ReadUTF();
            case D2oFieldKind.Number: return r.ReadDouble();
            case D2oFieldKind.I18n: return r.ReadInt();
            case D2oFieldKind.UInt: return r.ReadUInt();
            case D2oFieldKind.Vector:
            {
                var count = r.ReadInt();
                if (count < 0 || count > r.Remaining)
                    throw new InvalidDataException($"Bad vector length {count} in {ModuleName}.d2o.");
                var list = new List<object?>(count);
                for (var i = 0; i < count; i++)
                    list.Add(ReadValue(r, type.ElementType!));
                return list;
            }
            case D2oFieldKind.Object:
            {
                var classId = r.ReadInt();
                return classId == NullObject ? null : ReadClassInstance(r, classId);
            }
            default:
                throw new InvalidDataException($"Unknown field kind {type.Kind}.");
        }
    }
}

public sealed record D2oClassDefinition(int Id, string Name, string PackageName, IReadOnlyList<D2oField> Fields)
{
    public string FullName => string.IsNullOrEmpty(PackageName) ? Name : $"{PackageName}.{Name}";
}

public sealed record D2oField(string Name, D2oFieldType Type);

public enum D2oFieldKind
{
    Int = -1,
    Boolean = -2,
    String = -3,
    Number = -4,
    I18n = -5,
    UInt = -6,
    Vector = -99,
    Object = 1,
}

/// <summary>
/// The type of a d2o field. A vector carries its AS3 type name and element type; an object
/// carries the declared class id (the actual class is written before each value).
/// </summary>
public sealed record D2oFieldType(D2oFieldKind Kind, string? VectorTypeName = null, D2oFieldType? ElementType = null, int ClassId = 0)
{
    internal static D2oFieldType Read(DataReader r)
    {
        var code = r.ReadInt();
        switch (code)
        {
            case >= -6 and <= -1:
                return new D2oFieldType((D2oFieldKind)code);
            case -99:
            {
                var name = r.ReadUTF();
                var element = Read(r);
                return new D2oFieldType(D2oFieldKind.Vector, name, element);
            }
            case > 0:
                return new D2oFieldType(D2oFieldKind.Object, ClassId: code);
            default:
                throw new InvalidDataException($"Unknown d2o field type {code}.");
        }
    }

    public override string ToString() => Kind switch
    {
        D2oFieldKind.Vector => VectorTypeName ?? $"Vector<{ElementType}>",
        D2oFieldKind.Object => $"Object({ClassId})",
        _ => Kind.ToString(),
    };
}
