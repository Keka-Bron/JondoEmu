using Jondo.Wakfu.Server;
using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Server.Crafts;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.Pacts;
using Jondo.Wakfu.Server.World;

namespace Jondo.Wakfu.Tests;

public sealed class GameplayTests
{
    private static readonly Dungeon Dungeon = new(7, 30, 0, 1, 3, [17, 18]) { HasStasis = true };
    private static readonly DungeonRun Run = new(Dungeon, 4, Competitive: true);
    private static readonly Stele Stone = new(9, "", [(1, 1)], [new(10, 1, 4), new(20, 2, 5)],
        [new(1, 1, 1, [new(11, 12, 1, false), new(12, 13, 1, false)], [new(1, 80, 1, true)]),
         new(2, 3, 2, [new(13, 14, 1, false)], [new(2, 80, 2, true)])]);

    [Fact]
    public void The_original_team_is_remembered_even_if_a_substitute_leaves()
    {
        var run = Run.Register([7, 5]);
        Assert.False(run.Register([5, 7]).Unranked);
        Assert.True(run.Register([7]).Unranked);
        Assert.True(run.Register([5, 8]).Register([5, 7]).Unranked);
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(1, true)]
    [InlineData(4, true)]
    [InlineData(5, false)]
    [InlineData(11, false)]
    public void A_started_member_limits_the_whole_group(int level, bool permitted) =>
        Assert.Equal(permitted, DungeonRun.MayChange([Run, Run with { Begun = true }], level));

    [Fact]
    public void Trials_add_their_weights_and_only_unlock_the_earned_tiers()
    {
        Assert.Equal([2, 13, 1, 11], SteleHandler.Select(Stone, new(9, [20, 10], [11, 13]))!.Rewards.Select(each => each.Id));
        Assert.Null(SteleHandler.Select(Stone, new(9, [10], [13])));
        Assert.Null(SteleHandler.Select(Stone, new(9, [10], [11, 12])));
        Assert.Null(SteleHandler.Select(Stone, new(9, [10, 10], [11])));
        Assert.Null(SteleHandler.Select(Stone, new(9, [10, 99], [11])));
        Assert.Null(SteleHandler.Select(Stone, new(9, [], [])));
        Assert.Null(SteleHandler.Select(Stone, new(9, [10], [11, 11])));
    }

    [Fact]
    public void The_mask_pays_for_one_pick_and_powder_pays_for_the_rest()
    {
        if (MapTests.Client is not { } folder)
            return;
        var stele = Stele.All(folder)[8];
        Assert.Equal(1, SteleHandler.Cost(stele, 0)![32964]);
        Assert.Single(SteleHandler.Cost(stele, 0)!);
        Assert.Equal(1014, SteleHandler.Cost(stele, 3)![Item.Powder]);
        var trial = stele.Trials[0];
        var option = stele.Tiers[0].Choose.First(reward => reward.Item == 31679);
        var selected = SteleHandler.Select(stele, new(8, [trial.Id], [option.Id]))!;
        Assert.Equal(50, selected.Bonus);
        Assert.Equal(31591, Assert.Single(selected.Drops).Item);
        var january = SteleHandler.Monthly(stele, DateTimeOffset.UnixEpoch);
        var sameMonth = SteleHandler.Monthly(stele, DateTimeOffset.UnixEpoch.AddDays(28));
        var february = SteleHandler.Monthly(stele, DateTimeOffset.UnixEpoch.AddMonths(1));
        Assert.Equal(january.Tiers[0].Choose, sameMonth.Tiers[0].Choose);
        Assert.NotEqual(january.Tiers[0].Choose, february.Tiers[0].Choose);
        var trials = stele.Trials.Select(t => t.Id).ToArray();
        var picks = january.Tiers.Select(t => t.Choose.First().Id).ToArray();
        Assert.Null(SteleHandler.Select(january, new(8, trials, picks[..2])));
        Assert.Equal(0, SteleHandler.Select(january, new(8, trials, picks))!.Extras);
        Assert.Equal(1, SteleHandler.Select(january, new(8, trials, [.. picks, january.Tiers[0].Choose[1].Id]))!.Extras);
        var same = Stele.All(folder)[7];
        Assert.Equal(3820, SteleHandler.Cost(same, 1)![Item.Powder]);
        var all = Stele.All(folder).Values;
        Assert.Equal((38, 34), (all.Count(each => each.Rotates), all.Count(each => each.OnlyCompetitive)));
        Assert.All(all.Where(each => !each.Rotates), each => Assert.Same(each, SteleHandler.Monthly(each, DateTimeOffset.UnixEpoch)));
    }

    [Theory]
    [InlineData(Pact.None, 4, 4, 0)]
    [InlineData(Pact.Cautious, 4, 4, 1)]
    [InlineData(Pact.Opportunist, 4, 0, 6)]
    public void Only_the_share_at_risk_is_locked(Pact pact, int count, int own, int apart) =>
        Assert.Equal((own, apart), PactHandler.Allocate(pact, count, 0.5));

    [Fact]
    public void Fractional_bonus_is_rolled_once()
    {
        Assert.Equal((1, 1), PactHandler.Allocate(Pact.Cautious, 1, 0.24));
        Assert.Equal((1, 0), PactHandler.Allocate(Pact.Cautious, 1, 0.25));
        Assert.Equal((0, 2), PactHandler.Allocate(Pact.Opportunist, 1, 0.49));
    }

    [Fact]
    public void Plunder_only_can_expand_a_full_bag_and_existing_stacks_still_fit()
    {
        var bag = Enumerable.Range(1, 50).ToDictionary(id => id, _ => 1);
        var added = PactHandler.Deposit(bag, new Dictionary<int, int> { [1] = 3, [51] = 1 }, PactBag.Room);
        Assert.Equal(4, bag[1]);
        Assert.False(added.ContainsKey(51));
        PactHandler.Deposit(bag, Enumerable.Range(51, 151).ToDictionary(id => id, _ => 1), PactHandler.PlunderRoom);
        Assert.Equal(200, bag.Count);
        Assert.Empty(PactHandler.Deposit(bag, new Dictionary<int, int> { [201] = 1 }, PactHandler.PlunderRoom));
    }

    [Fact]
    public void Secured_and_stealable_items_of_the_same_kind_survive_reload_separately()
    {
        using var store = new CharacterStore();
        var pacts = store.Storage.Pacts;
        pacts.Save(new PactLedger(8) { Items = new() { [17] = 1 }, Secured = new() { [17] = 4 } });
        var loaded = pacts.Of(8);
        Assert.Equal(1, loaded.Items[17]);
        Assert.Equal(4, loaded.Secured[17]);
        pacts.Save(loaded with { Items = [] });
        Assert.Equal(4, pacts.Of(8).Secured[17]);
    }

    [Theory]
    [InlineData(1, 1, 3000)]
    [InlineData(14, 4, 2500)]
    [InlineData(40, 10, 1500)]
    [InlineData(200, 1, 1500)]
    public void Seed_work_accelerates_with_practice(int level, int minimum, int duration) =>
        Assert.Equal(duration, CraftHandler.SeedTime(level, minimum));

    [Fact]
    public void Rain_affects_ordinary_seeds_but_not_quest_supplies()
    {
        Resource plant = new(1, ResourceKind.Crop) { BestRain = 2 };
        Assert.Equal([100, 100, 100, 80, 80], new Rain?[] { null, Rain.None, Rain.Light, Rain.Heavy, Rain.Storm }.Select(rain => ResourceFields.Chance(plant, 100, rain)));
        Assert.Equal([100, 80, 100, 100], new[] { Rain.None, Rain.Light, Rain.Heavy, Rain.Storm }.Select(rain => ResourceFields.Chance(plant with { BestRain = 3 }, 100, rain)));
        Assert.Equal((70, 56), (ResourceFields.Chance(plant, 70, Rain.Light), ResourceFields.Chance(plant, 70, Rain.Storm)));
        Assert.Equal(0, ResourceFields.Chance(plant, 0, null));
        Assert.Equal(100, ResourceFields.Chance(plant with { Kind = ResourceKind.Supplies, BestRain = 0 }, 100, Rain.Storm));
    }

    [Fact]
    public void Every_plant_is_sure_to_grow_in_its_best_soil()
    {
        if (MapTests.Client is not { } folder)
            return;
        var soils = Soil.All(folder).Values;
        Assert.All(Resource.All(folder).Values.Where(each => each.Kind is ResourceKind.Tree or ResourceKind.Crop or ResourceKind.Plant or ResourceKind.Sprout),
            each => Assert.Equal(100, ResourceFields.Chance(each, soils.Max(soil => soil.For(each)), Rain.None)));
    }

    [Fact]
    public async Task What_somebody_plants_is_for_its_account_for_a_while_and_what_grows_by_itself_for_anybody()
    {
        if (MapTests.Client is not { } folder)
            return;
        var maps = new WorldMaps(folder);
        var kinds = Monster.All(folder);
        await using var fields = new ResourceFields(folder, maps, new WorldElements(folder), new Territories(folder, maps, kinds, new Dungeons(folder, maps, kinds)), new Population());
        using var listener = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
        listener.Start();
        using var socket = new System.Net.Sockets.TcpClient();
        await socket.ConnectAsync((System.Net.IPEndPoint)listener.LocalEndpoint);
        Jondo.Wakfu.Server.WakfuConnection Somebody(long account, long id) => new(socket, Jondo.Wakfu.Protocol.ProtocolProfile.For("1.94.3"))
        {
            Account = new(account, $"{account}", $"{account}"), Character = new(id, account, $"{id}", 8, [], new Place(527, 0, 0, 0)),
        };
        var (planter, hero, stranger) = (Somebody(3, 1), Somebody(3, 2), Somebody(5, 3));
        GrowingResource wild = fields.In(527).First(each => each.Kind is { Kind: ResourceKind.Crop, Level: 1 } && each.Step == 2);
        Assert.True(fields.Hold(wild, planter));
        await fields.LetGoAsync(wild, taken: true, next: 1);
        Assert.True(fields.Hold(wild, stranger));

        Place free = (from x in Enumerable.Range(-3, 7) from y in Enumerable.Range(-3, 7) select wild.Place with { X = wild.Place.X + x, Y = wild.Place.Y + y })
            .First(cell => fields.FloorAt(cell) is { } floor && fields.WouldGrow(wild.Kind.Id, floor));
        GrowingResource sown = (await fields.PlantAsync(wild.Kind.Id, fields.FloorAt(free)!.Value, planter.Account!.Id))!;
        Assert.False(fields.Hold(sown, stranger));
        Assert.True(fields.Hold(sown, hero));
        await fields.LetGoAsync(sown, taken: false);
        Assert.Equal(300, Math.Round((sown.ProtectedUntil - DateTimeOffset.UtcNow).TotalSeconds / 10) * 10);
    }

    [Fact]
    public void A_failed_rare_roll_is_not_repeated_every_five_seconds()
    {
        const int ripe = 3, rare = 4;
        Resource plant = new(1, ResourceKind.Crop) { Steps = new Dictionary<int, IReadOnlyList<Collect>> { [1] = [], [2] = [], [ripe] = [], [rare] = [new(1, 64, 1, 1500, LootList: 9, 1)] } };
        GrowingResource crop = new(plant, new Place(1, 0, 0, 0), ripe);
        Assert.Null(ResourceFields.NextOf(crop, _ => false, () => 0.015));
        Assert.Null(ResourceFields.NextOf(crop, _ => false, () => 0));
        Assert.Equal(rare, ResourceFields.NextOf(new(plant, crop.Place, ripe), _ => true, () => 0.015));
        Assert.Null(ResourceFields.NextOf(new(plant, crop.Place, ripe), _ => false, () => 0.09));
        Assert.Equal(rare, ResourceFields.NextOf(new(plant, crop.Place, ripe), _ => false, () => 0.09, new WakfuRules { RareResourcePercent = 10 }));
        Assert.Null(ResourceFields.NextOf(new(plant, crop.Place, ripe), _ => false, () => 0.09, new WakfuRules { RareFishPercent = 10 }));
        Assert.Equal((0.02, 0.1), (ResourceFields.RareChance(ResourceKind.Ore, false), ResourceFields.RareChance(ResourceKind.Fish, false)));
        Assert.Equal((0.5, 0.02), (ResourceFields.RareChance(ResourceKind.Fish, true, new() { RareFishPercent = 50 }), ResourceFields.RareChance(ResourceKind.Crop, true, new() { RareFishPercent = 50 })));
    }

    [Fact]
    public void Protection_expires_and_does_not_cover_quest_resources()
    {
        var now = DateTimeOffset.UtcNow;
        GrowingResource crop = new(new(1, ResourceKind.Crop), new Place(1, 0, 0, 0), 1);
        crop.Protect(1, now);
        Assert.True(crop.CanGather(1, now));
        Assert.False(crop.CanGather(2, now.AddSeconds(299)));
        Assert.True(crop.CanGather(2, now.AddSeconds(300)));
        GrowingResource quest = new(crop.Kind, crop.Place, 1) { Always = 1 };
        quest.Protect(1, now);
        Assert.True(quest.CanGather(2, now));
    }

    [Fact]
    public void Ingredient_totals_cannot_be_underpaid_or_wrap_around()
    {
        Recipe recipe = new(1, 1, 1, 1000, 100) { Ingredients = [(7, 2), (7, 4)] };
        Assert.Equal(6, CraftHandler.Ingredients(recipe)![7]);
        Assert.Null(CraftHandler.Ingredients(recipe with { Ingredients = [(1, int.MaxValue), (1, 1)] }));
        Assert.Null(CraftHandler.Ingredients(recipe with { Ingredients = [(1, -1)] }));
    }
}
