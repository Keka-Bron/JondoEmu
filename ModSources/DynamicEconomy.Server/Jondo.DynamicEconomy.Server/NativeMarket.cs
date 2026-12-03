using System.Data.Common;
using System.Text.Json;
using Jondo.ModApi;
using Jondo.Unity.ServerMods;

namespace Jondo.DynamicEconomy.Server;

/// <summary>
/// Les capacités HDV et catalogue dont le plugin a besoin, sur les services natifs : <see cref="IMarketplaceWorld"/> pour toute
/// écriture, <see cref="IWorldStorage"/> en lecture seule pour les modèles d'objets, les recettes et les sources de drop,
/// <see cref="IAlignmentWorld"/> pour les messages. Les équipements forgés (simulateur FM) attendent un service d'objets natif.
/// </summary>
internal sealed partial class NativeMarket(IMarketplaceWorld world, IWorldStorage storage, IAlignmentWorld players, IItemWorld? items, string packageDirectory, Action<string> log)
    : IMarketplace, IRecipeCatalog, ISyntheticListingControl, ISyntheticListingBatchControl, IResourceBootstrapNative, ICompleteCatalogNative,
      IBulkCatalogMarket, ICatalogStackability, ILotSourceCatalog, IMarketplaceBuyer, IMarketplaceEquipmentBuyer, IPlayerNotices, IMarketplaceSnapshot, ICatalogGrowth
{
    private const string CraftQuota = "dynamic-economy:player-crafted";

    // ─── Vendeur et annonces ───────────────────────────────────────────────────────────────

    public MarketSeller EnsureSeller(string login, string characterName)
    {
        var seller = world.EnsureSystemSeller(login, characterName);
        return new MarketSeller(seller.AccountId, seller.CharacterId);
    }

    private static MarketplaceSeller Native(MarketSeller seller) => new(seller.AccountId, seller.CharacterId);

    public IReadOnlyList<MarketListing> Listings(int houseId, long accountId)
        => world.ListingsOf(accountId).Where(l => l.HouseId == houseId).Select(l => new MarketListing(l.Id, l.ItemId, l.Quantity, l.Price)).ToArray();

    public IReadOnlyList<OwnedCatalogListing> SnapshotCatalogListings(long accountId)
        => world.ListingsOf(accountId).Select(l => new OwnedCatalogListing(l.HouseId, l.SellerAccountId, l.Id, l.ItemId, l.Quantity, l.Price, LevelIn(l.Effects))).ToArray();

    /// <summary>Niveau d'un familier ou d'une monture (effet 2821) dans des effets sérialisés ; null s'il n'y en a pas.</summary>
    internal static int? LevelIn(string? effects)
    {
        if (string.IsNullOrEmpty(effects) || !effects.Contains("2821")) return null;
        try
        {
            using var doc = System.Text.Json.JsonDocument.Parse(effects);
            foreach (var row in doc.RootElement.EnumerateArray())
                if (row.ValueKind == System.Text.Json.JsonValueKind.Array && row.GetArrayLength() >= 2 && row[0].GetInt32() == 2821)
                    return row[1].GetInt32();
        }
        catch (System.Text.Json.JsonException) { }
        return null;
    }

    public (int Min, int Max)? GrowthLevels(int itemId) => items?.Growth(itemId) is { } g ? (g.MinLevel, g.MaxLevel) : null;

    public IReadOnlyList<OwnedMarketListing> SnapshotResourceListings(IReadOnlyList<long> accountIds)
        => accountIds.SelectMany(world.ListingsOf).Where(l => l.HouseId == 1261)
            .Select(l => new OwnedMarketListing(l.SellerAccountId, l.Id, l.ItemId, l.Quantity, l.Price)).ToArray();

    public IReadOnlyList<OwnedCatalogListing> SnapshotListings(IReadOnlyCollection<int> houseIds)
        => houseIds.SelectMany(world.Listings).Select(l =>
        {
            var origin = l.HouseId == EquipmentProvenance.House ? EquipmentProvenance.Read(l.Effects) : default;
            return new OwnedCatalogListing(l.HouseId, l.SellerAccountId, l.Id, l.ItemId, l.Quantity, l.Price,
                PaidToMarket: origin.PaidToMarket, PlayerCrafted: origin.PlayerCrafted);
        }).ToArray();

    internal HashSet<int> EquipmentTypes()
        => world.Houses().FirstOrDefault(h => h.Id == EquipmentProvenance.House)?.ItemTypes.ToHashSet() ?? [];

    public void Add(int houseId, MarketSeller seller, int itemId, int quantity, long price)
    {
        var result = world.Publish(Native(seller), new[] { new MarketplaceNewListing(houseId, itemId, quantity, price) })[0];
        if (!result.Published) throw new InvalidOperationException(result.Refusal);
    }

    public void ChangePrice(int houseId, long accountId, int listingId, long price)
    {
        var seller = world.ListingsOf(accountId).FirstOrDefault(l => l.Id == listingId) is { } listing ? new MarketplaceSeller(accountId, listing.SellerCharacterId) : null;
        if (seller == null || !world.ChangePrice(seller, listingId, price)) throw new InvalidOperationException($"Listing {listingId} could not be repriced.");
    }

    public IReadOnlyList<CatalogPublishResult> PublishCatalogBatch(MarketSeller seller, IReadOnlyList<CatalogToPublish> items)
        => world.Publish(Native(seller), items.Select(i => i.Level is { } level
                ? new MarketplaceNewListing(i.HouseId, i.ItemId, i.Quantity, i.Price, Items.Grown(i.ItemId, level, Random.Shared.Next()))
                : new MarketplaceNewListing(i.HouseId, i.ItemId, i.Quantity, i.Price)).ToArray())
            .Select(r => new CatalogPublishResult(r.ListingId, r.Refusal)).ToArray();

    public void PublishCatalogItem(int houseId, MarketSeller seller, int itemId, int quantity, long price, int expectedEffects)
    {
        var result = PublishCatalogBatch(seller, new[] { new CatalogToPublish(houseId, itemId, quantity, price, expectedEffects) })[0];
        if (result.Refusal != null) throw new UnsupportedCatalogItemException(result.Refusal);
    }

    public void RemoveUnpricedListing(int houseId, MarketSeller seller, MarketListing listing) => world.Withdraw(Native(seller), new[] { listing.Id });

    public IReadOnlyList<int> RemoveListings(int houseId, MarketSeller seller, IReadOnlyList<MarketListing> listings)
        => world.Withdraw(Native(seller), listings.Select(l => l.Id).ToArray());

    /// <summary>Règle d'empilement de Jondo (service d'objets) ; sans service, le service HDV refusera les lots non empilables.</summary>
    public bool CanStackCatalogItem(int itemId) => items?.Template(itemId)?.Stacks ?? true;

    // ─── Rachat et messages ────────────────────────────────────────────────────────────────

    public MarketBuyResult? BuyListing(int houseId, int listingId, long price, MarketSeller buyer)
        => world.BuyForMarket(listingId, price, Native(buyer)) is { } l ? new MarketBuyResult(l.Id, l.SellerAccountId, l.ItemId, l.Quantity, l.Price) : null;

    public bool SupportsEquipmentBuyback => world is IMarketplaceSystemPurchases;

    public int CraftBuybackCount(long sellerAccountId, MarketSeller buyer, DateTimeOffset since)
        => ((IMarketplaceSystemPurchases)world).PurchaseCount(Native(buyer), EquipmentProvenance.House, sellerAccountId, CraftQuota, since);

    public MarketBuyResult? BuyEquipment(int listingId, long price, MarketSeller buyer, int? quota, DateTimeOffset since)
    {
        var daily = quota is int limit ? new MarketplacePurchaseQuota(CraftQuota, limit, since) : null;
        var listing = ((IMarketplaceSystemPurchases)world).BuyForMarket(listingId, price, Native(buyer), daily);
        return listing == null ? null : new(listing.Id, listing.SellerAccountId, listing.ItemId, listing.Quantity, listing.Price);
    }

    public bool SendNotice(long characterId, string text)
    {
        if (players.FindPresence(characterId) is not { IsInWorld: true }) return false;
        players.SendNoticeAsync(characterId, text).GetAwaiter().GetResult();
        return true;
    }

    // ─── Maisons, modèles d'objets, recettes (lecture seule) ───────────────────────────────

    public IReadOnlyList<MarketHouseInfo> CatalogHouses()
        => world.Houses().Select(h => new MarketHouseInfo(h.Id, h.MaxItemLevel, h.MaxListings, h.ItemTypes, h.Lots)).ToArray();

    public MarketHouseInfo ResourceHouse() => CatalogHouses().Single(h => h.Id == 1261);

    public IReadOnlyList<ResourceTemplate> ResourceTemplates()
    {
        using var connection = storage.OpenWorldDatabase();
        using var cmd = connection.CreateCommand();
        cmd.CommandText = "SELECT Id, Type, COALESCE(json_extract(Data,'$.level'),-1), COALESCE(json_extract(Data,'$.m_flags'),-1), " +
                          "COALESCE(json_array_length(Data,'$.possibleEffects.Array'),-1), EXISTS(SELECT 1 FROM json_each(ItemTemplates.Data,'$.possibleEffects.Array') x " +
                          "JOIN ItemEffects e ON e.Rid=json_extract(x.value,'$.rid') WHERE e.EffectId IN (981,982,983)) FROM ItemTemplates WHERE json_valid(Data)";
        using var reader = cmd.ExecuteReader();
        var result = new List<ResourceTemplate>();
        while (reader.Read())
        {
            // Marqueur de lien (personnage, compte, délai d'échange) : la règle de Jondo tranche (IItemWorld.Template.Tradable).
            int id = reader.GetInt32(0);
            bool marked = reader.GetInt32(5) != 0;
            bool bound = marked && (items == null || !items.Tradable(id));
            result.Add(new ResourceTemplate(id, reader.GetInt32(1), reader.GetInt32(2), reader.GetInt32(3), reader.GetInt32(4), bound));
        }
        return result;
    }

    public IReadOnlyList<MarketRecipe> Recipes()
    {
        if (items != null) return items.Recipes().Select(r => new MarketRecipe(r.ResultId, r.Ingredients.Select(i => new RecipePart(i.ItemId, i.Quantity)).ToArray())).ToArray();
        using var connection = storage.OpenWorldDatabase();
        using var cmd = connection.CreateCommand();
        cmd.CommandText = "SELECT ResultId, IngredientId, Quantity FROM RecipeIngredients ORDER BY ResultId";
        using var reader = cmd.ExecuteReader();
        var parts = new Dictionary<int, List<RecipePart>>();
        while (reader.Read())
        {
            int result = reader.GetInt32(0);
            if (!parts.TryGetValue(result, out var list)) parts[result] = list = new();
            list.Add(new RecipePart(reader.GetInt32(1), reader.GetInt32(2)));
        }
        return parts.Select(p => new MarketRecipe(p.Key, p.Value)).ToArray();
    }

    /// <summary>
    /// Sources des lots : objets récoltés (fichier de données du jeu), drops de boss (base), runes simples (service d'objets :
    /// le plus petit nombre de points pour sa caractéristique et un poids inférieur à 50, comme le chargeur Harmony).
    /// </summary>
    public LotSourceEvidence LotSources()
    {
        var harvested = new HashSet<int>();
        string mods = Path.GetFileName(packageDirectory).Equals("mods", StringComparison.OrdinalIgnoreCase)
            ? packageDirectory : Path.GetDirectoryName(packageDirectory)!;
        string data = Path.GetFullPath(Path.Combine(mods, "..", "datos"));
        foreach (string file in Directory.Exists(data) ? Directory.GetFiles(data, "recursos_*.json") : Array.Empty<string>())
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(file));
            foreach (var entry in doc.RootElement.GetProperty("recursos").EnumerateObject())
                if (entry.Value.TryGetProperty("objeto", out var id) && id.TryGetInt32(out int gid) && gid > 0) harvested.Add(gid);
        }
        if (harvested.Count == 0) log("Lot sources: no harvest data found beside the server; harvested resources are not recognised.");
        using var connection = storage.OpenWorldDatabase();
        // Mêmes requêtes que le chargeur Harmony (NativeMarketplace.LotSources) : drops et drops globaux des boss, objets dont un boss figure
        // dans dropMonsterIds, objets dont toutes les sources sont des boss de niveau 50 et plus.
        var bosses = Ids(connection, "SELECT DISTINCT CAST(json_extract(d.value,'$.objectId') AS INTEGER) FROM MonsterTemplates m JOIN json_each(COALESCE(json_extract(m.Data,'$.drops.Array'),json_extract(m.Data,'$.drops'),'[]')) d WHERE json_valid(m.Data) AND (COALESCE(json_extract(m.Data,'$.m_flags'),0) & 4) != 0 AND json_extract(d.value,'$.objectId') > 0 UNION SELECT DISTINCT CAST(json_extract(d.value,'$.objectId') AS INTEGER) FROM MonsterTemplates m JOIN json_each(COALESCE(json_extract(m.Data,'$.globalDrops.Array'),json_extract(m.Data,'$.globalDrops'),'[]')) d WHERE json_valid(m.Data) AND (COALESCE(json_extract(m.Data,'$.m_flags'),0) & 4) != 0 AND json_extract(d.value,'$.objectId') > 0");
        bosses.UnionWith(Ids(connection, "SELECT DISTINCT i.Id FROM ItemTemplates i JOIN json_each(i.Data,'$.dropMonsterIds.Array') d JOIN MonsterTemplates m ON m.Id=CAST(d.value AS INTEGER) WHERE json_valid(i.Data) AND json_valid(m.Data) AND (COALESCE(json_extract(m.Data,'$.m_flags'),0) & 4) != 0"));
        var exclusiveBoss50 = Ids(connection, @"WITH sources(gid,mid) AS (
                SELECT i.Id, CAST(d.value AS INTEGER) FROM ItemTemplates i JOIN json_each(i.Data,'$.dropMonsterIds.Array') d WHERE json_valid(i.Data)
                UNION SELECT CAST(json_extract(d.value,'$.objectId') AS INTEGER),m.Id FROM MonsterTemplates m JOIN json_each(COALESCE(json_extract(m.Data,'$.drops.Array'),json_extract(m.Data,'$.drops'),'[]')) d WHERE json_valid(m.Data) AND json_extract(d.value,'$.objectId')>0
                UNION SELECT CAST(json_extract(d.value,'$.objectId') AS INTEGER),m.Id FROM MonsterTemplates m JOIN json_each(COALESCE(json_extract(m.Data,'$.globalDrops.Array'),json_extract(m.Data,'$.globalDrops'),'[]')) d WHERE json_valid(m.Data) AND json_extract(d.value,'$.objectId')>0
            ), monsters AS MATERIALIZED (SELECT m.Id, COALESCE(json_extract(m.Data,'$.m_flags'),0) flags,
                COALESCE((SELECT MIN(CAST(json_extract(g.value,'$.level') AS INTEGER)) FROM json_each(m.Data,'$.grades.Array') g),0) minlevel FROM MonsterTemplates m WHERE json_valid(m.Data))
            SELECT s.gid FROM sources s LEFT JOIN monsters m ON m.Id=s.mid GROUP BY s.gid
            HAVING MIN(CASE WHEN (m.flags & 4)!=0 AND m.minlevel>=50 THEN 1 ELSE 0 END)=1");
        var runes = Ids(connection, "SELECT Id FROM ItemTemplates WHERE Type=78");
        var simple = new HashSet<int>();
        if (items != null)
        {
            var infos = items.Runes();
            var basePoints = infos.GroupBy(x => x.Effect).ToDictionary(g => g.Key, g => g.Min(x => x.Points));
            simple = infos.Where(x => x.Points == basePoints[x.Effect] && x.Weight < 50).Select(x => x.ItemId).ToHashSet();
        }
        else log("Lot sources: no item service, simple runes are not recognised.");
        return new LotSourceEvidence(harvested, simple, bosses, runes, exclusiveBoss50);
    }

    private static HashSet<int> Ids(DbConnection connection, string sql)
    {
        using var cmd = connection.CreateCommand();
        cmd.CommandText = sql;
        using var reader = cmd.ExecuteReader();
        var ids = new HashSet<int>();
        while (reader.Read()) if (!reader.IsDBNull(0)) ids.Add(reader.GetInt32(0));
        return ids;
    }
}
