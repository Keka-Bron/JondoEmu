using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using Jondo.ModApi;

namespace Jondo.DynamicEconomy;

public sealed class Buyback
{
	public sealed class EquipmentSettings
	{
		public bool Enabled { get; set; }

		public decimal PaidPricePercent { get; set; } = 90m;

		public int CraftDailyLimit { get; set; } = 3;

		public decimal CraftBonusPercent { get; set; } = 20m;

		public decimal IngredientPercent { get; set; } = 80m;
	}

	public sealed class Settings
	{
		public bool Enabled { get; set; } = true;

		public int[] Houses { get; set; } = new int[5] { 1261, 1263, 1265, 1266, 1267 };

		public EquipmentSettings Equipment { get; set; } = new EquipmentSettings();

		public int MinDelaySeconds { get; set; } = 60;

		public int MaxDelaySeconds { get; set; } = 300;

		public bool Instant { get; set; }

		public int SafetySeconds { get; set; } = 10;

		public int? MinDelayMinutes { get; set; }

		public int? MaxDelayMinutes { get; set; }

		private int MinSeconds
		{
			get
			{
				int? minDelayMinutes = MinDelayMinutes;
				if (minDelayMinutes.HasValue)
				{
					int valueOrDefault = minDelayMinutes.GetValueOrDefault();
					return valueOrDefault * 60;
				}
				return MinDelaySeconds;
			}
		}

		private int MaxSeconds
		{
			get
			{
				int? maxDelayMinutes = MaxDelayMinutes;
				if (maxDelayMinutes.HasValue)
				{
					int valueOrDefault = maxDelayMinutes.GetValueOrDefault();
					return valueOrDefault * 60;
				}
				return MaxDelaySeconds;
			}
		}

		public bool ScanOnStartup { get; set; }

		public string NoticeAbove { get; set; } = "Le marché rachète ce lot jusqu'à {0} kamas.";

		public string NoticeNone { get; set; } = "Le marché ne rachète pas ce lot.";

		public int Delay(Func<int, int, int> draw)
		{
			if (!Instant)
			{
				return draw(MinSeconds, MaxSeconds);
			}
			return SafetySeconds;
		}

		public string Notice(string price)
		{
			return NoticeAbove.Replace("{prix}", price).Replace("{0}", price);
		}

		public void Validate()
		{
			if (Houses == null || Houses.Any((int h) => (h < 1261 || h > 1267 || h == 1262 || h == 1264) ? true : false) || Houses.Distinct().Count() != Houses.Length)
			{
				throw new InvalidDataException("Rachat : la liste des autres hôtels accepte Ressources, Consommables, Créatures, Âmes et Cosmétiques, chacun une fois.");
			}
			bool flag = Equipment == null;
			if (!flag)
			{
				decimal paidPricePercent = Equipment.PaidPricePercent;
				bool flag2 = ((paidPricePercent < 0m || paidPricePercent > 100m) ? true : false);
				flag = flag2;
			}
			bool flag3 = flag;
			if (!flag3)
			{
				decimal paidPricePercent = Equipment.CraftBonusPercent;
				bool flag2 = ((paidPricePercent < 0m || paidPricePercent > 100m) ? true : false);
				flag3 = flag2;
			}
			bool flag4 = flag3;
			if (!flag4)
			{
				decimal paidPricePercent = Equipment.IngredientPercent;
				bool flag2 = ((paidPricePercent < 0m || paidPricePercent > 100m) ? true : false);
				flag4 = flag2;
			}
			if (flag4 || Equipment.CraftDailyLimit < 0)
			{
				throw new InvalidDataException("Rachat des équipements : les pourcentages doivent être entre 0 et 100 et le quota doit être positif ou nul.");
			}
			if (MinSeconds < 0)
			{
				throw new InvalidDataException("Rachat : le délai minimum ne peut pas être négatif.");
			}
			if (MaxSeconds < MinSeconds)
			{
				throw new InvalidDataException($"Rachat : le délai maximum ({(double)MaxSeconds / 60.0:0.#} min) dépasse le délai minimum ({(double)MinSeconds / 60.0:0.#} min).");
			}
			if (MaxSeconds > 604800)
			{
				throw new InvalidDataException("Rachat : le délai maximum ne peut pas dépasser 7 jours (604 800 s).");
			}
			int safetySeconds = SafetySeconds;
			if ((safetySeconds < 0 || safetySeconds > 600) ? true : false)
			{
				throw new InvalidDataException("Rachat : le délai de sécurité doit être compris entre 0 et 600 secondes.");
			}
			if (string.IsNullOrWhiteSpace(NoticeAbove) || (!NoticeAbove.Contains("{prix}") && !NoticeAbove.Contains("{0}")) || string.IsNullOrWhiteSpace(NoticeNone))
			{
				throw new InvalidDataException("Rachat : les messages au vendeur ne peuvent pas être vides, et celui du prix maximal doit contenir {prix}.");
			}
		}
	}

	public sealed record Planned(int House, int ListingId, int ItemId, int Quantity, long Price, long SellerAccountId, long Due, long SellerCharacterId = 0L, long? PaidToMarket = null, bool PlayerCrafted = false);

	private readonly record struct EquipmentOffer(long? Ceiling, int? QuotaRemaining = null, int? Quota = null, DateTimeOffset Since = default(DateTimeOffset));

	private const int EquipmentHouse = 1262;

	private const int CraftDiscount = 1;

	private static readonly CultureInfo French = CultureInfo.GetCultureInfo("fr-FR");

	private static readonly TimeZoneInfo Paris = TimeZoneInfo.FindSystemTimeZoneById("Europe/Paris");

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

	private readonly ConcurrentQueue<MarketListed> incoming = new ConcurrentQueue<MarketListed>();

	private readonly Dictionary<int, Planned> planned;

	private readonly Dictionary<int, decimal?> craftCache = new Dictionary<int, decimal?>();

	private readonly Func<int, int, int> draw;

	private bool dirty;

	private long bought;

	private long paid;

	private long missed;

	private long noticed;

	public IReadOnlyCollection<int> Houses => houses;

	public bool ScanOnStartup => settings.ScanOnStartup;

	public int Pending => planned.Count;

	public string Status => $"Rachat : {(settings.Enabled ? "actif" : "désactivé")}, HDV {string.Join(',', houses.Order())}, {(settings.Instant ? $"immédiat après {settings.SafetySeconds} s de sécurité" : $"délai {settings.MinDelaySeconds}-{settings.MaxDelaySeconds} s")}, {planned.Count} en attente, {bought} lots rachetés pour {paid:N0} kamas, {missed} manqués, {noticed} messages de prix maximal.";

	public Buyback(string directory, Settings settings, MarketSeller seller, IMarketplaceBuyer buyer, IPlayerNotices? notices, Func<int, int, int, long?> offerPrice, Func<int, decimal?> craftCost, Action<string> log, Func<int, int, int>? draw = null, Func<int, long?>? equipmentCraftPrice = null)
	{
		settings.Validate();
		this.settings = settings;
		this.seller = seller;
		this.buyer = buyer;
		this.notices = notices;
		this.offerPrice = offerPrice;
		this.craftCost = craftCost;
		this.equipmentCraftPrice = equipmentCraftPrice ?? ((Func<int, long?>)((int _) => (long?)null));
		this.log = log;
		this.draw = draw ?? ((Func<int, int, int>)((int min, int max) => Random.Shared.Next(min, max + 1)));
		houses = settings.Houses.ToHashSet();
		if (settings.Equipment.Enabled && buyer is IMarketplaceEquipmentBuyer { SupportsEquipmentBuyback: not false } marketplaceEquipmentBuyer)
		{
			equipmentBuyer = marketplaceEquipmentBuyer;
			houses.Add(1262);
		}
		else if (settings.Equipment.Enabled)
		{
			log("Rachat des équipements indisponible sur cet hôte.");
		}
		statePath = Path.Combine(directory, "buyback-pending.json");
		planned = (File.Exists(statePath) ? (JsonSerializer.Deserialize<List<Planned>>(File.ReadAllText(statePath)) ?? throw new InvalidDataException("Invalid buyback state.")).ToDictionary((Planned p) => p.ListingId) : new Dictionary<int, Planned>());
	}

	public void Reprice(Func<int, int, int, long?> offerPrice, Func<int, decimal?> craftCost, Func<int, long?> equipmentCraftPrice)
	{
		this.offerPrice = offerPrice;
		this.craftCost = craftCost;
		this.equipmentCraftPrice = equipmentCraftPrice;
		craftCache.Clear();
	}

	public bool Accepts(MarketListed listing)
	{
		if (listing.SellerAccountId != seller.AccountId)
		{
			return houses.Contains(listing.HouseId);
		}
		return false;
	}

	public void Enqueue(MarketListed listing)
	{
		incoming.Enqueue(listing);
	}

	public long? Ceiling(int house, int gid, int quantity)
	{
		if (houses.Contains(house) && house != 1262)
		{
			long? num = offerPrice(house, gid, quantity);
			if (num.HasValue)
			{
				long valueOrDefault = num.GetValueOrDefault();
				if (valueOrDefault > 1)
				{
					long num2 = valueOrDefault - 1;
					if (!craftCache.TryGetValue(gid, out var value))
					{
						value = (craftCache[gid] = craftCost(gid));
					}
					if (value > (decimal?)0m)
					{
						num2 = Math.Min(num2, (long)Math.Floor(value.Value * (decimal)quantity));
					}
					if (num2 <= 0)
					{
						return null;
					}
					return num2;
				}
			}
		}
		return null;
	}

	public void Step(long now)
	{
		MarketListed result;
		while (incoming.TryPeek(out result))
		{
			Planned lot = new Planned(result.HouseId, result.ListingId, result.ItemId, result.Quantity, result.Price, result.SellerAccountId, now, result.SellerCharacterId, result.PaidToMarket, result.PlayerCrafted);
			bool flag = result.HouseId == 1262;
			EquipmentOffer offer = (flag ? QuoteEquipment(lot, now) : default(EquipmentOffer));
			long? max = (flag ? offer.Ceiling : Ceiling(result.HouseId, result.ItemId, result.Quantity));
			if (max.HasValue)
			{
				long valueOrDefault = max.GetValueOrDefault();
				if (result.Price <= valueOrDefault)
				{
					Schedule(lot);
					goto IL_010d;
				}
			}
			dirty |= this.planned.Remove(result.ListingId);
			if (!flag)
			{
				Tell(result.SellerCharacterId, Notice(max));
			}
			goto IL_010d;
			IL_010d:
			if (flag)
			{
				TellEquipment(lot, offer);
			}
			incoming.TryDequeue(out MarketListed _);
		}
		Save();
		Planned[] array = (from p in this.planned.Values
			where p.Due <= now
			orderby p.Price, p.ListingId
			select p).ToArray();
		foreach (Planned planned in array)
		{
			if (planned.House == 1262)
			{
				BuyEquipment(planned, now);
			}
			else
			{
				long? num2 = Ceiling(planned.House, planned.ItemId, planned.Quantity);
				if (num2.HasValue)
				{
					long valueOrDefault2 = num2.GetValueOrDefault();
					if (planned.Price <= valueOrDefault2)
					{
						ObservePurchase(planned, buyer.BuyListing(planned.House, planned.ListingId, planned.Price, seller));
					}
				}
			}
			this.planned.Remove(planned.ListingId);
			dirty = true;
		}
		Save();
	}

	public void Scan(IReadOnlyList<OwnedCatalogListing> listings, long now)
	{
		int num = 0;
		foreach (OwnedCatalogListing item in listings.Where((OwnedCatalogListing x) => x.AccountId != seller.AccountId && houses.Contains(x.HouseId) && !planned.ContainsKey(x.Id)))
		{
			Planned lot = new Planned(item.HouseId, item.Id, item.ItemId, item.Quantity, item.Price, item.AccountId, now, 0L, item.PaidToMarket, item.PlayerCrafted);
			long? num2 = ((item.HouseId == 1262) ? QuoteEquipment(lot, now).Ceiling : Ceiling(item.HouseId, item.ItemId, item.Quantity));
			if (num2.HasValue)
			{
				long valueOrDefault = num2.GetValueOrDefault();
				if (item.Price <= valueOrDefault)
				{
					num++;
					Schedule(lot);
				}
			}
		}
		Save();
		log($"Buyback startup scan: {listings.Count} listings read, {num} scheduled under the ceiling.");
	}

	private void Schedule(Planned lot)
	{
		planned[lot.ListingId] = lot with
		{
			Due = lot.Due + settings.Delay(draw)
		};
		dirty = true;
	}

	private EquipmentOffer QuoteEquipment(Planned lot, long now)
	{
		if (equipmentBuyer == null || lot.Quantity != 1)
		{
			return default(EquipmentOffer);
		}
		long? paidToMarket = lot.PaidToMarket;
		if (paidToMarket.HasValue)
		{
			long valueOrDefault = paidToMarket.GetValueOrDefault();
			if (valueOrDefault > 0)
			{
				return new EquipmentOffer(PaidEquipmentCeiling(valueOrDefault, settings.Equipment.PaidPricePercent));
			}
		}
		if (!lot.PlayerCrafted)
		{
			return default(EquipmentOffer);
		}
		DateTime date = TimeZoneInfo.ConvertTime(DateTimeOffset.FromUnixTimeSeconds(now), Paris).Date;
		DateTimeOffset since = new DateTimeOffset(date, Paris.GetUtcOffset(date));
		int craftDailyLimit = settings.Equipment.CraftDailyLimit;
		int num = ((craftDailyLimit > 0) ? Math.Max(0, craftDailyLimit - equipmentBuyer.CraftBuybackCount(lot.SellerAccountId, seller, since)) : 0);
		decimal? num2 = craftCost(lot.ItemId);
		if (num > 0)
		{
			long? num3 = equipmentCraftPrice(lot.ItemId);
			long? num4 = null;
			if (num3.HasValue)
			{
				long valueOrDefault2 = num3.GetValueOrDefault();
				if (valueOrDefault2 > 1 && num2.HasValue)
				{
					decimal valueOrDefault3 = num2.GetValueOrDefault();
					if (valueOrDefault3 > 0m)
					{
						long num5 = valueOrDefault2 - 1;
						decimal d = Math.Min(valueOrDefault3, num5) * (1m + settings.Equipment.CraftBonusPercent / 100m);
						num4 = (long)Math.Min(decimal.Floor(d), num5);
						if (num4 == 0)
						{
							num4 = null;
						}
					}
				}
			}
			return new EquipmentOffer(num4, num, craftDailyLimit, since);
		}
		long? ceiling;
		if (num2.HasValue)
		{
			decimal valueOrDefault4 = num2.GetValueOrDefault();
			if (valueOrDefault4 > 0m)
			{
				ceiling = Percent(valueOrDefault4, settings.Equipment.IngredientPercent);
				goto IL_0247;
			}
		}
		ceiling = null;
		goto IL_0247;
		IL_0247:
		return new EquipmentOffer(ceiling, 0, null, since);
	}

	internal static long? PaidEquipmentCeiling(long paid, decimal percent)
	{
		return Percent(paid, percent);
	}

	private static long? Percent(decimal basis, decimal percent)
	{
		decimal num = decimal.Floor(basis * (percent / 100m));
		if (!(num > 0m) || !(num <= 9223372036854775807m))
		{
			return null;
		}
		return (long)num;
	}

	private string Notice(long? max)
	{
		if (max.HasValue)
		{
			long valueOrDefault = max.GetValueOrDefault();
			return settings.Notice(valueOrDefault.ToString("N0", French));
		}
		return settings.NoticeNone;
	}

	private string QuotaNotice(int remaining)
	{
		return $"Ventes au tarif HDV restantes : {remaining}/{settings.Equipment.CraftDailyLimit}.";
	}

	private void TellEquipment(Planned lot, EquipmentOffer offer)
	{
		long? ceiling = offer.Ceiling;
		string text = ((!ceiling.HasValue) ? "Rachat indisponible." : ("Rachat max. : " + ceiling.GetValueOrDefault().ToString("N0", French) + " K."));
		int? quotaRemaining = offer.QuotaRemaining;
		if (quotaRemaining.HasValue)
		{
			int valueOrDefault = quotaRemaining.GetValueOrDefault();
			text = text + " " + QuotaNotice(valueOrDefault);
		}
		Tell(lot.SellerCharacterId, text);
	}

	private void Tell(long characterId, string text)
	{
		if (characterId <= 0 || notices == null)
		{
			return;
		}
		try
		{
			if (notices.SendNotice(characterId, text))
			{
				noticed++;
			}
		}
		catch (Exception ex)
		{
			log($"Rachat : message au personnage {characterId} impossible : {ex.Message}");
		}
	}

	private void BuyEquipment(Planned lot, long now)
	{
		if (equipmentBuyer == null)
		{
			return;
		}
		EquipmentOffer offer = QuoteEquipment(lot, now);
		long? ceiling = offer.Ceiling;
		if (ceiling.HasValue)
		{
			long valueOrDefault = ceiling.GetValueOrDefault();
			if (lot.Price <= valueOrDefault)
			{
				MarketBuyResult marketBuyResult = equipmentBuyer.BuyEquipment(lot.ListingId, lot.Price, seller, offer.Quota, offer.Since);
				ObservePurchase(lot, marketBuyResult);
				if (marketBuyResult != null && offer.Quota.HasValue)
				{
					int? quotaRemaining = offer.QuotaRemaining;
					if (quotaRemaining.HasValue)
					{
						int valueOrDefault2 = quotaRemaining.GetValueOrDefault();
						Tell(lot.SellerCharacterId, QuotaNotice(valueOrDefault2 - 1));
					}
				}
				return;
			}
		}
		TellEquipment(lot, offer);
	}

	private void ObservePurchase(Planned lot, MarketBuyResult? result)
	{
		if (result == null)
		{
			missed++;
			log($"Buyback skipped: listing {lot.ListingId} (house {lot.House}, gid {lot.ItemId} x{lot.Quantity}, {lot.Price}).");
		}
		else
		{
			bought++;
			paid += result.Price;
			log($"Buyback: listing {result.ListingId}, house {lot.House}, gid {result.ItemId} x{result.Quantity}, price {result.Price}, seller account {result.SellerAccountId}.");
		}
	}

	private void Save()
	{
		if (dirty)
		{
			string text = statePath + ".tmp";
			File.WriteAllText(text, JsonSerializer.Serialize(planned.Values.OrderBy((Planned p) => p.Due).ToList()));
			File.Move(text, statePath, overwrite: true);
			dirty = false;
		}
	}
}
