using Google.Protobuf;
using Jondo.Unity.Protocol.Game.Wire;
using Xunit;

namespace Jondo.Unity.Protocol.Game.Tests;

public sealed class PlayerCardPrivacyTests
{
    private readonly GameCodec _codec = new();

    [Fact]
    public void EquipmentOffKeepsGeneralAndRankingAndAnEmptySelectionHidesEverything()
    {
        Check([PlayerCardTab.General, PlayerCardTab.Ranking], [10, 2, 0, 2], [34, 4, 18, 2, 0, 2]);
        Check([PlayerCardTab.Equipment, PlayerCardTab.Ranking], [10, 2, 1, 2], [34, 4, 18, 2, 1, 2]);
        Check([], [], [34, 0]);
    }

    private void Check(PlayerCardTab[] tabs, byte[] request, byte[] success)
    {
        var encoded = _codec.Encode(new GameFrame(new PlayerCardVisibilityRequest(tabs), -1));
        var envelope = _codec.ReadEnvelope(encoded);
        Assert.Equal("kyf", envelope.Alias);
        Assert.Equal(request, envelope.Content.Value.ToByteArray());
        var decoded = Assert.IsType<PlayerCardVisibilityRequest>(_codec.Decode(encoded).Content);
        Assert.Equal(tabs, decoded.Tabs);
        var result = new PlayerCardVisibilityEvent(new PlayerCardVisibilityCaseSuccess(new(tabs)));
        var reply = _codec.ReadEnvelope(_codec.Encode(new GameFrame(result)));
        Assert.Equal("kyb", reply.Alias);
        Assert.Null(reply.Uid);
        Assert.Equal(success, reply.Content.Value.ToByteArray());
    }
}
