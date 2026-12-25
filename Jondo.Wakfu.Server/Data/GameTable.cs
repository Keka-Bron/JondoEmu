using System.Buffers.Binary;
using System.IO.Compression;

namespace Jondo.Wakfu.Server.Data;

/// <summary>
/// One table of the client's game data (<c>contents/bdata/N.jar</c>): where each row is and how its key starts, some
/// indexes the server does not need, and the rows.
/// </summary>
public sealed class GameTable
{
    /// <summary>What the first number of the file lacks to be the salt of its keys.</summary>
    private const int SaltOffset = 756423;

    private readonly record struct Row(long Id, int Offset, int Size, sbyte Key);

    private readonly ReadOnlyMemory<byte> _rowBytes;
    private readonly Row[] _rows;
    private readonly int _salt;
    private readonly Lazy<Dictionary<long, Row>> _byId;

    private GameTable(TableId id, byte[] bytes)
    {
        Id = id;
        _salt = unchecked(BinaryPrimitives.ReadInt32LittleEndian(bytes) + SaltOffset);
        var reader = new RowReader(bytes, (int)id, _salt);
        reader.MoveTo(sizeof(int), unchecked((sbyte)((int)id ^ _salt)));

        _rows = new Row[reader.Int()];
        for (int at = 0; at < _rows.Length; at++)
            _rows[at] = new Row(reader.Long(), reader.Int(), reader.Int(), reader.Byte());
        for (int left = reader.Byte(); left > 0; left--)
            SkipIndex(reader);
        _rowBytes = bytes.AsMemory(reader.Position);
        _byId = new(() => _rows.ToDictionary(row => row.Id));
    }

    public TableId Id { get; }

    public int Count => _rows.Length;

    public static GameTable Open(string clientFolder, TableId id)
    {
        string file = Path.Combine(clientFolder, "contents", "bdata", $"{(int)id}.jar");
        using ZipArchive archive = ZipFile.OpenRead(file);
        ZipArchiveEntry entry = archive.GetEntry($"{(int)id}.bin") ?? throw new InvalidDataException($"{file} has no table in it");
        byte[] bytes = new byte[entry.Length];
        using Stream stream = entry.Open();
        stream.ReadExactly(bytes);
        return new GameTable(id, bytes);
    }

    /// <summary>One row by its number, which has to be read whole; null when there is no such row.</summary>
    public T? Find<T>(long id, Func<RowReader, T> read) where T : class =>
        _byId.Value.TryGetValue(id, out Row row)
            ? Take(new RowReader(_rowBytes, (int)Id, _salt), row, read, whole: true)
            : null;

    /// <param name="whole">Whether the reader takes the whole row; if so, one of another size is a wrong layout.</param>
    public IEnumerable<T> Rows<T>(Func<RowReader, T> read, bool whole = false)
    {
        var reader = new RowReader(_rowBytes, (int)Id, _salt);
        foreach (Row row in _rows)
            yield return Take(reader, row, read, whole);
    }

    private T Take<T>(RowReader reader, Row row, Func<RowReader, T> read, bool whole)
    {
        reader.MoveTo(row.Offset, row.Key);
        T made = read(reader);
        if (whole ? reader.Position != row.Offset + row.Size : reader.Position > row.Offset + row.Size)
            throw new InvalidDataException($"{Id} {row.Id}: {reader.Position - row.Offset} bytes read of {row.Size}");
        return made;
    }

    private static void SkipIndex(RowReader reader)
    {
        bool oneRowPerValue = reader.Bool();
        reader.Text();
        for (int left = reader.Int(); left > 0; left--)
        {
            reader.Long();
            for (int rows = oneRowPerValue ? 1 : reader.Int(); rows > 0; rows--)
                reader.Int();
        }
    }
}
