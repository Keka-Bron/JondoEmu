using Google.Protobuf;
using Jondo.Unity.Protocol.Game.Wire;
using Xunit;

namespace Jondo.Unity.Protocol.Game.Tests;

public sealed class PlayerCardPrivacyTests
{
    private readonly GameCodec _codec = new();

#if !JONDO_MODERN_PROTOCOL   // the switches are mapped for 3.6 alone
    [Fact]
    public void EquipmentOffKeepsGeneralAndRankingAndAnEmptySelectionHidesEverything()
    {
        Check([PlayerCardTab.General, PlayerCardTab.Ranking], [10, 2, 0, 2], [34, 4, 18, 2, 0, 2]);
        Check([PlayerCardTab.Equipment, PlayerCardTab.Ranking], [10, 2, 1, 2], [34, 4, 18, 2, 1, 2]);
        Check([], [], [34, 0]);
    }

#endif

#if !JONDO_PROTOCOL_3_8_1_2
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
#endif

#if JONDO_PROTOCOL_DECEMBER
    [Fact]
    public void DecemberRankingsUseTheFieldsItsLadderViewReads()
    {
        var info = new PlayerCardRankingInformation([
            new(new PlayerCardRankingEntryCaseDreams(new(Turn: 3, Waves: 7, Rank: 42, Intensity: 16))),
            new(new PlayerCardRankingEntryCaseArena(new([new(ArenaType.ThreeVsThree, Rating: 9, Rank: 5, WinRate: 40)])))]);
        var frame = _codec.Encode(new GameFrame(new PlayerCardTabResponse(new PlayerCardTabResponseCaseSuccess(
            new(new PlayerCardTabSuccessCaseRanking(info)))), 1));
        var content = Convert.ToHexString(_codec.ReadEnvelope(frame).Content.Value.ToByteArray());
        // lbz: turn 2, intensity 3, waves 4, rank 5. lca: win rate 1, mode 2, rating 3, rank 4.
        Assert.Contains("0A08" + "1003" + "1810" + "2007" + "282A", content);
        Assert.Contains("0A08" + "0828" + "1002" + "1809" + "2005", content);
    }
#endif

#if !JONDO_MODERN_PROTOCOL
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
#endif
}
