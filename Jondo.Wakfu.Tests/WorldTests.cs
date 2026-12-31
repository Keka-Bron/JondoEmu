using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Protocol.Wire;
using Jondo.Wakfu.Server;
using Jondo.Wakfu.Server.Shop;
using Jondo.Wakfu.Server.Characters;
using Jondo.Wakfu.Server.World;

namespace Jondo.Wakfu.Tests;

/// <summary>Being in a world: who sees whom, and walking.</summary>
public sealed class WorldTests : IAsyncLifetime
{
    private const byte Channel = 2, WorldChannel = 3;
    private const byte East = 0, South = 2;

    private readonly CharacterStore _store = new();
    private ShopWallet _shop = null!;
    private WakfuServer _server = null!;

    public Task InitializeAsync()
    {
        _shop = new ShopWallet(_store.Connection, simulateReloads: true);
        _server = new WakfuServer(new WakfuSettings { Port = 0, PreviewShop = true, Store = _shop }, new FakeAccounts(), _store.Storage, _ => { });
        _server.Start();
        return Task.CompletedTask;
    }

    public async Task DisposeAsync()
    {
        await _server.DisposeAsync();
        _store.Dispose();
    }

    [Fact]
    public async Task A_seed_is_announced_once_paid_and_again_on_the_other_character()
    {
        await _server.DisposeAsync();
        _shop = new ShopWallet(_store.Connection, ascension: true);
        _server = new WakfuServer(new WakfuSettings { Port = 0, PreviewShop = true, Store = _shop }, new FakeAccounts(), _store.Storage, _ => { });
        _server.Start();
        var first = Keep(3, "Belnador");
        var second = Keep(3, "Toralin");
        _shop.Credit(3, 12000);
        using (var player = await EnterAsync("one", second))
        {
            await player.SayAsync("HaapiApiKeyRequest", WorldChannel, []);
            string key = (await player.WaitForAsync("CatalogSession")).LongText();
            var order = new ShopRequest(key, "ascension", Guid.NewGuid().ToString("N"));
            Assert.Equal(new ShopReply(true, 2000), _shop.Exchange(order));
            await player.WaitForAsync("VicinityChat");
            Assert.Equal(new ShopReply(true, 2000), _shop.Exchange(order));
            Assert.Equal((1L, 2000L), _shop.Stock(3));
            Assert.Equal((0L, 0L), _shop.Stock(5));
            await player.SayAsync("LeaveWorldRequest", WorldChannel, [0]);
            await player.WaitForAsync("CharacterList");
            Assert.Equal(2000, _shop.Exchange(new(key))?.Amount);
            Assert.Null(_shop.Exchange(order));
            Assert.False(_shop.ClaimSeed(5, (1L << 44) + 1));
        }
        using var other = await EnterAsync("one", first);
        await other.WaitForAsync("VicinityChat");
        string gift = "S" + ((1L << 44) + 1);
        await other.SayAsync("GiftTakeRequest", WorldChannel, new WireWriter().Short(gift.Length).Raw(System.Text.Encoding.ASCII.GetBytes(gift)).Byte(1).ToArray());
        await other.WaitForAsync("VicinityChat");
        Assert.True((await other.WaitForAsync("GiftTaken")).Bool());
        Assert.False(_shop.ClaimSeed(3, (1L << 44) + 1));
        await other.SayAsync("VicinityChatRequest", WorldChannel, new WireWriter().Text(".ogrines").ToArray());
        await other.WaitForAsync("VicinityChat");
        Assert.Equal((1L, 2000L), _shop.Stock(3));
    }

    [Fact]
    public async Task Shop_session_precedes_character_selection_but_delivery_requires_a_character()
    {
        WakfuCharacter hero = Keep(3, "Belnador");
        var (connection, _) = await FakeClient.ArriveAsync(_server.Port, "one");
        using var player = connection;
        await player.SayAsync("HaapiApiKeyRequest", Channel, []);
        string key = (await player.WaitForAsync("CatalogSession")).LongText();
        var claim = new ShopRequest(key, "pets0", Guid.NewGuid().ToString("N"));
        Assert.Null(_shop.Exchange(claim));
        await player.SayAsync("CharacterSelectionRequest", Channel, new WireWriter().Long(hero.Id).LongText(hero.Name).ToArray());
        await player.WaitForAsync("EnterWorld");
        await player.SayAsync("PlayerLanguage", WorldChannel, "fr"u8.ToArray());
        await player.WaitForAsync("ActorSpawnPhase");
        await player.WaitForAsync("ActorSpawnPhase");             // once it is all told
        Assert.Equal(new ShopReply(true, 0), _shop.Exchange(claim));
        Assert.Empty(_store.Storage.Prizes.Of(hero.Id));
        Assert.Single(_shop.GiftsOf(_server.Parts.Population.Everybody().Single()));
    }

    [Fact]
    public async Task Language_after_an_order_does_not_repeat_the_world_arrival()
    {
        using var player = await EnterAsync("one", Keep(3, "Belnador"));
        await player.WaitForAsync("ActorSpawnPhase"); // End of the initial spawn
        await player.SayAsync("PlayerLanguage", WorldChannel, "fr"u8.ToArray());
        await player.SayAsync("HaapiApiKeyRequest", Channel, []);
        var reply = await player.WaitForAnyAsync("ActorSpawnPhase", "CatalogSession");
        Assert.True(ShopRequest.ValidKey(reply.LongText()));
    }

    [Fact]
    public async Task Staff_mode_blocks_invitations_until_disabled_and_ignores_invalid_values()
    {
        WakfuCharacter one = Keep(3, "Belnador"), boss = Keep(FakeAccounts.Staff.Length, "Toralin");
        using (FakeClient before = await EnterAsync(FakeAccounts.Staff, boss))
        {
            await before.SayAsync("VicinityChatRequest", WorldChannel, new WireWriter().Text(".moderation").ToArray());
            await before.WaitForAsync("VicinityChat");       // its panel works from the next time it connects
        }

        using FakeClient player = await EnterAsync("one", one), chief = await EnterAsync(FakeAccounts.Staff, boss);
        await player.WaitForAsync("ActorSpawn");
        byte[] Mode(byte value) => new WireWriter().Short(180).Short(1).Byte(value).ToArray();
        byte[] Ask(string name) => new WireWriter().Byte(1).Long(0).Long(0).Byte(0).ShortText(name).ToArray();
        await chief.SayAsync("ModeratorRequest", Channel, Mode(1));
        foreach (var viewer in new[] { player, chief })
        {
            var outfit = await viewer.WaitForAsync("OutfitSeen");
            Assert.Equal(boss.Id, outfit.Long());
            outfit.Raw(12);
            Assert.Equal(27345, outfit.Int());
            Assert.True(outfit.Bool());
        }
        await chief.WaitForAsync("VicinityChat");
        await chief.SayAsync("ModeratorRequest", Channel, Mode(2));
        await chief.SayAsync("ModeratorRequest", Channel, new WireWriter().Short(1).Short(0).ToArray());
        await chief.WaitForAsync("ModeratorResult");
        await player.SayAsync("PartyInviteRequest", WorldChannel, Ask(boss.Name));
        var error = await player.WaitForAsync("PartyError");
        Assert.Equal(PartyUpdate.Party, error.Byte());
        Assert.Equal(PartyError.Refused, error.Int());
        await chief.SayAsync("ModeratorRequest", Channel, Mode(0));
        await chief.WaitForAsync("VicinityChat");
        await player.SayAsync("PartyInviteRequest", WorldChannel, Ask(boss.Name));
        await chief.WaitForAsync("PartyInvitation");
    }

    [Fact]
    public async Task Only_staff_can_credit_and_the_shop_delivers_once_per_receipt()
    {
        WakfuCharacter one = Keep(3, "Belnador"), boss = Keep(FakeAccounts.Staff.Length, "Toralin");
        using FakeClient player = await EnterAsync("one", one), chief = await EnterAsync(FakeAccounts.Staff, boss);
        await player.WaitForAsync("ActorSpawn");             // before that the other does not hear it
        await player.SayAsync("VicinityChatRequest", WorldChannel, new WireWriter().Text(".ogrines 5000").ToArray());
        await player.WaitForAsync("VicinityChat");
        await chief.WaitForAsync("VicinityChat");            // not of the staff, so it has only been said aloud
        await player.SayAsync("HaapiApiKeyRequest", WorldChannel, []);
        string key = (await player.WaitForAsync("CatalogSession")).LongText();
        Assert.True(ShopRequest.ValidKey(key));
        Assert.Null(_shop.Exchange(new("jondo-catalog-preview")));
        Assert.Equal(new ShopReply(true, 0), _shop.Exchange(new(key)));
        var purchase = new ShopRequest(key, "storage4", Guid.NewGuid().ToString("N"));
        Assert.Equal(new ShopReply(false, 0), _shop.Exchange(purchase));
        await chief.SayAsync("VicinityChatRequest", WorldChannel, new WireWriter().Text(".ogrines 700 Belnador").ToArray());
        await chief.WaitForAsync("VicinityChat");
        Assert.Equal(new ShopReply(true, 700), _shop.Exchange(new(key)));
        Assert.Equal(new ShopReply(true, 200), _shop.Exchange(purchase));
        Assert.Equal(new ShopReply(true, 200), _shop.Exchange(purchase));
        Assert.Equal(new ShopReply(false, 200), _shop.Exchange(purchase with { Offer = "pets0" }));
        Assert.Equal(new ShopReply(false, 200), _shop.Exchange(purchase with { Offer = "packs0" }));
        Assert.Equal(new ShopReply(true, 200), _shop.Exchange(new(key, "pets0", Guid.NewGuid().ToString("N"))));
        Assert.Equal(new ShopReply(false, 200), _shop.Exchange(new(key, "pets0", Guid.NewGuid().ToString("N"))));
        WakfuConnection Side(long who) => _server.Parts.Population.Everybody().Single(each => each.Character?.Id == who);
        Assert.Equal(2, _shop.GiftsOf(Side(one.Id)).Sum(each => each.Things.Count));
        Assert.Empty(_shop.GiftsOf(Side(boss.Id)));
    }

    [Fact]
    public async Task Two_players_see_each_other_come_walk_and_go()
    {
        WakfuCharacter one = Keep(3, "Belnador"), two = Keep(5, "Toralin");
        using FakeClient first = await EnterAsync("one", one);
        FakeClient second = await EnterAsync("other", two);
        Assert.Equal(two.Id, await SpawnedAsync(first));
        Assert.Equal(one.Id, await SpawnedAsync(second));

        await second.SayAsync("WalkRequest", WorldChannel, Walk(two.Place, (South, 0), (East, 2)));
        WireReader walk = await first.WaitForAsync("ActorWalk");
        Assert.Equal(two.Id, walk.Long());
        Assert.Equal((two.Place.X, two.Place.Y), (walk.Int(), walk.Int()));
        Place reached = two.Place with { X = two.Place.X + 2, Altitude = (short)(two.Place.Altitude + 2) };
        Assert.Equal(reached, _store.Of(5).Single().Place);
        Assert.Equal(East, _store.Of(5).Single().Direction);

        second.Dispose();
        WireReader gone = await first.WaitForAsync("ActorDespawn");
        gone.Raw(2);
        Assert.Equal((1, 0, two.Id), (gone.Byte(), gone.Byte(), gone.Long()));
    }

    [Fact]
    public async Task A_walk_from_somewhere_else_is_undone()
    {
        WakfuCharacter one = Keep(3, "Belnador");
        using FakeClient client = await EnterAsync("one", one);
        await client.SayAsync("WalkRequest", WorldChannel, Walk(one.Place with { X = one.Place.X + 30 }, (East, 0)));
        WireReader back = await client.WaitForAsync("ActorTeleport");
        Assert.Equal((one.Id, one.Place.X, one.Place.Y), (back.Long(), back.Int(), back.Int()));
        Assert.Equal(one.Place, _store.Of(3).Single().Place);
    }

    [Fact]
    public async Task Another_walk_may_start_midway()
    {
        WakfuCharacter one = Keep(3, "Belnador");
        using FakeClient client = await EnterAsync("one", one);
        await client.SayAsync("WalkRequest", WorldChannel, Walk(one.Place, (South, 0), (South, 0), (South, 0)));
        Place midway = one.Place with { X = one.Place.X + 1, Y = one.Place.Y + 1 };
        await client.SayAsync("WalkRequest", WorldChannel, Walk(midway, (East, 0)));
        await client.SayAsync("WalkRequest", WorldChannel, Walk(one.Place, (East, 0)));
        await client.WaitForAsync("ActorTeleport");
        Assert.Equal(midway with { X = midway.X + 1, Y = midway.Y - 1 }, _store.Of(3).Single().Place);
    }

    [Fact]
    public async Task Words_reach_those_near_and_a_whisper_only_the_two()
    {
        WakfuCharacter one = Keep(3, "Belnador"), two = Keep(5, "Toralin");
        using FakeClient first = await EnterAsync("one", one);
        using FakeClient second = await EnterAsync("other", two);
        await second.WaitForAsync("ActorSpawnPhase");       // the end of it: only then it is seen by the others

        await first.SayAsync("SpokenLanguagesRequest", WorldChannel, [4, 2]);
        await first.SayAsync("VicinityChatRequest", WorldChannel, new WireWriter().Text(" Hola ").ToArray());
        foreach (FakeClient listener in new[] { first, second })
        {
            WireReader line = await listener.WaitForAsync("VicinityChat");
            Assert.Equal(("Belnador", (byte)4, (byte)2, 3L), (line.ShortText(), line.Byte(), line.Byte(), line.Long()));
            Assert.False(line.Bool());
            Assert.Equal("Hola", line.Text());
        }

        await second.SayAsync("PrivateChatRequest", WorldChannel, new WireWriter().ShortText("belnador").Text("Eh").ToArray());
        foreach (FakeClient listener in new[] { first, second })
        {
            WireReader line = await listener.WaitForAsync("PrivateChat");
            Assert.Equal(("Belnador", 3L, "Toralin"), (line.ShortText(), line.Long(), line.ShortText()));
        }

        await second.SayAsync("PrivateChatRequest", WorldChannel, new WireWriter().ShortText("Nobody").Text("Eh").ToArray());
        Assert.Equal((1, "Nobody"), await NotFoundAsync(second));

        static async Task<(int, string)> NotFoundAsync(FakeClient client)
        {
            WireReader answer = await client.WaitForAsync("WhoIsResult");
            return (answer.Byte(), answer.ShortText());
        }
    }

    [Fact]
    public void The_preview_and_staff_rights_are_opt_in()
    {
        foreach (bool enabled in new[] { false, true })
        {
            var account = new WorldAccount(1, "one", "one", 0) { Staff = enabled };
            var wire = new WireReader(SerialParts.Unpack(account.ToBytes())[0]);
            wire.Raw(33);
            Assert.Equal(0, wire.Int());
            Assert.Equal(enabled ? 1 : 0, wire.Int());
            Assert.Equal(0, wire.Long());
            var config = new WireWriter();
            new SystemConfiguration(5) { PreviewShop = enabled }.Write(config);
            var options = new WireReader(new WireReader(config.ToArray()).Block());
            Assert.True(options.Int() > 0);
            Assert.Equal(15, options.Short());
            Assert.Equal(enabled ? "true" : "false", options.LongText());
        }
    }

    [Fact]
    public void The_client_is_told_how_many_heroes_each_player_may_have()
    {
        var config = new WireWriter();
        new SystemConfiguration(5) { Heroes = new WakfuRules { HeroesTogether = 9 }.Sound().HeroesTogether }.Write(config);
        var options = new WireReader(new WireReader(config.ToArray()).Block());
        Dictionary<int, string> told = Enumerable.Range(0, options.Int()).Select(_ => ((int)options.Short(), options.LongText())).ToDictionary();
        Assert.Equal(("5", "5", "5", "5"), (told[16], told[621], told[622], told[623]));
    }

    [Fact]
    public async Task Staff_panel_queries_and_temporary_moderator_appearance_are_authorized_on_the_server()
    {
        WakfuCharacter one = Keep(3, "Belnador"), boss = Keep(FakeAccounts.Staff.Length, "Toralin");
        using FakeClient player = await EnterAsync("one", one);

        // The client's own tools for the staff show the number of everything: nobody has them until asking for them, and then for one time.
        byte[] moderation = new WireWriter().Text(".moderation").ToArray();
        static bool HasTools(FakeClient client)
        {
            var login = new WireReader(client.Welcome);
            Assert.Equal(0, login.Byte());
            var account = new WireReader(SerialParts.Unpack(login.Raw(login.Short()))[0]);
            account.Raw(37);
            return account.Int() != 0;
        }

        async Task VisitAsync(bool tools, int times)
        {
            using FakeClient visit = await EnterAsync(FakeAccounts.Staff, boss);
            Assert.Equal(tools, HasTools(visit));
            for (; times > 0; times--)
            {
                await visit.SayAsync("VicinityChatRequest", WorldChannel, moderation);
                await visit.WaitForAsync("VicinityChat");
            }
        }

        await VisitAsync(tools: false, times: 2);            // on, and off again
        await VisitAsync(tools: false, times: 1);
        await VisitAsync(tools: true, times: 1);
        await VisitAsync(tools: false, times: 1);
        using FakeClient chief = await EnterAsync(FakeAccounts.Staff, boss);
        Assert.True(HasTools(chief));
        Assert.False(HasTools(player));
        await player.WaitForAsync("ActorSpawn");
        byte[] search = new WireWriter().Short(393).Short(12).Byte(0).Byte(0).Text(one.Name).ToArray();
        await player.SayAsync("ModeratorRequest", Channel, search);
        var forged = new WireWriter().Int(1_000_138).Long(one.Id).Bool(true).ToArray();
        await player.SayAsync("PresetUseRequest", WorldChannel, forged);
        var refusal = await player.WaitForAnyAsync("PresetInUse", "ModeratorResult");
        Assert.Equal(16, refusal.Left);
        Assert.NotEqual(0, refusal.Int());
        Assert.Equal(1_000_138, refusal.Int());
        await chief.SayAsync("ModeratorRequest", Channel, search);
        var page = await chief.WaitForAsync("ModeratorResult");
        Assert.Equal(393, page.Short());
        Assert.Equal(page.Short(), page.Left);
        Assert.Equal(1, page.Short());
        Assert.Equal(0, page.Short());
        Assert.Equal(0, page.Byte());
        var info = new ProtoReader(page.Raw(page.Short()));
        Assert.Equal(one.Name, info.Text(1));
        Assert.Equal(one.Id, info.Number(3));

        // Its button to go to the player it shows, with the name and nothing else.
        byte[] join = new WireWriter().Short(190).Short(4 + one.Name.Length).Short(196).Text(one.Name).ToArray();
        byte[] back = new WireWriter().Short(190).Short(4 + boss.Name.Length).Short(196).Text(boss.Name).ToArray();
        await player.SayAsync("ModeratorRequest", Channel, back);
        await chief.SayAsync("ModeratorRequest", Channel, join);
        foreach (var viewer in new[] { chief, player })
            Assert.Equal(boss.Id, (await viewer.WaitForAsync("ActorTeleport")).Long());
        foreach (bool active in new[] { true, false })
        {
            if (active)
            {
                await chief.SayAsync("PresetUseRequest", WorldChannel, new WireWriter().Int(1_000_138).Long(boss.Id).Bool(true).ToArray());
                Assert.Equal(0, (await chief.WaitForAsync("PresetInUse")).Int());
            }
            else
                await chief.SayAsync("VicinityChatRequest", WorldChannel, new WireWriter().Text(".lion").ToArray());
            foreach (var viewer in new[] { player, chief })
            {
                var seen = await viewer.WaitForAsync("OutfitSeen");
                Assert.Equal(boss.Id, seen.Long());
                seen.Raw(11);
                Assert.True(seen.Bool());
                Assert.Equal(active ? 27345 : 0, seen.Int());
                seen.Raw(9);
                Assert.Equal(active ? 138 : 0, seen.Short());
            }
        }
    }

    [Fact]
    public async Task Only_the_staff_goes_from_world_to_world_by_the_chat()
    {
        WakfuCharacter one = Keep(3, "Belnador"), boss = Keep(FakeAccounts.Staff.Length, "Toralin");
        using FakeClient player = await EnterAsync("one", one), chief = await EnterAsync(FakeAccounts.Staff, boss);
        await player.WaitForAsync("ActorSpawn");

        await player.SayAsync("VicinityChatRequest", WorldChannel, new WireWriter().Text(".goto 235").ToArray());
        WireReader said = await player.WaitForAsync("VicinityChat");
        Assert.Equal("Belnador", said.ShortText());

        await chief.SayAsync("VicinityChatRequest", WorldChannel, new WireWriter().Text(".goto 1000000").ToArray());
        await chief.WaitForAsync("VicinityChat");
        if (MapTests.Client is not { } client)
            return;
        _server.UseClient(client);
        await chief.SayAsync("VicinityChatRequest", WorldChannel, new WireWriter().Text(".goto 235").ToArray());
        await chief.WaitForAsync("EnterWorld");
        await player.WaitForAsync("ActorDespawn");
        Place reached = _store.Of(FakeAccounts.Staff.Length).Single().Place;
        Assert.Equal(235, reached.World);
        Assert.True(new WorldMaps(client).CanStand(reached));
    }

    [Fact]
    public async Task Simulated_reload_and_stone_purchase_are_atomic_and_bound_to_their_owners()
    {
        WakfuCharacter a = Keep(3, "Belnador"), b = Keep(5, "Toralin");
        using var seller = await EnterAsync("one", a);
        using var buyer = await EnterAsync("other", b);
        async Task<string> Key(FakeClient who)
        {
            await who.SayAsync("HaapiApiKeyRequest", Channel, []);
            return (await who.WaitForAsync("CatalogSession")).LongText();
        }
        var first = await Key(seller);
        var second = await Key(buyer);
        var reload = new ShopRequest(first, "og1", Guid.NewGuid().ToString("N"));
        Assert.Equal(new ShopReply(true, 6000), _shop.Exchange(reload));
        Assert.Equal(new ShopReply(true, 6000), _shop.Exchange(reload));
        Assert.Equal(new ShopReply(true, 3000), _shop.Exchange(new(first, "og6", Guid.NewGuid().ToString("N"))));
        Assert.Equal(new ShopReply(true, 3000), _shop.Exchange(reload));
        ShopReply? Action(string key, string op, long price = 0) => _shop.Exchange(new(key, Stone: new(op, 1, price)));
        Assert.False(Action(second, "Sell", 500)!.Success);
        Assert.True(Action(first, "Sell", 500)!.Success);
        var mine = _shop.Exchange(new(first, Stone: new("List", Listed: true)));
        Assert.Contains("\"account_id\":3", mine!.Payload);
        Assert.DoesNotContain("\"account_id\":3", Action(second, "ListBids")!.Payload);
        Assert.False(Action(second, "Cancel")!.Success);
        Assert.True(Action(first, "Cancel")!.Success);
        Assert.True(Action(first, "Sell", 750)!.Success);
        Assert.Contains("750", Action(second, "ListBids")!.Payload);
        Assert.Equal("[]", Action(first, "ListBids")!.Payload);
        async Task Buy(FakeClient who, long price, bool success)
        {
            await who.SayAsync("StonePurchase", WorldChannel, new WireWriter().Long(1).Long(price).ToArray());
            var reply = await who.WaitForAsync("StonePurchased");
            Assert.Equal(1, reply.Long());
            Assert.Equal(success ? 5 : 0, reply.Byte());
            Assert.Equal(success, reply.Bool());
        }
        await Buy(seller, 750, false);
        await Buy(buyer, 500, false);
        long before = _store.Storage.Items.Kamas(5);
        long sellerBefore = _store.Storage.Items.Kamas(3);
        if (before < 750) await Buy(buyer, 750, false);
        _store.Storage.Items.Pay(5, 800);
        await Buy(buyer, 750, true);
        await Buy(buyer, 750, false);
        Assert.Equal(before + 50, _store.Storage.Items.Kamas(5));
        Assert.Equal(sellerBefore + 750, _store.Storage.Items.Kamas(3));
        Assert.Equal(3000, _shop.Exchange(new(second))!.Amount);
        Assert.Equal("[]", Action(second, "ListBids")!.Payload);
        Assert.Contains("750", Action(first, "GetRate")!.Payload);
    }

    [Fact]
    public async Task Pack_contents_and_account_upgrades_are_credited_once()
    {
        WakfuCharacter a = Keep(3, "Belnador");
        using var player = await EnterAsync("one", a);
        await player.SayAsync("HaapiApiKeyRequest", Channel, []);
        var key = (await player.WaitForAsync("CatalogSession")).LongText();
        ShopReply? Buy(string offer) => _shop.Exchange(new(key, offer, Guid.NewGuid().ToString("N")));
        Assert.Equal(47000, Buy("og4")!.Amount);
        Assert.Equal(36000, Buy("packs11")!.Amount);
        await player.WaitForAsync("GiftList");
        Assert.Equal(28, Assert.Single(_shop.GiftsOf(_server.Parts.Population.Everybody().Single())).Things.Select(each => each.Item).Distinct().Count());
        Assert.Equal(31500, Buy("packs10")!.Amount);
        Assert.Equal(28000, Buy("services4")!.Amount);
        Assert.Equal(24000, Buy("storage0")!.Amount);
        Assert.Equal(21800, Buy("boost0")!.Amount);
        Assert.Equal(1, _shop.Benefits(3).Slots);
        Assert.Equal(2, _shop.Benefits(3).Vault);
        Assert.True(_shop.Benefits(3).Until > DateTimeOffset.UtcNow.AddDays(36).ToUnixTimeMilliseconds());
    }

    private WakfuCharacter Keep(long account, string name) =>
        _store.Add(new WakfuCharacter(0, account, name, 1, [8, 1], new WakfuSettings().Start))!;

    private static byte[] Walk(Place from, params (byte Direction, int Rise)[] steps)
    {
        var writer = new WireWriter().Int(1);
        new WalkPath(from.X, from.Y, from.Altitude, [.. steps.Select(step => new Step(step.Direction, (sbyte)step.Rise))])
            .Write(writer);
        return writer.ToArray();
    }

    private static async Task<long> SpawnedAsync(FakeClient client)
    {
        WireReader spawn = await client.WaitForAsync("ActorSpawn");
        Assert.False(spawn.Bool());
        Assert.Equal((1, ActorKind.Player), (spawn.Byte(), spawn.Byte()));
        return spawn.Long();
    }

    private async Task<FakeClient> EnterAsync(string login, WakfuCharacter character)
    {
        (FakeClient client, _) = await FakeClient.ArriveAsync(_server.Port, login);
        await client.SayAsync("CharacterSelectionRequest", Channel,
            new WireWriter().Long(character.Id).LongText(character.Name).ToArray());
        await client.WaitForAsync("EnterWorld");
        await client.SayAsync("PlayerLanguage", WorldChannel, "es"u8.ToArray());
        await client.WaitForAsync("ActorSpawnPhase");
        return client;
    }
}
