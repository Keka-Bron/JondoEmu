using System.Text.Json;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Microsoft.Data.Sqlite;
using Xunit;

namespace Jondo.Unity.Tests.Economy;

public sealed class ShopGiftCodeTests : IDisposable
{
    private readonly string _dbFile = Path.Combine(Path.GetTempPath(), "shop-codes-" +
        Guid.NewGuid().ToString("N") + ".db");
    private readonly ShopGiftCodeStore _store;
    private DateTimeOffset _time = new(2026, 12, 14, 12, 0, 0, TimeSpan.Zero);

    public ShopGiftCodeTests()
    {
        _store = new ShopGiftCodeStore(new SqliteConnectionStringBuilder
        {
            DataSource = _dbFile,
            DefaultTimeout = 30
        }.ToString(), id => id == 1523, () => _time);
    }

    private SqliteConnection Open()
    {
        var connection = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = _dbFile
        }.ToString());
        connection.Open();
        return connection;
    }
    private long Count(string table)
    {
        using var db = Open();
        using var cmd = db.CreateCommand();
        cmd.CommandText = "SELECT COUNT(*) FROM " + table + ";";
        return (long)cmd.ExecuteScalar()!;
    }
    private long Redeemed()
    {
        using var db = Open();
        using var cmd = db.CreateCommand();
        cmd.CommandText = "SELECT RedeemedCount FROM ShopGiftCodes LIMIT 1;";
        return (long)cmd.ExecuteScalar()!;
    }

    [Fact]
    public void Only_one_gift_per_account_and_expired_receipts_still_replay()
    {
        var offer = _store.Issue(1523, 5, 2, "Dofus Infinite cadeau",
            _time.AddHours(1));
        Assert.StartsWith("DIF-", offer.Code);
        Assert.Equal(40, offer.Code.Length);
        using var db = Open();
        using var query = db.CreateCommand();
        query.CommandText = "SELECT Digest FROM ShopGiftCodes;";
        Assert.DoesNotContain(offer.Code, (string)query.ExecuteScalar()!);

        var first = _store.Redeem(41, offer.Code.ToLowerInvariant());
        Assert.False(first.Replayed);
        Assert.Equal(5, first.Quantity);
        Assert.Equal(1, Count("AccountGifts"));
        Assert.Equal(1, Redeemed());

        var again = _store.Redeem(41, offer.Code);
        Assert.True(again.Replayed);
        Assert.Equal(first.GiftId, again.GiftId);
        Assert.Equal(1, Count("AccountGifts"));

        _time = _time.AddDays(1);
        Assert.Equal(first.GiftId, _store.Redeem(41, offer.Code).GiftId);
        Assert.Equal("gift_code_unavailable",
            Assert.Throws<ShopException>(() => _store.Redeem(42, offer.Code)).Code);
        Assert.Equal(1, Redeemed());
    }

    [Fact]
    public async Task Simultaneous_redemptions_honor_global_stock_and_account_uniqueness()
    {
        var offer = _store.Issue(1523, 1, 2, "Limited drop",
            _time.AddDays(1));
        var all = await Task.WhenAll(Enumerable.Range(0, 16).Select(async i =>
        {
            return await Task.Run(() =>
            {
                try { return (Success: true, Receipt: _store.Redeem(900 + i, offer.Code)); }
                catch (ShopException ex)
                {
                    Assert.Equal("gift_code_unavailable", ex.Code);
                    return (Success: false, Receipt: (ShopGiftCodeReceipt?)null);
                }
            });
        }));
        Assert.Equal(2, all.Count(r => r.Success));
        Assert.All(all.Where(r => r.Success), r => Assert.False(r.Receipt!.Replayed));
        Assert.Equal(2, Redeemed());
        Assert.Equal(2, Count("ShopGiftCodeClaims"));
        Assert.Equal(2, Count("AccountGifts"));
        Assert.Equal(2, all.Where(r => r.Success)
            .Select(r => r.Receipt!.GiftId).Distinct().Count());
    }

    [Fact]
    public void Uncommitted_gift_insert_cannot_consume_the_code_allowance()
    {
        var offer = _store.Issue(1523, 3, 1, "Reliable delivery", _time.AddDays(1));
        using (var db = Open())
        using (var block = db.CreateCommand())
        {
            block.CommandText = """
                CREATE TRIGGER reject_code_gift BEFORE INSERT ON AccountGifts
                BEGIN SELECT RAISE(ABORT,'forced gift insert failure'); END;
                """;
            block.ExecuteNonQuery();
        }
        Assert.Equal("gift_code_storage_unavailable",
            Assert.Throws<ShopException>(() => _store.Redeem(41, offer.Code)).Code);
        Assert.Equal(0, Redeemed());
        Assert.Equal(0, Count("ShopGiftCodeClaims"));
        Assert.Equal(0, Count("AccountGifts"));
        using (var db = Open())
        using (var drop = db.CreateCommand())
        {
            drop.CommandText = "DROP TRIGGER reject_code_gift;";
            drop.ExecuteNonQuery();
        }
        Assert.True(_store.Redeem(41, offer.Code).GiftId > 0);
        Assert.Equal(1, Redeemed());
        Assert.Equal(1, Count("AccountGifts"));
    }

    [Fact]
    public void Authenticated_route_checks_ownership_parameters_and_http_method()
    {
        var issue = ShopGiftCodeRoutes.Respond(41, "POST",
            "{\"gid\":1523,\"quantity\":2,\"maxRedemptions\":1,\"title\":\"Promo\"}",
            issue: true, _store);
        Assert.Equal(200, issue.Codigo);
        using var json = JsonDocument.Parse(issue.Json);
        string code = json.RootElement.GetProperty("offer").GetProperty("code").GetString()!;
        Assert.DoesNotContain(code, JsonSerializer.Serialize(_store));
        Assert.Equal(405, ShopGiftCodeRoutes.Respond(41, "GET",
            "{\"code\":\"" + code + "\"}", issue: false, _store).Codigo);
        var spoof = ShopGiftCodeRoutes.Respond(41, "POST",
            "{\"code\":\"" + code + "\",\"accountId\":42}",
            issue: false, _store);
        Assert.Equal(403, spoof.Codigo);
        Assert.Equal(0, Redeemed());
        var paid = ShopGiftCodeRoutes.Respond(41, "POST",
            "{\"code\":\"" + code + "\",\"accountId\":41}",
            issue: false, _store);
        Assert.Equal(200, paid.Codigo);
        using var receipt = JsonDocument.Parse(paid.Json);
        Assert.False(receipt.RootElement.GetProperty("gift").GetProperty("replayed").GetBoolean());
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(1523, 0)]
    [InlineData(1523, 10001)]
    public void Invalid_item_or_quantity_refuses_issuance(int gid, int quantity)
    {
        Assert.Throws<ShopException>(() => _store.Issue(gid, quantity, 1, "Unverified",
            _time.AddHours(1)));
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        try { File.Delete(_dbFile); } catch { }
    }
}
