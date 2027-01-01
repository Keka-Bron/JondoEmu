using System.Buffers.Binary;
using System.Text;

namespace Jondo.Wakfu.Protocol.Wire;

/// <summary>Reads the big endian primitives every Wakfu message is made of.</summary>
public sealed class WireReader(ReadOnlyMemory<byte> bytes)
{
    private int _position;

    public int Left => bytes.Length - _position;

    public byte Byte() => Take(1)[0];

    public bool Bool() => Byte() != 0;

    public short Short() => BinaryPrimitives.ReadInt16BigEndian(Take(2));

    public int Int() => BinaryPrimitives.ReadInt32BigEndian(Take(4));

    public long Long() => BinaryPrimitives.ReadInt64BigEndian(Take(8));

    /// <summary>A date, in milliseconds, that the client says by its own clock.</summary>
    public long Moment() => Long() is var said && said > ClientTime.First ? said - Ahead : said;

    /// <summary>How many milliseconds the clock of that client is ahead of the real one (ClientTime).</summary>
    public long Ahead { get; init; }

    public float Float() => BinaryPrimitives.ReadSingleBigEndian(Take(4));

    public byte[] Raw(int count) => Take(count).ToArray();

    public byte[] Rest() => Raw(Left);

    public byte[] Block() => Raw(Int());

    public string ShortText() => Encoding.UTF8.GetString(Take(Byte()));

    public string Text() => Encoding.UTF8.GetString(Take((ushort)Short()));

    public string LongText() => Encoding.UTF8.GetString(Take(Int()));

    private ReadOnlySpan<byte> Take(int count)
    {
        if (count < 0 || count > Left)
            throw new InvalidDataException($"{count} bytes wanted, {Left} left");
        ReadOnlySpan<byte> taken = bytes.Span.Slice(_position, count);
        _position += count;
        return taken;
    }
}
