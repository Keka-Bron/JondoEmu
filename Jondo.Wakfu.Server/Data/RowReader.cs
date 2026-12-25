using System.Buffers.Binary;
using System.Text;

namespace Jondo.Wakfu.Server.Data;

/// <summary>
/// Reads the values of a data table, little endian. Every number is kept with a key added that moves on with each
/// value read, by where in the file the value is; texts and floats are as they are.
/// </summary>
public sealed class RowReader
{
    private readonly ReadOnlyMemory<byte> _bytes;
    private readonly int _step, _salt;
    private sbyte _key;

    internal RowReader(ReadOnlyMemory<byte> bytes, int table, int salt)
    {
        _bytes = bytes;
        _step = table;
        _salt = salt;
        _key = unchecked((sbyte)(table ^ salt));
    }

    public int Position { get; private set; }

    internal void MoveTo(int position, sbyte key) => (Position, _key) = (position, key);

    public sbyte Byte() => unchecked((sbyte)((sbyte)Next(1)[0] - _key));

    public bool Bool() => Byte() != 0;

    public short Short() => unchecked((short)(BinaryPrimitives.ReadInt16LittleEndian(Next(2)) - _key));

    public int Int() => unchecked(BinaryPrimitives.ReadInt32LittleEndian(Next(4)) - _key);

    public long Long() => unchecked(BinaryPrimitives.ReadInt64LittleEndian(Next(8)) - _key);

    public float Float() => BinaryPrimitives.ReadSingleLittleEndian(Next(4));

    public string Text() => Encoding.UTF8.GetString(Take(Int()));

    public double Double() => BinaryPrimitives.ReadDoubleLittleEndian(Next(8));

    public int[] Ints() => Many(Int);

    public long[] Longs() => Many(Long);

    public short[] Shorts() => Many(Short);

    public float[] Floats() => Many(Float);

    public sbyte[] Bytes() => Many(Byte);

    public string[] Texts() => Many(Text);

    /// <summary>A list: how many there are and then each.</summary>
    public T[] Many<T>(Func<T> one)
    {
        int count = Int();
        if (count < 0 || count > _bytes.Length - Position)
            throw new InvalidDataException($"a list of {count} at {Position} of {_bytes.Length}");
        if (count == 0)
            return [];
        var all = new T[count];
        for (int at = 0; at < all.Length; at++)
            all[at] = one();
        return all;
    }

    private ReadOnlySpan<byte> Next(int size)
    {
        _key = unchecked((sbyte)(_key + _step * Position + _salt));
        return Take(size);
    }

    private ReadOnlySpan<byte> Take(int size)
    {
        if (size < 0 || size > _bytes.Length - Position)
            throw new InvalidDataException($"a value of {size} bytes at {Position} of {_bytes.Length}");
        ReadOnlySpan<byte> taken = _bytes.Span.Slice(Position, size);
        Position += size;
        return taken;
    }
}
