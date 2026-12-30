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
        Assert.Equal((2, 4), (mine.Carry(bag, 2)?.Bag.Place, mine.Carry(box, 1)?.Bag.Place)); // that one has a place of its own
        mine.Add(book.Items.Values.First(item => item.Type == barley).Id, 1, out _);
        Assert.Single(mine.In(box));
        Assert.Null(mine.PutAway(box, pockets, 0));
        Assert.Null(mine.PutAway(pockets, bag, 0));
        Assert.Equal(3, mine.PutAway(bag, pockets, 3)!.Place);
        Assert.Equal([pockets, box], mine.Bags.Select(each => each.Uid));
    }

    [Fact]
    public void Sorting_all_the_bags_puts_first_in_each_what_it_is_made_for()
    {
        if (_client is null)
            return;
        const int adventurerBox = 23135;
        Belongings mine = Mine(out ItemBook book);
        BagKind made = book.Bags[adventurerBox];
        int[] resources = [.. book.Items.Values.Where(item => item is { IsForQuests: false, IsForAccountQuests: false, Stack: > 1 } && book.FamiliesOf(item.Type).Any(made.Types.Contains)).Select(item => item.Id).Order().Take(4)];
        long pockets = mine.Bags.Single().Uid;
        foreach (int kind in new[] { Sword, resources[0], Hat, resources[1], resources[2], resources[3] })
            mine.Add(kind, 1, out _);
        long locked = mine.In(pockets).Single(item => item.Kind == resources[3]).Uid, box = Get(mine, adventurerBox);
        mine.Lock([locked], locked: true);
        Assert.NotNull(mine.Carry(box, 4));

        IReadOnlyList<ItemChange> news = mine.Sort([.. mine.Bags], item => item.Kind, fromTheMost: true);
        Assert.Equal([(resources[2], 0), (resources[1], 1), (resources[0], 2)], mine.In(box).Select(item => (item.Kind, item.Place)));
        Assert.Equal([(Sword, 0), (Hat, 1), (resources[3], 5)], mine.In(pockets).Select(item => (item.Kind, item.Place)));     // what is locked stays
        Assert.Equal((box, 4), (news.OfType<ItemPut>().First(put => put.Item.Kind == resources[0]).Bag, news.OfType<ItemGone>().Count()));
        Assert.Empty(mine.Sort([.. mine.Bags], item => item.Kind, fromTheMost: true));
        Assert.Equal(3, new Belongings(Me, _store.Storage.Items, book).In(box).Count());

        // The one bag that is asked for keeps to its own things.
        mine.Sort([mine.Bags.First()], item => item.Kind, fromTheMost: false);
        Assert.Equal([(Hat, 0), (Sword, 1), (resources[3], 5)], mine.In(pockets).Select(item => (item.Kind, item.Place)));

        // What comes goes with those that are in the bag made for it, before those that are anywhere else.
        mine.Lock([locked], locked: false);
        Assert.True(mine.Move(mine.In(box).First().Uid, pockets, 9));
        mine.Add(resources[2], 2, out _);
        Assert.True(mine.Move(mine.In(pockets).Single(item => item.Place == 9).Uid, box, 7));
        Assert.True(mine.Move(mine.In(box).Single(item => item.Place == 7).Uid, pockets, 9, apart: mine.NextUid(), quantity: 1));
        mine.Add(resources[2], 5, out _);
        Assert.Equal((7, 1), (mine.In(box).Single(item => item.Place == 7).Quantity, mine.In(pockets).Single(item => item.Place == 9).Quantity));
    }

    [Fact]
    public void One_bag_of_a_pile_of_them_can_be_carried_by_its_owner_or_by_another()
    {
        if (_client is null)
            return;
        Belongings mine = Mine(out ItemBook book), other = new(Me + 1, _store.Storage.Items, book);
        int kind = book.Bags.Values.First(bag => bag.Types.Count == 0 && bag.Id != Belongings.Pockets && book.Items.GetValueOrDefault(bag.Id) is { IsOfOneCharacter: false, Stack: >= 3 }).Id;
        mine.Add(kind, 3, out _);
        long pile = mine.In(mine.Bags.Single().Uid).Single().Uid;

        Assert.True(mine.Carry(pile, 1) is var (first, left) && first is { Place: 1, Quantity: 1 } && first.Uid != pile && left == new ItemCount(pile, 2));
        Assert.True(other.Carry(pile, 3, mine) is var (second, rest) && second is { Place: 3, Quantity: 1, Owner: Me + 1 } && second.Uid != pile && rest == new ItemCount(pile, 1));
        Assert.True(mine.Carry(pile, 2) is var (third, gone) && third.Uid == pile && gone == new ItemGone(pile));
        Belongings kept = new(Me, _store.Storage.Items, book);
        Assert.Equal((3, 0), (kept.Bags.Count(), kept.Count(kind)));
        Assert.Equal(2, new Belongings(Me + 1, _store.Storage.Items, book).Bags.Count());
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
    public void One_of_a_pile_goes_to_the_first_free_place_and_the_others_stay()
    {
        if (_client is null)
            return;
        Belongings mine = Mine(out _);
        long bag = mine.Bags.Single().Uid;
        mine.Add(Balm, 10, out _);
        long balm = mine.In(bag).Single().Uid;
        Assert.True(mine.Move(balm, bag, 7));
        var (news, one) = mine.TakeOneApart(balm)!.Value;
        Assert.Equal(2, news.Count);
        Assert.Equal((9, 7), (mine.Find(balm)!.Quantity, mine.Find(balm)!.Place));
        Assert.Equal((1, 0), (mine.Find(one)!.Quantity, mine.Find(one)!.Place));
        (news, long same) = mine.TakeOneApart(one)!.Value;
        Assert.True(news.Count == 0 && same == one);
        mine.Add(Balm, 999 * 40, out _);
        Assert.Null(mine.TakeOneApart(balm));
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
        IReadOnlyList<ItemChange> news = mine.Sort([pockets], item => item.Kind, fromTheMost: true);
        Assert.NotEmpty(news);
        Assert.Collection(ItemHandler.InTurns(news),
            going => Assert.All(going, change => Assert.IsType<ItemGone>(change)),
            coming => Assert.All(coming, change => Assert.IsType<ItemPut>(change)));
        Assert.Equal(kinds.OrderDescending().Select((kind, place) => (kind, place)), mine.In(pockets.Uid).Select(item => (item.Kind, item.Place)));
        Assert.Empty(mine.Sort([pockets], item => item.Kind, fromTheMost: true));

        var other = new Belongings(Me + 1, _store.Storage.Items, book);
        OwnedItem gift = mine.In(pockets.Uid).First();
        var (gone, come) = mine.Hand(other, [gift.Uid, gift.Uid, 12345], -1);
        Assert.Equal((gift.Uid, gift.Uid), (Assert.IsType<ItemGone>(Assert.Single(gone)).Uid, Assert.IsType<ItemPut>(Assert.Single(come)).Uid));
        Assert.Equal((Me + 1, gift.Kind), (new Belongings(Me + 1, _store.Storage.Items, book).Find(gift.Uid) is { } kept ? (kept.Owner, kept.Kind) : default));
        Assert.Null(Mine(out _).Find(gift.Uid));
    }

    [Fact]
    public void Things_go_between_two_characters_of_a_player_and_are_kept()
    {
        if (_client is null)
            return;
        Belongings mine = Mine(out ItemBook book), other = new(Me + 1, _store.Storage.Items, book);
        long pockets = mine.Bags.Single().Uid, its = other.Bags.Single().Uid;
        OwnedItem MineAt(int place) => new Belongings(Me, _store.Storage.Items, book).In(pockets).Single(item => item.Place == place);
        OwnedItem ItsAt(int place) => new Belongings(Me + 1, _store.Storage.Items, book).In(its).Single(item => item.Place == place);

        long hat = Get(mine, Hat), sword = Get(other, Sword);
        Assert.True(mine.Move(hat, its, 9, other: other));                                         // to a free place
        Assert.Equal((hat, Me + 1), (ItsAt(9).Uid, ItsAt(9).Owner));
        Assert.Null(mine.Find(hat));
        Assert.True(other.Move(hat, pockets, 4, other: mine));                                     // and back again
        Assert.True(mine.Move(hat, its, 0, other: other));                                         // the two change places
        Assert.Equal((sword, hat), (MineAt(4).Uid, ItsAt(0).Uid));

        mine.Add(Balm, 100, out _);
        long balm = mine.In(pockets).Single(item => item.Kind == Balm).Uid;
        Assert.True(mine.Move(balm, its, 5, apart: 555_555, quantity: 30, other: other));          // some of them
        Assert.Equal((70, 30), (MineAt(0).Quantity, ItsAt(5).Quantity));
        Assert.False(mine.Move(balm, its, 5, apart: 555_555, quantity: 30, other: other));         // that number is taken
        Assert.True(mine.Move(balm, its, 5, other: other));                                        // with those alike
        Assert.Equal((0, 100), (mine.Count(Balm), ItsAt(5).Quantity));

        Assert.False(other.Move(hat, pockets, 99, other: mine));
        int own = book.Items.Values.First(item => item is { IsOfOneCharacter: true, IsForQuests: false, IsForAccountQuests: false }).Id;
        long bound = Get(mine, own);
        Assert.False(mine.Move(bound, its, 20, other: other));
        Assert.Empty(mine.Hand(other, [bound], -1).Gone);
        Assert.NotNull(new Belongings(Me, _store.Storage.Items, book).Find(bound));
    }

    [Fact]
    public void What_is_handed_over_joins_those_alike_and_stays_when_there_is_no_room()
    {
        if (_client is null)
            return;
        Belongings mine = Mine(out ItemBook book), other = new(Me + 1, _store.Storage.Items, book);
        other.Add(Balm, 999 * 29 + 990, out int left);                                             // one pile with room for nine
        Assert.Equal(0, left);
        mine.Add(Balm, 8, out _);
        long hat = Get(mine, Hat), balm = mine.In(mine.Bags.Single().Uid).Single(item => item.Kind == Balm).Uid;
        var (gone, come) = mine.Hand(other, [balm, hat], -1);
        Assert.Equal((balm, 998), (Assert.Single(gone).Uid, Assert.IsType<ItemCount>(Assert.Single(come)).Quantity));
        Belongings kept = new(Me, _store.Storage.Items, book);
        Assert.Equal((0, hat), (kept.Count(Balm), Assert.Single(kept.In(kept.Bags.Single().Uid)).Uid));
    }

    [Fact]
    public void A_bag_goes_from_one_character_to_be_carried_by_another_and_back()
    {
        if (_client is null)
            return;
        Belongings mine = Mine(out ItemBook book), other = new(Me + 1, _store.Storage.Items, book);
        int kind = book.Bags.Values.First(bag => bag.Types.Count == 0 && bag.Id != Belongings.Pockets && book.Items.GetValueOrDefault(bag.Id) is { IsOfOneCharacter: false }).Id;
        long bag = Get(mine, kind);
        Assert.Equal((bag, 2, Me + 1), other.Carry(bag, 2, mine) is var (carried, _) ? (carried.Uid, carried.Place, carried.Owner) : default);
        Assert.Null(mine.Find(bag));
        Assert.Equal(2, new Belongings(Me + 1, _store.Storage.Items, book).Bags.Count());
        Assert.Null(other.Carry(bag, 2, mine));

        Assert.Equal((bag, 7), other.PutAway(bag, mine.Bags.Single().Uid, 7, mine) is { } put ? (put.Uid, put.Place) : default);
        Assert.Single(new Belongings(Me + 1, _store.Storage.Items, book).Bags);
        Assert.Equal((7, Me), new Belongings(Me, _store.Storage.Items, book).Find(bag) is { } back ? (back.Place, back.Owner) : default);
    }

    [Fact]
    public void Things_are_put_in_order_as_the_client_has_it()
    {
        if (_client is null)
            return;
        var book = new ItemBook(_client);
        var order = new ItemOrder(book, new ItemEffects(book, new SpellBook(_client)));
        OwnedItem Plain(int kind, params Socket[] sockets) => new(1, Me, kind) { Sockets = sockets };
        OwnedItem[] bySockets =
        [
            Plain(Hat), Plain(Hat, new Socket(1)), Plain(Hat, new Socket(1, 1, 5)), Plain(Hat, new Socket(SocketRolls.White)), Plain(Hat, new Socket(1), new Socket(2)),
        ];
        Assert.Equal(bySockets, bySockets.Reverse().OrderBy(ItemOrder.Sockets));
        int scroll = book.Items.Values.First(item => item.Sublimation is not null && order.Sublimation(Plain(item.Id)) is > 0).Id;
        OwnedItem[] bySublimation = [Plain(Balm), Plain(Hat), Plain(scroll), Plain(Hat) with { Sublimation = scroll }];
        Assert.Equal(bySublimation, bySublimation.Reverse().OrderBy(order.Sublimation));
        Assert.True(book.Types.Values.Select(type => type.Order).Distinct().Count() > 50);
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

    /// <summary>The client adds the share of health in whole numbers (fju.aYl): 110 and 8 % are 118, and the heart has to say the same in a fight.</summary>
    [Fact]
    public void The_share_of_health_is_cut_and_not_rounded()
    {
        if (_client is null)
            return;
        const int iop = 8, share = 1;
        var character = new WakfuCharacter(Me, 1, "Somebody", iop, [], default) { Experience = Experience.Of(6) };
        var builds = new CharacterBuilds(character, _store.Storage.Builds, Mine(out _));
        builds.Save(new Build(0, "One") { Points = new Dictionary<int, int> { [share] = 2 } });
        Challengers all = Challengers.From(_client);
        Assert.Equal((110, 118), (all.HealthOf(character, null), all.HealthOf(character, builds)));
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
