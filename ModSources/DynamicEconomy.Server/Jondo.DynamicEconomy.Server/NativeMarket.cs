using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Data.Common;
using System.IO;
using System.Linq;
using System.Text.Json;
using Jondo.ModApi;
using Jondo.Unity.ServerMods;

namespace Jondo.DynamicEconomy.Server;

internal sealed class NativeMarket(IMarketplaceWorld world, IWorldStorage storage, IAlignmentWorld players, IItemWorld? items, string packageDirectory, Action<string> log) : IEquipmentMarket, ISimulatorEquipmentTemplates, IForgedEquipmentMarket, ICalibratedEquipmentMarket, IBulkEquipmentMarket, IEquipmentFinishing, IMarketplace, IRecipeCatalog, ISyntheticListingControl, ISyntheticListingBatchControl, IResourceBootstrapNative, ICompleteCatalogNative, IBulkCatalogMarket, ICatalogStackability, ILotSourceCatalog, IMarketplaceBuyer, IMarketplaceEquipmentBuyer, IPlayerNotices, IMarketplaceSnapshot, ICatalogGrowth
{
	private readonly ConcurrentDictionary<int, bool> weapons = new ConcurrentDictionary<int, bool>();

	private readonly ConcurrentDictionary<int, bool> neutralWeapons = new ConcurrentDictionary<int, bool>();

	private const string CraftQuota = "dynamic-economy:player-crafted";

	private IItemWorld Items => items ?? throw new InvalidOperationException("This server offers no item service.");

	public bool BulkTransactions => true;

	public bool SupportsEquipmentBuyback => world is IMarketplaceSystemPurchases;

	public bool IsWeapon(int gid)
	{
		return weapons.GetOrAdd(gid, delegate(int id)
		{
			ItemTemplate obj = Items.Template(id);
			return obj != null && obj.Lines.Any((ItemTemplateLine l) => l.WeaponDamage);
		});
	}

	public bool HasNeutralDamage(int gid)
	{
		return neutralWeapons.GetOrAdd(gid, delegate(int id)
		{
			ItemTemplate obj = Items.Template(id);
			return obj != null && obj.Lines.Any((ItemTemplateLine l) => l.WeaponDamage && l.Effect == 100);
		});
	}

	public GeneratedEquipment Finish(GeneratedEquipment item, string? signature, bool hunting, int? damageEffect = null)
	{
		string text = item.SerializedEffects;
		if (damageEffect.HasValue)
		{
			int valueOrDefault = damageEffect.GetValueOrDefault();
			if (valueOrDefault != 100)
			{
				text = Items.ElementChanged(item.ItemId, text, valueOrDefault, 85);
			}
		}
		if (signature != null)
		{
			text = Items.Signed(text, signature);
		}
		if (hunting && IsWeapon(item.ItemId))
		{
			text = Items.Hunting(item.ItemId, text);
		}
		return item with
		{
			SerializedEffects = text
		};
	}

	public int GetEquipmentLevel(int itemId)
	{
		ItemTemplate obj = Items.Template(itemId);
		int? num = ((obj != null) ? new int?(obj.Level) : ((int?)null));
		if (num.HasValue)
		{
			int valueOrDefault = num.GetValueOrDefault();
			if (valueOrDefault > 0)
			{
				return valueOrDefault;
			}
		}
		throw new InvalidOperationException($"Missing equipment template {itemId}.");
	}

	public SimulatorTemplate GetSimulatorTemplate(int gid)
	{
		ItemTemplate val = Items.Template(gid) ?? throw new InvalidDataException($"Missing native template {gid}.");
		return new SimulatorTemplate(gid, val.Level, val.Lines.Select((ItemTemplateLine l) => new SimulatorTemplateLine(new NativeTemplateLine(l.Effect, l.Min, l.Max, l.Value), l.Malus, l.Weight != 0.0 && !l.WeaponDamage)).ToArray());
	}

	public GeneratedEquipment PrepareNaturalEquipment(int gid, int seed)
	{
		return Staged(gid, Items.Roll(gid, seed));
	}

	public GeneratedEquipment PrepareForgedEquipment(int itemId, int seed, IReadOnlyList<NativeTemplateLine> expectedTemplate, IReadOnlyDictionary<int, int> values, IReadOnlySet<int> overEffects, IReadOnlyDictionary<int, int> addedEffects)
	{
		if (!GetSimulatorTemplate(itemId).Lines.Select((SimulatorTemplateLine l) => l.Line).SequenceEqual(expectedTemplate))
		{
			throw new InvalidOperationException("Native template differs from the one the jet was computed for.");
		}
		return Staged(itemId, Items.Forge(itemId, seed, values, overEffects, addedEffects));
	}

	public GeneratedEquipment PreparePlannedEquipment(int itemId, int seed, IReadOnlyList<NativeTemplateLine> expectedTemplate, IReadOnlyDictionary<int, int> values)
	{
		return PrepareForgedEquipment(itemId, seed, expectedTemplate, values, new HashSet<int>(), new Dictionary<int, int>());
	}

	private static GeneratedEquipment Staged(int gid, string effects)
	{
		return new GeneratedEquipment(Guid.NewGuid().ToString("N"), gid, Array.Empty<EquipmentRange>(), Array.Empty<EquipmentStat>())
		{
			SerializedEffects = effects
		};
	}

	public IReadOnlyList<EquipmentListing> EquipmentListings(int houseId, long sellerAccountId)
	{
		return (from l in world.ListingsOf(sellerAccountId)
			where l.HouseId == houseId
			select new EquipmentListing(l.Id, l.ItemId, l.Price, l.Effects)).ToArray();
	}

	public int PublishTrackedEquipment(int houseId, MarketSeller seller, GeneratedEquipment generated, long price)
	{
		return PublishEquipmentBatch(houseId, seller, new EquipmentToPublish[1]
		{
			new EquipmentToPublish(generated, price)
		})[0];
	}

	public IReadOnlyList<int> PublishEquipmentBatch(int houseId, MarketSeller seller, IReadOnlyList<EquipmentToPublish> items)
	{
		IReadOnlyList<MarketplacePublishResult> source = world.Publish(Native(seller), (IReadOnlyList<MarketplaceNewListing>)((IEnumerable<EquipmentToPublish>)items).Select((Func<EquipmentToPublish, MarketplaceNewListing>)delegate(EquipmentToPublish i)
		{
			//IL_0042: Unknown result type (might be due to invalid IL or missing references)
			//IL_0048: Expected O, but got Unknown
			int num = houseId;
			int itemId = i.Item.ItemId;
			long price = i.Price;
			if (string.IsNullOrWhiteSpace(i.Item.SerializedEffects))
			{
				throw new InvalidOperationException("Equipment without effects.");
			}
			return new MarketplaceNewListing(num, itemId, 1, price, i.Item.SerializedEffects);
		}).ToArray());
		MarketplacePublishResult val = source.FirstOrDefault((MarketplacePublishResult r) => !r.Published);
		if (val != (MarketplacePublishResult)null)
		{
			log("Equipment publication refused: " + val.Refusal);
		}
		return source.Select((MarketplacePublishResult r) => r.ListingId).ToArray();
	}

	public IReadOnlyList<PlayerMarketSale> RecentPlayerSales(long excludedSellerAccountId, long sinceUnix, int limit)
	{
		using DbConnection dbConnection = storage.OpenWorldDatabase();
		using DbCommand dbCommand = dbConnection.CreateCommand();
		dbCommand.CommandText = "SELECT Gid, Quantity, Price, SoldAt FROM MarketplaceSales WHERE SellerAccountId <> $seller AND SoldAt >= $since AND Quantity > 0 AND Price > 0 ORDER BY Id DESC LIMIT $limit";
		(string, object)[] array = new(string, object)[3]
		{
			("$seller", excludedSellerAccountId),
			("$since", sinceUnix),
			("$limit", limit)
		};
		for (int i = 0; i < array.Length; i++)
		{
			(string, object) tuple = array[i];
			string item = tuple.Item1;
			object item2 = tuple.Item2;
			DbParameter dbParameter = dbCommand.CreateParameter();
			dbParameter.ParameterName = item;
			dbParameter.Value = item2;
			dbCommand.Parameters.Add(dbParameter);
		}
		using DbDataReader dbDataReader = dbCommand.ExecuteReader();
		List<PlayerMarketSale> list = new List<PlayerMarketSale>();
		while (dbDataReader.Read())
		{
			list.Add(new PlayerMarketSale(dbDataReader.GetInt32(0), dbDataReader.GetInt32(1), dbDataReader.GetInt64(2), dbDataReader.GetInt64(3)));
		}
		return list;
	}

	public void DiscardEquipment(GeneratedEquipment generated)
	{
	}

	public GeneratedEquipment GenerateEquipment(int itemId, IReadOnlyList<int> runeIds, int seed)
	{
		throw new NotSupportedException("Rune replay is not ported to the native package.");
	}

	public void PublishEquipment(int houseId, MarketSeller seller, GeneratedEquipment generated, long price)
	{
		PublishTrackedEquipment(houseId, seller, generated, price);
	}

	public GeneratedEquipment PrepareVerifiedEquipment(int itemId, int seed, IReadOnlyList<int> runeIds, string expectedEffects)
	{
		throw new NotSupportedException("Calibrated rune replay is not ported to the native package.");
	}

	public MarketSeller EnsureSeller(string login, string characterName)
	{
		MarketplaceSeller val = world.EnsureSystemSeller(login, characterName);
		return new MarketSeller(val.AccountId, val.CharacterId);
	}

	private static MarketplaceSeller Native(MarketSeller seller)
	{
		//IL_000c: Unknown result type (might be due to invalid IL or missing references)
		//IL_0012: Expected O, but got Unknown
		return new MarketplaceSeller(seller.AccountId, seller.CharacterId);
	}

	public IReadOnlyList<MarketListing> Listings(int houseId, long accountId)
	{
		return (from l in world.ListingsOf(accountId)
			where l.HouseId == houseId
			select new MarketListing(l.Id, l.ItemId, l.Quantity, l.Price)).ToArray();
	}

	public IReadOnlyList<OwnedCatalogListing> SnapshotCatalogListings(long accountId)
	{
		return (from l in world.ListingsOf(accountId)
			select new OwnedCatalogListing(l.HouseId, l.SellerAccountId, l.Id, l.ItemId, l.Quantity, l.Price, LevelIn(l.Effects))).ToArray();
	}

	internal static int? LevelIn(string? effects)
	{
		if (string.IsNullOrEmpty(effects) || !effects.Contains("2821"))
		{
			return null;
		}
		try
		{
			using JsonDocument jsonDocument = JsonDocument.Parse(effects);
			foreach (JsonElement item in jsonDocument.RootElement.EnumerateArray())
			{
				if (item.ValueKind == JsonValueKind.Array && item.GetArrayLength() >= 2 && item[0].GetInt32() == 2821)
				{
					return item[1].GetInt32();
				}
			}
		}
		catch (JsonException)
		{
		}
		return null;
	}

	public (int Min, int Max)? GrowthLevels(int itemId)
	{
		IItemWorld? obj = items;
		ItemGrowth val = ((obj != null) ? obj.Growth(itemId) : null);
		if (val == null)
		{
			return null;
		}
		return (val.MinLevel, val.MaxLevel);
	}

	public IReadOnlyList<OwnedMarketListing> SnapshotResourceListings(IReadOnlyList<long> accountIds)
	{
		return (from l in ((IEnumerable<long>)accountIds).SelectMany((Func<long, IEnumerable<MarketplaceListing>>)world.ListingsOf)
			where l.HouseId == 1261
			select new OwnedMarketListing(l.SellerAccountId, l.Id, l.ItemId, l.Quantity, l.Price)).ToArray();
	}

	public IReadOnlyList<OwnedCatalogListing> SnapshotListings(IReadOnlyCollection<int> houseIds)
	{
		return ((IEnumerable<int>)houseIds).SelectMany((Func<int, IEnumerable<MarketplaceListing>>)world.Listings).Select(delegate(MarketplaceListing l)
		{
			(long?, bool) tuple = ((l.HouseId == 1262) ? EquipmentProvenance.Read(l.Effects) : default((long?, bool)));
			int houseId = l.HouseId;
			long sellerAccountId = l.SellerAccountId;
			int id = l.Id;
			int itemId = l.ItemId;
			int quantity = l.Quantity;
			long price = l.Price;
			var (paidToMarket, playerCrafted) = tuple;
			return new OwnedCatalogListing(houseId, sellerAccountId, id, itemId, quantity, price, null, paidToMarket, playerCrafted);
		}).ToArray();
	}

	internal HashSet<int> EquipmentTypes()
	{
		MarketplaceHouse? obj = world.Houses().FirstOrDefault((MarketplaceHouse h) => h.Id == 1262);
		return ((obj != null) ? obj.ItemTypes.ToHashSet() : null) ?? new HashSet<int>();
	}

	public void Add(int houseId, MarketSeller seller, int itemId, int quantity, long price)
	{
		//IL_001b: Unknown result type (might be due to invalid IL or missing references)
		//IL_0021: Expected O, but got Unknown
		MarketplacePublishResult val = world.Publish(Native(seller), (IReadOnlyList<MarketplaceNewListing>)(object)new MarketplaceNewListing[1]
		{
			new MarketplaceNewListing(houseId, itemId, quantity, price, (string)null)
		})[0];
		if (!val.Published)
		{
			throw new InvalidOperationException(val.Refusal);
		}
	}

	public void ChangePrice(int houseId, long accountId, int listingId, long price)
	{
		//IL_0038: Unknown result type (might be due to invalid IL or missing references)
		MarketplaceListing val = world.ListingsOf(accountId).FirstOrDefault((MarketplaceListing l) => l.Id == listingId);
		MarketplaceSeller val2 = ((val == null) ? ((MarketplaceSeller)null) : new MarketplaceSeller(accountId, val.SellerCharacterId));
		if (val2 == (MarketplaceSeller)null || !world.ChangePrice(val2, listingId, price))
		{
			throw new InvalidOperationException($"Listing {listingId} could not be repriced.");
		}
	}

	public IReadOnlyList<CatalogPublishResult> PublishCatalogBatch(MarketSeller seller, IReadOnlyList<CatalogToPublish> items)
	{
		return (from r in world.Publish(Native(seller), (IReadOnlyList<MarketplaceNewListing>)((IEnumerable<CatalogToPublish>)items).Select((Func<CatalogToPublish, MarketplaceNewListing>)delegate(CatalogToPublish i)
			{
				//IL_0033: Unknown result type (might be due to invalid IL or missing references)
				//IL_0039: Expected O, but got Unknown
				//IL_006d: Unknown result type (might be due to invalid IL or missing references)
				//IL_0073: Expected O, but got Unknown
				int? level = i.Level;
				if (!level.HasValue)
				{
					return new MarketplaceNewListing(i.HouseId, i.ItemId, i.Quantity, i.Price, (string)null);
				}
				int valueOrDefault = level.GetValueOrDefault();
				return new MarketplaceNewListing(i.HouseId, i.ItemId, i.Quantity, i.Price, Items.Grown(i.ItemId, valueOrDefault, Random.Shared.Next()));
			}).ToArray())
			select new CatalogPublishResult(r.ListingId, r.Refusal)).ToArray();
	}

	public void PublishCatalogItem(int houseId, MarketSeller seller, int itemId, int quantity, long price, int expectedEffects)
	{
		CatalogPublishResult catalogPublishResult = PublishCatalogBatch(seller, new CatalogToPublish[1]
		{
			new CatalogToPublish(houseId, itemId, quantity, price, expectedEffects)
		})[0];
		if (catalogPublishResult.Refusal != null)
		{
			throw new UnsupportedCatalogItemException(catalogPublishResult.Refusal);
		}
	}

	public void RemoveUnpricedListing(int houseId, MarketSeller seller, MarketListing listing)
	{
		world.Withdraw(Native(seller), (IReadOnlyList<int>)new int[1] { listing.Id });
	}

	public IReadOnlyList<int> RemoveListings(int houseId, MarketSeller seller, IReadOnlyList<MarketListing> listings)
	{
		return world.Withdraw(Native(seller), (IReadOnlyList<int>)listings.Select((MarketListing l) => l.Id).ToArray());
	}

	public bool CanStackCatalogItem(int itemId)
	{
		IItemWorld? obj = items;
		bool? obj2;
		if (obj == null)
		{
			obj2 = null;
		}
		else
		{
			ItemTemplate obj3 = obj.Template(itemId);
			obj2 = ((obj3 != null) ? new bool?(obj3.Stacks) : ((bool?)null));
		}
		return obj2 ?? true;
	}

	public MarketBuyResult? BuyListing(int houseId, int listingId, long price, MarketSeller buyer)
	{
		MarketplaceListing val = world.BuyForMarket(listingId, price, Native(buyer));
		if (val == null)
		{
			return null;
		}
		return new MarketBuyResult(val.Id, val.SellerAccountId, val.ItemId, val.Quantity, val.Price);
	}

	public int CraftBuybackCount(long sellerAccountId, MarketSeller buyer, DateTimeOffset since)
	{
		//IL_0006: Unknown result type (might be due to invalid IL or missing references)
		return ((IMarketplaceSystemPurchases)world).PurchaseCount(Native(buyer), 1262, sellerAccountId, "dynamic-economy:player-crafted", since);
	}

	public MarketBuyResult? BuyEquipment(int listingId, long price, MarketSeller buyer, int? quota, DateTimeOffset since)
	{
		//IL_002a: Unknown result type (might be due to invalid IL or missing references)
		//IL_001e: Unknown result type (might be due to invalid IL or missing references)
		object obj;
		if (quota.HasValue)
		{
			int valueOrDefault = quota.GetValueOrDefault();
			obj = (object)new MarketplacePurchaseQuota("dynamic-economy:player-crafted", valueOrDefault, since);
		}
		else
		{
			obj = null;
		}
		MarketplacePurchaseQuota val = (MarketplacePurchaseQuota)obj;
		MarketplaceListing val2 = ((IMarketplaceSystemPurchases)world).BuyForMarket(listingId, price, Native(buyer), val);
		if (!(val2 == (MarketplaceListing)null))
		{
			return new MarketBuyResult(val2.Id, val2.SellerAccountId, val2.ItemId, val2.Quantity, val2.Price);
		}
		return null;
	}

	public bool SendNotice(long characterId, string text)
	{
		CharacterPresence val = players.FindPresence(characterId);
		if (val == null || !val.IsInWorld)
		{
			return false;
		}
		players.SendNoticeAsync(characterId, text).GetAwaiter().GetResult();
		return true;
	}

	public IReadOnlyList<MarketHouseInfo> CatalogHouses()
	{
		return (from h in world.Houses()
			select new MarketHouseInfo(h.Id, h.MaxItemLevel, h.MaxListings, h.ItemTypes, h.Lots)).ToArray();
	}

	public MarketHouseInfo ResourceHouse()
	{
		return CatalogHouses().Single((MarketHouseInfo h) => h.Id == 1261);
	}

	public IReadOnlyList<ResourceTemplate> ResourceTemplates()
	{
		using DbConnection dbConnection = storage.OpenWorldDatabase();
		using DbCommand dbCommand = dbConnection.CreateCommand();
		dbCommand.CommandText = "SELECT Id, Type, COALESCE(json_extract(Data,'$.level'),-1), COALESCE(json_extract(Data,'$.m_flags'),-1), COALESCE(json_array_length(Data,'$.possibleEffects.Array'),-1), EXISTS(SELECT 1 FROM json_each(ItemTemplates.Data,'$.possibleEffects.Array') x JOIN ItemEffects e ON e.Rid=json_extract(x.value,'$.rid') WHERE e.EffectId IN (981,982,983)) FROM ItemTemplates WHERE json_valid(Data)";
		using DbDataReader dbDataReader = dbCommand.ExecuteReader();
		List<ResourceTemplate> list = new List<ResourceTemplate>();
		while (dbDataReader.Read())
		{
			int @int = dbDataReader.GetInt32(0);
			bool hasBoundMarker = dbDataReader.GetInt32(5) != 0 && (items == null || !items.Tradable(@int));
			list.Add(new ResourceTemplate(@int, dbDataReader.GetInt32(1), dbDataReader.GetInt32(2), dbDataReader.GetInt32(3), dbDataReader.GetInt32(4), hasBoundMarker));
		}
		return list;
	}

	public IReadOnlyList<MarketRecipe> Recipes()
	{
		if (items != null)
		{
			return (from r in items.Recipes()
				select new MarketRecipe(r.ResultId, r.Ingredients.Select((ItemRecipePart i) => new RecipePart(i.ItemId, i.Quantity)).ToArray())).ToArray();
		}
		using DbConnection dbConnection = storage.OpenWorldDatabase();
		using DbCommand dbCommand = dbConnection.CreateCommand();
		dbCommand.CommandText = "SELECT ResultId, IngredientId, Quantity FROM RecipeIngredients ORDER BY ResultId";
		using DbDataReader dbDataReader = dbCommand.ExecuteReader();
		Dictionary<int, List<RecipePart>> dictionary = new Dictionary<int, List<RecipePart>>();
		while (dbDataReader.Read())
		{
			int @int = dbDataReader.GetInt32(0);
			if (!dictionary.TryGetValue(@int, out var value))
			{
				value = (dictionary[@int] = new List<RecipePart>());
			}
			value.Add(new RecipePart(dbDataReader.GetInt32(1), dbDataReader.GetInt32(2)));
		}
		return dictionary.Select((KeyValuePair<int, List<RecipePart>> p) => new MarketRecipe(p.Key, p.Value)).ToArray();
	}

	public LotSourceEvidence LotSources()
	{
		HashSet<int> hashSet = new HashSet<int>();
		string fullPath = Path.GetFullPath(Path.Combine(Path.GetFileName(packageDirectory).Equals("mods", StringComparison.OrdinalIgnoreCase) ? packageDirectory : Path.GetDirectoryName(packageDirectory), "..", "datos"));
		string[] array = (Directory.Exists(fullPath) ? Directory.GetFiles(fullPath, "recursos_*.json") : Array.Empty<string>());
		for (int i = 0; i < array.Length; i++)
		{
			using JsonDocument jsonDocument = JsonDocument.Parse(File.ReadAllText(array[i]));
			foreach (JsonProperty item in jsonDocument.RootElement.GetProperty("recursos").EnumerateObject())
			{
				if (item.Value.TryGetProperty("objeto", out var value) && value.TryGetInt32(out var value2) && value2 > 0)
				{
					hashSet.Add(value2);
				}
			}
		}
		if (hashSet.Count == 0)
		{
			log("Lot sources: no harvest data found beside the server; harvested resources are not recognised.");
		}
		using DbConnection connection = storage.OpenWorldDatabase();
		HashSet<int> hashSet2 = Ids(connection, "SELECT DISTINCT CAST(json_extract(d.value,'$.objectId') AS INTEGER) FROM MonsterTemplates m JOIN json_each(COALESCE(json_extract(m.Data,'$.drops.Array'),json_extract(m.Data,'$.drops'),'[]')) d WHERE json_valid(m.Data) AND (COALESCE(json_extract(m.Data,'$.m_flags'),0) & 4) != 0 AND json_extract(d.value,'$.objectId') > 0 UNION SELECT DISTINCT CAST(json_extract(d.value,'$.objectId') AS INTEGER) FROM MonsterTemplates m JOIN json_each(COALESCE(json_extract(m.Data,'$.globalDrops.Array'),json_extract(m.Data,'$.globalDrops'),'[]')) d WHERE json_valid(m.Data) AND (COALESCE(json_extract(m.Data,'$.m_flags'),0) & 4) != 0 AND json_extract(d.value,'$.objectId') > 0");
		hashSet2.UnionWith(Ids(connection, "SELECT DISTINCT i.Id FROM ItemTemplates i JOIN json_each(i.Data,'$.dropMonsterIds.Array') d JOIN MonsterTemplates m ON m.Id=CAST(d.value AS INTEGER) WHERE json_valid(i.Data) AND json_valid(m.Data) AND (COALESCE(json_extract(m.Data,'$.m_flags'),0) & 4) != 0"));
		HashSet<int> exclusiveBoss = Ids(connection, "WITH sources(gid,mid) AS (\n                SELECT i.Id, CAST(d.value AS INTEGER) FROM ItemTemplates i JOIN json_each(i.Data,'$.dropMonsterIds.Array') d WHERE json_valid(i.Data)\n                UNION SELECT CAST(json_extract(d.value,'$.objectId') AS INTEGER),m.Id FROM MonsterTemplates m JOIN json_each(COALESCE(json_extract(m.Data,'$.drops.Array'),json_extract(m.Data,'$.drops'),'[]')) d WHERE json_valid(m.Data) AND json_extract(d.value,'$.objectId')>0\n                UNION SELECT CAST(json_extract(d.value,'$.objectId') AS INTEGER),m.Id FROM MonsterTemplates m JOIN json_each(COALESCE(json_extract(m.Data,'$.globalDrops.Array'),json_extract(m.Data,'$.globalDrops'),'[]')) d WHERE json_valid(m.Data) AND json_extract(d.value,'$.objectId')>0\n            ), monsters AS MATERIALIZED (SELECT m.Id, COALESCE(json_extract(m.Data,'$.m_flags'),0) flags,\n                COALESCE((SELECT MIN(CAST(json_extract(g.value,'$.level') AS INTEGER)) FROM json_each(m.Data,'$.grades.Array') g),0) minlevel FROM MonsterTemplates m WHERE json_valid(m.Data))\n            SELECT s.gid FROM sources s LEFT JOIN monsters m ON m.Id=s.mid GROUP BY s.gid\n            HAVING MIN(CASE WHEN (m.flags & 4)!=0 AND m.minlevel>=50 THEN 1 ELSE 0 END)=1");
		HashSet<int> runes = Ids(connection, "SELECT Id FROM ItemTemplates WHERE Type=78");
		HashSet<int> simpleRunes = new HashSet<int>();
		if (items != null)
		{
			IReadOnlyList<RuneInfo> source = items.Runes();
			Dictionary<int, int> basePoints = (from x in source
				group x by x.Effect).ToDictionary((IGrouping<int, RuneInfo> g) => g.Key, (IGrouping<int, RuneInfo> g) => g.Min((RuneInfo x) => x.Points));
			simpleRunes = (from x in source
				where x.Points == basePoints[x.Effect] && x.Weight < 50.0
				select x.ItemId).ToHashSet();
		}
		else
		{
			log("Lot sources: no item service, simple runes are not recognised.");
		}
		return new LotSourceEvidence(hashSet, simpleRunes, hashSet2, runes, exclusiveBoss);
	}

	private static HashSet<int> Ids(DbConnection connection, string sql)
	{
		using DbCommand dbCommand = connection.CreateCommand();
		dbCommand.CommandText = sql;
		using DbDataReader dbDataReader = dbCommand.ExecuteReader();
		HashSet<int> hashSet = new HashSet<int>();
		while (dbDataReader.Read())
		{
			if (!dbDataReader.IsDBNull(0))
			{
				hashSet.Add(dbDataReader.GetInt32(0));
			}
		}
		return hashSet;
	}
}
