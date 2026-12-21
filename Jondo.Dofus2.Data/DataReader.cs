using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;

namespace Jondo.Dofus2.Data;

/// <summary>
/// Big-endian cursor over an in-memory buffer, with the semantics of the Flash IDataInput
/// methods the client uses (readByte is signed, readUTF has a 16-bit length prefix).
/// </summary>
internal sealed class DataReader(ReadOnlyMemory<byte> data)
{
    private readonly ReadOnlyMemory<byte> _data = data;

    public int Position { get; set; }
    public int Length => _data.Length;
    public int Remaining => _data.Length - Position;

    private ReadOnlySpan<byte> Take(int count)
    {
        if (count < 0 || count > Remaining)
            throw new EndOfStreamException($"Tried to read {count} bytes at {Position} with {Remaining} left.");
        var span = _data.Span.Slice(Position, count);
        Position += count;
        return span;
    }

    public byte ReadByte() => Take(1)[0];
    public sbyte ReadSByte() => (sbyte)Take(1)[0];
    public bool ReadBoolean() => Take(1)[0] != 0;
    public short ReadShort() => BinaryPrimitives.ReadInt16BigEndian(Take(2));
    public ushort ReadUShort() => BinaryPrimitives.ReadUInt16BigEndian(Take(2));
    public int ReadInt() => BinaryPrimitives.ReadInt32BigEndian(Take(4));
    public uint ReadUInt() => BinaryPrimitives.ReadUInt32BigEndian(Take(4));
    public double ReadDouble() => BinaryPrimitives.ReadDoubleBigEndian(Take(8));
    public byte[] ReadBytes(int count) => Take(count).ToArray();
    public string ReadUTF() => Encoding.UTF8.GetString(Take(ReadUShort()));
    public string ReadUTFBytes(int count) => Encoding.UTF8.GetString(Take(count));
    public string ReadAscii(int count) => Encoding.ASCII.GetString(Take(count));
}

internal static class Zlib
{
    /// <summary>True when the buffer starts with a zlib header (CMF 0x78 and a valid check byte).</summary>
    public static bool HasHeader(ReadOnlySpan<byte> data) =>
        data.Length >= 2 && (data[0] & 0x0F) == 8 && ((data[0] << 8) | data[1]) % 31 == 0;

    public static byte[] Decompress(ReadOnlySpan<byte> data)
    {
        using var input = new MemoryStream(data.ToArray(), writable: false);
        using var zlib = new ZLibStream(input, CompressionMode.Decompress);
        using var output = new MemoryStream(data.Length * 4);
        zlib.CopyTo(output);
        return output.ToArray();
    }

    /// <summary>Inflates the buffer when it is zlib-compressed; returns it unchanged otherwise.</summary>
    public static byte[] DecompressIfNeeded(byte[] data) => HasHeader(data) ? Decompress(data) : data;
}
