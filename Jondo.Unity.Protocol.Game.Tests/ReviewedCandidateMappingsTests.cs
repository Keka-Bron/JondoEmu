#if !JONDO_MODERN_PROTOCOL || JONDO_PROTOCOL_DECEMBER
using Google.Protobuf;
using Jondo.Unity.Protocol.Game.Wire;
using Xunit;

namespace Jondo.Unity.Protocol.Game.Tests;

public sealed class ReviewedCandidateMappingsTests
{
    private readonly GameCodec codec = new();
#if JONDO_PROTOCOL_DECEMBER
    [Fact]
    public void Live_guild_journal_validation_capture_decodes_the_text_and_signed_request_id()
    {
        byte[] packet = Convert.FromHexString("124208FFFFFFFFFFFFFFFFFF0112350A13747970652E616E6B616D612E636F6D2F6A6A63121E0A1C54657374206C6F63616C2070726F746F636F6C6520332E382E322E35");
        var frame = codec.Decode(packet);
        Assert.Equal(-1, frame.Uid);
        Assert.Equal(new GuildBulletinSetRequest("Test local protocole 3.8.2.5"), frame.Content);
        Assert.Equal(packet, codec.Encode(new(new GuildBulletinSetRequest("Test local protocole 3.8.2.5"), -1)));
    }
#endif
#if JONDO_PROTOCOL_DECEMBER
    private const int EventTag = 3;
    private const string Equipment = "iuw", Modified = "iwt", Contact = "krx", Bulletin = "jkl", HouseUpdate = "jky", Contribution = "jmr";
    // Independent bytes: lld(position=63,item(uid=17,quantity=2,gid=91),favorite=true).
    private const string InventoryItem = "083F120620112802305B1801";
    private const string ContactPayload = "0A0C0A04303034321204546573741001";
    private const string NoticePayload = "0A130A0548656C6C6F1A06546573746572207B2811";
    private const string HousePayload = "0A061007182A2A00";
    private const string ContributionPayload = "08E8071804";
    private const string ContributionWithRawResult = "08E80710071804";
#else
    private const int EventTag = 1;
    private const string Equipment = "iuf", Modified = "iuy", Contact = "kpi", Bulletin = "jjf", HouseUpdate = "jjp", Contribution = "jle";
    // Independent bytes: lec(position=63,favorite=true,item(gid=91,quantity=2,uid=17)).
    private const string InventoryItem = "083F10012A06085B18022011";
    private const string ContactPayload = "0801120C0A0454657374120430303432";
    private const string NoticePayload = "0A130A0548656C6C6F107B1A065465737465722011";
    private const string HousePayload = "0A06102A20073A00";
    private const string ContributionPayload = "08E8071004";
    private const string ContributionWithRawResult = "08E80710041807";
#endif

    [Fact]
    public void Equipment_view_content_has_objects_and_kamas_at_the_native_ui_tags()
    {
        byte[] item = Convert.FromHexString(InventoryItem);
        byte[] payload = [0x0a, (byte)item.Length, .. item, 0x10, 123];
        var wire = Frame(Equipment, payload);
        var frame = codec.Decode(wire);
        var message = Assert.IsType<EquipmentViewContentEvent>(frame.Content);
        Assert.Null(frame.Uid);
        Assert.Equal(123, message.Kamas);
        AssertItem(Assert.Single(message.Objects));
        Assert.Equal(wire, codec.Encode(new(new EquipmentViewContentEvent([SampleItem()], 123))));
    }

    [Fact]
    public void Inventory_modification_preserves_the_native_inventory_object_contract()
    {
        byte[] item = Convert.FromHexString(InventoryItem);
        var wire = Frame(Modified, [0x0a, (byte)item.Length, .. item]);
        AssertItem(Assert.Single(Assert.IsType<InventoryObjectsModifiedEvent>(codec.Decode(wire).Content).Objects));
        Assert.Equal(wire, codec.Encode(new(new InventoryObjectsModifiedEvent([SampleItem()]))));
    }

    [Fact]
    public void Contact_removal_keeps_the_boolean_and_account_tag_distinct_after_rotation()
    {
        var wire = Frame(Contact, Convert.FromHexString(ContactPayload));
        var expected = new FriendDeletionResultEvent(true, new AccountTag("Test", "0042"));
        Assert.Equal(expected, codec.Decode(wire).Content);
        Assert.Equal(wire, codec.Encode(new(expected)));
    }

    [Fact]
    public void Failed_contact_removal_can_omit_the_account_tag()
    {
        var expected = new FriendDeletionResultEvent(false, null);
        Assert.Equal(expected, codec.Decode(Frame(Contact, [])).Content);
        Assert.Equal(Frame(Contact, []), codec.Encode(new(expected)));
    }

    [Fact]
    public void Guild_bulletin_keeps_the_reviewed_notice_timestamp_and_author()
    {
        var wire = Frame(Bulletin, Convert.FromHexString(NoticePayload));
        var expected = new GuildBulletinEvent(new SocialNoticeInformation("Hello", 123, "Tester", 17));
        Assert.Equal(expected, codec.Decode(wire).Content);
        Assert.Equal(wire, codec.Encode(new(expected)));
    }

    [Fact]
    public void Secondary_bulletin_data_stays_raw_without_an_invented_meaning()
    {
        byte[] payload = [.. Convert.FromHexString(NoticePayload), 0x12, 0x00];
        Assert.Equal(payload, codec.DecodeRawPayload(Bulletin, payload).ToByteArray());
        Assert.Equal("Hello", Assert.IsType<GuildBulletinEvent>(codec.Decode(Frame(Bulletin, payload)).Content).BulletinInfo!.Content);
        Assert.Null(Assert.IsType<GuildBulletinEvent>(codec.Decode(Frame(Bulletin, [])).Content).BulletinInfo);
    }

    [Fact]
    public void Guild_house_update_preserves_the_house_on_map_oneof_case()
    {
        var wire = Frame(HouseUpdate, Convert.FromHexString(HousePayload));
        var message = Assert.IsType<GuildHouseUpdateEvent>(codec.Decode(wire).Content);
        Assert.Equal(42, message.House.HouseId);
        Assert.Equal(7, message.House.ModelId);
        var onMap = Assert.IsType<HouseInformationCaseHouseOnMap>(message.House.InformationCase);
        Assert.Empty(onMap.Value.DoorsOnMap);
        Assert.Empty(onMap.Value.HousesInformation);
        var expected = new GuildHouseUpdateEvent(new House(42, 7, new HouseInformationCaseHouseOnMap(new HouseOnMap([], []))));
        Assert.Equal(wire, codec.Encode(new(expected)));
    }

    [Fact]
    public void Guild_house_update_does_not_invent_a_required_house_or_case()
        => Assert.Throws<GameConversionException>(() => codec.Decode(Frame(HouseUpdate, [])));

    [Fact]
    public void Contribution_counter_moves_from_tag_two_to_tag_three()
    {
        var expected = new GuildContributionResultEvent(1000, 4);
        var wire = Frame(Contribution, Convert.FromHexString(ContributionPayload));
        Assert.Equal(expected, codec.Decode(wire).Content);
        Assert.Equal(wire, codec.Encode(new(expected)));
    }

    [Fact]
    public void Unreviewed_contribution_result_enum_stays_raw()
    {
        byte[] payload = Convert.FromHexString(ContributionWithRawResult);
        Assert.Equal(payload, codec.DecodeRawPayload(Contribution, payload).ToByteArray());
        Assert.Equal(new GuildContributionResultEvent(1000, 4), codec.Decode(Frame(Contribution, payload)).Content);
        Assert.Equal(Convert.FromHexString(ContributionPayload), codec.ReadEnvelope(codec.Encode(new(new GuildContributionResultEvent(1000, 4)))).Content.Value.ToByteArray());
    }

    private static ObjectItemInventory SampleItem() => new(63, true, new ObjectItem(91, [], 2, 17, []));
    private static void AssertItem(ObjectItemInventory item)
    {
        Assert.Equal(63, item.Position);
        Assert.True(item.Favorite);
        Assert.Equal(91, item.Item.Gid);
        Assert.Equal(17, item.Item.Uid);
        Assert.Equal(2, item.Item.Quantity);
        Assert.Empty(item.Item.Effects);
    }

    private static byte[] Frame(string alias, byte[] payload)
    {
        static byte[] Write(Action<CodedOutputStream> write)
        {
            using var stream = new MemoryStream();
            using (var output = new CodedOutputStream(stream, true)) { write(output); output.Flush(); }
            return stream.ToArray();
        }
        byte[] any = Write(o =>
        {
            o.WriteTag(1, WireFormat.WireType.LengthDelimited); o.WriteString("type.ankama.com/" + alias);
            if (payload.Length > 0) { o.WriteTag(2, WireFormat.WireType.LengthDelimited); o.WriteBytes(ByteString.CopyFrom(payload)); }
        });
        byte[] envelope = Write(o => { o.WriteTag(1, WireFormat.WireType.LengthDelimited); o.WriteBytes(ByteString.CopyFrom(any)); });
        return Write(o => { o.WriteTag(EventTag, WireFormat.WireType.LengthDelimited); o.WriteBytes(ByteString.CopyFrom(envelope)); });
    }
}
#endif
