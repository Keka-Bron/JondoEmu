using System.Buffers.Binary;

namespace Jondo.Wakfu.Protocol.Wire;

/// <summary>
/// The container big objects (account, character) travel in: a table of numbered parts with the offset of each, then
/// the parts, each behind its own number. The client skips the parts it does not know.
/// </summary>
public static class SerialParts
{
    private const int EntrySize = 5;

    public static byte[] Pack(params (int Id, byte[] Data)[] parts)
    {
        WireWriter writer = new WireWriter().Byte(parts.Length);
        int offset = 1 + EntrySize * parts.Length;
        foreach ((int id, byte[] data) in parts)
        {
            if (data.Length == 0)
                throw new ArgumentException($"part {id} is empty", nameof(parts));
            writer.Byte(id).Int(offset);
            offset += 1 + data.Length;
        }
        foreach ((int id, byte[] data) in parts)
            writer.Byte(id).Raw(data);
        return writer.ToArray();
    }

    public static Dictionary<int, byte[]> Unpack(ReadOnlySpan<byte> bytes)
    {
        int count = bytes[0];
        Dictionary<int, byte[]> parts = [];
        for (int at = 0; at < count; at++)
        {
            int start = OffsetOf(bytes, at);
            int end = at + 1 < count ? OffsetOf(bytes, at + 1) : bytes.Length;
            parts[bytes[start]] = bytes[(start + 1)..end].ToArray();
        }
        return parts;
    }

    private static int OffsetOf(ReadOnlySpan<byte> bytes, int entry) =>
        BinaryPrimitives.ReadInt32BigEndian(bytes[(2 + entry * EntrySize)..]);
}
