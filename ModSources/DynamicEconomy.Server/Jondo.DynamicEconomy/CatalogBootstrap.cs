using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using Jondo.ModApi;

namespace Jondo.DynamicEconomy;

public sealed class CatalogBootstrap
{
	private sealed record Entry(int House, int Id, int Quantity, long Price, int Effects, int Type = 0, int Depth = 1, int? Level = null)
	{
		public (int House, int Id, int Quantity, int? Level) Key => (House: House, Id: Id, Quantity: Quantity, Level: Level);
	}

	public sealed class Progress
	{
		public string Fingerprint { get; set; } = "";

		public long SellerAccountId { get; set; }

		public int Cursor { get; set; }

		public long TotalCreated { get; set; }

		public long CycleCreated { get; set; }

		public long CycleExisting { get; set; }

		public long CycleUnsupported { get; set; }

		public long NextCycleUnix { get; set; }
	}

	private sealed record Regen(HashSet<int> Houses, HashSet<int>? Items = null);

	private sealed class RuleStat
	{
		public int Priced;

		public int Unpriced;

		public int Capped;

		public int Skipped;

		public long UnpricedPrice;

		public List<decimal> Units { get; } = new List<decimal>();
	}

	private readonly ICompleteCatalogNative native;

	private readonly MarketSeller seller;

	private readonly string statePath;

	private readonly int maxListingsPerHouse;

	private readonly int refreshSeconds;

	private readonly Action<string> log;

	private readonly Entry[] plan;

	private readonly HashSet<int> plannedItems;

	private readonly Progress state;

	private readonly LotPolicy? lotPolicy;

	private readonly Dictionary<int, Entry[]> entriesByGid;

	private Dictionary<int, int> counts = new Dictionary<int, int>();

	private Dictionary<int, int> itemsPerHouse = new Dictionary<int, int>();

	private long nextCapLogUnix;

	private long nextDiffUnix;

	private Regen? pendingRegen;

	private int restockRequested;

	private readonly object diffGate = new object();

	private readonly Dictionary<(int House, int Id, int Quantity, int? Level), Entry> entryByKey;

	private readonly Dictionary<(int House, int Id, int Quantity), Entry[]> entriesByLot;

	private readonly HashSet<(int House, int Id, int Quantity, int? Level)> excluded = new HashSet<(int, int, int, int?)>();

	private readonly Entry[] baseEntries;

	private readonly HashSet<int> planHouses;

	private volatile string status = "Autres HDV : démarrage.";

	private string lastCycle = "aucun";

	private readonly CatalogSettings catalog;

	private readonly List<(string Rule, int Priced, int Unpriced, int Capped, int Skipped, long UnpricedPrice)> ruleStats = new List<(string, int, int, int, int, long)>();

	public int EligibleGids { get; }

	public int ExcludedGids { get; }

	public int PlannedLots => plan.Length;

	public IReadOnlyDictionary<int, long> ReferencePrices { get; }

	public string Status => status;

	public int Items(int house)
	{
		return itemsPerHouse.GetValueOrDefault(house);
	}

	public int Listings(int house)
	{
		return Volatile.Read(in counts).GetValueOrDefault(house);
	}

	public CatalogBootstrap(string directory, ICompleteCatalogNative native, IResourceBootstrapNative templatesNative, MarketSeller seller, PriceReference reference, PricingCache pricing, long maxUnitPrice, int maxListingsPerHouse, int refreshSeconds, Action<string> log, CatalogSettings catalog, LotPolicy? lotPolicy = null, bool skipEquipment = false)
	{
		catalog.Validate();
		this.catalog = catalog;
		this.native = native;
		this.seller = seller;
		this.maxListingsPerHouse = maxListingsPerHouse;
		this.refreshSeconds = refreshSeconds;
		this.log = log;
		this.lotPolicy = lotPolicy;
		statePath = Path.Combine(directory, "catalog-bootstrap-state.json");
		IReadOnlyList<MarketHouseInfo> readOnlyList = native.CatalogHouses();
		if (readOnlyList.Count == 0 || readOnlyList.Any((MarketHouseInfo h) => h.Lots.Count == 0 || h.Lots.Any((int q) => q <= 0)))
		{
			throw new InvalidDataException("Invalid native market houses.");
		}
		Dictionary<int, ResourceTemplate> dictionary = templatesNative.ResourceTemplates().ToDictionary((ResourceTemplate x) => x.Id);
		Dictionary<int, MarketHouseInfo[]> dictionary2 = (from x in readOnlyList.SelectMany((MarketHouseInfo h) => h.Types.Select((int t) => (Type: t, House: h)))
			group x by x.Type).ToDictionary((IGrouping<int, (int Type, MarketHouseInfo House)> g) => g.Key, (IGrouping<int, (int Type, MarketHouseInfo House)> g) => g.Select(((int Type, MarketHouseInfo House) x) => x.House).ToArray());
		List<Entry> list = new List<Entry>();
		Dictionary<int, long> dictionary3 = new Dictionary<int, long>();
		int num = 0;
		int num2 = 0;
		int num3 = 0;
		int num4 = 0;
		int num5 = 0;
		int value = 0;
		int num6 = 0;
		int num7 = 0;
		Dictionary<string, RuleStat> stats = new Dictionary<string, RuleStat>();
		Dictionary<int, int> dictionary4 = new Dictionary<int, int>();
		decimal price;
		foreach (int id in reference.Ids.Order())
		{
			if (!dictionary.TryGetValue(id, out var value2))
			{
				num++;
				continue;
			}
			if (!dictionary2.TryGetValue(value2.Type, out var value3) || value3.Length != 1 || value2.Level < 1 || (value3[0].MaxItemLevel > 0 && value2.Level > value3[0].MaxItemLevel) || value2.EffectsCount < 0)
			{
				num2++;
				continue;
			}
			MarketHouseInfo marketHouseInfo = value3[0];
			if (!catalog.Sells(marketHouseInfo.Id))
			{
				continue;
			}
			CatalogSettings.Rule rule = catalog.Match(marketHouseInfo.Id, value2.Type, id);
			if (rule != null && rule.Exclude)
			{
				num7++;
				continue;
			}
			if ((value2.Flags < 0 || (value2.Flags & 0x404) != 1028) && (rule == null || !rule.IncludeNonTradable))
			{
				num3++;
				continue;
			}
			if (value2.HasBoundMarker)
			{
				num4++;
				continue;
			}
			decimal? num8 = pricing.Calculate(id).Cost;
			if (!(num8 > (decimal?)0m))
			{
				num5++;
				continue;
			}
			if (rule != null && rule.MaxUnitPrice > 0)
			{
				decimal? num9 = num8;
				price = rule.MaxUnitPrice;
				if ((num9.GetValueOrDefault() > price) & num9.HasValue)
				{
					num8 = rule.MaxUnitPrice;
					Stat(rule).Capped++;
				}
			}
			(int?, decimal)[] array = Variants(marketHouseInfo.Id, value2.Type, id, num8.Value);
			var cost = new
			{
				Cost = array.Min(((int? Level, decimal Unit) v) => v.Unit)
			};
			bool flag = ((native is ICatalogStackability catalogStackability) ? catalogStackability.CanStackCatalogItem(id) : (marketHouseInfo.Id != 1265));
			IEnumerable<int> enumerable;
			if (marketHouseInfo.Id != 1262 && flag)
			{
				IEnumerable<int> lots = marketHouseInfo.Lots;
				enumerable = lots;
			}
			else
			{
				enumerable = marketHouseInfo.Lots.Where((int q) => q == 1);
			}
			IEnumerable<int> source = enumerable;
			int[] lots2;
			if (rule != null)
			{
				lots2 = rule.Lots;
				if (lots2 != null && lots2.Length > 0)
				{
					source = source.Where((int q) => rule.Lots.Contains(q));
				}
			}
			int[] array2 = (from q in source.Distinct().Order()
				where lotPolicy == null || lotPolicy.Allows(id, q, Unit(cost.Cost) * q)
				select q).ToArray();
			if (array2.Length == 0)
			{
				num2++;
				continue;
			}
			num6++;
			dictionary4[marketHouseInfo.Id] = dictionary4.GetValueOrDefault(marketHouseInfo.Id) + 1;
			if (rule != null)
			{
				Stat(rule).Priced++;
				Stat(rule).Units.Add(cost.Cost);
			}
			dictionary3[id] = Unit(cost.Cost);
			if (skipEquipment && marketHouseInfo.Id == 1262)
			{
				continue;
			}
			lots2 = array2;
			foreach (int num11 in lots2)
			{
				(int?, decimal)[] array3 = array;
				for (int num12 = 0; num12 < array3.Length; num12++)
				{
					(int?, decimal) tuple = array3[num12];
					list.Add(new Entry(marketHouseInfo.Id, id, num11, checked(Unit(tuple.Item2) * num11), value2.EffectsCount, value2.Type, 1, tuple.Item1));
				}
			}
		}
		foreach (ResourceTemplate item in dictionary.Values.OrderBy((ResourceTemplate t) => t.Id))
		{
			if (reference.TryGet(item.Id, out price) || !dictionary2.TryGetValue(item.Type, out var value4) || value4.Length != 1)
			{
				continue;
			}
			MarketHouseInfo marketHouseInfo2 = value4[0];
			if (!catalog.Sells(marketHouseInfo2.Id))
			{
				continue;
			}
			CatalogSettings.Rule rule2 = catalog.Match(marketHouseInfo2.Id, item.Type, item.Id);
			CatalogSettings.GroupPrice groupPrice = catalog.PriceFor(marketHouseInfo2.Id, item.Type);
			if ((rule2 != null && rule2.Exclude) || ((rule2 == null || !rule2.IncludeUnpriced) && (groupPrice == null || !groupPrice.SellsUnpriced)))
			{
				continue;
			}
			if (rule2 == null)
			{
				rule2 = new CatalogSettings.Rule
				{
					Name = "Prix unique"
				};
			}
			RuleStat ruleStat = Stat(rule2);
			if (item.Level < 1 || (marketHouseInfo2.MaxItemLevel > 0 && item.Level > marketHouseInfo2.MaxItemLevel) || item.EffectsCount < 0 || ((item.Flags < 0 || (item.Flags & 0x404) != 1028) && !rule2.IncludeNonTradable) || item.HasBoundMarker)
			{
				ruleStat.Skipped++;
			}
			else
			{
				if (skipEquipment && marketHouseInfo2.Id == 1262)
				{
					continue;
				}
				decimal unit = ((rule2.UnpricedPrice > 0) ? ((decimal)rule2.UnpricedPrice) : Median(ruleStat.Units));
				if (rule2.MaxUnitPrice > 0)
				{
					unit = Math.Min(unit, rule2.MaxUnitPrice);
				}
				(int?, decimal)[] source2 = Variants(marketHouseInfo2.Id, item.Type, item.Id, unit);
				unit = source2.Min(((int? Level, decimal Unit) v) => v.Unit);
				if (unit <= 0m)
				{
					ruleStat.Skipped++;
					continue;
				}
				ruleStat.UnpricedPrice = (long)decimal.Ceiling(unit);
				bool flag2 = ((native is ICatalogStackability catalogStackability2) ? catalogStackability2.CanStackCatalogItem(item.Id) : (marketHouseInfo2.Id != 1265));
				IEnumerable<int> enumerable2;
				if (marketHouseInfo2.Id != 1262 && flag2)
				{
					IEnumerable<int> lots = marketHouseInfo2.Lots;
					enumerable2 = lots;
				}
				else
				{
					enumerable2 = marketHouseInfo2.Lots.Where((int q) => q == 1);
				}
				IEnumerable<int> source3 = enumerable2;
				if (rule2.Lots.Length != 0)
				{
					source3 = source3.Where((int q) => rule2.Lots.Contains(q));
				}
				int[] array4 = (from q in source3.Distinct().Order()
					where lotPolicy == null || lotPolicy.Allows(item.Id, q, Unit(unit) * q)
					select q).ToArray();
				if (array4.Length == 0)
				{
					ruleStat.Skipped++;
					continue;
				}
				ruleStat.Unpriced++;
				num6++;
				dictionary4[marketHouseInfo2.Id] = dictionary4.GetValueOrDefault(marketHouseInfo2.Id) + 1;
				dictionary3[item.Id] = Math.Max(1L, (long)decimal.Ceiling(unit));
				int[] lots2 = array4;
				foreach (int num13 in lots2)
				{
					foreach (var item3 in source2.Where(((int? Level, decimal Unit) v) => v.Unit > 0m))
					{
						list.Add(new Entry(marketHouseInfo2.Id, item.Id, num13, checked(Unit(item3.Item2) * num13), item.EffectsCount, item.Type, 1, item3.Item1));
					}
				}
			}
		}
		foreach (var (item2, ruleStat3) in stats)
		{
			ruleStats.Add((item2, ruleStat3.Priced, ruleStat3.Unpriced, ruleStat3.Capped, ruleStat3.Skipped, ruleStat3.UnpricedPrice));
		}
		pricing.Save();
		EligibleGids = num6;
		ExcludedGids = reference.Count - (num6 - ruleStats.Sum<(string, int, int, int, int, long)>(((string Rule, int Priced, int Unpriced, int Capped, int Skipped, long UnpricedPrice) r) => r.Unpriced));
		entriesByGid = (from x in list
			group x by x.Id).ToDictionary((IGrouping<int, Entry> g) => g.Key, (IGrouping<int, Entry> g) => g.ToArray());
		baseEntries = list.ToArray();
		planHouses = list.Select((Entry e) => e.House).Concat(from h in readOnlyList
			select h.Id into h
			where h != 1262 && !catalog.Sells(h)
			select h).ToHashSet();
		itemsPerHouse = (from e in list
			group e by e.House).ToDictionary((IGrouping<int, Entry> g) => g.Key, (IGrouping<int, Entry> g) => g.Select((Entry e) => e.Id).Distinct().Count());
		entryByKey = (from e in baseEntries
			group e by e.Key).ToDictionary((IGrouping<(int House, int Id, int Quantity, int? Level), Entry> g) => g.Key, (IGrouping<(int House, int Id, int Quantity, int? Level), Entry> g) => g.First());
		entriesByLot = (from e in baseEntries
			group e by (House: e.House, Id: e.Id, Quantity: e.Quantity)).ToDictionary((IGrouping<(int House, int Id, int Quantity), Entry> g) => g.Key, (IGrouping<(int House, int Id, int Quantity), Entry> g) => g.ToArray());
		plan = list.SelectMany((Entry x) => from d in Enumerable.Range(1, CatalogDepth.Of(x.House, x.Type))
			select x with
			{
				Depth = d
			}).ToArray();
		plannedItems = plan.Select((Entry x) => x.Id).ToHashSet();
		ReferencePrices = dictionary3;
		string text2 = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new
		{
			Version = 1,
			AccountId = seller.AccountId,
			Entries = plan,
			Catalog = catalog
		}))));
		state = (File.Exists(statePath) ? (JsonSerializer.Deserialize<Progress>(File.ReadAllText(statePath)) ?? throw new InvalidDataException("Invalid catalog state.")) : new Progress());
		if (state.SellerAccountId != 0L && state.SellerAccountId != seller.AccountId)
		{
			throw new InvalidDataException("Catalog seller changed.");
		}
		if (state.Fingerprint != text2)
		{
			state.Fingerprint = text2;
			state.Cursor = 0;
			state.NextCycleUnix = 0L;
			state.CycleCreated = 0L;
			state.CycleExisting = 0L;
			state.CycleUnsupported = 0L;
		}
		state.SellerAccountId = seller.AccountId;
		if (state.Cursor < 0 || state.Cursor > plan.Length || state.TotalCreated < 0)
		{
			throw new InvalidDataException("Invalid catalog cursor.");
		}
		Save();
		log($"Catalog plan: reference={reference.Count}, eligible={num6}, excluded={ExcludedGids} (absent={num}, category={num2}, flags={num3}, bound={num4}, missing_cost={num5}, cap={value}, rule_excluded={num7}, unpriced_added={ruleStats.Sum<(string, int, int, int, int, long)>(((string Rule, int Priced, int Unpriced, int Capped, int Skipped, long UnpricedPrice) r) => r.Unpriced)}); listings={plan.Length}, houses={string.Join(',', from x in dictionary4
			orderby x.Key
			select $"{x.Key}:{x.Value}")}.");
		RuleStat Stat(CatalogSettings.Rule r)
		{
			if (!stats.TryGetValue(r.Name, out RuleStat value5))
			{
				return stats[r.Name] = new RuleStat();
			}
			return value5;
		}
	}

	private static decimal Median(List<decimal> values)
	{
		if (values.Count == 0)
		{
			return 0m;
		}
		decimal[] array = values.Order().ToArray();
		int num = array.Length / 2;
		if (array.Length % 2 != 1)
		{
			return (array[num - 1] + array[num]) / 2m;
		}
		return array[num];
	}

	private static long TierPrice(long basePrice, int tier, decimal step)
	{
		if (tier != 0)
		{
			return (long)decimal.Ceiling((decimal)basePrice * (1m + (decimal)tier * step / 100m));
		}
		return basePrice;
	}

	private static long Unit(decimal cost)
	{
		return Math.Max(1L, (long)decimal.Ceiling(cost));
	}

	private static long LotTierPrice(Entry e, int tier, decimal step)
	{
		checked
		{
			return TierPrice(unchecked(e.Price / e.Quantity), tier, step) * e.Quantity;
		}
	}

	public void Step(int batchSize)
	{
		if (batchSize < 1)
		{
			throw new ArgumentOutOfRangeException("batchSize");
		}
		long num = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
		Regen regen = Interlocked.Exchange(ref pendingRegen, null);
		bool flag = Interlocked.Exchange(ref restockRequested, 0) == 1;
		if (regen == null && !flag && num < nextDiffUnix)
		{
			return;
		}
		nextDiffUnix = num + refreshSeconds;
		lock (diffGate)
		{
			if (regen != null)
			{
				Withdraw(regen.Houses, regen.Items);
			}
			Diff(num);
		}
	}

	public long? OfferPrice(int house, int gid, int quantity)
	{
		if (entriesByLot.TryGetValue((house, gid, quantity), out Entry[] value))
		{
			Entry[] array = value.Where((Entry e) => !excluded.Contains(e.Key)).ToArray();
			if (array != null && array.Length > 0)
			{
				return array.Min((Entry e) => e.Price);
			}
		}
		return null;
	}

	private (int? Level, decimal Unit)[] Variants(int house, int type, int gid, decimal reference)
	{
		CatalogSettings.GroupPrice group = catalog.PriceFor(house, type);
		string[] array = catalog.LevelKeys(house, type);
		if (array != null && native is ICatalogGrowth catalogGrowth)
		{
			(int, int)? tuple = catalogGrowth.GrowthLevels(gid);
			if (tuple.HasValue)
			{
				var (min, max) = tuple.GetValueOrDefault();
				return (from x in array.Select((string k) => ((int? Level, string Key))(Level: CatalogSettings.ResolveLevel(k, min, max), Key: k)).DistinctBy(((int? Level, string Key) x) => x.Level)
					select (Level: x.Level, @group?.Apply(reference, x.Key) ?? reference)).ToArray();
			}
		}
		return new(int?, decimal)[1] { (null, group?.Apply(reference, null) ?? reference) };
	}

	public bool RestockNow(int house, int gid, int quantity, long price)
	{
		if (!entriesByLot.TryGetValue((house, gid, quantity), out Entry[] value))
		{
			return false;
		}
		Entry[] array = value.Where((Entry x) => !excluded.Contains(x.Key) && LotTierPrice(x, 0, 0m) == price).ToArray();
		if (array.Length != 1)
		{
			return false;
		}
		Entry entry = array[0];
		Stopwatch stopwatch = Stopwatch.StartNew();
		lock (diffGate)
		{
			if (native is IBulkCatalogMarket bulkCatalogMarket)
			{
				IReadOnlyList<CatalogPublishResult> readOnlyList = bulkCatalogMarket.PublishCatalogBatch(seller, new CatalogToPublish[1]
				{
					new CatalogToPublish(house, gid, quantity, price, entry.Effects, entry.Level)
				});
				if (readOnlyList.Count != 1 || readOnlyList[0].Refusal != null)
				{
					return false;
				}
			}
			else
			{
				if (entry.Level.HasValue)
				{
					return false;
				}
				native.PublishCatalogItem(house, seller, gid, quantity, price, entry.Effects);
			}
		}
		log($"Catalog restock: house={house}, gid={gid} x{quantity}, price={price}, ms={stopwatch.ElapsedMilliseconds}.");
		return true;
	}

	public void RequestRestock()
	{
		Volatile.Write(ref restockRequested, 1);
	}

	public string RequestRegen(IReadOnlyCollection<int> houses)
	{
		int[] array = houses.Where((int h) => !planHouses.Contains(h)).ToArray();
		if (array.Length != 0)
		{
			return "Hôtels inconnus du catalogue : " + string.Join(',', array) + ".";
		}
		Volatile.Write(ref pendingRegen, new Regen(houses.ToHashSet()));
		return "Régénération des hôtels à lots demandée.";
	}

	public bool Sells(int gid)
	{
		return plannedItems.Contains(gid);
	}

	public string RequestItems(IReadOnlyCollection<int> items)
	{
		Volatile.Write(ref pendingRegen, new Regen(new HashSet<int>(), items.ToHashSet()));
		return $"Régénération demandée pour {items.Count} objet(s) des hôtels à lots.";
	}

	private void Withdraw(HashSet<int> houses, HashSet<int>? items)
	{
		Stopwatch stopwatch = Stopwatch.StartNew();
		List<OwnedCatalogListing> list = (from x in native.SnapshotCatalogListings(seller.AccountId)
			where planHouses.Contains(x.HouseId) && (houses.Count == 0 || houses.Contains(x.HouseId)) && (items == null || items.Contains(x.ItemId))
			select x).ToList();
		int num = 0;
		foreach (IGrouping<int, OwnedCatalogListing> item in from x in list
			group x by x.HouseId)
		{
			List<MarketListing> list2 = item.Select((OwnedCatalogListing x) => new MarketListing(x.Id, x.ItemId, x.Quantity, x.Price)).ToList();
			if (native is ISyntheticListingBatchControl syntheticListingBatchControl)
			{
				num += syntheticListingBatchControl.RemoveListings(item.Key, seller, list2).Count;
			}
			else
			{
				if (!(native is ISyntheticListingControl syntheticListingControl))
				{
					continue;
				}
				foreach (MarketListing item2 in list2)
				{
					syntheticListingControl.RemoveUnpricedListing(item.Key, seller, item2);
					num++;
				}
			}
		}
		excluded.Clear();
		log($"Catalog regen: houses={((houses.Count == 0) ? "all" : string.Join(',', houses.Order()))}{((items == null) ? "" : (", items=" + string.Join(',', items.Order())))}, withdrawn={num}/{list.Count}, ms={stopwatch.ElapsedMilliseconds}.");
	}

	private void Diff(long now)
	{
		Stopwatch stopwatch = Stopwatch.StartNew();
		IReadOnlyList<OwnedCatalogListing> source = native.SnapshotCatalogListings(seller.AccountId);
		if (source.Any((OwnedCatalogListing x) => x.AccountId != seller.AccountId))
		{
			throw new InvalidDataException("Unexpected catalog seller.");
		}
		HashSet<(int House, int Id)> levelled = (from e in baseEntries
			where e.Level.HasValue
			select (House: e.House, Id: e.Id)).ToHashSet();
		List<OwnedCatalogListing> list = (from x in source
			where planHouses.Contains(x.HouseId)
			select (!x.Level.HasValue || levelled.Contains((x.HouseId, x.ItemId))) ? x : x with
			{
				Level = null
			}).ToList();
		counts = (from x in list
			group x by x.HouseId).ToDictionary((IGrouping<int, OwnedCatalogListing> g) => g.Key, (IGrouping<int, OwnedCatalogListing> g) => g.Count());
		List<(Entry, long)> list2 = new List<(Entry, long)>();
		int num = 0;
		Dictionary<(int, int, int, int?), List<OwnedCatalogListing>> dictionary = (from x in list
			group x by (HouseId: x.HouseId, ItemId: x.ItemId, Quantity: x.Quantity, Level: x.Level)).ToDictionary((IGrouping<(int HouseId, int ItemId, int Quantity, int? Level), OwnedCatalogListing> g) => g.Key, (IGrouping<(int HouseId, int ItemId, int Quantity, int? Level), OwnedCatalogListing> g) => g.ToList());
		List<OwnedCatalogListing> list3 = new List<OwnedCatalogListing>();
		HashSet<(int, int, int, int?)> hashSet = baseEntries.Select((Entry e) => e.Key).ToHashSet();
		foreach (var (item, collection) in dictionary)
		{
			if (!hashSet.Contains(item) && !excluded.Contains(item))
			{
				list3.AddRange(collection);
			}
		}
		foreach (OwnedCatalogListing item2 in list3)
		{
			counts[item2.HouseId]--;
		}
		Entry[] array = baseEntries;
		foreach (Entry entry in array)
		{
			(int, int, int, int?) key = entry.Key;
			if (excluded.Contains(key))
			{
				continue;
			}
			int num3 = CatalogDepth.Of(entry.House, entry.Type);
			long[] array2 = new long[1] { LotTierPrice(entry, 0, 0m) };
			int[] array3 = new int[1];
			foreach (OwnedCatalogListing item3 in dictionary.GetValueOrDefault(key) ?? new List<OwnedCatalogListing>())
			{
				int num4 = -1;
				for (int num5 = 0; num5 < 1; num5++)
				{
					if (array2[num5] == item3.Price && (num4 < 0 || array3[num5] < array3[num4]))
					{
						num4 = num5;
					}
				}
				if (num4 < 0 || array3[num4] >= num3)
				{
					list3.Add(item3);
					counts[entry.House]--;
				}
				else
				{
					array3[num4]++;
				}
			}
			bool flag = false;
			for (int num6 = 0; num6 < 1; num6++)
			{
				if (flag)
				{
					break;
				}
				for (int num7 = array3[num6]; num7 < num3; num7++)
				{
					if (list.Count - list3.Count + list2.Count >= 100000)
					{
						num++;
						flag = true;
						break;
					}
					if (lotPolicy != null && !lotPolicy.Allows(entry.Id, entry.Quantity, array2[num6]))
					{
						flag = true;
						break;
					}
					list2.Add((entry, array2[num6]));
					counts[entry.House] = counts.GetValueOrDefault(entry.House) + 1;
				}
			}
		}
		int num8 = 0;
		int refused = 0;
		Dictionary<(int House, string Reason), (int Count, int Gid, int Quantity)> refusals = new Dictionary<(int, string), (int, int, int)>();
		if (list2.Count > 0)
		{
			if (native is IBulkCatalogMarket bulkCatalogMarket)
			{
				IReadOnlyList<CatalogPublishResult> readOnlyList = bulkCatalogMarket.PublishCatalogBatch(seller, list2.Select<(Entry, long), CatalogToPublish>(((Entry Entry, long Quote) w) => new CatalogToPublish(w.Entry.House, w.Entry.Id, w.Entry.Quantity, w.Quote, w.Entry.Effects, w.Entry.Level)).ToArray());
				for (int num9 = 0; num9 < readOnlyList.Count; num9++)
				{
					string refusal = readOnlyList[num9].Refusal;
					if (refusal != null)
					{
						Refused(list2[num9].Item1.House, list2[num9].Item1.Id, list2[num9].Item1.Quantity, list2[num9].Item1.Level, refusal);
					}
					else
					{
						num8++;
					}
				}
			}
			else
			{
				foreach (var (entry2, price) in list2)
				{
					if (entry2.Level.HasValue)
					{
						Refused(entry2.House, entry2.Id, entry2.Quantity, entry2.Level, "the host publishes no levelled item one by one");
						continue;
					}
					try
					{
						native.PublishCatalogItem(entry2.House, seller, entry2.Id, entry2.Quantity, price, entry2.Effects);
						num8++;
					}
					catch (UnsupportedCatalogItemException ex)
					{
						Refused(entry2.House, entry2.Id, entry2.Quantity, entry2.Level, ex.Message);
					}
				}
			}
			state.TotalCreated += num8;
			state.CycleCreated = num8;
			state.CycleUnsupported = refused;
			Save();
			if (num > 0 && now >= nextCapLogUnix)
			{
				log($"Catalog safety cap reached: {num} lots skipped (cap={100000}).");
				nextCapLogUnix = now + 60;
			}
			log($"Catalog cycle: published={num8}, refused={refused}, capped={num}, listings={list.Count + num8}, ms={stopwatch.ElapsedMilliseconds}.");
			foreach (var (tuple5, tuple6) in refusals.OrderByDescending<KeyValuePair<(int, string), (int, int, int)>, int>((KeyValuePair<(int House, string Reason), (int Count, int Gid, int Quantity)> r) => r.Value.Count))
			{
				var (value, value2) = tuple5;
				var (value3, value4, value5) = tuple6;
				log($"Catalog refusals: house={value}, count={value3}, reason=\"{value2}\" (e.g. gid={value4} x{value5}).");
			}
		}
		int num10 = 0;
		if (list3.Count > 0)
		{
			foreach (IGrouping<int, OwnedCatalogListing> item4 in from x in list3
				group x by x.HouseId)
			{
				List<MarketListing> list5 = item4.Select((OwnedCatalogListing x) => new MarketListing(x.Id, x.ItemId, x.Quantity, x.Price)).ToList();
				if (native is ISyntheticListingBatchControl syntheticListingBatchControl)
				{
					num10 += syntheticListingBatchControl.RemoveListings(item4.Key, seller, list5).Count;
				}
				else
				{
					if (!(native is ISyntheticListingControl syntheticListingControl))
					{
						continue;
					}
					foreach (MarketListing item5 in list5)
					{
						syntheticListingControl.RemoveUnpricedListing(item4.Key, seller, item5);
						num10++;
					}
				}
			}
			log($"Catalog surplus withdrawn: {num10}/{list3.Count} (off-tier price, beyond tier copies or no longer planned), houses={string.Join(',', from x in list3
				group x by x.HouseId into g
				orderby g.Key
				select $"{g.Key}:{g.Count()}")}.");
			HashSet<int> gone = list3.Select((OwnedCatalogListing x) => x.Id).ToHashSet();
			list.RemoveAll((OwnedCatalogListing l) => gone.Contains(l.Id));
		}
		lastCycle = $"{DateTimeOffset.FromUnixTimeSeconds(now).ToLocalTime():HH:mm:ss} : {num8} publiées, {refused} refusées, {num} au plafond";
		status = $"Autres HDV : {list.Count + num8} annonces ({string.Join(", ", from x in counts
			orderby x.Key
			select $"{x.Key} : {x.Value}")}), plafond de sécurité {100000:N0}, {excluded.Count} lots refusés par le serveur. Dernier cycle {lastCycle}.";
		void Refused(int house, int gid, int quantity, int? level, string reason)
		{
			refused++;
			excluded.Add((house, gid, quantity, level));
			if (refused <= 20)
			{
				log($"Catalog excluded: house={house}, gid={gid}, quantity={quantity}: {reason}");
			}
			(int, string) key2 = (house, Regex.Replace(reason, "\\d+", "#"));
			refusals[key2] = (refusals.TryGetValue(key2, out (int, int, int) value6) ? (value6.Item1 + 1, value6.Item2, value6.Item3) : (1, gid, quantity));
		}
	}

	public string RenderSection()
	{
		StringBuilder html = new StringBuilder();
		CultureInfo fr = CultureInfo.GetCultureInfo("fr-FR");
		html.Append("<h2>Autres HDV</h2><p class=\"muted\">Ressources, consommables, runes, créatures, âmes, cosmétiques. À chaque cycle, le plugin compare l'état visé aux annonces en vente et publie tout le manque d'un coup.</p>");
		html.Append("<h3>Hôtels</h3><p class=\"muted\">Prix fixes, exemplaires fixés par le mod : 5 pour ce qui s'achète en masse, 2 pour familiers, montures, montiliers, âmes et cosmétiques. Dès qu'un lot est acheté, le plugin le remet au même prix : jamais de manque.</p>");
		html.Append("<table><tr><th>HDV</th><th class=\"n\">Objets</th><th class=\"n\">Annonces visées</th><th class=\"n\">En vente</th></tr>");
		StringBuilder stringBuilder;
		StringBuilder.AppendInterpolatedStringHandler handler;
		foreach (int house in planHouses.Order())
		{
			int num = (from e in baseEntries
				where e.House == house
				select e.Id).Distinct().Count();
			long num2 = baseEntries.Where((Entry e) => e.House == house).Sum((Func<Entry, long>)((Entry e) => CatalogDepth.Of(e.House, e.Type)));
			stringBuilder = html;
			StringBuilder stringBuilder2 = stringBuilder;
			handler = new StringBuilder.AppendInterpolatedStringHandler(76, 5, stringBuilder);
			handler.AppendLiteral("<tr><td>");
			handler.AppendFormatted(E(house));
			handler.AppendLiteral(" ");
			handler.AppendFormatted(E(catalog.House(house).Name));
			handler.AppendLiteral("</td><td class=\"n\">");
			handler.AppendFormatted(E(num));
			handler.AppendLiteral("</td><td class=\"n\">");
			handler.AppendFormatted(E(num2));
			handler.AppendLiteral("</td><td class=\"n\">");
			handler.AppendFormatted(E(counts.GetValueOrDefault(house)));
			handler.AppendLiteral("</td></tr>");
			stringBuilder2.Append(ref handler);
		}
		stringBuilder = html;
		StringBuilder stringBuilder3 = stringBuilder;
		handler = new StringBuilder.AppendInterpolatedStringHandler(85, 1, stringBuilder);
		handler.AppendLiteral("</table><p class=\"note\">Plafond de sécurité commun aux hôtels à lots : ");
		handler.AppendFormatted(E(100000));
		handler.AppendLiteral(" annonces.</p>");
		stringBuilder3.Append(ref handler);
		html.Append("<h3>Règles par catégorie</h3><p class=\"muted\">Lues dans l'ordre : la première qui correspond à l'objet s'applique. Un objet sans règle suit le fonctionnement général : coût de craft, tailles natives, objets avec prix moyen uniquement.</p>");
		html.Append("<table><tr><th>Règle</th><th>HDV / types / GID</th><th>Lots</th><th class=\"n\">Plafond unitaire</th><th>Sans prix moyen</th><th class=\"n\">Avec prix</th><th class=\"n\">Sans prix</th><th class=\"n\">Plafonnés</th><th class=\"n\">Écartés</th></tr>");
		foreach (CatalogSettings.Rule r in catalog.Rules)
		{
			(string, int, int, int, int, long) tuple = ruleStats.FirstOrDefault<(string, int, int, int, int, long)>(((string Rule, int Priced, int Unpriced, int Capped, int Skipped, long UnpricedPrice) x) => x.Rule == r.Name);
			string text = (((r.Houses.Length != 0) ? ("HDV " + List(r.Houses) + " ") : "") + ((r.ItemTypes.Length != 0) ? ("types " + List(r.ItemTypes, (int t) => CatalogSettings.TypeName(t)) + " ") : "") + ((r.Gids.Length != 0) ? ("GID " + List(r.Gids)) : "")).Trim();
			string value = (r.Exclude ? "—" : ((!r.IncludeUnpriced) ? "non" : ((r.UnpricedPrice > 0) ? ("oui, " + E(r.UnpricedPrice)) : ("oui, médiane" + ((tuple.Item6 > 0) ? (" (" + E(tuple.Item6) + ")") : "")))));
			stringBuilder = html;
			StringBuilder stringBuilder4 = stringBuilder;
			handler = new StringBuilder.AppendInterpolatedStringHandler(140, 10, stringBuilder);
			handler.AppendLiteral("<tr><td>");
			handler.AppendFormatted(E(r.Name));
			handler.AppendFormatted(r.Exclude ? " <span class=\"todo\">exclu</span>" : "");
			handler.AppendLiteral("</td><td>");
			handler.AppendFormatted(E((text == "") ? "tous" : text));
			handler.AppendLiteral("</td><td>");
			handler.AppendFormatted(E((r.Lots.Length == 0) ? "natifs" : string.Join(", ", r.Lots.Select((int q) => "×" + q))));
			handler.AppendLiteral("</td><td class=\"n\">");
			handler.AppendFormatted((r.MaxUnitPrice > 0) ? E(r.MaxUnitPrice) : "—");
			handler.AppendLiteral("</td><td>");
			handler.AppendFormatted(value);
			handler.AppendLiteral("</td><td class=\"n\">");
			handler.AppendFormatted(E(tuple.Item2));
			handler.AppendLiteral("</td><td class=\"n\">");
			handler.AppendFormatted(E(tuple.Item3));
			handler.AppendLiteral("</td><td class=\"n\">");
			handler.AppendFormatted(E(tuple.Item4));
			handler.AppendLiteral("</td><td class=\"n\">");
			handler.AppendFormatted(E(tuple.Item5));
			handler.AppendLiteral("</td></tr>");
			stringBuilder4.Append(ref handler);
		}
		html.Append("</table><p class=\"note\">Réglage : <code>catalog.rules</code> — <code>name</code>, <code>houses</code>, <code>itemTypes</code>, <code>gids</code>, <code>lots</code>, <code>maxUnitPrice</code>, <code>includeUnpriced</code>, <code>unpricedPrice</code> (0 = médiane de la règle), <code>exclude</code>. « Écartés » : objets sans prix non échangeables, liés, de niveau non accepté ou sans taille de lot permise.</p>");
		stringBuilder = html;
		StringBuilder stringBuilder5 = stringBuilder;
		handler = new StringBuilder.AppendInterpolatedStringHandler(118, 2, stringBuilder);
		handler.AppendLiteral("<p class=\"note\"><b>Dernier cycle :</b> ");
		handler.AppendFormatted(E(lastCycle));
		handler.AppendLiteral(". Lots refusés par le serveur (objet non accepté, effets indisponibles) : ");
		handler.AppendFormatted(E(excluded.Count));
		handler.AppendLiteral(".</p>");
		stringBuilder5.Append(ref handler);
		html.Append("<table><tr><th>Réglage</th><th>Valeur</th><th>Ce que ça fait</th></tr>");
		Row("catalogMaxListingsPerHouse", maxListingsPerHouse, "Plafond par défaut d'annonces du plugin par HDV.");
		Row("catalogRefreshSeconds", refreshSeconds, "Filet de sécurité : délai maximal entre deux comparaisons état visé / annonces (un achat déclenche une comparaison immédiate).");
		html.Append("</table>");
		return html.ToString();
		string E(object? v)
		{
			bool flag = ((v is long || v is int || v is decimal) ? true : false);
			return WebUtility.HtmlEncode(flag ? string.Format(fr, "{0:N0}", v) : (Convert.ToString(v, fr) ?? ""));
		}
		string List(int[] values, Func<int, string>? name = null)
		{
			if (values.Length != 0)
			{
				return string.Join(", ", values.Select((int v) => (name != null) ? name(v) : v.ToString(fr)));
			}
			return "tous";
		}
		void Row(string k, object v, string role)
		{
			StringBuilder stringBuilder6 = html;
			StringBuilder.AppendInterpolatedStringHandler handler2 = new StringBuilder.AppendInterpolatedStringHandler(63, 3, stringBuilder6);
			handler2.AppendLiteral("<tr><td><code>");
			handler2.AppendFormatted(E(k));
			handler2.AppendLiteral("</code></td><td>");
			handler2.AppendFormatted(E(v));
			handler2.AppendLiteral("</td><td class=\"muted\">");
			handler2.AppendFormatted(E(role));
			handler2.AppendLiteral("</td></tr>");
			stringBuilder6.Append(ref handler2);
		}
	}

	private void Save()
	{
		string text = statePath + ".tmp";
		File.WriteAllText(text, JsonSerializer.Serialize(state));
		File.Move(text, statePath, overwrite: true);
	}
}
