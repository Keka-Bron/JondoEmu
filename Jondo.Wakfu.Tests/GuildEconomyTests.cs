using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Server.Quests;
using Jondo.Wakfu.Server.Social;
using Jondo.Wakfu.Server.World;

namespace Jondo.Wakfu.Tests;

public sealed class GuildEconomyTests
{
    private static Guild Group() => new(5, "Loom", 7)
    {
        Ranks = [new(1, "Head", 0, 0), new(2, "Member", 0, 1)],
        Members = [new(1, 21, "First", 1, 0, 0, 8, true), new(2, 22, "Other", 2, 0, 0, 8, true)],
    };

    private static readonly DateTimeOffset Sunday = new(2026, 3, 29, 21, 59, 59, TimeSpan.Zero);

    /// <summary>What the client's own Java says of these days; it shows the points of a week only when that is the number it was told.</summary>
    [Theory]
    [InlineData("2026-12-29", "fr", 53)]
    [InlineData("2026-12-29", "es", 1)]
    [InlineData("2027-01-04", "fr", 1)]
    [InlineData("2027-01-04", "en", 2)]
    [InlineData("2026-06-14", "pt", 24)]
    public void A_week_has_the_number_that_the_client_gives_it(string day, string language, int week) =>
        Assert.Equal(week, Guild.WeekShown(DateTime.Parse(day, System.Globalization.CultureInfo.InvariantCulture), language));

    [Fact]
    public void Guild_money_and_its_audit_trail_move_with_the_personal_purse()
    {
        using var store = new CharacterStore();
        var db = store.Storage;
        var guild = Group();
        db.Guilds.Save(guild);
        db.Items.Pay(21, 100);
        var next = guild with { Kamas = 101, MoneyMoves = [new("First", 1, 101)] };
        Assert.False(db.Guilds.Transfer(next, 21, 101));
        Assert.Empty(db.Guilds.All().Single().MoneyMoves);
        Assert.Equal(100, db.Items.Kamas(21));
        db.Items.Pay(21, 1);
        Assert.True(db.Guilds.Transfer(next, 21, 101));
        Assert.False(db.Guilds.Transfer(next, 21, 101));
        Assert.Equal(0, db.Items.Kamas(21));
        Assert.Equal(101, db.Guilds.All().Single().MoneyMoves.Single().Kamas);
        db.Items.Pay(21, long.MaxValue);
        Assert.False(db.Guilds.Transfer(guild, 21, -101));
        Assert.Equal(101, db.Guilds.All().Single().Kamas);
        Assert.Equal(long.MaxValue, db.Items.Kamas(21));
    }

    [Fact]
    public void The_limit_survives_spending_and_reopening_the_store()
    {
        using var store = new CharacterStore();
        var guild = Group().Award(new Dictionary<long, int> { [1] = 7800 }, Sunday);
        Assert.Equal(7500, guild.Points);
        store.Storage.Guilds.Save(guild with { Points = 0 });
        guild = store.Storage.Guilds.All().Single();
        Assert.Equal(7500, guild.EarnedThisWeek);
        Assert.Equal(0, guild.Victory([(1, 50), (2, 50)], 0, Sunday).Points);
        var monday = guild.Victory([(1, 50), (2, 50)], 0, Sunday.AddSeconds(1));
        Assert.Equal((4, 4, 7504), (monday.Points, monday.EarnedThisWeek, monday.TotalPoints));
        Assert.Equal(7502, monday.Member(1)!.Points);
        Assert.Same(monday, monday.Victory([(1, 50), (2, 50)], 0, Sunday));
    }

    [Theory]
    [InlineData(3, 29, 22)]
    [InlineData(10, 25, 23)]
    public void The_week_follows_Paris_even_when_the_clock_changes(int month, int day, int hour)
    {
        var monday = new DateTimeOffset(2026, month, day, hour, 0, 0, TimeSpan.Zero);
        Assert.Equal(7, GameCalendar.Week(monday) - GameCalendar.Week(monday.AddTicks(-1)));
        Assert.Equal(GameCalendar.Week(monday), GameCalendar.Week(monday.AddDays(6)));
    }

    [Fact]
    public void A_learned_bonus_extends_the_current_week_without_refilling_it()
    {
        var full = Group().Award(new Dictionary<long, int> { [1] = 7500 }, Sunday);
        var pending = full.With(new GuildBonusSheet(42, 1, 0));
        Assert.Same(pending, pending.Award(new Dictionary<long, int> { [2] = 10 }, Sunday));
        var active = pending.With(new GuildBonusSheet(42, 1, 1)).With(new GuildBonusSheet(25, 1, 1));
        var more = active.Award(new Dictionary<long, int> { [2] = 20 }, Sunday);
        Assert.Equal(7522, more.Points);
        Assert.Equal(9000, more.Award(new Dictionary<long, int> { [2] = 3000 }, Sunday).TotalPoints);
    }

    [Fact]
    public void The_last_points_are_split_and_never_duplicated()
    {
        var guild = Group() with { WeekStart = GameCalendar.Week(Sunday), EarnedThisWeek = 7497 };
        var next = guild.Victory([(2, 50), (1, 50), (2, 50)], 50, Sunday);
        Assert.Equal(3, next.TotalPoints);
        Assert.Equal(2, next.Member(1)!.Points);
        Assert.Equal(1, next.Member(2)!.Points);
        Assert.Equal(7500, next.EarnedThisWeek);
    }

    [Fact]
    public void Outsiders_and_duplicates_do_not_count_as_guild_partners()
    {
        var guild = Group();
        Assert.Same(guild, guild.Victory([(1, 10), (1, 10), (3, 10)], 10, Sunday));
        var next = guild.Victory([(1, 100), (2, 101)], 50, Sunday);
        Assert.Equal(16, next.Member(1)!.Points);
        Assert.Equal(2, next.Member(2)!.Points);
        Assert.Equal(18, next.TotalPoints);
    }

    [Theory]
    [InlineData(35)]
    [InlineData(50)]
    public void Guild_goals_include_both_edges_of_the_level_window(int gap)
    {
        Assert.True(FightFacts.Within(100, 100 + gap, gap));
        Assert.True(FightFacts.Within(100, 100 - gap, gap));
        Assert.False(FightFacts.Within(100, 101 + gap, gap));
        Assert.False(FightFacts.Within(100, 99 - gap, gap));
        Assert.False(FightFacts.Within(1, 0, gap));
    }
}
