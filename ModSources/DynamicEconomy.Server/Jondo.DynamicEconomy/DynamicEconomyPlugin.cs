using System.Security.Cryptography;
using System.Text.Json;
using Jondo.ModApi;

namespace Jondo.DynamicEconomy;

/// <summary>
/// L'économie dynamique : le catalogue des HDV d'empilables (<see cref="CatalogBootstrap"/>), le stock d'équipements du simulateur FM
/// (<see cref="EquipmentFamilyStock"/>) et le rachat des lots des joueurs (<see cref="Buyback"/>), sous un vendeur système durable.
/// Chaque achat d'une annonce du vendeur la fait remettre aussitôt ; un cycle périodique sert de filet de sécurité.
/// </summary>
public sealed class DynamicEconomyPlugin : IPlugin, IDisposable
{
    public string Id => "jondo.dynamic-economy";
    private IPluginContext context = null!;
    private Config config = null!;
    private string statePath = "";
    private State state = null!;
    private Timer? timer;
    private int running;
    private PricingCache? pricing;
    private CatalogBootstrap? catalogBootstrap;
    private EquipmentFamilyStock? equipmentFamilies;
    private IMarketplace? liveMarket;
    private MarketSeller? liveSeller;
    private int again;
    private Buyback? buyback;
    private bool buybackScanned;
    private PriceSync? priceSync;
    private int rebuildRequested;
    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true, WriteIndented = true };

    public bool IsReadySeller(long accountId, long characterId)
        => !Stopping && Volatile.Read(ref liveSeller) is { } seller && seller.AccountId == accountId && seller.CharacterId == characterId;

    public bool TracksPlayerCrafts => !Stopping && config.Buyback.Enabled && config.Buyback.Equipment.Enabled;

    public long? PurchasedEquipmentCeiling(long paidPrice)
        => TracksPlayerCrafts ? Buyback.PaidEquipmentCeiling(paidPrice, config.Buyback.Equipment.PaidPricePercent) : null;

    public void Start(IPluginContext context)
    {
        this.context = context;
        config = ReadConfig();
        statePath = Path.Combine(context.DataDirectory, "state.json");
        state = File.Exists(statePath)
            ? JsonSerializer.Deserialize<State>(File.ReadAllText(statePath), JsonOptions) ?? throw new InvalidDataException("Invalid economy state.")
            : NewState();
        if (string.IsNullOrWhiteSpace(state.SellerLogin) || string.IsNullOrWhiteSpace(state.SellerName))
            throw new InvalidDataException("Invalid seller identity in state; refusing to create listings.");
        if (!File.Exists(statePath)) Save(); // identité durable avant la création du compte natif
        priceSync = new PriceSync(context.DataDirectory, config.PriceSync, context.Log);
        context.WhenMarketplaceReady(Ready);
        context.RegisterChatCommand("economy", (_, arguments) => RouteCommand(arguments));
        // Achat d'une annonce du vendeur : remise immédiate du lot (autres HDV) ou du jet (équipements).
        context.OnMarketplacePurchase(OnPurchase);
        // Mise en vente par un joueur : rachat sous l'offre du plugin, ou message du prix maximal.
        context.OnMarketplaceListed(OnListed);
        context.Log($"Configured: catalog={config.CatalogBootstrapEnabled}, FM stock={config.EquipmentFamilies.Enabled}, buyback={config.Buyback.Enabled}, price sync={config.PriceSync.Enabled}; seller {state.SellerName}.");
    }

    /// <summary>Réglages en vigueur : les derniers appliqués à chaud, sinon ceux de l'hôte, sinon le config.json du dossier.</summary>
    private Config ReadConfig() => Parse(Volatile.Read(ref appliedJson) ?? context.SettingsJson ?? File.ReadAllText(Path.Combine(context.PluginDirectory, "config.json")));

    private static Config Parse(string json)
    {
        var read = JsonSerializer.Deserialize<Config>(json, JsonOptions) ?? throw new InvalidDataException("Invalid economy configuration.");
        read.EquipmentFamilies?.Simulator?.Resolve();
        Validate(read);
        return read;
    }

    /// <summary>Verdict sur des réglages avant leur enregistrement : null s'ils sont valides, sinon la raison.</summary>
    public static string? Check(string json)
    {
        try { Parse(json); return null; }
        catch (Exception ex) when (ex is JsonException or InvalidDataException or ArgumentException) { return ex.Message; }
    }

    /// <summary>Relecture des réglages pour .regen reload : seule la section equipmentFamilies est appliquée, après validation complète.</summary>
    private EquipmentFamilyStock.Settings ReloadFamilySettings() => ReadConfig().EquipmentFamilies;

    private string? appliedJson;

    /// <summary>
    /// Réglages enregistrés pendant que le serveur tourne. La section du stock FM s'applique à chaud (relecture de sa politique,
    /// remplacement des seules annonces non conformes) ; tout autre changement attend le redémarrage : renvoie false.
    /// </summary>
    public bool ApplySettings(string json)
    {
        Config next;
        try { next = Parse(json); }
        catch (Exception ex) when (ex is JsonException or InvalidDataException or ArgumentException)
        {
            context.Log("Settings not applied: " + ex.Message);
            return false;
        }
        var current = config;
        bool familiesChanged = Serialized(next.EquipmentFamilies) != Serialized(current.EquipmentFamilies);
        bool othersChanged = WithoutFamilies(next) != WithoutFamilies(current);
        if (familiesChanged)
        {
            if (equipmentFamilies == null) { context.Log("Settings: FM stock not ready, its changes wait for the restart."); return false; }
            Volatile.Write(ref appliedJson, json);
            context.Log("Settings: " + equipmentFamilies.RequestRegen("reload"));
        }
        if (othersChanged)
        {
            context.Log("Settings: the changes outside the FM stock need the mod to start again (reload, or the next server start).");
            return false;
        }
        config = next;
        return true;
    }

    private static string Serialized(object value) => JsonSerializer.Serialize(value, JsonOptions);

    private static string WithoutFamilies(Config config)
    {
        var copy = JsonSerializer.Deserialize<Config>(Serialized(config), JsonOptions)!;
        copy.EquipmentFamilies = new();
        return Serialized(copy);
    }

    /// <summary>Lignes d'état de la fenêtre de réglages (groupe « general »).</summary>
    public IReadOnlyList<(string Label, string Value)> StatusLines(string group, string language)
    {
        if (group == "prices") return priceSync?.Lines(language) ?? [];
        string L(string fr, string en, string es, string ru) => language == "fr" ? fr : language == "es" ? es : language == "ru" ? ru : en;
        var culture = System.Globalization.CultureInfo.GetCultureInfo(language == "fr" ? "fr-FR" : language == "es" ? "es-ES" : language == "ru" ? "ru-RU" : "en-GB");
        string N(long n) => n.ToString("N0", culture);
        // Un hôtel : objets prévus et annonces du mod (en-tête de son onglet).
        if (group.StartsWith("house.", StringComparison.Ordinal) && int.TryParse(group[6..], out int house))
            return house == 1262
                ? [(L("Objets", "Items", "Objetos", "Предметы"), equipmentFamilies == null ? "—" : N(equipmentFamilies.ItemCount)), (L("Jets en vente", "Rolls on sale", "Tiradas en venta", "Роллы в продаже"), equipmentFamilies == null ? "—" : N(equipmentFamilies.ListingCount))]
                : [(L("Objets", "Items", "Objetos", "Предметы"), catalogBootstrap == null ? "—" : N(catalogBootstrap.Items(house))), (L("Annonces", "Listings", "Anuncios", "Лоты"), catalogBootstrap == null ? "—" : N(catalogBootstrap.Listings(house)))];
        if (group != "general") return [];
        int[] lotHouses = { 1261, 1263, 1264, 1265, 1266, 1267 };
        int managed = (config.CatalogBootstrapEnabled ? lotHouses.Count(h => config.Catalog.Sells(h)) : 0) + (config.EquipmentFamilies.Enabled ? 1 : 0);
        long lots = catalogBootstrap == null ? 0 : lotHouses.Sum(h => (long)catalogBootstrap.Listings(h));
        var sim = config.EquipmentFamilies.Simulator;
        return
        [
            (L("Hôtels de vente gérés", "Marketplaces managed", "Mercadillos gestionados", "Рынков под управлением"), $"{managed} / 7"),
            (L("Annonces", "Listings", "Anuncios", "Лоты"), N(lots + (equipmentFamilies?.ListingCount ?? 0))),
            (L("Équipements", "Equipment", "Equipamiento", "Снаряжение"), equipmentFamilies == null ? "—" : N(equipmentFamilies.ListingCount)),
            (L("Prix de référence", "Reference prices", "Precios de referencia", "Справочные цены"), catalogBootstrap == null ? "—" : N(catalogBootstrap.ReferencePrices.Count)),
            (L("Vendeur du marché", "Market seller", "Vendedor del mercado", "Продавец рынка"), state.SellerName),
            (L("Derniers prix", "Latest prices", "Últimos precios", "Последние цены"), priceSync?.Status ?? "—"),
            (L("Simulateur FM", "Smithmagic simulator", "Simulador de forjamagia", "Симулятор кузнечной магии"), sim == null ? "—" : $"{sim.Version} · {L("profils actifs", "active profiles", "perfiles activos", "активных профилей:")} {sim.Profiles.Length - 1 + sim.CustomProfiles.Length}"),
            (L("Dernier cycle", "Last cycle", "Último ciclo", "Последний цикл"), catalogBootstrap?.Status ?? "—"),
        ];
    }

    private IReadOnlyDictionary<int, string>? itemNames;

    /// <summary>
    /// Libellés de la fenêtre de réglages : « items » donne le nom français d'un objet, lu dans les relevés MizanBot
    /// (prices/extracts) au premier besoin.
    /// </summary>
    public string? Label(string kind, string value)
    {
        // Colonne « Objets » des profils : objets du marché qui reçoivent ce profil.
        if (kind == "profileItems") return equipmentFamilies == null ? null : equipmentFamilies.ProfileItems(value).ToString("N0", System.Globalization.CultureInfo.GetCultureInfo("fr-FR"));
        if (kind != "items" || !int.TryParse(value, out int gid)) return null;
        itemNames ??= ReadItemNames(Path.Combine(context.DataDirectory, "prices", "extracts"));
        return itemNames.TryGetValue(gid, out var name) ? name : null;
    }

    private static IReadOnlyDictionary<int, string> ReadItemNames(string folder)
    {
        var names = new Dictionary<int, string>();
        if (!Directory.Exists(folder)) return names;
        foreach (string file in Directory.EnumerateFiles(folder, "*.json"))
        {
            try
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(file));
                var rows = doc.RootElement.ValueKind == JsonValueKind.Array ? doc.RootElement
                    : doc.RootElement.TryGetProperty("rows", out var r) ? r : default;
                if (rows.ValueKind != JsonValueKind.Array) continue;
                foreach (var row in rows.EnumerateArray())
                    if (row.TryGetProperty("gid", out var g) && g.TryGetInt32(out int gid) && row.TryGetProperty("name", out var n) && n.GetString() is { Length: > 0 } name)
                        names.TryAdd(gid, name);
            }
            catch (Exception ex) when (ex is JsonException or IOException) { }
        }
        return names;
    }

    /// <summary>Boutons de la fenêtre de réglages : « prices.update » (relevé des prix) et « regen.all » (tout régénérer).</summary>
    public string? RunAction(string action) => action switch
    {
        "prices.update" => RouteCommand("prices"),
        "regen.all" => RouteCommand("regen"),
        _ => null,
    };

    /// <summary>Aide de la commande d'administration, affichée par .economy ou .economy help.</summary>
    public const string Help =
        ".economy status : état du marché. " +
        ".economy regen : tout régénérer ; .economy regen resources runes : les hôtels cités (resources, equipment, consumables, runes, creatures, souls, cosmetics), séparés par un espace ; " +
        ".economy regen 2469 8463 : les objets cités par leur numéro, séparés par un espace. " +
        ".economy reload : relire les réglages du stock FM, seules les annonces non conformes sont remplacées. " +
        ".economy stop : arrêter la régénération en cours. " +
        ".economy prices : relever les prix maintenant (environ 20 minutes), puis tout régénérer.";

    /// <summary>Noms anglais des hôtels pour .economy regen (la commande n'est pas traduite).</summary>
    public static readonly IReadOnlyDictionary<string, int> HouseNames = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
    {
        ["resources"] = 1261, ["equipment"] = 1262, ["consumables"] = 1263, ["runes"] = 1264,
        ["creatures"] = 1265, ["souls"] = 1266, ["cosmetics"] = 1267,
    };

    /// <summary>.economy [status|regen|reload|stop|prices|help] : commande d'administration du mod (rôle vérifié par l'hôte).</summary>
    private string RouteCommand(string arguments)
    {
        string[] words = arguments.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        string first = words.Length == 0 ? "help" : words[0].ToLowerInvariant();
        var rest = words.Skip(1).ToArray();
        string Equipment(string args) => equipmentFamilies?.RequestRegen(args) ?? "Hôtel des équipements pas encore prêt ou désactivé.";
        string Catalog(IReadOnlyCollection<int> houses) => catalogBootstrap?.RequestRegen(houses) ?? "Hôtels à lots désactivés.";
        switch (first)
        {
            case "status":
                return Equipment("status") + " " + (catalogBootstrap?.Status ?? "") + " " + (buyback?.Status ?? "Rachat désactivé.") + " " + (priceSync?.Status ?? "");
            case "prices":
                if (rest.Length > 0) return "Usage : .economy prices (relève les prix maintenant). État : .economy status.";
                return priceSync != null && priceSync.Start(PricesUpdated)
                    ? "Relevé des prix lancé en arrière-plan (environ 20 minutes pour 12 serveurs). Tout sera régénéré à la fin. Suivi : .economy status."
                    : "Un relevé des prix est déjà en cours.";
            case "reload":
                return rest.Length == 0 ? Equipment("reload") : "Usage : .economy reload";
            case "stop":
                return rest.Length == 0 ? Equipment("stop") : "Usage : .economy stop";
            case "regen":
                if (rest.Length == 0) return (Equipment("all") + " " + Catalog(Array.Empty<int>())).Trim();
                if (rest.All(w => int.TryParse(w, out int g) && g > 0))
                {
                    var gids = rest.Select(int.Parse).Distinct().ToArray();
                    var lots = gids.Where(g => catalogBootstrap?.Sells(g) == true).ToArray();
                    var forged = gids.Where(g => equipmentFamilies?.Sells(g) == true).ToArray();
                    var unknown = gids.Except(lots).Except(forged).ToArray();
                    var replies = new List<string>();
                    if (lots.Length > 0) replies.Add(catalogBootstrap!.RequestItems(lots));
                    if (forged.Length > 0) replies.Add(Equipment(string.Join(' ', forged)));
                    if (unknown.Length > 0) replies.Add($"Objets que le marché ne vend pas : {string.Join(' ', unknown)}.");
                    return string.Join(" ", replies);
                }
                if (rest.All(w => HouseNames.ContainsKey(w)))
                {
                    var houses = rest.Select(w => HouseNames[w]).Distinct().ToArray();
                    var others = houses.Where(h => h != 1262).ToArray();
                    string reply = others.Length > 0 ? Catalog(others) : "";
                    return houses.Contains(1262) ? (Equipment("all") + " " + reply).Trim() : reply;
                }
                return "Usage : .economy regen [hôtels | numéros d'objets]. Hôtels : " + string.Join(", ", HouseNames.Keys) + ".";
            default:
                return Help;
        }
    }

    /// <summary>Relevé des prix terminé (fil de fond) : reconstruction et régénération complète à la prochaine étape.</summary>
    private void PricesUpdated(bool ok)
    {
        if (!ok) return;
        Volatile.Write(ref rebuildRequested, 1);
        Wake();
    }

    /// <summary>Fil réseau de l'acheteur : signale seulement, le travail se fait sur le fil du plugin.</summary>
    private void OnPurchase(MarketPurchase purchase)
    {
        if (Stopping || state.SellerAccountId == 0 || purchase.SellerAccountId != state.SellerAccountId) return;
        if (purchase.HouseId == 1262) { equipmentFamilies?.RequestRestock(); Wake(); return; }
        var catalog = catalogBootstrap;
        if (catalog == null) return;
        // Remise directe sur un fil du pool (jamais sur le fil réseau) ; à défaut, comparaison complète immédiate.
        ThreadPool.QueueUserWorkItem(_ =>
        {
            if (Stopping) return;
            bool done = false;
            try { done = catalog.RestockNow(purchase.HouseId, purchase.ItemId, purchase.Quantity, purchase.Price); }
            catch (Exception ex) { context.Log("Catalog restock failed: " + ex.GetBaseException().Message); }
            if (!done) { catalog.RequestRestock(); Wake(); }
        });
    }

    /// <summary>Fil réseau du vendeur : met le lot en attente du délai de rachat.</summary>
    private void OnListed(MarketListed listed)
    {
        if (Stopping) return;
        var current = buyback;
        if (current == null || !current.Accepts(listed)) return;
        current.Enqueue(listed);
        Wake();
    }

    /// <summary>Lance une étape tout de suite (ou juste après celle en cours).</summary>
    private void Wake()
    {
        var market = liveMarket; var seller = liveSeller;
        if (market == null || seller == null || Stopping) return;
        ThreadPool.QueueUserWorkItem(_ => Tick(market, seller));
    }

    private static void Validate(Config c)
    {
        if (c.WorkIntervalSeconds is < 1 or > 60 || c.MaxActionsPerCycle is < 1 or > 500 || c.CatalogMaxListingsPerHouse is < 1 or > 100000 ||
            c.CatalogRefreshSeconds is < 1 or > 86400 || c.MaxUnitPrice is < 1 or > 1_000_000_000)
            throw new InvalidDataException("Invalid economy settings: work interval, actions per cycle, catalog limits or maximum unit price.");
        if (c.PriceExports == null || c.PriceExports.Any(string.IsNullOrWhiteSpace) || (c.PriceExports.Length == 0 && c.PriceSync is not { Enabled: true }))
            throw new InvalidDataException("Prices require price exports or the price sync.");
        (c.PriceSync ?? throw new InvalidDataException("Price sync settings missing.")).Validate();
        if (c.EquipmentFamilies == null || (c.EquipmentFamilies.Enabled && c.EquipmentFamilies.Simulator == null))
            throw new InvalidDataException("The FM stock requires its simulator section.");
        (c.Buyback ?? throw new InvalidDataException("Buyback settings missing.")).Validate();
        (c.Catalog ?? throw new InvalidDataException("Catalog settings missing.")).Validate();
    }

    private static State NewState()
    {
        byte[] random = RandomNumberGenerator.GetBytes(10);
        string suffix = string.Concat(random.Take(6).Select(x => (char)('a' + x % 26)));
        return new State { SellerLogin = "economy_" + Convert.ToHexString(random).ToLowerInvariant(), SellerName = "Econome" + suffix };
    }

    private void Ready(IMarketplace market)
    {
        if (Stopping) return;
        try
        {
            var seller = market.EnsureSeller(state.SellerLogin, state.SellerName);
            if (state.SellerAccountId != 0 && (state.SellerAccountId != seller.AccountId || state.SellerCharacterId != seller.CharacterId))
                throw new InvalidDataException("Seller identity differs from persisted state.");
            state.SellerAccountId = seller.AccountId; state.SellerCharacterId = seller.CharacterId; Save();
            context.Log($"Seller ready: character {seller.CharacterId}, account {seller.AccountId}.");
            liveMarket = market;
            Volatile.Write(ref liveSeller, seller);
            if (priceSync is { HasReference: false } && config.PriceExports.Length == 0)
            {
                context.Log("No price reference yet: first price sync started; the market opens when it ends.");
                priceSync.Start(PricesUpdated);
            }
            else Build(market, seller);
            var interval = TimeSpan.FromSeconds(config.WorkIntervalSeconds);
            // Arrêté pendant la préparation : aucun cycle ne démarre.
            if (Stopping) return;
            timer = new Timer(_ => Tick(market, seller), null, TimeSpan.Zero, interval);
        }
        catch (Exception ex) { context.Log("Economy startup failed: " + ex); }
    }

    /// <summary>
    /// Prix, catalogue, stock FM et rachat construits à partir de la référence de prix courante : au démarrage, puis après chaque
    /// relevé des prix (sous le verrou de l'étape, stock FM au repos).
    /// </summary>
    private void Build(IMarketplace market, MarketSeller seller)
    {
        {
            PriceReference reference;
            if (priceSync is { HasReference: true }) reference = PriceReference.FromStore(priceSync.StorePath);
            else
            {
                string[] paths = config.PriceExports.Select(path =>
                {
                    if (Path.IsPathRooted(path)) return path;
                    string packaged = Path.Combine(context.PluginDirectory, path);
                    return File.Exists(packaged) ? packaged : Path.Combine(context.DataDirectory, path);
                }).ToArray();
                reference = PriceReference.Load(paths, Path.Combine(context.DataDirectory, "price-cache.json"));
            }
            context.Log($"Price reference: {reference.Count} GIDs; cache={reference.CacheHit}.");
            foreach (string source in reference.Sources) context.Log("Price source: " + source);
            if (market is not IRecipeCatalog catalogue) throw new InvalidOperationException("The server adapter does not provide its recipe catalogue.");
            var recipeCatalog = catalogue.Recipes();
            pricing = new PricingCache(Path.Combine(context.DataDirectory, "craft-cost-cache.json"), reference, recipeCatalog);
            context.Log($"Craft cache: hit={pricing.CacheHit}, fingerprint={pricing.Fingerprint}.");
            pricing.Save();

            if (config.EquipmentFamilies.Enabled)
            {
                if (market is not ICalibratedEquipmentMarket familyNative || market is not IEquipmentMarket familyMarket)
                    throw new InvalidOperationException("FM stock capabilities unavailable.");
                try
                {
                    equipmentFamilies = new EquipmentFamilyStock(context.DataDirectory, config.EquipmentFamilies, familyNative, familyMarket,
                        seller, reference, recipeCatalog, context.Log, ReloadFamilySettings, packageDirectory: context.PluginDirectory);
                    equipmentFamilies.PageExtra = () => catalogBootstrap?.RenderSection() ?? "";
                    equipmentFamilies.BatchReady = Wake;
                }
                catch (Exception ex) { context.Log($"FM simulator disabled: {ex.GetBaseException().Message}"); }
            }

            var evidence = market is ILotSourceCatalog lotSources ? lotSources.LotSources() : new LotSourceEvidence(new HashSet<int>(), new HashSet<int>(), new HashSet<int>());
            var lotPolicy = new LotPolicy(config.LotLimits, evidence, recipeCatalog);
            context.Log($"Lot sources: harvest={evidence.Harvested.Count}, simple_runes={evidence.SimpleRunes.Count}, boss_drops={evidence.BossDrops.Count}.");
            if (config.CatalogBootstrapEnabled)
            {
                if (market is not ICompleteCatalogNative complete || market is not IResourceBootstrapNative templates)
                    throw new InvalidOperationException("Complete catalog capabilities unavailable.");
                catalogBootstrap = new CatalogBootstrap(context.DataDirectory, complete, templates, seller, reference, pricing,
                    config.MaxUnitPrice, config.CatalogMaxListingsPerHouse, config.CatalogRefreshSeconds, context.Log, config.Catalog, lotPolicy,
                    // The simulator owns this house, even when it fails to start. Keep its existing listings in that case.
                    skipEquipment: config.EquipmentFamilies.Enabled && config.EquipmentFamilies.Simulator?.AllItems == true);
                context.SetMarketReferencePrices(catalogBootstrap.ReferencePrices);
            }
            if (config.Buyback.Enabled && (catalogBootstrap != null || config.Buyback.Equipment.Enabled))
            {
                if (market is IMarketplaceBuyer purchaser)
                {
                    var craftable = recipeCatalog.Select(r => r.ResultId).ToHashSet();
                    var costs = pricing;
                    long? Offer(int house, int gid, int quantity) => catalogBootstrap?.OfferPrice(house, gid, quantity);
                    decimal? Ingredients(int gid) => craftable.Contains(gid) ? costs.Calculate(gid).Cost : null;
                    long? Craft(int gid) => equipmentFamilies?.CraftOfferPrice(gid);
                    if (buyback != null) buyback.Reprice(Offer, Ingredients, Craft);
                    else
                    {
                        buyback = new Buyback(context.DataDirectory, config.Buyback, seller, purchaser, market as IPlayerNotices,
                            Offer, Ingredients, context.Log, equipmentCraftPrice: Craft);
                        context.Log($"Buyback ready: houses={string.Join(',', buyback.Houses.Order())}, delay={(config.Buyback.Instant ? $"instant+{config.Buyback.SafetySeconds}" : $"{config.Buyback.MinDelaySeconds}-{config.Buyback.MaxDelaySeconds}")}s, startup_scan={config.Buyback.ScanOnStartup}, pending={buyback.Pending}, notices={(market is IPlayerNotices)}.");
                    }
                }
                else context.Log("Buyback disabled: the host offers no system purchase.");
            }
        }
    }

    private void Tick(IMarketplace market, MarketSeller seller)
    {
        if (Stopping) return;
        if (Interlocked.Exchange(ref running, 1) != 0) { Volatile.Write(ref again, 1); return; }
        try
        {
            long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            if (priceSync != null && priceSync.Due(now)) priceSync.Start(PricesUpdated);
            if (Volatile.Read(ref rebuildRequested) == 1 && equipmentFamilies is not { Busy: true })
            {
                Volatile.Write(ref rebuildRequested, 0);
                context.Log("Prices updated: rebuilding the market and regenerating everything.");
                Build(market, seller);
                catalogBootstrap?.RequestRegen(Array.Empty<int>());
                equipmentFamilies?.RequestRegen("all");
            }
            equipmentFamilies?.Step(now);
            if (buyback != null)
            {
                if (!buybackScanned && buyback.ScanOnStartup && market is IMarketplaceSnapshot snapshot) buyback.Scan(snapshot.SnapshotListings(buyback.Houses.ToArray()), now);
                buybackScanned = true;
                buyback.Step(now);
            }
            catalogBootstrap?.Step(config.MaxActionsPerCycle);
        }
        catch (Exception ex) { context.Log("Economy step failed; retry pending: " + ex); }
        finally { Volatile.Write(ref running, 0); if (Interlocked.Exchange(ref again, 0) == 1) Wake(); }
    }

    private void Save()
    {
        string temporary = statePath + ".tmp";
        File.WriteAllText(temporary, JsonSerializer.Serialize(state, JsonOptions));
        File.Move(temporary, statePath, true);
    }

    private readonly CancellationTokenSource stopping = new();
    private int disposed;
    private bool Stopping => stopping.IsCancellationRequested;

    /// <summary>
    /// Arrêt propre, exigé par le rechargement à chaud : plus aucun cycle, relevé ou lot lancé ; le cycle en cours, le relevé des
    /// prix et le lot du simulateur sont attendus (bornés). L'état durable est écrit au fil de l'eau : rien n'est perdu.
    /// </summary>
    public void Dispose()
    {
        if (Interlocked.Exchange(ref disposed, 1) == 1) return;
        stopping.Cancel();
        var limit = TimeSpan.FromSeconds(30);
        bool clean = true;
        if (timer != null)
        {
            using var done = new ManualResetEvent(false);
            if (timer.Dispose(done)) clean &= done.WaitOne(limit);
        }
        clean &= SpinWait.SpinUntil(() => Volatile.Read(ref running) == 0, limit);
        clean &= priceSync?.Stop(TimeSpan.FromSeconds(15)) ?? true;
        clean &= equipmentFamilies?.Stop(TimeSpan.FromSeconds(15)) ?? true;
        context?.Log(clean ? "Stopped cleanly." : "Stop timed out: some background work was still running.");
    }

    public sealed class Config
    {
        public bool Enabled { get; set; }
        /// <summary>Exports de prix de référence (MizanBot), chemins absolus ou relatifs au dossier du mod.</summary>
        public string[] PriceExports { get; set; } = Array.Empty<string>();
        public long MaxUnitPrice { get; set; } = 1_000_000_000;
        public int WorkIntervalSeconds { get; set; } = 1;
        public int MaxActionsPerCycle { get; set; } = 500;
        /// <summary>Catalogue des HDV d'empilables (ressources, consommables, runes, créatures, âmes, cosmétiques).</summary>
        public bool CatalogBootstrapEnabled { get; set; } = true;
        public int CatalogMaxListingsPerHouse { get; set; } = 15000;
        /// <summary>Filet de sécurité : délai maximal entre deux comparaisons état visé / annonces des autres HDV (un achat déclenche une comparaison immédiate).</summary>
        public int CatalogRefreshSeconds { get; set; } = 10;
        public EquipmentFamilyStock.Settings EquipmentFamilies { get; set; } = new();
        public LotPolicy.Settings LotLimits { get; set; } = new();
        /// <summary>Autres HDV : réglages par HDV et règles par catégorie ; valeurs par défaut si la section est absente.</summary>
        public CatalogSettings Catalog { get; set; } = CatalogSettings.Default();
        /// <summary>Rachat des lots des joueurs sous l'offre du plugin (HDV d'empilables).</summary>
        public Buyback.Settings Buyback { get; set; } = new();
        /// <summary>Prix de référence relevés sur MizanBot et normalisés ; remplace priceExports dès qu'une référence existe.</summary>
        public PriceSync.Settings PriceSync { get; set; } = new();
    }

    /// <summary>Identité durable du vendeur système (les autres fichiers d'état appartiennent à chaque module).</summary>
    public sealed class State
    {
        public string SellerLogin { get; set; } = "";
        public string SellerName { get; set; } = "";
        public long SellerAccountId { get; set; }
        public long SellerCharacterId { get; set; }
    }
}
