#if !JONDO_MODERN_PROTOCOL   // the switches and these two rankings are mapped for 3.6 alone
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

    [Fact]
    public void RankingTabCarriesDreamPositionAndSeparateArenaFormats()
    {
        var dream = new PlayerCardDreamRanking(3, 7, 42, 16);
        PlayerCardArenaRanking[] modes = [new(ArenaType.OneVsOne, 1250, 33, 40), new(ArenaType.ThreeVsThree, 1310, 35, 60)];
        var info = new PlayerCardRankingInformation([
            new(new PlayerCardRankingEntryCaseDreams(dream)), new(new PlayerCardRankingEntryCaseArena(new(modes)))]);
        var response = new PlayerCardTabResponse(new PlayerCardTabResponseCaseSuccess(new(new PlayerCardTabSuccessCaseRanking(info))));
        var frame = _codec.Decode(_codec.Encode(new GameFrame(response, -42)));
        var decoded = Assert.IsType<PlayerCardTabResponse>(frame.Content);
        var success = Assert.IsType<PlayerCardTabResponseCaseSuccess>(decoded.ResultCase);
        var ranks = Assert.IsType<PlayerCardTabSuccessCaseRanking>(success.Value.TabCase).Value.Rankings;
        Assert.Equal(-42, frame.Uid);
        Assert.Equal(dream, Assert.IsType<PlayerCardRankingEntryCaseDreams>(ranks[0].RankingCase).Value);
        Assert.Equal(modes, Assert.IsType<PlayerCardRankingEntryCaseArena>(ranks[1].RankingCase).Value.Modes);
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
#endif
