using System.Buffers.Binary;
using System.Text;
using System.Text.Json;
using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Protocol.Wire;
using Jondo.Wakfu.Server;
using Jondo.Wakfu.Server.Characters;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.Items;
using Jondo.Wakfu.Server.Quests;
using Jondo.Wakfu.Server.Shop;
using Jondo.Wakfu.Server.Trade;
using Jondo.Wakfu.Server.World;

namespace Jondo.Wakfu.Tests;

/// <summary>What a player asked about all at once: a fog that did nothing, the shop, the windows of a fight and an empty market.</summary>
public sealed class SevenQuestionsTests : IAsyncLifetime
{
    private const byte Channel = 2, WorldChannel = 3;
    private readonly CharacterStore _store = new();
    private readonly LaterClock _clock = new();
    private volatile WakfuRules _rules = new();
    private WakfuServer _server = null!;

    public Task InitializeAsync()
    {
        _server = new WakfuServer(new WakfuSettings { Port = 0, Rules = () => _rules }, new FakeAccounts(), _store.Storage, _ => { }, _clock);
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

    private async Task<FakeClient> EnterAsync(string login, string name, Place place, string language = "en", byte sex = 0, int level = 1, Action<long>? before = null)
    {
        byte[] looks = new ProtoWriter().Number(12, sex).ToArray();
        long id = _store.Add(new WakfuCharacter(0, login.Length, name, 8, looks, place) { IsNew = false, Experience = Experience.Of(level) })!.Id;
        before?.Invoke(id);
        (FakeClient client, _) = await FakeClient.ArriveAsync(_server.Port, login);
        await client.SayAsync("CharacterSelectionRequest", Channel, new WireWriter().Long(id).LongText(name).ToArray());
        await client.WaitForAsync("EnterWorld");
        await client.SayAsync("PlayerLanguage", WorldChannel, Encoding.UTF8.GetBytes(language));
        await client.WaitForAsync("ActorSpawnPhase");
        return client;
    }

    private long IdOf(string name) => _server.Parts.Population.Named(name)!.Character!.Id;

    /// <summary>What the server itself says, up to when it answers a word said aloud.</summary>
    private static async Task<List<string>> HeardAsync(FakeClient client)
    {
        const string word = "that is all";
        await client.SayAsync("VicinityChatRequest", WorldChannel, new WireWriter().Text(word).ToArray());
        List<string> all = [];
        while (true)
        {
            string said = Encoding.UTF8.GetString((await client.WaitForAsync("VicinityChat")).Rest());
            if (said.Contains(word))
                return all;
            all.Add(said);
        }
    }

    /// <summary>The fog of Zinit Beach has two exits, and both are left out of the menu of its client before the quest of the temple of Astrub is done.</summary>
    [Theory]
    [InlineData("en", "Traverse Fog: it stays closed until you have finished the quest \"Dark Rooms\".")]
    [InlineData("fr", "Dark Rooms", false)]
    public async Task Whoever_comes_up_to_a_door_that_its_client_keeps_quiet_about_is_told_what_it_asks_for(string language, string words, bool same = true)
    {
        if (MapTests.Client is null)
            return;
        using FakeClient client = await EnterAsync("fogged", "Selmaris", new Place(986, -58, 1, 0), language);
        List<string> heard = await HeardAsync(client);
        if (same)
            Assert.Single(heard, each => each.EndsWith(words, StringComparison.Ordinal));
        else
        {
            Assert.DoesNotContain(heard, each => each.Contains(words));
            Assert.Single(heard, each => each.Contains("tant que vous n'avez pas terminé la quête"));
        }

        await _server.Parts.World.TravelAsync(_server.Parts.Population.Named("Selmaris")!, new Place(986, -59, 1, 0));
        await _server.Travels.TellOfDoorsAsync(_server.Parts.Population.Named("Selmaris")!);
        Assert.DoesNotContain(await HeardAsync(client), each => each.Contains("Traverse"));            // it is beside it still
    }

    [Fact]
    public async Task Whoever_has_done_the_quest_of_a_quiet_door_is_told_nothing_and_goes_through()
    {
        if (MapTests.Client is null)
            return;
        using FakeClient client = await EnterAsync("fogged", "Selmaris", new Place(986, -58, 1, 0), before: id =>
        {
            QuestLog log = _store.Storage.Quests.Of(id);
            log.Finished[2170] = 3;
            _store.Storage.Quests.Save(id, log);
        });
        Assert.DoesNotContain(await HeardAsync(client), each => each.Contains("Traverse Fog"));
        long who = IdOf("Selmaris");
        await client.SayAsync("TeleporterUseRequest", WorldChannel, new WireWriter().Long(25454).Int(2254).Bool(false).Int(0).ToArray());
        await client.WaitForAsync("EnterWorld");
        Assert.Equal(980, _store.Find(who)!.Place.World);
    }

    [Fact]
    public void The_others_have_the_level_of_a_character_in_its_sheet_and_not_only_when_it_is_lowered()
    {
        var who = new WakfuCharacter(7, 1, "Selmaris", 8, [1, 2], new Place(527, 0, 0, 0)) { Experience = Experience.Of(183) };
        byte[] sheet = WorldEntry.SheetOf(who).ForOthers();
        Assert.Equal(183, BinaryPrimitives.ReadInt16BigEndian(sheet.AsSpan()[^3..^1]));
        var fighter = new FighterSheet(7, ActorKind.Player, 1, 8, new Cell(1, 2, 3), 1, 527, 9) { Level = 183 };
        Assert.Equal(183, BinaryPrimitives.ReadInt16BigEndian(fighter.Pack().AsSpan(^2)));
        Assert.Equal(0, BinaryPrimitives.ReadInt16BigEndian((fighter with { Kind = ActorKind.Monster }).Pack().AsSpan(^2)));       // that says its own elsewhere
    }

    [Fact]
    public async Task The_sheet_of_a_fight_has_the_face_of_whoever_leads_and_of_who_it_was_against()
    {
        if (MapTests.Client is null)
            return;
        var place = new Place(527, 8, 53, 0);
        using FakeClient first = await EnterAsync("first", "Belnador", place, sex: 1), second = await EnterAsync("second", "Selmaris", place, sex: 0);
        await first.SayAsync("DuelRequest", WorldChannel, new WireWriter().Long(IdOf("Selmaris")).Int(8).Int(53).Short(0).Bool(false).Byte(1).ToArray());
        await second.WaitForAsync("DuelInvitation");
        await second.SayAsync("FightRequestAnswer", WorldChannel, new WireWriter().Long(IdOf("Belnador")).Bool(true).Bool(false).ToArray());
        await first.WaitForAsync("FightCreation");
        await second.SayAsync("FightGiveUpRequest", WorldChannel, []);
        WireReader told = await first.WaitForAsync("FightReport");
        told.Raw(3 * sizeof(int));
        var report = new ProtoReader(told.Rest());
        Dictionary<string, long> male = new[] { 5, 6 }.SelectMany(side => report.Messages(side)).SelectMany(team => team.Messages(2)).ToDictionary(who => who.Text(3)!, who => who.Number(5) ?? 0);
        Assert.Equal((0L, 1L), (male["Belnador"], male["Selmaris"]));
    }

    /// <summary>One for all: each reads the texts of the client again.</summary>
    private static readonly Lazy<ItemNames> Names = new(() => new ItemNames(MapTests.Client!, translations: ItemNamesTests.Ours));

    private static ShopWords Words(string language) => ShopWords.For(language, Names.Value.Of);

    [Fact]
    public void The_shop_calls_each_thing_as_the_client_does_in_its_language()
    {
        if (MapTests.Client is null)
            return;
        string Name(string language, string key) => Words(language).Name(PreviewCatalog.Find(key)!);
        Assert.Equal(("Ivory Belloutlaw", "Bellascar Ivoire"), (Name("EN", "pets0"), Name("FR", "pets0")));
        Assert.Equal(("Kama Stone", "Pedra de Kamas", "Class Change (levels 1-80)"), (Name("en", "og6"), Name("pt", "og6"), Name("en", "services0")));
        // Nothing is left in French by mistake: what is said alike in English and in French is said so by the client.
        var client = new ItemNames(MapTests.Client);
        foreach (PreviewCatalog.Offer offer in PreviewCatalog.Offers.Where(offer => offer.Item != 0))
            Assert.StartsWith(client.Of(offer.Item, "en") is { Length: > 0 } own && offer.Key != "cons5" ? own : "", Name("en", offer.Key));
        foreach (string language in new[] { "en", "es", "pt", "ru" })
            foreach (PreviewCatalog.Offer offer in PreviewCatalog.Offers.Where(offer => offer.Contents.Length != 1))
                Assert.True(Name(language, offer.Key) is { Length: > 0 } said && (said != offer.DisplayName || offer.Key is "packs6" or "packs10" or "packs0" or "packs14"), $"{language} {offer.Key}");
        // In Russian nothing is left in other letters, but the names that have none.
        Assert.All(PreviewCatalog.Offers, offer => Assert.Matches("[а-яё]{2}", Name("ru", offer.Key)));
        Assert.All(PreviewCatalog.Categories, category => Assert.Matches("[а-яё]{2}", Words("ru").Category(category)));
        Assert.All(PreviewCatalog.Offers.Where(offer => Words("ru").Describe(offer).Length > 0), offer => Assert.Matches("[а-яё]{3}", Words("ru").Describe(offer)));
        Assert.DoesNotContain("Gratuit", Words("en").Describe(PreviewCatalog.Find("og1")!));
    }

    [Fact]
    public async Task The_language_is_that_of_the_address_the_client_asks_at()
    {
        if (MapTests.Client is null)
            return;
        using var host = new CatalogHost(names: new ItemNames(MapTests.Client).Of);
        using var http = new HttpClient(new HttpClientHandler { UseProxy = false }) { BaseAddress = new Uri(host.Address) };
        async Task<string> CategoryAsync(string language)
        {
            using var answer = await http.PostAsync($"/{language}/shops/wakfu_ingame/categories", new StringContent("{}"));
            using var all = JsonDocument.Parse(await answer.Content.ReadAsStringAsync());
            return all.RootElement.GetProperty("values")[9].GetProperty("name").GetString()!;
        }

        Assert.Equal(["Pets", "Mascotas", "Familiers", "Mascotes", "Питомцы", "Pets"],
            [await CategoryAsync("EN"), await CategoryAsync("es"), await CategoryAsync("fr"), await CategoryAsync("pt"), await CategoryAsync("ru"), await CategoryAsync("de")]);
    }

    [Fact]
    public async Task Who_plays_in_Russian_is_answered_in_Russian_though_the_client_asks_in_English()
    {
        string russian = "pts-" + new string('A', 48), english = "pts-" + new string('B', 48), nobody = "pts-" + new string('C', 48);
        using var host = new CatalogHost(speaks: key => key == russian ? "ru" : key == english ? "en" : null);
        using var http = new HttpClient(new HttpClientHandler { UseProxy = false }) { BaseAddress = new Uri(host.Address) };
        async Task<string> CategoryAsync(string language, string? key)
        {
            using var asked = new HttpRequestMessage(HttpMethod.Post, $"/{language}/shops/wakfu_ingame/categories") { Content = new StringContent("{}") };
            if (key is not null)
                asked.Headers.TryAddWithoutValidation("Authorization", "Bearer " + key);
            using var answer = await http.SendAsync(asked);
            using var all = JsonDocument.Parse(await answer.Content.ReadAsStringAsync());
            return all.RootElement.GetProperty("values")[9].GetProperty("name").GetString()!;
        }

        Assert.Equal("Pets", await CategoryAsync("en", null));
        Assert.Equal(["Питомцы", "Pets", "Pets", "Mascotas"],
            [await CategoryAsync("en", russian), await CategoryAsync("en", english), await CategoryAsync("en", nobody), await CategoryAsync("es", russian)]);
        // Without a key it is as the last one that came with its own: the key of nobody does not count.
        Assert.Equal(["Питомцы", "Familiers"], [await CategoryAsync("en", null), await CategoryAsync("fr", null)]);
        await CategoryAsync("en", nobody);
        Assert.Equal("Питомцы", await CategoryAsync("en", null));
        await CategoryAsync("en", english);
        Assert.Equal("Pets", await CategoryAsync("en", null));
    }

    [Theory]
    [InlineData("og0")]
    [InlineData("boost0")]
    [InlineData("boost1")]
    [InlineData("storage0")]
    [InlineData("category-1")]
    [InlineData("category-4")]
    public void The_signs_of_the_shop_are_large_enough_for_where_they_are_drawn(string key)
    {
        if (MapTests.Client is not { } client)
            return;
        ClientPicture picture = ClientPicture.Read(new ShopArt(client, new ItemBook(client)).Get(key + ".tga")!)!;
        Assert.True(picture.Width >= 100 && picture.Height == picture.Width);
        int solid = 0, between = 0;
        for (int y = 0; y < picture.Height; y++)
            for (int x = 0; x < picture.Width; x++)
                if (picture.At(x, y)[3] is var alpha and > 0)
                    (solid, between) = (solid + 1, between + (alpha < 255 ? 1 : 0));
        Assert.True(solid > picture.Width * picture.Width / 4 && between < solid / 8, $"{solid} points, {between} of them blurred");
    }

    private MarketHandler Market => _server.Market;

    private static byte[] BuyOf(long uid, int quantity)
    {
        byte[] which = new ProtoWriter().Number(1, uid).ToArray();
        return new WireWriter().Short(which.Length).Raw(which).Int(quantity).ToArray();
    }

    [Fact]
    public void The_stalls_have_something_for_every_level_and_only_what_somebody_can_get()
    {
        if (MapTests.Client is not { } client)
            return;
        var book = new ItemBook(client);
        IReadOnlyList<Shelf> shelves = Market.Shelves;
        for (int bracket = 0; bracket < 16; bracket++)
            foreach (string worn in new[] { "Head", "Chest", "FirstWeapon", "Back" })
                Assert.True(shelves.Single(shelf => shelf.Name == $"{worn} {bracket}").Places >= 3, $"{worn} {bracket}");
        Good[] all = [.. shelves.SelectMany(shelf => shelf.Goods)];
        Assert.InRange(shelves.Sum(shelf => shelf.Places), 1_000, 3_000);
        Assert.All(all, good => Assert.True(good is { Price: > 0, Fewest: > 0, Kind: { CanBeTraded: true, Rarity: >= 1 and <= Item.Legendary } } && good.Most >= good.Fewest));
        Assert.DoesNotContain(all, good => good.Kind.Actions.Any(action => action.Kind == ItemUses.Use.Kamas));

        // What is made is never cheaper than what it is made of, when all of that is on sale too: no work with a loss that somebody else would gain by.
        Dictionary<int, long> prices = all.DistinctBy(good => good.Kind.Id).ToDictionary(good => good.Kind.Id, good => good.Price);
        foreach (var made in Recipe.All(client).Values.Where(recipe => recipe.Ingredients.Count > 0).SelectMany(recipe => recipe.Products.Select(product => (product, recipe))).GroupBy(each => each.product.Item)
                     .Where(made => prices.ContainsKey(made.Key)))
            Assert.True(prices[made.Key] >= made.Min(each => each.recipe.Ingredients.Sum(one => prices.GetValueOrDefault(one.Item) * one.Quantity) / Math.Max(1, each.product.Quantity)), $"item {made.Key}");
        // Dearer with the level, for the same sort and rarity.
        long[] helmets = [.. new[] { 20, 80, 140, 200, 230 }.Select(level => (long)all.Where(good => good.Kind is { Type: 134, Rarity: 2 } && Math.Abs(good.Kind.Level - level) <= 10).Average(good => good.Price))];
        Assert.Equal(helmets.Order(), helmets);
        Assert.NotNull(book);
    }

    [Fact]
    public void Nothing_is_sold_for_less_than_the_game_gives_for_it_or_for_what_is_made_of_it()
    {
        if (MapTests.Client is not { } client)
            return;
        var book = new ItemBook(client);
        Recipe[] recipes = [.. Recipe.All(client).Values];
        Recipe one = recipes.First(recipe => recipe.Ingredients.Count > 1 && recipe.Products.Count == 1 && recipe.Ingredients.All(each => Market.Shelves.Any(shelf => shelf.Goods.Any(good => good.Kind.Id == each.Item))));
        const double kamas = 700_000;
        IReadOnlyList<Shelf> shelves = StallGoods.Of(book, recipes, Market.Shelves.SelectMany(shelf => shelf.Goods).Select(good => good.Kind.Id).ToHashSet(),
            new Dictionary<int, double> { [one.Products[0].Item] = kamas }, new HashSet<int>());
        foreach (var (item, quantity) in one.Ingredients)
            Assert.True(shelves.SelectMany(shelf => shelf.Goods).First(good => good.Kind.Id == item).Price * quantity > kamas * one.Products[0].Quantity);
    }

    [Fact]
    public async Task The_stalls_are_filled_sell_for_nobody_and_leave_what_people_sell_to_them()
    {
        if (MapTests.Client is null)
            return;
        Entry[] OnSale() => [.. _store.Storage.Deals.All().OfType<Entry>().Where(entry => entry.Open && MarketHandler.IsStall(entry.Account))];
        Assert.Empty(OnSale());
        _rules = _rules with { SimulatedPlayers = true, SimulatedTrade = true, SimulatedPlayersMax = 1 };
        Market.TendStalls(true);
        Entry[] all = OnSale();
        Assert.InRange(all.Length, 1_000, 3_000);
        Assert.Equal(all.Length, all.DistinctBy(entry => entry.Item.Kind).Count());

        var board = new Place(527, -2, -28, 3);
        long staff = FakeAccounts.Staff.Length;
        using FakeClient client = await EnterAsync(FakeAccounts.Staff, "Belnador", board);
        _store.Storage.Items.Pay(staff, 1_000_000);
        long id = IdOf("Belnador");
        Entry bought = all.First(entry => entry.AtFirst > 3 && entry.Price < 1_000);
        await client.SayAsync("MarketBuyRequest", WorldChannel, BuyOf(bought.Uid, 2));
        Assert.Equal((byte)MarketAnswer.Done, (await client.WaitForAsync("MarketBuyResult")).Byte());
        Assert.Equal(1_000_000 - 2 * bought.Price, _store.Storage.Items.Kamas(staff));
        Assert.Equal(0, _store.Storage.Items.Kamas(bought.Account));
        Assert.DoesNotContain(_store.Storage.Deals.All().OfType<Sale>(), sale => sale.Open);           // nobody is ever paid for it

        OwnedItem mine = _store.Storage.Items.Of(id).Single(item => item.Kind == bought.Item.Kind);
        await client.SayAsync("MarketSellRequest", WorldChannel, new WireWriter().Long(mine.Uid).Int(1).Long(5_000).Byte(1).ToArray());
        await client.WaitForAsync("MarketSellResult");
        bool asked = _store.Storage.Deals.All().OfType<Entry>().Any(entry => entry.Account == staff && entry.Open);
        Assert.True(asked, "it is for sale");
        Assert.DoesNotContain(OnSale(), entry => entry.Item.Kind == bought.Item.Kind);
        _clock.Later += (TimeSpan.FromMinutes(2));
        Market.TendStalls(true);
        Assert.DoesNotContain(OnSale(), entry => entry.Item.Kind == bought.Item.Kind);

        // What has been there for long makes room, and the empty places are filled little by little.
        _clock.Later += (TimeSpan.FromDays(8));
        Market.TendStalls(true);
        int few = OnSale().Length;
        Assert.InRange(few, 1, all.Length / 2);
        for (int minute = 0; minute < 60; minute++)
        {
            _clock.Later += (TimeSpan.FromMinutes(1));
            Market.TendStalls(true);
        }

        Assert.InRange(OnSale().Length, all.Length * 9 / 10, all.Length + 20);
        _rules = _rules with { SimulatedTrade = false };
        Market.TendStalls(false);
        Assert.Empty(OnSale());
    }
}
