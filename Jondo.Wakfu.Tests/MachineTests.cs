using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Protocol.Wire;
using Jondo.Wakfu.Server;
using Jondo.Wakfu.Server.Characters;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.Items;
using Jondo.Wakfu.Server.Looks;
using Jondo.Wakfu.Server.Pacts;
using Jondo.Wakfu.Server.Social;
using Jondo.Wakfu.Server.World;

namespace Jondo.Wakfu.Tests;

/// <summary>Machines, seats and the breaking of items, in the tavern of Astrub.</summary>
public sealed class MachineTests : IAsyncLifetime
{
    private const byte Channel = 2, WorldChannel = 3, GetsUpSlowly = 2;
    private const long Tavern = 527, Machine = 27025, Stool = 23671;
    private const int Croupier = 162, Seeds = 5182, Token = 20478;
    private const short Sits = 6, Sitting = 16;

    private readonly CharacterStore _store = new();
    private WakfuServer _server = null!;

    public Task InitializeAsync()
    {
        _server = new WakfuServer(new WakfuSettings { Port = 0 }, new FakeAccounts(), _store.Storage, _ => { });
        if (MapTests.Client is { } client)
            _server.UseClient(client);
        _server.Start();
        return Task.CompletedTask;
    }

    public async Task DisposeAsync()
    {
        await _server.DisposeAsync();
        _store.Dispose();
    }

    /// <summary>The Almanax machine asks for none of its tokens for the way to its temple.</summary>
    [Fact]
    public async Task The_way_to_the_temple_of_scriptures_costs_nothing_and_takes_there()
    {
        if (MapTests.Client is not { } folder)
            return;
        const int almanax = 53, way = 611, scriptures = 14315;
        const long library = 436, element = 16215, temple = 1089;
        long id = _store.Add(new WakfuCharacter(0, 3, "Belnador", 8, [1, 2], new Place(library, -2, -2, 0)) { IsNew = false })!.Id;
        (FakeClient client, _) = await FakeClient.ArriveAsync(_server.Port, "one");
        using (client)
        {
            await client.SayAsync("CharacterSelectionRequest", Channel, new WireWriter().Long(id).LongText("Belnador").ToArray());
            await client.WaitForAsync("EnterWorld");
            await client.SayAsync("PlayerLanguage", WorldChannel, "en"u8.ToArray());
            await client.SayAsync("MachineExchangeRequest", WorldChannel, new WireWriter().Int(almanax).Long(element).Int(way).Short(1).Long(id).ToArray());
            await client.WaitForAsync("InventoryChanges");
            OwnedItem got = _store.Storage.Items.Of(id).Single(item => item.Kind == scriptures);
            int use = new ItemBook(folder).Items[scriptures].Actions.Single().Id;
            await client.SayAsync("ItemUseRequest", WorldChannel, new WireWriter().Int(use).Long(got.Uid).Int(0).Int(0).ToArray());
            await client.WaitForAsync("EnterWorld");
            Assert.Equal(new Place(temple, 4, 1, 25), _store.Of(3).Single().Place);
            Assert.Contains(_store.Storage.Items.Of(id), item => item.Kind == scriptures);           // and stays for the next time
        }
    }

    /// <summary>What machines give is there to be used: nothing they give for free, or for anything, is asked for wrongly.</summary>
    [Fact]
    public void No_exchange_has_a_price_that_cannot_be_paid()
    {
        if (MapTests.Client is not { } folder)
            return;
        Assert.All(ExchangeMachine.All(folder).Values.SelectMany(machine => machine.Exchanges.Values), exchange =>
            Assert.True(exchange.Wants.All(each => each.Quantity >= 0) && exchange.Gives.All(each => each.Quantity > 0) && exchange.Kamas >= 0, $"{exchange.Id}"));
    }

    /// <summary>One thing is bought at each of the machines that stand somewhere, by somebody who has what it asks for.</summary>
    [Fact]
    public async Task Something_can_be_bought_at_every_machine_that_stands_somewhere()
    {
        if (MapTests.Client is not { } folder)
            return;
        const int account = 3, rich = 1_000_000_000;
        var elements = new WorldElements(folder);
        var machines = ExchangeMachine.All(folder);
        var standing = elements.Worlds().SelectMany(world => elements.Of(world).Values.Where(each => each.Kind == ElementKind.ExchangeMachine && Scenery.IsShown(each) && each.Usable)
            .Select(each => (World: world, Element: each, Machine: machines.GetValueOrDefault(int.Parse(each.Parameter))))).Where(each => each.Machine is not null).DistinctBy(each => each.Machine!.Id)
            .Where(each => !each.Machine!.Exchanges.Values.All(offer => offer.When.Contains("beta.mode") || offer.When.Contains("GetNationId()"))).ToList();   // of the trials and of the staff, and of the citizens
        Assert.True(standing.Count > 60, $"only {standing.Count}");
        long id = _store.Add(new WakfuCharacter(0, account, "Selmaris", 8, [1, 2], new Place(Tavern, 72, -11, 0)) { IsNew = false, Experience = Experience.Of(230) })!.Id;
        _store.Storage.Items.Pay(account, rich);
        (FakeClient client, _) = await FakeClient.ArriveAsync(_server.Port, "one");
        using (client)
        {
            await client.SayAsync("CharacterSelectionRequest", Channel, new WireWriter().Long(id).LongText("Selmaris").ToArray());
            await client.WaitForAsync("EnterWorld");
            await client.SayAsync("PlayerLanguage", WorldChannel, "en"u8.ToArray());
            await client.WaitForAsync("ActorSpawnPhase");
            await client.WaitForAsync("ActorSpawnPhase");             // once it is all told
            WakfuConnection player = _server.Parts.Population.Everybody().Single(each => each.Character?.Id == id);
            List<string> dead = [];
            foreach (var (world, element, machine) in standing)
            {
                // Those that ask for a rank, a quest or a nation have their own tests; here only what anybody could have.
                if (machine!.Exchanges.Values.Where(each => _server.Parts.Quests.QuestionsOf(player)!.Holds(each.When) && each.Gives.Count > 0).MinBy(each => each.Wants.Sum(want => want.Quantity)) is not { } offer)
                {
                    dead.Add($"{machine.Id} asks for {machine.Exchanges.Values.First().When}");
                    continue;
                }
                player.Character = player.Character! with { Place = new Place(world, element.X, element.Y, element.Altitude) };
                foreach (OwnedItem old in player.Belongings!.Bags.SelectMany(bag => player.Belongings.In(bag.Uid)).ToList())
                    player.Belongings.Remove(old.Uid);
                foreach (var (kind, quantity) in offer.Wants.Where(each => each.Quantity > 0))
                    player.Belongings.Add(kind, quantity, out _);
                _store.Storage.Items.PayOrbs(id, offer.Orbs);
                int[] had = [.. offer.Gives.Select(each => player.Belongings.Count(each.Item))];
                bool Got() => offer.Gives.Zip(had).All(each => player.Belongings.Count(each.First.Item) > each.Second);
                await client.SayAsync("MachineExchangeRequest", WorldChannel, new WireWriter().Int(machine.Id).Long(element.Id).Int(offer.Id).Short(1).Long(id).ToArray());
                for (int wait = 0; wait < 50 && !Got(); wait++)
                    await Task.Delay(10);
                if (!Got())
                    dead.Add($"{machine.Id} in {world} at {element.X},{element.Y} does not give {string.Join(',', offer.Gives.Select(each => each.Item))} for {string.Join(',', offer.Wants)} [{offer.When}] {offer.Kamas}");
            }
            Assert.True(dead.Count == 0, string.Join("\n", dead));
        }
    }

    /// <summary>What machines ask of the guild, of the troupe, of the fights between players and of the wardrobe; each used to be answered no.</summary>
    [Fact]
    public async Task Machines_ask_about_guild_troupe_merit_and_cosmetics()
    {
        if (MapTests.Client is null)
            return;
        const long guildMachine = 27024;
        const int guildCroupier = 83, forStandard = 1681, standard = 13409, standards = 23, notLearnt = 24, finisher = 21951, second = 4_000, account = 5;
        long id = _store.Add(new WakfuCharacter(0, account, "Selmaris", 8, [1, 2], new Place(Tavern, 72, -11, 0)) { IsNew = false, Experience = Experience.Of(70) })!.Id;
        _store.Storage.Guilds.Save(new Guild(1, "The Loose Cogs", 7)
        {
            Ranks = [new GuildRankSheet(1_001, "Best", 0, 0), new GuildRankSheet(1_002, "Worst", 0, 1)], Members = [new GuildMemberSheet(id, account, "Selmaris", 1_001, 0, 0, 8, false)],
            Bonuses = [new GuildBonusSheet(standards, 1, 1), new GuildBonusSheet(notLearnt, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), 0)],
        });
        _store.Storage.Pacts.Save(new MeritRecord(id) { Merit = second, Name = "Selmaris" });
        _store.Storage.Looks.Learn(account, Lesson.Cosmetic + (int)CosmeticKind.Finisher, finisher);
        await using var server = new WakfuServer(new WakfuSettings { Port = 0 }, new FakeAccounts(), _store.Storage, _ => { });          // the guilds are read as it begins
        server.UseClient(MapTests.Client);
        server.Start();
        (FakeClient client, _) = await FakeClient.ArriveAsync(server.Port, "other");
        using (client)
        {
            await client.SayAsync("CharacterSelectionRequest", Channel, new WireWriter().Long(id).LongText("Selmaris").ToArray());
            await client.WaitForAsync("EnterWorld");
            await client.SayAsync("PlayerLanguage", WorldChannel, "en"u8.ToArray());
            WireReader troupe = await client.WaitForAsync("Company");
            Assert.Equal(3 * 70, new WireReader(troupe.Rest()[^5..]).Int());                 // three for each level: the second rank begins at 181

            await client.SayAsync("MachineExchangeRequest", WorldChannel, new WireWriter().Int(guildCroupier).Long(guildMachine).Int(forStandard).Short(1).Long(id).ToArray());
            await client.WaitForAsync("InventoryChanges");
            Assert.Contains(_store.Storage.Items.Of(id), item => item.Kind == standard);

            // The rewards of the rank come in a window of the client, with no machine about: this one is for the second rank, and the other for the third.
            const int rankRewards = 150, forSecond = 3691, forThird = 3692, pads = 19545, title = 19540;
            _store.Storage.Items.Pay(account, 2_000);
            foreach (int exchange in new[] { forThird, forSecond })
                await client.SayAsync("MachineExchangeRequest", WorldChannel, new WireWriter().Int(rankRewards).Long(-1).Int(exchange).Short(1).Long(id).ToArray());
            await client.WaitForAsync("InventoryChanges");
            Assert.Equal((true, false), (_store.Storage.Items.Of(id).Any(item => item.Kind == pads), _store.Storage.Items.Of(id).Any(item => item.Kind == title)));
            Assert.Equal(1_000, _store.Storage.Items.Kamas(account));

            var asked = server.Parts.Quests.QuestionsOf(server.Parts.Population.Everybody().Single(each => each.Character?.Id == id))!;
            Assert.All(["HasGuildBonus(23)", "GetCompanyRank() >= 2", "GetCompanyRank() < 3", "HasPvpRank(1)", "HasPvpRank(2)", "HasCosmeticId(21951)"], when => Assert.True(asked.Holds(when), when));
            Assert.All(["HasGuildBonus(24)", "HasGuildBonus(40)", "HasPvpRank(3)", "HasCosmeticId(21952)"], when => Assert.False(asked.Holds(when), when));
        }
    }

    [Fact]
    public async Task Machines_change_things_seats_are_taken_and_items_break()
    {
        if (MapTests.Client is not { } folder)
            return;
        Item breaks = new ItemBook(folder).Items.Values.First(item => item is { BreaksInto: Item.Shard, Worth: > 2 });
        long id = _store.Add(new WakfuCharacter(0, FakeAccounts.Staff.Length, "Belnador", 8, [1, 2], new Place(Tavern, -1, -4, 2)) { IsNew = false })!.Id;
        (FakeClient client, _) = await FakeClient.ArriveAsync(_server.Port, FakeAccounts.Staff);
        using (client)
        {
            await client.SayAsync("CharacterSelectionRequest", Channel, new WireWriter().Long(id).LongText("Belnador").ToArray());
            await client.WaitForAsync("EnterWorld");
            await client.SayAsync("PlayerLanguage", WorldChannel, "en"u8.ToArray());

            await GiveAsync(Token);
            await client.SayAsync("MachineExchangeRequest", WorldChannel, new WireWriter().Int(Croupier).Long(Machine).Int(Seeds).Short(1).Long(id).ToArray());
            await client.WaitForItemAsync();                     // the token goes
            await client.WaitForAsync("InventoryChanges");       // and the seeds come

            await client.SayAsync("ElementActionRequest", WorldChannel, new WireWriter().Long(Stool).Short(Sits).ToArray());
            Assert.Equal(Stool, (await client.WaitForAsync("ElementChanges")).Long());
            WireReader sits = await client.WaitForAsync("SitsDown");
            Assert.Equal((1, Sitting, Stool, id), ((int)sits.Byte(), sits.Short(), sits.Long(), sits.Long()));
            await client.SayAsync("OccupationEndRequest", WorldChannel, new WireWriter().Byte(GetsUpSlowly).Short(Sitting).ToArray());
            WireReader up = await client.WaitForAsync("GetsUp");
            Assert.Equal((GetsUpSlowly, Sitting, id), ((byte)up.Byte(), up.Short(), up.Long()));

            const int farmer = 64;
            await client.SayAsync("ArtisansRequest", WorldChannel, Farmers());
            Assert.Equal((0, 0), await PageAsync());             // nobody is in the book
            await client.SayAsync("ArtisanRequest", WorldChannel, new WireWriter().Long(id).Bool(true).ToArray());
            await client.SayAsync("ArtisanRulesRequest", WorldChannel, new WireWriter().Long(id).Int(farmer).Byte(3).Int(0).Bool(true).ToArray());
            await client.SayAsync("ArtisansRequest", WorldChannel, Farmers());
            Assert.Equal((1, 1), await PageAsync());

            static byte[] Farmers() => new WireWriter().Int(farmer).Short(0).Int(0).Int(0).Bool(false).ToArray();

            async Task<(int, int)> PageAsync()
            {
                WireReader page = await client.WaitForAsync("Artisans");
                page.Int();
                return (page.Int(), page.Int());
            }

            long uid = await GiveAsync(breaks.Id);
            await client.SayAsync("RecycleRequest", WorldChannel, new WireWriter().Short(1).Long(uid).ToArray());
            WireReader broken = await client.WaitForAsync("ItemsRecycled");
            double expected = breaks.Worth * (breaks.MostSockets > 0 ? 1.2 : 1);
            Assert.InRange(broken.Int(), (int)expected, (int)expected + 1);
            Assert.Equal(1, broken.Int());
        }

        async Task<long> GiveAsync(int item)
        {
            await client.SayAsync("VicinityChatRequest", WorldChannel, new WireWriter().Text($".item {item} 1").ToArray());
            WireReader got = await client.WaitForItemAsync();
            got.Bool();
            return got.Long();
        }
    }
}
