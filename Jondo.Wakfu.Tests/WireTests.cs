using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Protocol.Wire;

namespace Jondo.Wakfu.Tests;

public sealed class WireTests
{
    [Fact]
    public async Task A_frame_counts_its_own_header()
    {
        byte[] down = Frames.ToClient(428, [9, 8]);
        Assert.Equal([0, 0, 0, 8, 1, 172, 9, 8], down);
        byte[] up = Frames.ToServer(451, 8, [7]);
        Assert.Equal([0, 0, 0, 8, 8, 1, 195, 7], up);

        Frame read = (await Frames.ReadFromClientAsync(new MemoryStream(up)))!.Value;
        Assert.Equal((451, 8, 7), (read.Opcode, read.Channel, read.Body[0]));
        Assert.Null(await Frames.ReadFromClientAsync(new MemoryStream()));
        await Assert.ThrowsAsync<EndOfStreamException>(() => Frames.ReadFromClientAsync(new MemoryStream(up[..^1])));
    }

    [Fact]
    public void Parts_come_back_as_they_went()
    {
        Dictionary<int, byte[]> parts = SerialParts.Unpack(SerialParts.Pack((0, [1, 2]), (4, [5]), (9, [3])));
        Assert.Equal([0, 4, 9], parts.Keys.Order());
        Assert.Equal([1, 2], parts[0]);
        Assert.Equal([5], parts[4]);
        Assert.Equal([3], parts[9]);
        Assert.Throws<ArgumentException>(() => SerialParts.Pack((4, [])));
    }

    [Theory]
    [InlineData(2, 1)]
    [InlineData(5, 5)]
    [InlineData(121, 5)]
    public void Only_some_refusals_carry_a_number(int code, int length)
    {
        var writer = new WireWriter();
        new WorldLoginResult(code, null, 60).Write(writer);
        Assert.Equal(length, writer.Length);
    }
}
