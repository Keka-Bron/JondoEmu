using System.Globalization;
using System.Text.Json;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Microsoft.Data.Sqlite;
using Xunit;

namespace Jondo.Unity.Tests.Economy;

/// <summary>Separate tiny databases exercise the actual purchase transaction, never a player's inventory.</summary>
public sealed class ShopStoreTests : IDisposable
{
    private readonly string _file = Path.Combine(Path.GetTempPath(), "jondo-shop-" + Guid.NewGuid().ToString("N") + ".db");
    private readonly string _connection;
    private readonly ShopStore _store;
    private const long Account = 41, Other = 42, Character = 501, OtherCharacter = 502;
    private const int Rune = 1523;

    public ShopStoreTests()
    {
        _connection = new SqliteConnectionStringBuilder { DataSource = _file, Pooling = false, DefaultTimeout = 10 }.ToString();
        _store = new ShopStore(_connection, gid => gid == Rune,
            _ => new DateTimeOffset(2030, 1, 1, 0, 0, 0, TimeSpan.Zero));
        Execute("""
            CREATE TABLE Characters(Id INTEGER PRIMARY KEY,AccountId INTEGER NOT NULL);
            CREATE TABLE CharacterItems(Uid INTEGER PRIMARY KEY,CharacterId INTEGER NOT NULL,
                Gid INTEGER NOT NULL,Quantity INTEGER NOT NULL,Position INTEGER NOT NULL,Effects TEXT);
            INSERT INTO Characters VALUES(501,41),(502,42);
            INSERT INTO CharacterItems VALUES(101,501,20440,500,63,'[]'),(102,501,20440,700,63,'[]'),
                (103,502,20440,5000,63,'[]');
            """);
    }

    private SqliteConnection Open()
    {
        var connection = new SqliteConnection(_connection);
        connection.Open();
        return connection;
    }
    private void Execute(string sql)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }
    private long Number(string sql)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        return Convert.ToInt64(command.ExecuteScalar() ?? 0L);
    }
    private static ShopArticle Item(string id = "100", string euro = "9.99", long? ogrines = 6000) => new()
    {
        Id = id, Name = "Verified item", CategoryIds = ["1"], OfficialEuroPrice = euro,
        OgrinePrice = ogrines, Enabled = true, Deliveries = [new() { Kind = "item", Gid = Rune, Quantity = 1 }]
    };
    private static ShopCatalog Catalog(params ShopArticle[] articles) => ShopCatalog.Parse(JsonSerializer.Serialize(new
    {
        schemaVersion = 1, version = "test", capturedAt = "2026-12-13T00:00:00Z",
        categories = new[] { new { id = "1", name = "Items" } }, articles
    }));
    private ShopCart Cart(ShopCatalog catalog, string id = "100", long account = Account, long character = Character)
        => _store.CreateCart(account, character, [new(id, 1)], catalog);
    private static void Error(string expected, Action action)
        => Assert.Equal(expected, Assert.Throws<ShopException>(action).Code);

    private static string ConfirmedPayment(ShopCurrency currency, long amount, IReadOnlyList<ShopLine>? lines)
    {
        var body = new Dictionary<string, object?>
        {
            ["account_id"] = Account.ToString(CultureInfo.InvariantCulture),
            ["payment"] = new { discriminator = "VIRTUAL", virtual_payment_request = new {
                payment_mode_id = currency == ShopCurrency.JondoCoins ? "GO" : "OG", amount,
                currency = currency == ShopCurrency.JondoCoins ? "JC" : "OGR" } },
            ["options"] = Array.Empty<object>()
        };
        if (lines is not null)
            body["confirmed_lines"] = lines.Select(line => new { article_id = line.ArticleId, quantity = line.Quantity }).ToArray();
        return JsonSerializer.Serialize(body);
    }

    [Theory]
    [InlineData(false, (int)ShopCurrency.JondoCoins)]
    [InlineData(true, (int)ShopCurrency.JondoCoins)]
    [InlineData(false, (int)ShopCurrency.Ogrines)]
    [InlineData(true, (int)ShopCurrency.Ogrines)]
    public void Cart_changed_after_http_quote_validation_cannot_change_charge_or_contents(
        bool samePrice, int currencyValue)
    {
        var currency = (ShopCurrency)currencyValue;
        var replacement = Item("101", samePrice ? "9.99" : "4.99", samePrice ? 6000 : 3000) with
        { Deliveries = [new() { Kind = "item", Gid = Rune, Quantity = 2 }] };
        var catalog = Catalog(Item(), replacement);
        var quoted = Cart(catalog);
        Execute("INSERT INTO AccountShopWallets(AccountId,Ogrines) VALUES(41,20000);");
        long confirmedAmount = catalog.Total(quoted.Lines, currency, DateTimeOffset.UtcNow);
        using var request = JsonDocument.Parse(ConfirmedPayment(currency, confirmedAmount, quoted.Lines));
        ShopHttpApi.ValidateConfirmedLines(request.RootElement, quoted);
        ShopHttpApi.ValidateQuotedAmount(request.RootElement, confirmedAmount, currency);

        // Deterministic interleaving: the HTTP quote was accepted, then a different request
        // updated the same persisted cart before the purchase acquired its write transaction.
        var updated = _store.UpdateCart(Account, quoted.Id, [new("101", 1)], catalog);
        long updatedAmount = catalog.Total(updated.Lines, currency, DateTimeOffset.UtcNow);
        if (samePrice) Assert.Equal(confirmedAmount, updatedAmount);
        else Assert.NotEqual(confirmedAmount, updatedAmount);
        Error("cart_changed", () => _store.Purchase(Account, Character, quoted.Id, currency,
            catalog, quoted, confirmedAmount));
        Assert.Equal(new ShopWallet(1200, 20000), _store.GetWallet(Account, Character));
        Assert.Null(_store.GetCart(Account, quoted.Id).OrderId);
        Assert.Equal(0, Number("SELECT COUNT(*) FROM ShopOrders;"));
        Assert.Equal(0, Number("SELECT COUNT(*) FROM AccountGifts;"));

        // A fresh confirmation of the new contents succeeds, proving that the rejection
        // came from the stale quote rather than missing funds or unavailable delivery.
        var order = _store.Purchase(Account, Character, updated.Id, currency, catalog, updated, updatedAmount);
        Assert.Equal(updatedAmount, order.Amount);
        Assert.Equal("101", Assert.Single(order.Lines).ArticleId);
        Assert.Equal(2, Number("SELECT Quantity FROM AccountGifts WHERE AccountId=41;"));
        Assert.Equal(new ShopWallet(currency == ShopCurrency.JondoCoins ? 1200 - updatedAmount : 1200,
            currency == ShopCurrency.Ogrines ? 20000 - updatedAmount : 20000), _store.GetWallet(Account, Character));
    }

    [Fact]
    public void Checkout_rejects_a_foreign_snapshot_and_a_changed_confirmed_amount_without_debit()
    {
        var catalog = Catalog(Item());
        var own = Cart(catalog);
        var foreign = Cart(catalog, account: Other, character: OtherCharacter);
        Error("cart_changed", () => _store.Purchase(Account, Character, own.Id, ShopCurrency.JondoCoins,
            catalog, foreign, 999));
        Error("price_changed", () => _store.Purchase(Account, Character, own.Id, ShopCurrency.JondoCoins,
            catalog, own, 998));
        Assert.Equal(1200, _store.GetWallet(Account, Character).JondoCoins);
        Assert.Equal(5000, _store.GetWallet(Other, OtherCharacter).JondoCoins);
        Assert.Equal(0, Number("SELECT COUNT(*) FROM ShopOrders;"));
        Assert.Equal(0, Number("SELECT COUNT(*) FROM AccountGifts;"));
    }

    [Fact]
    public void Paid_receipt_is_recovered_before_a_stale_content_snapshot_without_another_delivery()
    {
        var catalog = Catalog(Item(), Item("101") with
        { Deliveries = [new() { Kind = "item", Gid = Rune, Quantity = 2 }] });
        var stale = Cart(catalog);
        var confirmed = _store.UpdateCart(Account, stale.Id, [new("101", 1)], catalog);
        var paid = _store.Purchase(Account, Character, confirmed.Id, ShopCurrency.JondoCoins, catalog, confirmed, 999);
        Execute("UPDATE ShopCarts SET ExpiresUtc=0;");
        var changedCatalogue = Catalog(Item("999", "17.49"));
        var retried = _store.Purchase(Account, Character, stale.Id, ShopCurrency.JondoCoins,
            changedCatalogue, stale, 999);
        Assert.True(retried.Replayed);
        Assert.Equal(paid.Id, retried.Id);
        Assert.Equal("101", Assert.Single(retried.Lines).ArticleId);
        Assert.Equal(999, retried.Amount);
        Error("price_changed", () => _store.Purchase(Account, Character, stale.Id, ShopCurrency.JondoCoins,
            changedCatalogue, stale, 998));
        Error("order_payment_conflict", () => _store.Purchase(Account, Character, stale.Id, ShopCurrency.Ogrines,
            changedCatalogue, stale, 999));
        Assert.Equal(201, _store.GetWallet(Account, Character).JondoCoins);
        Assert.Equal(1, Number("SELECT COUNT(*) FROM ShopOrders;"));
        Assert.Equal(1, Number("SELECT COUNT(*) FROM AccountGifts;"));
        Assert.Equal(2, Number("SELECT Quantity FROM AccountGifts;"));
    }

    [Theory]
    [InlineData("missing", 400, "cart_confirmation_required")]
    [InlineData("article", 409, "cart_changed")]
    [InlineData("quantity", 409, "cart_changed")]
    public async Task Http_checkout_requires_the_contents_shown_by_the_client_confirmation(
        string change, int status, string error)
    {
        var catalog = Catalog(Item(), Item("101") with
        { Deliveries = [new() { Kind = "item", Gid = Rune, Quantity = 2 }] });
        var quoted = Cart(catalog);
        if (change == "article")
            _store.UpdateCart(Account, quoted.Id, [new("101", 1)], catalog);
        IReadOnlyList<ShopLine>? displayed = change == "missing" ? null
            : change == "quantity" ? [new("100", 2)] : quoted.Lines;
        var response = await ShopHttpApi.RespondAsync(
            "/json/Shop/v1/fr/shops/DOFUS_UNITY_INGAME/carts/" + quoted.Id + "/orders", "POST",
            ConfirmedPayment(ShopCurrency.JondoCoins, 999, displayed), new(), Account, catalog, _store);
        Assert.Equal(status, response.StatusCode);
        using var body = JsonDocument.Parse(response.Json);
        Assert.Equal(error, body.RootElement.GetProperty("error").GetString());
        Assert.Equal(1200, _store.GetWallet(Account, Character).JondoCoins);
        Assert.Equal(0, Number("SELECT COUNT(*) FROM ShopOrders;"));
        Assert.Equal(0, Number("SELECT COUNT(*) FROM AccountGifts;"));
    }

    [Theory]
    [InlineData("9.99", 999)]
    [InlineData("17.49", 1749)]
    [InlineData("20.00", 2000)]
    [InlineData("0.01", 1)]
    public void Euro_prices_are_exact_integer_coins(string euro, long coins)
        => Assert.Equal(coins, ShopArticle.EuroToCoins(euro));

    [Theory]
    [InlineData("9.999")]
    [InlineData("-1")]
    [InlineData("0")]
    [InlineData("9,99")]
    [InlineData("NaN")]
    public void Unverified_or_fractional_coin_prices_are_not_sellable(string value)
        => Assert.Throws<InvalidDataException>(() => ShopArticle.EuroToCoins(value));

    [Fact]
    public void Coins_from_multiple_owned_bag_stacks_pay_the_server_price_and_create_one_gift()
    {
        var catalog = Catalog(Item());
        var cart = Cart(catalog);
        var order = _store.Purchase(Account, Character, cart.Id, ShopCurrency.JondoCoins, catalog);
        Assert.Equal(999, order.Amount);
        Assert.Equal(999, Assert.Single(order.Lines).UnitPrice);
        Assert.Equal(1, Assert.Single(order.Lines).Quantity);
        Assert.Equal(new ShopWallet(201, 0), _store.GetWallet(Account, Character));
        Assert.Equal(new ShopWallet(5000, 0), _store.GetWallet(Other, OtherCharacter));
        Assert.Single(order.GiftIds);
        Assert.Equal(1, Number("SELECT SUM(Quantity) FROM AccountGifts WHERE AccountId=41;"));
        Assert.Equal(0, Number("SELECT COUNT(*) FROM CharacterItems WHERE Uid=101;"));
        Assert.Equal(201, Number("SELECT Quantity FROM CharacterItems WHERE Uid=102;"));
        Assert.Equal(order.Id, _store.GetCart(Account, cart.Id).OrderId);
        Assert.Equal(order.Id, _store.GetOrder(Account, order.Id).Id);
        Error("order_not_found", () => _store.GetOrder(Other, order.Id));
    }

    [Fact]
    public async Task Simultaneous_retries_have_one_receipt_one_debit_and_one_delivery()
    {
        var catalog = Catalog(Item());
        var cart = Cart(catalog);
        var receipts = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => Task.Run(
            () => _store.Purchase(Account, Character, cart.Id, ShopCurrency.JondoCoins, catalog))));
        Assert.Single(receipts.Select(r => r.Id).Distinct());
        Assert.Single(receipts, r => !r.Replayed);
        Assert.Equal(201, _store.GetWallet(Account, Character).JondoCoins);
        Assert.Equal(1, Number("SELECT COUNT(*) FROM ShopOrders;"));
        Assert.Equal(1, Number("SELECT COUNT(*) FROM AccountGifts;"));
        Error("order_payment_conflict",
            () => _store.Purchase(Account, Character, cart.Id, ShopCurrency.Ogrines, catalog));
    }

    [Fact]
    public async Task Different_carts_cannot_overspend_the_same_coin_stacks()
    {
        var catalog = Catalog(Item());
        var carts = new[] { Cart(catalog), Cart(catalog) };
        async Task<string> Buy(ShopCart cart) => await Task.Run(() =>
        {
            try { _store.Purchase(Account, Character, cart.Id, ShopCurrency.JondoCoins, catalog); return "ok"; }
            catch (ShopException ex) { return ex.Code; }
        });
        var result = await Task.WhenAll(carts.Select(Buy));
        Assert.Contains("ok", result);
        Assert.Contains("insufficient_jondo_coins", result);
        Assert.Equal(201, _store.GetWallet(Account, Character).JondoCoins);
        Assert.Equal(1, Number("SELECT COUNT(*) FROM AccountGifts;"));
    }

    [Fact]
    public void Ogrine_packs_credit_a_persistent_account_wallet_and_ogrine_purchases_keep_the_official_price()
    {
        Execute("UPDATE CharacterItems SET Quantity=4300 WHERE Uid=102;");
        var pack = new ShopArticle
        {
            Id = "101", Name = "13000 Ogrines", CategoryIds = ["1"], OfficialEuroPrice = "20.00",
            Enabled = true, Deliveries = [new() { Kind = "ogrines", Quantity = 13000 }]
        };
        var catalog = Catalog(Item(), pack);
        var packCart = Cart(catalog, "101");
        var first = _store.Purchase(Account, Character, packCart.Id, ShopCurrency.JondoCoins, catalog);
        Assert.Empty(first.GiftIds);
        Assert.Equal(13000, first.GrantedOgrines);
        Assert.Equal(new ShopWallet(2800, 13000), _store.GetWallet(Account, Character));
        Assert.True(_store.Purchase(Account, Character, packCart.Id, ShopCurrency.JondoCoins, catalog).Replayed);
        var itemCart = Cart(catalog);
        var second = _store.Purchase(Account, Character, itemCart.Id, ShopCurrency.Ogrines, catalog);
        Assert.Equal(6000, second.Amount);
        Assert.Equal(new ShopWallet(2800, 7000), new ShopStore(_connection, _ => true).GetWallet(Account, Character));
        Assert.Equal(1, Number("SELECT COUNT(*) FROM AccountGifts;"));
        Error("payment_mode_unavailable", () => _store.Purchase(Account, Character,
            Cart(catalog, "101").Id, ShopCurrency.Ogrines, catalog));
        Assert.Equal(0, _store.GetWallet(Other).Ogrines);
    }

    [Fact]
    public void Delivery_failure_rolls_back_debit_order_and_gift_then_allows_a_safe_retry()
    {
        var catalog = Catalog(Item());
        var cart = Cart(catalog);
        Execute("""
            CREATE TRIGGER reject_test_gift BEFORE INSERT ON AccountGifts
            BEGIN SELECT RAISE(ABORT,'forced delivery failure'); END;
            """);
        Error("storage_unavailable",
            () => _store.Purchase(Account, Character, cart.Id, ShopCurrency.JondoCoins, catalog));
        Assert.Equal(1200, _store.GetWallet(Account, Character).JondoCoins);
        Assert.Null(_store.GetCart(Account, cart.Id).OrderId);
        Assert.Equal(0, Number("SELECT COUNT(*) FROM ShopOrders;"));
        Assert.Equal(0, Number("SELECT COUNT(*) FROM ShopOrderLines;"));
        Assert.Equal(0, Number("SELECT COUNT(*) FROM AccountGifts;"));
        Execute("DROP TRIGGER reject_test_gift;");
        Assert.Single(_store.Purchase(Account, Character, cart.Id, ShopCurrency.JondoCoins, catalog).GiftIds);
    }

    [Fact]
    public void Quotas_and_stock_are_checked_inside_the_same_transaction_as_payment()
    {
        var catalog = Catalog(Item() with { Stock = 1, PerAccountLimit = 1 });
        _store.Purchase(Account, Character, Cart(catalog).Id, ShopCurrency.JondoCoins, catalog);
        Error("out_of_stock", () => _store.Purchase(Other, OtherCharacter,
            Cart(catalog, account: Other, character: OtherCharacter).Id, ShopCurrency.JondoCoins, catalog));
        Assert.Equal(5000, _store.GetWallet(Other, OtherCharacter).JondoCoins);
        var quota = Catalog(Item() with { PerAccountLimit = 1 });
        var second = Cart(quota);
        Error("account_purchase_limit", () => _store.Purchase(Account, Character, second.Id, ShopCurrency.JondoCoins, quota));
    }

    [Fact]
    public void Account_ownership_quantity_unknown_items_and_catalogue_changes_fail_without_payment()
    {
        var catalog = Catalog(Item() with { MaxQuantity = 2 });
        Error("character_not_owned", () => _store.CreateCart(Account, OtherCharacter, [new("100", 1)], catalog));
        Error("invalid_quantity", () => _store.CreateCart(Account, Character, [new("100", 0)], catalog));
        Error("quantity_limit", () => _store.CreateCart(Account, Character, [new("100", 3)], catalog));
        Error("invalid_quantity", () => _store.CreateCart(Account, Character, [new("100", 1), new("100", 1)], catalog));
        Error("article_unavailable", () => _store.CreateCart(Account, Character, [new("999", 1)], catalog));
        var cart = Cart(catalog);
        Error("cart_not_found", () => _store.GetCart(Other, cart.Id));
        Error("cart_not_found", () => _store.Purchase(Other, OtherCharacter, cart.Id, ShopCurrency.JondoCoins, catalog));
        var revised = Catalog(Item() with { OfficialEuroPrice = "10.99" });
        Error("catalogue_changed", () => _store.Purchase(Account, Character, cart.Id, ShopCurrency.JondoCoins, revised));
        var missing = Catalog(Item() with { Deliveries = [new() { Kind = "item", Gid = 999999, Quantity = 1 }] });
        Error("delivery_unavailable", () => _store.Purchase(Account, Character, Cart(missing).Id, ShopCurrency.JondoCoins, missing));
        Assert.Equal(1200, _store.GetWallet(Account, Character).JondoCoins);
        Assert.Equal(0, Number("SELECT COUNT(*) FROM AccountGifts;"));
    }

    [Fact]
    public void Expired_carts_and_scheduled_offers_cannot_be_charged()
    {
        var catalog = Catalog(Item());
        var cart = Cart(catalog);
        Execute("UPDATE ShopCarts SET ExpiresUtc=0;");
        Error("cart_expired", () => _store.Purchase(Account, Character, cart.Id, ShopCurrency.JondoCoins, catalog));
        var expired = Catalog(Item() with { AvailableUntil = DateTimeOffset.UtcNow.AddMinutes(-1) });
        Error("article_unavailable", () => Cart(expired));
        var future = Catalog(Item() with { AvailableFrom = DateTimeOffset.UtcNow.AddDays(1) });
        Error("article_unavailable", () => Cart(future));
        Assert.Equal(1200, _store.GetWallet(Account, Character).JondoCoins);
    }

    [Fact]
    public void Subscription_extension_and_bundled_gift_commit_together_and_replay_once()
    {
        var article = Item() with
        {
            Deliveries = [new() { Kind = "item", Gid = Rune, Quantity = 1 },
                new() { Kind = "subscriptionDays", Quantity = 30 }]
        };
        var catalog = Catalog(article);
        var cart = Cart(catalog);
        var order = _store.Purchase(Account, Character, cart.Id, ShopCurrency.JondoCoins, catalog);
        Assert.Equal(30, order.SubscriptionDays);
        Assert.Single(order.GiftIds);
        Assert.Equal(new DateTimeOffset(2030, 1, 31, 0, 0, 0, TimeSpan.Zero),
            DateTimeOffset.Parse(_store.SubscriptionEnd(Account, ""), CultureInfo.InvariantCulture));
        _store.Purchase(Account, Character, cart.Id, ShopCurrency.JondoCoins, catalog);
        Assert.Equal(new DateTimeOffset(2030, 1, 31, 0, 0, 0, TimeSpan.Zero),
            DateTimeOffset.Parse(_store.SubscriptionEnd(Account, ""), CultureInfo.InvariantCulture));
        const string farther = "2031-01-01T00:00:00+00:00";
        Assert.Equal(farther, _store.SubscriptionEnd(Account, farther));
    }


    [Fact]
    public void Trusted_free_offers_have_a_real_zero_price_and_a_transactional_account_limit()
    {
        Execute("DELETE FROM CharacterItems WHERE CharacterId=501;");
        var free = Item() with { OfficialEuroPrice = "0.00", OgrinePrice = null, IsFree = true,
            MaxQuantity = 1, PerAccountLimit = 1 };
        var catalog = Catalog(free);
        var order = _store.Purchase(Account, Character, Cart(catalog).Id, ShopCurrency.JondoCoins, catalog);
        Assert.Equal(0, order.Amount);
        Assert.Single(order.GiftIds);
        Assert.Equal(0, _store.GetWallet(Account, Character).JondoCoins);
        Error("account_purchase_limit", () => _store.Purchase(Account, Character,
            Cart(catalog).Id, ShopCurrency.JondoCoins, catalog));
        Assert.Throws<InvalidDataException>(() => Catalog(free with { PerAccountLimit = null }));
        Assert.Throws<InvalidDataException>(() => Catalog(free with { MaxQuantity = 2 }));
        Assert.NotNull(Catalog(free with { Enabled = false, OfficialEuroPrice = null, PerAccountLimit = null }));
    }

    [Fact]
    public void Verified_binding_metadata_is_persisted_with_the_paid_gift()
    {
        var catalog = Catalog(Item() with
        {
            Deliveries = [new() { Kind = "item", Gid = Rune, Quantity = 1, BindingDays = 62 }]
        });
        var order = _store.Purchase(Account, Character, Cart(catalog).Id, ShopCurrency.JondoCoins, catalog);
        Assert.Equal(62, Number("SELECT BindingDays FROM AccountGifts WHERE AccountId=41;"));
        Assert.Equal(0, Number("SELECT AccountBound FROM AccountGifts WHERE AccountId=41;"));
        Assert.Equal(62, Assert.Single(Assert.Single(order.Lines).Deliveries).BindingDays);
    }

    [Fact]
    public void Promotions_preserve_the_official_rounded_price_and_validate_original_amounts()
    {
        var discounted = Item() with { OfficialEuroPrice = "1.80", OriginalEuroPrice = "3.00",
            OgrinePrice = 1200, OriginalOgrinePrice = 2000, DiscountPercent = 40 };
        var catalog = Catalog(discounted);
        Assert.Equal(180, catalog.Find("100")!.JondoCoinPrice);
        Assert.Equal(300, catalog.Find("100")!.OriginalJondoCoinPrice);
        Assert.Throws<InvalidDataException>(() => Catalog(discounted with { OriginalEuroPrice = "1.00" }));
        Assert.Throws<InvalidDataException>(() => Catalog(discounted with { DiscountPercent = 101 }));
        Assert.Throws<InvalidDataException>(() => Catalog(discounted with { OriginalOgrinePrice = 1100 }));
        Assert.Throws<InvalidDataException>(() => Catalog(Item() with { Id = "not-numeric" }));
    }

    [Fact]
    public void Haven_bag_unlocks_import_existing_decorations_and_refuse_a_second_theme_purchase()
    {
        Execute("""
            CREATE TABLE HavenBag(CharacterId INTEGER PRIMARY KEY,ThemeId INTEGER);
            CREATE TABLE HavenBagRooms(CharacterId INTEGER,RoomId INTEGER,ThemeId INTEGER);
            CREATE TABLE HavenBagFurniture(CharacterId INTEGER,ThemeId INTEGER,Cell INTEGER,TypeId INTEGER);
            INSERT INTO HavenBag VALUES(501,5);
            INSERT INTO HavenBagRooms VALUES(501,0,3),(501,3,4);
            INSERT INTO HavenBagFurniture VALUES(501,10,99,123);
            UPDATE CharacterItems SET Quantity=4500 WHERE Uid=102;
            """);
        var store = new ShopStore(_connection, _ => true, themeExists: theme => theme == 53);
        var catalog = Catalog(Item() with { Deliveries = [new() { Kind = "havenbagTheme", Gid = 53, Quantity = 1 }] });
        var cart = store.CreateCart(Account, Character, [new("100", 1)], catalog);
        var order = store.Purchase(Account, Character, cart.Id, ShopCurrency.JondoCoins, catalog);
        Assert.Empty(order.GiftIds);
        Assert.Equal(4, Number("SELECT Rooms FROM AccountHavenBagAccess WHERE AccountId=41;"));
        Assert.Equal(5, Number("SELECT COUNT(*) FROM AccountHavenBagThemes WHERE AccountId=41;"));
        Assert.Equal(1, Number("SELECT COUNT(*) FROM AccountHavenBagThemes WHERE AccountId=41 AND ThemeId=53;"));
        Assert.Equal(1, Number("SELECT COUNT(*) FROM HavenBagFurniture WHERE CharacterId=501;"));
        Assert.Equal(2, Number("SELECT COUNT(*) FROM HavenBagRooms WHERE CharacterId=501;"));
        var next = store.CreateCart(Account, Character, [new("100", 1)], catalog);
        Error("already_owned", () => store.Purchase(Account, Character, next.Id, ShopCurrency.JondoCoins, catalog));
        Assert.Equal(4001, store.GetWallet(Account, Character).JondoCoins);
        Assert.Equal(0, Number("SELECT COUNT(*) FROM AccountHavenBagThemes WHERE AccountId=42;"));
    }

    [Fact]
    public void Haven_bag_rooms_start_at_two_are_account_wide_and_never_exceed_twenty()
    {
        var catalog = Catalog(Item() with { OfficialEuroPrice = "0.01", OgrinePrice = null,
            Deliveries = [new() { Kind = "havenbagRooms", Quantity = 1 }] });
        var cart = _store.CreateCart(Account, Character, [new("100", 18)], catalog);
        _store.Purchase(Account, Character, cart.Id, ShopCurrency.JondoCoins, catalog);
        Assert.Equal(20, Number("SELECT Rooms FROM AccountHavenBagAccess WHERE AccountId=41;"));
        Assert.Equal(1182, _store.GetWallet(Account, Character).JondoCoins);
        Error("havenbag_room_limit", () => _store.Purchase(Account, Character,
            Cart(catalog).Id, ShopCurrency.JondoCoins, catalog));
        Assert.Equal(1182, _store.GetWallet(Account, Character).JondoCoins);
        Assert.Equal(0, Number("SELECT COUNT(*) FROM AccountGifts;"));
        Assert.Equal(1, Number("SELECT COUNT(*) FROM ShopOrders;"));
    }

    [Fact]
    public void Native_shop_spends_linked_ogrines_first_without_leaving_retradeable_balance()
    {
        var catalog = Catalog(Item());
        _ = _store.GetWallet(Account, Character); // initialize account and BaK ledger schemas
        Execute("""
            INSERT INTO AccountShopWallets(AccountId,Ogrines) VALUES(41,8000);
            INSERT INTO BakLinkedOgrineLots(AccountId,Remaining,CreatedUtc,ExpiresUtc)
            VALUES(41,6000,1893456000,1893542400);
            """);
        var cart = Cart(catalog);
        var order = _store.Purchase(Account, Character, cart.Id, ShopCurrency.Ogrines,
            catalog, cart, 6000);
        Assert.Equal(ShopCurrency.Ogrines, order.Currency);
        Assert.Equal(2000, _store.GetWallet(Account, Character).Ogrines);
        Assert.Equal(0, Number("SELECT Remaining FROM BakLinkedOgrineLots WHERE AccountId=41"));
        Assert.Equal(1, Number("SELECT COUNT(*) FROM ShopOrders WHERE AccountId=41"));
        Assert.Equal(1, Number("SELECT COUNT(*) FROM AccountGifts WHERE AccountId=41"));
    }

    [Fact]
    public void Native_shop_rejects_expired_linked_ogrines_even_if_the_stored_balance_is_nonzero()
    {
        var catalog = Catalog(Item());
        _ = _store.GetWallet(Account, Character);
        Execute("""
            INSERT INTO AccountShopWallets(AccountId,Ogrines) VALUES(41,6000);
            INSERT INTO BakLinkedOgrineLots(AccountId,Remaining,CreatedUtc,ExpiresUtc)
            VALUES(41,6000,1700000000,1700086400);
            """);
        Assert.Equal(0, _store.GetWallet(Account, Character).Ogrines);
        Error("insufficient_ogrines", () => _store.Purchase(Account, Character,
            Cart(catalog).Id, ShopCurrency.Ogrines, catalog));
        Assert.Equal(0, Number("SELECT COUNT(*) FROM ShopOrders WHERE AccountId=41"));
        Assert.Equal(0, Number("SELECT COUNT(*) FROM AccountGifts WHERE AccountId=41"));
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        foreach (string suffix in new[] { "", "-wal", "-shm" })
            try { File.Delete(_file + suffix); } catch { }
    }
}
