using System.Reflection;
using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Protocol.Wire;
using Jondo.Wakfu.Server;
using Jondo.Wakfu.Server.Characters;
using Jondo.Wakfu.Server.Builds;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.Fights;
using Jondo.Wakfu.Server.Items;
using Jondo.Wakfu.Server.Quests;
using Jondo.Wakfu.Server.Social;
using Jondo.Wakfu.Server.World;

namespace Jondo.Wakfu.Tests;

/// <summary>What the heroes of a player carry, wear, win and learn, and how they go with the heroes of others.</summary>
public sealed partial class HeroTests
{
    private const int Hat = 2026, Sword = 2037, Balm = 9748;

    private Belongings Has(long id) => new(id, _store.Storage.Items, new ItemBook(MapTests.Client!), Player);

    private static IEnumerable<OwnedItem> Carried(Belongings bags) => bags.Bags.SelectMany(bag => bags.In(bag.Uid));

    /// <summary>Puts something in the pockets of a character, before it comes to play.</summary>
    private long Give(long id, int kind, int quantity = 1)
    {
        Belongings bags = Has(id);
        bags.Add(kind, quantity, out int left);
        Assert.Equal(0, left);
        return Carried(bags).Last(item => item.Kind == kind).Uid;
    }

    /// <summary>What there is in the pockets of a character as the database has it.</summary>
    private (int Kind, int Place, int Quantity)[] Pockets(long id) => [.. Carried(Has(id)).Select(item => (item.Kind, item.Place, item.Quantity))];

    private long PocketsOf(long id) => Has(id).Bags.Single().Uid;

    [Fact]
    public async Task Things_move_between_a_player_and_its_hero_and_stay_there()
    {
        if (MapTests.Client is null)
            return;
        long hat = Give(_first, Hat), sword = Give(_hero, Sword);
        Give(_hero, Balm, 12);
        using FakeClient client = await EnterWithHeroAsync();
        long own = PocketsOf(_first), its = PocketsOf(_hero);
        Task MoveAsync(long uid, long to, long from, int place) => client.SayAsync("MoveItemRequest", WorldChannel, new WireWriter().Long(uid).Long(to).Long(from).Short(place).Bool(false).ToArray());

        await MoveAsync(hat, its, own, 7);
        await SettleAsync(client);
        Assert.Empty(Pockets(_first));
        Assert.Contains((Hat, 7, 1), Pockets(_hero));
        await MoveAsync(sword, own, its, 3);
        await MoveAsync(hat, its, its, 9);                                                          // and inside of the bags of the hero
        await SettleAsync(client);
        Assert.Equal([(Sword, 3, 1)], Pockets(_first));
        Assert.Contains((Hat, 9, 1), Pockets(_hero));

        // The button that brings the things of the others: the client says from whom, and then to whom.
        client.Heard.Clear();
        await client.SayAsync("HandItemsRequest", WorldChannel, new WireWriter().Long(_hero).Long(_first).Short(2).Long(hat).Long(Carried(Has(_hero)).Single(item => item.Kind == Balm).Uid).Long(-1).ToArray());
        await SettleAsync(client);
        Assert.Equal(2, client.Heard.Count(each => each.Name == "InventoryChanges"));                // they go, and then they come
        Assert.Empty(Pockets(_hero));
        Assert.Equal([(Balm, 12), (Sword, 1), (Hat, 1)], Pockets(_first).Select(item => (item.Kind, item.Quantity)).OrderByDescending(item => item));
        Assert.Equal(3, Of(Player).Belongings!.In(own).Count());
    }

    /// <summary>A door that costs asks it of each that goes in, as its client counts it, and an item may come out of the bags of any.</summary>
    [Fact]
    public async Task A_way_with_a_price_is_paid_for_each_that_goes()
    {
        if (MapTests.Client is not { } folder)
            return;
        const long kama = 337;
        const int gate = 744, price = 5;
        WorldElement door = new WorldElements(folder).Of(kama).Values.Single(each => each.Kind == ElementKind.Teleporter && each.Parameter == $"{gate}");
        TeleporterExit exit = Teleporter.All(folder)[gate].Exits.Single();
        Assert.Equal(price, exit.Kamas);
        _store.Save(_store.Find(_first)! with { Place = new Place(kama, door.X, door.Y, door.Altitude) });
        Give(_first, Balm, 1);
        Give(_hero, Balm, 3);
        _store.Storage.Items.Pay(Player, 3 * price - _store.Storage.Items.Kamas(Player));
        using FakeClient client = await EnterWithHeroAsync();
        Task ThroughAsync() => client.SayAsync("TeleporterUseRequest", WorldChannel, new WireWriter().Long(door.Id).Int(exit.Id).Bool(false).Int(0).ToArray());

        await ThroughAsync();
        await SettleAsync(client);
        Assert.Equal((exit.X, exit.Y), (_store.Find(_first)!.Place.X, _store.Find(_first)!.Place.Y));
        Assert.Equal(price, _store.Storage.Items.Kamas(Player));
        await ThroughAsync();                                                                         // enough for one of them alone
        await SettleAsync(client);
        Assert.Equal(price, _store.Storage.Items.Kamas(Player));

        var from = _server.Items.ForAll(Of(Player), Balm, 2)!;
        Assert.Equal([(_first, 1), (_hero, 3)], from.Select(each => (each.Bags.Owner, each.Quantity)));
        Assert.Null(_server.Items.ForAll(Of(Player), Balm, 3));
    }

    [Fact]
    public async Task The_bags_of_a_hero_are_put_in_order_and_so_are_those_of_its_leader()
    {
        if (MapTests.Client is null)
            return;
        foreach (long id in new[] { _first, _hero })
            foreach (int kind in new[] { Balm, Sword, Hat })
                Give(id, kind);
        using FakeClient client = await EnterWithHeroAsync();
        const int byKind = 0, fromTheMost = 1, everyBag = 255;
        foreach (long id in new[] { _first, _hero })
        {
            client.Heard.Clear();
            await client.SayAsync("SortBagRequest", WorldChannel, new WireWriter().Byte(byKind).Long(id).Byte(everyBag).ToArray());
            await SettleAsync(client);
            Assert.Equal([(Hat, 0, 1), (Sword, 1, 1), (Balm, 2, 1)], Pockets(id));
            Assert.Equal(2, client.Heard.Count(each => each.Name == "InventoryChanges"));
            await client.SayAsync("SortBagRequest", WorldChannel, new WireWriter().Byte(byKind | fromTheMost).Long(id).Byte(0).ToArray());
            await SettleAsync(client);
            Assert.Equal([(Balm, 0, 1), (Sword, 1, 1), (Hat, 2, 1)], Pockets(id));
        }
    }

    [Fact]
    public async Task Who_has_a_scroll_is_who_learns_from_it()
    {
        if (MapTests.Client is not { } folder)
            return;
        const int learns = ItemUses.Use.Experience;
        Item scroll = new ItemBook(folder).Items.Values.First(item => item.Actions is [{ Kind: learns, Consumes: true } only] && ItemUses.NumbersOf(only).First() > 0);
        int worth = ItemUses.NumbersOf(scroll.Actions[0]).First();
        long uid = Give(_hero, scroll.Id, 2);
        using FakeClient client = await EnterWithHeroAsync();
        await client.SayAsync("ItemUseRequest", WorldChannel, new WireWriter().Int(scroll.Actions[0].Id).Long(uid).ToArray());
        await SettleAsync(client);
        Assert.Equal(1, Has(_hero).Find(uid)!.Quantity);
        Assert.Equal((100_000L, 50_000L + worth), (_store.Find(_first)!.Experience, _store.Find(_hero)!.Experience));
    }

    [Fact]
    public async Task What_comes_out_of_a_thing_of_a_hero_is_for_the_hero()
    {
        if (MapTests.Client is not { } folder)
            return;
        Item whole = new ItemBook(folder).Items.Values.First(item => item.Actions is [{ Kind: ItemUses.Use.SplitSet, Consumes: true }] && item.ToUse.Length == 0);
        long uid = Give(_hero, whole.Id);
        using FakeClient client = await EnterWithHeroAsync();
        await client.SayAsync("ItemUseRequest", WorldChannel, new WireWriter().Int(whole.Actions[0].Id).Long(uid).ToArray());
        await SettleAsync(client);
        Assert.Empty(Pockets(_first));
        Assert.True(Pockets(_hero).Length > 1);
        Assert.Null(Has(_hero).Find(uid));
    }

    /// <summary>Its client takes the number of the answer from those it asked for: with any other it asks again, or never lets another recipe be chosen.</summary>
    [Theory]
    [InlineData(1)]
    [InlineData(4)]
    public Task What_a_hero_has_goes_into_what_its_leader_makes_all_at_once(int times) => MakesAsync(times);

    [Fact]
    public Task Whoever_is_quick_at_it_makes_things_in_half_the_time() => MakesAsync(1, quick: true);

    /// <summary>A state that makes one twice as fast at everything that has to do with the crafts.</summary>
    internal const int ExceptionalCraftsman = 4564;

    private async Task MakesAsync(int times, bool quick = false)
    {
        if (MapTests.Client is not { } folder)
            return;
        var tables = CraftTable.All(folder);
        var book = new ItemBook(folder);
        WorldElement tap = new WorldElements(folder).Of(527).Values.First(each => each.Kind == ElementKind.CraftTable && int.TryParse(each.Parameter, out int id) && tables.ContainsKey(id));
        CraftTable table = tables[int.Parse(tap.Parameter)];
        Recipe recipe = Recipe.All(folder).Values.Where(each => each.Craft == table.Craft && (table.Recipes.Count == 0 || table.Recipes.Contains(each.Id)) && each.Level <= 1 && each.When.Length == 0 && each.Luck == 100
            && each.Ingredients.Select(part => part.Item).Distinct().Count() > 1 && each.Ingredients.All(part => book.Items[part.Item] is { IsForQuests: false, IsForAccountQuests: false })).MinBy(each => each.Milliseconds)!;
        var (kind, quantity) = recipe.Ingredients[0];
        Give(_hero, kind, quantity * times + 1);
        foreach (var part in recipe.Ingredients.Skip(1))
            Give(_first, part.Item, part.Quantity * times);
        _store.Save(_store.Find(_first)! with { Place = new Place(527, tap.X, tap.Y, tap.Altitude) });
        using FakeClient client = await EnterWithHeroAsync();
        if (quick)
            _server.Parts.Population.Everybody().Single().States[ExceptionalCraftsman] = new WorldState(ExceptionalCraftsman, 1, [], []);
        await client.SayAsync("MakeRequest", WorldChannel, new WireWriter().Long(tap.Id).Int(recipe.Id).Int(times).ToArray());
        WireReader begins = await client.WaitForAsync("MakingBegins");
        Assert.Equal((tap.Id, recipe.Id, 0, recipe.Milliseconds / (quick ? 2 : 1)), (begins.Long(), begins.Int(), (int)begins.Byte(), begins.Long()));
        client.Heard.Clear();
        await Task.Delay(TimeSpan.FromMilliseconds(recipe.Milliseconds));
        await client.SayAsync("OccupationEndRequest", WorldChannel, new WireWriter().Byte(OccupationEndRequest.Done).Short(Occupation.Making).ToArray());
        WireReader answer = await client.WaitForAsync("MakingAnswer");
        Assert.Equal((MakingAnswer.Fine, recipe.Craft, times), (answer.Byte(), answer.Int(), answer.Short()));
        await SettleAsync(client);
        Assert.DoesNotContain(client.Heard, each => each.Name == "MakingBegins");
        Assert.Equal(recipe.Products.Select(each => (each.Item, each.Quantity * times)).Order(), Pockets(_first).Select(each => (each.Kind, each.Quantity)).Order());
        Assert.Equal([(kind, 1)], Pockets(_hero).Select(each => (each.Kind, each.Quantity)));
    }

    [Fact]
    public async Task What_each_has_drunk_goes_to_the_fight_with_that_one_alone()
    {
        if (MapTests.Client is null)
            return;
        const int potion = 27576, state = 6254;
        var spells = new SpellBook(MapTests.Client);
        Assert.Contains((FighterStat.MoreExperience, 1), spells.State(state)!.Effects.Select(spells.Effect).Select(each => StatChange.Of(each!) ?? default));
        long uid = Give(_hero, potion, 2), own = Give(_first, potion);
        using FakeClient client = await EnterWithHeroAsync();
        WakfuConnection me = Of(Player);
        bool Took(long who) => _server.Parts.Fights.Challengers!.Of(_store.Find(who)!, me).Passives.Any(each => each.Id == -state);
        await client.SayAsync("ItemEffectsRequest", WorldChannel, new WireWriter().Long(uid).Byte(0).ToArray());
        await SettleAsync(client);
        Assert.Equal((false, true), (Took(_first), Took(_hero)));
        Assert.Empty(me.States);
        Assert.Equal(1, Has(_hero).Find(uid)!.Quantity);
        await client.SayAsync("ItemEffectsRequest", WorldChannel, new WireWriter().Long(own).Byte(0).ToArray());
        await SettleAsync(client);
        Assert.Equal((true, true), (Took(_first), Took(_hero)));

        // One of each, by the item's own condition: the state of the leader says nothing of the hero, nor the other way.
        await client.SayAsync("ItemEffectsRequest", WorldChannel, new WireWriter().Long(uid).Byte(0).ToArray());
        await SettleAsync(client);
        Assert.Equal(1, Has(_hero).Find(uid)!.Quantity);
        _store.Storage.Traits.Forget(_hero, _store.Storage.Traits.Starting(_hero, "state:").Single().Key);
        Assert.Equal((true, false), (Took(_first), Took(_hero)));
    }

    [Fact]
    public async Task A_hero_comes_into_the_guild_of_its_leader_with_no_questions()
    {
        if (MapTests.Client is null)
            return;
        const byte social = 6;
        using FakeClient client = await EnterAsync("one", _hero, "Tilvena");
        await client.SayAsync("HeroFollowRequest", WorldChannel, new WireWriter().Long(_first).ToArray());
        Assert.Equal(FollowerAnswer.Ok, (await client.WaitForAsync("FollowerAnswer")).Byte());
        await client.SayAsync("GuildInviteRequest", social, new WireWriter().ShortText("Belnador").ToArray());
        await client.WaitForAsync("GuildNews");
        await SettleAsync(client);
        Assert.Equal(new[] { _first, _hero }.Order(), _store.Storage.Guilds.All().Single().Members.Select(each => each.Id).Order());
    }

    [Fact]
    public async Task The_pet_of_a_hero_eats_what_either_of_them_has()
    {
        if (MapTests.Client is null)
            return;
        const int pet = 15819, meal = 18378;
        long its = Give(_hero, pet), own = Give(_first, meal, 2);
        using FakeClient client = await EnterWithHeroAsync();
        await client.SayAsync("PetFeedRequest", WorldChannel, new WireWriter().Long(its).Long(own).Int(1).ToArray());
        WireReader told = await client.WaitForAsync("PetChanged");
        Assert.Equal((_hero, its), (told.Long(), told.Long()));
        await SettleAsync(client);
        Assert.Equal(1, Has(_first).Find(own)!.Quantity);
        Assert.True(Has(_hero).Find(its)!.Pet!.Experience > 0);
    }

    [Fact]
    public async Task What_a_hero_has_is_sold_out_of_as_many_piles_as_it_takes()
    {
        if (MapTests.Client is null)
            return;
        long balm = Give(_hero, Balm, 5);
        Give(_first, Balm, 1);
        _store.Save(_store.Find(_first)! with { Place = new Place(527, -2, -28, 3) });                 // by the board of the market
        using FakeClient client = await EnterWithHeroAsync();
        long pockets = PocketsOf(_hero), apart = _store.Storage.Items.NextUid();
        await client.SayAsync("MoveItemRequest", WorldChannel, new WireWriter().Long(balm).Long(pockets).Long(pockets).Short(9).Bool(true).Long(apart).Short(2).ToArray());
        await SettleAsync(client);
        Assert.Equal(2, Pockets(_hero).Length);
        async Task<MarketAnswer> SellAsync(int quantity)
        {
            await client.SayAsync("MarketSellRequest", WorldChannel, new WireWriter().Long(balm).Int(quantity).Long(100).Byte(0).ToArray());
            return (MarketAnswer)(await client.WaitForAsync("MarketSellResult")).Byte();
        }

        Assert.Equal(MarketAnswer.NotSoMany, await SellAsync(6));
        Assert.Equal(MarketAnswer.Done, await SellAsync(4));
        await SettleAsync(client);
        Assert.Equal(1, Pockets(_hero).Sum(item => item.Quantity));
        Assert.Equal([(Balm, 0, 1)], Pockets(_first));
    }

    /// <summary>The larvae leave their powder to who is at the quest that asks for it, whichever of those that are together.</summary>
    [Fact]
    public async Task What_monsters_leave_for_a_quest_falls_to_who_is_at_it_until_it_has_enough()
    {
        if (MapTests.Client is not { } folder)
            return;
        const int larva = 125, powder = 18021, monkeys = 1727, collected = 3321, rum = 15853, birdsigh = 1186, jam = 9748;
        long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        _store.Storage.Quests.Save(_hero, new QuestLog { Started = { [birdsigh] = now } });
        using FakeClient client = await EnterWithHeroAsync();
        WakfuConnection side = Of(Player);
        QuestHandler quests = _server.Parts.Quests;
        Assert.False(quests.MayFall(side, _first, powder));
        Assert.Equal((false, true), (quests.MayFall(side, _first, rum), quests.MayFall(side, _hero, rum)));
        Assert.True(quests.MayFall(side, _first, jam));                                              // of the others nothing is asked
        side.Quests!.Started[monkeys] = now;
        Assert.Equal((true, false), (quests.MayFall(side, _first, powder), quests.MayFall(side, _hero, powder)));
        side.Quests.Goals.Add(collected);
        Assert.False(quests.MayFall(side, _first, powder));
        Has(_hero).Add(rum, 5, out _);
        Assert.Equal(5, Has(_hero).Count(rum));
        Assert.False(quests.MayFall(side, _hero, rum));

        Server.Data.Monster green = Server.Data.Monster.All(folder)[larva];
        int Fallen(bool may) => Server.Fights.Loot.Of(Enumerable.Repeat(green, 200), 0, new Random(5), may: item => item != powder || may).Where(drop => drop.Item == powder).Sum(drop => drop.Quantity);
        Assert.Equal(0, Fallen(false));
        Assert.InRange(Fallen(true), 5, 50);
    }

    /// <summary>The client shows over the head of each of its characters what it has got only when it is told aloud, and it finds whose it is by the bag.</summary>
    [Fact]
    public async Task What_each_of_ones_characters_wins_is_told_aloud()
    {
        if (MapTests.Client is not { } folder)
            return;
        using FakeClient client = await EnterWithHeroAsync();
        WakfuConnection side = Of(Player);
        FightHandler fights = _server.Parts.Fights;
        Server.Data.Monster generous = new(17, 1, 20, 20) { Drops = [new(Balm, 1)] };
        foreach (long winner in new[] { _first, _hero })
        {
            var who = new Challenger(winner, ActorKind.Player, 8, 20, new Place(1, 0, 0, 0)) { Health = 100 };
            var fight = new Fight(1, new Arena(who.Place, null), [who], [who with { Id = -1, Kind = ActorKind.Monster }], new HandClock(), _ => Task.CompletedTask);
            int had = Has(winner).Count(Balm);
            var gives = (Task)typeof(FightHandler).GetMethod("LootAsync", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
                .Invoke(fights, [side, fight.Fighters[0], new (Server.Data.Monster, int)[] { (generous, 20) }, null, 0, fight, new SharedTries(1)])!;
            await gives;
            Assert.True(Has(winner).Count(Balm) > had);
            Assert.True((await client.WaitForAsync("InventoryChanges")).Bool());
        }
    }

    /// <summary>All that the client marks so and that is for a quest is asked about, but for what no quest names.</summary>
    [Fact]
    public void Each_thing_of_a_quest_that_is_not_for_everybody_has_its_rule()
    {
        if (MapTests.Client is not { } folder)
            return;
        // Tokens of the feasts, tears that a dozen quests want, notes and a key: the client does not say when they fall.
        int[] unsaid = [15135, 18747, 19009, 20391, 20815, 21602, 26342, 28380, 28381, 28382];
        IReadOnlyDictionary<int, string> rules = QuestContent.Load(new WakfuSettings().ContentFolder).Drops;
        var items = new ItemBook(folder).Items;
        var drops = Server.Data.Monster.All(folder).Values.SelectMany(monster => monster.Drops).ToLookup(drop => drop.Item);
        int[] ofQuests = [.. drops.Where(same => same.Any(drop => drop.Conditional) && items.GetValueOrDefault(same.Key) is { } item && (item.IsForQuests || item.IsForAccountQuests)).Select(same => same.Key).Order()];
        Assert.Equal(ofQuests, rules.Keys.Where(ofQuests.Contains).Concat(unsaid).Order());
        Assert.All(rules.Keys, item => Assert.Contains(drops[item], drop => drop.Conditional));
        var goals = Server.Data.Quest.All(folder);
        Assert.All(rules.Values, when =>
        {
            int[] numbers = [.. System.Text.RegularExpressions.Regex.Matches(when, @"\d+").Select(match => int.Parse(match.Value))];
            Assert.Contains(goals[numbers[0]].Goals, goal => goal.Id == numbers[1]);
        });
    }

    [Fact]
    public async Task The_chest_of_the_account_takes_from_a_hero_and_gives_to_it()
    {
        if (MapTests.Client is null)
            return;
        long hat = Give(_hero, Hat), balm = Give(_first, Balm, 12);
        using FakeClient client = await EnterWithHeroAsync();
        await client.SayAsync("ChestPutRequest", WorldChannel, new WireWriter().Short(1).ShortText("1").Short(2).Long(hat).Short(0).Short(1).Long(balm).Short(1).Short(12).ToArray());
        await client.WaitForAsync("AccountChestCells");
        Assert.Empty(Pockets(_hero));
        Assert.Empty(Pockets(_first));

        await client.SayAsync("ChestTakeRequest", WorldChannel, new WireWriter().Long(_hero).ShortText("1").Short(1).Int(Balm).Short(1).Short(5).Long(PocketsOf(_hero)).Short(4).ToArray());
        await client.WaitForAsync("AccountChestCells");
        Assert.Equal([(Balm, 4, 5)], Pockets(_hero));
        Assert.Empty(Pockets(_first));
    }

    [Fact]
    public async Task What_is_taken_whole_from_the_chest_is_kept_by_whoever_takes_it()
    {
        if (MapTests.Client is null)
            return;
        long hat = Give(_hero, Hat), balm = Give(_first, Balm, 12);
        Give(_hero, Balm, 3);
        using FakeClient client = await EnterWithHeroAsync();
        async Task TakeAsync(long who, int kind, int cell, int quantity, int place)
        {
            await client.SayAsync("ChestTakeRequest", WorldChannel, new WireWriter().Long(who).ShortText("1").Short(1).Int(kind).Short(cell).Short(quantity).Long(PocketsOf(who)).Short(place).ToArray());
            await client.WaitForAsync("AccountChestCells");
        }

        await client.SayAsync("ChestPutRequest", WorldChannel, new WireWriter().Short(1).ShortText("1").Short(2).Long(hat).Short(0).Short(1).Long(balm).Short(1).Short(12).ToArray());
        await client.WaitForAsync("AccountChestCells");
        int withHero = Carried(Has(_hero)).Single().Place;
        await TakeAsync(_first, Hat, 0, 1, 6);                                                       // to a free place, with its number
        Assert.Equal([(Hat, 6, 1)], Pockets(_first));
        await TakeAsync(_hero, Balm, 1, 12, withHero);                                               // and on those that there are
        Assert.Equal([(Balm, withHero, 15)], Pockets(_hero));
        Assert.Empty(_store.Storage.Items.Of(-Player));                                              // nothing is left behind, nor twice
    }

    [Fact]
    public async Task A_hero_carries_a_bag_of_its_leader_and_puts_it_away()
    {
        if (MapTests.Client is not { } folder)
            return;
        var book = new ItemBook(folder);
        long bag = Give(_first, book.Bags.Values.First(kind => kind.Types.Count == 0 && kind.Id != Belongings.Pockets && book.Items.GetValueOrDefault(kind.Id) is { IsOfOneCharacter: false }).Id);
        using FakeClient client = await EnterWithHeroAsync();
        await client.SayAsync("CarryBagRequest", WorldChannel, new WireWriter().Long(bag).Long(PocketsOf(_first)).Long(_hero).Byte(1).ToArray());
        Assert.Equal(_hero, (await client.WaitForAsync("BagCarried")).Long());
        Assert.Equal([0, 1], Has(_hero).Bags.Select(each => each.Place));
        Assert.Empty(Pockets(_first));

        long own = PocketsOf(_first);
        await client.SayAsync("PutBagAwayRequest", WorldChannel, new WireWriter().Long(own).Long(bag).Long(0).Long(own).Byte(-1).ToArray());
        WireReader away = await client.WaitForAsync("BagPutAway");
        Assert.Equal((_first, bag), (away.Long(), away.Long()));                                     // which bag goes, for the client to take it off
        Assert.Single(Has(_hero).Bags);
        Assert.Single(Pockets(_first));
    }

    /// <summary>What it wears, without the emblems of its builds of other levels.</summary>
    private static IEnumerable<long> GearOf(Belongings its) => its.Equipment.Where(item => !LevelBracket.IsEmblem(item.Kind)).Select(item => item.Uid).Order();

    [Fact]
    public async Task A_hero_puts_on_what_its_leader_carries()
    {
        if (MapTests.Client is null)
            return;
        long hat = Give(_first, Hat), sword = Give(_hero, Sword);
        foreach (var (who, uid) in new[] { (_first, hat), (_hero, sword) })
        {
            Has(who).Change(uid, item => item with { Sockets = [new Socket(1)], Damage = 1, Resistance = 1 });
            _store.Save(Kept(who) with { Experience = Experience.Of(60) });
        }

        using FakeClient client = await EnterWithHeroAsync();
        async Task<BuildSaved> WearAsync(long who, params (int Position, long Uid)[] worn)
        {
            var items = new ProtoWriter();
            foreach (var (position, uid) in worn)
                items.Message(1, new ProtoWriter().Number(1, uid).Number(2, position));
            items.Number(53, BuildSheet.OwnLevel);
            await client.SayAsync("BuildSaveRequest", WorldChannel, new WireWriter().Long(who).Block(new ProtoWriter().Number(1, 0).Text(2, "Mine").Number(3, BuildSheet.OwnLevel).ToArray())
                .Block(items.ToArray()).Block([]).Block([]).ToArray());
            WireReader now = await client.WaitForAsync("BuildNow");
            Assert.Equal((who, 0), (now.Long(), now.Int()));
            var answer = (BuildSaved)now.Byte();
            await SettleAsync(client);
            return answer;
        }

        Assert.Equal(BuildSaved.Ok, await WearAsync(_hero, ((int)WornAt.Head, hat), ((int)WornAt.FirstWeapon, sword)));
        Assert.Empty(Pockets(_first));
        Assert.Equal([hat, sword], GearOf(Has(_hero)));
        Assert.Equal(2, _store.Storage.Builds.Of(_hero).Builds.Single(build => build.Index == 0).Worn.Count);

        // What another one wears is not in any bag, and stays on it.
        Assert.Equal(BuildSaved.SomeItemsLeftOut, await WearAsync(_first, ((int)WornAt.Head, hat)));
        Assert.Equal(BuildSaved.Ok, await WearAsync(_hero));
        Assert.Equal(BuildSaved.Ok, await WearAsync(_first, ((int)WornAt.Head, hat)));
        Assert.Equal([hat], GearOf(Of(Player).Belongings!));
        Assert.Equal([(Sword, 1)], Pockets(_hero).Select(item => (item.Kind, item.Quantity)));
    }

    /// <summary>The client offers all that its characters wear, and counts the shards of all of them.</summary>
    [Fact]
    public async Task What_a_hero_or_a_companion_wears_is_enchanted_with_the_shards_of_them_all()
    {
        if (MapTests.Client is not { } folder)
            return;
        var book = new ItemBook(folder);
        Item cape = book.Items[9495], bonus = book.Items.Values.First(item => item.SocketBonus is { Colour: SocketRolls.Red } rules && rules.HighestIn(cape.Level) >= 1);
        int cost = bonus.SocketBonus!.ShardsFor(1);
        const int cloak = (int)WornAt.Back;
        long[] heroes = [_hero, Keep(Player, "Orvelin", 3, 0, Here)];
        _store.Save(Kept(_first) with { Place = new Place(527, 73, -18, 4) });                       // beside a table
        long companion = _store.Storage.Companions.Add(Player, 2694, 0, "").MemberId;
        OwnedItem Worn(long uid, long owner) => new(uid, owner, cape.Id) { Bag = OwnedItem.Worn, Place = cloak, Sockets = [new Socket(SocketRolls.Red), new Socket(SocketRolls.Red), new Socket(SocketRolls.Red)] };
        long ofHero = _store.Storage.Items.NextUid(), ofCompanion = _store.Storage.Items.NextUid();
        _store.Storage.Items.Save([Worn(ofHero, heroes[1]), Worn(ofCompanion, companion)], []);
        Give(_first, Enchanting.Shards, cost);
        Give(heroes[0], Enchanting.Shards, 2 * cost);

        using FakeClient client = await EnterWithHeroAsync();
        await client.SayAsync("HeroFollowRequest", WorldChannel, new WireWriter().Long(heroes[1]).ToArray());
        Assert.Equal(FollowerAnswer.Ok, (await client.WaitForAsync("FollowerAnswer")).Byte());
        async Task<(EnchantingError Error, long Who)> PutAsync(long uid, int shards, params int[] sockets)
        {
            WireWriter asked = new WireWriter().Long(uid).Byte(sockets.Length);
            foreach (int socket in sockets)
                _ = shards == 0 ? asked.Byte(socket).Int(0) : asked.Byte(socket).Int(bonus.Id).Int(shards);
            await client.SayAsync("SocketBonusesRequest", WorldChannel, asked.ToArray());
            WireReader answer = await client.WaitForAsync("SocketBonusesDone");
            var error = (EnchantingError)answer.Byte();
            return (error, error == EnchantingError.None ? answer.Long() : 0);
        }

        int Shards() => new[] { _first, heroes[0], heroes[1] }.Sum(id => Has(id).Count(Enchanting.Shards));
        Assert.Equal((EnchantingError.None, heroes[1]), await PutAsync(ofHero, cost, 0, 1));         // some of one and some of another; and its client reckons again how that one is
        Assert.Equal(cost, Shards());
        Assert.Equal([bonus.Id, bonus.Id, 0], Has(heroes[1]).Find(ofHero)!.Sockets.Select(socket => socket.Rune));
        Assert.Equal((EnchantingError.None, companion), await PutAsync(ofCompanion, cost, 2));
        Assert.Equal(new Socket(SocketRolls.Red, bonus.Id, cost), _store.Storage.Items.Of(companion).Single().Sockets[2]);
        Assert.Equal(0, Shards());
        Assert.Equal((EnchantingError.WrongBonus, 0), await PutAsync(ofHero, cost, 2));
        Assert.Equal((EnchantingError.None, heroes[1]), await PutAsync(ofHero, 0, 0));
        Assert.Equal(-Enchanting.Cost(cost, 0), Shards());
    }

    /// <summary>Its client asks for a table only for the sockets, for what is given up and for the bonuses that are changed or taken out.</summary>
    [Fact]
    public async Task What_a_hero_wears_gets_bonuses_and_sublimations_without_a_table()
    {
        if (MapTests.Client is not { } folder)
            return;
        var book = new ItemBook(folder);
        Item cape = book.Items[9495], bonus = book.Items.Values.First(item => item.SocketBonus is { Colour: SocketRolls.Red } rules && rules.HighestIn(cape.Level) >= 1),
            sublimation = book.Items.Values.First(item => item.Sublimation is { IsSpecial: false });
        _store.Save(Kept(_first) with { Place = new Place(527, 11, 12, 0) });
        long uid = _store.Storage.Items.NextUid();
        _store.Storage.Items.Save([new(uid, _hero, cape.Id) { Bag = OwnedItem.Worn, Place = (int)WornAt.Back, Charges = 5, Sockets = [.. Enumerable.Repeat(new Socket(SocketRolls.White), 4)] }], []);
        int cost = bonus.SocketBonus!.ShardsFor(1);
        Give(_first, Enchanting.Shards, 50 * cost);
        Give(_first, sublimation.Id, 1);

        using FakeClient client = await EnterWithHeroAsync();
        async Task<EnchantingError> AskAsync(string request, WireWriter with, string answer)
        {
            await client.SayAsync(request, WorldChannel, with.ToArray());
            return (EnchantingError)(await client.WaitForAsync(answer)).Byte();
        }

        WireWriter four = new WireWriter().Long(uid).Byte(4);
        foreach (int socket in Enumerable.Range(0, 4))
            _ = four.Byte(socket).Int(bonus.Id).Int(cost);
        Assert.Equal(EnchantingError.None, await AskAsync("SocketBonusesRequest", four, "SocketBonusesDone"));
        Assert.Equal(46 * cost, Has(_first).Count(Enchanting.Shards));
        Assert.All(Has(_hero).Find(uid)!.Sockets, socket => Assert.Equal(new Socket(SocketRolls.White, bonus.Id, cost), socket));
        Assert.Equal(EnchantingError.NotAtTable, await AskAsync("SocketBonusesRequest", new WireWriter().Long(uid).Byte(1).Byte(0).Int(0), "SocketBonusesDone"));
        Assert.Equal(EnchantingError.NotAtTable, await AskAsync("SocketActionRequest", new WireWriter().Long(uid).Byte((int)SocketAction.Order), "SocketActionDone"));
        Assert.Equal(EnchantingError.None, await AskAsync("SublimationPutRequest", new WireWriter().Long(uid).Int(sublimation.Id), "SublimationPut"));
        Assert.Equal((sublimation.Id, 5), (Has(_hero).Find(uid)!.Sublimation, Has(_hero).Find(uid)!.Charges));
        Assert.Equal(EnchantingError.None, await AskAsync("SublimationTakeRequest", new WireWriter().Long(uid).Bool(false), "SublimationTaken"));
        Assert.Equal(0, Has(_hero).Find(uid)!.Sublimation);
    }

    /// <summary>
    /// The end of the tour of Astrub gives kamas that the client marks as of the account, so only one of the characters gets them, and a
    /// permit to each; with it comes the quest of the mount, never the old one that asked for none, and all that comes after goes on.
    /// </summary>
    [Fact]
    public async Task A_reward_of_the_account_is_given_once_and_the_permit_brings_the_quest_of_the_mount()
    {
        if (MapTests.Client is null)
            return;
        const int arrival = 5568, tour = 5569, mount = 5594, oldMount = 2013, training = 2014, permit = 32777, dragoturkey = 18682, ofTheAccount = 10369, kamas = 500;
        const long enough = 20_000_000;
        foreach (long id in new[] { _first, _hero })
        {
            _store.Save(_store.Of(Player).Single(each => each.Id == id) with { Experience = enough, Place = new Place(527, -88, -57, 0) });
            _store.Storage.Quests.Save(id, new QuestLog { Finished = { [arrival] = 1 }, Started = { [arrival] = 1, [tour] = 1 } });
        }

        using FakeClient client = await EnterWithHeroAsync();
        WakfuConnection side = _server.Parts.Population.Everybody().Single(each => each.Character?.Id == _first);
        QuestLog Log(long id) => _store.Storage.Quests.Of(id);
        Assert.DoesNotContain(oldMount, Log(_first).Started.Keys);                   // it is beside the one who gives it
        long before = _store.Storage.Items.Kamas(Player);
        client.Heard.Clear();
        await _server.Parts.Residents.DoAsync(side, new Deed { Goals = [11516, 11517, 11518, 11519] });
        await SettleAsync(client);
        Assert.Equal(before + kamas, _store.Storage.Items.Kamas(Player));
        Assert.Contains(_store.Storage.Quests.RewardsOf(Player)!, each => each.Reward == ofTheAccount && each.CharacterId == _first);
        Assert.Single(client.Heard, each => each.Name == "AccountRewards");
        foreach (long id in new[] { _first, _hero })
        {
            Assert.Contains(tour, Log(id).Finished.Keys);
            Assert.Contains(mount, Log(id).Started.Keys);
            Assert.DoesNotContain(oldMount, Log(id).Started.Keys);
        }

        await _server.Parts.Residents.DoAsync(side, new Deed { Goals = [4073, 11547] });
        Assert.True(side.Belongings!.Count(permit) > 0);                             // one thing of the account for them all
        Assert.Equal(1, side.Belongings.Count(dragoturkey));
        foreach (long id in new[] { _first, _hero })
        {
            Assert.True(Log(id).Finished.ContainsKey(mount) && Log(id).Finished.ContainsKey(oldMount));
            Assert.Contains(training, Log(id).Started.Keys);
        }
    }

    /// <summary>What the characters of an account had done before the server kept count of it is of the account as well.</summary>
    [Fact]
    public async Task Whoever_comes_in_is_told_what_its_account_has_had()
    {
        if (MapTests.Client is null)
            return;
        const int tour = 5569, ofTheAccount = 10369;
        _store.Storage.Quests.Save(_hero, new QuestLog { Finished = { [tour] = 77 }, Started = { [tour] = 1 } });
        (FakeClient client, _) = await FakeClient.ArriveAsync(_server.Port, "one");
        using (client)
        {
            await client.SayAsync("CharacterSelectionRequest", Channel, new WireWriter().Long(_first).LongText("Belnador").ToArray());
            await client.WaitForAsync("EnterWorld");
            await client.SayAsync("PlayerLanguage", WorldChannel, "en"u8.ToArray());
            WireReader told = await client.WaitForAsync("AccountRewards");
            Assert.Equal((1, ofTheAccount, _hero, 77L), (told.Int(), told.Int(), told.Long(), told.Long()));
            Assert.Equal("Tilvena", System.Text.Encoding.UTF8.GetString(told.Raw(told.Byte())));
            Assert.Equal(0, told.Left);
        }
    }

    /// <summary>
    /// The sheet of a character asks for its build when it is opened. Its client was sent all the equipment again, and what was
    /// enchanted with the sheet open went back in it to how it had been.
    /// </summary>
    [Fact]
    public async Task Playing_a_build_again_does_not_send_the_equipment_again()
    {
        if (MapTests.Client is null)
            return;
        using FakeClient client = await EnterWithHeroAsync();
        foreach (long who in new[] { _first, _hero })
        {
            client.Heard.Clear();
            await client.SayAsync("BuildUseRequest", WorldChannel, new WireWriter().Long(who).Byte(0).ToArray());
            await client.WaitForAsync("BuildInUse");
            await SettleAsync(client);
            Assert.DoesNotContain(client.Heard, each => each.Name == "CharacterEquipment");
        }
    }

    /// <summary>Another player with a hero of its own.</summary>
    private async Task<(FakeClient Client, long Hero)> NeighbourWithHeroAsync()
    {
        long hero = Keep(Neighbour, "Orvelin", 9, 0, Here);
        FakeClient near = await EnterAsync("other", _other, "Selmaris");
        await near.SayAsync("HeroFollowRequest", WorldChannel, new WireWriter().Long(hero).ToArray());
        await near.WaitForAsync("FollowerAnswer");
        return (near, hero);
    }

    private async Task GoTogetherAsync(FakeClient client, FakeClient near)
    {
        await client.SayAsync("PartyInviteRequest", WorldChannel, new WireWriter().Byte(1).Long(0).Long(0).Byte(0).ShortText("Selmaris").ToArray());
        await near.WaitForAsync("PartyInvitation");
        await near.SayAsync("PartyAnswerRequest", WorldChannel, new WireWriter().Byte(1).Bool(true).ShortText("Belnador").ShortText("Selmaris").Long(_first).ToArray());
    }

    [Fact]
    public async Task Whoever_joins_a_party_with_its_heroes_keeps_them()
    {
        using FakeClient client = await EnterWithHeroAsync();
        (FakeClient near, long hero) = await NeighbourWithHeroAsync();
        using (near)
        {
            near.Heard.Clear();
            await GoTogetherAsync(client, near);
            (long leader, Dictionary<long, bool> isHero) = await PartyAsync(near);
            Assert.Equal((_first, 4), (leader, isHero.Count));
            Assert.Equal([_hero, hero], isHero.Where(each => each.Value).Select(each => each.Key).Order());
            await SettleAsync(near);
            Assert.DoesNotContain(near.Heard, each => each.Name == "PartyMembersLeft");              // with it, its client would let go of them
        }
    }

    /// <summary>A new client knows nothing of the hero it had in its fight: it is told of it, and of its party, before it is told of the fight.</summary>
    [Fact]
    public async Task A_hero_is_with_its_player_again_when_it_comes_back_to_the_fight()
    {
        using (FakeClient client = await EnterWithHeroAsync())
        {
            await FightAsync(client);
            await client.SayAsync("FightReadyRequest", WorldChannel, new WireWriter().Bool(true).ToArray());
            await client.WaitForAsync("FighterTurnStart");
        }

        for (int wait = 0; wait < 250 && _server.Parts.Population.Everybody().Any(each => each.Account?.Id == Player); wait++)
            await Task.Delay(20);
        using FakeClient again = await EnterAsync("one", _first, "Belnador");
        List<string> told = [.. again.Heard.Select(each => each.Name)];
        Assert.InRange(told.IndexOf("HeroInformation"), 0, told.IndexOf("FightCreation"));
        Assert.True(told.IndexOf("FightCreation") < told.IndexOf("FightReturn"));
        Fight fight = _server.Parts.Fights.Of(Of(Player))!;
        Assert.Equal([_first, _hero], fight.Fighters.Where(each => each.Who.Client == Of(Player)).Select(each => each.Id).Order());
        Assert.Equal(_hero, Assert.Single(_server.Parts.Fights.FollowersOf(Of(Player))).Id);
    }

    private Task FightAsync(FakeClient client) => FightAsync(client, _server.Parts.Fights, Of(Player));

    private static async Task FightAsync(FakeClient client, FightHandler fights, WakfuConnection who)
    {
        await fights.MeetAsync(who, [Monster.All(MapTests.Client!).Values.First(kind => kind.MinLevel <= 5 && kind.ExperienceAt(kind.MinLevel) > 0).Id], new Ordeal(), (_, _) => Task.CompletedTask);
        await client.WaitForAsync("FightCreationEnd");
    }

    [Fact]
    public async Task The_heroes_of_both_players_fight_together_and_all_are_seen()
    {
        if (MapTests.Client is null)
            return;
        using FakeClient client = await EnterWithHeroAsync();
        (FakeClient near, long hero) = await NeighbourWithHeroAsync();
        using (near)
        {
            await GoTogetherAsync(client, near);
            await PartyAsync(near);
            await SettleAsync(near);
            near.Heard.Clear();
            await FightAsync(client);
            await near.WaitForAsync("FightPlacementStart");                                          // its client asks then whether to go there too
            Assert.Contains(_hero, Spawned(near));

            client.Heard.Clear();
            near.Heard.Clear();
            await near.SayAsync("FightWithActorRequest", WorldChannel, new WireWriter().Long(_first).ToArray());
            await near.WaitForAsync("FightJoin");
            await SettleAsync(near);
            await SettleAsync(client);
            var side = _server.Parts.Fights.Of(Of(Neighbour))!.Fighters.Where(each => each.Team == 0).ToList();
            Assert.Equal([_first, _hero, _other, hero], side.Select(each => each.Id).Order());
            Assert.Equal([Of(Player), Of(Player), Of(Neighbour), Of(Neighbour)], side.OrderBy(each => each.Id).Select(each => each.Who.Client));

            Assert.True(client.HasHeard("FightJoin", hero) && near.HasHeard("FightJoin", hero));
            Assert.Equal([hero], Spawned(client).Except([_other]));                                  // each has its own already
            Assert.Equal([_hero], Spawned(near).Except([_first, _other]));
        }
    }

    /// <summary>The lessons of the dojo of Rii (quest 5143, "Principles of Combat"), as its replies begin them.</summary>
    [Theory]
    [InlineData(13322, 10574)]
    [InlineData(13323, 10575)]
    public async Task A_lesson_is_fought_by_the_leader_alone_and_counts_for_its_heroes(int reply, int goal)
    {
        if (MapTests.Client is null)
            return;
        const int principles = 5143, right = 1102, wrong = 1103;
        _store.Save(Kept(_first) with { Place = new Place(1388, 0, -17, 0) });
        foreach (long id in new[] { _first, _hero })
            _store.Storage.Quests.Save(id, new QuestLog { Started = { [principles] = 1 }, Goals = [10606, .. goal == 10574 ? Array.Empty<int>() : [10574]] });
        using FakeClient client = await EnterWithHeroAsync();
        WakfuConnection me = Of(Player);
        Deed lesson = NpcContent.Load(new WakfuSettings().ContentFolder).Deeds[reply];
        await _server.Parts.Residents.DoAsync(me, lesson);
        await client.WaitForAsync("FightCreationEnd");
        Fight fight = _server.Parts.Fights.Of(me)!;
        Assert.Equal(_first, Assert.Single(fight.Fighters, each => each.Team == 0).Id);
        // The mat in the middle of the dojo and what goes round it, with the bag on its middle and the player three cells in front.
        Assert.Equal((-5, 5, -18, -8), (fight.Arena.All.Min(cell => cell.X), fight.Arena.All.Max(cell => cell.X), fight.Arena.All.Min(cell => cell.Y), fight.Arena.All.Max(cell => cell.Y)));
        Assert.Equal([(0, -10), (0, -13)], fight.Fighters.Select(each => (each.Cell.X, each.Cell.Y)));
        await client.SayAsync("FightReadyRequest", WorldChannel, new WireWriter().Bool(true).ToArray());
        await client.WaitForAsync("FighterTurnStart");
        if (lesson.FromBehind)                           // the cell behind the bag, and those from where it is not hit well
            Assert.Equal((1, 3), (fight.Zones.Count(zone => zone.Row.Id == right), fight.Zones.Count(zone => zone.Row.Id == wrong)));

        await WinAsync();
        await client.WaitForAsync("FightReport");
        await SettleAsync(client);
        Assert.All(new[] { _first, _hero }, id => Assert.Contains(goal, _store.Storage.Quests.Of(id).Goals));
    }

    /// <summary>
    /// The other thing Airyna offers, "Fight a Mr. Punchy": one that lasts a million, whose state gives each player at first her own
    /// one (9235) and with it the six spells of the fourth bar. Nothing is won there and giving up costs nothing.
    /// </summary>
    [Fact]
    public async Task A_player_trains_with_the_doll_of_a_million_health_and_the_spells_that_go_with_it()
    {
        if (MapTests.Client is null)
            return;
        const int airyna = 5460, train = 1252, doll = 2335, isDoll = 4455, enchantment = 9235, bar = 3, sturdier = 9250;
        const int teleports = 8553, hurts = 8554, heals = 8555, armours = 8556, resists = 8557, calls = 8558;
        _store.Save(Kept(_first) with { Place = new Place(1388, 0, -17, 0) });
        using FakeClient client = await EnterWithHeroAsync();
        WakfuConnection me = Of(Player);
        long experience = me.Character!.Experience;
        await client.SayAsync("NpcActionRequest", WorldChannel, new WireWriter().Long(_server.Parts.Residents.Find(1388, airyna)!.Value.Id).Long(train).ToArray());
        await client.WaitForAsync("FightCreationEnd");
        Fight fight = _server.Parts.Fights.Of(me)!;
        Fighter bag = Assert.Single(fight.Fighters, each => each.Team == 1);
        Assert.Equal((doll, 1_000_000), (bag.Who.Breed, bag.Health));
        await client.SayAsync("FightReadyRequest", WorldChannel, new WireWriter().Bool(true).ToArray());
        await client.WaitForAsync("FighterTurnStart");

        Assert.NotNull(bag.InState(isDoll));
        Assert.Null(bag.InState(enchantment));
        Fighter[] ours = [.. fight.Fighters.Where(each => each.Team == 0)];
        Assert.Equal(2, ours.Length);                                                // it is no lesson: the heroes come too
        foreach (Fighter one in ours)
        {
            Assert.NotNull(one.InState(enchantment));
            Assert.Equal([teleports, hurts, heals, armours, resists, calls], one.Lasting.Where(each => each.Lends is not null && each.Detail.Contains((19, bar))).Select(each => each.Lends!.Id));
        }

        Fighter mine = ours.Single(each => each.Id == _first);
        FightSpell Lent(int id) => mine.Castable.Single(each => each.Id == id);
        fight.Cast(mine, Lent(hurts), bag.Cell);
        Assert.Equal(500_000, bag.Health);
        fight.Cast(mine, Lent(heals), bag.Cell);
        Assert.Equal(1_000_000, bag.Health);
        fight.Cast(mine, Lent(armours), bag.Cell);
        Assert.True(bag.Armor > 0);
        fight.Cast(mine, Lent(resists), bag.Cell);
        Assert.Equal(1, bag.InState(sturdier)?.Level);
        var free = new Cell(3, -13, bag.Cell.Altitude);
        fight.Cast(mine, Lent(calls), free);
        Fighter another = Assert.Single(fight.Fighters, each => each.Who.Breed == doll && each != bag);
        Assert.Equal(free, another.Cell);
        Assert.NotNull(another.InState(isDoll));
        int side = another.Team;
        fight.Cast(mine, Lent(calls), free);
        Assert.Equal(1 - side, another.Team);
        var there = new Cell(-3, -13, bag.Cell.Altitude);
        fight.Cast(mine, Lent(teleports), there);
        Assert.Equal(there, mine.Cell);

        client.Heard.Clear();
        await client.SayAsync("FightGiveUpRequest", WorldChannel, []);
        await client.WaitForAsync("FightReport");
        await SettleAsync(client);
        Assert.Equal(experience, me.Character!.Experience);
        Assert.DoesNotContain(client.Heard, each => each.Name == "InventoryChanges");
        Assert.Equal(new Place(1388, there.X, there.Y, 0), me.Character.Place);      // where it stood, and on its feet
        Assert.False(client.HasHeard("CharacterDeath", _first));
    }

    /// <summary>The players that have come into sight.</summary>
    private static IEnumerable<long> Spawned(FakeClient client) => client.Heard.Where(each => each.Name == "ActorSpawn").SelectMany(each =>
    {
        var spawn = new WireReader(each.Body);
        spawn.Bool();
        List<long> players = [];
        for (int left = spawn.Byte(); left > 0; left--)
        {
            int kind = spawn.Byte();
            long id = spawn.Long();
            spawn.Raw(spawn.Short());
            if (kind == ActorKind.Player)
                players.Add(id);
        }

        return players;
    }).Distinct();

    /// <summary>All the monsters of a fight fall at once.</summary>
    private async Task WinAsync()
    {
        const BindingFlags any = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
        Fight fight = _server.Parts.Fights.Of(Of(Player))!;
        void Do(string name, params object[] with) => typeof(Fight).GetMethod(name, any)!.Invoke(fight, with);
        await (Task)typeof(Fight).GetMethod("DoAsync", any)!.Invoke(fight, [() =>
        {
            foreach (Fighter monster in fight.Fighters.Where(each => each.Team == 1).ToList())
            {
                monster.Fall();
                Do("Dies", monster, monster, false);
            }

            Do("Finish", false);
        }])!;
    }

    [Fact]
    public async Task What_the_heroes_learn_is_told_when_the_fight_is_closed_and_they_keep_what_they_win()
    {
        if (MapTests.Client is null)
            return;
        using FakeClient client = await EnterWithHeroAsync();
        await FightAsync(client);
        client.Heard.Clear();
        await WinAsync();
        await client.WaitForAsync("FightReport");
        await SettleAsync(client);
        Assert.DoesNotContain(client.Heard, each => each.Name == "ExperienceGain");                  // its client is still taking the fight away
        Assert.True(Kept(_hero).Experience > 50_000);
        await client.SayAsync("FightLeft", WorldChannel, []);
        await SettleAsync(client);
        Assert.True(client.HasHeard("ExperienceGain", _first) && client.HasHeard("ExperienceGain", _hero));

        client.Heard.Clear();
        Assert.Equal(3, await Items.GiveToAsync(Of(Player), _hero, Balm, 3, announced: false));
        await SettleAsync(client);
        Assert.Equal((0, 3), (Has(_first).Count(Balm), Has(_hero).Count(Balm)));
        Assert.Contains(client.Heard, each => each.Name == "InventoryChanges");
        Assert.Equal(999 * 32, await Items.GiveToAsync(Of(Player), _hero, Balm, 999 * 32, announced: false));
        Assert.True(Has(_first).Count(Balm) > 999);                                                  // what has no room there
    }

    /// <summary>What was eaten for some fights has one less for each of them once one is won, and the client is told as it closes that fight; what was drunk goes on.</summary>
    [Fact]
    public async Task A_fight_that_is_won_is_one_less_for_the_dishes_of_the_leader_and_of_its_hero()
    {
        if (MapTests.Client is null)
            return;
        const int broth = 5010, flask = 18351, harvest = 27579, brothState = 4436, flaskState = 2752, harvestState = 6256;
        long[] all = [Give(_first, broth), Give(_first, harvest), Give(_first, flask), Give(_hero, broth), Give(_hero, harvest)];
        using FakeClient client = await EnterWithHeroAsync();
        foreach (long uid in all)
        {
            await client.SayAsync("ItemEffectsRequest", WorldChannel, new WireWriter().Long(uid).Byte(0).ToArray());
            await SettleAsync(client);
        }

        WakfuConnection me = Of(Player);
        Assert.Equal(new[] { (brothState, 5), (flaskState, 5), (harvestState, 1) }.Order(), _server.States.LastingOf(_first).Order());
        Assert.Equal(new[] { (brothState, 5), (harvestState, 1) }.Order(), _server.States.LastingOf(_hero).Order());
        await FightAsync(client);
        Fight fight = _server.Parts.Fights.Of(me)!;
        await client.SayAsync("FightReadyRequest", WorldChannel, new WireWriter().Bool(true).ToArray());
        for (int left = 200; left > 0 && fight.Round == 0; left--)
            await Task.Delay(25);
        Fighter leader = fight.Fighters.Single(each => each.Id == _first);
        int wisdom = leader.Stat(FighterStat.Wisdom);
        long inFight = leader.InState(brothState)!.Uid;
        client.Heard.Clear();
        await WinAsync();
        await client.WaitForAsync("FightReport");
        await SettleAsync(client);
        Assert.Equal(wisdom + 40, leader.Stat(FighterStat.Wisdom));                                  // the flask gives its own as the fight ends
        Assert.True(client.HasHeard("EffectRemoval", inFight));                                      // or the dish is twice in the bar, before and after
        Assert.Equal(new[] { (brothState, 4), (flaskState, 4), (harvestState, 1) }.Order(), _server.States.LastingOf(_first).Order());
        Assert.Equal(new[] { (brothState, 4), (harvestState, 1) }.Order(), _server.States.LastingOf(_hero).Order());
        client.Heard.Clear();
        await client.SayAsync("FightLeft", WorldChannel, []);
        await SettleAsync(client);
        Assert.Equal((4, 4), (me.States[brothState].Level, me.States[flaskState].Level));
        Assert.True(client.Heard.Count(each => each.Name == "WorldEffect") > 2 && me.States.ContainsKey(harvestState));
    }

    /// <summary>A hero is of a guild as whoever leads it is: it earns for the fights that are won, and does the quests of the day of its own.</summary>
    [Fact]
    public async Task A_hero_earns_for_its_guild_with_fights_and_with_the_quests_of_the_day()
    {
        if (MapTests.Client is null)
            return;
        const int tenMonsters = 1389, forTen = 15;
        int Points() => _store.Storage.Guilds.All().Single().Member(_hero)!.Points;
        using FakeClient client = await EnterWithHeroAsync();
        await FightAsync(client);
        await WinAsync();
        await client.WaitForAsync("FightReport");
        await SettleAsync(client);
        for (int left = 200; left > 0 && Points() == 0; left--)
            await Task.Delay(25);
        Assert.Equal(Guild.EachFight, Points());

        client.Heard.Clear();
        await client.SayAsync("FightLeft", WorldChannel, []);
        await client.SayAsync("QuestStartRequest", WorldChannel, new WireWriter().Int(tenMonsters).ToArray());
        await SettleAsync(client);
        Assert.True(client.HasHeard("QuestStarted", _hero));
        Assert.False(client.HasHeard("QuestStarted", _first));                                       // which is of no guild
        int own = Experience.LevelAt(Kept(_hero).Experience), leads = Experience.LevelAt(Kept(_first).Experience);
        FightFacts Beating(int level) => new() { Levels = new Dictionary<long, int> { [_first] = leads, [_hero] = own }, Beaten = [.. Enumerable.Repeat(level, 10)] };
        await _server.Parts.Quests.BeatenAsync(Of(Player), [.. Enumerable.Repeat(1, 10)], Beating(own + 36));
        Assert.Equal(Guild.EachFight, Points());
        await _server.Parts.Quests.BeatenAsync(Of(Player), [.. Enumerable.Repeat(1, 10)], Beating(own + 35));
        Assert.Equal(Guild.EachFight + forTen, Points());
    }

    /// <summary>What the client says when it is told so: "inside dungeons" no companion can be added, and nobody at all while one is dead.</summary>
    [Fact]
    public async Task Nobody_is_added_to_the_party_of_a_dead_one_nor_a_companion_inside_a_dungeon()
    {
        if (MapTests.Client is null)
            return;
        const int skale = 2829;
        long companion = _store.Storage.Companions.Add(Player, skale, 0, "").Uid;
        using FakeClient client = await EnterAsync("one", _first, "Belnador");
        async Task<int> AddAsync(string what, long id)
        {
            await client.SayAsync(what, WorldChannel, new WireWriter().Long(id).ToArray());
            return (await client.WaitForAsync("FollowerAnswer")).Byte();
        }

        var alive = _server.Parts.Fights.IsDead;
        _server.Parts.Fights.IsDead = _ => true;
        Assert.Equal((FollowerAnswer.Dead, FollowerAnswer.Dead), (await AddAsync("CompanionFollowRequest", companion), await AddAsync("HeroFollowRequest", _hero)));
        _server.Parts.Fights.IsDead = alive;
        Of(Player).Run = new DungeonRun(_server.Parts.Population.Monsters!.Dungeons!.All.First());
        Assert.Equal((FollowerAnswer.BadPlace, FollowerAnswer.Ok), (await AddAsync("CompanionFollowRequest", companion), await AddAsync("HeroFollowRequest", _hero)));
        Of(Player).Run = null;
        Assert.Equal(FollowerAnswer.Ok, await AddAsync("CompanionFollowRequest", companion));
    }

    /// <summary>The two things that the client's own window says of a companion: "150% as much experience as you do" and "an extra chance of obtaining items".</summary>
    [Fact]
    public async Task A_companion_learns_half_as_much_again_and_finds_things_for_its_player()
    {
        if (MapTests.Client is not { } folder)
            return;
        const int skale = 2829;
        long companion = _store.Storage.Companions.Add(Player, skale, 0, "").Uid;
        Monster prey = Monster.All(folder).Values.Where(kind => kind.MinLevel is > 0 and <= 10 && kind.ExperienceAt(kind.MinLevel) > 0
            && kind.Drops.Any(drop => drop is { Conditional: false, Stele: false, Only: DropPlace.Anywhere, Limit: <= 0, Tries: <= 0, Score: <= 0, Stasis: <= Stasis.Normal, Rate: >= .02 })).MinBy(kind => kind.Id)!;
        int sure = prey.Drops.First(drop => drop is { Conditional: false, Stele: false, Only: DropPlace.Anywhere, Limit: <= 0, Tries: <= 0, Score: <= 0, Stasis: <= Stasis.Normal, Rate: >= .02 }).Item;
        using FakeClient client = await EnterAsync("one", _first, "Belnador");
        await client.SayAsync("CompanionFollowRequest", WorldChannel, new WireWriter().Long(companion).ToArray());
        Assert.Equal(FollowerAnswer.Ok, (await client.WaitForAsync("FollowerAnswer")).Byte());
        _server.Parts.Fights.Rules = () => new WakfuRules { DropBonusPercent = 10_000 };
        await _server.Parts.Fights.MeetAsync(Of(Player), [prey.Id], new Ordeal(), (_, _) => Task.CompletedTask);
        await client.WaitForAsync("FightCreationEnd");
        long before = Kept(_first).Experience;
        await WinAsync();
        WireReader report = await client.WaitForAsync("FightReport");
        report.Raw(sizeof(int) * 3);                     // the fight, its number and what set it off
        await SettleAsync(client);

        long mine = Kept(_first).Experience - before;
        Assert.True(mine > 0);
        Assert.Equal(mine * 150 / 100, _store.Storage.Companions.Of(Player).Single().Experience);
        const int team = 5, player = 2, other = 3, lootOfPlayer = 7, lootOfOther = 4, item = 1, quantity = 2;
        byte[] all = report.Rest();
        ProtoReader Share(int kind) => new ProtoReader(all).Messages(team).Concat(new ProtoReader(all).Messages(team + 1)).SelectMany(each => each.Messages(kind)).First(each => each.Messages(kind == player ? lootOfPlayer : lootOfOther).Any());
        long Of1(ProtoReader who, int field) => who.Messages(field).Where(each => each.Number(item) == sure).Sum(each => each.Number(quantity) ?? 0);
        long own = Of1(Share(player), lootOfPlayer), found = Of1(Share(other), lootOfOther);
        Assert.True(own > 0 && found > 0);
        Assert.Equal(own + found, Has(_first).Count(sure));

        // It never goes above the level of its player: there it learns no more, and what it knew from others it keeps.
        var companions = (Jondo.Wakfu.Server.Companions.CompanionHandler)typeof(WakfuServer).GetField("_companions", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(_server)!;
        long most = Experience.Of(Experience.LevelAt(Kept(_first).Experience) + 1) - 1;
        Assert.Equal((mine * 150 / 100, most - mine * 150 / 100), await companions.EarnAsync(Of(Player), companion, most * 2));
        Assert.Equal((most, 0L), await companions.EarnAsync(Of(Player), companion, 100));
        _store.Storage.Companions.Save(_store.Storage.Companions.Of(Player).Single() with { Experience = most * 3 });
        Assert.Equal((most * 3, 0L), await companions.EarnAsync(Of(Player), companion, 100));
        Assert.Equal(most * 3, _store.Storage.Companions.Of(Player).Single().Experience);
    }

    /// <summary>
    /// The gauge between wakfu and stasis: killing goes one way, by one for each, and creating the other. It is half full at 500, as the
    /// client counts it, and past there who turns back does it faster.
    /// </summary>
    [Fact]
    public async Task What_one_kills_moves_its_gauge_to_stasis_and_that_of_its_heroes()
    {
        Assert.Equal((0.5, -0.5, 0.75), (Math.Round(WakfuGauge.Of(500), 9), Math.Round(WakfuGauge.Of(-500), 9), Math.Round(WakfuGauge.Of(1000), 9)));
        Assert.Equal((-3, 998, 1001, -10_000), (WakfuGauge.After(-2, -1), WakfuGauge.After(1000, -1), WakfuGauge.After(1000, 1), WakfuGauge.After(-10_000, -1)));
        if (MapTests.Client is null)
            return;
        using (FakeClient client = await EnterWithHeroAsync())
        {
            await FightAsync(client);
            int killed = _server.Parts.Fights.Of(Of(Player))!.Fighters.Count(each => each.Team == 1);
            client.Heard.Clear();
            await WinAsync();
            await client.WaitForAsync("FightReport");
            await SettleAsync(client);
            Assert.Equal([-killed, -killed], new[] { _first, _hero }.Select(id => (int)_store.Storage.Traits.Of(id, Trait.Gauge)!));
            var told = new WireReader(client.Heard.First(each => each.Name == "WakfuGaugeNow").Body);
            Assert.Equal((_first, -killed), (told.Long(), told.Int()));
            await _server.World.WeighAsync(Of(Player), killed - 400, []);
            var asks = _server.Parts.Quests.QuestionsOf(Of(Player))!;
            Assert.True(asks.Holds("GetStasisGauge() == 42") && asks.Holds("GetWakfuGauge() < 0"));
        }
    }

    private ItemHandler Items => (ItemHandler)typeof(WakfuServer).GetField("_items", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(_server)!;

    /// <summary>
    /// The three of the hideout are found out and taken to the court, where each one testifies when asked, with a hero along; and who
    /// had come out of an empty hideout goes on in the court.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task The_suspects_of_the_hideout_testify_in_the_court(bool alreadyOut)
    {
        if (MapTests.Client is null)
            return;
        const int hunt = 3972, truth = 3973, judge = 4573;
        (int Kind, long Action, int Moment)[] suspects = [(4693, 979, 19559), (4695, 977, 19564), (4694, 978, 19568)];
        foreach (long id in new[] { _first, _hero })
        {
            _store.Save(_store.Of(Player).Single(each => each.Id == id) with { Place = alreadyOut ? new Place(527, -23, 2, 0) : new Place(1094, -18, -91, 30), Experience = Experience.Of(42) });
            _store.Storage.Quests.Save(id, alreadyOut
                ? new QuestLog { Started = { [truth] = 1 }, Finished = { [hunt] = 1 } }
                : new QuestLog { Started = { [hunt] = 1 }, Goals = { 8452, 8453, 8454, 8455 } });
        }

        using FakeClient client = await EnterWithHeroAsync();
        async Task PlayedAsync(int scene, int moment, int actors, int ends)
        {
            await SettleAsync(client);
            var told = new WireReader(client.Heard.Last(each => each.Name == "SceneMoment").Body);
            Assert.False(told.Bool());
            Assert.Equal((moment, scene, actors), (told.Int(), told.Int(), told.Byte()));
            Assert.All(Enumerable.Range(0, actors), _ => Assert.NotEqual(0, told.Long()));
            await client.SayAsync("SceneMomentRequest", WorldChannel, new WireWriter().Int(ends).ToArray());
            await SettleAsync(client);
        }

        async Task ThroughAsync(long door, int exit)
        {
            await client.SayAsync("TeleporterUseRequest", WorldChannel, new WireWriter().Long(door).Int(exit).Bool(false).Int(0).ToArray());
            await client.WaitForAsync("EnterWorld");
            await client.SayAsync("PlayerLanguage", WorldChannel, "en"u8.ToArray());
        }

        if (alreadyOut)
            await ThroughAsync(29381, 3152);
        else
        {
            await ThroughAsync(29378, 3149);
            await PlayedAsync(2327, 19571, 3, 2);
            await client.SayAsync("PlayerLanguage", WorldChannel, "en"u8.ToArray());
        }

        Assert.All(new[] { _first, _hero }, id => Assert.Contains(truth, _store.Storage.Quests.Of(id).Started.Keys));
        await PlayedAsync(2321, 19518, 3, 2);
        Npc[] people = [.. NpcContent.Load(new WakfuSettings().ContentFolder).Npcs];
        Assert.Contains(people, each => each.World == 1214 && each.Kind == judge);
        var near = new Place(1214, 5, -9, 6);
        foreach (var (kind, action, moment) in suspects)
        {
            int index = Array.FindIndex(people, each => each.World == 1214 && each.Kind == kind);
            WakfuConnection side = _server.Parts.Population.Everybody().Single();
            side.Character = side.Character! with { Place = new Place(1214, 0, 0, 0) };         // the client asks from the entrance, without walking up
            await client.SayAsync("NpcActionRequest", WorldChannel, new WireWriter().Long(-1_000_001 - index).Long(action).ToArray());
            await PlayedAsync(2321, moment, 3, 42);
            Assert.Equal(near, side.Character.Place);
        }
    }

    /// <summary>
    /// Equipment with elements to choose is identified by choosing them: its client asks nothing else, and until it sees the sockets as
    /// well the piece is still one to identify. One of a pile goes apart, whoever of them has it.
    /// </summary>
    [Fact]
    public async Task What_has_elements_to_choose_is_identified_whole_also_out_of_a_pile()
    {
        if (MapTests.Client is null)
            return;
        var book = new ItemBook(MapTests.Client);
        var effects = Items.Effects!;
        Item kind = book.Items.Values.Where(item => item.Level == 50 && item.MostSockets > 0 && item.Id != Hat && effects.ElementsOf(item, Bonuses.SomeMastery) == 2 && effects.ElementsOf(item, Bonuses.SomeResistance) == 0
            && book.Types.GetValueOrDefault(item.Type)?.Positions.Count > 0).MinBy(item => item.Id)!;
        long pile = Give(_hero, kind.Id, 3);
        long bag = Has(_hero).Find(pile)!.Bag;
        Assert.Equal(3, Has(_hero).Find(pile)!.Quantity);
        Assert.True(Has(_hero).Move(pile, bag, 5));
        using FakeClient client = await EnterWithHeroAsync();
        client.Heard.Clear();
        const int two = 0b110;
        await client.SayAsync("ChooseElementsRequest", WorldChannel, new WireWriter().Long(pile).Byte(two).Byte(0).ToArray());
        await SettleAsync(client);
        Assert.Contains(client.Heard, each => each.Name == "ItemRevealed");
        OwnedItem[] all = [.. Carried(Has(_hero)).Where(item => item.Kind == kind.Id)];
        Assert.Equal(2, all.Length);
        OwnedItem others = all.Single(item => item.Uid == pile), one = all.Single(item => item.Uid != pile);
        Assert.Equal((2, 5, 0, 0), (others.Quantity, others.Place, others.Damage, others.Sockets.Count));
        Assert.Equal((1, two), (one.Quantity, one.Damage));
        Assert.True(one.Place < 5 && one.Sockets.Count > 0);
    }

    /// <summary>
    /// The seven clues of the three testimonies, read page by page as a player does, with each question and each arrow of the client; then
    /// the Sadida can be accused, by the one that leads and by any of its heroes. So too for who had only the first clues.
    /// </summary>
    [Theory]
    [InlineData(new int[0], new int[0])]
    [InlineData(new[] { 25013 }, new int[0])]
    [InlineData(new[] { 25013, 25014, 25015, 25016 }, new[] { 25015 })]
    public async Task The_clues_of_the_court_come_one_after_another_to_all_and_the_guilty_one_can_be_accused(int[] had, int[] heroHad)
    {
        if (MapTests.Client is null)
            return;
        const int truth = 3973, judged = 8458, sadida = 4694;
        const long accuse = 974;
        int[] clues = [.. Enumerable.Range(25013, 7)];
        foreach (var (id, some) in new[] { (_first, had), (_hero, heroHad) })
        {
            _store.Save(_store.Of(Player).Single(each => each.Id == id) with { Place = new Place(1214, 5, -9, 6), Experience = Experience.Of(42) });
            _store.Storage.Quests.Save(id, new QuestLog { Started = { [truth] = 1 }, Finished = { [3972] = 1 }, Goals = { 8535 } });
            foreach (int clue in some)
                Has(id).Add(clue, 1, out _);
        }

        using FakeClient client = await EnterWithHeroAsync();
        Npc[] people = [.. NpcContent.Load(new WakfuSettings().ContentFolder).Npcs];
        IReadOnlyDictionary<int, Dialog> pages = Dialog.All(MapTests.Client);
        PlayerQuestions Asked() => _server.Parts.Quests.QuestionsOf(Of(Player))!;
        long Suspect(int kind) => -1_000_001 - Array.FindIndex(people, each => each.World == 1214 && each.Kind == kind);
        async Task<int> SayAsync(int page, int reply)
        {
            client.Heard.Clear();
            await client.SayAsync("DialogReplyRequest", WorldChannel, new WireWriter().Int(page).Int(reply).ToArray());
            await SettleAsync(client);
            return new WireReader(client.Heard.Last(each => each.Name == "DialogStep").Body).Int();
        }

        foreach (var (kind, talk) in new[] { (4693, 971L), (4695, 972L), (sadida, 973L) })
        {
            client.Heard.Clear();
            await client.SayAsync("NpcActionRequest", WorldChannel, new WireWriter().Long(Suspect(kind)).Long(talk).ToArray());
            await SettleAsync(client);
            int page = new WireReader(client.Heard.Last(each => each.Name == "DialogOpen").Body).Int();
            HashSet<int> asked = [];
            for (int step = 0; step < 40 && page > 0; step++)
            {
                DialogReply[] shown = [.. pages[page].Replies.Where(reply => Asked().Holds(reply.Criterion))];
                Assert.NotEmpty(shown);
                // Questions first, then on, and the end only when there is nothing else.
                DialogReply said = shown.OrderBy(reply => asked.Contains(reply.Id)).ThenBy(reply => reply.Kind switch { 1 => 0, 10 => 2, _ => 1 }).First();
                asked.Add(said.Id);
                int next = await SayAsync(page, said.Id);
                Assert.True(next > 0 == (said.Kind != 10), $"page {page}, reply {said.Id} goes to {next}");
                page = next;
            }
        }

        Assert.All(clues, clue => Assert.Equal(1, Has(_first).Count(clue)));
        Assert.All(clues.Except(had).Union(heroHad), clue => Assert.Equal(1, Has(_hero).Count(clue)));  // what is said from now on

        client.Heard.Clear();
        await client.SayAsync("NpcActionRequest", WorldChannel, new WireWriter().Long(Suspect(sadida)).Long(accuse).ToArray());
        await SettleAsync(client);
        Assert.Contains(client.Heard, each => each.Name == "SceneMoment");
        await client.SayAsync("SceneMomentRequest", WorldChannel, new WireWriter().Int(42).ToArray());
        await SettleAsync(client);
        foreach (long id in new[] { _first, _hero })
            Assert.True(_store.Storage.Quests.Of(id).Goals.Contains(judged) && _store.Storage.Quests.Of(id).Finished.ContainsKey(truth));
    }

    [Fact]
    public async Task What_a_player_does_counts_for_the_quests_of_its_heroes_too()
    {
        if (MapTests.Client is null)
            return;
        const int tofus = 243, baby = 640, tofu = 641, babyTofu = 6, grownTofu = 4;
        using FakeClient client = await EnterWithHeroAsync();
        WakfuConnection me = Of(Player);
        var book = _server.Parts.Quests.Book!;
        Quest quest = book.Quests.Values.First(each => each is { Kind: Quest.Main or Quest.Secondary, When.Length: 0, StartsActive: false } && each.Goals.Count > 1);
        Assert.True(await _server.Parts.Quests.StartAsync(me, quest.Id));
        Assert.True(client.HasHeard("QuestStarted", _hero) || await HearsAsync(client, "QuestStarted", _hero));
        Assert.Contains(quest.Id, _store.Storage.Quests.Of(_hero).Started.Keys);
        Assert.Contains(Errand, _store.Storage.Quests.Of(_hero).Started.Keys);                      // and what it had stays

        client.Heard.Clear();
        await _server.Parts.Quests.BeatenAsync(me, [babyTofu, grownTofu], default);
        await SettleAsync(client);
        foreach (long id in new[] { _first, _hero })
        {
            Assert.True(client.HasHeard("QuestGoalDone", id) && client.HasHeard("QuestDone", id));
            Server.Quests.QuestLog log = _store.Storage.Quests.Of(id);
            Assert.True(log.Goals.IsSupersetOf([baby, tofu]) && log.Finished.ContainsKey(tofus));
            IReadOnlyList<int> reward = Assert.Single(book.Quests[tofus].Rewards).Values;
            Assert.Equal(reward[1], Has(id).Count(reward[0]));                                      // to each its own
        }

        await ChangeAsync(client, _hero);
        Assert.Contains(tofus, me.Quests!.Finished.Keys);
    }

    [Fact]
    public async Task A_challenge_of_a_territory_is_won_by_each_that_is_there_and_counts_once()
    {
        if (MapTests.Client is null)
            return;
        const string counter = "nbEnvironmentalChallengeDone";
        const BindingFlags any = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
        QuestBook book = _server.Parts.Quests.Book!;
        Quest quest = book.ByCount[counter].Select(goal => book.OfGoal[goal]).First(each => each.Rewards.All(reward => reward.Kind != QuestReward.Experience));
        Challenge challenge = Challenge.All(MapTests.Client).Values.First(each => each is { Kind: ChallengeKind.Beat, Rivalry: Rivalry.Solo, Breeds.Count: > 0, MinLevel: <= 50, MaxLevel: > 51 }
            && each.Of("nbMobForReward") > 0 && each.Of("nbGroupForReward") == 0 && each.Rewards is [{ Experience: > 0 }, ..]);
        long knew = Experience.Of(51) - 1, now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        foreach (long id in new[] { _first, _hero })
        {
            _store.Save(Kept(id) with { Experience = knew });
            _store.Storage.Quests.Save(id, new QuestLog { Started = { [quest.Id] = now } });
        }

        const int skale = 2829;
        long with = _store.Storage.Companions.Add(Player, skale, 0, "").Uid, left = _store.Storage.Companions.Add(Player, skale, 0, "").Uid;
        using FakeClient client = await EnterWithHeroAsync();
        await client.SayAsync("CompanionFollowRequest", WorldChannel, new WireWriter().Long(with).ToArray());
        Assert.Equal(FollowerAnswer.Ok, (await client.WaitForAsync("FollowerAnswer")).Byte());
        WakfuConnection me = Of(Player);
        ChallengeHandler challenges = _server.Challenges;
        object Field(string name) => typeof(ChallengeHandler).GetField(name, any)!.GetValue(challenges)!;
        object? zone = null;
        for (int wait = 0; wait < 250 && zone is null; wait++, await Task.Delay(20))
            zone = ((System.Collections.IDictionary)Field("_where"))[me];
        Assert.NotNull(zone);
        var gate = (SemaphoreSlim)Field("_gate");
        await gate.WaitAsync();
        foreach (var (name, value) in new (string, object)[] { ("Now", challenge), ("Until", WakfuServer.DefaultClock.GetUtcNow().AddMinutes(5)), ("Spawned", true) })
            zone.GetType().GetProperty(name)!.SetValue(zone, value);
        zone.GetType().GetProperty("Scores")!.GetValue(zone)!.GetType().GetMethod("Clear")!.Invoke(zone.GetType().GetProperty("Scores")!.GetValue(zone), []);
        gate.Release();

        await challenges.BeatenAsync([me], [.. Enumerable.Repeat(challenge.Breeds[0], challenge.Of("nbMobForReward"))], null!);
        await SettleAsync(client);
        foreach (long id in new[] { _first, _hero })
        {
            // The leader is of a higher level by then, and the hero learns no faster for it.
            Assert.Equal(knew + Experience.FixedQuest(challenge.Rewards[0].Experience), Kept(id).Experience);
            Assert.Equal(1, _store.Storage.Quests.Of(id).Variables[counter]);
        }

        Assert.Single(client.Heard, each => each.Name == "ChallengeWon");
        // Those that go along learn from these quests as from the fights, once whoever wins them, and those left behind do not.
        long Knows(long uid) => _store.Storage.Companions.Of(Player).Single(each => each.Uid == uid).Experience;
        Assert.Equal((Experience.FixedQuest(challenge.Rewards[0].Experience) * 150 / 100, 0L), (Knows(with), Knows(left)));
    }

    private static async Task<bool> HearsAsync(FakeClient client, string name, long who)
    {
        await SettleAsync(client);
        return client.HasHeard(name, who);
    }

    [Fact]
    public async Task Whoever_rode_rides_again_after_a_fight_and_after_changing()
    {
        if (MapTests.Client is not { } folder)
            return;
        int kind = new ItemBook(folder).Pets.First(pet => pet.Value.IsMount).Key;
        using FakeClient client = await EnterWithHeroAsync();
        WakfuConnection me = Of(Player);
        me.Belongings!.Add(kind, 1, out _);
        me.Builds!.Save(me.Builds.Current with { Worn = new Dictionary<int, long> { [(int)WornAt.Mount] = Carried(me.Belongings).Single().Uid } });
        await client.SayAsync("RideRequest", WorldChannel, []);
        await client.WaitForAsync("RideBegins");
        Assert.True(me.Rides);

        await FightAsync(client);
        Assert.False(me.Rides);
        await WinAsync();
        await client.WaitForAsync("FightReport");
        await client.SayAsync("FightLeft", WorldChannel, []);
        await client.WaitForAsync("RideBegins");
        Assert.True(me.Rides);

        await ChangeAsync(client, _hero);
        Assert.False(me.Rides);                                                                      // this one has no mount
        await ChangeAsync(client, _first);
        Assert.True(me.Rides);
        await client.SayAsync("RideEndRequest", WorldChannel, []);
        await client.WaitForAsync("RideEnds");
        await ChangeAsync(client, _hero);
        await ChangeAsync(client, _first);
        Assert.False(me.Rides);                                                                      // it has got off by itself
    }
}
