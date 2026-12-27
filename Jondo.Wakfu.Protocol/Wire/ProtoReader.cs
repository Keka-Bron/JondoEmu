namespace Jondo.Wakfu.Protocol.Wire;

/// <summary>The fields of a protobuf message as they came: the numbers of each and what is inside of those that have length.</summary>
public sealed class ProtoReader
{
    private const int Varint = 0, Fixed64 = 1, Delimited = 2, Fixed32 = 5;

    private readonly List<(int Field, long Number, byte[]? Inside)> _fields = [];

    public ProtoReader(byte[] bytes)
    {
        int at = 0;
        long Next()
        {
            ulong value = 0;
            for (int shift = 0; ; shift += 7)
            {
                if (at >= bytes.Length || shift > 63)
                    throw new InvalidDataException("a protobuf number does not end");
                byte part = bytes[at++];
                value |= (ulong)(part & 0x7F) << shift;
                if (part < 0x80)
                    return unchecked((long)value);
            }
        }

        while (at < bytes.Length)
        {
            long tag = Next();
            int field = (int)(tag >> 3), size;
            switch ((int)tag & 7)
            {
                case Varint:
                    _fields.Add((field, Next(), null));
                    continue;
                case Delimited:
                    long length = Next();
                    if (length < 0 || length > bytes.Length - at)
                        throw new InvalidDataException("a protobuf field is longer than its message");
                    _fields.Add((field, 0, bytes[at..(at + (int)length)]));
                    at += (int)length;
                    continue;
                case Fixed64: size = 8; break;
                case Fixed32: size = 4; break;
                default: throw new InvalidDataException("a protobuf field of no known kind");
            }

            at += size;
        }
    }

    public long? Number(int field) => _fields.Where(each => each.Field == field && each.Inside is null).Select(each => (long?)each.Number).LastOrDefault();

    public IEnumerable<long> Numbers(int field) => _fields.Where(each => each.Field == field && each.Inside is null).Select(each => (long)each.Number);

    public string? Text(int field) =>
        _fields.LastOrDefault(each => each.Field == field && each.Inside is not null).Inside is { } bytes ? System.Text.Encoding.UTF8.GetString(bytes) : null;

    public IEnumerable<ProtoReader> Messages(int field) =>
        _fields.Where(each => each.Field == field && each.Inside is not null).Select(each => new ProtoReader(each.Inside!));
}
