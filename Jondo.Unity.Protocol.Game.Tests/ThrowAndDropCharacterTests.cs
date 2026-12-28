using Google.Protobuf;
using Google.Protobuf.WellKnownTypes;
using Jondo.Unity.Protocol.Game.Wire;
using Xunit;

namespace Jondo.Unity.Protocol.Game.Tests;

public sealed class ThrowAndDropCharacterTests
{
    private readonly GameCodec _codec = new();

    // Only the original jwe throw is captured (TymobotTests.Carry_and_throw_travel_as_50_and_51).
    // The other fixtures use the same actors and the respective profile's field numbers.
#if JONDO_PROTOCOL_DECEMBER
    // raw.json translates jwe 27 -> jwy 16 (throw) and 24 -> 39 (drop).
    private const string Alias = "jwy";
    private const byte EventKey = 0x1a;
    private const string Throw = "48f0ffffffffffffffff01b0023382010e08840210f3ffffffffffffffff01";
    private const string Drop = "48f0ffffffffffffffff01b00234ba020e10f3ffffffffffffffff01209102";
#elif JONDO_PROTOCOL_3_8_1_2
    // jwb: fyed (13) throws, fydv (5) drops.
    private const string Alias = "jwb";
    private const byte EventKey = 0x12;
    private const string Throw = "f001f0ffffffffffffffff018001336a0e08f3ffffffffffffffff01188402";
    private const string Drop = "f001f0ffffffffffffffff018001342a0e08910210f3ffffffffffffffff01";
#else
    private const string Alias = "jwe";
    private const byte EventKey = 0x0a;
    private const string Throw = "18f0ffffffffffffffff017033da010e08f3ffffffffffffffff01108402";
    private const string Drop = "18f0ffffffffffffffff017034c2010e10f3ffffffffffffffff01189102";
#endif

    [Fact]
    public void Throw_preserves_the_target_and_landing_cell()
        => AssertAction(Throw, new(-16, 51, new FightActionCaseThrowCharacter(new(-13, 260))));

    [Fact]
    public void Drop_preserves_the_target_and_drop_cell()
        => AssertAction(Drop, new(-16, 52, new FightActionCaseDropCharacter(new(-13, 273))));

    private void AssertAction(string hex, GameActionFightEvent action)
    {
        byte[] payload = Convert.FromHexString(hex);
        byte[] any = new Any { TypeUrl = "type.ankama.com/" + Alias, Value = ByteString.CopyFrom(payload) }.ToByteArray();
        byte[] wire = [EventKey, (byte)(any.Length + 2), 0x0a, (byte)any.Length, .. any];
        var expected = new GameFrame(action);
        Assert.Equal(expected, _codec.Decode(wire));

        var envelope = _codec.ReadEnvelope(_codec.Encode(expected));
        Assert.Equal(GameMessageKind.Event, envelope.Kind);
        Assert.Null(envelope.Uid);
        Assert.Equal(Alias, envelope.Alias);
        Assert.Equal(_codec.DecodeRawPayload(Alias, payload), _codec.DecodeRawPayload(Alias, envelope.Content.Value.Span));
    }
}
