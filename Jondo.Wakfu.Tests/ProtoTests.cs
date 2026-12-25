using System.Text;
using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Protocol.Wire;

namespace Jondo.Wakfu.Tests;

/// <summary>The protobuf blocks inside messages, byte by byte: the client refuses one that lacks a required field.</summary>
public class ProtoTests
{
    [Fact]
    public void Numbers_and_texts_are_packed_as_protobuf_does()
    {
        byte[] packed = new ProtoWriter().Number(1, 300).Flag(3, true).Text(2, "ab").Number(16, -1).ToArray();
        Assert.Equal(
            [0x08, 0xAC, 0x02, 0x18, 0x01, 0x12, 0x02, 0x61, 0x62,
             0x80, 0x01, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0x01], packed);
    }

    [Fact]
    public void A_place_without_difficulty_still_carries_every_required_field() =>
        Assert.Equal([0x08, 0, 0x10, 0, 0x18, 0, 0x20, 0, 0x28, 0, 0x30, 0, 0x40, 0], new PlaceDifficulty().Pack());

    [Fact]
    public void Builds_say_which_one_is_worn_even_the_first()
    {
        byte[] sheet = [0x08, 0, 0x12, 3, .. Encoding.UTF8.GetBytes("One"), 0x18, 1, 0x38, 0];
        Assert.Equal([0x08, 0, 0x12, (byte)sheet.Length, .. sheet], new BuildSheets(0, [new BuildSheet(0, "One", 1)]).Pack());
    }
}
