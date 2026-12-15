using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using Jondo.Unity.Launcher;
using Jondo.Unity.Server.Managers;
using Xunit;

namespace Jondo.Unity.Tests.Economy;

public sealed class ShopArchivedCatalogTests
{
    private const string ArchiveCategory = "1900000000";

    // Independent observations from the dated official announcements, not from the generated catalogue.
    private static readonly Dictionary<string, (string Kind, int Gid, int Days, long? Coins, long? Ogrines, string Date, bool Internal)> Offers = new()
    {
        ["1900000001"] = ("havenbagTheme", 3, 0, null, 5000, "2015-12-03", true),
        ["1900000002"] = ("havenbagTheme", 9, 0, null, 3500, "2017-09-08", true),
        ["1900000003"] = ("havenbagTheme", 17, 0, null, 3500, "2017-08-08", true),
        ["7866"] = ("havenbagTheme", 15, 0, null, 3500, "2017-03-10", false),
        ["1900000005"] = ("havenbagTheme", 11, 0, null, 3500, "2017-11-28", true),
        ["7913"] = ("item", 13465, 0, null, 7000, "2016-04-26", false),
        ["7922"] = ("item", 13465, 7, 1000, null, "2016-04-26", false),
        ["1900000004"] = ("item", 18088, 14, 1500, null, "2016-06-09", true),
        ["9765"] = ("item", 8155, 0, null, 7000, "2017-09-28", false)
    };

    private static ShopCatalog Catalog() => ShopCatalog.Load(Paths.ContentFile("shop/catalogue.json"));

    [Fact]
    public void Archives_deliver_the_whole_observed_offer_without_inventing_a_second_currency()
    {
        var catalog = Catalog();
        var category = Assert.Single(catalog.Categories, c => c.Id == ArchiveCategory);
        Assert.Equal("Archives officielles", category.Name);
        Assert.Equal("962", category.ParentId);
        Assert.Equal(Offers.Keys.OrderBy(x => x),
            catalog.Articles.Where(a => a.CategoryIds.Contains(ArchiveCategory)).Select(a => a.Id).OrderBy(x => x));

        foreach (var (id, expected) in Offers)
        {
            var article = catalog.Find(id)!;
            Assert.NotNull(article);
            Assert.True(article.Available(DateTimeOffset.UtcNow));
            Assert.StartsWith("official_archive_", article.Key);
            Assert.Equal(expected.Coins, article.Price(ShopCurrency.JondoCoins));
            Assert.Equal(expected.Ogrines, article.Price(ShopCurrency.Ogrines));
            Assert.Equal(expected.Days == 0 ? 1 : 2, article.Deliveries.Length);
            var primary = Assert.Single(article.Deliveries, d => d.Kind == expected.Kind);
            Assert.Equal(expected.Gid, primary.Gid);
            Assert.Equal(1, primary.Quantity);
            if (expected.Days > 0)
            {
                var subscription = Assert.Single(article.Deliveries, d => d.Kind == "subscriptionDays");
                Assert.Equal(0, subscription.Gid);
                Assert.Equal(expected.Days, subscription.Quantity);
            }
            Assert.DoesNotContain(article.Deliveries, d => d.Kind == "ogrines");
            Assert.Contains(DateOnly.ParseExact(expected.Date, "yyyy-MM-dd", CultureInfo.InvariantCulture)
                .ToString("dd/MM/yyyy", CultureInfo.InvariantCulture), article.Description);
            Assert.Contains(article.OfficialUrl!, article.Description);
            Assert.StartsWith("https://static.ankama.com/", article.ImageUrl);
            Assert.DoesNotContain(".w", article.ImageUrl!.Split('/').Last());
            if (expected.Kind == "havenbagTheme") Assert.Equal(1, article.MaxQuantity);
        }
    }

    [Fact]
    public void Archive_evidence_preserves_real_product_ids_and_marks_reserved_ids_explicitly()
    {
        var catalog = Catalog();
        using var evidence = JsonDocument.Parse(File.ReadAllText(Paths.ContentFile("shop/archive-evidence.json")));
        Assert.Equal(1, evidence.RootElement.GetProperty("schemaVersion").GetInt32());
        Assert.Equal(ArchiveCategory, evidence.RootElement.GetProperty("archiveCategoryId").GetString());
        var observations = evidence.RootElement.GetProperty("offers").EnumerateArray().ToArray();
        Assert.Equal(Offers.Count, observations.Length);
        foreach (var (id, expected) in Offers)
        {
            var observation = Assert.Single(observations, e => e.GetProperty("catalogueArticleId").GetString() == id);
            var article = catalog.Find(id)!;
            Assert.Equal(expected.Date, observation.GetProperty("priceDate").GetString());
            Assert.Equal(expected.Internal, observation.GetProperty("internalId").GetBoolean());
            Assert.Equal(expected.Internal ? null : id, observation.GetProperty("officialArticleId").GetString());
            Assert.Equal(article.Key, observation.GetProperty("key").GetString());
            Assert.Equal("3.6.10.11", observation.GetProperty("nativeClientVersion").GetString());
            var sources = observation.GetProperty("sourceUrls").EnumerateArray().Select(x => x.GetString()).ToArray();
            Assert.Equal(article.SourceUrls, sources);
            Assert.StartsWith("https://www.dofus.com/fr/mmorpg/actualites/news/", sources[0]);
            Assert.Equal(article.ImageUrl, observation.GetProperty("imageUrl").GetString());
            Assert.Equal(article.OfficialEuroPrice, observation.GetProperty("officialEuroPrice").GetString());
            var ogrines = observation.GetProperty("ogrinePrice");
            Assert.Equal(expected.Ogrines, ogrines.ValueKind == JsonValueKind.Null ? (long?)null : ogrines.GetInt64());
            Assert.Equal(article.Deliveries.Select(d => (d.Kind, d.Gid, d.Quantity)),
                observation.GetProperty("deliveries").EnumerateArray().Select(d =>
                    (d.GetProperty("kind").GetString(), d.GetProperty("gid").GetInt32(), d.GetProperty("quantity").GetInt64())));
        }
    }

    [Fact]
    public void Unsupported_recent_gifts_and_bundles_are_not_sold_as_partial_substitutes()
    {
        var catalog = Catalog();
        foreach (var id in new[]
        {
            "19150", "19151", "19157", "19158", "19063",
            "18860", "19049", "19017", "19018", "19019", "19020", "18861", "18862", "18863"
        })
        {
            var article = catalog.Find(id)!;
            Assert.NotNull(article);
            Assert.False(article.Enabled);
            Assert.NotEmpty(article.DisabledReason!);
            Assert.Empty(article.Deliveries);
            Assert.Equal("article_unavailable", Assert.Throws<ShopException>(() => catalog.ValidateLines(
                new[] { new ShopLine(id, 1) }, DateTimeOffset.UtcNow)).Code);
        }
    }

    [Fact]
    public void Real_account_service_offers_keep_verified_prices_and_parameterized_routing()
    {
        var catalog = Catalog();
        foreach (var (id, reference, coins, ogrines) in new[]
        {
            ("9402", "nickname", (long?)500, 2000L),
            ("1205", "restoreCharacter", (long?)null, 5000L)
        })
        {
            var article = catalog.Find(id)!;
            Assert.True(article.Enabled);
            Assert.True(article.PurchaseAlone);
            Assert.Equal(1, article.MaxQuantity);
            Assert.Equal(coins, article.Price(ShopCurrency.JondoCoins));
            Assert.Equal(ogrines, article.Price(ShopCurrency.Ogrines));
            var delivery = Assert.Single(article.Deliveries);
            Assert.Equal(("accountService", reference, 0, 1L),
                (delivery.Kind, delivery.Reference, delivery.Gid, delivery.Quantity));
            Assert.Equal("account_service_parameters_required", Assert.Throws<ShopException>(() =>
                catalog.ValidateLines(new[] { new ShopLine(id, 1) }, DateTimeOffset.UtcNow)).Code);
        }
    }
}
