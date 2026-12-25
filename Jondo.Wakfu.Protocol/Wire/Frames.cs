using System.Buffers.Binary;

namespace Jondo.Wakfu.Protocol.Wire;

/// <summary>One message as it travels: its opcode and its body. Channel only exists on the way to the server.</summary>
public readonly record struct Frame(int Opcode, byte[] Body, byte Channel = 0);

/// <summary>
/// The two framings of the game link, both big endian and with a length that counts itself:
/// server to client is int32 length, int16 opcode, body; client to server adds one channel byte before the opcode.
/// </summary>
public static class Frames
{
    public const int ToClientHeader = 6;
    public const int ToServerHeader = 7;

    /// <summary>The client drops the link above this size.</summary>
    public const int LongestToClient = 1_638_350;

    /// <summary>Nothing a client sends comes near this; longer is not a Wakfu client.</summary>
    public const int LongestToServer = 1 << 20;

    public static byte[] ToClient(int opcode, ReadOnlySpan<byte> body)
    {
        int length = ToClientHeader + body.Length;
        if (length > LongestToClient)
            throw new ArgumentException($"message {opcode} is {length} bytes long", nameof(body));
        return new WireWriter().Int(length).Short(opcode).Raw(body).ToArray();
    }

    public static byte[] ToServer(int opcode, byte channel, ReadOnlySpan<byte> body) =>
        new WireWriter().Int(ToServerHeader + body.Length).Byte(channel).Short(opcode).Raw(body).ToArray();

    /// <summary>The next frame a client sent, or null when it closed the link between two of them.</summary>
    public static async Task<Frame?> ReadFromClientAsync(Stream stream, CancellationToken stop = default)
    {
        byte[] header = new byte[ToServerHeader];
        int read = await stream.ReadAtLeastAsync(header, header.Length, false, stop);
        if (read == 0)
            return null;
        if (read < header.Length)
            throw new EndOfStreamException();
        int length = BinaryPrimitives.ReadInt32BigEndian(header);
        if (length is < ToServerHeader or > LongestToServer)
            throw new InvalidDataException($"a frame of {length} bytes");
        byte[] body = new byte[length - ToServerHeader];
        await stream.ReadExactlyAsync(body, stop);
        return new Frame(BinaryPrimitives.ReadUInt16BigEndian(header.AsSpan(5)), body, header[4]);
    }

    /// <summary>The next frame a server sent, or null when it closed the link between two of them.</summary>
    public static async Task<Frame?> ReadFromServerAsync(Stream stream, CancellationToken stop = default)
    {
        byte[] header = new byte[ToClientHeader];
        int read = await stream.ReadAtLeastAsync(header, header.Length, false, stop);
        if (read == 0)
            return null;
        if (read < header.Length)
            throw new EndOfStreamException();
        int length = BinaryPrimitives.ReadInt32BigEndian(header);
        if (length is < ToClientHeader or > LongestToClient)
            throw new InvalidDataException($"a frame of {length} bytes");
        byte[] body = new byte[length - ToClientHeader];
        await stream.ReadExactlyAsync(body, stop);
        return new Frame(BinaryPrimitives.ReadUInt16BigEndian(header.AsSpan(4)), body);
    }
}
