#if !JONDO_MODERN_PROTOCOL
// The native BaK packets (lrm, lqz, hea, hdy) are 3.6.10.10 messages.
using Google.Protobuf;
using Google.Protobuf.WellKnownTypes;
using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Protocol.Game.Wire;
using Xunit;
using Wire = Jondo.Unity.Protocol.Game.Wire.Messages;

namespace Jondo.Unity.Tests.Economy;

public sealed class BakNativePacketTests
{
    /// <summary>The order a frame carries, or null: what the server's dispatch is handed.</summary>
    private static KamaExchangeOrderRequest? Read(byte[] frame)
    {
        try { return new GameCodec().Decode(frame).Content as KamaExchangeOrderRequest; }
        catch (System.Exception ex) when (ex is InvalidProtocolBufferException or GameConversionException) { return null; }
    }

    [Fact]
    public void Native_offer_packet_is_decoded_from_the_real_protobuf_wire_shape()
    {
        var request = new Wire.lrm
        {
            Gcuc = 650_000,
            Gcud = (Wire.lqz)4,
            Gcue = 650,
            Gcuf = 1_000,
        };
        var any = new Any
        {
            TypeUrl = "type.ankama.com/lrm",
            Value = ByteString.CopyFrom(request.ToByteArray()),
        };
        byte[] frame = new Wire.hea
        {
            Fllm = new Wire.hdy { Fllg = any, Fllh = -1 }
        }.ToByteArray();

        var decoded = Assert.IsType<KamaExchangeOrderRequest>(Read(frame));
        Assert.Equal(650_000, decoded.Kamas);
        Assert.Equal((KamaExchangeAction)4, decoded.Action);
        Assert.Equal(650, decoded.Rate);
        Assert.Equal(1_000, decoded.Ogrines);
    }

    [Fact]
    public void Native_kama_listing_uses_captured_action_three_and_exact_cost()
    {
        var request = new Wire.lrm
        {
            Gcuc = 65_000,
            Gcud = (Wire.lqz)3,
            Gcue = 650,
            Gcuf = 100
        };
        var any = new Any
        {
            TypeUrl = "type.ankama.com/lrm",
            Value = ByteString.CopyFrom(request.ToByteArray())
        };
        var frame = new Wire.hea { Fllm = new Wire.hdy { Fllg = any, Fllh = -1 } };
        var decoded = Assert.IsType<KamaExchangeOrderRequest>(Read(frame.ToByteArray()));
        Assert.Equal((KamaExchangeAction)3, decoded.Action);
        Assert.Equal(65_000, decoded.Kamas);
        Assert.Equal(100, decoded.Ogrines);
        Assert.Equal(650, decoded.Rate);
    }

    [Fact]
    public void Native_instant_ogrine_purchase_is_captured_action_six()
    {
        var request = new Wire.lrm
        {
            Gcuc = 65_000,
            Gcud = (Wire.lqz)6,
            Gcue = 650,
            Gcuf = 100
        };
        var frame = new Wire.hea
        {
            Fllm = new Wire.hdy
            {
                Fllg = new Any
                {
                    TypeUrl = "type.ankama.com/lrm",
                    Value = ByteString.CopyFrom(request.ToByteArray())
                },
                Fllh = -1
            }
        };
        var parsed = Assert.IsType<KamaExchangeOrderRequest>(Read(frame.ToByteArray()));
        Assert.Equal((KamaExchangeAction)6, parsed.Action);
        Assert.Equal(65_000, parsed.Kamas);
        Assert.Equal(650, parsed.Rate);
        Assert.Equal(100, parsed.Ogrines);
    }

    [Theory]
    [InlineData("type.ankama.com/kqo")]
    [InlineData("type.ankama.com/lrd")]
    [InlineData("type.ankama.com/lrn")]
    public void Non_bak_listing_packets_are_never_claimed(string alias)
    {
        var frame = new Wire.hea
        {
            Fllm = new Wire.hdy
            {
                Fllg = new Any { TypeUrl = alias, Value = ByteString.Empty },
                Fllh = -1,
            }
        };
        Assert.Null(Read(frame.ToByteArray()));
    }

    [Fact]
    public void Malformed_and_event_encoded_offers_are_rejected_without_processing()
    {
        Assert.Null(Read([0x12, 0xFF]));
        var eventFrame = new Wire.hea
        {
            Flll = new Wire.hdx
            {
                Fllb = new Any { TypeUrl = "type.ankama.com/lrm",
                    Value = ByteString.CopyFrom(new Wire.lrm
                    {
                        Gcuc = 650_000, Gcud = (Wire.lqz)4, Gcue = 650, Gcuf = 1_000
                    }.ToByteArray()) }
            }
        };
        Assert.Null(Read(eventFrame.ToByteArray()));
    }
}
#endif
