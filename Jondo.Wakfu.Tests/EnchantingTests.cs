using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Protocol.Wire;
using Jondo.Wakfu.Server;
using Jondo.Wakfu.Server.Builds;
using Jondo.Wakfu.Server.Characters;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.Items;

namespace Jondo.Wakfu.Tests;

/// <summary>The sockets of the items: their bonuses, their changes and the sublimations.</summary>
public sealed class EnchantingTests
{
    private const int Red = SocketRolls.Red, Green = SocketRolls.Green, Blue = SocketRolls.Blue, White = SocketRolls.White;

    private static readonly SocketBonus Rules = new(Red, [WornAt.Head], [1, 2, 4, 8], [0, 36, 51, 66]);
    private static readonly Item Bonus = new(900, 811, 0) { SocketBonus = Rules };

    private static OwnedItem Hat(params int[] colours) => new(5, 1, 10) { Sockets = [.. colours.Select(colour => new Socket(colour))] };

    private static Item Kind(int level, int rarity = 1) => new(10, 134, level) { FewestSockets = 1, MostSockets = 4, Rarity = rarity };

    [Fact]
    public void A_bonus_goes_up_with_shards_as_far_as_the_item_lets_it()
    {
        Assert.Equal((0, 1, 1, 2, 4), (Rules.LevelWith(0), Rules.LevelWith(1), Rules.LevelWith(2), Rules.LevelWith(3), Rules.LevelWith(500)));
        (OwnedItem Item, int Cost)? Try(OwnedItem hat, int level, int socket, int shards, bool atTable = true) =>
            Enchanting.WithBonuses(hat, Kind(level), new Dictionary<int, (int, int)> { [socket] = (900, shards) }, id => id == 900 ? Bonus : null, atTable);

        OwnedItem hat = Hat(Green, Red, White);
        Assert.Null(Try(hat, 40, 0, 3));                                                          // not its colour
        Assert.Equal((3, new Socket(Red, 900, 3)), Try(hat, 40, 1, 3) is { } put ? (put.Cost, put.Item.Sockets[1]) : default);
        Assert.NotNull(Try(hat, 40, 2, 3));
        Assert.Null(Try(hat, 35, 1, 3));                                                          // too low for the second level
        OwnedItem full = Try(hat, 60, 1, 7)!.Value.Item;
        Assert.Equal(-3, Try(full, 60, 1, 3)!.Value.Cost);                                        // four less, nine tenths of them back
    }

    [Fact]
    public void Away_from_a_table_bonuses_are_put_and_go_up_but_do_not_go_down()
    {
        (OwnedItem Item, int Cost)? Try(OwnedItem hat, int bonus, int shards) => Enchanting.WithBonuses(hat, Kind(60),
            Enumerable.Range(0, hat.Sockets.Count).ToDictionary(at => at, _ => (bonus, shards)), id => id is 900 or 901 ? Bonus : null, atTable: false);

        Assert.Equal(4, Try(Hat(Red, White, White, Red), 900, 1)!.Value.Cost);                    // four empty ones at once
        OwnedItem full = Hat(Red) with { Sockets = [new Socket(Red, 900, 3)] };
        Assert.Equal(4, Try(full, 900, 7)!.Value.Cost);
        Assert.Null(Try(full, 900, 1));
        Assert.Null(Try(full, 901, 7));
        Assert.Null(Try(full, 0, 0));
    }

    [Fact]
    public void Sockets_change_with_charges()
    {
        var dice = new Random(4);
        OwnedItem hat = Hat(Red, Blue, Blue) with { Charges = 2 };
        Assert.Null(Enchanting.Changed(hat with { Charges = 0 }, Kind(40), SocketAction.Order, dice));
        OwnedItem mixed = Enchanting.Changed(hat, Kind(40), SocketAction.Order, dice)!;
        Assert.Equal(1, mixed.Charges);
        Assert.Equal([Red, Blue, Blue], mixed.Sockets.Select(socket => socket.Colour).Order());
        Assert.NotEqual(hat.Sockets, mixed.Sockets);
        Assert.Null(Enchanting.Changed(Hat(Blue, Blue) with { Charges = 1 }, Kind(40), SocketAction.Order, dice));
        Assert.Null(Enchanting.Changed(hat with { Sockets = [new Socket(Red, 900, 3)] }, Kind(40), SocketAction.Colours, dice));
        Assert.InRange(Enchanting.Changed(hat, Kind(40), SocketAction.More, dice)!.Sockets.Count, 3, 4);

        Assert.Equal(7, Enchanting.Improved(Hat(Red), Kind(40), new(5, SacrificeFor.Charges, 6), dice, _ => null)!.Charges);
        Assert.Equal(2, Enchanting.Improved(Hat(Red), Kind(40), new(5, SacrificeFor.Socket, 6), dice, _ => null)!.Sockets.Count);
        Assert.Equal(Green, Enchanting.Improved(Hat(Red), Kind(40), new(5, SacrificeFor.Colour, 6, 0, Green), dice, _ => null)!.Sockets[0].Colour);
        Assert.Null(Enchanting.Improved(Hat(White), Kind(40), new(5, SacrificeFor.Colour, 6, 0, Green), dice, _ => null));

        // With a sublimation, only the sockets it asks for keep their colour (fua.a of the client).
        OwnedItem carved = Hat(Red, Green, Red, Blue) with { Sublimation = 50 };
        OwnedItem? With(int socket, int colour) => Enchanting.Improved(carved, Kind(40), new(5, SacrificeFor.Colour, 6, socket, colour), dice, id => id == 50 ? new(50, [Red, Green, Red], false, false) : null);
        Assert.Equal(Red, With(3, Red)!.Sockets[3].Colour);
        Assert.Null(With(1, Blue));
    }

    /// <summary>
    /// The client offers to give up whatever is of the same kind and in a bag, bound to whom it may be or with a lock on it, but for what
    /// has a sublimation. Every change of the sockets goes with a bound item as with any other.
    /// </summary>
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task What_is_bound_is_enchanted_and_given_up_like_the_rest(bool locked, bool ofTheAccount)
    {
        if (MapTests.Client is not { } folder)
            return;
        const long player = 3;
        var book = new ItemBook(folder);
        WorldElement table = new WorldElements(folder).Of(527).Values.First(element => element.Kind == ElementKind.EnchantingTable);
        var beside = new Jondo.Wakfu.Server.World.Place(527, table.X, table.Y, (short)table.Altitude);
        Item bonus = book.Items.Values.First(item => item.SocketBonus is not null && item.SocketBonus.LevelWith(item.SocketBonus.ShardsFor(1)) == 1);
        foreach (int binding in book.Items.Values.Where(item => item.MostSockets == 4).Select(item => item.Binding).Distinct().Order())
        {
            Item kind = book.Items.Values.First(item => item.MostSockets == 4 && item.Binding == binding && item.Level >= 50);
            using var store = new CharacterStore();
            long who = store.Add(new WakfuCharacter(0, player, "Belnador", 8, [1, 2], beside) { IsNew = false, Experience = 100_000 })!.Id;
            await using var server = new WakfuServer(new WakfuSettings { Port = 0 }, new FakeAccounts(), store.Storage, _ => { });
            server.UseClient(folder);
            long bag = server.Items.Of(store.Of(player).Single())!.Bags.First().Uid;
            OwnedItem Made(int place, params int[] colours) => new(store.Storage.Items.NextUid(), who, kind.Id)
                { Bag = bag, Place = place, Locked = locked, AccountBound = ofTheAccount, Sockets = [.. colours.Select(colour => new Socket(colour))] };
            OwnedItem main = Made(20, Red, Green), forCharges = Made(21, Red), forSocket = Made(22), forColour = Made(23, Blue), carved = Made(24, Red) with { SpecialSublimation = 1 };
            store.Storage.Items.Save([main, forCharges, forSocket, forColour, carved, new(store.Storage.Items.NextUid(), who, Enchanting.Shards) { Bag = bag, Place = 25, Quantity = 500, Locked = locked, AccountBound = ofTheAccount }], []);
            server.Start();
            (FakeClient client, WireReader _) = await FakeClient.ArriveAsync(server.Port, "one");
            using FakeClient closes = client;
            await client.SayAsync("CharacterSelectionRequest", 2, new WireWriter().Long(who).LongText("Belnador").ToArray());
            await client.WaitForAsync("EnterWorld");
            async Task<EnchantingError> AskAsync(string request, WireWriter with, string answer)
            {
                await client.SayAsync(request, 3, with.ToArray());
                return (EnchantingError)(await client.WaitForAsync(answer)).Byte();
            }

            WireWriter GiveUp(OwnedItem other, SacrificeFor what) => new WireWriter().Long(main.Uid).Byte((int)what).Long(other.Uid);
            OwnedItem Now() => store.Storage.Items.Of(who).Single(item => item.Uid == main.Uid);
            Assert.Equal(EnchantingError.WrongItem, await AskAsync("SacrificeRequest", GiveUp(carved, SacrificeFor.Charges), "SacrificeDone"));
            Assert.Equal(EnchantingError.None, await AskAsync("SacrificeRequest", GiveUp(forCharges, SacrificeFor.Charges), "SacrificeDone"));
            Assert.Equal(EnchantingError.None, await AskAsync("SacrificeRequest", GiveUp(forSocket, SacrificeFor.Socket), "SacrificeDone"));
            Assert.Equal((Enchanting.ChargesEach, 3), (Now().Charges, Now().Sockets.Count));
            Assert.Equal(EnchantingError.None, await AskAsync("SacrificeRequest", GiveUp(forColour, SacrificeFor.Colour).Byte(0).Byte(Blue), "SacrificeDone"));
            Assert.Equal(Blue, Now().Sockets[0].Colour);
            foreach (SocketAction action in new[] { SocketAction.More, SocketAction.Order, SocketAction.Colours })
                Assert.Equal(EnchantingError.None, await AskAsync("SocketActionRequest", new WireWriter().Long(main.Uid).Byte((int)action), "SocketActionDone"));
            int shards = bonus.SocketBonus!.ShardsFor(1);
            int fits = Now().Sockets.Select((socket, at) => (socket, at)).FirstOrDefault(each => each.socket.Colour == White || each.socket.Colour == bonus.SocketBonus.Colour, (default, -1)).at;
            if (fits >= 0)
                Assert.Equal(EnchantingError.None, await AskAsync("SocketBonusesRequest", new WireWriter().Long(main.Uid).Byte(1).Byte(fits).Int(bonus.Id).Int(shards), "SocketBonusesDone"));
            Assert.Equal([main.Uid, carved.Uid], store.Storage.Items.Of(who).Where(item => item.Kind == kind.Id).Select(item => item.Uid).Order());
            Assert.Equal((locked, ofTheAccount), (Now().Locked, Now().AccountBound));
        }
    }


    [Fact]
    public void A_sublimation_asks_for_colours_one_after_another()
    {
        Item three = new(50, 812, 1) { Sublimation = new(50, [Red, Green, Red], false, false) }, epic = new(51, 812, 1) { Sublimation = new(51, [], true, false) };
        Assert.Null(Enchanting.Sublimated(Hat(Red, Green), Kind(40), three));
        Assert.Null(Enchanting.Sublimated(Hat(Red, Red, Green), Kind(40), three));
        Assert.Equal(50, Enchanting.Sublimated(Hat(Blue, Red, White, Red), Kind(40), three)!.Sublimation);
        Assert.Null(Enchanting.Sublimated(Hat(Red), Kind(40), epic));
        Assert.Equal(51, Enchanting.Sublimated(Hat(), Kind(40, Item.Epic), epic)!.SpecialSublimation);
    }

    [Fact]
    public void Bonuses_count_for_who_wears_the_item_and_twice_in_their_places()
    {
        if (MapTests.Client is not { } client)
            return;
        var book = new ItemBook(client);
        var effects = new ItemEffects(book, new SpellBook(client));
        Item dodge = book.Items.Values.First(item => item.SocketBonus?.Doubled.Contains(WornAt.LeftHand) == true && item.SocketBonus.Colour == Green);
        Item At(WornAt place) => book.Items.Values.First(item => item.MostSockets > 0 && item.Set == 0 && book.Types.GetValueOrDefault(item.Type)?.Positions is { Count: > 0 } where && where[0] == place);
        int Gives(Item kind, int shards)
        {
            var (with, without) = (new Bonuses(), new Bonuses());
            effects.AddTo(with, [new OwnedItem(1, 1, kind.Id) { Sockets = [new Socket(Green, dodge.Id, shards)] }]);
            effects.AddTo(without, [new OwnedItem(1, 1, kind.Id)]);
            return with[FighterStat.Dodge] - without[FighterStat.Dodge];
        }

        Assert.Equal((0, 3, 6), (Gives(At(WornAt.Head), 0), Gives(At(WornAt.Head), 1), Gives(At(WornAt.LeftHand), 1)));
        Assert.True(Gives(At(WornAt.Head), 7) > 3);

        Item sublimation = book.Items.Values.First(item => item.Sublimation is { IsSpecial: true });
        var all = new Bonuses();
        effects.AddTo(all, [new OwnedItem(1, 1, At(WornAt.Head).Id) { SpecialSublimation = sublimation.Id }]);
        Assert.Equal(sublimation.Id, Assert.Single(all.Passives).Id);
    }

    [Fact]
    public void What_an_item_was_made_into_is_kept()
    {
        using var store = new CharacterStore();
        OwnedItem hat = Hat(Red, White) with { Sublimation = 50, SpecialSublimation = 51, Charges = 6 }, plain = Hat(Blue) with { Uid = 6 };
        store.Storage.Items.Save([hat, plain], []);
        OwnedItem[] kept = [.. store.Storage.Items.Of(1).OrderBy(item => item.Uid)];
        Assert.Equal((50, 51, 6), (kept[0].Sublimation, kept[0].SpecialSublimation, kept[0].Charges));
        Assert.Equal(hat.Sockets, kept[0].Sockets);
        Assert.Equal((plain.Sockets[0], 0), (kept[1].Sockets.Single(), kept[1].Charges));
    }

    [Fact]
    public void The_requests_are_read_as_the_client_writes_them()
    {
        var asked = SocketBonusesRequest.Read(new WireReader(new WireWriter().Long(7).Byte(2).Byte(0).Int(27094).Int(15).Byte(3).Int(0).ToArray()));
        Assert.Equal((27094, 15), asked.Bonuses[0]);
        Assert.Equal((0, 0), asked.Bonuses[3]);
        Assert.Equal(new SacrificeRequest(7, SacrificeFor.Colour, 8, 2, 3), SacrificeRequest.Read(new WireReader(new WireWriter().Long(7).Byte(2).Long(8).Byte(2).Byte(3).ToArray())));
    }
}
