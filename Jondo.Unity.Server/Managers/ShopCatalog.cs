using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Jondo.Unity.Launcher;

namespace Jondo.Unity.Server.Managers;

/// <summary>The curated shop. Prices and deliverable contents are server-owned facts.</summary>
internal sealed class ShopCatalog
{
    internal const int MaximumLineQuantity = 100;
    internal const int MaximumCartLines = 30;
    internal const long MaximumAmount = 1_000_000_000_000;
    // Each request sees one immutable catalogue version. New offers, discounts,
    // seasonal windows and rotations become available without kicking players.
    // Previously paid receipts remain valid, while old unpaid carts fail
    // closed if their catalogue fingerprint no longer matches.
    private static readonly Lazy<ShopCatalogReloader> Current = new(
        () => new(Paths.ContentFile("shop/catalogue.json")));
    internal static ShopCatalog Live => Localized("fr");
    internal static ShopCatalog Localized(string language)
        => Current.Value.Current.WithSeed(Mods.AscensionMod.Enabled, language);

    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, ShopCatalog> _seedCatalogues = new();
    internal ShopCatalog WithSeed(bool enabled, string language)
    {
        if (!enabled || !Categories.Any(c => c.Id == "967")) return this;
        return _seedCatalogues.GetOrAdd(Jondo.Ascension.AscensionText.Locale(language), locale =>
        {
            var offer = Mods.AscensionMod.Offer(locale);
            // Locale changes labels only. The checkout must see the same offer fingerprint.
            return new ShopCatalog(new Document {
                SchemaVersion = 1, Version = Version, CapturedAt = CapturedAt, Categories = Categories.ToArray(),
                Articles = Articles.Prepend(offer).ToArray()
            }, Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Fingerprint + "|ascension:1:10000"))));
        });
    }
    internal string Version { get; }
    internal string Fingerprint { get; }
    internal DateTimeOffset CapturedAt { get; }
    internal IReadOnlyList<ShopCategory> Categories { get; }
    internal IReadOnlyList<ShopArticle> Articles { get; }
    private readonly Dictionary<string, ShopArticle> _articles;

    private ShopCatalog(Document document, string fingerprint)
    {
        if (document.SchemaVersion != 1 || string.IsNullOrWhiteSpace(document.Version))
            throw new InvalidDataException("Unsupported shop catalogue.");
        Version = document.Version;
        Fingerprint = fingerprint;
        CapturedAt = document.CapturedAt;
        Categories = Array.AsReadOnly(document.Categories ?? []);
        Articles = Array.AsReadOnly(document.Articles ?? []);
        if (Categories.Count > 500 || Articles.Count > 10_000)
            throw new InvalidDataException("Shop catalogue is too large.");
        var categories = new Dictionary<string, ShopCategory>(StringComparer.Ordinal);
        foreach (var category in Categories)
        {
            if (category is null || !ValidCatalogueId(category.Id) || string.IsNullOrWhiteSpace(category.Name)
                || !categories.TryAdd(category.Id, category))
                throw new InvalidDataException("Invalid or duplicate shop category.");
        }
        foreach (var category in Categories)
        {
            var visited = new HashSet<string>(StringComparer.Ordinal) { category.Id };
            string? parent = category.ParentId;
            while (!string.IsNullOrEmpty(parent))
            {
                if (!visited.Add(parent) || !categories.TryGetValue(parent, out var ancestor))
                    throw new InvalidDataException("Invalid shop category ancestry.");
                parent = ancestor.ParentId;
            }
        }
        _articles = new(StringComparer.Ordinal);
        foreach (var article in Articles)
        {
            if (article is null || !ValidCatalogueId(article.Id) || string.IsNullOrWhiteSpace(article.Name)
                || !_articles.TryAdd(article.Id, article))
                throw new InvalidDataException("Invalid or duplicate shop article.");
            article.Validate();
            if (article.CategoryIds.Any(id => !categories.ContainsKey(id)))
                throw new InvalidDataException($"Unknown category for shop article {article.Id}.");
        }
    }

    internal static ShopCatalog Load(string path) => Parse(File.ReadAllText(path));
    internal static ShopCatalog Parse(string json)
    {
        var document = JsonSerializer.Deserialize<Document>(json,
            new JsonSerializerOptions { PropertyNameCaseInsensitive = true })
            ?? throw new InvalidDataException("Empty shop catalogue.");
        return new(document, Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(json))));
    }

    internal ShopArticle? Find(string id) => id is null ? null : _articles.GetValueOrDefault(id);

    internal IReadOnlyList<ShopLine> ValidateLines(IEnumerable<ShopLine>? source, DateTimeOffset now,
        bool allowEmpty = false)
    {
        if (source is null) throw new ShopException(400, "invalid_cart");
        var lines = source.ToArray();
        if (lines.Length > MaximumCartLines || (!allowEmpty && lines.Length == 0))
            throw new ShopException(400, "invalid_cart");
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var line in lines)
        {
            if (line is null || !seen.Add(line.ArticleId ?? "") || line.Quantity <= 0
                || line.Quantity > MaximumLineQuantity)
                throw new ShopException(400, "invalid_quantity");
            var article = Find(line.ArticleId);
            if (article is null || !article.Available(now))
                throw new ShopException(409, "article_unavailable");
            if (article.Deliveries.Any(d => d.Kind == "accountService"))
                throw new ShopException(409, "account_service_parameters_required");
            if (line.Quantity > article.MaxQuantity)
                throw new ShopException(400, "quantity_limit");
            if (article.PurchaseAlone && (lines.Length != 1 || line.Quantity != 1))
                throw new ShopException(409, "purchase_alone");
        }
        return Array.AsReadOnly(lines);
    }

    internal long Total(IReadOnlyList<ShopLine> lines, ShopCurrency currency, DateTimeOffset now)
    {
        ValidateLines(lines, now);
        try
        {
            long total = 0;
            foreach (var line in lines)
            {
                var article = Find(line.ArticleId)!;
                long unit = article.Price(currency) ?? throw new ShopException(409, "payment_mode_unavailable");
                total = checked(total + checked(unit * line.Quantity));
                if (total > MaximumAmount) throw new ShopException(400, "amount_limit");
            }
            return total;
        }
        catch (OverflowException) { throw new ShopException(400, "amount_limit"); }
    }

    private static bool ValidCatalogueId(string? value) => int.TryParse(value, NumberStyles.None,
        CultureInfo.InvariantCulture, out int id) && id > 0 && value == id.ToString(CultureInfo.InvariantCulture);

    internal static bool ValidId(string? value) => !string.IsNullOrWhiteSpace(value)
        && value.Length <= 128 && value.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.' or ':');

    private sealed class Document
    {
        public int SchemaVersion { get; init; }
        public string Version { get; init; } = "";
        public DateTimeOffset CapturedAt { get; init; }
        public ShopCategory[]? Categories { get; init; }
        public ShopArticle[]? Articles { get; init; }
    }
}

internal enum ShopCurrency { JondoCoins, Ogrines }
internal sealed record ShopLine(string ArticleId, int Quantity);
internal sealed class ShopException(int statusCode, string code) : Exception(code)
{
    internal int StatusCode { get; } = statusCode;
    internal string Code { get; } = code;
}
internal sealed record ShopCategory
{
    public string Id { get; init; } = "";
    public string Name { get; init; } = "";
    public string? ParentId { get; init; }
    public string? ImageUrl { get; init; }
}

internal sealed record ShopArticle
{
    public string Id { get; init; } = "";
    public string? Key { get; init; }
    public string Name { get; init; } = "";
    public string Description { get; init; } = "";
    public string? ShortDescription { get; init; }
    public string[] CategoryIds { get; init; } = [];
    public string? ImageUrl { get; init; }
    public string? OfficialUrl { get; init; }
    public string[] SourceUrls { get; init; } = [];
    public DateTimeOffset? ObservedAt { get; init; }
    public long? LocalCoinPrice { get; init; }
    public string? OfficialEuroPrice { get; init; }
    public long? OgrinePrice { get; init; }
    public string? OriginalEuroPrice { get; init; }
    public long? OriginalOgrinePrice { get; init; }
    public int? DiscountPercent { get; init; }
    public long? OriginalJondoCoinPrice => OriginalEuroPrice is null ? null : EuroToCoins(OriginalEuroPrice);
    public int MaxQuantity { get; init; } = ShopCatalog.MaximumLineQuantity;
    public bool Enabled { get; init; }
    public bool IsFree { get; init; }
    public string? DisabledReason { get; init; }
    public bool PurchaseAlone { get; init; }
    public int? PerAccountLimit { get; init; }
    public long? Stock { get; init; }
    public DateTimeOffset? AvailableFrom { get; init; }
    public DateTimeOffset? AvailableUntil { get; init; }
    public ShopDelivery[] Deliveries { get; init; } = [];

    public long? JondoCoinPrice => OfficialEuroPrice is null ? LocalCoinPrice : EuroToCoins(OfficialEuroPrice, IsFree);

    internal static long EuroToCoins(string euro, bool allowZero = false)
    {
        if (string.IsNullOrWhiteSpace(euro)
            || !decimal.TryParse(euro, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var amount)
            || amount < 0 || (!allowZero && amount == 0) || amount > ShopCatalog.MaximumAmount / 100m || decimal.Round(amount, 2) != amount)
            throw new InvalidDataException("An official euro price must be positive with at most two decimal places.");
        return checked((long)(amount * 100m));
    }

    internal long? Price(ShopCurrency currency) => currency switch
    {
        ShopCurrency.JondoCoins => JondoCoinPrice,
        ShopCurrency.Ogrines when !IsFree && !Deliveries.Any(d => d.Kind == "ogrines") => OgrinePrice,
        _ => null
    };

    internal bool Available(DateTimeOffset now) => Enabled
        && (!AvailableFrom.HasValue || AvailableFrom.Value <= now)
        && (!AvailableUntil.HasValue || now < AvailableUntil.Value);

    internal void Validate()
    {
        if (CategoryIds is null || SourceUrls is null || Deliveries is null
            || MaxQuantity is < 1 or > ShopCatalog.MaximumLineQuantity
            || PerAccountLimit is <= 0 || Stock is < 0
            || LocalCoinPrice is <= 0 or > ShopCatalog.MaximumAmount
            || (LocalCoinPrice.HasValue && (OfficialEuroPrice is not null || IsFree))
            || OgrinePrice is <= 0 or > ShopCatalog.MaximumAmount
            || OriginalOgrinePrice is <= 0 or > ShopCatalog.MaximumAmount
            || DiscountPercent is < 1 or > 100
            || (AvailableFrom.HasValue && AvailableUntil.HasValue && AvailableUntil <= AvailableFrom))
            throw new InvalidDataException($"Invalid shop article {Id}.");
        _ = JondoCoinPrice;
        if ((OriginalJondoCoinPrice.HasValue && JondoCoinPrice.HasValue && OriginalJondoCoinPrice < JondoCoinPrice)
            || (OriginalOgrinePrice.HasValue && OgrinePrice.HasValue && OriginalOgrinePrice < OgrinePrice))
            throw new InvalidDataException($"Invalid original price for shop article {Id}.");
        if (!Enabled) return; // An unsupported official offer remains visibly unavailable, never chargeable.
        if (IsFree && (JondoCoinPrice != 0 || OgrinePrice is not null || PerAccountLimit != 1 || MaxQuantity != 1))
            throw new InvalidDataException("A free offer must have an explicit zero price and a one-per-account limit.");
        if (JondoCoinPrice is null && OgrinePrice is null)
            throw new InvalidDataException($"Shop article {Id} has no verified price.");
        if (Deliveries.Length is < 1 or > 256)
            throw new InvalidDataException($"Shop article {Id} has no supported delivery.");
        foreach (var delivery in Deliveries)
        {
            if (delivery is null || delivery.Quantity <= 0 || delivery.Quantity > ShopCatalog.MaximumAmount
                || (delivery.Name is not null && (string.IsNullOrWhiteSpace(delivery.Name) || delivery.Name.Length > 256)))
                throw new InvalidDataException($"Invalid delivery for shop article {Id}.");
            if (delivery.BindingDays is <= 0 or > 3_660
                || (delivery.BindingDays.HasValue && delivery.AccountBound)
                || (delivery.Kind != "item" && (delivery.BindingDays.HasValue || delivery.AccountBound)))
                throw new InvalidDataException($"Invalid binding for shop article {Id}.");
            if (delivery.Reference is not null && delivery.Kind != "accountService")
                throw new InvalidDataException($"Unexpected service reference for shop article {Id}.");
            bool supported = delivery.Kind switch
            {
                "item" => delivery.Gid > 0 && delivery.Quantity <= 10_000,
                "ogrines" => delivery.Gid == 0,
                "subscriptionDays" => delivery.Gid == 0 && delivery.Quantity <= 3_660,
                "havenbagTheme" => delivery.Gid > 0 && delivery.Quantity == 1,
                "havenbagRooms" => delivery.Gid == 0 && delivery.Quantity <= HavenBagAccess.MaximumRooms - HavenBagAccess.BaseRooms,
                "characterSlots" => delivery.Gid == 0 && delivery.Quantity <= CharacterSlotEntitlements.MaximumSlots,
                "accountService" => delivery.Gid == 0 && delivery.Quantity == 1
                    && delivery.Reference is "nickname" or "restoreCharacter",
                _ => false
            };
            if (!supported) throw new InvalidDataException($"Unsupported delivery for shop article {Id}.");
        }
        if (Deliveries.Any(d => d.Kind == "accountService")
            && (Deliveries.Length != 1 || MaxQuantity != 1 || !PurchaseAlone || IsFree))
            throw new InvalidDataException("An account service must be sold alone with quantity one.");
        if (Deliveries.Any(d => d.Kind == "ogrines") && OgrinePrice is not null)
            throw new InvalidDataException("Ogrine packs cannot be purchased with ogrines.");
    }
}

internal sealed record ShopDelivery
{
    public string Kind { get; init; } = "";
    public string? Name { get; init; }
    public string? Reference { get; init; }
    public int Gid { get; init; }
    public long Quantity { get; init; }
    public int? BindingDays { get; init; }
    public bool AccountBound { get; init; }
}
