using System.Buffers.Binary;
using System.Text;

namespace Jondo.Wakfu.Protocol.Wire;

/// <summary>Writes the big endian primitives every Wakfu message is made of.</summary>
public sealed class WireWriter
{
    private byte[] _bytes = new byte[64];
    private int _length;

    public int Length => _length;

    public byte[] ToArray() => _bytes.AsSpan(0, _length).ToArray();

    public WireWriter Byte(int value)
    {
        Take(1)[0] = unchecked((byte)value);
        return this;
    }

    public WireWriter Bool(bool value) => Byte(value ? 1 : 0);

    public WireWriter Short(int value)
    {
        BinaryPrimitives.WriteInt16BigEndian(Take(2), unchecked((short)value));
        return this;
    }

    public WireWriter Int(int value)
    {
        BinaryPrimitives.WriteInt32BigEndian(Take(4), value);
        return this;
    }

    public WireWriter Long(long value)
    {
        BinaryPrimitives.WriteInt64BigEndian(Take(8), value);
        return this;
    }

    /// <summary>A date, in milliseconds, which the client reads by its own clock. Never write one as a mere number.</summary>
    public WireWriter Moment(long milliseconds) => Long(ClientTime.Shown(milliseconds));

    public WireWriter Moment(DateTimeOffset moment) => Moment(moment.ToUnixTimeMilliseconds());

    /// <summary>The year and the month of a date, by the clock of the client.</summary>
    public WireWriter Month(DateOnly month)
    {
        DateTime shown = ClientTime.Shown(month);
        return Short(shown.Year).Byte(shown.Month);
    }

    public WireWriter Double(double value) => Long(BitConverter.DoubleToInt64Bits(value));

    public WireWriter Float(float value)
    {
        BinaryPrimitives.WriteSingleBigEndian(Take(4), value);
        return this;
    }

    public WireWriter Raw(ReadOnlySpan<byte> bytes)
    {
        bytes.CopyTo(Take(bytes.Length));
        return this;
    }

    /// <summary>Bytes behind a 32 bit length.</summary>
    public WireWriter Block(ReadOnlySpan<byte> bytes) => Int(bytes.Length).Raw(bytes);

    /// <summary>UTF-8 text behind a one byte length.</summary>
    public WireWriter ShortText(string text)
    {
        byte[] bytes = Encoding.UTF8.GetBytes(text);
        if (bytes.Length > byte.MaxValue)
            throw new ArgumentException($"{bytes.Length} bytes do not fit behind a one byte length", nameof(text));
        return Byte(bytes.Length).Raw(bytes);
    }

    /// <summary>UTF-8 text behind a 16 bit length.</summary>
    public WireWriter Text(string text)
    {
        byte[] bytes = Encoding.UTF8.GetBytes(text);
        if (bytes.Length > ushort.MaxValue)
            throw new ArgumentException($"{bytes.Length} bytes do not fit behind a two byte length", nameof(text));
        return Short(bytes.Length).Raw(bytes);
    }

    /// <summary>UTF-8 text behind a 32 bit length.</summary>
    public WireWriter LongText(string text) => Block(Encoding.UTF8.GetBytes(text));

    private Span<byte> Take(int count)
    {
        if (_length + count > _bytes.Length)
            Array.Resize(ref _bytes, Math.Max(_bytes.Length * 2, _length + count));
        Span<byte> room = _bytes.AsSpan(_length, count);
        _length += count;
        return room;
    }
}
