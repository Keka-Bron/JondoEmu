using Jondo.Unity.Protocol.Game.Wire;
using Xunit;

namespace Jondo.Unity.Protocol.Game.Tests;

public sealed class SocialMappingTests
{
    private readonly IGameCodec _codec = new GameCodec();

    private T Transfer<T>(T payload, int? uid = null) where T : GamePayload
    {
        var frame = _codec.Decode(_codec.Encode(new GameFrame(payload, uid)));
        Assert.Equal(uid, frame.Uid);
        return Assert.IsType<T>(frame.Content);
    }

    [Fact]
    public void Contact_results_distinguish_absence_empty_failure_and_success()
    {
        var tag = new AccountTag("Example", "0012");
        Assert.IsType<UnBlockEventCaseNone>(Transfer(new UnBlockEvent(new UnBlockEventCaseNone())).ResultCase);
        Assert.IsType<UnBlockEventCaseError>(Transfer(new UnBlockEvent(new UnBlockEventCaseError(new()))).ResultCase);
        var result = Transfer(new UnBlockEvent(new UnBlockEventCaseSuccess(new(tag))));
        Assert.Equal(tag, Assert.IsType<UnBlockEventCaseSuccess>(result.ResultCase).Value.Tag);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-17)]
    public void Console_output_is_an_event_and_only_completion_carries_the_command_uid(int uid)
    {
        Transfer(new ConsoleCommand("help"), uid);
        Assert.Equal("example", Transfer(new ConsoleMessage("example")).Content);
        Assert.False(Transfer(new ConsoleEnd(false), uid).Success);
        Assert.Throws<GameConversionException>(() => _codec.Encode(new(new ConsoleMessage("example"), uid)));
        Assert.Throws<GameConversionException>(() => _codec.Encode(new(new ConsoleEnd(true))));
    }

    [Fact]
    public void Card_keeps_optional_zeroes_and_the_selected_tab_case()
    {
        var character = new CharacterCardInformation(0, 7, null, true, 120, null, 2, Gender.Female, "Example", 9, null);
#if JONDO_MODERN_PROTOCOL   // without a status the 3.8 client fails to open the card
        character = character with { Status = new(CharacterStatusStatus.Available, "away") };
#endif
        var card = Transfer(new PlayerCardResponse(new PlayerCardResponseCaseSuccess(
            new([PlayerCardTab.General, PlayerCardTab.Ranking], "2026-01-02", character))), -1);
        Assert.Equal(character, Assert.IsType<PlayerCardResponseCaseSuccess>(card.ResultCase).Value.Character);

        var ranking = new PlayerCardRankingInformation([
            new(new PlayerCardRankingEntryCaseExperience(new(8_000_000_000L, 3))),
            new(new PlayerCardRankingEntryCaseAchievements(new(123, 8)))]);
        var tab = Transfer(new PlayerCardTabResponse(new PlayerCardTabResponseCaseSuccess(
            new(new PlayerCardTabSuccessCaseRanking(ranking)))), 0);
        var success = Assert.IsType<PlayerCardTabResponseCaseSuccess>(tab.ResultCase).Value;
        Assert.Equal(ranking.Rankings, Assert.IsType<PlayerCardTabSuccessCaseRanking>(success.TabCase).Value.Rankings);
    }

    [Fact]
    public void Chat_errors_preserve_the_distinct_refusal_reasons()
    {
        Assert.Equal(ChatErrorReason.InteriorMonologue, Transfer(new ChatErrorEvent(ChatErrorReason.InteriorMonologue)).Error);
        Assert.Equal(ChatErrorReason.ReceiverNotFound, Transfer(new ChatErrorEvent(ChatErrorReason.ReceiverNotFound)).Error);
#if JONDO_MODERN_PROTOCOL
        Assert.Equal(ChatErrorReason.Unknown12, Transfer(new ChatErrorEvent(ChatErrorReason.Unknown12)).Error);
#endif
    }
}
