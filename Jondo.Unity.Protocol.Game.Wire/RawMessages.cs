using System.Collections.Concurrent;
using System.Text.Json;
using Google.Protobuf;

namespace Jondo.Unity.Protocol.Game.Wire;

/// <summary>
/// The messages Jondo has no name for yet, told to a client of another version.
///
/// Some handlers still write and read their messages by the letters and field numbers of 3.6.10.10. Another
/// client has the same messages under other letters, with their fields renumbered. <c>Profiles/&lt;version&gt;/raw.json</c>
/// is that version's dictionary for them, and this is its only reader: the handlers do not change with the client.
/// A message or a field the dictionary lacks is left out and said once, never sent under a number it does not have.
/// </summary>
public static class RawMessages
{
    private const string Prefix = "type.ankama.com/";

    private sealed record Field(int To, string? Message, bool Map, Dictionary<long, long>? Values);
    private sealed record Message(string To, Dictionary<int, Field> Fields);

    private static readonly Dictionary<string, Message> Told = new();      // by the 3.6.10.10 letters
    private static readonly Dictionary<string, (string From, Message Shape)> Heard = new();
    private static readonly Dictionary<string, int[]> Envelope = new();
    private static readonly ConcurrentDictionary<string, byte> Said = new();

    /// <summary>What the dictionary lacks, the first time each thing is missed.</summary>
    public static event Action<string>? Missing;

    /// <summary>Whether this build speaks to a client the raw handlers were not written for.</summary>
    public static bool Available => Told.Count > 0;

    static RawMessages()
    {
        using var stream = typeof(RawMessages).Assembly.GetManifestResourceStream("raw.json");
        if (stream == null) return;
        using var book = JsonDocument.Parse(stream);
        foreach (var kind in book.RootElement.GetProperty("envelope").EnumerateObject())
            Envelope[kind.Name] = kind.Value.EnumerateArray().Select(x => x.GetInt32()).ToArray();
        foreach (var entry in book.RootElement.GetProperty("messages").EnumerateObject())
        {
            var fields = new Dictionary<int, Field>();
            foreach (var field in entry.Value.GetProperty("fields").EnumerateObject())
                fields[int.Parse(field.Name)] = Read(field.Value);
            Told[entry.Name] = new Message(entry.Value.GetProperty("to").GetString()!, fields);
        }
        foreach (var (from, message) in Told)
        {
            var back = new Dictionary<int, Field>();
            foreach (var (number, field) in message.Fields)
                back[field.To] = field with { To = number, Values = field.Values?.ToDictionary(x => x.Value, x => x.Key) };
            Heard[message.To] = (from, new Message(from, back));
        }
    }

    // 4 | "4 lgf" (a message) | "4 map lgf" (a map of them) | "4 14=13,16=15" (an enum with other numbers)
    private static Field Read(JsonElement value)
    {
        if (value.ValueKind == JsonValueKind.Number) return new Field(value.GetInt32(), null, false, null);
        var parts = value.GetString()!.Split(' ');
        int to = int.Parse(parts[0]);
        if (!parts[1].Contains('=')) return new Field(to, parts[^1], parts.Length == 3, null);
        return new Field(to, null, false, parts[1].Split(',').Select(x => x.Split('=')).ToDictionary(x => long.Parse(x[0]), x => long.Parse(x[1])));
    }

    /// <summary>A message the server says of its own accord. Null when this client's dictionary does not have it.</summary>
    public static byte[]? Event(string letters, ReadOnlySpan<byte> payload) => Frame("event", letters, payload, 0);

    /// <summary>The answer to the request with that id. Null when this client's dictionary does not have it.</summary>
    public static byte[]? Answer(string letters, ReadOnlySpan<byte> payload, long requestId) => Frame("response", letters, payload, requestId);

    /// <summary>A request as this client sends it, from its 3.6.10.10 letters: for whoever plays without the client. Null when the dictionary does not have it.</summary>
    public static byte[]? Ask(string letters, ReadOnlySpan<byte> payload, long requestId) => Frame("request", letters, payload, requestId);

    /// <summary>A frame of this client's as 3.6.10.10 would have sent it. Null when the dictionary does not have it.</summary>
    public static byte[]? Request(ReadOnlySpan<byte> frame)
    {
        if (Open(frame, Envelope["request"]) is not var (letters, payload, id) || !Heard.TryGetValue(letters, out var twin)) return null;
        return Wrap(2, 1, 2, twin.From, Translate(twin.From, twin.Shape, payload, heard: true), id);
    }

    private static byte[]? Frame(string kind, string letters, ReadOnlySpan<byte> payload, long id)
    {
        if (!Told.TryGetValue(letters, out var twin)) { Miss($"{letters} has no twin in {GameCodec.JondoVersion}"); return null; }
        var at = Envelope[kind];
        return Wrap(at[0], at[1], at.Length > 2 ? at[2] : 0, twin.To, Translate(letters, twin, payload, heard: false), id);
    }

    private static void Miss(string what)
    {
        if (Said.TryAdd(what, 0)) Missing?.Invoke(what);
    }

    private static byte[] Translate(string letters, Message shape, ReadOnlySpan<byte> payload, bool heard)
    {
        var input = new CodedInputStream(payload.ToArray());
        using var memory = new MemoryStream();
        var output = new CodedOutputStream(memory);
        while (input.ReadTag() is var tag and not 0)
        {
            int number = WireFormat.GetTagFieldNumber(tag);
            var type = WireFormat.GetTagWireType(tag);
            shape.Fields.TryGetValue(number, out var field);
            if (field == null) Miss(heard ? $"{letters}: field {number} of {Told[letters].To} is not known" : $"{letters}: field {number} has no twin in {GameCodec.JondoVersion}");
            else output.WriteTag(field.To, type);
            switch (type)
            {
                case WireFormat.WireType.Varint:
                    long value = input.ReadInt64();
                    if (field != null) output.WriteInt64(field.Values != null && field.Values.TryGetValue(value, out var other) ? other : value);
                    break;
                case WireFormat.WireType.Fixed64: { var v = input.ReadFixed64(); if (field != null) output.WriteFixed64(v); break; }
                case WireFormat.WireType.Fixed32: { var v = input.ReadFixed32(); if (field != null) output.WriteFixed32(v); break; }
                case WireFormat.WireType.LengthDelimited:
                    var bytes = input.ReadBytes();
                    if (field == null) break;
                    if (field.Message != null)
                        bytes = ByteString.CopyFrom(field.Map ? MapEntry(field.Message, bytes.Span, heard) : Inner(field.Message, bytes.Span, heard));
                    output.WriteBytes(bytes);
                    break;
                default: throw new InvalidDataException($"{letters}: wire type {type} in field {number}.");
            }
        }
        output.Flush();
        return memory.ToArray();
    }

    private static byte[] Inner(string letters, ReadOnlySpan<byte> payload, bool heard)
        => Told.TryGetValue(letters, out var told) ? Translate(letters, heard ? Heard[told.To].Shape : told, payload, heard) : payload.ToArray();

    /// <summary>A map travels as a list of pairs, 1 the key and 2 the value, in every version.</summary>
    private static byte[] MapEntry(string letters, ReadOnlySpan<byte> entry, bool heard)
        => Translate(letters, new Message(letters, new() { [1] = new(1, null, false, null), [2] = new(2, letters, false, null) }), entry, heard);

    private static byte[] Wrap(int root, int content, int idField, string letters, byte[] payload, long id)
    {
        using var any = new MemoryStream();
        var inside = new CodedOutputStream(any);
        inside.WriteTag(1, WireFormat.WireType.LengthDelimited); inside.WriteString(Prefix + letters);
        if (payload.Length > 0) { inside.WriteTag(2, WireFormat.WireType.LengthDelimited); inside.WriteBytes(ByteString.CopyFrom(payload)); }
        inside.Flush();
        using var body = new MemoryStream();
        var middle = new CodedOutputStream(body);
        middle.WriteTag(content, WireFormat.WireType.LengthDelimited); middle.WriteBytes(ByteString.CopyFrom(any.ToArray()));
        if (idField != 0) { middle.WriteTag(idField, WireFormat.WireType.Varint); middle.WriteInt64(id); }
        middle.Flush();
        using var frame = new MemoryStream();
        var outside = new CodedOutputStream(frame);
        outside.WriteTag(root, WireFormat.WireType.LengthDelimited); outside.WriteBytes(ByteString.CopyFrom(body.ToArray()));
        outside.Flush();
        return frame.ToArray();
    }

    private static (string Letters, byte[] Payload, long Id)? Open(ReadOnlySpan<byte> frame, int[] at)
    {
        try
        {
            if (Find(frame.ToArray(), at[0]).Bytes is not { } body || Find(body, at[1]).Bytes is not { } any || Find(any, 1).Bytes is not { } url) return null;
            string type = System.Text.Encoding.UTF8.GetString(url);
            if (!type.StartsWith(Prefix, StringComparison.Ordinal)) return null;
            return (type[Prefix.Length..], Find(any, 2).Bytes ?? [], Find(body, at[2]).Number);
        }
        catch (InvalidProtocolBufferException) { return null; }
    }

    private static (byte[]? Bytes, long Number) Find(byte[] message, int field)
    {
        var input = new CodedInputStream(message);
        while (input.ReadTag() is var tag and not 0)
        {
            if (WireFormat.GetTagFieldNumber(tag) != field) { input.SkipLastField(); continue; }
            if (WireFormat.GetTagWireType(tag) == WireFormat.WireType.LengthDelimited) return (input.ReadBytes().ToByteArray(), 0);
            if (WireFormat.GetTagWireType(tag) == WireFormat.WireType.Varint) return (null, input.ReadInt64());
            input.SkipLastField();
        }
        return (null, 0);
    }
}
