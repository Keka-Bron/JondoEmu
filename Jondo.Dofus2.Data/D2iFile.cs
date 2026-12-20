namespace Jondo.Dofus2.Data;

/// <summary>
/// A language file (i18n_xx.d2i): texts addressed by numeric id (the i18n fields of the d2o
/// files) and by UI key. The 2.x layout is an index of (id, offset) pairs followed by
/// (key, offset) pairs up to the end of the file; each offset points at a UTF string.
/// </summary>
public sealed class D2iFile
{
    private readonly byte[] _data;
    private readonly Dictionary<int, int> _textOffsets;
    private readonly Dictionary<string, int> _keyOffsets;

    private D2iFile(byte[] data, Dictionary<int, int> textOffsets, Dictionary<string, int> keyOffsets)
    {
        _data = data;
        _textOffsets = textOffsets;
        _keyOffsets = keyOffsets;
    }

    public IReadOnlyCollection<int> TextIds => _textOffsets.Keys;
    public IReadOnlyCollection<string> Keys => _keyOffsets.Keys;

    public static D2iFile Open(string path) => Parse(File.ReadAllBytes(path));

    public static D2iFile Parse(byte[] data)
    {
        var r = new DataReader(data);
        r.Position = r.ReadInt();
        var indexLength = r.ReadInt();
        var texts = new Dictionary<int, int>(indexLength / 8);
        for (var i = 0; i < indexLength; i += 8)
        {
            var id = r.ReadInt();
            texts[id] = r.ReadInt();
        }

        var keys = new Dictionary<string, int>(StringComparer.Ordinal);
        while (r.Remaining > 0)
        {
            var key = r.ReadUTF();
            keys[key] = r.ReadInt();
        }
        return new D2iFile(data, texts, keys);
    }

    public bool HasText(int id) => _textOffsets.GetValueOrDefault(id) != 0;

    public bool HasNamedText(string key) => _keyOffsets.GetValueOrDefault(key) != 0;

    /// <summary>Text of an i18n id, or null when the file has none.</summary>
    public string? GetText(int id) =>
        _textOffsets.TryGetValue(id, out var offset) && offset != 0 ? ReadAt(offset) : null;

    /// <summary>Text of a UI key (such as "ui.common.ok"), or null when the file has none.</summary>
    public string? GetNamedText(string key) =>
        _keyOffsets.TryGetValue(key, out var offset) && offset != 0 ? ReadAt(offset) : null;

    private string ReadAt(int offset) => new DataReader(_data) { Position = offset }.ReadUTF();
}
