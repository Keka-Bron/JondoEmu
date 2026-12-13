using System;
using System.IO;

namespace Heroes;

/// <summary>
/// CharacterWorld's HTTP Look contract is CharacterLookBuilder.WriteLook's compatibility
/// format. It is not a native Game payload. Adapt that explicit contract before using
/// the December client's EntityLook parser.
/// </summary>
internal static class LegacyLookWire
{
    internal static byte[] ToDecember(ReadOnlySpan<byte> bytes) => Convert(bytes, false, 0);

    private static byte[] Convert(ReadOnlySpan<byte> bytes, bool attachment, int depth)
    {
        if (depth > 16) throw new InvalidDataException("Appearance attachments are too deeply nested.");
        using var output = new MemoryStream();
        int at = 0;
        while (at < bytes.Length)
        {
            ulong key = Read(bytes, ref at);
            int field = checked((int)(key >> 3)), wire = (int)(key & 7);
            int target = attachment ? field switch { 1 => 3, 3 => 1, 4 => 2, _ => 0 }
                : field switch { 1 => 3, 2 => 4, 3 => 7, 5 => 6, 6 => 1, 7 => 5, _ => 0 };
            if (target == 0) throw new InvalidDataException($"Unsupported compatibility appearance field {field}.");
            Write(output, (ulong)((target << 3) | wire));
            if (wire == 0) Write(output, Read(bytes, ref at));
            else if (wire == 2)
            {
                int size = checked((int)Read(bytes, ref at));
                if (size > bytes.Length - at) throw new InvalidDataException("Truncated appearance field.");
                var value = bytes.Slice(at, size);
                at += size;
                if (!attachment && field == 7 || attachment && field == 1)
                {
                    byte[] nested = Convert(value, !attachment, depth + 1);
                    Write(output, (ulong)nested.Length);
                    output.Write(nested, 0, nested.Length);
                }
                else { Write(output, (ulong)size); output.Write(value); }
            }
            else throw new InvalidDataException($"Unsupported appearance wire type {wire}.");
        }
        return output.ToArray();
    }

    private static ulong Read(ReadOnlySpan<byte> bytes, ref int at)
    {
        ulong value = 0;
        for (int shift = 0; shift < 64; shift += 7)
        {
            if (at >= bytes.Length) throw new InvalidDataException("Truncated appearance varint.");
            byte next = bytes[at++];
            if (shift == 63 && next > 1) throw new InvalidDataException("Invalid appearance varint.");
            value |= (ulong)(next & 127) << shift;
            if (next < 128) return value;
        }
        throw new InvalidDataException("Invalid appearance varint.");
    }

    private static void Write(Stream stream, ulong value)
    {
        while (value > 127) { stream.WriteByte((byte)((value & 127) | 128)); value >>= 7; }
        stream.WriteByte((byte)value);
    }
}
