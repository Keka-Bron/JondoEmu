using System.Text.Json;

namespace Jondo.Wakfu.Server.Shop;

public sealed record ShopRequest(string Key, string? Offer = null, string? Order = null)
{
    public static bool ValidKey(string? key) => key is { Length: 52 } && key.StartsWith("pts-", StringComparison.Ordinal)
        && key.AsSpan(4).IndexOfAnyExcept("0123456789ABCDEF") < 0;
}

public sealed record ShopReply(bool Success, int Amount);

public static partial class PreviewCatalog
{
    internal sealed record Category(string Id, string Name, string[] Keys);
    internal sealed record Offer(string Key, string Name, int? Ogrines, decimal? Euros, int Item = 0, int Quantity = 1)
    {
        public int[][] Contents => Key switch
        {
            "cons5" => [[Item, Quantity], [22458, 1], [22459, 1], [22460, 1], [22461, 1], [22462, 1]],
            "att28" => [[Item, 1], [31593, 1], [31594, 1]],
            _ => [[Item, Quantity]],
        };
    }

    internal static Offer? Find(string? key) => Offers.FirstOrDefault(x => x.Key == key);

    private static object Reference(Offer offer, int item, string? address)
    {
        string id = item.ToString(System.Globalization.CultureInfo.InvariantCulture);
        string name = offer.Name;
        object[] images = address == null ? [] : [new { key = "GALLERY", uri = $"{address}/pts/art/{offer.Key}.png" }];
        if (item == 0)
            return new { discriminator = "ClassicReference", classic_reference = new { id = offer.Key, name, description = name, images } };
        return new { discriminator = "GameActionReference", game_action_reference = new
        {
            id, name, description = name, images,
            definition = new { id, actions = new[] { new { discriminator = "WakfuItemAction", wakfu_item_action = new { item_id = id } } } },
        } };
    }

    internal static object Article(Offer offer, string? address, bool chosen = false)
    {
        static object Price(string mode, string currency, decimal amount) => new
        {
            payment_mode_id = mode, promotion_ids = Array.Empty<string>(),
            price = new { amount, original_amount = amount, currency },
        };
        var prices = new List<object>();
        if (offer.Ogrines == 0)
            prices.Add(new { discriminator = "ArticleFreePaymentMode" });
        else if (offer.Ogrines is int og)
            prices.Add(new { discriminator = "ArticleVirtualPaymentMode", article_virtual_payment_mode = Price("OG", "OGR", og) });
        if (offer.Euros is decimal eur)
            prices.Add(new { discriminator = "ArticleNonVirtualPaymentMode", article_non_virtual_payment_mode = Price("OC", "EUR", eur) });
        object[] empty = [];
        string label = offer.Item == 0 ? "Aperçu PTS · Achat indisponible" : "PTS · Livraison dans les cadeaux du personnage";
        object[] media = address == null ? [] : [new { discriminator = "MediaImage", media_image = new {
            type = "GALLERY", key = offer.Key, image = new { uri = $"{address}/pts/art/{offer.Key}.png" } } }];
        if (chosen)
            return new { id = offer.Key, name = offer.Name, media, chosen_references = empty, payment_modes = prices,
                promotions = empty, max_quantity = 1 };
        return new
        {
            id = offer.Key, key = offer.Key, name = offer.Name, type = "CLASSIC",
            description = label, short_description = label, subtitle = label, media,
            single_references = offer.Contents.Select((line, i) => new
            {
                line_number = i + 1, quantity = line[1], reference = Reference(offer, line[0], address),
            }),
            choosable_references = empty, payment_modes = prices,
            promotions = empty, notices = empty, metadata = empty, purchase_alone = true, max_quantity = 1,
        };
    }

    public static string? Read(string resource, JsonElement request, string? address = null)
    {
        string? Value(string key) => request.ValueKind == JsonValueKind.Object && request.TryGetProperty(key, out var v)
            && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
        int Integer(string key, int fallback) => request.ValueKind == JsonValueKind.Object && request.TryGetProperty(key, out var v)
            && v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out int n) ? n : fallback;
        if (resource == "categories")
            return JsonSerializer.Serialize(new { count = Categories.Length, values = Categories.Select(c =>
                new { id = c.Id, key = c.Name.ToLowerInvariant(), name = c.Name, description = c.Name, level = 1, has_children = false,
                    parent_category_id = "0", image = new { uri = $"{address}/pts/art/category-{c.Id}.png" } }) });
        if (resource == "promoteGroup")
        {
            var sections = new List<object> { new { discriminator = "PromoteSectionArticle", promote_section_article = new {
                key = "articles", title = "Accueil", description = "Boutique PTS",
                targets = Home.Select(k => Article(Find(k)!, address)) } } };
            if (address != null)
            {
                var featured = Find(Home[0])!;
                string uri = $"{address}/pts/art/banner.png";
                sections.Add(new { discriminator = "PromoteSectionCarousel", promote_section_carousel = new {
                    promotes = new[] { new { name = featured.Name, description = "Peu importe la taille de la menace...",
                        thumbnail = uri, device_images = new[] { new { device = "DESKTOP", uri } },
                        target = new { discriminator = "ARTICLE", article = Article(featured, address) } } } } });
            }
            return JsonSerializer.Serialize(new { id = "pts", promote_sections = sections });
        }
        if (resource == "articles:get-by-key")
            return Find(Value("key")) is { } one ? JsonSerializer.Serialize(Article(one, address)) : null;
        if (resource is not ("articles:search" or "catalog-pages:get"))
            return null;
        string? id = Value("category_id");
        IEnumerable<Offer> source = string.IsNullOrEmpty(id) ? Offers :
            Categories.FirstOrDefault(c => c.Id == id)?.Keys.Select(k => Find(k)!) ?? [];
        string filter = Value("text") ?? "";
        var found = source.Where(o => o.Name.Contains(filter, StringComparison.OrdinalIgnoreCase)).ToArray();
        int limit = Math.Clamp(Integer("limit", 20), 1, 100);
        int page = Math.Clamp(Integer("page", 1), 1, 10000);
        var articles = new { count = found.Length, values = found.Skip((page - 1) * limit).Take(limit).Select(o => Article(o, address)) };
        if (resource == "articles:search")
            return JsonSerializer.Serialize(articles);
        var sort = new { discriminator = "RelevanceSort" };
        return JsonSerializer.Serialize(new { articles, possible_sorts = new[] { sort }, current_sort = sort });
    }
}
