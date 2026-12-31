using System.Text.Json;

namespace Jondo.Wakfu.Server.Shop;

public sealed record ShopRequest(string Key, string? Offer = null, string? Order = null, StoneQuery? Stone = null)
{
    public static bool ValidKey(string? key) => key is { Length: 52 } && key.StartsWith("pts-", StringComparison.Ordinal)
        && key.AsSpan(4).IndexOfAnyExcept("0123456789ABCDEF") < 0;
}

public sealed record StoneQuery(string Action, long Id = 0, long Price = 0, bool Listed = false, int Page = 1, int Limit = 20);
public sealed record ShopReply(bool Success, int Amount, string? Payload = null);

public static partial class PreviewCatalog
{
    /// <summary>
    /// The category of the packs of Ogrines, by the name the client gives it: the button that adds more of them looks for that name (dgo, 17486),
    /// and without it opens the browser at Ankama's web to buy them.
    /// </summary>
    internal const string ReloadsKey = "ogrins";

    private const string Reloads = "1";

    /// <summary>The picture across the first page, which only whoever has one can give.</summary>
    internal const string Banner = "banner" + ShopArt.Ending;

    internal const string SeedKey = "ascension";
    internal static readonly Offer Seed = new(SeedKey, "Graine d’ascension", 10000, null);
    internal sealed record Category(string Id, string Name, string[] Keys);
    internal sealed record Offer(string Key, string Name, int? ListedPrice, decimal? Euros, int Item = 0, int Quantity = 1)
    {
        // Shopi exposes a numeric string for completion events, separate from the catalog key.
        public string Id => Key == SeedKey ? "29551" : (FirstArticle + Index.ByKey[Key].Position).ToString(System.Globalization.CultureInfo.InvariantCulture);
        // Reloads go through the client's checkout for free things, and only where the wallet simulates them.
        public int Reload => Key switch { "og0" => 1000, "og1" => 6000, "og2" => 13000, "og3" => 28000, "og4" => 47000, _ => 0 };
        public int? Ogrines => Reload > 0 ? 0 : ListedPrice;
        public int Bonus => Key switch { "packs3" => 13000, "packs4" => 28000, _ => Reload };
        public int Days => Key switch
        {
            "boost0" => 7, "packs0" or "packs2" => 15,
            "boost1" or "packs3" or "packs6" or "packs10" => 30,
            "packs4" or "packs7" => 90, "packs8" => 180, "packs9" => 360, _ => 0,
        };
        public int Stones => Key switch { "og5" => 5, "og6" => 1, _ => 0 };
        public int Vault => Key switch { "storage0" or "packs10" => 1, "packs4" => 3, _ => 0 };
        public int Slots => Key == "services4" ? 1 : 0;
        public string DisplayName => Reload == 0 ? Name : $"{Name} · 0 €";
        public string Description => string.Join(" · ", Details());
        private IEnumerable<string> Details()
        {
            if (Key == SeedKey)
                yield return "Niveau 245, équipement, monture, familier et compagnon. Récupérez la graine dans Objets cadeau (Graine de Wakfuli), puis retrouvez-la dans les objets du compte. Tapez .ascension sur le personnage choisi.";
            if (Reload > 0) yield return "Gratuit : aucun paiement réel";
            if (Bonus > 0) yield return $"{Bonus} ogrines";
            if (Days > 0) yield return $"Booster {Days} jours";
            if (Stones > 0) yield return $"{Stones} × 3 000 ogrines à échanger contre des kamas";
            if (Vault > 0) yield return $"Onglets de coffre supplémentaires : {Vault}";
            if (Slots > 0) yield return Name;
            if (Contents.Length > 0) yield return "À récupérer dans Cadeaux et récompenses, onglet Objets cadeau";
        }
        public int[][] Contents => Key switch
        {
            "cons5" => [[Item, Quantity], [22458, 1], [22459, 1], [22460, 1], [22461, 1], [22462, 1]],
            "att28" => [[Item, 1], [31593, 1], [31594, 1]],
            "packs0" => [[33659, 1], [33673, 1], [33677, 1]],
            "packs1" => [[31398, 1], [31405, 1], [31408, 1]],
            "packs2" => [[33657, 1], [33672, 1], [12491, 1]],
            "packs3" => [[33657, 1], [33664, 1], [33672, 1], [33676, 1], [12491, 1]],
            "packs4" => [[33657, 1], [33664, 1], [33672, 1], [33676, 1], [33675, 1], [12491, 2], [23135, 1]],
            "packs5" => [[32255, 1], [32271, 1], [32393, 1]],
            "packs6" => [[33365, 1], [33370, 1], [33368, 1], [33374, 1]],
            "packs7" => [[33365, 1], [33370, 1], [33368, 1], [33374, 1]],
            "packs8" => [[32934, 1], [32945, 1], [32939, 1], [33027, 1]],
            "packs9" => [[32934, 1], [32945, 1], [32939, 1], [33027, 1], [32935, 1], [32946, 1], [32940, 1], [33028, 1], [32954, 1]],
            "packs10" => [[30882, 1], [12491, 1], [27904, 1]],
            "packs12" => [[27902, 1], [10507, 1], [27901, 1], [27900, 1], [10500, 1], [12212, 1], [18394, 1]],
            "packs13" => [[21941, 1], [12207, 1], [12211, 1], [10496, 1], [10511, 1], [8201, 1], [12208, 1]],
            "packs14" => [[21946, 1], [18395, 1], [11286, 1], [10502, 1], [10505, 1], [12210, 1], [12213, 1]],
            "packs15" => [[24285, 1], [12215, 1], [10488, 1], [8194, 1], [12209, 1], [10487, 1], [12214, 1]],
            "services0" => [[19164, 1]],
            "services1" => [[19165, 1]],
            "services2" => [[19166, 1]],
            "services3" => [[25101, 1], [25100, 1]],
            "services5" => [[18292, 1]],
            "packs11" => new[] { "packs12", "packs13", "packs14", "packs15" }.SelectMany(k => Find(k)!.Contents).ToArray(),
            _ => Item == 0 ? [] : [[Item, Quantity]],
        };
    }

    private const int FirstArticle = 100000;
    internal static Offer? ById(string? id) => id == Seed.Id ? Seed :
        int.TryParse(id, out int number) && number >= FirstArticle && number - FirstArticle < Offers.Length &&
        Offers[number - FirstArticle].Id == id ? Offers[number - FirstArticle] : null;

    // Build after the partial class has initialized all storefront rows.
    private static class Index
    {
        internal static readonly Dictionary<string, (Offer Offer, int Position)> ByKey =
            Offers.Select((offer, position) => (Offer: offer, Position: position))
                .ToDictionary(row => row.Offer.Key, StringComparer.Ordinal);
    }

    internal static Offer? Find(string? key) => key == SeedKey ? Seed :
        key != null && Index.ByKey.TryGetValue(key, out var row) ? row.Offer : null;

    private static object Reference(Offer offer, int item, string? address)
    {
        string id = item.ToString(System.Globalization.CultureInfo.InvariantCulture);
        string name = offer.Name;
        object[] images = address == null ? [] : [new { key = "GALLERY", uri = $"{address}/pts/art/{offer.Key}{ShopArt.Ending}" }];
        if (item == 0)
            return new { discriminator = "ClassicReference", classic_reference = new { id = offer.Id, name, description = name, images } };
        return new { discriminator = "GameActionReference", game_action_reference = new
        {
            id, name, description = name, images,
            definition = new { id, actions = new[] { new { discriminator = "WakfuItemAction", wakfu_item_action = new { item_id = id } } } },
        } };
    }

    private static IEnumerable<object> References(Offer offer, string? address)
    {
        int line = 0;
        foreach (var item in offer.Contents)
            yield return new { line_number = ++line, quantity = item[1], reference = Reference(offer, item[0], address) };
        // The native wallet adds SingleReference.quantity after a successful purchase.
        if (offer.Bonus > 0)
            yield return new
            {
                line_number = ++line, quantity = offer.Bonus,
                reference = new { discriminator = "OgrineReference", ogrine_reference = new
                    { id = "OGR", name = "Ogrines", description = "Ogrines", images = Array.Empty<object>() } },
            };
        if (line == 0)
            yield return new { line_number = 1, quantity = 1, reference = Reference(offer, 0, address) };
    }

    internal static object Article(Offer offer, string? address, bool chosen = false, string? lookupKey = null)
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
        object[] empty = [];
        string label = offer.Description;
        object[] media = address == null ? [] : [new { discriminator = "MediaImage", media_image = new {
            type = "GALLERY", key = offer.Key, image = new { uri = $"{address}/pts/art/{offer.Key}{ShopArt.Ending}" } } }];
        if (chosen)
            return new { id = offer.Id, name = offer.DisplayName, media, chosen_references = empty, payment_modes = prices,
                promotions = empty, max_quantity = 1 };
        return new
        {
            id = offer.Id, key = lookupKey ?? offer.Key, name = offer.DisplayName, type = "CLASSIC",
            description = label, short_description = label, subtitle = label, media,
            single_references = References(offer, address),
            choosable_references = empty, payment_modes = prices,
            promotions = empty, notices = empty, metadata = empty, purchase_alone = true, max_quantity = 1,
        };
    }

    public static string? Read(string resource, JsonElement request, string? address = null, bool ascension = false, bool banner = false)
    {
        string? Value(string key) => request.ValueKind == JsonValueKind.Object && request.TryGetProperty(key, out var v)
            && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
        int Integer(string key, int fallback) => request.ValueKind == JsonValueKind.Object && request.TryGetProperty(key, out var v)
            && v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out int n) ? n : fallback;
        if (resource == "categories")
            return JsonSerializer.Serialize(new { count = Categories.Length, values = Categories.Select(c =>
                new { id = c.Id, key = c.Id == Reloads ? ReloadsKey : c.Name.ToLowerInvariant(), name = c.Name, description = c.Name, level = 1, has_children = false,
                    parent_category_id = "0", image = new { uri = $"{address}/pts/art/category-{c.Id}{ShopArt.Ending}" } }) });
        if (resource == "promoteGroup")
        {
            var sections = new List<object> { new { discriminator = "PromoteSectionArticle", promote_section_article = new {
                key = "articles", title = "Accueil", description = "Boutique",
                targets = Home.Select(k => Article(Find(k)!, address)) } } };
            if (address != null && banner)
            {
                var featured = Find(Home[0])!;
                string uri = $"{address}/pts/art/{Banner}";
                sections.Add(new { discriminator = "PromoteSectionCarousel", promote_section_carousel = new {
                    promotes = new[] { new { name = featured.Name, description = "Peu importe la taille de la menace...",
                        thumbnail = uri, device_images = new[] { new { device = "DESKTOP", uri } },
                        target = new { discriminator = "ARTICLE", article = Article(featured, address) } } } } });
            }
            return JsonSerializer.Serialize(new { id = "pts", promote_sections = sections });
        }
        if (resource == "articles:get-by-key")
            return Find(Value("key") switch { "CONVERSION_STONE" => "og6", "CONVERSION_STONE_MULTI" => "og5", var k => k }) is { } one && (one != Seed || ascension) ? JsonSerializer.Serialize(Article(one, address, lookupKey: Value("key"))) : null;
        if (resource is not ("articles:search" or "catalog-pages:get"))
            return null;
        string? id = Value("category_id");
        IEnumerable<Offer> source = string.IsNullOrEmpty(id) ? Offers :
            Categories.FirstOrDefault(c => c.Id == id)?.Keys.Select(k => Find(k)!) ?? [];
        if (ascension && (string.IsNullOrEmpty(id) || id == "3")) source = source.Append(Seed);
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
