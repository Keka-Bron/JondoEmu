using Jondo.Unity.Protocol.Game.Wire;
using Xunit;

namespace Jondo.Unity.Protocol.Game.Tests;

public sealed class BreedingRequestTests
{
    private readonly GameCodec _codec = new();

    private T RoundTrip<T>(T request) where T : GameRequest
    {
        var decoded = _codec.Decode(_codec.Encode(new(request, -17)));
        Assert.Equal(-17, decoded.Uid);
        return Assert.IsType<T>(decoded.Content);
    }

    [Theory]
    [InlineData(PaddockLine.Stable)]
    [InlineData(PaddockLine.Paddock)]
    public void Ride_operations_preserve_the_line_and_selected_rides(PaddockLine line)
    {
        int[] items = [17, 29];
        string[] rides = ["first", "second"];
        var insert = RoundTrip(new PaddockRideInsertRequest(items, line));
        Assert.Equal(items, insert.ItemUids);
        Assert.Equal(line, insert.DestinationLine);
        var move = RoundTrip(new PaddockRideMoveRequest(rides, line));
        Assert.Equal(rides, move.RideIds);
        Assert.Equal(line, move.DestinationLine);
        var back = RoundTrip(new PaddockRideReturnRequest(rides, line));
        Assert.Equal(rides, back.RideIds);
        Assert.Equal(line, back.SourceLine);

        var rename = new PaddockRideRenameRequest(rides[0], "Mare", line);
        Assert.Equal(rename, RoundTrip(rename));
    }

    [Fact]
    public void Clone_keeps_the_original_distinct_from_the_second_ride()
    {
        var request = new PaddockRideCloneRequest("original", "second");
        Assert.Equal(request, RoundTrip(request));
    }

    [Theory]
    [InlineData(null)]
    [InlineData(0)]
    [InlineData(19)]
    public void Mating_and_preview_preserve_parent_order_and_optional_makina(int? makina)
    {
        var preview = new PaddockMatingPreviewRequest("first", "second", makina);
        var mate = new PaddockMatingRequest("first", "second", makina);
        Assert.Equal(preview, RoundTrip(preview));
        Assert.Equal(mate, RoundTrip(mate));
    }
}
