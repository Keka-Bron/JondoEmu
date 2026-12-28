using Jondo.Unity.Server.Managers;
using Xunit;

namespace Jondo.Unity.Tests.Quests;

public sealed class TemporisProspectingTests
{
    [Theory]
    [InlineData(32,"",150)]
    [InlineData(33,"Mt=0",175)]
    [InlineData(34,"Mt=1",200)]
    public void RotationUsesServerDayAndRejectsMismatchedEffects(int id,string criterion,int multiplier)
    {
        AlterationCatalogue.Definition Get(int n) => new(id,9,0,criterion,
            [new Equipment.ItemEffect(2867,multiplier,1440,0)]);
        Assert.Equal(id, OsatopiaSeason.Calendar("",Day,[id,0],Get));
        Assert.Equal(0, OsatopiaSeason.Calendar("2023-10-02=0",Day,[id],Get));
        Assert.Equal(0, OsatopiaSeason.Calendar("","2023-10-03",[id,0],Get));
        Assert.Equal(0, OsatopiaSeason.Calendar("",Day,[id],_=>Row(id,criterion,multiplier)));
    }

    [Fact]
    public void LockedRanksStayUnavailable()
    {
        var skill=new OsatopiaTrainers.Skill(26104,9,false,[new(60,1),new(100,2),new(150,3),new(190,4)]);
        Assert.Equal(0,skill.At(59));
        Assert.Equal(1,skill.At(60));
        Assert.Equal(4,skill.At(200));
    }

    [Theory]
    [InlineData(45,150)]
    [InlineData(46,125)]
    public void JobDaysRequireTheCorrectMultiplierDurationAndScope(int id,int percent)
    {
        AlterationCatalogue.Definition Job(int value,int time,string area="") =>
            new(id,9,0,area,[new Equipment.ItemEffect(2869,value,time,0)]);
        Assert.Equal(id, OsatopiaSeason.Calendar("",Day,[id],_=>Job(percent,1440)));
        Assert.Equal(0, OsatopiaSeason.Calendar("",Day,[id],_=>Job(percent,1439)));
        Assert.Equal(0, OsatopiaSeason.Calendar("",Day,[id],_=>Job(percent+1,1440)));
        Assert.Equal(0, OsatopiaSeason.Calendar("",Day,[id],_=>Job(percent,1440,"Mt=1")));
    }

    [Theory]
    [InlineData(36,27091,100)]
    [InlineData(37,27092,5)]
    [InlineData(38,29338,5)]
    [InlineData(39,29339,5)]
    [InlineData(40,29340,10)]
    [InlineData(41,29109,5)]
    [InlineData(42,29341,5)]
    [InlineData(43,8815,10)]
    [InlineData(44,27093,5)]
    [InlineData(47,27100,25)]
    [InlineData(48,27094,5)]
    public void PersonalDropUsesExactNumberOfWinningRolls(int id,int item,int chance)
    {
        for(int roll=0;roll<100;roll++)
            Assert.Equal(roll<chance ? item : 0,OsatopiaSeason.RollItem(id,roll));
    }

    [Theory]
    [InlineData(35)]
    [InlineData(43)]
    [InlineData(49)]
    public void NoOsatonChargeWithoutRewardData(int id)
        => Assert.Equal(0,OsatopiaSeason.Calendar("",Day,[id],
            _=>new(id,9,0,"",[new Equipment.ItemEffect(2833,1440,0,0)])));

    [Fact]
    public void EstimatesAreRestrictedToTheFourBoxesAndUsableItems()
    {
        Assert.True(LootBoxes.IsSeasonBox(27092,233));
        Assert.True(LootBoxes.IsSeasonBox(27093,234));
        Assert.True(LootBoxes.IsSeasonBox(27094,235));
        Assert.True(LootBoxes.IsSeasonBox(27100,235));
        Assert.False(LootBoxes.IsSeasonBox(27093,235));
        Assert.False(LootBoxes.IsSeasonBox(123,235));
        var group = new LootBoxes.Group(27100,false,[new(27021,1,1,1)]);
        Assert.True(LootBoxes.ValidEstimate(group,_=>1));
        Assert.False(LootBoxes.ValidEstimate(group,_=>0));
        Assert.False(LootBoxes.ValidEstimate(group with { Items=[] },_=>1));
        Assert.False(LootBoxes.ValidEstimate(group with { Items=[new(27021,1,5,1)] },_=>1));
    }

    [Fact]
    public void BiscuitDayRequiresTheOneDayAlteration()
    {
        int Reward(int minutes) => OsatopiaSeason.Calendar("",Day,[36],
            _=>new(36,9,0,"",[new Equipment.ItemEffect(2833,minutes,0,0)]));
        Assert.Equal(36,Reward(1440));
        Assert.Equal(0,Reward(1439));
    }

    [Fact]
    public void TempofusBonusChangesChanceAndPreservesBothDropsOnTheCrackler()
    {
        Assert.Equal(0.3,OsatopiaSeason.EggPercent(false));
        Assert.Equal(2*OsatopiaSeason.EggPercent(false),OsatopiaSeason.EggPercent(true));
        Assert.Equal(25,OsatopiaSeason.Tempofus.Count);
        Assert.Equal(new[]{25823,25824},OsatopiaSeason.Eggs(669));
        Assert.Empty(OsatopiaSeason.Eggs(31));
        Assert.Equal(19629,OsatopiaSeason.Tempofus[25822].Target);
        Assert.Equal(26066,OsatopiaSeason.Tempofus[27328].Target);
        Assert.All(OsatopiaSeason.Tempofus, pair=>Assert.NotEmpty(pair.Value.Bosses));
    }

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
