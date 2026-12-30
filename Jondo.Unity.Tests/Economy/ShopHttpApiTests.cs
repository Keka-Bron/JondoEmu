using System.Collections.Specialized;
using System.Text.Json;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Microsoft.Data.Sqlite;
using Xunit;

namespace Jondo.Unity.Tests.Economy;

public sealed class ShopHttpApiTests
{
    private const string Root = "/json/Shop/v1/fr/shops/DOFUS_UNITY_INGAME/";
    private static ShopArticle Item(string id = "100") => new()
    {
        Id = id, Name = "Monture vérifiée", Description = "Description officielle",
        CategoryIds = ["2"], OfficialEuroPrice = "9.99", OgrinePrice = 6000, Enabled = true,
        ImageUrl = "https://static.ankama.com/shop/image.png",
        Deliveries = [new() { Kind = "item", Gid = 1523, Quantity = 1 }]
    };
    private static ShopCatalog Catalog(params ShopArticle[] articles) => ShopCatalog.Parse(JsonSerializer.Serialize(new
    {
        schemaVersion = 1, version = "native-contract", capturedAt = "2026-12-13T00:00:00Z",
        categories = new object[] { new { id = "1", name = "Equipement" },
            new { id = "2", name = "Montures", parentId = "1" } }, articles
    }));
    private static Task<ShopHttpApi.Response> Request(string route, string method = "GET", string body = "{}",
        long account = 41, ShopCatalog? catalog = null, NameValueCollection? query = null) =>
        ShopHttpApi.RespondAsync(Root + route, method, body, query ?? new(), account, catalog ?? Catalog(Item()));
    private static JsonDocument Read(ShopHttpApi.Response response, int status = 200)
    {
        Assert.Equal(status, response.StatusCode);
        return JsonDocument.Parse(response.Json);
    }
    private static string Payment(string mode = "GO", string currency = "JC", long amount = 999, string account = "41") =>
        JsonSerializer.Serialize(new { account_id = account, payment = new { discriminator = "VIRTUAL",
            virtual_payment_request = new { payment_mode_id = mode, amount, currency } }, options = Array.Empty<object>() });

    [Fact]
    public async Task Public_pages_reuse_only_the_same_snapshot_and_honor_availability_and_authentication()
    {
        var catalog = Catalog(Item());
        const string page = "catalog-pages:get";
        var first = await Request(page, "POST", catalog: catalog);
        Assert.Equal(200, first.StatusCode);
        Assert.Same(first, await Request(page, "POST", account: 42, catalog: catalog));
        Assert.Equal(401, (await Request(page, "POST", account: 0, catalog: catalog)).StatusCode);
        Assert.NotSame(first, await Request(page, "POST", """{"limit":1}""", catalog: catalog));
        Assert.NotSame(first, await Request(page, "POST", """{"page":2}""", catalog: catalog));
        Assert.NotSame(first, await Request(page, "POST", """{"category_id":"2"}""", catalog: catalog));
        Assert.NotSame(first, await Request(page, "POST", catalog: Catalog(Item())));
        var timed = Catalog(Item() with { AvailableUntil = DateTimeOffset.UtcNow.AddMinutes(1) });
        Assert.NotSame(await Request(page, "POST", catalog: timed), await Request(page, "POST", catalog: timed));
    }

    [Fact]
    public async Task Native_menu_includes_all_categories_and_respects_explicit_limits()
    {
        var catalog = ShopCatalog.Load(Jondo.Unity.Launcher.Paths.ContentFile("shop/catalogue.json"));
        using var menu = Read(await Request("categories", catalog: catalog));
        var entries = menu.RootElement.GetProperty("values");
        Assert.Equal(catalog.Categories.Count, entries.GetArrayLength());
        Assert.All(catalog.Categories, c => Assert.True(short.TryParse(c.Id, out _)));
        using var limited = Read(await Request("categories", catalog: catalog, query: new() { ["limit"] = "24" }));
        Assert.Equal(24, limited.RootElement.GetProperty("values").GetArrayLength());
        foreach (var (id, count) in new[] { (30173, 20), (30324, 99), (30300, 32), (30299, 93), (30400, 19), (30401, 9) })
        {
            using var page = Read(await Request("catalog-pages:get", "POST",
                JsonSerializer.Serialize(new { category_id = id.ToString() }), catalog: catalog));
            Assert.Equal(count, page.RootElement.GetProperty("articles").GetProperty("count").GetInt32());
        }
    }

    [Theory]
    [InlineData("categories", "GET")]
    [InlineData("articles", "GET")]
    [InlineData("catalog-pages:get", "POST")]
    [InlineData("promoteGroup", "GET")]
    [InlineData("wallet", "GET")]
    [InlineData("carts", "POST")]
    [InlineData("carts/00000000000000000000000000000000/orders", "POST")]
    [InlineData("payment/providers/ankama/types/goultine:create-payment", "POST")]
    [InlineData("payment/providers/ankama/types/ogrine:create-payment", "POST")]
    public async Task Every_native_route_requires_a_positive_authenticated_account(string route, string method)
    {
        using var result = Read(await Request(route, method, account: 0), 401);
        Assert.Equal("authentication_required", result.RootElement.GetProperty("error").GetString());
    }

    [Fact]
    public void Native_ogrine_total_has_both_required_MoneyBalance_fields()
    {
        using var response = JsonDocument.Parse(JsonSerializer.Serialize(ShopHttpApi.OgrinesBalance(3000)));
        Assert.Equal("OGR", response.RootElement.GetProperty("currency").GetString());
        Assert.Equal(3000, response.RootElement.GetProperty("amount").GetInt64());
        Assert.Equal(2, response.RootElement.EnumerateObject().Count());
    }

    [Theory]
    [InlineData("/json/Ankama/v5/Money/OgrinsAccount")]
    [InlineData("/json/Ankama/v5/Money/OgrinsAmount")]
    public async Task Native_wallet_routes_are_also_account_bound(string path)
    {
        var response = await ShopHttpApi.RespondAsync(path, "GET", "{}", new(), 0, Catalog(Item()));
        using var result = Read(response, 401);
        Assert.Equal("authentication_required", result.RootElement.GetProperty("error").GetString());
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(41, false)]
    [InlineData(42, true)]
    public async Task Native_access_token_bootstrap_rejects_missing_or_mismatched_credentials(long account, bool registered)
    {
        string token = Guid.NewGuid().ToString("N");
        if (registered) ClientLaunchRegistry.RegisterToken(41, token);
        var response = await ShopHttpApi.RespondAsync(ShopHttpApi.AccessTokenPath, "GET", "{}", new(), account,
            authenticatedToken: registered ? token : null);
        using var result = Read(response, 401);
        Assert.Equal("authentication_required", result.RootElement.GetProperty("error").GetString());
        Assert.False(result.RootElement.TryGetProperty("token", out _));
    }

    [Fact]
    public async Task Native_access_token_bootstrap_rejects_an_unknown_nonempty_credential()
    {
        var response = await ShopHttpApi.RespondAsync(ShopHttpApi.AccessTokenPath, "GET", "{}", new(), 41,
            authenticatedToken: Guid.NewGuid().ToString("N"));
        using var result = Read(response, 401);
        Assert.False(result.RootElement.TryGetProperty("token", out _));
    }

    [Fact]
    public async Task Native_access_token_bootstrap_returns_only_the_same_registered_credential()
    {
        string token = Guid.NewGuid().ToString("N");
        ClientLaunchRegistry.RegisterToken(41, token);
        Assert.True(ShopHttpApi.Handles(ShopHttpApi.AccessTokenPath));
        Assert.False(ShopHttpApi.Handles(ShopHttpApi.AccessTokenPath + "/other"));
        var response = await ShopHttpApi.RespondAsync(ShopHttpApi.AccessTokenPath, "GET", "{\"account_id\":42}",
            new() { ["account_id"] = "42" }, 41, authenticatedToken: token);
        using var result = Read(response);
        Assert.Single(result.RootElement.EnumerateObject());
        Assert.Equal(token, result.RootElement.GetProperty("token").GetString());
        Assert.Equal(41, ClientLaunchRegistry.ResolveToken(result.RootElement.GetProperty("token").GetString()));
        using var invalidMethod = Read(await ShopHttpApi.RespondAsync(ShopHttpApi.AccessTokenPath, "POST", "{}",
            new(), 41, authenticatedToken: token), 405);
    }

    [Fact]
    public async Task Catalogue_uses_native_nested_unions_and_exact_JC_and_ogrine_prices()
    {
        using var result = Read(await Request("articles/100"));
        var article = result.RootElement;
        Assert.Equal("CLASSIC", article.GetProperty("type").GetString());
        Assert.Equal("100", article.GetProperty("id").GetString());
        Assert.True(int.TryParse(article.GetProperty("id").GetString(), out _));
        var modes = article.GetProperty("payment_modes").EnumerateArray().ToArray();
        Assert.Equal(2, modes.Length);
        Assert.All(modes, mode => Assert.Equal("ArticleVirtualPaymentMode", mode.GetProperty("discriminator").GetString()));
        var coins = modes[0].GetProperty("article_virtual_payment_mode");
        Assert.Equal("GO", coins.GetProperty("payment_mode_id").GetString());
        Assert.Equal(999, coins.GetProperty("price").GetProperty("amount").GetInt64());
        Assert.Equal("JC", coins.GetProperty("price").GetProperty("currency").GetString());
        var ogrines = modes[1].GetProperty("article_virtual_payment_mode");
        Assert.Equal("OG", ogrines.GetProperty("payment_mode_id").GetString());
        Assert.Equal(6000, ogrines.GetProperty("price").GetProperty("amount").GetInt64());
        Assert.Equal("OGR", ogrines.GetProperty("price").GetProperty("currency").GetString());
        var image = Assert.Single(article.GetProperty("media").EnumerateArray());
        Assert.Equal("MediaImage", image.GetProperty("discriminator").GetString());
        Assert.Equal("original", image.GetProperty("media_image").GetProperty("type").GetString());
        Assert.EndsWith("image.png", image.GetProperty("media_image").GetProperty("image").GetProperty("uri").GetString());
        var reference = Assert.Single(article.GetProperty("single_references").EnumerateArray()).GetProperty("reference");
        Assert.Equal("GameActionReference", reference.GetProperty("discriminator").GetString());
        Assert.Equal("Monture vérifiée", reference.GetProperty("game_action_reference").GetProperty("name").GetString());
        var action = Assert.Single(reference.GetProperty("game_action_reference").GetProperty("definition")
            .GetProperty("actions").EnumerateArray());
        Assert.Equal("1523", action.GetProperty("dofus_item_action").GetProperty("item_id").GetString());
    }

    [Fact]
    public async Task Native_images_use_original_CDN_uris_before_the_client_adds_its_own_rendition()
    {
        const string thumbnail = "https://static.ankama.com/shop/image/original_31739_all.w368h368.png";
        const string original = "https://static.ankama.com/shop/image/original_31739_all.png";
        var article = Item() with { ImageUrl = thumbnail };
        var catalog = Catalog(article);
        using var result = Read(await Request("articles/100", catalog: catalog));
        Assert.Equal(original, result.RootElement.GetProperty("media")[0].GetProperty("media_image")
            .GetProperty("image").GetProperty("uri").GetString());
        Assert.Equal(original, result.RootElement.GetProperty("single_references")[0].GetProperty("reference")
            .GetProperty("game_action_reference").GetProperty("images")[0].GetProperty("uri").GetString());
        using var categories = Read(await Request("categories", catalog: catalog));
        Assert.All(categories.RootElement.GetProperty("values").EnumerateArray(), category =>
            Assert.Equal(original, category.GetProperty("image").GetProperty("uri").GetString()));
        Assert.Equal(thumbnail, catalog.Find("100")!.ImageUrl);
    }

    [Fact]
    public async Task Verified_promotion_preserves_official_original_prices_without_recomputing_the_discount()
    {
        var catalog = Catalog(Item() with { OriginalEuroPrice = "17.49", OriginalOgrinePrice = 8000, DiscountPercent = 43 });
        using var result = Read(await Request("articles/100", catalog: catalog));
        var modes = result.RootElement.GetProperty("payment_modes");
        var coins = modes[0].GetProperty("article_virtual_payment_mode").GetProperty("price");
        Assert.Equal(999, coins.GetProperty("amount").GetInt64());
        Assert.Equal(1749, coins.GetProperty("original_amount").GetInt64());
        var ogrines = modes[1].GetProperty("article_virtual_payment_mode").GetProperty("price");
        Assert.Equal(6000, ogrines.GetProperty("amount").GetInt64());
        Assert.Equal(8000, ogrines.GetProperty("original_amount").GetInt64());
        Assert.Equal(999, catalog.Total([new("100", 1)], ShopCurrency.JondoCoins, DateTimeOffset.UtcNow));
    }

    [Fact]
    public async Task The_subscribe_buttons_category_is_the_subscriptions_one()
    {
        var catalog = ShopCatalog.Parse(JsonSerializer.Serialize(new
        {
            schemaVersion = 1, version = "subscribe", capturedAt = "2026-12-13T00:00:00Z",
            categories = new object[] { new { id = "964", name = "Abonnements" } },
            articles = new[] { Item() with { CategoryIds = ["964"] } }
        }));
        foreach (var route in new[] { "categories/848", "categories/848/promoteGroup" })
            using (Read(await Request(route, catalog: catalog))) { }
        using var page = Read(await Request("catalog-pages:get", "POST", """{"category_id":"848"}""", catalog: catalog));
        Assert.Equal(1, page.RootElement.GetProperty("articles").GetProperty("count").GetInt32());
    }

    [Fact]
    public async Task Category_children_pagination_search_and_home_include_the_same_catalogue()
    {
        var catalog = Catalog(Item(), Item("101") with { Name = "Compagnon", CategoryIds = ["1"] });
        using var categories = Read(await Request("categories", catalog: catalog));
        Assert.Equal(2, categories.RootElement.GetProperty("count").GetInt32());
        var parent = categories.RootElement.GetProperty("values")[0];
        Assert.True(parent.GetProperty("has_children").GetBoolean());
        Assert.All(categories.RootElement.GetProperty("values").EnumerateArray(), category =>
            Assert.Equal(Item().ImageUrl, category.GetProperty("image").GetProperty("uri").GetString()));
        using var page = Read(await Request("catalog-pages:get", "POST",
            """{"limit":1,"page":1,"category_id":"1"}""", catalog: catalog));
        Assert.Equal(2, page.RootElement.GetProperty("articles").GetProperty("count").GetInt32());
        Assert.Single(page.RootElement.GetProperty("articles").GetProperty("values").EnumerateArray());
        Assert.Equal("RelevanceSort", page.RootElement.GetProperty("current_sort").GetProperty("discriminator").GetString());
        using var search = Read(await Request("articles:search", "POST", """{"text":"monture","limit":10}""", catalog: catalog));
        Assert.Equal("100", Assert.Single(search.RootElement.GetProperty("values").EnumerateArray()).GetProperty("id").GetString());
        using var breadcrumb = Read(await Request("articles/100/breadcrumb", catalog: catalog));
        Assert.Equal(new[] { "1", "2" }, breadcrumb.RootElement.GetProperty("categories")
            .EnumerateArray().Select(c => c.GetProperty("id").GetString()).ToArray());
        using var home = Read(await Request("promoteGroup", catalog: catalog));
        var section = Assert.Single(home.RootElement.GetProperty("promote_sections").EnumerateArray());
        Assert.Equal("PromoteSectionArticle", section.GetProperty("discriminator").GetString());
        Assert.Equal(2, section.GetProperty("promote_section_article").GetProperty("targets").GetArrayLength());
    }

    [Theory]
    [InlineData(1, "100")]
    [InlineData(2, "101")]
    [InlineData(3, null)]
    public async Task Native_one_based_pages_keep_small_categories_and_every_article_reachable(int page, string? expectedId)
    {
        var catalog = Catalog(Item(), Item("101"));
        using var native = Read(await Request("catalog-pages:get", "POST",
            JsonSerializer.Serialize(new { limit = 1, page, category_id = "2" }), catalog: catalog));
        using var get = Read(await Request("articles", catalog: catalog,
            query: new() { ["limit"] = "1", ["page"] = page.ToString(), ["category_id"] = "2" }));
        foreach (var list in new[] { native.RootElement.GetProperty("articles"), get.RootElement })
        {
            Assert.Equal(2, list.GetProperty("count").GetInt32());
            var values = list.GetProperty("values").EnumerateArray().ToArray();
            if (expectedId is null) Assert.Empty(values);
            else Assert.Equal(expectedId, Assert.Single(values).GetProperty("id").GetString());
        }
        // Exact first-page shape observed in the real client: limit24/page1. Both entries must render.
        using var first = Read(await Request("catalog-pages:get", "POST",
            """{"limit":24,"page":1,"sort":{"discriminator":"RelevanceSort"},"category_id":"2"}""", catalog: catalog));
        Assert.Equal(2, first.RootElement.GetProperty("articles").GetProperty("values").GetArrayLength());
    }

    [Fact]
    public async Task Unsupported_offers_remain_visible_but_expired_and_unchargeable()
    {
        var catalog = Catalog(Item() with { Enabled = false, DisabledReason = "Contenu absent du client" });
        using var result = Read(await Request("articles/100", catalog: catalog));
        Assert.Equal("Contenu absent du client", result.RootElement.GetProperty("subtitle").GetString());
        Assert.True(result.RootElement.GetProperty("countdown_to").GetDateTimeOffset() < DateTimeOffset.UtcNow);
        Assert.Equal("article_unavailable", Assert.Throws<ShopException>(() =>
            catalog.Total([new("100", 1)], ShopCurrency.JondoCoins, DateTimeOffset.UtcNow)).Code);
    }

    [Theory]
    [InlineData("categories", "POST")]
    [InlineData("articles/100", "POST")]
    [InlineData("catalog-pages:get", "GET")]
    [InlineData("promoteGroup", "DELETE")]
    public async Task Native_routes_reject_incompatible_methods(string route, string method)
    {
        using var result = Read(await Request(route, method), 405);
        Assert.Equal("method_not_allowed", result.RootElement.GetProperty("error").GetString());
    }

    [Theory]
    [InlineData("[]")]
    [InlineData("{")]
    [InlineData("""{"limit":"10"}""")]
    [InlineData("""{"limit":-1}""")]
    [InlineData("""{"page":0}""")]
    [InlineData("""{"limit":1,"limit":100}""")]
    public async Task Malformed_or_ambiguous_request_bodies_fail_as_client_errors(string body)
    {
        var result = await Request("catalog-pages:get", "POST", body);
        Assert.Equal(400, result.StatusCode);
    }

    [Fact]
    public void Native_cart_detail_is_not_a_client_selected_delivery()
    {
        using var body = JsonDocument.Parse("""
            {"cart_details":[{"discriminator":"CartDetailClassicRequest",
              "cart_detail_classic_request":{"article_id":"100","quantity":2,"chosen_references":[]}}]}
            """);
        var line = Assert.Single(ShopHttpApi.ParseLines(body.RootElement));
        Assert.Equal(new ShopLine("100", 2), line);
        using var unsupported = JsonDocument.Parse("""
            {"cart_details":[{"discriminator":"CartDetailClassicRequest",
              "cart_detail_classic_request":{"article_id":"100","quantity":1,"chosen_references":[{"item_id":"999"}]}}]}
            """);
        Assert.Equal("unsupported_choices", Assert.Throws<ShopException>(() =>
            ShopHttpApi.ParseLines(unsupported.RootElement)).Code);
    }

    [Theory]
    [InlineData("GO", "JC", 999, "41", null)]
    [InlineData("OG", "OGR", 6000, "41", null)]
    [InlineData("GO", "EUR", 999, "41", "price_changed")]
    [InlineData("GO", "JC", 1, "41", "price_changed")]
    [InlineData("GO", "JC", 999, "42", "account_mismatch")]
    [InlineData("OC", "EUR", 999, "41", "payment_mode_unavailable")]
    public void Payment_is_bound_to_authenticated_owner_selected_currency_and_server_quote(
        string mode, string currency, long amount, string account, string? error)
    {
        using var request = JsonDocument.Parse(Payment(mode, currency, amount, account));
        void Validate()
        {
            var tender = ShopHttpApi.ParsePayment(request.RootElement, 41);
            long serverPrice = tender == ShopCurrency.JondoCoins ? 999 : 6000;
            ShopHttpApi.ValidateQuotedAmount(request.RootElement, serverPrice, tender);
        }
        if (error is null) Validate();
        else Assert.Equal(error, Assert.Throws<ShopException>(Validate).Code);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Paid_native_retry_recovers_original_receipt_contents_after_catalogue_change_or_removal_and_expiry(bool removeOffer)
    {
        string file = Path.Combine(Path.GetTempPath(), "shop-http-" + Guid.NewGuid().ToString("N") + ".db");
        var connectionString = new SqliteConnectionStringBuilder { DataSource = file, Pooling = false }.ToString();
        try
        {
            using var connection = new SqliteConnection(connectionString);
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = """
                CREATE TABLE Characters(Id INTEGER PRIMARY KEY,AccountId INTEGER NOT NULL);
                CREATE TABLE CharacterItems(Uid INTEGER PRIMARY KEY,CharacterId INTEGER NOT NULL,
                    Gid INTEGER NOT NULL,Quantity INTEGER NOT NULL,Position INTEGER NOT NULL,Effects TEXT);
                INSERT INTO Characters VALUES(501,41);
                INSERT INTO CharacterItems VALUES(101,501,20440,2000,63,'[]');
                """;
            command.ExecuteNonQuery();
            var store = new ShopStore(connectionString, gid => gid == 1523);
            var originalCatalog = Catalog(Item() with { Deliveries = [new() {
                Kind = "item", Gid = 1523, Quantity = 2, Name = "Composant livré" }] });
            using var displayed = Read(await Request("articles/100", catalog: originalCatalog));
            var displayedReference = Assert.Single(displayed.RootElement.GetProperty("single_references").EnumerateArray())
                .GetProperty("reference").GetProperty("game_action_reference");
            Assert.Equal("Composant livré", displayedReference.GetProperty("name").GetString());
            var cart = store.CreateCart(41, 501, [new("100", 1)], originalCatalog);
            var receipt = store.Purchase(41, 501, cart.Id, ShopCurrency.JondoCoins, originalCatalog);
            command.CommandText = "UPDATE ShopCarts SET ExpiresUtc=0;";
            command.ExecuteNonQuery();
            var revised = removeOffer ? Catalog(Item("101") with { OfficialEuroPrice = "17.49" })
                : Catalog(Item() with { Name = "Offre modifiée", OfficialEuroPrice = "17.49",
                    Deliveries = [new() { Kind = "item", Gid = 99999, Quantity = 9, Name = "Nouveau composant" }] });
            using var response = Read(await ShopHttpApi.RespondAsync(Root + "carts/" + cart.Id + "/orders",
                "POST", Payment(), new(), 41, revised, store));
            Assert.Equal(receipt.Id, response.RootElement.GetProperty("id").GetString());
            Assert.Equal(999, response.RootElement.GetProperty("payment").GetProperty("virtual_payment")
                .GetProperty("amount").GetInt64());
            var paidLine = Assert.Single(response.RootElement.GetProperty("order_details").EnumerateArray());
            Assert.Equal("Monture vérifiée", paidLine.GetProperty("article_name").GetString());
            var paidComponent = Assert.Single(paidLine.GetProperty("chosen_references").EnumerateArray());
            Assert.Equal(2, paidComponent.GetProperty("quantity").GetInt64());
            Assert.Equal("Composant livré", paidComponent.GetProperty("name").GetString());
            var paidReference = paidComponent.GetProperty("reference").GetProperty("game_action_reference");
            Assert.Equal("Composant livré", paidReference.GetProperty("name").GetString());
            var paidAction = Assert.Single(paidReference.GetProperty("definition").GetProperty("actions").EnumerateArray());
            Assert.Equal("1523", paidAction.GetProperty("dofus_item_action").GetProperty("item_id").GetString());
            Assert.Equal(1001, store.GetWallet(41, 501).JondoCoins);
            using var acknowledgement = Read(await ShopHttpApi.RespondAsync(
                Root + "payment/providers/ankama/types/goultine:create-payment", "POST",
                JsonSerializer.Serialize(new { order_id = receipt.Id }), new(), 41, revised, store));
            Assert.Equal(receipt.Id, acknowledgement.RootElement.GetProperty("payment_id").GetString());
            using var otherAccount = Read(await ShopHttpApi.RespondAsync(Root + "carts/" + cart.Id + "/orders",
                "POST", Payment(account: "42"), new(), 42, revised, store), 404);
            using var changedTender = Read(await ShopHttpApi.RespondAsync(Root + "carts/" + cart.Id + "/orders",
                "POST", Payment("OG", "OGR", 6000), new(), 41, revised, store), 409);
            Assert.Equal("payment_mode_mismatch", changedTender.RootElement.GetProperty("error").GetString());
            command.CommandText = "SELECT COUNT(*) FROM ShopOrders;";
            Assert.Equal(1L, (long)command.ExecuteScalar()!);
            command.CommandText = "SELECT COUNT(*) FROM AccountGifts;";
            Assert.Equal(1L, (long)command.ExecuteScalar()!);
            command.CommandText = "SELECT Title FROM AccountGifts;";
            Assert.Equal("Composant livré", (string)command.ExecuteScalar()!);
            command.CommandText = "SELECT Quantity FROM AccountGifts;";
            Assert.Equal(2L, (long)command.ExecuteScalar()!);
        }
        finally
        {
            foreach (var suffix in new[] { "", "-wal", "-shm" })
                try { File.Delete(file + suffix); } catch { }
        }
    }
}
