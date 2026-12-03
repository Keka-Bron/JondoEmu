using Jondo.ModApi;
using Jondo.Unity.ServerMods;

namespace Jondo.DynamicEconomy.Server;

/// <summary>
/// Équipements du simulateur FM sur le service d'objets natif (<see cref="IItemWorld"/>) : modèles, jet naturel, objet forgé
/// (lignes FM, over, exo) avec les contrôles de Jondo, puis publication par <see cref="IMarketplaceWorld"/>. Les effets voyagent
/// dans <see cref="GeneratedEquipment.SerializedEffects"/> : aucun état intermédiaire n'est gardé.
/// </summary>
internal sealed partial class NativeMarket : IEquipmentMarket, ISimulatorEquipmentTemplates, IForgedEquipmentMarket, ICalibratedEquipmentMarket, IBulkEquipmentMarket, IEquipmentFinishing
{
    private readonly System.Collections.Concurrent.ConcurrentDictionary<int, bool> weapons = new();

    public bool IsWeapon(int gid) => weapons.GetOrAdd(gid, id => Items.Template(id)?.Lines.Any(l => l.WeaponDamage) == true);

    private readonly System.Collections.Concurrent.ConcurrentDictionary<int, bool> neutralWeapons = new();

    public bool HasNeutralDamage(int gid) => neutralWeapons.GetOrAdd(gid, id => Items.Template(id)?.Lines.Any(l => l.WeaponDamage && l.Effect == WeaponElements.Neutral) == true);

    public GeneratedEquipment Finish(GeneratedEquipment item, string? signature, bool hunting, int? damageEffect = null)
    {
        string effects = item.SerializedEffects;
        if (damageEffect is { } element && element != WeaponElements.Neutral)
            effects = Items.ElementChanged(item.ItemId, effects, element, WeaponElements.PotionPercent);
        if (signature != null) effects = Items.Signed(effects, signature);
        if (hunting && IsWeapon(item.ItemId)) effects = Items.Hunting(item.ItemId, effects);
        return item with { SerializedEffects = effects };
    }

    private IItemWorld Items => items ?? throw new InvalidOperationException("This server offers no item service.");

    public int GetEquipmentLevel(int itemId) => Items.Template(itemId)?.Level is int level and > 0 ? level
        : throw new InvalidOperationException($"Missing equipment template {itemId}.");

    public SimulatorTemplate GetSimulatorTemplate(int gid)
    {
        var template = Items.Template(gid) ?? throw new InvalidDataException($"Missing native template {gid}.");
        return new SimulatorTemplate(gid, template.Level, template.Lines.Select(l =>
            new SimulatorTemplateLine(new NativeTemplateLine(l.Effect, l.Min, l.Max, l.Value), l.Malus, l.Weight != 0 && !l.WeaponDamage)).ToArray());
    }

    public GeneratedEquipment PrepareNaturalEquipment(int gid, int seed) => Staged(gid, Items.Roll(gid, seed));

    public GeneratedEquipment PrepareForgedEquipment(int itemId, int seed, IReadOnlyList<NativeTemplateLine> expectedTemplate,
        IReadOnlyDictionary<int, int> values, IReadOnlySet<int> overEffects, IReadOnlyDictionary<int, int> addedEffects)
    {
        if (!GetSimulatorTemplate(itemId).Lines.Select(l => l.Line).SequenceEqual(expectedTemplate))
            throw new InvalidOperationException("Native template differs from the one the jet was computed for.");
        return Staged(itemId, Items.Forge(itemId, seed, values, overEffects, addedEffects));
    }

    public GeneratedEquipment PreparePlannedEquipment(int itemId, int seed, IReadOnlyList<NativeTemplateLine> expectedTemplate, IReadOnlyDictionary<int, int> values)
        => PrepareForgedEquipment(itemId, seed, expectedTemplate, values, new HashSet<int>(), new Dictionary<int, int>());

    private static GeneratedEquipment Staged(int gid, string effects)
        => new(Guid.NewGuid().ToString("N"), gid, Array.Empty<EquipmentRange>(), Array.Empty<EquipmentStat>()) { SerializedEffects = effects };

    public IReadOnlyList<EquipmentListing> EquipmentListings(int houseId, long sellerAccountId)
        => world.ListingsOf(sellerAccountId).Where(l => l.HouseId == houseId).Select(l => new EquipmentListing(l.Id, l.ItemId, l.Price, l.Effects)).ToArray();

    public int PublishTrackedEquipment(int houseId, MarketSeller seller, GeneratedEquipment generated, long price)
        => PublishEquipmentBatch(houseId, seller, new[] { new EquipmentToPublish(generated, price) })[0];

    public IReadOnlyList<int> PublishEquipmentBatch(int houseId, MarketSeller seller, IReadOnlyList<EquipmentToPublish> items)
    {
        var results = world.Publish(Native(seller), items.Select(i => new MarketplaceNewListing(houseId, i.Item.ItemId, 1, i.Price,
            string.IsNullOrWhiteSpace(i.Item.SerializedEffects) ? throw new InvalidOperationException("Equipment without effects.") : i.Item.SerializedEffects)).ToArray());
        var refused = results.FirstOrDefault(r => !r.Published);
        if (refused != null) log($"Equipment publication refused: {refused.Refusal}");
        return results.Select(r => r.ListingId).ToArray();
    }

    public bool BulkTransactions => true;

    public IReadOnlyList<PlayerMarketSale> RecentPlayerSales(long excludedSellerAccountId, long sinceUnix, int limit)
    {
        using var connection = storage.OpenWorldDatabase();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT Gid, Quantity, Price, SoldAt FROM MarketplaceSales WHERE SellerAccountId <> $seller AND SoldAt >= $since AND Quantity > 0 AND Price > 0 ORDER BY Id DESC LIMIT $limit";
        foreach (var (name, value) in new (string, object)[] { ("$seller", excludedSellerAccountId), ("$since", sinceUnix), ("$limit", limit) })
        {
            var p = command.CreateParameter(); p.ParameterName = name; p.Value = value; command.Parameters.Add(p);
        }
        using var reader = command.ExecuteReader();
        var rows = new List<PlayerMarketSale>();
        while (reader.Read()) rows.Add(new PlayerMarketSale(reader.GetInt32(0), reader.GetInt32(1), reader.GetInt64(2), reader.GetInt64(3)));
        return rows;
    }

    public void DiscardEquipment(GeneratedEquipment generated) { }

    // Anciennes voies (jets par runes rejouées, publication sans suivi) : non portées, désactivées dans la configuration.
    public GeneratedEquipment GenerateEquipment(int itemId, IReadOnlyList<int> runeIds, int seed) => throw new NotSupportedException("Rune replay is not ported to the native package.");
    public void PublishEquipment(int houseId, MarketSeller seller, GeneratedEquipment generated, long price) => _ = PublishTrackedEquipment(houseId, seller, generated, price);
    public GeneratedEquipment PrepareVerifiedEquipment(int itemId, int seed, IReadOnlyList<int> runeIds, string expectedEffects) => throw new NotSupportedException("Calibrated rune replay is not ported to the native package.");
}
