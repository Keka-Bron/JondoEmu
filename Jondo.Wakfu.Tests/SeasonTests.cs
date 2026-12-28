using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.Ladders;

namespace Jondo.Wakfu.Tests;

public sealed class SeasonTests
{
    private static readonly DateTimeOffset January = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

    private static DungeonFeat Run(DateTimeOffset at, int level, params long[] party) =>
        new(0, 90, level, at, 10, 4, [.. party.Select(id => new FeatMember(id, id, 0, 1, 0, "Test"))]);

    [Fact]
    public void Only_personal_bests_count_and_teammates_share_the_podium()
    {
        var ranked = SeasonRewards.Standings([Run(January, 8, 1, 2), Run(January, 7, 1, 2), Run(January, 5, 1, 3)]).ToArray();
        Assert.Equal([(1L, 1, 8), (2L, 1, 8), (3L, 2, 5)], ranked);
        Assert.Equal(200, SeasonRewards.Standings(Enumerable.Range(1, 201).Select(id => Run(January, 4, id))).Count());
    }

    [Theory]
    [InlineData(1, 40)]
    [InlineData(2, 24)]
    [InlineData(3, 12)]
    [InlineData(4, 0)]
    public void A_chest_per_stasis_and_shards_for_the_podium(int rank, int bonus)
    {
        var items = SeasonRewards.Award(30032, 4, 7, rank).ToDictionary(each => each.Item, each => each.Quantity);
        Assert.Equal(7, items[30032]);
        Assert.Equal(bonus, items.GetValueOrDefault(Item.Shard));
        Assert.Empty(SeasonRewards.Award(30032, 4, 7, 201));
    }

    [Fact]
    public void A_claimed_prize_is_never_recreated()
    {
        using var store = new CharacterStore();
        var prizes = store.Storage.Prizes;
        var prize = new Prize(0, 5, PrizeOrigin.DungeonLadder, 90, [(30032, 5)]);
        Assert.True(prizes.GrantSeason(prize, January));
        prizes.Remove(Assert.Single(prizes.Of(5)).Id);
        Assert.False(prizes.GrantSeason(prize, January));
        Assert.Empty(prizes.Of(5));
        Assert.True(prizes.GrantSeason(prize, January.AddMonths(1)));
    }

    [Fact]
    public void Missed_seasons_are_paid_once_and_the_current_month_stays_open()
    {
        if (MapTests.Client is not { } folder)
            return;
        using var store = new CharacterStore();
        var feats = store.Storage.Feats;
        var prizes = store.Storage.Prizes;
        var rewards = new SeasonRewards(feats, prizes);
        var book = new ItemBook(folder);
        rewards.Load(folder, book);
        var lists = LootList.All(folder);
        var dungeons = Dungeon.All(folder);
        Assert.All(SeasonRewards.Chests.Keys, id => Assert.True(dungeons[id].HasStasis));
        Assert.Equal(30074, SeasonRewards.Chests[10]);
        Assert.Equal(30094, SeasonRewards.Chests[95]);
        Assert.Equal(30131, SeasonRewards.Chests[57]);
        foreach (var chest in SeasonRewards.Chests.Values)
            Assert.Contains(book.Items[chest].Actions, action => action.Kind == 28 && lists.ContainsKey(int.Parse(action.Values[0])));
        feats.Add(Run(January.AddDays(-1), 2, 5));
        feats.Add(Run(January, 3, 5));
        feats.Add(Run(January.AddDays(10), 6, 5));
        feats.Add(Run(January.AddMonths(1), 9, 5));
        Assert.True(rewards.Settle(5, January.AddMonths(1)));
        Assert.False(rewards.Settle(5, January.AddMonths(1)));
        var paid = prizes.Of(5);
        Assert.Equal([2, 6], paid.Select(prize => prize.Items.Single(item => item.Item == 30032).Quantity));
        Assert.All(paid, prize => Assert.Contains((Item.Shard, 40), prize.Items));
        Assert.Empty(feats.Unpaid(5, January.AddMonths(1)));
        Assert.Single(feats.Unpaid(5, January.AddMonths(2)));
    }
}
