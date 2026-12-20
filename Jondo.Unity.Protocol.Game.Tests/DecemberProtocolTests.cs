#if JONDO_PROTOCOL_DECEMBER
using Jondo.Unity.Protocol.Game.Wire;
using Xunit;

namespace Jondo.Unity.Protocol.Game.Tests;

public sealed class DecemberProtocolTests
{
    private readonly GameCodec _codec = new();

    [Fact]
    public void Choice_reads_selection_and_option_ids_and_preserves_a_negative_request_uid()
    {
        // Selection ID 42 is distinct from the chosen option ID 1.
        byte[] wire = Convert.FromHexString("122808F9FFFFFFFFFFFFFFFF01121B0A13747970652E616E6B616D612E636F6D2F6B75701204082A1001");
        Assert.Equal("3.8.2.5", GameCodec.JondoVersion);
        var frame = _codec.Decode(wire);
        Assert.Equal(-7, frame.Uid);
        var choice = Assert.IsType<ChoiceSelectedByIdRequest>(frame.Content);
        Assert.Equal(42, choice.SelectionId);
        Assert.Equal(1, Assert.Single(choice.SelectedChoiceIds));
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

    [Fact]
    public void Lineages_go_by_their_names()
    {
        // kwe: map lineage -> {experience 1, bonus 2, level 3} at tag 1, the followed one at tag 2.
        var lineages = new CharacterLineagesEvent(new Dictionary<int, CharacterLineage> { [5] = new(300000, null, 2) }, 5);
        var envelope = _codec.ReadEnvelope(_codec.Encode(new(lineages, null)));
        Assert.Equal("kwe", envelope.Alias);
        Assert.Equal(Convert.FromHexString("0A0A0805120608E0A71218021005"), envelope.Content.Value.ToByteArray());
        var back = Assert.IsType<CharacterLineagesEvent>(_codec.Decode(_codec.Encode(new(lineages, null))).Content);
        Assert.Equal(5, back.CurrentLineageId);
        Assert.Equal(new CharacterLineage(300000, null, 2), back.Lineages[5]);

        // lzi: the lineage picked, answered by lzo.
        Assert.Equal("lzi", _codec.ReadEnvelope(_codec.Encode(new(new LineageSelectRequest(7), 3))).Alias);
        Assert.Equal("lzo", _codec.ReadEnvelope(_codec.Encode(new(new LineageSelectResponse(LineageSelectResult.Success), 3))).Alias);
    }

    [Fact]
    public void A_zaap_asked_with_no_teleporter_open_carries_the_source_at_tag_two()
    {
        // hkc as the autopilot's zaap shortcut builds it: destination Zaap (tag 1, zero), source 5 (tag 2), the map (tag 3).
        var request = new TeleportRequest(191105026, TeleporterType.Zaap, TeleporterType.Unknown5);
        var envelope = _codec.ReadEnvelope(_codec.Encode(new(request, 4)));
        Assert.Equal("hkc", envelope.Alias);
        Assert.Equal(Convert.FromHexString("1005188290905B"), envelope.Content.Value.ToByteArray());
        Assert.Equal(request, Assert.IsType<TeleportRequest>(_codec.Decode(_codec.Encode(new(request, 4))).Content));
    }
}
#endif
