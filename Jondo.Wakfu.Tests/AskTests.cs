using System.Net;
using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Protocol.Wire;
using Jondo.Wakfu.Server;
using Jondo.Wakfu.Server.Characters;
using Jondo.Wakfu.Server.Crafts;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.Homes;
using Jondo.Wakfu.Server.Items;
using Jondo.Wakfu.Server.World;
using Xunit;

namespace Jondo.Wakfu.Tests;

/// <summary>Small things that the client asks for from a button or a menu, and that are kept for the next time.</summary>
public sealed class AskTests : IAsyncLifetime
{
    private const byte Channel = 2, WorldChannel = 3;

    private readonly CharacterStore _store = new();
    private WakfuServer _server = null!;

    public Task InitializeAsync()
    {
        _server = new WakfuServer(new WakfuSettings { Address = IPAddress.Loopback, Port = 0 }, new FakeAccounts(), _store.Storage, _ => { });
        if (MapTests.Client is { } folder)
            _server.UseClient(folder);
        _server.Start();
        return Task.CompletedTask;
    }

    public async Task DisposeAsync()
    {
        await _server.DisposeAsync();
        _store.Dispose();
    }

    private WakfuConnection SideOf(long id) => _server.Parts.Population.Everybody().Single(each => each.Character!.Id == id);

    private async Task<(FakeClient Client, long Id)> EnterAsync(string login, long account, string name, int level = 40, int nation = 0)
    {
        long id = _store.Add(new WakfuCharacter(0, account, name, 8, [1, 2], new Place(527, 8, 53, 0)) { IsNew = false, Nation = nation, Experience = Experience.Of(level) })!.Id;
        return (await PlayAsync(login, id, name), id);
    }

    private async Task<FakeClient> PlayAsync(string login, long id, string name)
    {
        (FakeClient client, _) = await FakeClient.ArriveAsync(_server.Port, login);
        await client.SayAsync("CharacterSelectionRequest", Channel, new WireWriter().Long(id).LongText(name).ToArray());
        await client.WaitForAsync("EnterWorld");
        await client.SayAsync("PlayerLanguage", WorldChannel, "en"u8.ToArray());
        await SettleAsync(client);
        return client;
    }

    private static async Task SettleAsync(FakeClient client)
    {
        await client.SayAsync("PlayedTimeRequest", WorldChannel, []);
        await client.WaitForAsync("PlayedTime");
    }

    [Fact]
    public void The_bars_go_one_after_another_with_the_empty_ones()
    {
        var emote = new Shortcut(5, 7, 8, 9);
        var writer = new WireWriter();
        Shortcut.WriteAll(writer, new Dictionary<int, Shortcut> { [Shortcut.PlaceOf(1, 2, 5)] = emote });
        var reader = new WireReader(writer.ToArray());
        Assert.Equal(9, reader.Short());
        for (int bar = 0; bar < 9; bar++)
        {
            Assert.Equal(bar < 4 ? 0 : bar < 8 ? 1 : 2, reader.Byte());
            int here = reader.Short();
            Assert.Equal(bar == 6 ? 1 : 0, here);
            if (here == 1)
                Assert.Equal((5, (byte)5, 7L, 8, 9), (reader.Short(), reader.Byte(), reader.Long(), reader.Int(), reader.Int()));
        }

        Assert.False(Shortcut.IsPlace(Shortcut.PlaceOf(0, 4, 0)));
        Assert.False(Shortcut.IsPlace(-1));
    }

    [Fact]
    public async Task The_bars_are_as_they_were_left()
    {
        (FakeClient client, long id) = await EnterAsync("one", 3, "Belnador");
        using (client)
        {
            await client.SayAsync("ShortcutsRequest", WorldChannel, new WireWriter().Long(id).Short(0).Short(2)
                .Int(3).Byte(5).Long(-1).Int(11).Int(12).Int(0x10002).Byte(0).Long(44).Int(45).Int(46).ToArray());
            await client.SayAsync("ShortcutsRequest", WorldChannel, new WireWriter().Long(id).Short(1).Int(3).Short(0).ToArray());
            await client.SayAsync("ShortcutsRequest", WorldChannel, new WireWriter().Long(id + 1).Short(0).Short(1).Int(3).Byte(5).Long(-1).Int(11).Int(12).ToArray());
            await SettleAsync(client);
        }

        Assert.Equal([0x10002], _store.Storage.Shortcuts.Of(id).Keys);
        Assert.Equal(new Shortcut(0, 44, 45, 46), _store.Storage.Shortcuts.Of(id)[0x10002]);
        Assert.Empty(_store.Storage.Shortcuts.Of(id + 1));
    }

    [Fact]
    public async Task A_character_learns_faster_for_those_of_its_account_that_know_more()
    {
        for (int more = 0; more < 2; more++)
            _store.Add(new WakfuCharacter(0, 3, $"Olderone{(char)('a' + more)}", 8, [1, 2], new Place(527, 8, 53, 0)) { Experience = Experience.Of(90) });
        (FakeClient client, long id) = await EnterAsync("one", 3, "Belnador");
        using (client)
        {
            var bonus = new SecondaryBonus(_store, _store.Storage.Traits);
            WakfuCharacter character = SideOf(id).Character!;
            Assert.Equal(3, bonus.Of(character));
            await client.SayAsync("SecondaryBonusRequest", WorldChannel, new WireWriter().Long(id).Bool(false).ToArray());
            await SettleAsync(client);
            Assert.Equal((1, false), (bonus.Of(character), bonus.IsWanted(id)));
            await client.SayAsync("SecondaryBonusRequest", WorldChannel, new WireWriter().Long(id).Bool(true).ToArray());
            await SettleAsync(client);
            Assert.Equal(3, bonus.Of(character));
        }
    }

    [Fact]
    public async Task A_bag_changes_its_place_with_another()
    {
        if (MapTests.Client is null)
            return;
        (FakeClient client, long id) = await EnterAsync("one", 3, "Belnador");
        using (client)
        {
            WakfuConnection side = SideOf(id);
            int kind = new ItemBook(MapTests.Client).Bags.First(bag => bag.Value.Types.Count == 0 && bag.Key != side.Belongings!.Bags.First().Kind).Key;
            foreach (int slot in new[] { 1, 2 })
            {
                await _server.Parts.Residents.GiveAsync(side, kind, 1);
                Assert.NotNull(side.Belongings!.Carry(side.Belongings.Bags.ToList().SelectMany(bag => side.Belongings.In(bag.Uid)).First(item => item.Kind == kind).Uid, slot));
            }

            var carried = side.Belongings!.Bags.Where(bag => bag.Place is 1 or 2).ToList();
            await client.SayAsync("BagShiftRequest", WorldChannel, new WireWriter().Long(carried[0].Uid).Byte(2).ToArray());
            WireReader moved = await client.WaitForAsync("BagMoved");
            Assert.Equal((carried[0].Uid, (byte)2, true, carried[1].Uid, (byte)1), (moved.Long(), moved.Byte(), moved.Bool(), moved.Long(), moved.Byte()));
            Assert.Null(side.Belongings.Shift(side.Belongings.Bags.First().Uid, 3)); // the pockets stay
        }
    }

    [Fact]
    public async Task The_guides_that_have_come_up_are_kept_with_the_account()
    {
        if (MapTests.Client is not { } folder)
            return;
        int[] guides = [.. Guide.All(folder).Take(3)];
        (FakeClient client, _) = await EnterAsync("one", 3, "Belnador");
        using (client)
        {
            await client.SayAsync("GuidesRequest", WorldChannel, new WireWriter().Bool(true).Int(2).Int(guides[0]).Int(guides[1]).ToArray());
            await client.SayAsync("GuidesRequest", WorldChannel, new WireWriter().Bool(false).Int(2).Int(guides[1]).Int(-7).ToArray());
            await SettleAsync(client);
        }

        using FakeClient again = await FakeClient.EnterAsync(_server.Port, "one");
        WireReader account = await again.WaitForAsync("KnownLooks");
        var blocks = Enumerable.Range(0, account.Int()).ToDictionary(_ => account.Int(), _ => account.Block());
        var kept = new ProtoReader(blocks[13]);
        Assert.Equal([guides[0], guides[1]], kept.Numbers(1).Select(guide => (int)guide).Order());
        Assert.Equal([guides[0]], kept.Numbers(2).Select(guide => (int)guide));
    }

    [Fact]
    public async Task A_new_cosmetic_is_new_until_the_player_has_looked_at_it()
    {
        if (MapTests.Client is not { } folder)
            return;
        (FakeClient client, long id) = await EnterAsync("one", 3, "Belnador");
        using (client)
        {
            Item teaches = new ItemBook(folder).Items.Values.First(item => item.Actions is [{ Kind: 10, Criterion: "" }]); // a title
            await _server.Parts.Residents.GiveAsync(SideOf(id), teaches.Id, 1);
            var belongings = SideOf(id).Belongings!;
            long uid = belongings.Bags.ToList().SelectMany(bag => belongings.In(bag.Uid)).First(item => item.Kind == teaches.Id).Uid;
            await client.SayAsync("ItemUseRequest", WorldChannel, new WireWriter().Int(teaches.Actions[0].Id).Long(uid).ToArray());
            WireReader learnt = await client.WaitForAsync("CosmeticsLearnt");
            (int kind, _, int title) = (learnt.Int(), learnt.Int(), learnt.Int());
            Assert.Equal([title], _store.Storage.Looks.Unseen(3).Select(each => each.Id));
            await client.SayAsync("CosmeticsSeenRequest", WorldChannel, new WireWriter().Int(kind).Int(1).Int(title).ToArray());
            await SettleAsync(client);
            Assert.Empty(_store.Storage.Looks.Unseen(3));
        }
    }

    /// <summary>What a potion gives to who works in the crafts, for as long as its state lasts.</summary>
    [Theory]
    [InlineData(27579, 50, 0, 0)]                        // Harvest Potion
    [InlineData(13551, 0, 100, 100)]                     // Mea Culpa Potion
    public async Task A_potion_helps_in_the_crafts(int potion, int gathered, int learntMaking, int learntGathering)
    {
        if (MapTests.Client is null)
            return;
        (FakeClient client, long id) = await EnterAsync("one", 3, "Belnador");
        using (client)
        {
            await _server.Parts.Residents.GiveAsync(SideOf(id), potion, 1);
            WakfuConnection me = SideOf(id);
            const int farmer = 64;
            int[] Now() => [.. new[] { EffectAction.MoreGathered, EffectAction.MoreLearntMaking, EffectAction.MoreLearntGathering }.Select(action => _server.Crafts.Bonus(me, action, farmer))];
            Assert.Equal([0, 0, 0], Now());
            long uid = me.Belongings!.Bags.ToList().SelectMany(bag => me.Belongings.In(bag.Uid)).First(item => item.Kind == potion).Uid;
            await client.SayAsync("ItemEffectsRequest", WorldChannel, new WireWriter().Long(uid).Byte(0).ToArray());
            await SettleAsync(client);
            Assert.Equal([gathered, learntMaking, learntGathering], Now());
        }
    }

    /// <summary>The client opens a book by itself and says so: that is how one reads the journal of Zulnara, which a talk of hers asks about.</summary>
    [Fact]
    public async Task Reading_a_book_is_what_its_quest_asks_for()
    {
        const int journal = 32350, read = 11198;
        if (MapTests.Client is not { } folder)
            return;
        (FakeClient client, long id) = await EnterAsync("one", 3, "Belnador");
        using FakeClient me = client;
        await _server.Parts.Residents.GiveAsync(SideOf(id), journal, 1);
        var belongings = SideOf(id).Belongings!;
        long uid = belongings.Bags.ToList().SelectMany(bag => belongings.In(bag.Uid)).First(item => item.Kind == journal).Uid;
        await me.SayAsync("ItemUseRequest", WorldChannel, new WireWriter().Int(new ItemBook(folder).Items[journal].Actions[0].Id).Long(uid).ToArray());
        WireReader goal = await me.WaitForAsync("QuestGoalDone");
        Assert.Equal((id, read), (goal.Long(), goal.Int()));
        Assert.Equal(1, belongings.Count(journal));      // it is still there to read again
    }

    [Theory]
    [InlineData(1, LookChange.NewBreed, 11, "Belnador")]        // another breed, and not another name
    [InlineData(2, LookChange.Sex | LookChange.Colour | LookChange.Look, 8, "Belnador")]
    [InlineData(0, LookChange.Everything, 11, "Anothera")]
    public async Task A_scroll_lets_one_change_what_one_is(int kind, int may, int breed, string name)
    {
        if (MapTests.Client is not { } folder)
            return;
        Item? scroll = new ItemBook(folder).Items.Values.FirstOrDefault(item => item.Actions is [{ Kind: 43 } only] && only.Values is [var what] && what == $"{kind}");
        if (scroll is null)
            return;                                      // no item of the client changes everything
        byte[] look = [8, 5, 16, 3, 96, 1];
        (FakeClient client, long id) = await EnterAsync("one", 3, "Belnador");
        using (client)
        {
            await _server.Parts.Residents.GiveAsync(SideOf(id), scroll.Id, 1);
            var belongings = SideOf(id).Belongings!;
            long uid = belongings.Bags.ToList().SelectMany(bag => belongings.In(bag.Uid)).First(item => item.Kind == scroll.Id).Uid;
            await client.SayAsync("ItemUseRequest", WorldChannel, new WireWriter().Int(scroll.Actions[0].Id).Long(uid).ToArray());
            Assert.Equal(may, (await client.WaitForAsync("LookChangeWait")).Short());
            WireReader asked = await client.WaitForAsync("LookChangeStarts");
            Assert.Equal((id, "Belnador", may), (asked.Long(), asked.ShortText(), asked.Short()));
        }

        // Cut off in the middle: the list says that it waits, and what it may change.
        Assert.Equal(may, _store.Find(id)!.Change);
        using (FakeClient again = (await FakeClient.ArriveAsync(_server.Port, "one")).Client)
        {
            await again.SayAsync("CharacterCreationRequest", 2, new WireWriter().Long(id).Short(11).ShortText("Anothera").Bool(false).Short(look.Length).Raw(look).ToArray());
            Assert.Equal(0, (await again.WaitForAsync("CharacterCreationResult")).Byte());
            await again.WaitForAsync("EnterWorld");
        }

        Server.Characters.WakfuCharacter now = Assert.Single(_store.Of(3));
        Assert.Equal((id, breed, name, 0), (now.Id, now.Breed, now.Name, now.Change));
        Assert.Equal(look, now.Appearance);
    }

    [Fact]
    public async Task Only_who_governs_a_nation_gives_its_territories_away()
    {
        if (MapTests.Client is null)
            return;
        const int bonta = 31, sufokia = 33;
        (FakeClient client, long id) = await EnterAsync("one", 3, "Belnador", nation: bonta);
        using (client)
        {
            Protector own = _server.Parts.Nations.ProtectorsOf(bonta).First();
            byte[] gift = new WireWriter().Int(own.Id).Int(sufokia).ToArray();
            await client.SayAsync("TerritoryGiftRequest", WorldChannel, gift);
            await SettleAsync(client);
            Assert.Equal(bonta, own.Nation);
            _store.Storage.Nations.Govern(bonta, new Jondo.Wakfu.Server.Nations.InOffice(id, DateTimeOffset.UtcNow, "", 0));
            await client.SayAsync("TerritoryGiftRequest", WorldChannel, gift);
            await client.WaitForAsync("NationsNow");
            Assert.Equal(sufokia, own.Nation);
        }
    }

    [Fact]
    public async Task Things_put_on_a_table_make_what_they_are_the_recipe_of()
    {
        if (MapTests.Client is not { } folder)
            return;
        IReadOnlyDictionary<int, CraftTable> tables = CraftTable.All(folder);
        ILookup<int, Recipe> recipes = Recipe.All(folder).Values.Where(each => each is { Level: 0, When: "", Ingredients.Count: > 0 }).ToLookup(each => each.Craft);
        var worlds = new WorldElements(folder);
        IEnumerable<Recipe> On(CraftTable? table) => table is null ? [] : recipes[table.Craft].Where(each => table.Recipes.Count == 0 || table.Recipes.Contains(each.Id));
        (long world, WorldElement at) = new long[] { 1134, 1135, 1136, 1137, 1385 }.SelectMany(each => worlds.Of(each).Values.Select(element => (each, element)))
            .First(each => each.element.Kind == ElementKind.CraftTable && int.TryParse(each.element.Parameter, out int table) && On(tables.GetValueOrDefault(table)).Any());
        Recipe wanted = On(tables[int.Parse(at.Parameter)]).First();
        long id = _store.Add(new WakfuCharacter(0, 3, "Belnador", 8, [1, 2], new Place(world, at.X, at.Y, at.Altitude)) { IsNew = false })!.Id;
        using FakeClient client = await PlayAsync("one", id, "Belnador");
        foreach (var (item, quantity) in wanted.Ingredients)
            await _server.Parts.Residents.GiveAsync(SideOf(id), item, quantity);
        WireWriter Put(int more)
        {
            WireWriter all = new WireWriter().Long(at.Id).Int(0).Byte(0xFF);
            foreach (var (item, quantity) in wanted.Ingredients)
                all.Int(item).Short(quantity + more);
            return all;
        }

        await client.SayAsync("FreeMakeRequest", WorldChannel, Put(100).ToArray());
        Assert.Equal(MakingAnswer.UnknownRecipe, (await client.WaitForAsync("MakingAnswer")).Byte());
        await client.SayAsync("FreeMakeRequest", WorldChannel, Put(0).ToArray());
        WireReader begins = await client.WaitForAsync("MakingBegins");
        Assert.Equal(at.Id, begins.Long());
        Recipe made = Recipe.All(folder)[begins.Int()];
        Assert.Equal(wanted.Ingredients.OrderBy(each => each.Item), made.Ingredients.OrderBy(each => each.Item));
    }

    [Fact]
    public async Task Who_comes_to_a_haven_bag_can_be_put_out_of_it()
    {
        if (MapTests.Client is null)
            return;
        (FakeClient host, long hostId) = await EnterAsync("one", 3, "Belnador");
        (FakeClient guest, long guestId) = await EnterAsync("other", 5, "Selmaris");
        using (host)
        using (guest)
        {
            foreach (FakeClient each in new[] { host, guest })
            {
                await each.SayAsync("EnterHavenBagRequest", WorldChannel, new WireWriter().Long(hostId).ToArray());
                await each.WaitForAsync("EnterWorld");
                await each.SayAsync("PlayerLanguage", WorldChannel, "en"u8.ToArray());
                await SettleAsync(each);
            }

            Assert.Equal(HavenBag.World, SideOf(guestId).Character!.Place.World);
            await guest.SayAsync("HavenBagKickRequest", WorldChannel, new WireWriter().Long(hostId).ToArray());
            await SettleAsync(guest);
            Assert.Equal(HavenBag.World, SideOf(hostId).Character!.Place.World);
            await host.SayAsync("HavenBagKickRequest", WorldChannel, new WireWriter().Long(guestId).ToArray());
            await guest.WaitForAsync("HavenBagLeft");
            await guest.WaitForAsync("EnterWorld");
            await guest.SayAsync("PlayerLanguage", WorldChannel, "en"u8.ToArray());
            await SettleAsync(guest);
            Assert.Equal(527, SideOf(guestId).Character!.Place.World);
        }
    }

    /// <summary>The client of a visitor only walks where the bag says that it may: with nothing said it stayed at the door.</summary>
    [Fact]
    public async Task A_visitor_may_be_in_the_rooms_that_the_owner_lets_it()
    {
        if (MapTests.Client is null)
            return;
        const byte east = 1, west = 5;
        (FakeClient host, long hostId) = await EnterAsync("one", 3, "Belnador");
        (FakeClient guest, long guestId) = await EnterAsync("other", 5, "Selmaris");
        using (host)
        using (guest)
        {
            foreach (FakeClient each in new[] { host, guest })
            {
                await each.SayAsync("EnterHavenBagRequest", WorldChannel, new WireWriter().Long(hostId).ToArray());
                if (each == guest)
                    Assert.Contains([(byte)0, 0, 1, 0, byte.MaxValue, 0, 0], Windows((await each.WaitForAsync("HavenBagEntered")).Rest()));      // open, one group: everybody, in all of them
                await each.WaitForAsync("EnterWorld");
                await each.SayAsync("PlayerLanguage", WorldChannel, "en"u8.ToArray());
                await SettleAsync(each);
            }

            Place door = HavenBag.Door;
            await WalkAsync(door.X, east, 3);
            Assert.Equal(0, SideOf(guestId).Character!.Place.X);                       // the first cell of the first room
            await WalkAsync(0, west, 1);
            var shut = new HavenRights(0, null, [new HavenGuest(guestId + 1, "Somebody", byte.MaxValue)]);
            await SayAsync(shut);
            await WalkAsync(-1, east, 1);
            Assert.Equal(-1, SideOf(guestId).Character!.Place.X);
            Assert.False(_store.Storage.HavenBags.Of(hostId).Lets(guestId, sameGuild: true, 0, 2));
            await SayAsync(shut with { People = [new HavenGuest(guestId, "Selmaris", 1)] });
            await WalkAsync(-1, east, 1);
            Assert.Equal(0, SideOf(guestId).Character!.Place.X);

            async Task SayAsync(HavenRights rights)
            {
                var form = new WireWriter();
                rights.Write(form, locked: false);
                await host.SayAsync("HavenRightsRequest", WorldChannel, new WireWriter().Block(form.ToArray()).ToArray());
                WireReader now = await guest.WaitForAsync("HavenRightsNow");
                Assert.Equal(hostId, now.Long());
                Assert.Equal(form.ToArray(), now.Block());
            }

            async Task WalkAsync(int from, byte way, int steps)
            {
                WireWriter walk = new WireWriter().Int(1).Int(from).Int(door.Y).Short(0).Byte(steps);
                for (int step = 0; step < steps; step++)
                    walk.Byte(way).Byte(0);
                await guest.SayAsync("WalkRequest", WorldChannel, walk.ToArray());
                await SettleAsync(guest);
                await Task.Delay(400 * steps);
            }
        }

        static IEnumerable<byte[]> Windows(byte[] all) => Enumerable.Range(0, all.Length - 6).Select(at => all[at..(at + 7)]);
    }

    /// <summary>Somebody by its number goes before its guild, and that before everybody.</summary>
    [Fact]
    public void Rights_go_from_somebody_to_its_guild_and_to_everybody()
    {
        HavenRights rights = new(0b001, 0b010, [new HavenGuest(9, "Somebody", 0b100)]);
        Assert.Equal((true, false), (rights.Allow(1, false, 0), rights.Allow(1, false, 1)));
        Assert.Equal((false, true), (rights.Allow(1, true, 0), rights.Allow(1, true, 1)));
        Assert.Equal((false, false, true), (rights.Allow(9, true, 0), rights.Allow(9, true, 1), rights.Allow(9, true, 2)));
        Assert.True((rights with { Guild = null }).Allow(1, true, 0));
    }

    /// <summary>At the table of another its owner makes things of what one brings, for what it asks, and it is the one who learns.</summary>
    [Fact]
    public async Task Things_are_made_at_the_table_of_another_for_what_it_asks()
    {
        if (MapTests.Client is not { } folder)
            return;
        const int hostAccount = 3, guestAccount = 5, purse = 1_000, equipment = 70, other = 60, own = 25;
        const long tableId = 1L << 50;
        var models = ElementModel.All(folder);
        var tables = CraftTable.All(folder);
        var recipes = Recipe.All(folder);
        var (item, recipe) = ItemUses.FurnitureOf(new ItemBook(folder).Items.Values)
            .Where(each => models.GetValueOrDefault(each.Value) is { Kind: (ElementKind)33 } model && tables.ContainsKey(int.Parse(model.Parameter)))
            .Select(each => (each.Key, Recipe: recipes.Values.FirstOrDefault(made => tables[int.Parse(models[each.Value].Parameter)] is var table && made.Craft == table.Craft && (table.Recipes.Count == 0 || table.Recipes.Contains(made.Id))
                && made is { When: "", Luck: 100, Level: > 0 and <= 20, Milliseconds: < 5_000, Products.Count: > 0, Ingredients.Count: > 0 })))
            .First(each => each.Recipe is not null);
        (FakeClient host, long hostId) = await EnterAsync("one", hostAccount, "Belnador");
        (FakeClient guest, long guestId) = await EnterAsync("other", guestAccount, "Selmaris");
        using (host)
        using (guest)
        {
            Place inside = new HavenBag(hostId).Inside;
            _store.Storage.Furniture.Save(inside.World, inside.Copy, [new PlacedFurniture(tableId, item, inside.X + 1, inside.Y, 0, 1)]);
            _store.Storage.Crafts.Add(hostAccount, recipe!.Craft, CraftExperience.Of(20));
            _store.Storage.Items.Pay(guestAccount, purse);
            long hostHad = _store.Storage.Items.Kamas(hostAccount), guestHad = _store.Storage.Items.Kamas(guestAccount), learnt = _store.Storage.Crafts.Of(hostAccount)[recipe.Craft];
            foreach (FakeClient each in new[] { host, guest })
            {
                await each.SayAsync("EnterHavenBagRequest", WorldChannel, new WireWriter().Long(hostId).ToArray());
                await each.WaitForAsync("EnterWorld");
                await each.SayAsync("PlayerLanguage", WorldChannel, "en"u8.ToArray());
            }

            WireReader craftsman = await guest.WaitForAsync("CraftsmanHere");
            Assert.Equal(hostAccount, craftsman.Long());
            var knows = new ProtoReader(craftsman.Block());
            Assert.Equal((recipe.Craft, 20L), (knows.Messages(1).Select(each => (int)each.Number(1)!.Value).Single(), knows.Messages(1).Single().Messages(2).Single().Number(1)!.Value));

            // The owner sets a price for all up to level 20, and then one for this recipe alone.
            CraftFees asks = CraftFees.None with { Brackets = new Dictionary<int, CraftFee> { [1] = new(equipment, other) }, FreeForGuild = false, FromBelow = true };
            await SetAsync(asks);
            int bracket = new ItemBook(folder) is var book && book.Types[book.Items[recipe.Products[0].Item].Type].IsEquipment ? equipment : other;
            await AskAsync(bracket - 1);
            Assert.Equal(MakingAnswer.Unknown, (await guest.WaitForAsync("MakingAnswer")).Byte());                  // that is not the price
            await guest.SayAsync("MakeRequest", WorldChannel, new WireWriter().Long(tableId).Int(recipe.Id).Int(1).ToArray());
            Assert.Equal(MakingAnswer.Unknown, (await guest.WaitForAsync("MakingAnswer")).Byte());                  // nor is it for free
            await SetAsync(asks with { Recipes = new Dictionary<int, int> { [recipe.Id] = own } });
            foreach (var (kind, quantity) in recipe.Ingredients)
                SideOf(guestId).Belongings!.Add(kind, quantity * 2, out _);
            await AskAsync(own, times: 2);
            await guest.WaitForAsync("MakingBegins");
            await Task.Delay((int)recipe.Milliseconds);
            await guest.SayAsync("OccupationEndRequest", WorldChannel, new WireWriter().Byte(OccupationEndRequest.Done).Short(Occupation.Making).ToArray());
            WireReader made = await host.WaitForAsync("MadeForAnother");
            Assert.Equal((recipe.Craft, recipe.Id, true, (short)2, "Selmaris"), (made.Int(), made.Int(), made.Bool(), made.Short(), made.ShortText()));
            Assert.Equal(MakingAnswer.Fine, (await guest.WaitForAsync("MakingAnswer")).Byte());
            await SettleAsync(guest);
            await SettleAsync(host);
            Assert.Equal(recipe.Products[0].Quantity * 2, SideOf(guestId).Belongings!.Count(recipe.Products[0].Item));
            Assert.Equal((guestHad - own * 2, hostHad + own * 2), (_store.Storage.Items.Kamas(guestAccount), _store.Storage.Items.Kamas(hostAccount)));
            Assert.True(_store.Storage.Crafts.Of(hostAccount)[recipe.Craft] > learnt);
            Assert.DoesNotContain(recipe.Craft, _store.Storage.Crafts.Of(guestAccount).Keys);

            Assert.Equal(own, _store.Storage.Crafts.FeesOf(hostAccount).Recipes[recipe.Id]);                        // kept for the next time

            async Task SetAsync(CraftFees fees)
            {
                await host.SayAsync("CraftFeesRequest", WorldChannel, new WireWriter().Block(fees.Pack()).ToArray());
                WireReader now = await guest.WaitForAsync("CraftFeesNow");
                Assert.Equal(hostId, now.Long());
                Assert.Equal(fees.Pack(), now.Block());
            }

            Task AskAsync(long fee, int times = 1) => guest.SayAsync("PaidMakeRequest", WorldChannel, new WireWriter().Long(tableId).Int(recipe.Id).Long(fee).Int(times).ToArray());
        }
    }

    /// <summary>A bracket goes by its highest level, and one with no price may have that of the nearest one below.</summary>
    [Theory]
    [InlineData(20, 1)]
    [InlineData(21, 2)]
    [InlineData(35, 2)]
    [InlineData(36, 3)]
    [InlineData(230, 15)]
    [InlineData(245, 16)]
    public void What_is_asked_for_goes_by_brackets_of_levels(int level, int bracket)
    {
        Assert.Equal(bracket, CraftFees.BracketOf(level));
        CraftFees fees = new(new Dictionary<int, CraftFee> { [1] = new(5, 3), [bracket] = new(9, 7) }, new Dictionary<int, int> { [44] = 11 }, FreeForGuild: true, FromBelow: true);
        Assert.Equal((9, 7, 11, 0), (fees.For(1, level, true, false), fees.For(1, level, false, false), fees.For(44, level, true, false), fees.For(44, level, true, sameGuild: true)));
        CraftFees low = fees with { Brackets = new Dictionary<int, CraftFee> { [1] = new(5, 3) } };
        Assert.Equal((5, bracket == 1 ? 5 : 0), (low.For(1, level, true, false), (low with { FromBelow = false }).For(1, level, true, false)));
        CraftFees again = CraftFees.Read(fees.Pack());
        Assert.Equal((fees.Brackets[bracket], 11, true, true), (again.Brackets[bracket], again.Recipes[44], again.FreeForGuild, again.FromBelow));
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(false, false)]
    public async Task Placement_edits_preserve_hidden_slots_and_the_other_deck(bool passive, bool saved)
    {
        if (MapTests.Client is not { } folder)
            return;
        (FakeClient client, long id) = await EnterAsync("one", 3, "Belnador", level: 60);
        using (client)
        {
            WakfuConnection side = SideOf(id);
            var book = new SpellBook(folder);
            var builds = side.Builds!;
            var high = SpellDeck.Of(book, 8, 200, builds.Current);
            if (saved)
                builds.Save(builds.Current with { Active = high.Active, Passive = high.Passive });
            var low = SpellDeck.Of(book, 8, 60, builds.Current);
            int move = (passive ? low.Passive : low.Active).Skip(1).First(spell => spell != 0);
            MonsterArea area = new(527, 8, 53, 1, 1, [Monster.All(folder).Values.First(kind => kind.MinLevel is > 0 and < 5).Id]);
            MonsterGroup group = (await _server.Parts.Population.Monsters!.BringAsync(area))[0];
            await client.SayAsync("FightWithActorRequest", WorldChannel, new WireWriter().Long(group.Monsters[0].Id).Bool(false).ToArray());
            await client.WaitForAsync("FightCreationEnd");
            if (saved)
            {
                await client.SayAsync("DeckSpellRequest", WorldChannel, new WireWriter().Int(0).Long(id).Int(0).Int(high.Active.Count - 1).ToArray());
                await client.WaitForAsync("DeckRefused");
                Assert.Equal(high.Active, builds.Current.Active);
            }
            await client.SayAsync("DeckSpellRequest", WorldChannel, new WireWriter().Int(move).Long(id).Int(0).Int(0).ToArray());
            WireReader now = await client.WaitForAsync("DeckNow");
            Assert.Equal((id, 0, BuildSheet.OwnLevel), (now.Long(), now.Int(), now.Short()));
            int[] ReadSlots() => [.. Enumerable.Range(0, now.Int()).Select(_ => now.Int())];
            var active = ReadSlots();
            var passives = ReadSlots();
            Assert.Equal(move, (passive ? passives : active)[0]);
            Assert.Single(passive ? passives : active, spell => spell == move);
            var (stored, _) = _store.Storage.Builds.Of(id);
            var build = stored.Single(each => each.Index == 0);
            var reloaded = SpellDeck.Of(book, 8, 60, build);
            Assert.Equal(active, reloaded.Active);
            Assert.Equal(passives, reloaded.Passive);
            if (saved)
            {
                Assert.Equal(0, active[^1]);
                Assert.Equal(0, passives[^1]);
                var restored = SpellDeck.Of(book, 8, 200, build);
                Assert.Equal(high.Active[^1], restored.Active[^1]);
                Assert.Equal(high.Passive[^1], restored.Passive[^1]);
            }
            else
                Assert.Null(passive ? build.Active : build.Passive);
        }
    }

    [Fact]
    public async Task The_spells_at_hand_can_still_change_while_everybody_takes_place()
    {
        if (MapTests.Client is not { } folder)
            return;
        (FakeClient client, long id) = await EnterAsync("one", 3, "Belnador", level: 60);
        using (client)
        {
            WakfuConnection side = SideOf(id);
            var book = new SpellBook(folder);
            DeckSheet deck = SpellDeck.Of(book, 8, 60, side.Builds!.Current);
            int other = book.Of(8, 60).First(spell => !spell.IsPassive && !deck.Active.Contains(spell.Id)).Id;
            byte[] asked = new WireWriter().Int(other).Long(id).Int(0).Int(1).ToArray();
            await client.SayAsync("DeckSpellRequest", WorldChannel, asked);
            await client.WaitForAsync("DeckRefused");    // out of a fight that is the business of the builds

            MonsterArea area = new(527, 8, 53, 1, 1, [Monster.All(folder).Values.First(kind => kind.MinLevel is > 0 and < 5).Id]);
            MonsterGroup group = (await _server.Parts.Population.Monsters!.BringAsync(area))[0];
            await client.SayAsync("FightWithActorRequest", WorldChannel, new WireWriter().Long(group.Monsters[0].Id).Bool(false).ToArray());
            await client.WaitForAsync("FightCreationEnd");
            await client.SayAsync("DeckSpellRequest", WorldChannel, asked);
            WireReader now = await client.WaitForAsync("DeckNow");
            Assert.Equal((id, 0, BuildSheet.OwnLevel, deck.Active.Count), (now.Long(), now.Int(), now.Short(), now.Int()));
            Assert.Equal((deck.Active[0], other), (now.Int(), now.Int()));
            Assert.Contains(_server.Parts.Fights.Of(side)!.FighterOf(side)!.Castable, spell => spell.Id == other);
            Assert.DoesNotContain(_server.Parts.Fights.Of(side)!.FighterOf(side)!.Castable, spell => spell.Id == deck.Active[1]);
        }
    }
}
