#if JONDO_PROTOCOL_DECEMBER
using Jondo.Unity.Protocol.Game.Wire;
using Xunit;

namespace Jondo.Unity.Protocol.Game.Tests;

public sealed class DecemberProtocolTests
{
    private readonly GameCodec _codec = new();

    [Fact]
    public void Choice_reads_position_from_tag_one_and_preserves_a_negative_request_uid()
    {
        // Message.request(2), uid(1), content(2); distinguish position from the raw tag 2.
        byte[] wire = Convert.FromHexString("122808F9FFFFFFFFFFFFFFFF01121B0A13747970652E616E6B616D612E636F6D2F6B75701204082A1001");
        Assert.Equal("3.8.2.5", GameCodec.JondoVersion);
        Assert.Equal(new GameFrame(new ChoiceSelectedRequest(42), -7), _codec.Decode(wire));
    }

    [Fact]
    public void Preset_reply_has_success_and_uid_but_no_projected_card()
    {
        // Message.response(1), uid(1), content(2); iht.is_success(2).
        byte[] wire = Convert.FromHexString("0A1D080712190A13747970652E616E6B616D612E636F6D2F69687412021001");
        var frame = new GameFrame(new CharacterPresetSetResponse(true, null), 7);
        Assert.Equal(wire, _codec.Encode(frame));
        Assert.Equal(frame, _codec.Decode(wire));
    }

    [Fact]
    public void Cosmetic_inventory_uids_are_packed_at_tag_one()
    {
        var envelope = _codec.ReadEnvelope(_codec.Encode(new(new CosmeticInventoryAddObjectsRequest([3, 5]), 0)));
        Assert.Equal("mbh", envelope.Alias);
        Assert.Equal(Convert.FromHexString("0A020305"), envelope.Content.Value.ToByteArray());
    }
}
#endif
