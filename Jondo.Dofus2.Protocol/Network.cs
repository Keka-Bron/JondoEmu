namespace Jondo.Dofus2.Protocol;

/// <summary>A Dofus 2.x network message: an id and a big-endian body.</summary>
public abstract class NetworkMessage
{
    public abstract ushort MessageId { get; }
    public virtual void Serialize(BigEndianWriter writer) { }
    public virtual void Deserialize(BigEndianReader reader) { }
    public override string ToString() => GetType().Name;
}

/// <summary>A structure inside a message; polymorphic fields carry its type id on the wire.</summary>
public abstract class NetworkType
{
    public abstract ushort TypeId { get; }
    public virtual void Serialize(BigEndianWriter writer) { }
    public virtual void Deserialize(BigEndianReader reader) { }
}

/// <summary>Messages and types by protocol id, filled by Registry.g.cs.</summary>
public static partial class ProtocolRegistry
{
    private static readonly Dictionary<ushort, Func<NetworkMessage>> Messages = Build<NetworkMessage>(FillMessages);
    private static readonly Dictionary<ushort, Func<NetworkType>> Types = Build<NetworkType>(FillTypes);

    static partial void FillMessages(Dictionary<ushort, Func<NetworkMessage>> map);
    static partial void FillTypes(Dictionary<ushort, Func<NetworkType>> map);

    private static Dictionary<ushort, Func<T>> Build<T>(Action<Dictionary<ushort, Func<T>>> fill)
    {
        var map = new Dictionary<ushort, Func<T>>();
        fill(map);
        return map;
    }

    public static int MessageCount => Messages.Count;
    public static int TypeCount => Types.Count;

    public static NetworkMessage? CreateMessage(ushort id) => Messages.TryGetValue(id, out var make) ? make() : null;
    public static NetworkType? CreateType(ushort id) => Types.TryGetValue(id, out var make) ? make() : null;
}

public static class ProtocolTypes
{
    public static T Create<T>(ushort typeId) where T : NetworkType =>
        ProtocolRegistry.CreateType(typeId) as T
        ?? throw new InvalidDataException($"Type id {typeId} is not a {typeof(T).Name}.");
}

/// <summary>
/// The 2.x frame: a 16-bit header (message id &lt;&lt; 2 | size of the length field),
/// then a 0 to 3 byte big-endian length, then the body.
/// </summary>
public static class MessageFraming
{
    public static byte[] Pack(NetworkMessage message)
    {
        var body = new BigEndianWriter();
        message.Serialize(body);
        var payload = body.ToArray();
        int lenType = payload.Length > 0xFFFF ? 3 : payload.Length > 0xFF ? 2 : payload.Length > 0 ? 1 : 0;
        var frame = new BigEndianWriter();
        frame.WriteUShort((ushort)(message.MessageId << 2 | lenType));
        switch (lenType)
        {
            case 1: frame.WriteByte((byte)payload.Length); break;
            case 2: frame.WriteUShort((ushort)payload.Length); break;
            case 3: frame.WriteByte((byte)(payload.Length >> 16)); frame.WriteUShort((ushort)payload.Length); break;
        }
        frame.WriteBytes(payload);
        return frame.ToArray();
    }

    /// <summary>
    /// Takes whole frames off the front of <paramref name="buffer"/>. Returns how many bytes were used;
    /// a partial frame at the end is left for the next call.
    /// </summary>
    public static int Unpack(ReadOnlySpan<byte> buffer, List<(ushort Id, byte[] Body)> frames)
    {
        int used = 0;
        while (buffer.Length - used >= 2)
        {
            int header = buffer[used] << 8 | buffer[used + 1];
            int lenType = header & 3;
            if (buffer.Length - used < 2 + lenType) break;
            int length = 0;
            for (int i = 0; i < lenType; i++) length = length << 8 | buffer[used + 2 + i];
            if (buffer.Length - used < 2 + lenType + length) break;
            frames.Add(((ushort)(header >> 2), buffer.Slice(used + 2 + lenType, length).ToArray()));
            used += 2 + lenType + length;
        }
        return used;
    }

    public static NetworkMessage? Read(ushort id, byte[] body)
    {
        var message = ProtocolRegistry.CreateMessage(id);
        message?.Deserialize(new BigEndianReader(body));
        return message;
    }
}
