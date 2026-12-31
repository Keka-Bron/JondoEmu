using System.Text.Json;
using Jondo.Wakfu.Server.Shop;

namespace Jondo.Wakfu.Tests;

public sealed class PreviewCatalogTests
{
    [Theory]
    [InlineData("CONVERSION_STONE", "og6")]
    [InlineData("CONVERSION_STONE_MULTI", "og5")]
    public void Market_can_identify_the_requested_article_by_its_native_key(string key, string offer)
    {
        var request = JsonSerializer.SerializeToElement(new { key });
        using var article = JsonDocument.Parse(PreviewCatalog.Read("articles:get-by-key", request)!);
        Assert.Equal(key, article.RootElement.GetProperty("key").GetString());
        Assert.Equal(PreviewCatalog.Find(offer)!.Id, article.RootElement.GetProperty("id").GetString());
    }

    [Fact]
    public void Offers_hold_what_the_client_knows_and_never_give_back_more_than_they_cost()
    {
        foreach (var offer in PreviewCatalog.Offers.Where(offer => offer.Reload == 0))
            Assert.True(offer.Ogrines >= 0 && offer.Bonus + 3000 * offer.Stones <= offer.Ogrines, offer.Key);
        if (MapTests.Client is not { } client)
            return;
        var book = new Jondo.Wakfu.Server.Data.ItemBook(client);
        Assert.All(PreviewCatalog.Offers.SelectMany(offer => offer.Contents), item => Assert.True(book.Items.ContainsKey(item[0]) && item[1] > 0, $"item {item[0]}"));
    }

    [Fact]
    public void Every_category_has_its_expected_size_and_every_offer_is_listed()
    {
        int[] counts = [9, 16, 6, 11, 9, 37, 135, 13, 248, 166, 29, 65, 91, 5];
        var keys = new HashSet<string>();
        for (int i = 0; i < counts.Length; i++)
        {
            var category = new HashSet<string>();
            for (int p = 1; category.Count < counts[i]; p++)
            {
                var query = JsonSerializer.SerializeToElement(new { category_id = (i + 1).ToString(), page = p, limit = 12 });
                using var result = JsonDocument.Parse(PreviewCatalog.Read("catalog-pages:get", query, "http://127.0.0.1:8888")!);
                var articles = result.RootElement.GetProperty("articles");
                Assert.Equal(counts[i], articles.GetProperty("count").GetInt32());
                var page = articles.GetProperty("values");
                Assert.InRange(page.GetArrayLength(), 1, 12);
                foreach (var article in page.EnumerateArray())
                {
                    var offer = PreviewCatalog.ById(article.GetProperty("id").GetString());
                    Assert.NotNull(offer);
                    Assert.Equal(offer.Key, article.GetProperty("key").GetString());
                    Assert.True(category.Add(offer.Key));
                    Assert.NotEmpty(article.GetProperty("payment_modes").EnumerateArray());
                    var media = article.GetProperty("media")[0].GetProperty("media_image");
                    Assert.Equal("GALLERY", media.GetProperty("type").GetString());
                    Assert.StartsWith("http://127.0.0.1:8888/pts/art/", media.GetProperty("image").GetProperty("uri").GetString());
                    // The client filters out offers without a reference, even in preview mode.
                    var lines = article.GetProperty("single_references");
                    Assert.NotEmpty(lines.EnumerateArray());
                    int credit = 0;
                    foreach (var line in lines.EnumerateArray())
                    {
                        Assert.True(line.GetProperty("quantity").GetInt32() > 0);
                        var reference = line.GetProperty("reference");
                        if (reference.GetProperty("discriminator").GetString() == "ClassicReference")
                            Assert.Equal(article.GetProperty("id").GetString(), reference.GetProperty("classic_reference").GetProperty("id").GetString());
                        else if (reference.GetProperty("discriminator").GetString() == "OgrineReference")
                        {
                            Assert.Equal("OGR", reference.GetProperty("ogrine_reference").GetProperty("id").GetString());
                            credit += line.GetProperty("quantity").GetInt32();
                        }
                        else
                        {
                            var action = reference.GetProperty("game_action_reference").GetProperty("definition").GetProperty("actions")[0];
                            Assert.True(int.Parse(action.GetProperty("wakfu_item_action").GetProperty("item_id").GetString()!) > 0);
                        }
                    }
                    Assert.Equal(offer.Bonus, credit);
                }
            }
            keys.UnionWith(category);
        }
        Assert.Equal(767, keys.Count);
    }

    [Fact]
    public async Task Native_shop_can_resolve_category_icons_and_home_banner()
    {
        using var host = new CatalogHost(artwork: file => file.EndsWith(".tga", StringComparison.Ordinal) ? [42] : null);
        using var client = new HttpClient(new HttpClientHandler { UseProxy = false });
        using var menu = JsonDocument.Parse(PreviewCatalog.Read("categories", default, host.Address)!);
        var categories = menu.RootElement.GetProperty("values");
        Assert.Equal(14, categories.GetArrayLength());
        foreach (var category in categories.EnumerateArray())
        {
            Assert.Equal("0", category.GetProperty("parent_category_id").GetString());
            string url = category.GetProperty("image").GetProperty("uri").GetString()!;
            Assert.Equal($"{host.Address}/pts/art/category-{category.GetProperty("id").GetString()}.tga", url);
            using var response = await client.GetAsync(url);
            Assert.Equal("image/x-tga", response.Content.Headers.ContentType?.MediaType);
            Assert.NotNull(response.Headers.ETag);
            Assert.Equal(new byte[] { 42 }, await response.Content.ReadAsByteArrayAsync());
        }
        using var home = JsonDocument.Parse(PreviewCatalog.Read("promoteGroup", default, host.Address, banner: true)!);
        var sections = home.RootElement.GetProperty("promote_sections");
        var banner = sections[1].GetProperty("promote_section_carousel").GetProperty("promotes")[0];
        Assert.Equal(host.Address + "/pts/art/banner.tga", banner.GetProperty("thumbnail").GetString());
        Assert.Equal(sections[0].GetProperty("promote_section_article").GetProperty("targets")[0].GetProperty("id").GetString(),
            banner.GetProperty("target").GetProperty("article").GetProperty("id").GetString());
    }

    [Fact]
    public async Task Checkout_is_bound_to_the_local_session_and_only_the_final_step_requests_a_debit()
    {
        var requests = new List<ShopRequest>();
        using var host = new CatalogHost(q => { requests.Add(q); return Task.FromResult<ShopReply?>(new(true, 200)); });
        using var http = new HttpClient(new HttpClientHandler { UseProxy = false }) { BaseAddress = new Uri(host.Address) };
        string key = "pts-" + new string('A', 48);
        http.DefaultRequestHeaders.Authorization = new("Bearer", key);
        const string prefix = "/fr/shops/wakfu_ingame/";
        using var cart = await http.PostAsync(prefix + "carts", new StringContent(JsonSerializer.Serialize(new
        {
            cart_details = new[] { new { cart_detail_classic_request = new { article_id = PreviewCatalog.Find("storage4")!.Id, quantity = 1 } } },
        })));
        using var data = JsonDocument.Parse(await cart.Content.ReadAsStringAsync());
        string ticket = data.RootElement.GetProperty("id").GetString()!;
        string path = prefix + "payment/providers/ankama/types/ogrine:create-payment";
        StringContent Pay() => new(JsonSerializer.Serialize(new { order_id = ticket }));
        using var early = await http.PostAsync(path, Pay());
        Assert.False(early.IsSuccessStatusCode);
        using var order = await http.PostAsync(prefix + $"carts/{ticket}/orders", new StringContent("{}"));
        Assert.True(order.IsSuccessStatusCode);
        http.DefaultRequestHeaders.Authorization = new("Bearer", "pts-" + new string('B', 48));
        using var other = await http.PostAsync(path, Pay());
        Assert.False(other.IsSuccessStatusCode);
        Assert.Empty(requests);
        http.DefaultRequestHeaders.Authorization = new("Bearer", key);
        using var paid = await http.PostAsync(path, Pay());
        Assert.True(paid.IsSuccessStatusCode);
        Assert.Equal(new ShopRequest(key, "storage4", ticket), Assert.Single(requests));
    }

    [Fact]
    public async Task Completed_carts_do_not_exhaust_the_pending_limit()
    {
        var checkout = new Checkout(_ => Task.FromResult<ShopReply?>(new(true, 0)));
        string key = "pts-" + new string('B', 48);
        var body = JsonSerializer.SerializeToElement(new
        {
            cart_details = new[] { new { cart_detail_classic_request = new { article_id = PreviewCatalog.Find("og1")!.Id, quantity = 1 } } },
        });
        for (int i = 0; i < 130; i++)
        {
            using var cart = JsonDocument.Parse((await checkout.Handle(key, ["fr", "shops", "wakfu_ingame", "carts"], body, null))!);
            var id = cart.RootElement.GetProperty("id").GetString()!;
            Assert.NotNull(await checkout.Handle(key, ["fr", "shops", "wakfu_ingame", "carts", id, "orders"], default, null));
            var request = JsonSerializer.SerializeToElement(new { order_id = id });
            string[] pay = ["fr", "shops", "wakfu_ingame", "payment", "providers", "ankama", "types", "free:create-payment"];
            Assert.NotNull(await checkout.Handle(key, pay, request, null));
            Assert.Null(await checkout.Handle(key, pay, request, null));
        }
    }

    [Fact]
    public async Task The_loopback_host_only_serves_the_preview()
    {
        using var host = new CatalogHost();
        using var client = new HttpClient(new HttpClientHandler { UseProxy = false }) { BaseAddress = new Uri(host.Address) };
        Assert.True(client.BaseAddress.IsLoopback);
        using var answer = await client.PostAsync("/fr/shops/wakfu_ingame/articles:search", new StringContent("{\"text\":\"Sentai\"}"));
        using var body = JsonDocument.Parse(await answer.Content.ReadAsStringAsync());
        Assert.Equal(1, body.RootElement.GetProperty("count").GetInt32());
        using var denied = await client.PostAsync("/fr/shops/wakfu_ingame/carts", new StringContent("{}"));
        Assert.Equal(System.Net.HttpStatusCode.NotFound, denied.StatusCode);
    }

    [Fact]
    public void The_preview_is_read_only_and_search_and_pages_agree()
    {
        using var home = JsonDocument.Parse(PreviewCatalog.Read("promoteGroup", default)!);
        var offers = home.RootElement.GetProperty("promote_sections")[0].GetProperty("promote_section_article").GetProperty("targets");
        Assert.Equal(8, offers.GetArrayLength());
        Assert.Equal(9000, offers[0].GetProperty("payment_modes")[0].GetProperty("article_virtual_payment_mode").GetProperty("price").GetProperty("amount").GetInt32());
        using var search = JsonDocument.Parse(PreviewCatalog.Read("articles:search", JsonSerializer.SerializeToElement(new { text = "bellascar" }))!);
        Assert.Equal(3, search.RootElement.GetProperty("count").GetInt32());
        using var page = JsonDocument.Parse(PreviewCatalog.Read("catalog-pages:get", JsonSerializer.SerializeToElement(new { category_id = "14", page = 2, limit = 3 }))!);
        Assert.Equal(2, page.RootElement.GetProperty("articles").GetProperty("values").GetArrayLength());
        foreach (var route in new[] { "carts", "orders", "payments", "accounts", "articles:delete" })
            Assert.Null(PreviewCatalog.Read(route, default));
    }
}
