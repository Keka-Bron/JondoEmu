using System.Text.Json;

namespace Jondo.Wakfu.Server.Shop;

/// <summary>Read-only snapshot of the French storefront supplied with the PTS request.
/// The keys identify local offers, never purchasable SKUs. Prices are display values.</summary>
public static class PreviewCatalog
{
    private sealed record Offer(string Key, string Name, int? Ogrines, decimal? Euros, int? PetSkin = null);
    private static readonly Offer[] Offers =
    [
        new("sentai", "Pack Sentai", 9000, 12.99m),
        new("ivoire", "Bellascar Ivoire", 0, null, 33670),
        new("ocre", "Bellascar Ocre", 0, null, 33669),
        new("emeraude", "Bellascar Émeraude", 0, null, 33666),
        new("sables", "Pack des sables", 6000, 9.99m),
        new("surfaces", "Pack Bellaphone des Surfaces", null, 7.99m),
        new("bas-fonds", "Pack Bellaphone des Bas-fonds", null, 24.99m),
        new("abysses", "Pack Bellaphone des Abysses", null, 49.99m),
    ];

    private static object Article(Offer offer)
    {
        static object Price(string mode, string currency, decimal amount) => new
        {
            discriminator = mode == "OG" ? "article_virtual_payment_mode" : "article_non_virtual_payment_mode",
            payment_mode_id = mode, promotion_ids = Array.Empty<string>(),
            price = new { amount, original_amount = amount, currency },
        };
        var prices = new List<object>();
        if (offer.Ogrines is int og)
            prices.Add(Price("OG", "OGR", og));
        if (offer.Euros is decimal eur)
            prices.Add(Price("OC", "EUR", eur));
        object[] empty = [];
        const string label = "Aperçu PTS · Achats désactivés";
        return new
        {
            id = offer.Key, key = offer.Key, name = offer.Name, type = "CLASSIC",
            description = label, short_description = label, subtitle = label, media = empty,
            single_references = empty, choosable_references = empty, payment_modes = prices,
            promotions = empty, notices = empty, metadata = empty, purchase_alone = true, max_quantity = 1,
        };
    }

    /// <summary>Only the catalog's read methods are mapped. No carts, orders or payments.</summary>
    public static string? Read(string resource, JsonElement request)
    {
        string? Value(string key) => request.ValueKind == JsonValueKind.Object && request.TryGetProperty(key, out var v)
            && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
        int Integer(string key, int fallback) => request.ValueKind == JsonValueKind.Object && request.TryGetProperty(key, out var v)
            && v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out int n) ? n : fallback;
        if (resource == "categories")
            return JsonSerializer.Serialize(new { count = 2, values = new[] { "Packs", "Familiers" }.Select((name, i) =>
                new { id = (i + 1).ToString(System.Globalization.CultureInfo.InvariantCulture), key = name.ToLowerInvariant(),
                    name, description = name, level = 1, has_children = false }) });
        if (resource == "promoteGroup")
            return JsonSerializer.Serialize(new { id = "pts", promote_sections = new[] {
                new { discriminator = "promote_section_article", key = "articles", title = "Accueil", description = "Aperçu PTS", targets = Offers.Select(Article) } } });
        if (resource == "articles:get-by-key")
            return Offers.FirstOrDefault(x => x.Key == Value("key")) is { } one ? JsonSerializer.Serialize(Article(one)) : null;
        if (resource is not ("articles:search" or "catalog-pages:get"))
            return null;
        var found = Offers.Where(o => (Value("category_id") switch
        {
            null or "" => true, "1" => o.PetSkin is null, "2" => o.PetSkin is not null, _ => false,
        }) && o.Name.Contains(Value("text") ?? "", StringComparison.OrdinalIgnoreCase)).ToArray();
        int limit = Math.Clamp(Integer("limit", 20), 1, 100);
        int page = Math.Clamp(Integer("page", 1), 1, 10000);
        var articles = new { count = found.Length, values = found.Skip((page - 1) * limit).Take(limit).Select(Article) };
        if (resource == "articles:search")
            return JsonSerializer.Serialize(articles);
        var sort = new { discriminator = "non_virtual_price_sort", ordering = "ASC" };
        return JsonSerializer.Serialize(new { articles, possible_sorts = new[] { sort }, current_sort = sort });
    }
}
