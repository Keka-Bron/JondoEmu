using Jondo.Unity.Server.Managers;
using Xunit;

namespace Jondo.Unity.Tests.Quests;

public sealed class TemporisProspectingTests
{
    const string Day = "2023-10-02";

    private static AlterationCatalogue.Definition Row(int id, string criterion, int pp, int minutes = 1440)
        => new(id, 9, 0, criterion,
            [new Equipment.ItemEffect(176, 0, pp, 0), new Equipment.ItemEffect(2833, minutes, 0, 0)]);

    [Theory]
    [InlineData(29, "", 125)]
    [InlineData(30, "Mt=0", 150)]
    [InlineData(31, "Mt=1", 200)]
    public void The_server_day_selects_a_verified_24_hour_bonus(int id, string criterion, int pp)
    {
        var calendar = $"2023-10-01=29,{Day}={id},2023-10-03=31";
        Assert.Equal(id, OsatopiaSeason.ScheduledReward(calendar, Day, n => Row(n, criterion, pp)));
    }

    [Theory]
    [InlineData("")]
    [InlineData("2023-10-01=30")]
    [InlineData("2023-10-02=32")]
    [InlineData("2023-10-02=31=30")]
    public void Missing_or_unsupported_days_cannot_charge_the_player(string calendar)
        => Assert.Equal(0, OsatopiaSeason.ScheduledReward(calendar, Day, n => Row(n, "Mt=0", 150)));

    [Theory]
    [InlineData(2456, 0, 0, true)]
    [InlineData(0, 2456, 18595, true)]
    [InlineData(0, 2456, 0, false)]
    [InlineData(0, 0, 0, false)]
    [InlineData(2490, 0, 0, false)]
    public void The_calendar_gates_both_the_offer_and_the_payment_but_not_the_exit(
        int starts, int quest, int objective, bool gated)
        => Assert.Equal(gated, OsatopiaSeason.RequiresDailyReward(starts, quest, objective));

    [Fact]
    public void Missing_wrong_or_partial_records_never_unlock_the_exchange()
    {
        const string calendar = Day + "=31";
        Assert.Equal(0, OsatopiaSeason.ScheduledReward(calendar, Day, _ => null));
        Assert.Equal(0, OsatopiaSeason.ScheduledReward(calendar, Day, _ => Row(31, "Mt=0", 200)));
        Assert.Equal(0, OsatopiaSeason.ScheduledReward(calendar, Day, _ => Row(31, "Mt=1", 150)));
        Assert.Equal(0, OsatopiaSeason.ScheduledReward(calendar, Day, _ => Row(31, "Mt=1", 200, 1)));
    }

    [Theory]
    [InlineData(29, true, true, true)]
    [InlineData(30, true, false, false)]
    [InlineData(31, false, true, false)]
    public void Only_the_right_map_receives_the_bonus(int id, bool outside, bool inside, bool unknown)
    {
        Assert.Equal(outside, OsatopiaSeason.MatchesArea(id, false));
        Assert.Equal(inside, OsatopiaSeason.MatchesArea(id, true));
        Assert.Equal(unknown, OsatopiaSeason.MatchesArea(id, null));
    }
}
