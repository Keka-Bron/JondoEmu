using System.Collections.Specialized;
using System.Text.Json;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Microsoft.Data.Sqlite;
using Xunit;

namespace Jondo.Unity.Tests.Economy;

/// <summary>Real SQLite atomicity, three invented accounts, no production data or live sessions.</summary>
public sealed class BakExchangeTests : IDisposable
{
    private readonly string _dbFile = Path.Combine(Path.GetTempPath(), "bak-qa-" + Guid.NewGuid().ToString("N") + ".db");
    private readonly string _connection;
    private readonly BakExchangeStore _store;
    private long _time = 1_798_000_000L;
    private const long World = 290;
    private const long Seller = 41, Buyer = 42, Intruder = 43;
    private const long SellerChar = 501, BuyerChar = 502;
    public BakExchangeTests()
    {
        _connection = new SqliteConnectionStringBuilder
        {
            DataSource = _dbFile, Pooling = false, DefaultTimeout = 5
        }.ToString();
        _store = new BakExchangeStore(_connection, () => _time);
        Exec("""
            CREATE TABLE Characters(Id INTEGER PRIMARY KEY,AccountId INTEGER NOT NULL,
                ServerId INTEGER NOT NULL,Kamas INTEGER NOT NULL);
            CREATE TABLE AccountShopWallets(AccountId INTEGER PRIMARY KEY,Ogrines INTEGER NOT NULL);
            INSERT INTO Characters VALUES
                (501,41,290,3000000),(502,42,290,3000000),(503,43,290,3000000);
            INSERT INTO AccountShopWallets VALUES(41,10000),(42,0),(43,10000);
            """);
    }
    private SqliteConnection Open()
    {
        var c = new SqliteConnection(_connection);
        c.Open();
        return c;
    }
    private void Exec(string sql)
    {
        using var c = Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = sql;
        cmd.ExecuteNonQuery();
    }
    private long Count(string sql)
    {
        using var c = Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = sql;
        return Convert.ToInt64(cmd.ExecuteScalar() ?? 0L);
    }
    private static void Fails(string code, Action run) =>
        Assert.Equal(code, Assert.Throws<ShopException>(run).Code);

    [Fact]
    public void Player_funded_bid_matching_deducts_escrow_exactly_once_and_credits_linked_ogrines()
    {
        var deposit = _store.TransferKamas(Buyer, World, BuyerChar, 1_000_000, deposit: true);
        Assert.Equal(1_000_000, deposit.Kamas);
        Assert.Equal(2_000_000, Count("SELECT Kamas FROM Characters WHERE Id=502"));
        var bid = _store.CreateBid(Seller, World, true, 1_000, 500_000, 500);
        Assert.Equal("ACTIVE", bid.Status);
        Assert.Equal(9_000, Count("SELECT Ogrines FROM AccountShopWallets WHERE AccountId=41"));
        Assert.Equal(new BakOfferSnapshot(1000, 500000, 500),
            Assert.Single(_store.Offers(World, true)));
        var rates = _store.Rates(World);
        Assert.Equal(500, rates.OgrinesForKamas);
        Assert.Equal(0, rates.KamasForOgrines);
        Assert.Equal(0, rates.Average);

        var bought = Assert.Single(_store.Buy(Buyer, World, true, 1000, 500000, 500));
        Assert.Equal(bid.Id, bought.Bid.Id);
        Assert.Equal("SOLD", bought.Bid.Status);
        Assert.Equal(500_000, _store.Buffer(Seller, World).Kamas);
        Assert.Equal(500_000, _store.Buffer(Buyer, World).Kamas);
        Assert.Equal(1_000, Count("SELECT Ogrines FROM AccountShopWallets WHERE AccountId=42"));
        Assert.Equal(1_000, Count("SELECT Remaining FROM BakLinkedOgrineLots WHERE AccountId=42"));
        Assert.Equal(500, _store.Rates(World).Average);
        Assert.Empty(_store.Offers(World, true));

        // Lost HTTP response: same pending request within the replay period is a pure read.
        var replay = Assert.Single(_store.Buy(Buyer, World, true, 1000, 500000, 500));
        Assert.Equal(bought.Id, replay.Id);
        Assert.Equal(1, Count("SELECT COUNT(*) FROM BakSales"));
        Assert.Equal(1_000, Count("SELECT Ogrines FROM AccountShopWallets WHERE AccountId=42"));
        Assert.Equal(500_000, _store.Buffer(Seller, World).Kamas);
    }

    [Fact]
    public void Linked_ogrines_can_be_spent_in_shop_but_never_resold_and_expire_after_90_days()
    {
        _store.TransferKamas(Buyer, World, BuyerChar, 500_000, true);
        _store.CreateBid(Seller, World, true, 1000, 500000, 500);
        _store.Buy(Buyer, World, true, 1000, 500000, 500);
        Fails("insufficient_unlinked_ogrines",
            () => _store.CreateBid(Buyer, World, true, 1000, 500000, 500));
        using (var db = Open())
        using (var tx = db.BeginTransaction())
        {
            BakOgrineLedger.SpendForShop(db, tx, Buyer, 300, _time);
            tx.Commit();
        }
        Assert.Equal(700, Count("SELECT Ogrines FROM AccountShopWallets WHERE AccountId=42"));
        Assert.Equal(700, Count("SELECT Remaining FROM BakLinkedOgrineLots WHERE AccountId=42"));
        _time += 91 * 86400L;
        using (var db = Open())
        {
            Assert.Equal(0, BakOgrineLedger.EffectiveBalance(db, null, Buyer, _time));
            using var tx = db.BeginTransaction();
            BakOgrineLedger.Expire(db, tx, Buyer, _time);
            tx.Commit();
        }
        Assert.Equal(0, Count("SELECT Ogrines FROM AccountShopWallets WHERE AccountId=42"));
        Assert.Equal(0, Count("SELECT COUNT(*) FROM BakLinkedOgrineLots WHERE AccountId=42"));
    }

    [Fact]
    public void Partial_fill_and_cancel_refund_only_unfilled_escrow()
    {
        _store.CreateBid(Seller, World, true, 2000, 1000000, 500);
        _store.TransferKamas(Buyer, World, BuyerChar, 500000, true);
        _store.Buy(Buyer, World, true, 1000, 500000, 500);
        var active = Assert.Single(_store.AccountBids(Seller, "ACTIVE"));
        Assert.Equal(1000, active.RemainingOgrines);
        Assert.Equal(8000, Count("SELECT Ogrines FROM AccountShopWallets WHERE AccountId=41"));
        var canceled = _store.CancelBid(Seller, active.Id);
        Assert.Equal("CANCELED", canceled.Status);
        Assert.Equal(9000, Count("SELECT Ogrines FROM AccountShopWallets WHERE AccountId=41"));
        var again = _store.CancelBid(Seller, active.Id);
        Assert.Equal(canceled.Id, again.Id);
        Assert.Equal(9000, Count("SELECT Ogrines FROM AccountShopWallets WHERE AccountId=41"));
        Fails("bid_not_owned", () => _store.CancelBid(Intruder, active.Id));
    }

    [Fact]
    public void Canceling_a_kama_bid_returns_all_funds_and_own_offer_cannot_be_bought()
    {
        _store.TransferKamas(Seller, World, SellerChar, 800000, true);
        var offer = _store.CreateBid(Seller, World, false, 1000, 400000, 400);
        Assert.Equal(400_000, _store.Buffer(Seller, World).Kamas);
        Fails("offers_unavailable", () => _store.Buy(Seller, World, false, 1000, 400000, 400));
        _store.CancelBid(Seller, offer.Id, sellOgrines: false);
        Assert.Equal(800_000, _store.Buffer(Seller, World).Kamas);
        Assert.Empty(_store.Offers(World, false));
    }

    [Fact]
    public void Invalid_market_orders_and_wallet_shortages_do_not_mutate_balances()
    {
        Fails("exchange_amount_mismatch",
            () => _store.CreateBid(Seller, World, true, 1000, 499999, 500));
        Fails("insufficient_kamas",
            () => _store.CreateBid(Buyer, World, false, 1000, 500000, 500));
        _store.CreateBid(Seller, World, true, 1000, 500000, 500);
        Fails("existing_active_offer",
            () => _store.CreateBid(Seller, World, true, 1000, 500000, 500));
        Fails("offers_unavailable",
            () => _store.Buy(Buyer, World + 1, true, 1000, 500000, 500));
        Fails("insufficient_kamas",
            () => _store.Buy(Buyer, World, true, 1000, 500000, 500));
        Assert.Equal(9000, Count("SELECT Ogrines FROM AccountShopWallets WHERE AccountId=41"));
        Assert.Equal(0, Count("SELECT COUNT(*) FROM BakSales"));
        Assert.Equal(0, Count("SELECT COUNT(*) FROM BakBuyReceipts"));
    }

    [Fact]
    public async Task Http_routes_are_authenticated_account_bound_and_show_real_private_rates()
    {
        _store.CreateBid(Seller, World, true, 1000, 500000, 500);
        var baseRoute = BakHttpApi.Prefix;
        var query = new NameValueCollection { ["serverId"] = World.ToString() };
        var rates = await BakHttpApi.RespondAsync(baseRoute + "Rate/GetDirectionsRates", "GET",
            "", query, Buyer, _store);
        Assert.Equal(200, rates.StatusCode);
        using var root = JsonDocument.Parse(rates.Json);
        Assert.Equal("OGRINES_FOR_KAMAS", root.RootElement.GetProperty("rates")[0]
            .GetProperty("type").GetString());
        Assert.Equal(500, root.RootElement.GetProperty("rates")[0].GetProperty("rate").GetInt64());
        Assert.Equal(0, root.RootElement.GetProperty("rates")[1].GetProperty("rate").GetInt64());
        var offers = await BakHttpApi.RespondAsync(baseRoute + "Bid/GetOffersOgrines", "GET",
            "", query, Buyer, _store);
        Assert.Equal(200, offers.StatusCode);
        using var catalog = JsonDocument.Parse(offers.Json);
        Assert.Equal(1000, catalog.RootElement.GetProperty("offers")[0]
            .GetProperty("ogrine").GetInt64());

        var anonymous = await BakHttpApi.RespondAsync(baseRoute + "Rate/GetDirectionsRates", "GET",
            "", query, 0, _store);
        Assert.Equal(401, anonymous.StatusCode);
        var foreign = await BakHttpApi.RespondAsync(baseRoute + "Bid/CancelBid", "POST",
            "{\"id\":1,\"accountId\":41}", new(), Buyer, _store);
        Assert.Equal(403, foreign.StatusCode);
        var method = await BakHttpApi.RespondAsync(baseRoute + "Bid/CreateBidOgrinesToKamas", "GET",
            "", query, Buyer, _store);
        Assert.Equal(405, method.StatusCode);
        Assert.Equal(1, Count("SELECT COUNT(*) FROM BakBids"));
    }

    [Fact]
    public void Kama_buffer_transfers_reject_other_characters_and_leave_no_partial_debit()
    {
        Fails("insufficient_kamas", () =>
            _store.TransferKamas(Seller, World, SellerChar, 4_000_000, true));
        Fails("insufficient_kamas", () =>
            _store.TransferKamas(Seller, World, BuyerChar, 1, true));
        Assert.Equal(3_000_000, Count("SELECT Kamas FROM Characters WHERE Id=501"));
        Assert.Equal(0, _store.Buffer(Seller, World).Kamas);
        _store.TransferKamas(Seller, World, SellerChar, 200_000, true);
        Fails("insufficient_kamas", () =>
            _store.TransferKamas(Seller, World, SellerChar, 500_000, false));
        Assert.Equal(200_000, _store.Buffer(Seller, World).Kamas);
        Assert.Equal(2_800_000, Count("SELECT Kamas FROM Characters WHERE Id=501"));
        _store.TransferKamas(Seller, World, SellerChar, 125_000, false);
        Assert.Equal(75_000, _store.Buffer(Seller, World).Kamas);
        Assert.Equal(2_925_000, Count("SELECT Kamas FROM Characters WHERE Id=501"));
    }

    [Fact]
    public async Task Course_history_is_computed_from_real_fills_and_never_invents_trades()
    {
        Assert.All(_store.History(World, 30),
            day => Assert.Equal(0, day.Trades));
        _store.TransferKamas(Buyer, World, BuyerChar, 500_000, true);
        _store.CreateBid(Seller, World, true, 1_000, 500_000, 500);
        _store.Buy(Buyer, World, true, 1_000, 500_000, 500);
        var history = _store.History(World, 7);
        Assert.Equal(7, history.Count);
        Assert.Equal(500, history[^1].Rate);
        Assert.Equal(1, history[^1].Trades);
        Assert.Equal(1_000, history[^1].Ogrines);
        Assert.Equal(500_000, history[^1].Kamas);
        Assert.All(history.Take(6), day => Assert.Equal(0, day.Rate));
        var api = await BakHttpApi.RespondAsync(BakHttpApi.Prefix + "Rate/GetHistory", "GET",
            "", new NameValueCollection { ["serverId"] = World.ToString(), ["days"] = "7" },
            Buyer, _store);
        Assert.Equal(200, api.StatusCode);
        using var document = JsonDocument.Parse(api.Json);
        Assert.Equal(7, document.RootElement.GetProperty("days").GetArrayLength());
        Assert.Equal(500, document.RootElement.GetProperty("average").GetInt64());
        Assert.Equal(500, document.RootElement.GetProperty("days")[6].GetProperty("rate").GetInt64());
        var invalid = await BakHttpApi.RespondAsync(BakHttpApi.Prefix + "Rate/GetHistory", "GET",
            "", new NameValueCollection { ["serverId"] = World.ToString(), ["days"] = "91" },
            Buyer, _store);
        Assert.Equal(400, invalid.StatusCode);
        _time += 86400;
        Assert.Equal(0, _store.History(World, 7)[^1].Rate);
    }

    [Fact]
    public void Native_kama_listing_escrows_directly_from_its_own_character_atomically()
    {
        Fails("insufficient_kamas", () =>
            _store.CreateBid(Seller, World, false, 100, 50_000, 500,
                payerCharacterId: BuyerChar)); // Another account's character.
        Fails("insufficient_kamas", () =>
            _store.CreateBid(Seller, World + 1, false, 100, 50_000, 500,
                payerCharacterId: SellerChar)); // Wrong world.
        Assert.Equal(3_000_000, _store.CharacterKamas(Seller, World, SellerChar));
        Assert.Equal(0, _store.Buffer(Seller, World).Kamas);
        Assert.Empty(_store.AccountBids(Seller, "ACTIVE"));

        var bid = _store.CreateBid(Seller, World, false, 100, 50_000, 500,
            payerCharacterId: SellerChar);
        Assert.False(bid.SellingOgrines);
        Assert.Equal(2_950_000, _store.CharacterKamas(Seller, World, SellerChar));
        Assert.Equal(3_000_000, _store.CharacterKamas(Buyer, World, BuyerChar));
        Assert.Equal(0, _store.Buffer(Seller, World).Kamas);
        Fails("existing_active_offer", () =>
            _store.CreateBid(Seller, World, false, 100, 50_000, 500,
                payerCharacterId: SellerChar));
        Assert.Equal(2_950_000, _store.CharacterKamas(Seller, World, SellerChar));
        var cancel = _store.CancelBid(Seller, bid.Id);
        Assert.Equal("CANCELED", cancel.Status);
        Assert.Equal(50_000, _store.Buffer(Seller, World).Kamas);
        _store.CancelBid(Seller, bid.Id);
        Assert.Equal(50_000, _store.Buffer(Seller, World).Kamas);
        Assert.Equal(2_950_000, _store.CharacterKamas(Seller, World, SellerChar));
    }

    [Fact]
    public void Native_instant_buy_ogrines_uses_actual_character_price_not_rate_cap_and_replays_once()
    {
        _store.CreateBid(Seller, World, true, 100, 40_000, 400);
        Assert.Equal(9_900, Count("SELECT Ogrines FROM AccountShopWallets WHERE AccountId=41"));
        Fails("insufficient_kamas", () =>
            _store.Buy(Intruder, World, true, 100, 50_000, 500,
                payerCharacterId: BuyerChar)); // Foreign payer rejected.
        Assert.Equal(0, Count("SELECT COUNT(*) FROM BakSales"));
        Assert.Equal(3_000_000, _store.CharacterKamas(Buyer, World, BuyerChar));
        var paid = Assert.Single(_store.Buy(Buyer, World, true, 100, 50_000, 500,
            payerCharacterId: BuyerChar));
        Assert.Equal(40_000, paid.PaidAmount); // Best available offer, not user's ceiling.
        Assert.Equal(2_960_000, _store.CharacterKamas(Buyer, World, BuyerChar));
        Assert.Equal(40_000, _store.Buffer(Seller, World).Kamas);
        Assert.Equal(100, Count("SELECT Ogrines FROM AccountShopWallets WHERE AccountId=42"));
        Assert.Equal(100, Count("SELECT Remaining FROM BakLinkedOgrineLots WHERE AccountId=42"));
        var replay = Assert.Single(_store.Buy(Buyer, World, true, 100, 50_000, 500,
            payerCharacterId: BuyerChar));
        Assert.Equal(paid.Id, replay.Id);
        Assert.Equal(2_960_000, _store.CharacterKamas(Buyer, World, BuyerChar));
        Assert.Equal(1, Count("SELECT COUNT(*) FROM BakSales"));
        Assert.Equal(40_000, _store.Buffer(Seller, World).Kamas);
        Fails("insufficient_unlinked_ogrines", () =>
            _store.CreateBid(Buyer, World, true, 100, 50_000, 500));
    }

    [Fact]
    public async Task Account_bid_history_filters_server_and_status_before_pagination()
    {
        // An older ACTIVE offer must remain visible after hundreds of cancelled
        // records, and another server's offers must not appear in the bank view.
        var oldActive = _store.CreateBid(Seller, World, true, 100, 50_000, 500);
        Exec("""
            WITH RECURSIVE seq(n) AS (
                SELECT 1 UNION ALL SELECT n + 1 FROM seq WHERE n < 205
            )
            INSERT INTO BakBids(AccountId,ServerId,SellOgrines,OriginalOgrines,
                RemainingOgrines,Rate,Status,CreatedUtc,UpdatedUtc)
            SELECT 41,290,1,1,0,500,'CANCELED',1798000000,1798000000 FROM seq;
            """);
        var otherServer = _store.CreateBid(Seller, World + 1, true, 100, 50_000, 500);

        Assert.Equal(oldActive.Id, Assert.Single(_store.AccountBids(Seller, "active", World)).Id);
        Assert.Equal(otherServer.Id,
            Assert.Single(_store.AccountBids(Seller, "ACTIVE", World + 1)).Id);
        Assert.Empty(_store.AccountBids(Intruder, "ACTIVE", World));
        // The word the 3.8.2.5 client asks with when its exchange opens.
        Assert.Equal(oldActive.Id, Assert.Single(_store.AccountBids(Seller, "OPEN", World)).Id);
        Assert.Equal(200, _store.AccountBids(Seller, "ALL", World).Count);
        Fails("invalid_offer_status", () => _store.AccountBids(Seller, "nonsense", World));

        var response = await BakHttpApi.RespondAsync(
            BakHttpApi.Prefix + "Bid/GetAccountBids", "GET", "",
            new NameValueCollection
            {
                ["serverId"] = World.ToString(),
                ["status"] = "active"
            }, Seller, _store);
        Assert.Equal(200, response.StatusCode);
        using var document = JsonDocument.Parse(response.Json);
        Assert.Equal(oldActive.Id,
            Assert.Single(document.RootElement.EnumerateArray()).GetProperty("id").GetInt64());

        var wrongStatus = await BakHttpApi.RespondAsync(
            BakHttpApi.Prefix + "Bid/GetAccountBids", "GET", "",
            new NameValueCollection { ["status"] = "invalid" }, Seller, _store);
        Assert.Equal(400, wrongStatus.StatusCode);
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        try { File.Delete(_dbFile); } catch { }
    }
}
