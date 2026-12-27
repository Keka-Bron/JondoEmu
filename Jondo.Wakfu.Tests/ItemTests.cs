using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Protocol.Wire;
using Jondo.Wakfu.Server.Builds;
using Jondo.Wakfu.Server.Characters;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.Fights;
using Jondo.Wakfu.Server.Items;
using Xunit;

namespace Jondo.Wakfu.Tests;

/// <summary>Bags, builds and what they add, with the items of the client.</summary>
public sealed class ItemTests : IDisposable
{
    private const int Hat = 2026, Sword = 2037, Balm = 9748, Me = 7;

    private readonly CharacterStore _store = new();
    private readonly string? _client = MapTests.Client;

    public void Dispose() => _store.Dispose();

    private Belongings Mine(out ItemBook book)
    {
        book = new ItemBook(_client!);
        return new Belongings(Me, _store.Storage.Items, book);
    }

    [Fact]
    public void Every_item_of_the_client_can_be_read()
    {
        if (_client is null)
            return;
        var book = new ItemBook(_client);
        Assert.True(book.Items.Count > 20_000 && book.Sets.Count > 300);
        Assert.All(book.Items.Values.Take(5000), item => Assert.True(item.Type == 0 || book.Types.ContainsKey(item.Type), $"{item.Id} is of type {item.Type}"));
        Assert.Equal(30, book.Bags[Belongings.Pockets].Size);
    }

    [Fact]
    public void Things_alike_go_together_and_the_rest_wherever_there_is_room()
    {
        if (_client is null)
            return;
        Belongings mine = Mine(out _);
        Assert.IsType<ItemPut>(Assert.Single(mine.Add(Balm, 600, out int left)));
        Assert.Equal(0, left);
        IReadOnlyList<ItemChange> news = mine.Add(Balm, 600, out left);
        Assert.Equal((999, 2, 1200), (((ItemCount)news[0]).Quantity, news.Count, mine.Count(Balm)));
        mine.Add(Balm, 999 * 40, out left);
        Assert.Equal(1200 + 999 * 40 - 999 * 30, left);
        Assert.Null(mine.Take(Balm, 999 * 31));
        Assert.Equal(30, mine.Take(Balm, 999 * 30)!.Count);
        Assert.Empty(new Belongings(Me, _store.Storage.Items, new ItemBook(_client)).In(mine.Bags.Single().Uid));
    }

    [Fact]
    public void Another_bag_is_carried_and_put_away_when_it_is_empty()
    {
        if (_client is null)
            return;
        const int bigBag = 4838, farmerBox = 15891, barley = 309;
        Belongings mine = Mine(out ItemBook book);
        long pockets = mine.Bags.Single().Uid, bag = Get(mine, bigBag), box = Get(mine, farmerBox);
        Assert.Equal((2, 4), (mine.Carry(bag, 2)!.Place, mine.Carry(box, 1)!.Place)); // that one has a place of its own
        mine.Add(book.Items.Values.First(item => item.Type == barley).Id, 1, out _);
        Assert.Single(mine.In(box));
        Assert.Null(mine.PutAway(box, pockets, 0));
        Assert.Null(mine.PutAway(pockets, bag, 0));
        Assert.Equal(3, mine.PutAway(bag, pockets, 3)!.Place);
        Assert.Equal([pockets, box], mine.Bags.Select(each => each.Uid));
    }

    [Fact]
    public void Moving_joins_splits_or_changes_places_as_the_client_does()
    {
        if (_client is null)
            return;
        Belongings mine = Mine(out _);
        long bag = mine.Bags.Single().Uid;
        mine.Add(Balm, 10, out _);
        mine.Add(Hat, 1, out _);
        (long balm, long hat) = (mine.In(bag).First().Uid, mine.In(bag).Last().Uid);
        Assert.True(mine.Move(balm, bag, 5, apart: 1L << 50, quantity: 4));
        Assert.Equal([(0, 6), (1, 1), (5, 4)], mine.In(bag).Select(item => (item.Place, item.Quantity)));
        Assert.True(mine.Move(balm, bag, 1));            // the hat was there
        Assert.Equal((1, 0), (mine.Find(balm)!.Place, mine.Find(hat)!.Place));
        Assert.True(mine.Move(balm, bag, 5));
        Assert.Null(mine.Find(balm));
        Assert.Equal(10, mine.Find(1L << 50)!.Quantity);
        Assert.False(mine.Move(hat, bag, 30));           // there are thirty places, from 0 on
        Assert.False(mine.Move(hat, 12345, 0));
    }

    [Fact]
    public void One_is_left_by_itself_and_the_others_of_its_pile_find_another_place()
    {
        if (_client is null)
            return;
        Belongings mine = Mine(out _);
        long bag = mine.Bags.Single().Uid;
        mine.Add(Balm, 10, out _);
        long balm = mine.In(bag).Single().Uid;
        Assert.Equal(2, mine.LeaveOne(balm)!.Count);
        Assert.Equal((1, 9), (mine.Find(balm)!.Quantity, mine.In(bag).Last().Quantity));
        Assert.Empty(mine.LeaveOne(balm)!);
        mine.Add(Balm, 999 * 40, out _);
        Assert.Null(mine.LeaveOne(balm));
    }

    [Fact]
    public void The_territories_of_a_nation_give_to_its_people()
    {
        if (_client is null)
            return;
        Belongings mine = Mine(out ItemBook book);
        int level = 0;
        var builds = new CharacterBuilds(new WakfuCharacter(Me, 1, "Somebody", 1, [], default), _store.Storage.Builds, mine) { FromLands = () => level };
        Assert.Equal(0, Adds(builds, book)[FighterStat.Health]);
        level = 43;
        Bonuses all = Adds(builds, book);
        Assert.Equal((43, 30, 30), (all[FighterStat.Health], all[FighterStat.Wisdom], all[FighterStat.Prospecting]));
    }

    private CharacterBuilds Builds(Belongings mine) => new(new WakfuCharacter(Me, 1, "Somebody", 1, [], default), _store.Storage.Builds, mine);

    private long Get(Belongings mine, int kind)
    {
        mine.Add(kind, 1, out _);
        return mine.In(mine.Bags.Single().Uid).Last(item => item.Kind == kind).Uid;
    }

    [Fact]
    public void A_bag_is_put_in_order_and_things_are_handed_over()
    {
        if (_client is null)
            return;
        Belongings mine = Mine(out ItemBook book);
        OwnedItem pockets = mine.Bags.Single();
        int[] kinds = [.. book.Items.Values.Where(item => item.Level > 0 && item.Stack == 1 && item.Binding == 0).Take(6).Select(item => item.Id)];
        foreach (int kind in kinds)
            mine.Add(kind, 1, out _);
        mine.Move(mine.In(pockets.Uid).Last().Uid, pockets.Uid, 20);
        IReadOnlyList<ItemChange> news = mine.Sort(pockets, item => item.Kind, fromTheMost: true);
        Assert.NotEmpty(news);
        Assert.Collection(ItemHandler.InTurns(news),
            going => Assert.All(going, change => Assert.IsType<ItemGone>(change)),
            coming => Assert.All(coming, change => Assert.IsType<ItemPut>(change)));
        Assert.Equal(kinds.OrderDescending().Select((kind, place) => (kind, place)), mine.In(pockets.Uid).Select(item => (item.Kind, item.Place)));
        Assert.Empty(mine.Sort(pockets, item => item.Kind, fromTheMost: true));

        var other = new Belongings(Me + 1, _store.Storage.Items, book);
        OwnedItem gift = mine.In(pockets.Uid).First();
        mine.Remove(gift.Uid);
        Assert.Equal(gift.Uid, Assert.Single(other.Receive(gift, -1)).Uid);
        Assert.Equal((Me + 1, gift.Kind), (new Belongings(Me + 1, _store.Storage.Items, book).Find(gift.Uid) is { } kept ? (kept.Owner, kept.Kind) : default));
        Assert.Null(Mine(out _).Find(gift.Uid));
    }

    [Fact]
    public void What_a_build_wears_leaves_the_bags_and_counts()
    {
        if (_client is null)
            return;
        Belongings mine = Mine(out ItemBook book);
        CharacterBuilds builds = Builds(mine);
        long hat = Get(mine, Hat), sword = Get(mine, Sword);
        Assert.Equal(2, builds.Save(builds.Current with { Worn = new Dictionary<int, long> { [0] = hat, [15] = sword } }).Count);
        Assert.Empty(mine.In(mine.Bags.Single().Uid));
        Bonuses all = Adds(builds, book);
        Assert.Equal((20, 5, 26, 12, 2), (all[FighterStat.Health], all[FighterStat.Dodge], all[FighterStat.ElementalMastery], all[FighterStat.ElementalResistance], all[FighterStat.Block]));

        builds = Builds(mine = new Belongings(Me, _store.Storage.Items, book));
        Assert.Equal([(0, Hat), (15, Sword)], builds.Seen.Select(piece => (piece.Position, piece.Kind)));
        Assert.IsType<ItemPut>(Assert.Single(builds.Save(builds.Current with { Worn = new Dictionary<int, long> { [0] = hat } })));
        Assert.Equal(sword, mine.In(mine.Bags.Single().Uid).Single().Uid);
    }

    [Fact]
    public void Builds_share_their_items()
    {
        if (_client is null)
            return;
        Belongings mine = Mine(out _);
        CharacterBuilds builds = Builds(mine);
        long hat = Get(mine, Hat);
        var worn = new Dictionary<int, long> { [0] = hat };
        builds.Save(new Build(0, "One") { Worn = worn });
        Assert.Empty(builds.Save(new Build(1, "Two") { Worn = worn }));
        Assert.Empty(builds.Save(new Build(0, "One")));  // the other one still wears it
        Assert.Null(builds.Delete(0));
        Assert.True(builds.Use(1));
        Assert.Null(builds.Delete(1));
        Assert.Equal(1, Builds(mine).InUse);
        Assert.True(builds.Use(0));
        Assert.IsType<ItemPut>(Assert.Single(builds.Delete(1)!));
    }

    private Bonuses Adds(CharacterBuilds builds, ItemBook book)
    {
        var effects = new SpellBook(_client!);
        return builds.Bonuses(new ItemEffects(book, effects), new AbilityBook(_client!), effects);
    }

    [Fact]
    public void Points_go_where_there_are_and_count()
    {
        if (_client is null)
            return;
        var abilities = new AbilityBook(_client);
        const int health = 31, share = 1, dodgeAndLock = 21, actionPoint = 2, barrier = 17;
        Assert.True(abilities.Allows(new Dictionary<int, int> { [health] = 8, [actionPoint] = 1 }, 33));
        Assert.False(abilities.Allows(new Dictionary<int, int> { [health] = 9 }, 33));
        Assert.False(abilities.Allows(new Dictionary<int, int> { [actionPoint] = 1 }, 24));
        Assert.False(abilities.Allows(new Dictionary<int, int> { [9999] = 1 }, 200));

        CharacterBuilds builds = Builds(Mine(out ItemBook book));
        builds.Save(new Build(0, "One") { Points = new Dictionary<int, int> { [health] = 3, [share] = 2, [dodgeAndLock] = 5, [actionPoint] = 1, [barrier] = 4 } });
        Bonuses all = Adds(builds, book);
        Assert.Equal((60, 8, 20, 20, 1), (all[FighterStat.Health], all.MoreHealth, all[FighterStat.Dodge], all[FighterStat.Lock], all[FighterStat.ActionPoints]));
        Assert.Equal((barrier, 4), (Assert.Single(all.Passives).Id, all.Passives[0].Level));
    }

    [Fact]
    public void An_item_gives_mastery_in_its_own_elements()
    {
        if (_client is null)
            return;
        var book = new ItemBook(_client);
        var effects = new ItemEffects(book, new SpellBook(_client));
        Item ring = book.Items.Values.First(item => item.Level < 60 && effects.ElementsOf(item, Bonuses.SomeMastery) == 2);
        var all = new Bonuses();
        effects.AddTo(all, [new OwnedItem(1, Me, ring.Id) { Damage = 1 << (int)Element.Water | 1 << (int)Element.Air }]);
        Assert.Equal([false, true, false, true], Enumerable.Range(0, 4).Select(element => all[FighterStat.FireMastery + element] > 0));
    }

    [Fact]
    public void A_deck_only_takes_spells_of_its_breed_in_open_places()
    {
        if (_client is null)
            return;
        var spells = new SpellBook(_client);
        int[] active = [.. spells.Of(1, 33).Where(spell => !spell.IsPassive).Select(spell => spell.Id)], passive = [.. spells.Of(1, 33).Where(spell => spell.IsPassive).Select(spell => spell.Id)];
        bool Allows(int[] first, int[] second) => SpellDeck.Allows(spells, 1, 33, new DeckSheet(0, 33, first, second));
        Assert.True(Allows([.. active.Take(9)], [passive[1], passive[0]]));
        Assert.True(Allows([0, active[0], 0], []));
        Assert.False(Allows([.. active.Take(10)], []));  // the tenth place opens at level 40
        Assert.False(Allows([active[0], active[0]], []));
        Assert.False(Allows([passive[0]], []));
        Assert.False(Allows([spells.Of(2, 33).First().Id], []));
    }

    [Fact]
    public void A_build_is_read_as_the_client_writes_it()
    {
        var worn = new WireWriter();
        worn.Long(Me).Block(Convert.FromHexString("0801120354776F18FFFFFFFFFFFFFFFFFF013805"));
        worn.Block([]).Block(new WireWriter().Int(2).Int(5).Int(6).Int(0).Int(33).Byte(1).ToArray()).Block(Convert.FromHexString("18FFFFFFFFFFFFFFFFFF0122040817100A"));
        BuildSaveRequest asked = BuildSaveRequest.Read(new WireReader(worn.ToArray()));
        Assert.Equal((Me, new BuildSheet(1, "Two", -1, 5)), (asked.CharacterId, asked.Sheet));
        Assert.Null(asked.Worn);
        Assert.Equal([5, 6], asked.Deck!.Active);
        Assert.Equal((1, 10), (asked.Deck.Mechanic, asked.Points![23]));
    }

    [Fact]
    public void Monsters_leave_things_as_often_as_their_table_says()
    {
        if (_client is null)
            return;
        const int gobball = 1, skin = 11528;
        Monster kind = Monster.All(_client)[gobball];
        double rate = kind.Drops.First(drop => drop.Item == skin).Rate;
        int Skins(int prospecting) => Loot.Of(Enumerable.Repeat(kind, 4000), prospecting, new Random(3)).First(each => each.Item == skin).Quantity;
        Assert.InRange(Skins(0), 4000 * rate * 0.9, 4000 * rate * 1.1);
        Assert.InRange(Skins(100), 8000 * rate * 0.9, 8000 * rate * 1.1);
    }

    [Fact]
    public void The_purse_is_of_the_account_and_does_not_go_under_nothing()
    {
        IWakfuItems items = _store.Storage.Items;
        Assert.Equal(500, items.Pay(3, 500));
        Assert.Null(items.Pay(3, -501));
        Assert.Equal((100, 0), (items.Pay(3, -400)!.Value, items.Kamas(4)));
    }
}
