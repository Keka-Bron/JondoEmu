using Google.Protobuf;
using Jondo.Unity.Protocol.Game.Wire;
using Xunit;

namespace Jondo.Unity.Protocol.Game.Tests;

public sealed class SpouseTests
{
    private readonly GameCodec _codec = new();

    [Fact]
    public void TheSpouseWindowSendsEmptyRequestsAndABooleanAtTagTwo()
    {
        Request("hom", new SpouseInformationRequest(), []);
        Request("hnp", new SpouseJoinRequest(), []);
        Request("hot", new SpouseFollowRequest(true), [16, 1]);
        Request("hot", new SpouseFollowRequest(false), []);
    }

    private void Request(string alias, GameRequest request, byte[] payload)
    {
        var bytes = _codec.Encode(new GameFrame(request, -1));
        var envelope = _codec.ReadEnvelope(bytes);
        Assert.Equal(GameMessageKind.Request, envelope.Kind);
        Assert.Equal(-1, envelope.Uid);
        Assert.Equal(alias, envelope.Alias);
        Assert.Equal(payload, envelope.Content.Value.ToByteArray());
        Assert.Equal(request, _codec.Decode(bytes).Content);
    }

    [Theory]
    [InlineData(true, false, 40)]
    [InlineData(false, true, 16)]
    public void FollowingAndCombatAreDistinct(bool following, bool fighting, byte tag)
    {
        var state = new SpouseOnlineInformation(0, following, 0, 0, fighting);
        var spouse = new SpouseInformationEvent(Alignment.Unknown, state, "Archer",
            new EntityLook([], 0, 1, [], [], []), 1, Gender.Female, 8950003180, null,
            13, 123, null);
        var bytes = _codec.Encode(new GameFrame(spouse));
        var envelope = _codec.ReadEnvelope(bytes);
        Assert.Equal("hol", envelope.Alias);
        Assert.Null(envelope.Uid);
        Assert.Equal(new byte[] {18, 2, tag, 1}, envelope.Content.Value.ToByteArray()[..4]);
        Assert.Equal(state, Assert.IsType<SpouseInformationEvent>(_codec.Decode(bytes).Content).Online);
    }
}
