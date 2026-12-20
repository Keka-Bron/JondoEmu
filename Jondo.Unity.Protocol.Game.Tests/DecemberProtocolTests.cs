#if JONDO_PROTOCOL_DECEMBER
using Jondo.Unity.Protocol.Game.Wire;
using Xunit;

namespace Jondo.Unity.Protocol.Game.Tests;

public sealed class DecemberProtocolTests
{
    private readonly GameCodec _codec = new();

    [Fact]
    public void Native_lineage_selection_decodes_signed_uid_and_lineage_id()
    {
        // PlayerSpellUi.OnLineageSelected -> ggx.bksn -> lzi.ghyn/tag 1.
        byte[] wire = Convert.FromHexString("122608FFFFFFFFFFFFFFFFFF0112190A13747970652E616E6B616D612E636F6D2F6C7A6912020806");
        Assert.Equal(new GameFrame(new LineageSelectRequest(6), -1), _codec.Decode(wire));
    }

    [Theory]
    [InlineData(null, "0A090806120508960118031006")]
    [InlineData(0, "0A0B08061207089601100018031006")]
    [InlineData(25, "0A0B08061207089601101918031006")]
    public void Native_lineage_snapshot_preserves_map_keys_xp_level_and_optional_bonus(int? bonus, string payload)
    {
        // eud.zsa/lxp stores kwe.gdmr and gl.ncy reads kwc's XP/bonus/level.
        var envelope = _codec.ReadEnvelope(_codec.Encode(new(new CharacterLineagesEvent(
            new Dictionary<int, CharacterLineage> { [6] = new(150, bonus, 3) }, 6))));
        Assert.Equal("kwe", envelope.Alias);
        Assert.Equal(Convert.FromHexString(payload), envelope.Content.Value.ToByteArray());
    }

    [Theory]
    [InlineData("1006", 6)]
    [InlineData("1000", 0)]
    [InlineData("", null)]
    public void Creation_keeps_optional_lineage_tag_two_separate_from_raw_tag_three(string lineage, int? expected)
    {
        // Native creation: CharacterCreation.m_lineageId -> dgb+48 -> ers.hlt -> llk.ctlw.
        // llk.ctlw is gfop/tag 2. Raw tag 3 deliberately differs (9).
        byte[] modeling = [.. Convert.FromHexString(lineage), 0x18, 9, 0x22, 4, (byte)'T', (byte)'e', (byte)'s', (byte)'t', 0x50, 21];
        byte[] payload = [0x0a, (byte)modeling.Length, .. modeling];
        byte[] any = [0x0a, 19, .. System.Text.Encoding.UTF8.GetBytes("type.ankama.com/kxs"), 0x12, (byte)payload.Length, .. payload];
        byte[] request = [0x08, 37, 0x12, (byte)any.Length, .. any];
        byte[] wire = [0x12, (byte)request.Length, .. request];
        var creation = Assert.IsType<CharacterCreationRequest>(_codec.Decode(wire).Content);
        Assert.Equal(expected, creation.ModelingInformation.LineageId);
        Assert.Equal("Test", creation.ModelingInformation.Name);
        Assert.Equal(21, creation.ModelingInformation.BreedId);
        Assert.Equal(37, _codec.Decode(wire).Uid);
    }

    [Theory]
    [InlineData(0, GuildInformationType.InfoGeneral)]
    [InlineData(1, GuildInformationType.InfoMembers)]
    [InlineData(4, GuildInformationType.InfoHouses)]
    public void Guild_tabs_use_jjh_tag_one_and_preserve_request_uid(int value, GuildInformationType expected)
    {
        // Independent December envelope: request(uid=37, Any(jjh, information_type at tag 1)).
        byte[] wire = [0x12, 0x1d, 0x08, 37, 0x12, 0x19, 0x0a, 0x13,
            .. System.Text.Encoding.UTF8.GetBytes("type.ankama.com/jjh"), 0x12, 0x02, 0x08, (byte)value];
        Assert.Equal(new GameFrame(new GuildInformationRequest(expected), 37), _codec.Decode(wire));
    }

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
