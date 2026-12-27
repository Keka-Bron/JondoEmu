using System.Text.Json;
using Jondo.Wakfu.Server.Shop;

namespace Jondo.Wakfu.Tests;

public sealed class PreviewCatalogTests
{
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
        var offers = home.RootElement.GetProperty("promote_sections")[0].GetProperty("targets");
        Assert.Equal(8, offers.GetArrayLength());
        Assert.Equal(9000, offers[0].GetProperty("payment_modes")[0].GetProperty("price").GetProperty("amount").GetInt32());
        using var search = JsonDocument.Parse(PreviewCatalog.Read("articles:search", JsonSerializer.SerializeToElement(new { text = "bellascar" }))!);
        Assert.Equal(3, search.RootElement.GetProperty("count").GetInt32());
        using var page = JsonDocument.Parse(PreviewCatalog.Read("catalog-pages:get", JsonSerializer.SerializeToElement(new { category_id = "1", page = 2, limit = 3 }))!);
        Assert.Equal(2, page.RootElement.GetProperty("articles").GetProperty("values").GetArrayLength());
        foreach (var route in new[] { "carts", "orders", "payments", "accounts", "articles:delete" })
            Assert.Null(PreviewCatalog.Read(route, default));
    }
}
