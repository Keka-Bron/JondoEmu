using Jondo.Unity.Server;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Mods;
using Jondo.Unity.ServerMods;
using Microsoft.Data.Sqlite;
using Xunit;

namespace Jondo.Unity.Tests.Economy;

[Collection("forgemagic")]
public sealed class MarketplaceSystemPurchaseTests
{
    [Fact]
    public async Task Quota_and_bank_payment_are_committed_with_the_listing_under_concurrent_buyback()
    {
        Marketplaces.Initialize();
        MarketplaceListings.Initialize();
        var market = new MarketplaceWorld();
        var buyer = new MarketplaceSeller(993_512_001, 993_512_011);
        var seller = new MarketplaceSeller(993_512_002, 993_512_012);
        var fullBank = new MarketplaceSeller(993_512_003, 993_512_013);
        var quota = new MarketplacePurchaseQuota("system-purchase-test", 1, DateTimeOffset.UtcNow.AddHours(-1));
        int[] Sell(MarketplaceSeller who, params long[] prices) =>
            market.Publish(who, prices.Select(price => new MarketplaceNewListing(1262, 853, 1, price)).ToArray())
                .Select(p => { Assert.True(p.Published, p.Refusal); return p.ListingId; }).ToArray();
        int Count(MarketplaceSeller who) => market.PurchaseCount(buyer, 1262, who.AccountId, quota.Purpose, quota.Since);

        try
        {
            long original = Bank.KamasOf(AccountOnServer.Main(seller.AccountId));
            int[] ids = Sell(seller, 7_000, 7_001);
            Assert.Null(market.BuyForMarket(ids[0], 6_999, buyer, quota));
            Assert.Equal(0, Count(seller));
            var results = await Task.WhenAll(
                Task.Run(() => market.BuyForMarket(ids[0], 7_000, buyer, quota)),
                Task.Run(() => market.BuyForMarket(ids[1], 7_001, buyer, quota)));
            var bought = Assert.Single(results.OfType<MarketplaceListing>());
            Assert.Equal(original + bought.Price, Bank.KamasOf(AccountOnServer.Main(seller.AccountId)));
            Assert.Equal(1, Count(seller));
            Assert.Null(market.BuyForMarket(bought.Id, bought.Price, buyer, quota));

            var remaining = Assert.Single(market.ListingsOf(seller.AccountId));
            Assert.NotNull(market.BuyForMarket(remaining.Id, remaining.Price, buyer, null));
            Assert.Equal(1, Count(seller));
            Assert.Empty(market.ListingsOf(seller.AccountId));
            Assert.Equal(original + 14_001, Bank.KamasOf(AccountOnServer.Main(seller.AccountId)));

            Assert.True(await Bank.AddKamasAsync(AccountOnServer.Main(fullBank.AccountId), long.MaxValue));
            var refused = Assert.Single(Sell(fullBank, 1));
            Assert.Null(market.BuyForMarket(refused, 1, buyer, quota));
            Assert.Equal(0, Count(fullBank));
            Assert.Equal(refused, Assert.Single(market.ListingsOf(fullBank.AccountId)).Id);
            Assert.Equal(long.MaxValue, Bank.KamasOf(AccountOnServer.Main(fullBank.AccountId)));
        }
        finally
        {
            foreach (var who in new[] { seller, fullBank })
                market.Withdraw(who, market.ListingsOf(who.AccountId).Select(l => l.Id).ToArray());
            using var db = new SqliteConnection(DatabaseManager.WorldConnectionString);
            db.Open();
            using var cleanup = db.CreateCommand();
            cleanup.CommandText = """
                DELETE FROM MarketplaceSystemPurchaseQuota WHERE BuyerCharacterId = $buyer;
                DELETE FROM MarketplaceSales WHERE BuyerCharacterId = $buyer;
                DELETE FROM MarketplaceHistory WHERE SellerAccountId IN ($seller, $overflow);
                DELETE FROM BankAccounts WHERE AccountId IN ($seller, $overflow);
                """;
            cleanup.Parameters.AddWithValue("$buyer", buyer.CharacterId);
            cleanup.Parameters.AddWithValue("$seller", seller.AccountId);
            cleanup.Parameters.AddWithValue("$overflow", fullBank.AccountId);
            cleanup.ExecuteNonQuery();
        }
    }
}
