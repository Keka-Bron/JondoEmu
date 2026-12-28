using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.Ladders;
using Jondo.Wakfu.Server.World;

namespace Jondo.Wakfu.Tests;

public sealed class SeasonTests
{
    private const int Dungeon = 90, Chest = 30032;
    private const long Account = 7;
    private static readonly DateOnly January = new(2027, 1, 1);
    private static readonly DateTimeOffset Midday = GameCalendar.StartOf(January).AddHours(12);

    private static DungeonFeat Run(DateTimeOffset at, int level, params long[] party) =>
        new(0, Dungeon, level, at, 10, 4, [.. party.Select(id => new FeatMember(id, Account, 0, 1, 0, "Test"))]);

    private static (long, int, int)[] Take(List<ChestPlace> places, int stasis, params long[] party) =>
        [.. SeasonRewards.Take(places, party, stasis).Select(gain => (gain.CharacterId, gain.Before, gain.Stasis))];

    [Fact]
    public void Three_runs_of_an_account_count_and_only_the_difference_is_given()
    {
        List<ChestPlace> places = [];
        Assert.Equal([(1L, 0, 5), (2L, 0, 5), (3L, 0, 5)], Take(places, 5, 1, 2, 3, 4, 5, 6));
        Assert.Empty(Take(places, 5, 4, 5, 6));
        Assert.Equal([(2L, 5, 7)], Take(places, 7, 2));                              // its own place
        Assert.Equal([(9L, 5, 7)], Take(places, 7, 9));                              // another character makes up the difference
        Assert.Equal([new(2, 7), new(9, 7), new(3, 5)], places);
        Assert.Equal([(3L, 5, 10), (2L, 7, 10), (9L, 7, 10)], Take(places, 10, 3, 2, 9, 1));
        Assert.All(places, place => Assert.Equal(10, place.Stasis));

        List<ChestPlace> free = [];
        Assert.Single(SeasonRewards.Take(free, [1, 2], 8, SeasonRewards.WithoutBooster));
        Assert.Equal([new(1, 8)], free);
    }

    [Fact]
    public void The_podium_goes_by_the_players_that_are_ahead()
    {
        var ranked = SeasonRewards.Standings([Run(Midday, 8, 1, 2), Run(Midday, 7, 1, 2), Run(Midday, 5, 1, 3)]).ToArray();
        Assert.Equal([(1L, 0), (2L, 0), (3L, 2)], ranked);
        Assert.Equal(13, SeasonRewards.Standings(Enumerable.Range(1, 201).Select(id => Run(Midday, 4, id))).Count());
        Assert.Equal([40, 24, 24, 12, 12, 0], new[] { 0, 1, 6, 7, 12, 13 }.Select(before => SeasonRewards.Shards(4, before)));
    }

    [Fact]
    public void A_claimed_prize_is_never_recreated()
    {
        using var store = new CharacterStore();
        var prizes = store.Storage.Prizes;
        var prize = new Prize(0, 5, PrizeOrigin.DungeonLadder, Dungeon, [(Chest, 5)]);
        Assert.True(prizes.GrantSeason(prize, January));
        prizes.Remove(Assert.Single(prizes.Of(5)).Id);
        Assert.False(prizes.GrantSeason(prize, January));
        Assert.Empty(prizes.Of(5));
        Assert.True(prizes.GrantSeason(prize, January.AddMonths(1)));
        prizes.Remove(Assert.Single(prizes.Of(5)).Id);

        prizes.Remove(Assert.Single(prizes.GrantChests(1, Account, [prize])).Id);
        Assert.Empty(prizes.GrantChests(1, Account, [prize]));
        Assert.Empty(prizes.Of(5));
    }

    [Fact]
    public void Each_run_gives_its_chests_once_and_each_month_begins_again()
    {
        if (MapTests.Client is not { } folder)
            return;
        using var store = new CharacterStore();
        var feats = store.Storage.Feats;
        var prizes = store.Storage.Prizes;
        var book = new ItemBook(folder);
        SeasonRewards Fresh()
        {
            var rewards = new SeasonRewards(feats, prizes);
            rewards.Load(folder, book);
            return rewards;
        }

        SeasonRewards rewards = Fresh();
        var lists = LootList.All(folder);
        Assert.Equal((Chest, 7), rewards.ChestsOf(Dungeon, 7));
        Assert.All(Server.Data.Dungeon.All(folder).Values.Where(dungeon => rewards.ChestsOf(dungeon.Id, 1).Quantity > 0), dungeon =>
            Assert.Contains(book.Items[rewards.ChestsOf(dungeon.Id, 1).Chest].Actions, action => action.Kind == 28 && lists.ContainsKey(int.Parse(action.Values[0]))));

        (long, int)[] Won() => [.. rewards.Open(Account).SelectMany(each => each.Prizes).Select(prize => (prize.CharacterId, Assert.Single(prize.Items).Quantity))];
        feats.Add(Run(Midday, 5, 1, 2, 3, 4, 5, 6));
        Assert.Equal([(1L, 5), (2L, 5), (3L, 5)], Won());
        Assert.Empty(Won());
        rewards = Fresh();                               // another day of the server
        Assert.Empty(Won());
        feats.Add(Run(Midday.AddDays(3), 7, 4, 5, 6));
        feats.Add(Run(Midday.AddDays(3), 6, 1));
        Assert.Equal([(4L, 2), (5L, 2), (6L, 2)], Won());
        Assert.Equal([new(4, 7), new(5, 7), new(6, 7)], rewards.PlacesOf(Account, January)[Dungeon]);
        Assert.Empty(rewards.Open(Account + 1));

        // Midnight in Paris: an hour before the one of the server.
        DateTimeOffset end = GameCalendar.StartOf(January.AddMonths(1));
        Assert.Equal(23, end.Hour);
        feats.Add(Run(end.AddSeconds(-1), 7, 1));
        Assert.Empty(Won());
        feats.Add(Run(end, 2, 1));
        Assert.Equal([(1L, 2)], Won());

        Assert.True(rewards.Settle(4, end));
        Assert.False(rewards.Settle(4, end));
        Assert.Equal(Item.Shard, Assert.Single(prizes.Of(4).Last().Items).Item);
    }

    [Fact]
    public void Months_paid_by_the_old_rule_give_no_chests_again()
    {
        if (MapTests.Client is not { } folder)
            return;
        using var store = new CharacterStore();
        var rewards = new SeasonRewards(store.Storage.Feats, store.Storage.Prizes);
        rewards.Load(folder, new ItemBook(folder));
        store.Storage.Feats.Add(Run(Midday, 5, 1));
        Assert.True(store.Storage.Prizes.GrantSeason(new Prize(0, 1, PrizeOrigin.DungeonLadder, Dungeon, [(Chest, 5)]), January));
        Assert.Empty(rewards.Open(Account));
        Assert.Empty(store.Storage.Feats.Uncounted(Account));
    }
}
