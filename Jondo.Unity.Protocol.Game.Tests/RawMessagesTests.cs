#if JONDO_PROTOCOL_DECEMBER
using System.Text.Json;
using System.Text.RegularExpressions;
using Google.Protobuf;
using Jondo.Unity.Protocol.Game.Wire;
using Xunit;

namespace Jondo.Unity.Protocol.Game.Tests;

/// <summary>The messages written in the letters of 3.6.10.10, told to a 3.8.2.5 client and heard from it.</summary>
public sealed class RawMessagesTests
{
    private readonly GameCodec _codec = new();

    [Fact]
    public void This_build_has_the_dictionary() => Assert.True(RawMessages.Available);

    [Fact]
    public void An_event_arrives_under_its_new_letters_and_fields()
    {
        // jxz of 3.6.10.10: f1 the turn order, f2 the round.
        byte[] frame = RawMessages.Event("jxz", Convert.FromHexString("08051007"))!;
        Assert.Equal("jzd", _codec.ReadEnvelope(frame).Alias);
        Assert.Equal(new FightNewRoundEvent(5, 7), _codec.Decode(frame).Content);
    }

    [Theory]
    [InlineData(1, 1)]    // a trade between two players keeps its number
    [InlineData(14, 13)]  // what comes after the kind 3.8 dropped moves down
    [InlineData(22, 21)]
    public void An_enum_with_other_numbers_is_told_by_its_new_one(int before, int after)
    {
        byte[] frame = RawMessages.Event("kfz", [0x08, 0x0A, 0x10, 0x14, 0x20, (byte)before])!;
        var asked = Assert.IsType<ExchangePlayerRequestedEvent>(_codec.Decode(frame).Content);
        Assert.Equal((10L, 20L, after), (asked.SourceId, asked.TargetId, WireNumber(frame)));

        int WireNumber(byte[] bytes) => Varints(_codec.ReadEnvelope(bytes).Content.Value.ToByteArray())[4];
    }

    [Fact]
    public void A_request_is_heard_as_3_6_10_10_would_have_sent_it()
    {
        byte[] heard = RawMessages.Request(_codec.Encode(new GameFrame(new ExchangePlayerRequest(77), 9)))!;
        // Message.request(2): the content in 1, the id in 2; keu has the target in f2.
        Assert.Equal("121D0A190A13" + Convert.ToHexString("type.ankama.com/keu"u8) + "1202104D" + "1009", Convert.ToHexString(heard));
    }

    [Fact]
    public void Collector_preset_move_and_removal_reach_the_correct_legacy_requests()
    {
        // Translation retains field order: destination, source, preset for the move.
        var move = _codec.Encode(new GameFrame(new TaxCollectorPresetSpellMoveRequest("P", 3, 7), -9));
        var remove = _codec.Encode(new GameFrame(new TaxCollectorPresetSpellRemoveRequest("P", 3), 41));
        Assert.Equal(CodecTests.Frame(2, "hkw", [0x18, 7, 0x08, 3, 0x12, 1, 0x50], -9), RawMessages.Request(move));
        Assert.Equal(CodecTests.Frame(2, "hli", [0x08, 3, 0x12, 1, 0x50], 41), RawMessages.Request(remove));
    }

    [Fact]
    public void Collector_dialogue_preserves_present_zero_attack_value()
    {
        var present = RawMessages.Event("ion", [0x30, 0])!;
        var absent = RawMessages.Event("ion", [])!;
        Assert.Equal("1800", Convert.ToHexString(_codec.ReadEnvelope(present).Content.Value.ToByteArray()));
        Assert.Equal(0, Assert.IsType<TaxCollectorDialogQuestionEvent>(_codec.Decode(present).Content).PossibleAttack);
        Assert.Null(Assert.IsType<TaxCollectorDialogQuestionEvent>(_codec.Decode(absent).Content).PossibleAttack);
    }

    [Fact]
    public void An_answer_carries_the_id_of_its_request()
    {
        byte[] frame = RawMessages.Answer("jie", [], 41)!;
        Assert.Equal(41, _codec.ReadEnvelope(frame).Uid);
    }

    [Fact]
    public void The_calendar_keeps_its_dates_under_the_fields_the_window_parses()
    {
        static ByteString Text(string value) => ByteString.CopyFromUtf8(value);
        static byte[] Message(params (int Field, object Value)[] fields)
        {
            using var stream = new MemoryStream();
            using (var output = new CodedOutputStream(stream, leaveOpen: true))
                foreach (var (field, value) in fields)
                    if (value is int number) { output.WriteTag(field, WireFormat.WireType.Varint); output.WriteInt32(number); }
                    else
                    {
                        output.WriteTag(field, WireFormat.WireType.LengthDelimited);
                        output.WriteBytes(value as ByteString ?? ByteString.CopyFrom((byte[])value));
                    }
            return stream.ToArray();
        }
        // mdq of 3.6.10.10: a krosmic event (id, world event, end, start) and a festivity (start, end, calendar event).
        var krosmic = Message((1, Text("id")), (2, 5), (3, Text("end")), (4, Text("start")));
        var festivity = Message((1, Text("start")), (2, Text("end")), (3, 7));
        byte[] frame = RawMessages.Event("mdq", Message((2, krosmic), (3, festivity)))!;
        Assert.Equal("mgw", _codec.ReadEnvelope(frame).Alias);
        var said = Convert.ToHexString(_codec.ReadEnvelope(frame).Content.Value.ToByteArray());
        // fkq.bfry reads an event's start in f1, its id in f3 and its end in f4; a festivity's start in f2.
        foreach (var part in new[] { Message((1, Text("start"))), Message((2, 5)), Message((3, Text("id"))), Message((4, Text("end"))),
            Message((2, Text("start"))), Message((1, Text("end"))) })
            Assert.Contains(Convert.ToHexString(part), said);
    }

    [Fact]
    public void What_the_dictionary_lacks_is_said_once_and_never_sent()
    {
        var said = new List<string>();
        RawMessages.Missing += said.Add;
        Assert.Null(RawMessages.Event("zz0", []));
        Assert.Null(RawMessages.Event("zz0", []));
        Assert.Equal(["zz0 has no twin in 3.8.2.5"], said.Where(x => x.StartsWith("zz0")));
    }

    /// <summary>Both dictionaries name hundreds of messages: there, this one says what they say.</summary>
    [Fact]
    public void It_agrees_with_the_named_messages()
    {
        string wire = Wire();
        using var before = JsonDocument.Parse(File.ReadAllText(Path.Combine(wire, "Mappings", "game-3.6.10.10.json")));
        using var after = JsonDocument.Parse(File.ReadAllText(Path.Combine(wire, "Profiles", "3.8.2.5", "game.json")));
        using var raw = JsonDocument.Parse(File.ReadAllText(Path.Combine(wire, "Profiles", "3.8.2.5", "raw.json")));
        var oldNumbers = Numbers(Path.Combine(wire, "Schemas", "game-3.6.10.10.proto"));
        var newNumbers = Numbers(Path.Combine(wire, "Profiles", "3.8.2.5", "game.proto"));
        var named = after.RootElement.GetProperty("messages").EnumerateObject().ToLookup(x => x.Value.GetProperty("name").GetString()!);
        var table = raw.RootElement.GetProperty("messages");

        int checkedFields = 0;
        var wrong = new List<string>();
        foreach (var message in before.RootElement.GetProperty("messages").EnumerateObject())
        {
            string name = message.Value.GetProperty("name").GetString()!;
            if (named[name].Count() != 1 || !table.TryGetProperty(message.Name, out var told)) continue;
            var twin = named[name].Single();
            if (told.GetProperty("to").GetString() != twin.Name) { wrong.Add($"{name}: {message.Name} -> {twin.Name}"); continue; }
            if (!message.Value.TryGetProperty("fields", out var oldFields) || !twin.Value.TryGetProperty("fields", out var newFields)) continue;
            var to = newFields.EnumerateObject().ToDictionary(x => x.Value.GetString()!, x => newNumbers[twin.Name][x.Name]);
            foreach (var field in oldFields.EnumerateObject())
            {
                if (!to.TryGetValue(field.Value.GetString()!, out int number)) continue;
                int from = oldNumbers[message.Name][field.Name];
                string is_ = told.GetProperty("fields").TryGetProperty(from.ToString(), out var value) ? value.ToString().Split(' ')[0] : "nothing";
                checkedFields++;
                if (is_ != number.ToString()) wrong.Add($"{name}.{field.Value}: {from} -> {is_}, named {number}");
            }
        }
        Assert.Empty(wrong);
        Assert.True(checkedFields > 1000, $"only {checkedFields} fields compared");
    }

    private static Dictionary<int, int> Varints(byte[] payload)
    {
        var input = new CodedInputStream(payload);
        var values = new Dictionary<int, int>();
        while (input.ReadTag() is var tag and not 0) values[WireFormat.GetTagFieldNumber(tag)] = input.ReadInt32();
        return values;
    }

    private static Dictionary<string, Dictionary<string, int>> Numbers(string proto)
    {
        var all = new Dictionary<string, Dictionary<string, int>>();
        Dictionary<string, int>? current = null;
        foreach (string line in File.ReadLines(proto))
        {
            if (Regex.Match(line, @"^\s*message (\w+)") is { Success: true } message) all[message.Groups[1].Value] = current = new();
            else if (Regex.Match(line, @"^\s*enum ") is { Success: true }) current = null;
            else if (current != null && Regex.Match(line, @"\b(\w+)\s*=\s*(\d+)\s*;") is { Success: true } field)
                current[field.Groups[1].Value] = int.Parse(field.Groups[2].Value);
        }
        return all;
    }

    private static string Wire([System.Runtime.CompilerServices.CallerFilePath] string here = "")
    {
        for (var at = new DirectoryInfo(AppContext.BaseDirectory); at != null; at = at.Parent)
            if (Directory.Exists(Path.Combine(at.FullName, "Jondo.Unity.Protocol.Game.Wire", "Mappings"))) return Path.Combine(at.FullName, "Jondo.Unity.Protocol.Game.Wire");
        return Path.Combine(Path.GetDirectoryName(here)!, "..", "Jondo.Unity.Protocol.Game.Wire");
    }
}
#endif
