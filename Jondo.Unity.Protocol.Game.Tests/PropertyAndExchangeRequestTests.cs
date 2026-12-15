using Jondo.Unity.Protocol.Game.Wire;
using Xunit;

namespace Jondo.Unity.Protocol.Game.Tests;

public sealed class PropertyAndExchangeRequestTests
{
    private readonly GameCodec _codec = new();

    [Fact]
    public void Trade_and_haven_bag_notices_keep_their_event_envelopes_and_fields()
    {
        void Event(GameEvent value, string alias, string hex)
        {
            var packet = _codec.Encode(new(value));
            var envelope = _codec.ReadEnvelope(packet);
            Assert.Equal(GameMessageKind.Event, envelope.Kind);
            Assert.Null(envelope.Uid);
            Assert.Equal(alias, envelope.Alias);
            Assert.Equal(Convert.FromHexString(hex), envelope.Content.Value.ToByteArray());
            Assert.Equal(value, _codec.Decode(packet).Content);
        }
        const long asker = 300000000001, asked = 290000000003;
        var who = new Character(9, new CharacterComplementCaseCharacterBasicInformation(new("A", 10, new CharacterBasicInformationComplementCaseNone())));
#if JONDO_PROTOCOL_DECEMBER
        Event(new ExchangePlayerRequestedEvent(asker, asked, ExchangeType.PlayerTrade), "kgu", "0883a8e3aab8081081f092cbdd082001");
        Event(new ExchangeStartedWithPodsEvent(asker, 25738, 16677, asked, 22439, 12117, ExchangeType.PlayerTrade), "kid",
            "08011081f092cbdd081883a8e3aab808208ac90128d55e30a7af0138a58201");
        Event(new HavenBagInvitationEvent(who, 30), "jcs", "081e120908091205080a120141");
        Event(new HavenBagInvitationAnswerEvent(who, false), "jbi", "0a0908091205080a120141");
        Event(new HavenBagEditStartedEvent(), "jbc", "");
        Event(new HavenBagEditFinishedEvent(), "jbj", "");
#elif JONDO_PROTOCOL_3_8_1_2
        Event(new ExchangePlayerRequestedEvent(asker, asked, ExchangeType.PlayerTrade), "kcq", "0881f092cbdd0810011883a8e3aab808");
        Event(new ExchangeStartedWithPodsEvent(asker, 25738, 16677, asked, 22439, 12117, ExchangeType.PlayerTrade), "kft",
            "0883a8e3aab808108ac901180120d55e3081f092cbdd0838a5820140a7af01");
        Event(new HavenBagInvitationEvent(who, 30), "jcp", "0a090a05280a3201411009101e");
        Event(new HavenBagInvitationAnswerEvent(who, false), "jda", "0a090a05280a3201411009");
        Event(new HavenBagEditStartedEvent(), "jck", "");
        Event(new HavenBagEditFinishedEvent(), "jbw", "");
#else
        Event(new ExchangePlayerRequestedEvent(asker, asked, ExchangeType.PlayerTrade), "kfz", "0881f092cbdd081083a8e3aab8082001");
        Event(new ExchangeStartedWithPodsEvent(asker, 25738, 16677, asked, 22439, 12117, ExchangeType.PlayerTrade), "kbg",
            "108ac901180120a7af0128a582013081f092cbdd083883a8e3aab80840d55e");
        Event(new HavenBagInvitationEvent(who, 30), "jbh", "0a090a05120141180a1009101e");
        Event(new HavenBagInvitationAnswerEvent(who, false), "jat", "0a090a05120141180a1009");
        Event(new HavenBagEditStartedEvent(), "jbm", "");
        Event(new HavenBagEditFinishedEvent(), "jba", "");
#endif
    }

    private T Check<T>(T request, int uid, string alias, string hex) where T : GameRequest
    {
        var packet = _codec.Encode(new(request, uid));
        var envelope = _codec.ReadEnvelope(packet);
        Assert.Equal(alias, envelope.Alias);
        Assert.Equal(Convert.FromHexString(hex), envelope.Content.Value.ToByteArray());
        var decoded = _codec.Decode(packet);
        Assert.Equal(uid, decoded.Uid);
        return Assert.IsType<T>(decoded.Content);
    }

    [Theory]
    [InlineData(RealEstateOrder.PriceAsc)]
    [InlineData(RealEstateOrder.PriceDsc)]
    public void Estate_filters_keep_the_price_sort_and_each_numeric_filter(RealEstateOrder order)
    {
        bool desc = order == RealEstateOrder.PriceDsc;
        var request = new HousesToSellFiltersRequest(99, 2, 3, 4, 5, order);
#if JONDO_PROTOCOL_DECEMBER
        var decoded = Check(request, -17, "jba", "08041002" + (desc ? "1801" : "") + "200528033063");
#elif JONDO_PROTOCOL_3_8_1_2
        var decoded = Check(request, -17, "jbb", (desc ? "0801" : "") + "10021863200528043003");
#else
        var decoded = Check(request, -17, "jaj", "08631002180320042805" + (desc ? "3001" : ""));
#endif
        Assert.Equal(request, decoded);
    }

    [Fact]
    public void Sell_lines_keep_each_quantity_with_its_object_uid()
    {
        var request = new ExchangeObjectsSellRequest([new(2, 11), new(4, 12)]);
#if JONDO_PROTOCOL_DECEMBER
        var decoded = Check(request, 0, "kem", "0A041002200B0A041004200C");
#elif JONDO_PROTOCOL_3_8_1_2
        var decoded = Check(request, 0, "kgf", "0A040802100B0A040804100C");
#else
        var decoded = Check(request, 0, "kem", "12040802100B12040804100C");
#endif
        Assert.Equal(request.Objects.ToArray(), decoded.Objects.ToArray());
    }

    [Fact]
    public void Furniture_upload_preserves_placement_order_and_orientation()
    {
        var request = new HavenBagFurnitureRequest([new(13, 27, 2), new(15, 41, 1)]);
#if JONDO_PROTOCOL_DECEMBER
        var decoded = Check(request, -1, "jbm", "2206081B1002180D220608291001180F");
#elif JONDO_PROTOCOL_3_8_1_2
        var decoded = Check(request, -1, "jcj", "12060802101B200D120608011029200F");
#else
        var decoded = Check(request, -1, "jbg", "1206080D101B18021206080F10291801");
#endif
        Assert.Equal(request.Furniture.ToArray(), decoded.Furniture.ToArray());
    }
}
