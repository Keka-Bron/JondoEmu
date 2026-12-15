using System;
using System.IO;
using System.Text.Json;
using Jondo.Unity.Server.Managers;
using Xunit;

namespace Jondo.Unity.Tests.Economy;

public sealed class ShopAccountServiceCatalogTests
{
    private static ShopArticle Offer(string reference) => new()
    {
        Id = "9402", Name = "Account service", CategoryIds = ["967"],
        Enabled = true, OfficialEuroPrice = "5.00", OgrinePrice = 2000,
        MaxQuantity = 1, PurchaseAlone = true,
        Deliveries = [new() { Kind = "accountService", Reference = reference, Quantity = 1 }]
    };

    private static ShopCatalog Catalog(ShopArticle article) => ShopCatalog.Parse(JsonSerializer.Serialize(new
    {
        schemaVersion = 1, version = "account-service-test",
        capturedAt = DateTimeOffset.UtcNow,
        categories = new[] { new ShopCategory { Id = "967", Name = "Services" } },
        articles = new[] { article }
    }));

    [Theory]
    [InlineData("nickname")]
    [InlineData("restoreCharacter")]
    public void Account_services_are_visible_but_require_the_parameterized_checkout(string reference)
    {
        var catalog = Catalog(Offer(reference));
        var article = catalog.Find("9402")!;
        Assert.True(article.Available(DateTimeOffset.UtcNow));
        Assert.Equal(reference, Assert.Single(article.Deliveries).Reference);
        Assert.Equal(500, article.Price(ShopCurrency.JondoCoins));
        Assert.Equal(2000, article.Price(ShopCurrency.Ogrines));
        ShopLine[] lines = [new("9402", 1)];
        var error = Assert.Throws<ShopException>(() => catalog.ValidateLines(lines, DateTimeOffset.UtcNow));
        Assert.Equal(409, error.StatusCode);
        Assert.Equal("account_service_parameters_required", error.Code);
        foreach (var currency in Enum.GetValues<ShopCurrency>())
            Assert.Equal("account_service_parameters_required", Assert.Throws<ShopException>(() =>
                catalog.Total(lines, currency, DateTimeOffset.UtcNow)).Code);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("Nickname")]
    [InlineData("restore_character")]
    [InlineData("transferCharacter")]
    public void Unknown_account_service_references_cannot_be_enabled(string? reference)
    {
        var offer = Offer("nickname");
        Assert.Throws<InvalidDataException>(() => Catalog(offer with
        {
            Deliveries = [offer.Deliveries[0] with { Reference = reference }]
        }));
    }

    [Fact]
    public void Account_service_payloads_cannot_be_mixed_or_silently_routed_as_generic_deliveries()
    {
        var offer = Offer("nickname");
        var delivery = offer.Deliveries[0];
        ShopArticle[] invalid =
        [
            offer with { MaxQuantity = 2 },
            offer with { PurchaseAlone = false },
            offer with { Deliveries = [delivery, new() { Kind = "item", Gid = 10861, Quantity = 1 }] },
            offer with { Deliveries = [delivery with { Gid = 10861 }] },
            offer with { Deliveries = [delivery with { Quantity = 2 }] },
            offer with { Deliveries = [delivery with { Kind = "item", Gid = 10861 }] },
            offer with { Deliveries = [delivery with { AccountBound = true }] }
        ];
        foreach (var article in invalid)
            Assert.Throws<InvalidDataException>(() => Catalog(article));
    }
}
