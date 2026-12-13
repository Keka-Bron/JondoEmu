using Google.Protobuf;
using Jondo.Unity.Protocol.Game.Wire;
using Xunit;

namespace Jondo.Unity.Protocol.Game.Tests;

public sealed class ShopRemodelProtocolTests
{
    private static readonly GameCodec Codec = new();

    [Theory]
    [InlineData(0)]
    [InlineData(-42)]
    public void Native_selection_remodel_uses_outer_int64_id_and_indexed_colors(int uid)
    {
        const long id = 9_100_000_123;
        int[] colors = [0x01112233, 0x02445566, 0x03778899];
        byte[] palette = Write(writer => { foreach (int color in colors) writer.WriteInt32(color); });
        byte[] model = [.. Text(1, "Remodeled"), .. Var(2, 221), .. Msg(3, palette),
            .. Var(5, 28), .. Var(6, 1), .. Var(7, 8)];
        // kvj.f1 = lpg whose f3 is lpj. Native lpg.f2 stays zero; kvj.f2 owns the id.
        byte[] payload = [.. Msg(1, Msg(3, model)), .. Var(2, id)];
        var frame = Codec.Decode(CodecTests.Frame(2, "kvj", payload, uid));
        var request = Assert.IsType<CharacterSelectionWithRemodelRequest>(frame.Content);
        Assert.Equal(uid, frame.Uid);
        Assert.Equal(id, request.CharacterId);
        Assert.Equal(0, request.Character.Id);
        var body = Assert.IsType<CharacterComplementCaseCharacterRemodelingInformation>(request.Character.ComplementCase).Value;
        Assert.Equal(("Remodeled", 221, 28, Gender.Female, 8), (body.Name, body.Head, body.BodyId, body.Gender, body.BreedId));
        Assert.Equal(colors, body.Colors);
        Assert.Null(body.CharacterToRemodelInformation);
        var encoded = Codec.ReadEnvelope(Codec.Encode(frame));
        Assert.Equal(GameMessageKind.Request, encoded.Kind);
        Assert.Equal("kvj", encoded.Alias);
        Assert.Equal(uid, encoded.Uid);
        Assert.Equal(payload, encoded.Content.Value.ToByteArray());
        Assert.Throws<GameConversionException>(() => Codec.Decode(CodecTests.Frame(1, "kvj", payload)));
    }

    [Fact]
    public void Selection_remodel_requires_a_character_payload()
        => Assert.Throws<GameConversionException>(() => Codec.Decode(CodecTests.Frame(2, "kvj", Var(2, 91))));

    [Fact]
    public void Native_remodel_list_preserves_basic_cards_and_separate_pending_models()
    {
        const long id = 9_100_000_123;
        // kvq.f1 is the complete ordinary list. Each lpg still selects basic information (f1).
        byte[] look = [.. Msg(2, []), .. Msg(6, [.. Var(2, 3), .. Var(3, 1)]), .. Var(7, 8)];
        byte[] basic = [.. Msg(1, [.. Text(2, "Original"), .. Var(3, 77), .. Msg(4, look)]), .. Var(2, id)];
        byte[] other = [.. Msg(1, [.. Text(2, "Ordinary"), .. Var(3, 42), .. Msg(4, look)]), .. Var(2, id + 1)];
        byte[] palette = Write(writer => writer.WriteInt32(0x01112233));
        byte[] model = [.. Text(1, "Original"), .. Var(2, 221), .. Msg(3, palette),
            .. Msg(4, [.. Var(1, 16), .. Var(2, 23)]), .. Var(5, 28), .. Var(6, 1), .. Var(7, 8)];
        // kvq.f2 adds the pending lpg with remodel information (f3), using the same int64 id.
        byte[] pending = [.. Var(2, id), .. Msg(3, model)];
        byte[] payload = [.. Msg(1, basic), .. Msg(1, other), .. Msg(2, pending)];
        var frame = Codec.Decode(CodecTests.Frame(1, "kvq", payload));
        var message = Assert.IsType<CharacterListWithRemodelingEvent>(frame.Content);
        Assert.Null(frame.Uid);
        Assert.Equal(new[] { id, id + 1 }, message.Characters.Select(character => character.Id));
        Assert.All(message.Characters, character => Assert.IsType<CharacterComplementCaseCharacterBasicInformation>(character.ComplementCase));
        var ordinary = Assert.IsType<CharacterComplementCaseCharacterBasicInformation>(message.Characters[0].ComplementCase).Value;
        Assert.Equal("Original", ordinary.Name);
        Assert.Equal(77, ordinary.Level);
        var change = Assert.Single(message.CharactersToRemodel);
        Assert.Equal(id, change.Id);
        var remodeling = Assert.IsType<CharacterComplementCaseCharacterRemodelingInformation>(change.ComplementCase).Value;
        Assert.Equal(new CharacterToRemodelInformation(16, 23), remodeling.CharacterToRemodelInformation);
        Assert.Equal(new[] { 0x01112233 }, remodeling.Colors);
        var encoded = Codec.ReadEnvelope(Codec.Encode(frame));
        Assert.Equal(GameMessageKind.Event, encoded.Kind);
        Assert.Equal("kvq", encoded.Alias);
        Assert.Null(encoded.Uid);
        Assert.Equal(payload, encoded.Content.Value.ToByteArray());
        Assert.Throws<GameConversionException>(() => Codec.Decode(CodecTests.Frame(2, "kvq", payload, -42)));
    }

    private static byte[] Var(int field, long value) => Write(writer => { writer.WriteTag(field, WireFormat.WireType.Varint); writer.WriteInt64(value); });
    private static byte[] Text(int field, string value) => Msg(field, System.Text.Encoding.UTF8.GetBytes(value));
    private static byte[] Msg(int field, byte[] value) => Write(writer => { writer.WriteTag(field, WireFormat.WireType.LengthDelimited); writer.WriteBytes(ByteString.CopyFrom(value)); });
    private static byte[] Write(Action<CodedOutputStream> write)
    {
        using var stream = new MemoryStream();
        using (var writer = new CodedOutputStream(stream, leaveOpen: true)) write(writer);
        return stream.ToArray();
    }
}
