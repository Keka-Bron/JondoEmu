using System.Collections.Concurrent;
using System.Globalization;
using System.Text.Json;
using Jondo.ModApi;

namespace Jondo.DynamicEconomy;

/// <summary>Rachat des lots des joueurs. Les équipements ont leur propre politique, fondée sur leur provenance.</summary>
public sealed class Buyback
{
    private const int EquipmentHouse = 1262;
    private const int CraftDiscount = 1;
    private static readonly CultureInfo French = CultureInfo.GetCultureInfo("fr-FR");
    private static readonly TimeZoneInfo Paris = TimeZoneInfo.FindSystemTimeZoneById("Europe/Paris");

    public sealed class EquipmentSettings
    {
        public bool Enabled { get; set; }
        public decimal PaidPricePercent { get; set; } = 90;
        public int CraftDailyLimit { get; set; } = 3;
        public decimal CraftBonusPercent { get; set; } = 20;
        public decimal IngredientPercent { get; set; } = 80;
    }

    public sealed class Settings
    {
        public bool Enabled { get; set; } = true;
        /// <summary>Autres HDV concernés. Le rachat des équipements relève de Equipment.</summary>
        public int[] Houses { get; set; } = { 1261, 1263, 1265, 1266, 1267 };
        public EquipmentSettings Equipment { get; set; } = new();
        public int MinDelaySeconds { get; set; } = 60;
        public int MaxDelaySeconds { get; set; } = 300;
        public bool Instant { get; set; }
        public int SafetySeconds { get; set; } = 10;
        public int? MinDelayMinutes { get; set; }
        public int? MaxDelayMinutes { get; set; }
        private int MinSeconds => MinDelayMinutes is { } m ? m * 60 : MinDelaySeconds;
        private int MaxSeconds => MaxDelayMinutes is { } m ? m * 60 : MaxDelaySeconds;
        public int Delay(Func<int, int, int> draw) => Instant ? SafetySeconds : draw(MinSeconds, MaxSeconds);
        public string Notice(string price) => NoticeAbove.Replace("{prix}", price).Replace("{0}", price);
        public bool ScanOnStartup { get; set; }
        public string NoticeAbove { get; set; } = "Le marché rachète ce lot jusqu'à {0} kamas.";
        public string NoticeNone { get; set; } = "Le marché ne rachète pas ce lot.";

        public void Validate()
        {
            if (Houses == null || Houses.Any(h => h is < 1261 or > 1267 or 1262 or 1264) || Houses.Distinct().Count() != Houses.Length)
                throw new InvalidDataException("Rachat : la liste des autres hôtels accepte Ressources, Consommables, Créatures, Âmes et Cosmétiques, chacun une fois.");
            if (Equipment == null || Equipment.PaidPricePercent is < 0 or > 100 ||
                Equipment.CraftBonusPercent is < 0 or > 100 ||
                Equipment.IngredientPercent is < 0 or > 100 || Equipment.CraftDailyLimit < 0)
                throw new InvalidDataException("Rachat des équipements : les pourcentages doivent être entre 0 et 100 et le quota doit être positif ou nul.");
            if (MinSeconds < 0)
                throw new InvalidDataException("Rachat : le délai minimum ne peut pas être négatif.");
            if (MaxSeconds < MinSeconds)
                throw new InvalidDataException($"Rachat : le délai maximum ({MaxSeconds / 60.0:0.#} min) dépasse le délai minimum ({MinSeconds / 60.0:0.#} min).");
            if (MaxSeconds > 7 * 86400)
                throw new InvalidDataException("Rachat : le délai maximum ne peut pas dépasser 7 jours (604 800 s).");
            if (SafetySeconds is < 0 or > 600)
                throw new InvalidDataException("Rachat : le délai de sécurité doit être compris entre 0 et 600 secondes.");
            if (string.IsNullOrWhiteSpace(NoticeAbove) || !(NoticeAbove.Contains("{prix}") || NoticeAbove.Contains("{0}")) || string.IsNullOrWhiteSpace(NoticeNone))
                throw new InvalidDataException("Rachat : les messages au vendeur ne peuvent pas être vides, et celui du prix maximal doit contenir {prix}.");
        }
    }

    public sealed record Planned(int House, int ListingId, int ItemId, int Quantity, long Price, long SellerAccountId, long Due,
        long SellerCharacterId = 0, long? PaidToMarket = null, bool PlayerCrafted = false);

    private readonly record struct EquipmentOffer(long? Ceiling, int? QuotaRemaining = null, int? Quota = null, DateTimeOffset Since = default);

    private readonly Settings settings;
    private readonly MarketSeller seller;
    private readonly IMarketplaceBuyer buyer;
    private readonly IMarketplaceEquipmentBuyer? equipmentBuyer;
    private readonly IPlayerNotices? notices;
    private Func<int, int, int, long?> offerPrice;
    private Func<int, decimal?> craftCost;
    private Func<int, long?> equipmentCraftPrice;
    private readonly Action<string> log;
    private readonly HashSet<int> houses;
    private readonly string statePath;
    private readonly ConcurrentQueue<MarketListed> incoming = new();
    private readonly Dictionary<int, Planned> planned;
    private readonly Dictionary<int, decimal?> craftCache = new();
    private readonly Func<int, int, int> draw;
    private bool dirty;
    private long bought, paid, missed, noticed;

    public Buyback(string directory, Settings settings, MarketSeller seller, IMarketplaceBuyer buyer, IPlayerNotices? notices,
        Func<int, int, int, long?> offerPrice, Func<int, decimal?> craftCost, Action<string> log, Func<int, int, int>? draw = null,
        Func<int, long?>? equipmentCraftPrice = null)
    {
        settings.Validate();
        this.settings = settings;
        this.seller = seller;
        this.buyer = buyer;
        this.notices = notices;
        this.offerPrice = offerPrice;
        this.craftCost = craftCost;
        this.equipmentCraftPrice = equipmentCraftPrice ?? (_ => null);
        this.log = log;
        this.draw = draw ?? ((min, max) => Random.Shared.Next(min, max + 1));
        houses = settings.Houses.ToHashSet();
        if (settings.Equipment.Enabled && buyer is IMarketplaceEquipmentBuyer { SupportsEquipmentBuyback: true } supported)
        {
            equipmentBuyer = supported;
            houses.Add(EquipmentHouse);
        }
        else if (settings.Equipment.Enabled) log("Rachat des équipements indisponible sur cet hôte.");
        statePath = Path.Combine(directory, "buyback-pending.json");
        planned = File.Exists(statePath)
            ? (JsonSerializer.Deserialize<List<Planned>>(File.ReadAllText(statePath)) ?? throw new InvalidDataException("Invalid buyback state.")).ToDictionary(p => p.ListingId)
            : new();
    }

    public IReadOnlyCollection<int> Houses => houses;
    public bool ScanOnStartup => settings.ScanOnStartup;
    public int Pending => planned.Count;

    public void Reprice(Func<int, int, int, long?> offerPrice, Func<int, decimal?> craftCost, Func<int, long?> equipmentCraftPrice)
    {
        this.offerPrice = offerPrice;
        this.craftCost = craftCost;
        this.equipmentCraftPrice = equipmentCraftPrice;
        craftCache.Clear();
    }

    /// <summary>Fil réseau : mise en file seulement.</summary>
    public bool Accepts(MarketListed listing) => listing.SellerAccountId != seller.AccountId && houses.Contains(listing.HouseId);
    public void Enqueue(MarketListed listing) => incoming.Enqueue(listing);

    public long? Ceiling(int house, int gid, int quantity)
    {
        if (!houses.Contains(house) || house == EquipmentHouse || offerPrice(house, gid, quantity) is not { } offer || offer <= 1) return null;
        long max = offer - 1;
        if (!craftCache.TryGetValue(gid, out var craft)) craftCache[gid] = craft = craftCost(gid);
        if (craft is > 0) max = Math.Min(max, (long)Math.Floor(craft.Value * quantity));
        return max > 0 ? max : null;
    }

    /// <summary>Fil du plugin : traite les nouvelles annonces puis relit la politique au moment d'acheter.</summary>
    public void Step(long now)
    {
        while (incoming.TryPeek(out var l))
        {
            var pending = new Planned(l.HouseId, l.ListingId, l.ItemId, l.Quantity, l.Price, l.SellerAccountId, now,
                l.SellerCharacterId, l.PaidToMarket, l.PlayerCrafted);
            bool equipment = l.HouseId == EquipmentHouse;
            var quote = equipment ? QuoteEquipment(pending, now) : default;
            long? max = equipment ? quote.Ceiling : Ceiling(l.HouseId, l.ItemId, l.Quantity);
            if (max is { } m && l.Price <= m) Schedule(pending);
            else
            {
                dirty |= planned.Remove(l.ListingId);
                if (!equipment) Tell(l.SellerCharacterId, Notice(max));
            }
            if (equipment) TellEquipment(pending, quote);
            incoming.TryDequeue(out _);
        }
        Save();
        foreach (var lot in planned.Values.Where(p => p.Due <= now).OrderBy(p => p.Price).ThenBy(p => p.ListingId).ToArray())
        {
            if (lot.House == EquipmentHouse) BuyEquipment(lot, now);
            else if (Ceiling(lot.House, lot.ItemId, lot.Quantity) is { } max && lot.Price <= max)
                ObservePurchase(lot, buyer.BuyListing(lot.House, lot.ListingId, lot.Price, seller));
            planned.Remove(lot.ListingId);
            dirty = true;
        }
        Save();
    }

    public void Scan(IReadOnlyList<OwnedCatalogListing> listings, long now)
    {
        int found = 0;
        foreach (var l in listings.Where(x => x.AccountId != seller.AccountId && houses.Contains(x.HouseId) && !planned.ContainsKey(x.Id)))
        {
            var pending = new Planned(l.HouseId, l.Id, l.ItemId, l.Quantity, l.Price, l.AccountId, now,
                PaidToMarket: l.PaidToMarket, PlayerCrafted: l.PlayerCrafted);
            long? max = l.HouseId == EquipmentHouse ? QuoteEquipment(pending, now).Ceiling : Ceiling(l.HouseId, l.ItemId, l.Quantity);
            if (max is { } m && l.Price <= m)
            {
                found++;
                Schedule(pending);
            }
        }
        Save();
        log($"Buyback startup scan: {listings.Count} listings read, {found} scheduled under the ceiling.");
    }

    private void Schedule(Planned lot)
    {
        planned[lot.ListingId] = lot with { Due = lot.Due + settings.Delay(draw) };
        dirty = true;
    }

    private EquipmentOffer QuoteEquipment(Planned lot, long now)
    {
        if (equipmentBuyer == null || lot.Quantity != 1) return default;
        if (lot.PaidToMarket is > 0 and var paid)
            return new(PaidEquipmentCeiling(paid, settings.Equipment.PaidPricePercent));
        if (!lot.PlayerCrafted) return default;

        var day = TimeZoneInfo.ConvertTime(DateTimeOffset.FromUnixTimeSeconds(now), Paris).Date;
        var since = new DateTimeOffset(day, Paris.GetUtcOffset(day));
        int quota = settings.Equipment.CraftDailyLimit;
        int remaining = quota > 0 ? Math.Max(0, quota - equipmentBuyer.CraftBuybackCount(lot.SellerAccountId, seller, since)) : 0;
        decimal? cost = craftCost(lot.ItemId);
        if (remaining > 0)
        {
            long? offer = equipmentCraftPrice(lot.ItemId);
            long? ceiling = null;
            if (offer is > CraftDiscount and var listed && cost is > 0 and var ingredients)
            {
                long cap = listed - CraftDiscount;
                decimal withBonus = Math.Min(ingredients, cap) * (1m + settings.Equipment.CraftBonusPercent / 100m);
                ceiling = (long)Math.Min(decimal.Floor(withBonus), cap);
                if (ceiling == 0) ceiling = null;
            }
            return new(ceiling, remaining, quota, since);
        }
        return new(cost is > 0 and var amount ? Percent(amount, settings.Equipment.IngredientPercent) : null, 0, null, since);
    }

    internal static long? PaidEquipmentCeiling(long paid, decimal percent) => Percent(paid, percent);

    private static long? Percent(decimal basis, decimal percent)
    {
        decimal price = decimal.Floor(basis * (percent / 100m));
        return price is > 0 and <= long.MaxValue ? (long)price : null;
    }

    private string Notice(long? max) => max is { } value ? settings.Notice(value.ToString("N0", French)) : settings.NoticeNone;

    private string QuotaNotice(int remaining)
        => $"Ventes au tarif HDV restantes : {remaining}/{settings.Equipment.CraftDailyLimit}.";

    private void TellEquipment(Planned lot, EquipmentOffer offer)
    {
        string text = offer.Ceiling is { } limit ? $"Rachat max. : {limit.ToString("N0", French)} K." : "Rachat indisponible.";
        if (offer.QuotaRemaining is int remaining) text += " " + QuotaNotice(remaining);
        Tell(lot.SellerCharacterId, text);
    }

    private void Tell(long characterId, string text)
    {
        if (characterId <= 0 || notices == null) return;
        try { if (notices.SendNotice(characterId, text)) noticed++; }
        catch (Exception ex) { log($"Rachat : message au personnage {characterId} impossible : {ex.Message}"); }
    }

    private void BuyEquipment(Planned lot, long now)
    {
        if (equipmentBuyer == null) return;
        var offer = QuoteEquipment(lot, now);
        if (offer.Ceiling is not { } max || lot.Price > max)
        {
            TellEquipment(lot, offer);
            return;
        }
        var result = equipmentBuyer.BuyEquipment(lot.ListingId, lot.Price, seller, offer.Quota, offer.Since);
        ObservePurchase(lot, result);
        if (result != null && offer.Quota.HasValue && offer.QuotaRemaining is int remaining)
            Tell(lot.SellerCharacterId, QuotaNotice(remaining - 1));
    }

    private void ObservePurchase(Planned lot, MarketBuyResult? result)
    {
        if (result == null)
        {
            missed++;
            log($"Buyback skipped: listing {lot.ListingId} (house {lot.House}, gid {lot.ItemId} x{lot.Quantity}, {lot.Price}).");
            return;
        }
        bought++;
        paid += result.Price;
        log($"Buyback: listing {result.ListingId}, house {lot.House}, gid {result.ItemId} x{result.Quantity}, price {result.Price}, seller account {result.SellerAccountId}.");
    }

    private void Save()
    {
        if (!dirty) return;
        string temp = statePath + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(planned.Values.OrderBy(p => p.Due).ToList()));
        File.Move(temp, statePath, true);
        dirty = false;
    }

    public string Status => $"Rachat : {(settings.Enabled ? "actif" : "désactivé")}, HDV {string.Join(',', houses.Order())}, {(settings.Instant ? $"immédiat après {settings.SafetySeconds} s de sécurité" : $"délai {settings.MinDelaySeconds}-{settings.MaxDelaySeconds} s")}, {planned.Count} en attente, {bought} lots rachetés pour {paid:N0} kamas, {missed} manqués, {noticed} messages de prix maximal.";
}
