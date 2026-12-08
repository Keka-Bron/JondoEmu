#if JONDO_PROTOCOL_3_8_2_5
using Google.Protobuf;
using Jondo.Unity.Protocol.Game.Wire;
using Xunit;

namespace Jondo.Unity.Protocol.Game.Tests;

public sealed class Release3825ProtocolTests
{
    private readonly GameCodec _codec = new();

    [Fact]
    public void Sub_entity_keeps_the_native_binding_index_category_and_recursive_look()
    {
        // ys.rxd passes lrx tag 2 as category, tag 1 as index and tag 3 as look.
        var child = new SubEntityInformation(new EntityLook([], 0, 2, [], [], []), 3, null, 7);
        var appearance = new SelectionCharacterAppearance(new EntityLook([0x01ABCDEF], 0, 1, [100], [42], [child]), 1,
            new SelectionAppearanceCaseIdentity(new(Gender.Male)));
        var basic = new SelectionCharacterBasic("Fixture", 1, new SelectionBasicCaseAppearance(appearance));
        var message = new CharacterSelectionListEvent([new(42, new SelectionCharacterCaseBasic(basic))]);
        var envelope = _codec.ReadEnvelope(_codec.Encode(new(message)));
        var raw = _codec.DecodeRawPayload("kyd", envelope.Content.Value.Span);
        var rawCharacter = First(raw, 1);
        var rawLook = Child(Child(Child(rawCharacter, 2), 5), 2);
        // ys.rxd iterates tag 1 through its Int16 skin-adder; tag 3 is split
        // into a color index (high byte) and an RGB value (low 24 bits).
        Assert.Equal(42, Values(rawLook, 1)[0]);
        Assert.Equal(0x01ABCDEF, Values(rawLook, 3)[0]);
        Assert.Equal(100, Values(rawLook, 6)[0]);
        Assert.Equal(Convert.FromHexString("080310071A022002"), First(rawLook, 5).ToByteArray());

        static IMessage Child(IMessage parent, int tag)
            => (IMessage)parent.Descriptor.FindFieldByNumber(tag).Accessor.GetValue(parent);
        static IMessage First(IMessage parent, int tag)
            => (IMessage)((System.Collections.IList)parent.Descriptor.FindFieldByNumber(tag).Accessor.GetValue(parent))[0]!;
        static System.Collections.IList Values(IMessage parent, int tag)
            => (System.Collections.IList)parent.Descriptor.FindFieldByNumber(tag).Accessor.GetValue(parent);
    }

    [Fact]
    public void The_selection_list_uses_the_reviewed_character_name_level_look_and_gender_paths()
    {
        var identity = new SelectionCharacterIdentity(Gender.Female);
        var look = new EntityLook([], 0, 1, [100], [], []);
        var appearance = new SelectionCharacterAppearance(look, 21, new SelectionAppearanceCaseIdentity(identity));
        var basic = new SelectionCharacterBasic("Demo", 200, new SelectionBasicCaseAppearance(appearance));
        var message = new CharacterSelectionListEvent([new(42, new SelectionCharacterCaseBasic(basic))]);
        // kyd.characters(1), loi.id(1)/basic(2), log.level(1)/name(2)/look(5),
        // loe.entity_look(2)/identity(5)/breed(6), lob.gender(5).
        byte[] body = Convert.FromHexString("0A1C082A121808C801120444656D6F2A0D120520013201642A0228013015");
        byte[] wire = Frame(3, "kyd", body, null);
        Assert.Equal(wire, _codec.Encode(new(message)));
        var decoded = Assert.IsType<CharacterSelectionListEvent>(_codec.Decode(wire).Content);
        var character = Assert.Single(decoded.Characters);
        Assert.Equal(42, character.Id);
        var decodedBasic = Assert.IsType<SelectionCharacterCaseBasic>(character.Content).Value;
        Assert.Equal("Demo", decodedBasic.Name);
        Assert.Equal(200, decodedBasic.Level);
        var decodedAppearance = Assert.IsType<SelectionBasicCaseAppearance>(decodedBasic.Content).Value;
        Assert.Equal(21, decodedAppearance.BreedId);
        Assert.Equal(1, decodedAppearance.Look.Bones);
        Assert.Equal(new[] { 100 }, decodedAppearance.Look.Scales);
        Assert.Equal(Gender.Female, Assert.IsType<SelectionAppearanceCaseIdentity>(decodedAppearance.Content).Value.Gender);
    }

    [Fact]
    public void The_selection_projection_rejects_an_unsupported_character_context()
    {
        // loi.remodel(3) is raw-only until its selection producer is ported.
        byte[] body = Convert.FromHexString("0A04082A1A00");
        Assert.Throws<GameConversionException>(() => _codec.Decode(Frame(3, "kyd", body, null)));
    }

    [Fact]
    public void Bootstrap_acknowledgements_are_events_in_branch_three()
    {
        Assert.Equal(Frame(3, "ksr", [], null), _codec.Encode(new(new AuthenticationTicketAcceptedEvent())));
        Assert.Equal(Frame(3, "ktd", [], null), _codec.Encode(new(new ServerSessionReadyEvent())));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-42)]
    [InlineData(int.MinValue)]
    [InlineData(int.MaxValue)]
    public void Identification_uses_request_branch_two_and_the_native_sender_fields(int uid)
    {
        Assert.Equal("3.8.2.5", GameCodec.JondoVersion);
        // erw.ymm sets ksq.gcyu from LocalizedStringUtilities (tag 1)
        // and ksq.gcyw from the connection ticket (tag 3). Tag 2 is raw-only.
        var expected = new GameFrame(new IdentificationRequest("test", "fr"), uid);
        byte[] wire = Frame(2, "ksq", Convert.FromHexString("0A0266721A0474657374"), uid);
        Assert.Equal(expected, _codec.Decode(wire));
        Assert.Equal(wire, _codec.Encode(expected));
        Assert.Throws<GameConversionException>(() => _codec.Decode(Frame(1, "ksq", Convert.FromHexString("0A0266721A0474657374"), uid)));
        Assert.Throws<GameConversionException>(() => _codec.Decode(Frame(3, "ksq", [], null)));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-7)]
    public void Response_branch_one_keeps_a_signed_uid_in_tag_one(int uid)
    {
        var envelope = _codec.ReadEnvelope(Frame(1, "ksr", [], uid));
        Assert.Equal(GameMessageKind.Response, envelope.Kind);
        Assert.Equal(uid, envelope.Uid);
        Assert.Equal("ksr", envelope.Alias);
    }

    [Fact]
    public void Event_branch_three_has_its_content_at_tag_one_and_no_uid()
    {
        var envelope = _codec.ReadEnvelope(Frame(3, "ksr", [], null));
        Assert.Equal(GameMessageKind.Event, envelope.Kind);
        Assert.Null(envelope.Uid);
        Assert.Equal("ksr", envelope.Alias);
    }

    [Fact]
    public void The_unmapped_boolean_array_is_retained_by_raw_decoding()
    {
        byte[] payload = Convert.FromHexString("0A026672120201001A0474657374");
        var raw = _codec.DecodeRawPayload("ksq", payload);
        var field = raw.Descriptor.FindFieldByNumber(2);
        var values = Assert.IsAssignableFrom<System.Collections.IList>(field.Accessor.GetValue(raw));
        Assert.Equal(2, values.Count);
        Assert.Equal(true, values[0]);
        Assert.Equal(false, values[1]);
        Assert.Equal(new IdentificationRequest("test", "fr"), _codec.Decode(Frame(2, "ksq", payload, 12)).Content);
    }

    [Fact]
    public void Missing_envelope_or_missing_Any_fails_instead_of_dispatching_a_default_request()
    {
        Assert.Throws<GameConversionException>(() => _codec.ReadEnvelope([]));
        Assert.Throws<GameConversionException>(() => _codec.ReadEnvelope(Convert.FromHexString("12020801")));
    }

    internal static byte[] Frame(int roleTag, string alias, byte[] payload, int? uid)
    {
        byte[] any = Write(o =>
        {
            o.WriteTag(1, WireFormat.WireType.LengthDelimited);
            o.WriteString("type.ankama.com/" + alias);
            if (payload.Length != 0) Message(o, 2, payload);
        });
        byte[] wrapper = Write(o =>
        {
            if (roleTag != 3 && uid is not null && uid != 0)
            {
                o.WriteTag(1, WireFormat.WireType.Varint);
                o.WriteInt32(uid.Value);
            }
            Message(o, roleTag == 3 ? 1 : 2, any);
        });
        return Write(o => Message(o, roleTag, wrapper));
    }

    private static void Message(CodedOutputStream o, int tag, byte[] value)
    {
        o.WriteTag(tag, WireFormat.WireType.LengthDelimited);
        o.WriteBytes(ByteString.CopyFrom(value));
    }

    private static byte[] Write(Action<CodedOutputStream> write)
    {
        using var buffer = new MemoryStream();
        using (var output = new CodedOutputStream(buffer, leaveOpen: true)) write(output);
        return buffer.ToArray();
    }
}
#endif
