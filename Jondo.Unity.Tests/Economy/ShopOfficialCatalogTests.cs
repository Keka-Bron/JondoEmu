using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Jondo.Unity.Launcher;
using Jondo.Unity.Server.Managers;
using Microsoft.Data.Sqlite;
using Xunit;

namespace Jondo.Unity.Tests.Economy;

public sealed class ShopOfficialCatalogTests
{
    private static ShopCatalog Catalog()
    {
        string path = Paths.ContentFile("shop/catalogue.json");
        Assert.True(File.Exists(path), "The production catalogue must be copied into the isolated test root.");
        return ShopCatalog.Load(path);
    }

    [Fact]
    public void The_shipped_catalogue_has_only_real_deliverable_templates_and_attributed_prices()
    {
        var catalog = Catalog();
        Assert.True(File.Exists(Paths.WorldDb));
        using var db = new SqliteConnection($"Data Source={Paths.WorldDb};Mode=ReadOnly");
        db.Open();
        using var command = db.CreateCommand();
        command.CommandText = "SELECT Id, Type FROM ItemTemplates";
        using var reader = command.ExecuteReader();
        var types = new Dictionary<int, int>();
        while (reader.Read()) types.Add(reader.GetInt32(0), reader.GetInt32(1));

        foreach (var article in catalog.Articles)
        {
            if (article.Key?.StartsWith("jondo_cosmetic_", StringComparison.Ordinal) == true)
            {
                var item = Assert.Single(article.Deliveries);
                Assert.Equal("item", item.Kind);
                Assert.Equal(1, item.Quantity);
                Assert.Equal("jondo_cosmetic_" + item.Gid, article.Key);
                Assert.All(article.CategoryIds, id => Assert.True(short.TryParse(id, out _)));
                Assert.NotNull(article.ImageUrl);
                if (article.ImageUrl.StartsWith("https://api.dofusdb.fr/img/items/", StringComparison.Ordinal))
                    Assert.EndsWith("%2Epng?x=.png", article.ImageUrl);
                else
                    Assert.StartsWith("https://static.ankama.com/dofus/www/game/items/200/", article.ImageUrl);
                Assert.Single(catalog.Articles, other => other.Name == article.Name);
                Assert.Equal("https://api.dofusdb.fr/items/" + item.Gid, Assert.Single(article.SourceUrls));
                Assert.Null(article.OfficialEuroPrice);
                Assert.Null(article.OfficialUrl);
                Assert.True(article.Enabled);
                Assert.Contains((types[item.Gid], article.JondoCoinPrice, article.OgrinePrice),
                    new (int, long?, long?)[] { (250, 599, 6000), (249, 299, 3000), (248, 199, 2000) });
                Assert.Contains((30000 + types[item.Gid]).ToString(CultureInfo.InvariantCulture), article.CategoryIds);
                continue;
            }
            if (article.CategoryIds.Contains("1900000000"))
            {
                Assert.StartsWith("official_archive_", article.Key);
                Assert.StartsWith("https://www.dofus.com/fr/mmorpg/actualites/news/", article.OfficialUrl);
            }
            else
                Assert.StartsWith("https://store.ankama.com/fr/957-dofus/", article.OfficialUrl);
            Assert.NotEmpty(article.SourceUrls);
            Assert.True(article.ObservedAt.HasValue);
            Assert.NotEmpty(article.CategoryIds);
            if (!article.Enabled)
            {
                Assert.False(string.IsNullOrWhiteSpace(article.DisabledReason));
                continue;
            }
            Assert.NotEmpty(article.Deliveries);
            if (article.OfficialEuroPrice is not null)
                Assert.Equal(decimal.Parse(article.OfficialEuroPrice, CultureInfo.InvariantCulture) * 100,
                    article.JondoCoinPrice!.Value);
            foreach (var delivery in article.Deliveries.Where(d => d.Kind == "item"))
                Assert.True(types.ContainsKey(delivery.Gid), $"{article.Id} refers to missing template {delivery.Gid}.");
        }
    }

    [Theory]
    [InlineData("6276", 15710, 599, 6000)]
    [InlineData("6008", 15393, 599, 6000)]
    [InlineData("5747", 15160, 599, 6000)]
    [InlineData("5946", 14966, 299, 3000)]
    [InlineData("5945", 14962, 299, 3000)]
    [InlineData("5944", 14965, 299, 3000)]
    [InlineData("5943", 14961, 299, 3000)]
    [InlineData("15204", 27453, 299, 3000)]
    public void Companions_deliver_the_real_sign_not_the_similarly_named_collectible(string offer, int gid, long coins, long ogrines)
    {
        var article = Catalog().Find(offer)!;
        Assert.True(article.Enabled);
        var item = Assert.Single(article.Deliveries);
        Assert.Equal("item", item.Kind);
        Assert.Equal(gid, item.Gid);
        Assert.Equal(62, item.BindingDays);
        Assert.Equal(coins, article.Price(ShopCurrency.JondoCoins));
        Assert.Equal(ogrines, article.Price(ShopCurrency.Ogrines));
    }

    [Fact]
    public void Verified_bundles_keep_their_whole_contents_without_adding_unadvertised_set_items()
    {
        var catalog = Catalog();
        var color = catalog.Find("15640")!;
        Assert.Equal(new[] { 26260, 26261, 26262 }, color.Deliveries.Select(d => d.Gid).OrderBy(g => g));
        var autumn = catalog.Find("17772")!;
        Assert.True(autumn.Enabled);
        Assert.Equal(103, autumn.Deliveries.Length);
        Assert.Contains(autumn.Deliveries, d => d.Gid == 14623); // Official Ailocape -> Les Duvailes rename.
        Assert.Contains(autumn.Deliveries, d => d.Gid == 21775); // Egnos.
        Assert.Equal(103, autumn.Deliveries.Sum(d => d.Quantity));
    }

    [Fact]
    public void Ogrine_packages_use_coins_and_cannot_buy_themselves_with_ogrines()
    {
        var catalog = Catalog();
        foreach (var (id, coins, amount) in new[]
        {
            ("4296", 200L, 1000L), ("2394", 1000L, 6000L), ("2395", 2000L, 13000L),
            ("2396", 4000L, 28000L), ("2397", 6000L, 47000L)
        })
        {
            var article = catalog.Find(id)!;
            Assert.True(article.Enabled);
            Assert.Equal(coins, article.Price(ShopCurrency.JondoCoins));
            Assert.Null(article.Price(ShopCurrency.Ogrines));
            var delivery = Assert.Single(article.Deliveries);
            Assert.Equal(("ogrines", amount), (delivery.Kind, delivery.Quantity));
        }
    }

    [Fact]
    public void An_unavailable_offer_is_refused_before_any_currency_total_is_accepted()
    {
        var catalog = Catalog();
        foreach (var article in catalog.Articles.Where(a => !a.Enabled))
        foreach (var currency in Enum.GetValues<ShopCurrency>())
        {
            var error = Assert.Throws<ShopException>(() => catalog.Total(
                new[] { new ShopLine(article.Id, 1) }, currency, DateTimeOffset.UtcNow));
            Assert.Equal("article_unavailable", error.Code);
        }
    }
}
