using System.Text.Json;
using Jondo.Wakfu.Server.Shop;

namespace Jondo.Wakfu.Tests;

public sealed class PreviewCatalogTests
{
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
                using var result = JsonDocument.Parse(PreviewCatalog.Read("catalog-pages:get", query)!);
                var articles = result.RootElement.GetProperty("articles");
                Assert.Equal(counts[i], articles.GetProperty("count").GetInt32());
                var page = articles.GetProperty("values");
                Assert.InRange(page.GetArrayLength(), 1, 12);
                foreach (var article in page.EnumerateArray())
                {
                    Assert.True(category.Add(article.GetProperty("id").GetString()!));
                    Assert.NotEmpty(article.GetProperty("payment_modes").EnumerateArray());
                }
            }
            keys.UnionWith(category);
        }
        Assert.Equal(767, keys.Count);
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
        using var cart = await http.PostAsync(prefix + "carts", new StringContent("""
            {"cart_details":[{"cart_detail_classic_request":{"article_id":"storage4","quantity":1}}]}
            """));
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
