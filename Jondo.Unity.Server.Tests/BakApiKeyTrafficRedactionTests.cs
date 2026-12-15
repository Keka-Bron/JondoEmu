using System.Text;
using Google.Protobuf;
using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Protocol.Game.Wire;
using Jondo.Unity.Server.Diagnostics;
using Xunit;

namespace Jondo.Unity.Server.Tests;

public sealed class BakApiKeyTrafficRedactionTests
{
    [Theory]
    [InlineData(false, "opaque-launch.q+/=token!123")]
    [InlineData(true, "opaque-launch.q+/=token!123")]
    [InlineData(false, "session-\u00e9-nonhex!")]
    [InlineData(true, "session-\u00e9-nonhex!")]
    public void Real_key_events_hide_opaque_credentials_in_every_diagnostic_rendering(bool twin, string token)
    {
        var codec = new GameCodec();
        byte[] actual = codec.Encode(new GameFrame(Key(twin, token)));
        byte[] before = (byte[])actual.Clone();

        byte[] shown = TrafficRedaction.Scrub(actual, actual.Length);

        Assert.NotSame(actual, shown);
        Assert.Equal(before, actual);
        Assert.Equal(actual.Length, shown.Length);
        Assert.Equal(token, Token(codec.Decode(actual).Content));
        Assert.Equal(new string('x', Encoding.UTF8.GetByteCount(token)), Token(codec.Decode(shown).Content));
        Assert.True(GameTrafficFormatter.TryFormat(shown, out string name, out string fields));
        Assert.Equal(twin ? nameof(BakApiKeyTwinEvent) : nameof(BakApiKeyEvent), name);
        Assert.DoesNotContain(token, fields);
        AssertNoCredential(shown, token);
    }

    [Fact]
    public void Unknown_fields_and_reordered_any_fields_remain_intact_while_all_token_values_are_masked()
    {
        const string first = "first.opaque/credential", last = "second+opaque=credential";
        byte[] typeUrl = Encoding.UTF8.GetBytes(GameBindings.EncodePayload(new BakApiKeyEvent("")).TypeUrl);
        byte[] payload = Join(Bytes(1, Encoding.UTF8.GetBytes(first)), Bytes(9, Encoding.UTF8.GetBytes("public-note")),
            Bytes(1, Encoding.UTF8.GetBytes(last)));
        // Independent protobuf construction: duplicate token fields and value before type_url.
        byte[] any = Join(Bytes(2, payload), Bytes(1, typeUrl), Bytes(8, Encoding.UTF8.GetBytes("any-note")));
        // hea.flll (Event) is tag 1; tag 3 is a Response and cannot
        // legitimately contain the event payload being exercised here.
        byte[] actual = Bytes(1, Bytes(1, any));
        byte[] before = (byte[])actual.Clone();

        byte[] shown = TrafficRedaction.Scrub(actual, actual.Length);

        Assert.Equal(before, actual);
        Assert.Equal(actual.Length, shown.Length);
        Assert.Contains("public-note", Encoding.UTF8.GetString(shown));
        Assert.Contains("any-note", Encoding.UTF8.GetString(shown));
        Assert.Contains(Encoding.UTF8.GetString(typeUrl), Encoding.UTF8.GetString(shown));
        AssertNoCredential(shown, first);
        AssertNoCredential(shown, last);
        Assert.Equal(last, Token(new GameCodec().Decode(actual).Content));
        Assert.Equal(new string('x', last.Length), Token(new GameCodec().Decode(shown).Content));
    }

    [Fact]
    public void A_token_equal_to_the_public_type_url_does_not_mask_the_envelope()
    {
        var codec = new GameCodec();
        string typeUrl = GameBindings.EncodePayload(new BakApiKeyEvent("")).TypeUrl;
        byte[] actual = codec.Encode(new GameFrame(new BakApiKeyEvent(typeUrl)));

        byte[] shown = TrafficRedaction.Scrub(actual, actual.Length);

        Assert.Equal(typeUrl, GameBindings.ReadEnvelope(shown).Content.TypeUrl);
        Assert.Equal(new string('x', typeUrl.Length), Token(codec.Decode(shown).Content));
        Assert.Equal(typeUrl, Token(codec.Decode(actual).Content));
    }

    [Fact]
    public void Long_multibyte_lengths_are_masked_without_changing_the_envelope()
    {
        string token = "opaque/" + new string('q', 260) + "+credential";
        byte[] actual = new GameCodec().Encode(new GameFrame(new BakApiKeyTwinEvent(token)));

        byte[] shown = TrafficRedaction.Scrub(actual, actual.Length);

        Assert.Equal(actual.Length, shown.Length);
        Assert.Equal(new string('x', token.Length), Token(new GameCodec().Decode(shown).Content));
        AssertNoCredential(shown, token);
    }

    [Fact]
    public void Public_text_containing_a_key_type_url_is_not_treated_as_a_key_event()
    {
        string publicText = GameBindings.EncodePayload(new BakApiKeyEvent("")).TypeUrl;
        byte[] actual = new GameCodec().Encode(new GameFrame(new CharacterNameSuggestionEvent(publicText)));

        Assert.Same(actual, TrafficRedaction.Scrub(actual, actual.Length));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Empty_key_events_need_no_diagnostic_copy(bool twin)
    {
        byte[] actual = new GameCodec().Encode(new GameFrame(Key(twin, "")));

        Assert.Same(actual, TrafficRedaction.Scrub(actual, actual.Length));
    }

    [Fact]
    public void Only_the_requested_prefix_is_inspected_and_truncated_inputs_do_not_throw()
    {
        byte[] actual = new GameCodec().Encode(new GameFrame(new BakApiKeyEvent("opaque/synthetic-key")));
        byte[] before = (byte[])actual.Clone();
        byte[] prefixed = Join(Encoding.UTF8.GetBytes("public"), actual);

        Assert.Same(prefixed, TrafficRedaction.Scrub(prefixed, 6));
        for (int length = 0; length <= actual.Length; length++)
            _ = TrafficRedaction.Scrub(actual, length);
        Assert.Equal(before, actual);
    }

    private static GameEvent Key(bool twin, string token)
        => twin ? new BakApiKeyTwinEvent(token) : new BakApiKeyEvent(token);

    private static string Token(GamePayload value) => value switch
    {
        BakApiKeyEvent key => key.Token,
        BakApiKeyTwinEvent key => key.Token,
        _ => throw new InvalidOperationException("Expected a BAK key event.")
    };

    private static void AssertNoCredential(byte[] shown, string token)
    {
        byte[] secret = Encoding.UTF8.GetBytes(token);
        Assert.DoesNotContain(token, Encoding.UTF8.GetString(shown));
        Assert.DoesNotContain(Convert.ToHexString(secret), Convert.ToHexString(shown));
        Assert.DoesNotContain(Convert.ToBase64String(secret), Convert.ToBase64String(shown));
        // Decode a report's whole-frame Base64 too; substring alignment is not sufficient proof.
        Assert.True(Convert.FromBase64String(Convert.ToBase64String(shown)).AsSpan().IndexOf(secret) < 0);
    }

    private static byte[] Bytes(int number, byte[] value)
    {
        using var stream = new MemoryStream();
        using (var output = new CodedOutputStream(stream, leaveOpen: true))
        {
            output.WriteTag(number, WireFormat.WireType.LengthDelimited);
            output.WriteBytes(ByteString.CopyFrom(value));
            output.Flush();
        }
        return stream.ToArray();
    }

    private static byte[] Join(params byte[][] parts) => parts.SelectMany(part => part).ToArray();
}
