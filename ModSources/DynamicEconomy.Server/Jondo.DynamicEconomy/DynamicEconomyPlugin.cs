using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading;
using Jondo.ModApi;

namespace Jondo.DynamicEconomy;

public sealed class DynamicEconomyPlugin : IPlugin, IDisposable
{
	public sealed class Config
	{
		public bool Enabled { get; set; }

		public string[] PriceExports { get; set; } = Array.Empty<string>();

		public long MaxUnitPrice { get; set; } = 1000000000L;

		public int WorkIntervalSeconds { get; set; } = 1;

		public int MaxActionsPerCycle { get; set; } = 500;

		public bool CatalogBootstrapEnabled { get; set; } = true;

		public int CatalogMaxListingsPerHouse { get; set; } = 15000;

		public int CatalogRefreshSeconds { get; set; } = 10;

		public EquipmentFamilyStock.Settings EquipmentFamilies { get; set; } = new EquipmentFamilyStock.Settings();

		public LotPolicy.Settings LotLimits { get; set; } = new LotPolicy.Settings();

		public CatalogSettings Catalog { get; set; } = CatalogSettings.Default();

		public Buyback.Settings Buyback { get; set; } = new Buyback.Settings();

		public PriceSync.Settings PriceSync { get; set; } = new PriceSync.Settings();
	}

	public sealed class State
	{
		public string SellerLogin { get; set; } = "";

		public string SellerName { get; set; } = "";

		public long SellerAccountId { get; set; }

		public long SellerCharacterId { get; set; }
	}

	private IPluginContext context;

	private Config config;

	private string statePath = "";

	private State state;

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

	private static readonly JsonSerializerOptions JsonOptions = new JsonSerializerOptions
	{
		PropertyNameCaseInsensitive = true,
		WriteIndented = true
	};

	private string? appliedJson;

	private IReadOnlyDictionary<int, string>? itemNames;

	public const string Help = ".economy status : état du marché. .economy regen : tout régénérer ; .economy regen resources runes : les hôtels cités (resources, equipment, consumables, runes, creatures, souls, cosmetics), séparés par un espace ; .economy regen 2469 8463 : les objets cités par leur numéro, séparés par un espace. .economy reload : relire les réglages du stock FM, seules les annonces non conformes sont remplacées. .economy stop : arrêter la régénération en cours. .economy prices : relever les prix maintenant (environ 20 minutes), puis tout régénérer.";

	public static readonly IReadOnlyDictionary<string, int> HouseNames = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
	{
		["resources"] = 1261,
		["equipment"] = 1262,
		["consumables"] = 1263,
		["runes"] = 1264,
		["creatures"] = 1265,
		["souls"] = 1266,
		["cosmetics"] = 1267
	};

	private readonly CancellationTokenSource stopping = new CancellationTokenSource();

	private int disposed;

	public string Id => "jondo.dynamic-economy";

	public bool TracksPlayerCrafts
	{
		get
		{
			if (!Stopping && config.Buyback.Enabled)
			{
				return config.Buyback.Equipment.Enabled;
			}
			return false;
		}
	}

	private bool Stopping => stopping.IsCancellationRequested;

	public bool IsReadySeller(long accountId, long characterId)
	{
		if (!Stopping)
		{
			MarketSeller marketSeller = Volatile.Read(in liveSeller);
			if ((object)marketSeller != null && marketSeller.AccountId == accountId)
			{
				return marketSeller.CharacterId == characterId;
			}
		}
		return false;
	}

	public long? PurchasedEquipmentCeiling(long paidPrice)
	{
		if (!TracksPlayerCrafts)
		{
			return null;
		}
		return Buyback.PaidEquipmentCeiling(paidPrice, config.Buyback.Equipment.PaidPricePercent);
	}

	public void Start(IPluginContext context)
	{
		this.context = context;
		config = ReadConfig();
		statePath = Path.Combine(context.DataDirectory, "state.json");
		state = (File.Exists(statePath) ? (JsonSerializer.Deserialize<State>(File.ReadAllText(statePath), JsonOptions) ?? throw new InvalidDataException("Invalid economy state.")) : NewState());
		if (string.IsNullOrWhiteSpace(state.SellerLogin) || string.IsNullOrWhiteSpace(state.SellerName))
		{
			throw new InvalidDataException("Invalid seller identity in state; refusing to create listings.");
		}
		if (!File.Exists(statePath))
		{
			Save();
		}
		priceSync = new PriceSync(context.DataDirectory, config.PriceSync, context.Log);
		context.WhenMarketplaceReady(Ready);
		context.RegisterChatCommand("economy", (long _, string arguments) => RouteCommand(arguments));
		context.OnMarketplacePurchase(OnPurchase);
		context.OnMarketplaceListed(OnListed);
		context.Log($"Configured: catalog={config.CatalogBootstrapEnabled}, FM stock={config.EquipmentFamilies.Enabled}, buyback={config.Buyback.Enabled}, price sync={config.PriceSync.Enabled}; seller {state.SellerName}.");
	}

	private Config ReadConfig()
	{
		return Parse(Volatile.Read(in appliedJson) ?? context.SettingsJson ?? File.ReadAllText(Path.Combine(context.PluginDirectory, "config.json")));
	}

	private static Config Parse(string json)
	{
		Config? obj = JsonSerializer.Deserialize<Config>(json, JsonOptions) ?? throw new InvalidDataException("Invalid economy configuration.");
		obj.EquipmentFamilies?.Simulator?.Resolve();
		Validate(obj);
		return obj;
	}

	public static string? Check(string json)
	{
		try
		{
			Parse(json);
			return null;
		}
		catch (Exception ex) when (((ex is JsonException || ex is InvalidDataException || ex is ArgumentException) ? 1 : 0) != 0)
		{
			return ex.Message;
		}
	}

	private EquipmentFamilyStock.Settings ReloadFamilySettings()
	{
		return ReadConfig().EquipmentFamilies;
	}

	public bool ApplySettings(string json)
	{
		Config config;
		try
		{
			config = Parse(json);
		}
		catch (Exception ex) when (((ex is JsonException || ex is InvalidDataException || ex is ArgumentException) ? 1 : 0) != 0)
		{
			context.Log("Settings not applied: " + ex.Message);
			return false;
		}
		Config config2 = this.config;
		bool num = Serialized(config.EquipmentFamilies) != Serialized(config2.EquipmentFamilies);
		bool flag = WithoutFamilies(config) != WithoutFamilies(config2);
		if (num)
		{
			if (equipmentFamilies == null)
			{
				context.Log("Settings: FM stock not ready, its changes wait for the restart.");
				return false;
			}
			Volatile.Write(ref appliedJson, json);
			context.Log("Settings: " + equipmentFamilies.RequestRegen("reload"));
		}
		if (flag)
		{
			context.Log("Settings: the changes outside the FM stock need the mod to start again (reload, or the next server start).");
			return false;
		}
		this.config = config;
		return true;
	}

	private static string Serialized(object value)
	{
		return JsonSerializer.Serialize(value, JsonOptions);
	}

	private static string WithoutFamilies(Config config)
	{
		Config? obj = JsonSerializer.Deserialize<Config>(Serialized(config), JsonOptions);
		obj.EquipmentFamilies = new EquipmentFamilyStock.Settings();
		return Serialized(obj);
	}

	public IReadOnlyList<(string Label, string Value)> StatusLines(string group, string language)
	{
		if (group == "prices")
		{
			return priceSync?.Lines(language) ?? Array.Empty<(string, string)>();
		}
		CultureInfo culture = CultureInfo.GetCultureInfo((language == "fr") ? "fr-FR" : ((language == "es") ? "es-ES" : "en-GB"));
		if (group.StartsWith("house.", StringComparison.Ordinal) && int.TryParse(group.Substring(6), out var result))
		{
			if (result != 1262)
			{
				return (new(string, string)[2]
				{
					(L("Objets", "Items", "Objetos"), (catalogBootstrap == null) ? "—" : N(catalogBootstrap.Items(result))),
					(L("Annonces", "Listings", "Anuncios"), (catalogBootstrap == null) ? "—" : N(catalogBootstrap.Listings(result)))
				});
			}
			return (new(string, string)[2]
			{
				(L("Objets", "Items", "Objetos"), (equipmentFamilies == null) ? "—" : N(equipmentFamilies.ItemCount)),
				(L("Jets en vente", "Rolls on sale", "Tiradas en venta"), (equipmentFamilies == null) ? "—" : N(equipmentFamilies.ListingCount))
			});
		}
		if (group != "general")
		{
			return Array.Empty<(string, string)>();
		}
		int[] source = new int[6] { 1261, 1263, 1264, 1265, 1266, 1267 };
		int value = (config.CatalogBootstrapEnabled ? source.Count((int h) => config.Catalog.Sells(h)) : 0) + (config.EquipmentFamilies.Enabled ? 1 : 0);
		long num = ((catalogBootstrap == null) ? 0 : ((IEnumerable<int>)source).Sum((Func<int, long>)((int h) => catalogBootstrap.Listings(h))));
		ExternalFmSimulator.Settings simulator = config.EquipmentFamilies.Simulator;
		return (new(string, string)[8]
		{
			(L("Hôtels de vente gérés", "Marketplaces managed", "Mercadillos gestionados"), $"{value} / 7"),
			(L("Annonces", "Listings", "Anuncios"), N(num + (equipmentFamilies?.ListingCount ?? 0))),
			(L("Équipements", "Equipment", "Equipamiento"), (equipmentFamilies == null) ? "—" : N(equipmentFamilies.ListingCount)),
			(L("Prix de référence", "Reference prices", "Precios de referencia"), (catalogBootstrap == null) ? "—" : N(catalogBootstrap.ReferencePrices.Count)),
			(L("Vendeur du marché", "Market seller", "Vendedor del mercado"), state.SellerName),
			(L("Derniers prix", "Latest prices", "Últimos precios"), priceSync?.Status ?? "—"),
			(L("Simulateur FM", "Smithmagic simulator", "Simulador de forjamagia"), (simulator == null) ? "—" : $"{simulator.Version} · {L("profils actifs", "active profiles", "perfiles activos")} {simulator.Profiles.Length - 1 + simulator.CustomProfiles.Length}"),
			(L("Dernier cycle", "Last cycle", "Último ciclo"), catalogBootstrap?.Status ?? "—")
		});
		string L(string fr, string en, string es)
		{
			if (!(language == "fr"))
			{
				if (!(language == "es"))
				{
					return en;
				}
				return es;
			}
			return fr;
		}
		string N(long n)
		{
			return n.ToString("N0", culture);
		}
	}

	public string? Label(string kind, string value)
	{
		if (kind == "profileItems")
		{
			if (equipmentFamilies != null)
			{
				return equipmentFamilies.ProfileItems(value).ToString("N0", CultureInfo.GetCultureInfo("fr-FR"));
			}
			return null;
		}
		if (kind != "items" || !int.TryParse(value, out var result))
		{
			return null;
		}
		if (itemNames == null)
		{
			itemNames = ReadItemNames(Path.Combine(context.DataDirectory, "prices", "extracts"));
		}
		if (!itemNames.TryGetValue(result, out string value2))
		{
			return null;
		}
		return value2;
	}

	private static IReadOnlyDictionary<int, string> ReadItemNames(string folder)
	{
		Dictionary<int, string> dictionary = new Dictionary<int, string>();
		if (!Directory.Exists(folder))
		{
			return dictionary;
		}
		foreach (string item in Directory.EnumerateFiles(folder, "*.json"))
		{
			try
			{
				using JsonDocument jsonDocument = JsonDocument.Parse(File.ReadAllText(item));
				JsonElement value;
				JsonElement jsonElement = ((jsonDocument.RootElement.ValueKind == JsonValueKind.Array) ? jsonDocument.RootElement : (jsonDocument.RootElement.TryGetProperty("rows", out value) ? value : default(JsonElement)));
				if (jsonElement.ValueKind != JsonValueKind.Array)
				{
					continue;
				}
				foreach (JsonElement item2 in jsonElement.EnumerateArray())
				{
					if (item2.TryGetProperty("gid", out var value2) && value2.TryGetInt32(out var value3) && item2.TryGetProperty("name", out var value4))
					{
						string text = value4.GetString();
						if (text != null && text.Length > 0)
						{
							dictionary.TryAdd(value3, text);
						}
					}
				}
			}
			catch (Exception ex) when (((ex is JsonException || ex is IOException) ? 1 : 0) != 0)
			{
			}
		}
		return dictionary;
	}

	public string? RunAction(string action)
	{
		if (!(action == "prices.update"))
		{
			if (action == "regen.all")
			{
				return RouteCommand("regen");
			}
			return null;
		}
		return RouteCommand("prices");
	}

	private string RouteCommand(string arguments)
	{
		string[] array = arguments.Split(' ', StringSplitOptions.RemoveEmptyEntries);
		string text = ((array.Length == 0) ? "help" : array[0].ToLowerInvariant());
		string[] array2 = array.Skip(1).ToArray();
		switch (text)
		{
		case "status":
			return Equipment("status") + " " + catalogBootstrap?.Status + " " + (buyback?.Status ?? "Rachat désactivé.") + " " + priceSync?.Status;
		case "prices":
			if (array2.Length != 0)
			{
				return "Usage : .economy prices (relève les prix maintenant). État : .economy status.";
			}
			if (priceSync == null || !priceSync.Start(PricesUpdated))
			{
				return "Un relevé des prix est déjà en cours.";
			}
			return "Relevé des prix lancé en arrière-plan (environ 20 minutes pour 12 serveurs). Tout sera régénéré à la fin. Suivi : .economy status.";
		case "reload":
			if (array2.Length != 0)
			{
				return "Usage : .economy reload";
			}
			return Equipment("reload");
		case "stop":
			if (array2.Length != 0)
			{
				return "Usage : .economy stop";
			}
			return Equipment("stop");
		case "regen":
		{
			if (array2.Length == 0)
			{
				return (Equipment("all") + " " + Catalog(Array.Empty<int>())).Trim();
			}
			if (array2.All((string w) => int.TryParse(w, out var result) && result > 0))
			{
				int[] array3 = array2.Select(int.Parse).Distinct().ToArray();
				int[] array4 = array3.Where((int g) => catalogBootstrap?.Sells(g) ?? false).ToArray();
				int[] array5 = array3.Where((int g) => equipmentFamilies?.Sells(g) ?? false).ToArray();
				int[] array6 = array3.Except(array4).Except(array5).ToArray();
				List<string> list = new List<string>();
				if (array4.Length != 0)
				{
					list.Add(catalogBootstrap.RequestItems(array4));
				}
				if (array5.Length != 0)
				{
					list.Add(Equipment(string.Join(' ', array5)));
				}
				if (array6.Length != 0)
				{
					list.Add("Objets que le marché ne vend pas : " + string.Join(' ', array6) + ".");
				}
				return string.Join(" ", list);
			}
			if (array2.All((string w) => HouseNames.ContainsKey(w)))
			{
				int[] array7 = array2.Select((string w) => HouseNames[w]).Distinct().ToArray();
				int[] array8 = array7.Where((int h) => h != 1262).ToArray();
				string text2 = ((array8.Length != 0) ? Catalog(array8) : "");
				if (!array7.Contains(1262))
				{
					return text2;
				}
				return (Equipment("all") + " " + text2).Trim();
			}
			return "Usage : .economy regen [hôtels | numéros d'objets]. Hôtels : " + string.Join(", ", HouseNames.Keys) + ".";
		}
		default:
			return ".economy status : état du marché. .economy regen : tout régénérer ; .economy regen resources runes : les hôtels cités (resources, equipment, consumables, runes, creatures, souls, cosmetics), séparés par un espace ; .economy regen 2469 8463 : les objets cités par leur numéro, séparés par un espace. .economy reload : relire les réglages du stock FM, seules les annonces non conformes sont remplacées. .economy stop : arrêter la régénération en cours. .economy prices : relever les prix maintenant (environ 20 minutes), puis tout régénérer.";
		}
		string Catalog(IReadOnlyCollection<int> houses)
		{
			return catalogBootstrap?.RequestRegen(houses) ?? "Hôtels à lots désactivés.";
		}
		string Equipment(string args)
		{
			return equipmentFamilies?.RequestRegen(args) ?? "Hôtel des équipements pas encore prêt ou désactivé.";
		}
	}

	private void PricesUpdated(bool ok)
	{
		if (ok)
		{
			Volatile.Write(ref rebuildRequested, 1);
			Wake();
		}
	}

	private void OnPurchase(MarketPurchase purchase)
	{
		if (Stopping || state.SellerAccountId == 0L || purchase.SellerAccountId != state.SellerAccountId)
		{
			return;
		}
		if (purchase.HouseId == 1262)
		{
			equipmentFamilies?.RequestRestock();
			Wake();
			return;
		}
		CatalogBootstrap catalog = catalogBootstrap;
		if (catalog == null)
		{
			return;
		}
		ThreadPool.QueueUserWorkItem(delegate
		{
			if (!Stopping)
			{
				bool flag = false;
				try
				{
					flag = catalog.RestockNow(purchase.HouseId, purchase.ItemId, purchase.Quantity, purchase.Price);
				}
				catch (Exception ex)
				{
					context.Log("Catalog restock failed: " + ex.GetBaseException().Message);
				}
				if (!flag)
				{
					catalog.RequestRestock();
					Wake();
				}
			}
		});
	}

	private void OnListed(MarketListed listed)
	{
		if (!Stopping)
		{
			Buyback buyback = this.buyback;
			if (buyback != null && buyback.Accepts(listed))
			{
				buyback.Enqueue(listed);
				Wake();
			}
		}
	}

	private void Wake()
	{
		IMarketplace market = liveMarket;
		MarketSeller seller = liveSeller;
		if (market != null && !(seller == null) && !Stopping)
		{
			ThreadPool.QueueUserWorkItem(delegate
			{
				Tick(market, seller);
			});
		}
	}

	private static void Validate(Config c)
	{
		int workIntervalSeconds = c.WorkIntervalSeconds;
		bool flag = ((workIntervalSeconds < 1 || workIntervalSeconds > 60) ? true : false);
		bool flag2 = flag;
		if (!flag2)
		{
			int maxActionsPerCycle = c.MaxActionsPerCycle;
			bool flag3 = ((maxActionsPerCycle < 1 || maxActionsPerCycle > 500) ? true : false);
			flag2 = flag3;
		}
		bool flag4 = flag2;
		if (!flag4)
		{
			int maxActionsPerCycle = c.CatalogMaxListingsPerHouse;
			bool flag3 = ((maxActionsPerCycle < 1 || maxActionsPerCycle > 100000) ? true : false);
			flag4 = flag3;
		}
		bool flag5 = flag4;
		if (!flag5)
		{
			int maxActionsPerCycle = c.CatalogRefreshSeconds;
			bool flag3 = ((maxActionsPerCycle < 1 || maxActionsPerCycle > 86400) ? true : false);
			flag5 = flag3;
		}
		bool flag6 = flag5;
		if (!flag6)
		{
			long maxUnitPrice = c.MaxUnitPrice;
			bool flag3 = ((maxUnitPrice < 1 || maxUnitPrice > 1000000000) ? true : false);
			flag6 = flag3;
		}
		if (flag6)
		{
			throw new InvalidDataException("Invalid economy settings: work interval, actions per cycle, catalog limits or maximum unit price.");
		}
		if (c.PriceExports != null && !c.PriceExports.Any(string.IsNullOrWhiteSpace))
		{
			if (c.PriceExports.Length == 0)
			{
				PriceSync.Settings settings = c.PriceSync;
				if (settings == null || !settings.Enabled)
				{
					goto IL_0114;
				}
			}
			(c.PriceSync ?? throw new InvalidDataException("Price sync settings missing.")).Validate();
			if (c.EquipmentFamilies == null || (c.EquipmentFamilies.Enabled && c.EquipmentFamilies.Simulator == null))
			{
				throw new InvalidDataException("The FM stock requires its simulator section.");
			}
			(c.Buyback ?? throw new InvalidDataException("Buyback settings missing.")).Validate();
			(c.Catalog ?? throw new InvalidDataException("Catalog settings missing.")).Validate();
			return;
		}
		goto IL_0114;
		IL_0114:
		throw new InvalidDataException("Prices require price exports or the price sync.");
	}

	private static State NewState()
	{
		byte[] bytes = RandomNumberGenerator.GetBytes(10);
		string text = string.Concat(from x in bytes.Take(6)
			select (char)(97 + x % 26));
		return new State
		{
			SellerLogin = "economy_" + Convert.ToHexString(bytes).ToLowerInvariant(),
			SellerName = "Econome" + text
		};
	}

	private void Ready(IMarketplace market)
	{
		if (Stopping)
		{
			return;
		}
		try
		{
			MarketSeller seller = market.EnsureSeller(state.SellerLogin, state.SellerName);
			if (state.SellerAccountId != 0L && (state.SellerAccountId != seller.AccountId || state.SellerCharacterId != seller.CharacterId))
			{
				throw new InvalidDataException("Seller identity differs from persisted state.");
			}
			state.SellerAccountId = seller.AccountId;
			state.SellerCharacterId = seller.CharacterId;
			Save();
			context.Log($"Seller ready: character {seller.CharacterId}, account {seller.AccountId}.");
			liveMarket = market;
			Volatile.Write(ref liveSeller, seller);
			PriceSync priceSync = this.priceSync;
			if (priceSync != null && !priceSync.HasReference && config.PriceExports.Length == 0)
			{
				context.Log("No price reference yet: first price sync started; the market opens when it ends.");
				this.priceSync.Start(PricesUpdated);
			}
			else
			{
				Build(market, seller);
			}
			TimeSpan period = TimeSpan.FromSeconds(config.WorkIntervalSeconds);
			if (!Stopping)
			{
				timer = new Timer(delegate
				{
					Tick(market, seller);
				}, null, TimeSpan.Zero, period);
			}
		}
		catch (Exception ex)
		{
			context.Log("Economy startup failed: " + ex);
		}
	}

	private void Build(IMarketplace market, MarketSeller seller)
	{
		PriceSync priceSync = this.priceSync;
		PriceReference priceReference = ((priceSync == null || !priceSync.HasReference) ? PriceReference.Load(config.PriceExports.Select(delegate(string path)
		{
			if (Path.IsPathRooted(path))
			{
				return path;
			}
			string text = Path.Combine(context.PluginDirectory, path);
			return (!File.Exists(text)) ? Path.Combine(context.DataDirectory, path) : text;
		}).ToArray(), Path.Combine(context.DataDirectory, "price-cache.json")) : PriceReference.FromStore(this.priceSync.StorePath));
		context.Log($"Price reference: {priceReference.Count} GIDs; cache={priceReference.CacheHit}.");
		foreach (string source in priceReference.Sources)
		{
			context.Log("Price source: " + source);
		}
		IReadOnlyList<MarketRecipe> readOnlyList = ((market as IRecipeCatalog) ?? throw new InvalidOperationException("The server adapter does not provide its recipe catalogue.")).Recipes();
		pricing = new PricingCache(Path.Combine(context.DataDirectory, "craft-cost-cache.json"), priceReference, readOnlyList);
		context.Log($"Craft cache: hit={pricing.CacheHit}, fingerprint={pricing.Fingerprint}.");
		pricing.Save();
		if (config.EquipmentFamilies.Enabled)
		{
			if (!(market is ICalibratedEquipmentMarket native) || !(market is IEquipmentMarket market2))
			{
				throw new InvalidOperationException("FM stock capabilities unavailable.");
			}
			try
			{
				equipmentFamilies = new EquipmentFamilyStock(context.DataDirectory, config.EquipmentFamilies, native, market2, seller, priceReference, readOnlyList, context.Log, ReloadFamilySettings, context.PluginDirectory);
				equipmentFamilies.PageExtra = () => catalogBootstrap?.RenderSection() ?? "";
				equipmentFamilies.BatchReady = Wake;
			}
			catch (Exception ex)
			{
				context.Log("FM simulator disabled: " + ex.GetBaseException().Message);
			}
		}
		LotSourceEvidence lotSourceEvidence = ((market is ILotSourceCatalog lotSourceCatalog) ? lotSourceCatalog.LotSources() : new LotSourceEvidence(new HashSet<int>(), new HashSet<int>(), new HashSet<int>()));
		LotPolicy lotPolicy = new LotPolicy(config.LotLimits, lotSourceEvidence, readOnlyList);
		context.Log($"Lot sources: harvest={lotSourceEvidence.Harvested.Count}, simple_runes={lotSourceEvidence.SimpleRunes.Count}, boss_drops={lotSourceEvidence.BossDrops.Count}.");
		if (config.CatalogBootstrapEnabled)
		{
			if (!(market is ICompleteCatalogNative native2) || !(market is IResourceBootstrapNative templatesNative))
			{
				throw new InvalidOperationException("Complete catalog capabilities unavailable.");
			}
			catalogBootstrap = new CatalogBootstrap(context.DataDirectory, native2, templatesNative, seller, priceReference, pricing, config.MaxUnitPrice, config.CatalogMaxListingsPerHouse, config.CatalogRefreshSeconds, context.Log, config.Catalog, lotPolicy, config.EquipmentFamilies.Enabled && (config.EquipmentFamilies.Simulator?.AllItems ?? false));
			context.SetMarketReferencePrices(catalogBootstrap.ReferencePrices);
		}
		if (!config.Buyback.Enabled || (catalogBootstrap == null && !config.Buyback.Equipment.Enabled))
		{
			return;
		}
		HashSet<int> craftable;
		PricingCache costs;
		if (market is IMarketplaceBuyer buyer)
		{
			craftable = readOnlyList.Select((MarketRecipe r) => r.ResultId).ToHashSet();
			costs = pricing;
			if (buyback != null)
			{
				buyback.Reprice(Offer, Ingredients, Craft);
				return;
			}
			buyback = new Buyback(context.DataDirectory, config.Buyback, seller, buyer, market as IPlayerNotices, Offer, Ingredients, context.Log, null, Craft);
			context.Log($"Buyback ready: houses={string.Join(',', buyback.Houses.Order())}, delay={(config.Buyback.Instant ? $"instant+{config.Buyback.SafetySeconds}" : $"{config.Buyback.MinDelaySeconds}-{config.Buyback.MaxDelaySeconds}")}s, startup_scan={config.Buyback.ScanOnStartup}, pending={buyback.Pending}, notices={market is IPlayerNotices}.");
		}
		else
		{
			context.Log("Buyback disabled: the host offers no system purchase.");
		}
		long? Craft(int gid)
		{
			return equipmentFamilies?.CraftOfferPrice(gid);
		}
		decimal? Ingredients(int gid)
		{
			if (!craftable.Contains(gid))
			{
				return null;
			}
			return costs.Calculate(gid).Cost;
		}
		long? Offer(int house, int gid, int quantity)
		{
			return catalogBootstrap?.OfferPrice(house, gid, quantity);
		}
	}

	private void Tick(IMarketplace market, MarketSeller seller)
	{
		if (Stopping)
		{
			return;
		}
		if (Interlocked.Exchange(ref running, 1) != 0)
		{
			Volatile.Write(ref again, 1);
			return;
		}
		try
		{
			long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
			if (priceSync != null && priceSync.Due(now))
			{
				priceSync.Start(PricesUpdated);
			}
			if (Volatile.Read(in rebuildRequested) == 1)
			{
				EquipmentFamilyStock equipmentFamilyStock = equipmentFamilies;
				if (equipmentFamilyStock == null || !equipmentFamilyStock.Busy)
				{
					Volatile.Write(ref rebuildRequested, 0);
					context.Log("Prices updated: rebuilding the market and regenerating everything.");
					Build(market, seller);
					catalogBootstrap?.RequestRegen(Array.Empty<int>());
					equipmentFamilies?.RequestRegen("all");
				}
			}
			equipmentFamilies?.Step(now);
			if (buyback != null)
			{
				if (!buybackScanned && buyback.ScanOnStartup && market is IMarketplaceSnapshot marketplaceSnapshot)
				{
					buyback.Scan(marketplaceSnapshot.SnapshotListings(buyback.Houses.ToArray()), now);
				}
				buybackScanned = true;
				buyback.Step(now);
			}
			catalogBootstrap?.Step(config.MaxActionsPerCycle);
		}
		catch (Exception ex)
		{
			context.Log("Economy step failed; retry pending: " + ex);
		}
		finally
		{
			Volatile.Write(ref running, 0);
			if (Interlocked.Exchange(ref again, 0) == 1)
			{
				Wake();
			}
		}
	}

	private void Save()
	{
		string text = statePath + ".tmp";
		File.WriteAllText(text, JsonSerializer.Serialize(state, JsonOptions));
		File.Move(text, statePath, overwrite: true);
	}

	public void Dispose()
	{
		if (Interlocked.Exchange(ref disposed, 1) == 1)
		{
			return;
		}
		stopping.Cancel();
		TimeSpan timeout = TimeSpan.FromSeconds(30L);
		bool flag = true;
		if (timer != null)
		{
			using ManualResetEvent manualResetEvent = new ManualResetEvent(initialState: false);
			if (timer.Dispose(manualResetEvent))
			{
				flag &= manualResetEvent.WaitOne(timeout);
			}
		}
		flag &= SpinWait.SpinUntil(() => Volatile.Read(in running) == 0, timeout);
		flag &= priceSync?.Stop(TimeSpan.FromSeconds(15L)) ?? true;
		flag &= equipmentFamilies?.Stop(TimeSpan.FromSeconds(15L)) ?? true;
		context?.Log(flag ? "Stopped cleanly." : "Stop timed out: some background work was still running.");
	}
}
