using System.Text;
using System.Text.Json;
using Jondo.Wakfu.Protocol.Wire;
using Jondo.Wakfu.Server;
using Jondo.Wakfu.Server.Characters;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.Shop;
using Jondo.Wakfu.Server.World;

namespace Jondo.Wakfu.Tests;

/// <summary>What players told of the shop: where what is bought goes, a full purse, its pictures and the ways out of it to a real payment.</summary>
public sealed class ShopGiftTests : IAsyncLifetime
{
    private const byte Channel = 2, WorldChannel = 3;
    private readonly CharacterStore _store = new();
    private ShopWallet _shop = null!;
    private WakfuServer _server = null!;
    private WakfuRules _rules = new() { Shop = true };

    public Task InitializeAsync()
    {
        _shop = new ShopWallet(_store.Connection, simulateReloads: true) { SellsSeeds = () => _rules.AscensionSeed };
        _server = new WakfuServer(new WakfuSettings { Port = 0, Rules = () => _rules, Store = _shop }, new FakeAccounts(), _store.Storage, _ => { });
        _server.Start();
        return Task.CompletedTask;
    }

    public async Task DisposeAsync()
    {
        await _server.DisposeAsync();
        _store.Dispose();
    }

    private WakfuCharacter Keep(long account, string name) =>
        _store.Add(new WakfuCharacter(0, account, name, 8, [1, 2], new Place(1071, 0, 0, 0)) { IsNew = false })!;

    private async Task<FakeClient> EnterAsync(string account, WakfuCharacter who)
    {
        (FakeClient client, _) = await FakeClient.ArriveAsync(_server.Port, account);
        await client.SayAsync("CharacterSelectionRequest", Channel, new WireWriter().Long(who.Id).LongText(who.Name).ToArray());
        await client.WaitForAsync("EnterWorld");
        await client.SayAsync("PlayerLanguage", WorldChannel, "en"u8.ToArray());
        return client;
    }

    private static List<(string Title, List<(string Id, int Item, int Quantity)> Things)> Read(WireReader list)
    {
        List<(string, List<(string, int, int)>)> all = [];
        for (int left = list.Short(); left > 0; left--)
        {
            string title = list.Text();
            Assert.NotEmpty(list.Text());
            all.Add((title, [.. Enumerable.Range(0, list.Short()).Select(_ => (list.Text(), list.Int(), (int)list.Short())).ToList()]));
        }

        Assert.False(list.Bool());
        Assert.Equal(0, list.Left);
        return all;
    }

    private static async Task<bool> TakeAsync(FakeClient client, string id, bool all)
    {
        await client.SayAsync("GiftTakeRequest", WorldChannel, new WireWriter().Short(id.Length).Raw(Encoding.ASCII.GetBytes(id)).Bool(all).ToArray());
        return (await client.WaitForAsync("GiftTaken")).Bool();
    }

    private static async Task<string> KeyAsync(FakeClient client)
    {
        await client.SayAsync("HaapiApiKeyRequest", WorldChannel, []);
        return (await client.WaitForAsync("CatalogSession")).LongText();
    }

    private ShopReply? Buy(string key, string offer) => _shop.Exchange(new(key, offer, Guid.NewGuid().ToString("N")));

    /// <summary>The client says after a purchase to look in the gifts, and has the rewards apart, for what is won.</summary>
    [Fact]
    public async Task What_is_bought_waits_among_the_gifts_of_the_account()
    {
        WakfuCharacter one = Keep(3, "Belnador"), other = Keep(3, "Toralin"), stranger = Keep(5, "Maraval");
        PreviewCatalog.Offer pack = PreviewCatalog.Find("cons5")!;
        string whole, single;
        using (FakeClient client = await EnterAsync("one", one))
        {
            Assert.Empty(Read(await client.WaitForAsync("GiftList")));
            string key = await KeyAsync(client);
            Assert.True(Buy(key, "og4")!.Success);
            Assert.True(Buy(key, pack.Key)!.Success);
            var bought = Assert.Single(Read(await client.WaitForAsync("GiftList")));
            Assert.Equal(pack.Name, bought.Title);
            Assert.Equal(pack.Contents.Select(each => (each[0], each[1])), bought.Things.Select(each => (each.Item, each.Quantity)));
            Assert.Empty(_store.Storage.Prizes.Of(one.Id));
            (whole, single) = (bought.Things[0].Id, bought.Things[1].Id);
            Assert.True(await TakeAsync(client, single, all: false));
            Assert.False(await TakeAsync(client, single, all: true));                       // there was only one
            Assert.False(await TakeAsync(client, "G999", all: true));
            Assert.False(await TakeAsync(client, "x", all: true));
        }

        using (FakeClient client = await EnterAsync("other", stranger))
        {
            Assert.Empty(Read(await client.WaitForAsync("GiftList")));
            Assert.False(await TakeAsync(client, whole, all: true));
        }

        using FakeClient last = await EnterAsync("one", other);
        Assert.Equal(pack.Contents.Length - 1, Assert.Single(Read(await last.WaitForAsync("GiftList"))).Things.Count);
        Assert.True(await TakeAsync(last, whole, all: true));
        await last.SayAsync("PlayerLanguage", WorldChannel, "en"u8.ToArray());              // as when it closes its shop
        Assert.Equal(pack.Contents.Length - 2, Assert.Single(Read(await last.WaitForAsync("GiftList"))).Things.Count);
    }

    /// <summary>With the seed turned on while the server goes, what was bought was nowhere to be taken.</summary>
    [Fact]
    public async Task A_seed_turned_on_later_is_among_the_gifts_too()
    {
        WakfuCharacter one = Keep(3, "Belnador");
        _shop.Credit(3, 20000);
        using FakeClient client = await EnterAsync("one", one);
        await client.WaitForAsync("GiftList");
        string key = await KeyAsync(client);
        Assert.Null(Buy(key, PreviewCatalog.SeedKey));
        _rules = _rules with { AscensionSeed = true };
        Assert.True(Buy(key, PreviewCatalog.SeedKey)!.Success);
        string id = Assert.Single(Assert.Single(Read(await client.WaitForAsync("GiftList"))).Things).Id;
        Assert.True(await TakeAsync(client, id, all: true));
        Assert.False(await TakeAsync(client, id, all: true));
        Assert.Equal(1, _shop.InventorySeeds(_server.Parts.Population.Everybody().Single()));
    }

    /// <summary>A nearly full purse refused the free packs, and its client then says that there was an error or opens the browser at Ankama's shop.</summary>
    [Theory]
    [InlineData(ShopWallet.Most, "og0", ShopWallet.Most)]
    [InlineData(ShopWallet.Most - 10, "og4", ShopWallet.Most)]
    [InlineData(ShopWallet.Most - 50_000, "og4", ShopWallet.Most - 3_000)]
    [InlineData(ShopWallet.Most, "boost0", ShopWallet.Most - 2_200)]
    public async Task A_full_purse_takes_what_fits(int before, string offer, int after)
    {
        WakfuCharacter one = Keep(3, "Belnador");
        Assert.Equal(before, _shop.Credit(3, before));
        using FakeClient client = await EnterAsync("one", one);
        Assert.Equal(new ShopReply(true, after), Buy(await KeyAsync(client), offer));
        Assert.Equal(after, _shop.Stock(3).Ogrines);
    }

    /// <summary>The button that adds Ogrines looks for a category called «ogrins»; without one, the client opens the browser at Ankama's web.</summary>
    [Fact]
    public void The_button_for_more_ogrines_finds_its_category()
    {
        using var menu = JsonDocument.Parse(PreviewCatalog.Read("categories", default)!);
        JsonElement ogrines = Assert.Single(menu.RootElement.GetProperty("values").EnumerateArray(), each => each.GetProperty("key").GetString() == "ogrins");
        var ask = JsonSerializer.SerializeToElement(new { category_id = ogrines.GetProperty("id").GetString(), page = 1, limit = 100 });
        using var page = JsonDocument.Parse(PreviewCatalog.Read("catalog-pages:get", ask)!);
        Assert.Contains(page.RootElement.GetProperty("articles").GetProperty("values").EnumerateArray(), each => each.GetProperty("key").GetString() == "og4");
    }

    [Theory]
    [InlineData("/jondo/shop/es", "lang=\"es\"", true)]
    [InlineData("/jondo/shop/fr?x=1", "lang=\"fr\"", true)]
    [InlineData("/jondo/account/%3Cscript%3E", "lang=\"en\"", true)]
    [InlineData("/jondo/shop/en", "Its shop is off", false)]
    public async Task What_the_client_opens_in_the_browser_is_a_page_of_ours(string path, string has, bool shop)
    {
        _rules = _rules with { Shop = shop };
        using var http = new HttpClient(new HttpClientHandler { UseProxy = false });
        string page = await http.GetStringAsync($"http://127.0.0.1:{_server.Port}{path}");
        Assert.Contains(has, page);
        Assert.DoesNotContain("script", page);
        Assert.DoesNotContain("ankama", page, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>The published server gave no address of any picture, so nobody but who made the shop had them.</summary>
    [Fact]
    public async Task Every_offer_and_category_has_a_picture_of_the_client_at_the_address_it_asks_at()
    {
        if (MapTests.Client is not { } folder)
            return;
        var art = new ShopArt(folder, new ItemBook(folder));
        byte[]?[] pictures = [.. PreviewCatalog.Offers.Select(each => art.Get(each.Key + ".tga"))];
        Assert.Empty(PreviewCatalog.Offers.Where((_, at) => pictures[at] is not { Length: > 18 }).Select(each => each.Key));
        Assert.NotNull(art.Get("ascension.tga"));
        Assert.Equal(art.Get("og0.tga"), art.Get("category-1.tga"));             // and not one of the packs, which are in several categories
        Assert.Null(art.Get("nothing.tga"));
        Assert.Null(art.Get("../../og0.png"));

        _server.UseClient(folder);
        using var http = new HttpClient(new HttpClientHandler { UseProxy = false });
        string ours = $"http://127.0.0.1:{_server.Port}";
        async Task<JsonElement> AskAsync(string resource, object body)
        {
            using var answer = await http.PostAsync($"{ours}/fr/shops/wakfu_ingame/{resource}", new StringContent(JsonSerializer.Serialize(body)));
            return JsonDocument.Parse(await answer.Content.ReadAsStringAsync()).RootElement.Clone();
        }

        List<string> asked = [.. (await AskAsync("categories", new { })).GetProperty("values").EnumerateArray().Select(each => each.GetProperty("image").GetProperty("uri").GetString()!)];
        asked.Add((await AskAsync("articles:search", new { text = "Sentai" })).GetProperty("values")[0].GetProperty("media")[0].GetProperty("media_image").GetProperty("image").GetProperty("uri").GetString()!);
        Assert.Equal(15, asked.Count);
        foreach (string address in asked)
        {
            Assert.StartsWith(ours + "/pts/art/", address);
            using var picture = await http.GetAsync(address);
            Assert.True(picture.IsSuccessStatusCode, address);
            Assert.NotNull(picture.Headers.ETag);
            Assert.True((await picture.Content.ReadAsByteArrayAsync()).Length > 18);
        }

        // It has no picture for the banner of the first page, and so there is none.
        Assert.Equal(1, (await AskAsync("promoteGroup", new { })).GetProperty("promote_sections").GetArrayLength());
    }
}
