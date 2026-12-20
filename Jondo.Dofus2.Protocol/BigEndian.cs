using System.Buffers.Binary;
using System.Text;

namespace Jondo.Dofus2.Protocol;

/// <summary>Writes the big-endian layout of a Flash <c>ByteArray</c>.</summary>
public sealed class BigEndianWriter
{
    private readonly MemoryStream _stream = new();
    private readonly byte[] _scratch = new byte[8];

    public int Length => (int)_stream.Length;
    public byte[] ToArray() => _stream.ToArray();

    public void WriteByte(byte value) => _stream.WriteByte(value);
    public void WriteSByte(sbyte value) => _stream.WriteByte((byte)value);
    public void WriteBoolean(bool value) => _stream.WriteByte(value ? (byte)1 : (byte)0);
    public void WriteBytes(ReadOnlySpan<byte> value) => _stream.Write(value);

    public void WriteShort(short value) { BinaryPrimitives.WriteInt16BigEndian(_scratch, value); _stream.Write(_scratch, 0, 2); }
    public void WriteUShort(ushort value) { BinaryPrimitives.WriteUInt16BigEndian(_scratch, value); _stream.Write(_scratch, 0, 2); }
    public void WriteInt(int value) { BinaryPrimitives.WriteInt32BigEndian(_scratch, value); _stream.Write(_scratch, 0, 4); }
    public void WriteUInt(uint value) { BinaryPrimitives.WriteUInt32BigEndian(_scratch, value); _stream.Write(_scratch, 0, 4); }
    public void WriteDouble(double value) { BinaryPrimitives.WriteDoubleBigEndian(_scratch, value); _stream.Write(_scratch, 0, 8); }
    public void WriteFloat(float value) { BinaryPrimitives.WriteSingleBigEndian(_scratch, value); _stream.Write(_scratch, 0, 4); }

    /// <summary>Flash <c>writeUTF</c>: an unsigned 16-bit byte count, then UTF-8.</summary>
    public void WriteUTF(string? value)
    {
        var bytes = Encoding.UTF8.GetBytes(value ?? "");
        if (bytes.Length > ushort.MaxValue) throw new InvalidDataException("UTF string longer than 65535 bytes.");
        WriteUShort((ushort)bytes.Length);
        _stream.Write(bytes);
    }
}

/// <summary>Reads the big-endian layout of a Flash <c>ByteArray</c>.</summary>
public sealed class BigEndianReader(ReadOnlyMemory<byte> data)
{
    private readonly ReadOnlyMemory<byte> _data = data;
    public int Position { get; private set; }
    public int Remaining => _data.Length - Position;

    private ReadOnlySpan<byte> Take(int count)
    {
        if (count < 0 || Position + count > _data.Length)
            throw new EndOfStreamException($"Needed {count} bytes at {Position}, {Remaining} left.");
        var span = _data.Span.Slice(Position, count);
        Position += count;
        return span;
    }

    public byte ReadByte() => Take(1)[0];
    public sbyte ReadSByte() => (sbyte)Take(1)[0];
    public bool ReadBoolean() => Take(1)[0] != 0;
    public byte[] ReadBytes(int count) => Take(count).ToArray();
    public short ReadShort() => BinaryPrimitives.ReadInt16BigEndian(Take(2));
    public ushort ReadUShort() => BinaryPrimitives.ReadUInt16BigEndian(Take(2));
    public int ReadInt() => BinaryPrimitives.ReadInt32BigEndian(Take(4));
    public uint ReadUInt() => BinaryPrimitives.ReadUInt32BigEndian(Take(4));
    public double ReadDouble() => BinaryPrimitives.ReadDoubleBigEndian(Take(8));
    public float ReadFloat() => BinaryPrimitives.ReadSingleBigEndian(Take(4));
    public string ReadUTF() => Encoding.UTF8.GetString(Take(ReadUShort()));
}
