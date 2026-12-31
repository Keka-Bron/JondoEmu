using System.Collections.Specialized;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using Jondo.Unity.Server.Managers;

namespace Jondo.Unity.Server.Network;

/// <summary>
/// Adapter for the Shopi v1 contract embedded in the native 3.6 client. The game keeps its own
/// catalogue, article previews, confirmation and gift screens. Only server-owned prices and
/// contents enter the shop store; an API key must resolve to a positive account before any route.
/// </summary>
internal static class ShopHttpApi
{
    internal const string Prefix = "/json/Shop/v1/";
    internal const string NativeShop = "DOFUS_UNITY_INGAME";
    internal const string AccessTokenPath = "/json/Ankama/v5/Account/GetAccessTokenFromAnkamaApiKey";
    private const string OgrinesAccountPath = "/json/Ankama/v5/Money/OgrinsAccount";
    private const string OgrinesAmountPath = "/json/Ankama/v5/Money/OgrinsAmount";
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };
    internal sealed record Response(int StatusCode, string Json);

    // Keep only public, authenticated catalogue projections. The snapshot owns the cache
    // lifetime. Timed offers bypass caching so a price page never outlives availability.
    private sealed class PublicPages(ShopCatalog catalog)
    {
        internal readonly bool Timed = catalog.Articles.Any(a => a.AvailableFrom.HasValue || a.AvailableUntil.HasValue);
        internal readonly System.Collections.Concurrent.ConcurrentDictionary<(string, string?, int), Response> Entries = new();
    }
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<ShopCatalog, PublicPages> Pages = new();

    private static Response Browse(ShopCatalog catalog, string route, string? category, int page, Func<Response> render)
    {
        var pages = Pages.GetValue(catalog, static c => new PublicPages(c));
        // Bound memory independently of user-supplied page numbers and category strings.
        if (pages.Timed || page > 5)
            return render();
        var key = (route, category, page);
        if (pages.Entries.TryGetValue(key, out var cached)) return cached;
        if (pages.Entries.Count >= 64) return render();
        return pages.Entries.GetOrAdd(key, _ => render());
    }

    internal static bool Handles(string path) => path.StartsWith(Prefix, StringComparison.Ordinal)
        || path is OgrinesAccountPath or OgrinesAmountPath or AccessTokenPath;

    internal static async Task<Response> RespondAsync(string path, string method, string body,
        NameValueCollection query, long account, ShopCatalog? catalog = null, ShopStore? receiptStore = null,
        string? authenticatedToken = null)
    {
        try
        {
            if (method == "OPTIONS") return Json(204, new { });
            if (account <= 0) throw new ShopException(401, "authentication_required");
            if (path == AccessTokenPath)
            {
                RequireMethod(method, "GET");
                // The native API-key service copies this token into Shopi.Configuration. Reuse
                // only the credential that actually authenticated this request, for that account.
                if (string.IsNullOrWhiteSpace(authenticatedToken)
                    || ClientLaunchRegistry.ResolveToken(authenticatedToken) != account)
                    throw new ShopException(401, "authentication_required");
                return Json(200, new { token = authenticatedToken });
            }
            if (path is OgrinesAccountPath or OgrinesAmountPath)
            {
                RequireMethod(method, "GET");
                var wallet = await ShopService.WalletAsync(account);
                if (path == OgrinesAmountPath) return Json(200, OgrinesBalance(wallet.Ogrines));
                return Json(200, new[] { new
                {
                    id = "jondo-ogrines", date_creation = "2026-01-01 00:00:00",
                    date_action_subscription = "", date_expiration = "2099-12-31 23:59:59",
                    amount = wallet.Ogrines, amount_left = wallet.Ogrines,
                    id_subscription = 0, forbidden_usages = ""
                } });
            }

            var route = ParseRoute(path);
            catalog ??= ShopCatalog.Localized(path.Substring(Prefix.Length, 2));
            using var document = ParseBody(body);
            var input = document.RootElement;
            var now = DateTimeOffset.UtcNow;

            if (route == "wallet")
            {
                RequireMethod(method, "GET");
                var wallet = await ShopService.WalletAsync(account);
                return Json(200, new { account_id = account.ToString(CultureInfo.InvariantCulture),
                    jondo_coins = wallet.JondoCoins, ogrines = wallet.Ogrines });
            }
            if (route == "categories")
            {
                RequireMethod(method, "GET");
                var parent = query["parent_category_id"];
                // Unity 3.6 loads the menu once without paging. Keep explicit limits for API callers.
                int page = Page(query), limit = QueryInteger(query["limit"], 100, 1, 100);
                Response RenderCategories()
                {
                    var all = catalog.Categories.Where(c => string.IsNullOrEmpty(parent) || c.ParentId == parent).ToArray();
                    return Json(200, List(all.Skip(checked((page - 1) * limit)).Take(limit)
                        .Select(c => Category(catalog, c)).ToArray(), all.Length));
                }
                return parent is null && limit == 100
                    ? Browse(catalog, route, null, page, RenderCategories) : RenderCategories();
            }
            if (route.StartsWith("categories/", StringComparison.Ordinal))
            {
                RequireMethod(method, "GET");
                var segments = route.Split('/');
                var category = catalog.Categories.FirstOrDefault(c => c.Id == Resolve(catalog, segments[1]))
                    ?? throw new ShopException(404, "category_not_found");
                return segments.Length == 2 ? Json(200, Category(catalog, category))
                    : segments.Length == 3 && segments[2] == "breadcrumb"
                        ? Json(200, new { categories = Breadcrumb(catalog, category.Id) })
                    : segments.Length == 3 && segments[2] == "promoteGroup"
                        ? Json(200, Promote(catalog, category.Id))
                    : throw new ShopException(404, "route_not_found");
            }
            if (route == "promoteGroup")
            {
                RequireMethod(method, "GET");
                return Browse(catalog, route, null, 1, () => Json(200, Promote(catalog, null)));
            }
            if (route == "catalog-pages:get")
            {
                RequireMethod(method, "POST");
                var category = OptionalString(input, "category_id");
                int limit = Integer(input, "limit", 24, 1, 100);
                // The native Shopi client sends page 1 for the first page.
                int page = Integer(input, "page", 1, 1, 100_000);
                Response RenderPage()
                {
                    var articles = SelectArticles(catalog, category).ToArray();
                    var sort = new { discriminator = "RelevanceSort" };
                    return Json(200, new { articles = List(articles.Skip(checked((page - 1) * limit))
                        .Take(limit).Select(a => Article(catalog, a)).ToArray(), articles.Length),
                        possible_sorts = new[] { sort }, current_sort = sort });
                }
                return limit == 24 ? Browse(catalog, route, category, page, RenderPage) : RenderPage();
            }
            if (route is "articles" or "articles:search" or "articles:get-by-key")
            {
                RequireMethod(method, route == "articles" ? "GET" : "POST");
                if (route == "articles:get-by-key")
                {
                    var key = RequiredString(input, "key");
                    var article = catalog.Articles.FirstOrDefault(a => (a.Key ?? a.Id) == key)
                        ?? throw new ShopException(404, "article_not_found");
                    return Json(200, Article(catalog, article));
                }
                var category = route == "articles" ? query["category_id"] : OptionalString(input, "category_id");
                IEnumerable<ShopArticle> articles = SelectArticles(catalog, category);
                if (route == "articles:search")
                {
                    var text = RequiredString(input, "text");
                    if (text.Length > 256) throw new ShopException(400, "invalid_search");
                    articles = articles.Where(a => a.Name.Contains(text, StringComparison.OrdinalIgnoreCase)
                        || a.Description.Contains(text, StringComparison.OrdinalIgnoreCase));
                }
                else if (query.GetValues("article_ids") is { Length: > 0 } ids)
                {
                    var selected = ids.SelectMany(id => id.Split(',')).ToHashSet(StringComparer.Ordinal);
                    articles = articles.Where(a => selected.Contains(a.Id));
                }
                var all = articles.ToArray();
                int limit = route == "articles" ? Limit(query) : Integer(input, "limit", 24, 1, 100);
                int page = route == "articles" ? Page(query) : 1;
                return Json(200, List(all.Skip(checked((page - 1) * limit)).Take(limit)
                    .Select(a => Article(catalog, a)).ToArray(), all.Length));
            }
            if (route.StartsWith("articles/", StringComparison.Ordinal))
            {
                RequireMethod(method, "GET");
                var segments = route.Split('/');
                var article = catalog.Find(segments[1]) ?? throw new ShopException(404, "article_not_found");
                return segments.Length == 2 ? Json(200, Article(catalog, article))
                    : segments.Length == 3 && segments[2] == "breadcrumb"
                        ? Json(200, new { categories = Breadcrumb(catalog, article.CategoryIds.FirstOrDefault()) })
                        : throw new ShopException(404, "route_not_found");
            }
            if (route == "carts")
            {
                RequireMethod(method, "POST");
                var cart = await ShopService.CreateCartAsync(account, ParseLines(input), catalog);
                return Json(200, Cart(catalog, cart));
            }
            if (route.StartsWith("carts/", StringComparison.Ordinal))
            {
                var segments = route.Split('/');
                var cartId = segments[1].Split(':')[0];
                if (!Guid.TryParse(cartId, out _)) throw new ShopException(404, "cart_not_found");
                var cart = (receiptStore ?? ShopStore.Live).GetCart(account, cartId);
                if (segments.Length == 2 && !segments[1].Contains(':'))
                {
                    if (method is "PUT" or "PATCH")
                        cart = ShopStore.Live.UpdateCart(account, cartId, ParseLines(input), catalog);
                    else RequireMethod(method, "GET");
                    return Json(200, Cart(catalog, cart));
                }
                if ((segments.Length == 3 && segments[2] == "estimated-totals")
                    || (segments.Length == 2 && segments[1].EndsWith(":estimated-totals", StringComparison.Ordinal)))
                {
                    RequireMethod(method, "GET", "POST");
                    return Json(200, new { estimated_totals = Totals(catalog, cart) });
                }
                if (segments.Length == 3 && segments[2] == "payment-modes")
                {
                    RequireMethod(method, "GET");
                    return Json(200, List(PaymentModes(catalog, cart)));
                }
                if (segments.Length == 3 && segments[2] == "orders")
                {
                    RequireMethod(method, "POST");
                    var currency = ParsePayment(input, account);
                    if (cart.OrderId is { } receiptId)
                    {
                        var receipt = (receiptStore ?? ShopStore.Live).GetOrder(account, receiptId);
                        if (receipt.Currency != currency) throw new ShopException(409, "payment_mode_mismatch");
                        ValidateQuotedAmount(input, receipt.Amount, currency);
                        // The immutable receipt survives catalogue edits, offer removal and cart
                        // expiry. Recovering a lost response never consults today's price.
                        return Json(200, Order(catalog, receipt));
                    }
                    ValidateConfirmedLines(input, cart);
                    long total = catalog.Total(cart.Lines, currency, now);
                    ValidateQuotedAmount(input, total, currency);
                    var order = await ShopService.CheckoutAsync(account, cart, currency, total, catalog);
                    return Json(200, Order(catalog, order));
                }
                throw new ShopException(404, "route_not_found");
            }
            if (route.StartsWith("payment/providers/ankama/types/", StringComparison.Ordinal))
            {
                RequireMethod(method, "POST");
                var currency = route switch
                {
                    "payment/providers/ankama/types/goultine:create-payment" => ShopCurrency.JondoCoins,
                    "payment/providers/ankama/types/ogrine:create-payment" => ShopCurrency.Ogrines,
                    _ => throw new ShopException(400, "payment_mode_unavailable")
                };
                var order = (receiptStore ?? ShopStore.Live).GetOrder(account, RequiredString(input, "order_id"));
                if (order.Currency != currency) throw new ShopException(409, "payment_mode_mismatch");
                // CreateOrder committed the confirmed purchase atomically. The native payment
                // acknowledgement is only a receipt lookup, including after a lost response.
                return Json(200, new { payment_id = order.Id, order_id = order.Id });
            }
            throw new ShopException(404, "route_not_found");
        }
        catch (ShopException ex) { return Json(ex.StatusCode, new { error = ex.Code, message = ex.Code }); }
        catch (Exception ex) when (ex is JsonException or FormatException or OverflowException)
        { return Json(400, new { error = "invalid_request", message = "invalid_request" }); }
    }

    private static Response Json(int status, object value) => new(status, JsonSerializer.Serialize(value, JsonOptions));
    private static object List(object[] values, int? count = null) => new { count = count ?? values.Length, values };
    private static void RequireMethod(string actual, params string[] allowed)
    {
        if (!allowed.Contains(actual, StringComparer.Ordinal)) throw new ShopException(405, "method_not_allowed");
    }
    internal static string ParseRoute(string path)
    {
        if (!path.StartsWith(Prefix, StringComparison.Ordinal)) throw new ShopException(404, "route_not_found");
        var parts = path[Prefix.Length..].Trim('/').Split('/');
        if (parts.Length < 4 || parts[0] is not ("fr" or "en" or "de" or "es" or "pt" or "ru")
            || parts[1] != "shops" || parts[2] != NativeShop)
            throw new ShopException(404, "shop_not_found");
        return string.Join('/', parts[3..]);
    }
    private static int Limit(NameValueCollection query) => QueryInteger(query["limit"], 24, 1, 100);
    private static int Page(NameValueCollection query) => QueryInteger(query["page"], 1, 1, 100_000);
    private static int QueryInteger(string? value, int fallback, int min, int max)
    {
        if (value is null) return fallback;
        if (!int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var n) || n < min || n > max)
            throw new ShopException(400, "invalid_pagination");
        return n;
    }
    private static JsonDocument ParseBody(string body)
    {
        var document = JsonDocument.Parse(string.IsNullOrWhiteSpace(body) ? "{}" : body,
            new JsonDocumentOptions { MaxDepth = 32 });
        try
        {
            if (document.RootElement.ValueKind != JsonValueKind.Object) throw new ShopException(400, "invalid_request");
            CheckUniqueProperties(document.RootElement);
            return document;
        }
        catch { document.Dispose(); throw; }
    }
    private static void CheckUniqueProperties(JsonElement element)
    {
        if (element.ValueKind == JsonValueKind.Object)
        {
            var names = new HashSet<string>(StringComparer.Ordinal);
            foreach (var property in element.EnumerateObject())
            {
                if (!names.Add(property.Name)) throw new ShopException(400, "duplicate_property");
                CheckUniqueProperties(property.Value);
            }
        }
        else if (element.ValueKind == JsonValueKind.Array)
            foreach (var child in element.EnumerateArray()) CheckUniqueProperties(child);
    }
    private static string? OptionalString(JsonElement input, string name)
    {
        if (!input.TryGetProperty(name, out var value) || value.ValueKind == JsonValueKind.Null) return null;
        if (value.ValueKind != JsonValueKind.String) throw new ShopException(400, "invalid_request");
        return value.GetString();
    }
    private static string RequiredString(JsonElement input, string name)
    {
        var value = OptionalString(input, name);
        if (string.IsNullOrEmpty(value) || value.Length > 256) throw new ShopException(400, "invalid_request");
        return value;
    }
    private static int Integer(JsonElement input, string name, int fallback, int min, int max)
    {
        if (!input.TryGetProperty(name, out var value)) return fallback;
        if (value.ValueKind != JsonValueKind.Number || !value.TryGetInt32(out int n) || n < min || n > max)
            throw new ShopException(400, "invalid_request");
        return n;
    }
    private static JsonElement Object(JsonElement input, string name)
    {
        if (!input.TryGetProperty(name, out var value) || value.ValueKind != JsonValueKind.Object)
            throw new ShopException(400, "invalid_request");
        return value;
    }
    internal static IReadOnlyList<ShopLine> ParseLines(JsonElement input)
    {
        if (!input.TryGetProperty("cart_details", out var details) || details.ValueKind != JsonValueKind.Array
            || details.GetArrayLength() > ShopCatalog.MaximumCartLines)
            throw new ShopException(400, "invalid_cart");
        var lines = new List<ShopLine>();
        foreach (var detail in details.EnumerateArray())
        {
            if (detail.ValueKind != JsonValueKind.Object
                || RequiredString(detail, "discriminator") != "CartDetailClassicRequest")
                throw new ShopException(400, "unsupported_cart_detail");
            var classic = Object(detail, "cart_detail_classic_request");
            if (classic.TryGetProperty("chosen_references", out var chosen)
                && (chosen.ValueKind != JsonValueKind.Array || chosen.GetArrayLength() != 0))
                throw new ShopException(400, "unsupported_choices");
            lines.Add(new(RequiredString(classic, "article_id"),
                Integer(classic, "quantity", 1, 1, ShopCatalog.MaximumLineQuantity)));
        }
        return lines;
    }
    internal static void ValidateConfirmedLines(JsonElement input, ShopCart cart)
    {
        // This is the content displayed by the final native confirmation, not a second read
        // of a mutable cart. It also detects an edit made before this HTTP request began.
        if (!input.TryGetProperty("confirmed_lines", out var confirmed)
            || confirmed.ValueKind != JsonValueKind.Array || confirmed.GetArrayLength() == 0
            || confirmed.GetArrayLength() > ShopCatalog.MaximumCartLines)
            throw new ShopException(400, "cart_confirmation_required");
        var lines = new List<ShopLine>();
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var line in confirmed.EnumerateArray())
        {
            if (line.ValueKind != JsonValueKind.Object)
                throw new ShopException(400, "invalid_cart_confirmation");
            var article = RequiredString(line, "article_id");
            if (!ids.Add(article) || !line.TryGetProperty("quantity", out var quantity)
                || quantity.ValueKind != JsonValueKind.Number || !quantity.TryGetInt32(out int count)
                || count < 1 || count > ShopCatalog.MaximumLineQuantity)
                throw new ShopException(400, "invalid_cart_confirmation");
            lines.Add(new(article, count));
        }
        if (!lines.OrderBy(l => l.ArticleId, StringComparer.Ordinal)
            .SequenceEqual(cart.Lines.OrderBy(l => l.ArticleId, StringComparer.Ordinal)))
            throw new ShopException(409, "cart_changed");
    }

    internal static ShopCurrency ParsePayment(JsonElement input, long account)
    {
        var accountId = OptionalString(input, "account_id");
        if (accountId is not null && accountId != account.ToString(CultureInfo.InvariantCulture))
            throw new ShopException(403, "account_mismatch");
        if (input.TryGetProperty("options", out var options)
            && (options.ValueKind != JsonValueKind.Array || options.GetArrayLength() != 0))
            throw new ShopException(400, "unsupported_options");
        var payment = Object(input, "payment");
        if (RequiredString(payment, "discriminator") != "VIRTUAL")
            throw new ShopException(400, "payment_mode_unavailable");
        return RequiredString(Object(payment, "virtual_payment_request"), "payment_mode_id") switch
        {
            "GO" => ShopCurrency.JondoCoins, "OG" => ShopCurrency.Ogrines,
            _ => throw new ShopException(400, "payment_mode_unavailable")
        };
    }
    internal static void ValidateQuotedAmount(JsonElement input, long total, ShopCurrency currency)
    {
        var payment = Object(Object(input, "payment"), "virtual_payment_request");
        if (!payment.TryGetProperty("amount", out var amount) || amount.ValueKind != JsonValueKind.Number
            || !amount.TryGetDecimal(out var quoted) || quoted != total
            || RequiredString(payment, "currency") != Currency(currency))
            throw new ShopException(409, "price_changed");
    }
    // MoneyBalance requires both fields; the native total-balance handler ignores account lots.
    internal static object OgrinesBalance(long amount) => new { currency = "OGR", amount };

    private static string Mode(ShopCurrency currency) => currency == ShopCurrency.JondoCoins ? "GO" : "OG";
    private static string Currency(ShopCurrency currency) => currency == ShopCurrency.JondoCoins ? "JC" : "OGR";
    private static object Price(long amount, ShopCurrency currency, long? originalAmount = null) =>
        new { amount, original_amount = originalAmount ?? amount, currency = Currency(currency) };
    private static string NativeImageUri(string? url)
    {
        if (string.IsNullOrEmpty(url)) return "";
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Host != "static.ankama.com") return url;
        // The native client appends its own .wNhN rendition. Feeding a web-store thumbnail
        // creates a double suffix and a CDN 404; retain the official source in the catalogue.
        return System.Text.RegularExpressions.Regex.Replace(url,
            @"\.w[0-9]+h[0-9]+(?=\.(?:png|jpe?g|webp)(?:[?#].*)?$)", "",
            System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant);
    }
    private static object Image(string? url) => new { uri = NativeImageUri(url) };
    private static object[] Media(string? url) => string.IsNullOrWhiteSpace(url) ? [] :
        [new { discriminator = "MediaImage", media_image = new { image = Image(url), type = "original", key = "main" } }];
    private static object[] ArticlePrices(ShopArticle article) => Enum.GetValues<ShopCurrency>()
        .Where(c => article.Price(c).HasValue).Select(c => (object)new
        {
            discriminator = "ArticleVirtualPaymentMode",
            article_virtual_payment_mode = new { payment_mode_id = Mode(c),
                promotion_ids = Array.Empty<string>(), price = Price(article.Price(c)!.Value, c,
                    c == ShopCurrency.JondoCoins ? article.OriginalJondoCoinPrice : article.OriginalOgrinePrice) }
        }).ToArray();
    internal static object Article(ShopCatalog catalog, ShopArticle article) => new
    {
        type = "CLASSIC", id = article.Id, key = article.Key ?? article.Id, name = article.Name,
        description = article.Description, short_description = article.ShortDescription ?? article.Description,
        subtitle = article.Available(DateTimeOffset.UtcNow) ? "" : article.DisabledReason ?? "Indisponible",
        media = Media(article.ImageUrl), single_references = References(article),
        choosable_references = Array.Empty<object>(), payment_modes = ArticlePrices(article),
        promotions = Array.Empty<object>(), notices = Array.Empty<object>(),
        countdown_to = article.Available(DateTimeOffset.UtcNow)
            ? article.AvailableUntil : new DateTimeOffset(2000, 1, 1, 0, 0, 0, TimeSpan.Zero),
        metadata = Array.Empty<object>(), purchase_alone = article.PurchaseAlone, max_quantity = article.MaxQuantity
    };
    private static object Reference(ShopArticle article, ShopDelivery delivery, int index)
    {
        var identity = article.Id + ":" + index;
        var images = string.IsNullOrEmpty(article.ImageUrl) ? Array.Empty<object>()
            : new[] { (object)new { uri = NativeImageUri(article.ImageUrl), key = "main" } };
        if (delivery.Kind == "item")
            return new
            {
                discriminator = "GameActionReference", game_action_reference = new
                {
                    id = identity, name = delivery.Name ?? article.Name, description = "", images,
                    definition = new { id = identity, actions = new[] { new {
                        discriminator = "DofusItemAction",
                        dofus_item_action = new { item_id = delivery.Gid.ToString(CultureInfo.InvariantCulture) } } } }
                }
            };
        if (delivery.Kind == "ogrines")
            return new { discriminator = "OgrineReference", ogrine_reference = new {
                id = identity, name = delivery.Name ?? "Ogrines", description = "", images } };
        if (delivery.Kind == "subscriptionDays")
            return new { discriminator = "VirtualSubscriptionReference", virtual_subscription_reference = new {
                id = identity, name = delivery.Name ?? "Abonnement", description = "", images, game_id = "1" } };
        return new { discriminator = "ClassicReference", classic_reference = new {
            id = identity, name = delivery.Name ?? (delivery.Kind switch {
                "havenbagTheme" => "Thème de Havre-Sac",
                "havenbagRooms" => "Pièce de Havre-Sac",
                _ => article.Name
            }), description = "", images } };
    }
    private static object[] References(ShopArticle article) => article.Deliveries.Select((delivery, index) =>
        (object)new { line_number = index + 1, quantity = delivery.Quantity,
            reference = Reference(article, delivery, index) }).ToArray();
    private static object[] ChosenReferences(ShopArticle article) => article.Deliveries.Select((delivery, index) =>
        (object)new { line_number = index + 1, quantity = delivery.Quantity,
            reference = Reference(article, delivery, index), name = delivery.Name ?? article.Name, image = Image(article.ImageUrl) }).ToArray();
    private static object Category(ShopCatalog catalog, ShopCategory category)
    {
        int level = 0;
        var ancestor = category;
        while (ancestor.ParentId is { } parent && catalog.Categories.FirstOrDefault(c => c.Id == parent) is { } next)
        { level++; ancestor = next; }
        // The native category sprite loader requires a nonempty image URI. Reuse an official
        // image from this category (including descendants) when it has no dedicated artwork.
        string? imageUrl = category.ImageUrl
            ?? SelectArticles(catalog, category.Id).Select(a => a.ImageUrl).FirstOrDefault(u => !string.IsNullOrWhiteSpace(u))
            ?? catalog.Articles.Select(a => a.ImageUrl).FirstOrDefault(u => !string.IsNullOrWhiteSpace(u))
            ?? catalog.Categories.Select(c => c.ImageUrl).FirstOrDefault(u => !string.IsNullOrWhiteSpace(u));
        if (string.IsNullOrWhiteSpace(imageUrl)) throw new ShopException(503, "catalogue_image_unavailable");
        return new { id = category.Id, key = category.Id, name = category.Name, description = "",
            parent_category_id = category.ParentId, level,
            has_children = catalog.Categories.Any(c => c.ParentId == category.Id), image = Image(imageUrl) };
    }
    private static object[] Breadcrumb(ShopCatalog catalog, string? id)
    {
        var result = new List<object>();
        while (id is not null && catalog.Categories.FirstOrDefault(c => c.Id == id) is { } category)
        { result.Insert(0, Category(catalog, category)); id = category.ParentId; }
        return result.ToArray();
    }
    /// <summary>The client's subscribe buttons ask for category 848, a number written in its code; the captured
    /// catalogue files the subscriptions under 964.</summary>
    private static string? Resolve(ShopCatalog catalog, string? category) =>
        category == "848" && !catalog.Categories.Any(c => c.Id == category)
            && catalog.Categories.Any(c => c.Id == "964") ? "964" : category;

    private static IEnumerable<ShopArticle> SelectArticles(ShopCatalog catalog, string? category)
    {
        category = Resolve(catalog, category);
        var ids = new HashSet<string>(StringComparer.Ordinal);
        if (!string.IsNullOrEmpty(category))
        {
            if (!catalog.Categories.Any(c => c.Id == category)) throw new ShopException(404, "category_not_found");
            ids.Add(category);
            bool more;
            do
            {
                more = false;
                foreach (var child in catalog.Categories)
                    if (child.ParentId is not null && ids.Contains(child.ParentId)) more |= ids.Add(child.Id);
            } while (more);
        }
        return catalog.Articles.Where(a => ids.Count == 0 || a.CategoryIds.Any(ids.Contains))
            .OrderByDescending(a => a.Available(DateTimeOffset.UtcNow));
    }
    private static object Promote(ShopCatalog catalog, string? category) => new
    {
        id = category ?? "home", promote_sections = new[] { new {
            discriminator = "PromoteSectionArticle", promote_section_article = new {
                key = "catalogue", title = "Dofus Infinite", description = "",
                targets = SelectArticles(catalog, category).Take(24).Select(a => Article(catalog, a)).ToArray() } } }
    };
    internal static object Cart(ShopCatalog catalog, ShopCart cart) => new
    {
        id = cart.Id, need_secure = false, cart_details = cart.Lines.Select((line, index) => {
            var article = catalog.Find(line.ArticleId) ?? throw new ShopException(409, "article_unavailable");
            return (object)new { discriminator = "CartDetailClassic", cart_detail_classic = new {
                id = (index + 1).ToString(CultureInfo.InvariantCulture), quantity = line.Quantity,
                article = new { id = article.Id, name = article.Name, image = Image(article.ImageUrl),
                    media = Media(article.ImageUrl), chosen_references = ChosenReferences(article),
                    payment_modes = ArticlePrices(article), promotions = Array.Empty<object>(), max_quantity = article.MaxQuantity } } };
        }).ToArray(), problems = Array.Empty<object>(), estimated_totals = Totals(catalog, cart),
        codes = Array.Empty<object>(), need_carrier = false
    };
    private static IEnumerable<ShopCurrency> AvailableCurrencies(ShopCatalog catalog, ShopCart cart) =>
        Enum.GetValues<ShopCurrency>().Where(c => cart.Lines.Count > 0
            && cart.Lines.All(l => catalog.Find(l.ArticleId)?.Price(c) is not null));
    private static object[] Totals(ShopCatalog catalog, ShopCart cart) => AvailableCurrencies(catalog, cart)
        .Select(c => (object)new { discriminator = "VirtualCartEstimatedTotal",
            virtual_cart_estimated_total = new { payment_mode_id = Mode(c),
                price = Price(catalog.Total(cart.Lines, c, DateTimeOffset.UtcNow), c),
                promotion_ids = Array.Empty<string>() } }).ToArray();
    private static object[] PaymentModes(ShopCatalog catalog, ShopCart cart) => AvailableCurrencies(catalog, cart)
        .Select(c => (object)new { discriminator = "CartVirtualPaymentMode", cart_virtual_payment_mode = new {
            payment_mode_id = Mode(c), recommended = c == ShopCurrency.JondoCoins,
            title = c == ShopCurrency.JondoCoins ? "Jondo Coins" : "Ogrines", description_html = "",
            price = Price(catalog.Total(cart.Lines, c, DateTimeOffset.UtcNow), c),
            options = Array.Empty<object>(), promotions = Array.Empty<object>(), is_under_maintenance = false } }).ToArray();
    internal static object Order(ShopCatalog catalog, ShopOrder order) => new
    {
        type = "CLI", id = order.Id, creation_date = order.CreatedAt,
        payment = new { discriminator = "VIRTUAL", virtual_payment = new {
            payment_mode_id = Mode(order.Currency), amount = order.Amount,
            original_amount = order.Amount, currency = Currency(order.Currency) } },
        order_details = order.Lines.Select(line => {
            var article = catalog.Find(line.ArticleId);
            // Contents are an immutable part of the paid receipt. An edited or removed offer
            // must not rewrite them; only its optional presentation image may be refreshed.
            var purchased = new ShopArticle { Id = line.ArticleId, Name = line.Name,
                Deliveries = line.Deliveries.ToArray(), ImageUrl = article?.ImageUrl };
            return new { article_id = line.ArticleId, article_name = line.Name, quantity = line.Quantity,
                amount = line.UnitPrice * line.Quantity, original_amount = line.UnitPrice * line.Quantity,
                chosen_references = ChosenReferences(purchased),
                image = Image(article?.ImageUrl), media = Media(article?.ImageUrl) };
        }).ToArray()
    };
}
