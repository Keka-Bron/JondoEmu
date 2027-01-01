using System.Text;

namespace Jondo.Wakfu.Protocol.Wire;

/// <summary>
/// Writes the protobuf blocks some messages carry inside. Every field given is written, zeros too: most of theirs are
/// required, and the client throws the whole message away when one is missing.
/// </summary>
public sealed class ProtoWriter
{
    private const int VarintKind = 0;
    private const int BytesKind = 2;

    private readonly List<byte> _bytes = [];

    public byte[] ToArray() => [.. _bytes];

    /// <summary>An int32 or int64 field; a negative one takes ten bytes, as in any protobuf.</summary>
    public ProtoWriter Number(int field, long value) => Tag(field, VarintKind).Varint(unchecked((ulong)value));

    /// <summary>A date, in milliseconds, which the client reads by its own clock. Never write one as a mere number.</summary>
    public ProtoWriter Moment(int field, long milliseconds) => Number(field, ClientTime.Shown(milliseconds));

    public ProtoWriter Moment(int field, DateTimeOffset moment) => Moment(field, moment.ToUnixTimeMilliseconds());

    public ProtoWriter Flag(int field, bool value) => Number(field, value ? 1 : 0);

    public ProtoWriter Text(int field, string value) => Bytes(field, Encoding.UTF8.GetBytes(value));

    public ProtoWriter Message(int field, ProtoWriter message) => Bytes(field, message.ToArray());

    public ProtoWriter Bytes(int field, byte[] value)
    {
        Tag(field, BytesKind).Varint((ulong)value.Length);
        _bytes.AddRange(value);
        return this;
    }

    private ProtoWriter Tag(int field, int kind) => Varint((ulong)(field << 3 | kind));

    private ProtoWriter Varint(ulong value)
    {
        for (; value > 0x7F; value >>= 7)
            _bytes.Add((byte)(value | 0x80));
        _bytes.Add((byte)value);
        return this;
    }
}
