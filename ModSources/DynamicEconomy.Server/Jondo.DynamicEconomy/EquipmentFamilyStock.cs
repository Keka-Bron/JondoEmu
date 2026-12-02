using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Jondo.ModApi;

namespace Jondo.DynamicEconomy;

public sealed class EquipmentFamilyStock
{
	public sealed class Settings
	{
		public bool Enabled { get; set; }

		public bool Publish { get; set; }

		public bool Renew { get; set; } = true;

		public int RefreshSeconds { get; set; } = 300;

		public int MaxAddsPerCycle { get; set; } = 2;

		public int MaxTotalListings { get; set; } = 100;

		public ExternalFmSimulator.Settings? Simulator { get; set; }
	}

	public sealed class ListingTrace
	{
		public int Seed { get; set; }

		public string Mode { get; set; } = "";

		public string? Profile { get; set; }

		public string? Stat { get; set; }

		public decimal? Bonus { get; set; }

		public string Engine { get; set; } = "";

		public string Classes { get; set; } = "";

		public decimal? Quality { get; set; }

		public long CreatedUnix { get; set; }

		public string? Stat2 { get; set; }

		public string? Mode2 { get; set; }

		public int? Bonus2 { get; set; }

		public int? MissingPoints { get; set; }

		public bool Perfect { get; set; }

		public string? Signature { get; set; }

		public bool Hunting { get; set; }

		public string? Rare { get; set; }

		public int? Element { get; set; }
	}

	private sealed class State
	{
		public int Version { get; set; } = 1;

		public Dictionary<int, string> Listings { get; set; } = new Dictionary<int, string>();

		public Dictionary<int, ListingTrace> Traces { get; set; } = new Dictionary<int, ListingTrace>();

		public List<int> Regen { get; set; } = new List<int>();
	}

	private sealed record SimulatorEntry(int Gid, long Craft, int Level, int Type, SimulatorTemplate Template, ExternalFmSimulator.Request? Request, string[] Profiles, Dictionary<int, int> Maluses, string Natural, bool Restricted = false, int[]? Elements = null)
	{
		public int[] WeaponElements => Elements ?? Array.Empty<int>();
	}

	private sealed record RegenRequest(string Scope, HashSet<int> Gids, Settings? Policy);

	private sealed record Slot(int Gid, bool Natural, string Profile, string Objective);

	private sealed record Answer(ExternalFmSimulator.Result Result, string Objective, int? Element);

	private sealed class CapSelection
	{
		private readonly Dictionary<string, HashSet<(int Gid, string Profile)>> chosen = new Dictionary<string, HashSet<(int, string)>>();

		public void Choose(string key, IEnumerable<(int Gid, string Profile)> candidates, int room)
		{
			(int, string)[] array = candidates.ToArray();
			RandomNumberGenerator.Shuffle(array.AsSpan());
			chosen[key] = array.Take(Math.Max(0, room)).ToHashSet();
		}

		public bool Allows(ExternalFmSimulator.Objective o, int gid, string profile)
		{
			if (chosen.TryGetValue(o.Key, out HashSet<(int, string)> value))
			{
				return value.Contains((gid, profile));
			}
			return true;
		}
	}

	private readonly Settings settings;

	private readonly ICalibratedEquipmentMarket native;

	private readonly IEquipmentMarket market;

	private readonly MarketSeller seller;

	private readonly PriceReference reference;

	private readonly IReadOnlyList<MarketRecipe> recipes;

	private readonly Action<string> log;

	private readonly string statePath;

	private readonly State state;

	private long nextRun;

	private bool ran;

	private readonly Dictionary<string, long> unavailableUntil = new Dictionary<string, long>();

	private readonly ExternalFmSimulator simulator;

	private RegenRequest? pendingRegen;

	private readonly Func<Settings>? policyLoader;

	private Dictionary<int, ResourceTemplate> eligibleTemplates = new Dictionary<int, ResourceTemplate>();

	private CraftCost? craftCost;

	private volatile string status = "Stock FM en cours de démarrage.";

	private string lastReload = "configuration du démarrage";

	private static readonly string[] StructuralRefusals = new string[7] { "OVER_EXO_INCOMPATIBLE_AVEC_FICHE", "OBJECTIF_HORS_NIVEAU", "AUCUNE_RESISTANCE_ADMISSIBLE", "OVER_MALUS_NON_ARBITRE", "AUCUN_BONUS_VITALITE_ADMISSIBLE", "SECOND_EXTRA_IMPOSSIBLE", "SOURCE_PUITS_VITALITE_NON_MODELISEE" };

	private readonly Dictionary<string, Slot?> slotCache = new Dictionary<string, Slot>();

	private readonly ISimulatorEquipmentTemplates simulatorSource;

	private readonly Dictionary<int, SimulatorEntry> simulatorEntries = new Dictionary<int, SimulatorEntry>();

	private Dictionary<int, long> craftOffers = new Dictionary<int, long>();

	private HashSet<int> soldGids = new HashSet<int>();

	private int simulatorBatchLimit;

	private Task<Answer[]>? simulatorBatch;

	private volatile int simulatorRequests;

	private volatile int simulatorWorkers = 1;

	private double simulatorMilliseconds;

	private static readonly ExternalFmSimulator.Objective FillObjective = new ExternalFmSimulator.Objective
	{
		Mode = "Normal",
		Count = 0,
		Status = "minimum FM"
	};

	private readonly Dictionary<int, int> assuredCache = new Dictionary<int, int>();

	private readonly CancellationTokenSource stopping = new CancellationTokenSource();

	private int restockRequested;

	private long pageWritten = -1000000L;

	private HashSet<int>? startupPurge;

	private const int SeedAttempts = 5;

	private readonly Dictionary<string, int> seedFailures = new Dictionary<string, int>();

	private SettingsPage.Diagnostics diagnostics = new SettingsPage.Diagnostics();

	private bool pageDirty = true;

	public int ItemCount => Volatile.Read(in soldGids).Count;

	public int ListingCount => state.Listings.Count;

	public Action? BatchReady { get; set; }

	public bool Busy
	{
		get
		{
			Task<Answer[]> task = simulatorBatch;
			if (task != null)
			{
				return !task.IsCompleted;
			}
			return false;
		}
	}

	public Func<string>? PageExtra { get; set; }

	public int ProfileItems(string profile)
	{
		return simulatorEntries.Values.Count((SimulatorEntry e) => e.Profiles.Contains(profile));
	}

	public bool Sells(int gid)
	{
		return Volatile.Read(in soldGids).Contains(gid);
	}

	public long? CraftOfferPrice(int gid)
	{
		if (!craftOffers.TryGetValue(gid, out var value))
		{
			return null;
		}
		return value;
	}

	public EquipmentFamilyStock(string directory, Settings settings, ICalibratedEquipmentMarket native, IEquipmentMarket market, MarketSeller seller, PriceReference reference, IReadOnlyList<MarketRecipe> recipes, Action<string> log, Func<Settings>? policyLoader = null, string? packageDirectory = null)
	{
		this.policyLoader = policyLoader;
		bool flag = settings.RefreshSeconds < 1;
		if (!flag)
		{
			int maxAddsPerCycle = settings.MaxAddsPerCycle;
			flag = ((maxAddsPerCycle < 1 || maxAddsPerCycle > 100000) ? true : false);
		}
		bool flag2 = flag;
		if (!flag2)
		{
			int maxAddsPerCycle = settings.MaxTotalListings;
			flag2 = ((maxAddsPerCycle < 1 || maxAddsPerCycle > 100000) ? true : false);
		}
		if (flag2)
		{
			throw new InvalidDataException("Invalid FM stock settings.");
		}
		if (settings.Simulator == null)
		{
			throw new InvalidDataException("The FM stock requires its simulator section.");
		}
		this.settings = settings;
		this.native = native;
		this.market = market;
		this.seller = seller;
		this.reference = reference;
		this.recipes = recipes;
		this.log = log;
		statePath = Path.Combine(directory, "equipment-family-state.json");
		this.state = (File.Exists(statePath) ? (JsonSerializer.Deserialize<State>(File.ReadAllText(statePath)) ?? throw new InvalidDataException("Invalid FM stock state.")) : new State());
		if (this.state.Version != 1 || this.state.Listings == null)
		{
			throw new InvalidDataException("Invalid FM stock state.");
		}
		State state = this.state;
		if (state.Traces == null)
		{
			Dictionary<int, ListingTrace> dictionary = (state.Traces = new Dictionary<int, ListingTrace>());
		}
		state = this.state;
		if (state.Regen == null)
		{
			List<int> list = (state.Regen = new List<int>());
		}
		if (!(native is ISimulatorEquipmentTemplates simulatorEquipmentTemplates) || !(native is IResourceBootstrapNative resourceBootstrapNative) || !(native is ICompleteCatalogNative completeCatalogNative))
		{
			throw new InvalidOperationException("Native simulator catalogue unavailable.");
		}
		MarketHouseInfo house = completeCatalogNative.CatalogHouses().Single((MarketHouseInfo h) => h.Id == 1262 && h.Lots.Contains(1));
		simulatorSource = simulatorEquipmentTemplates;
		simulator = new ExternalFmSimulator(settings.Simulator, packageDirectory ?? directory);
		simulatorBatchLimit = settings.MaxAddsPerCycle;
		craftCost = new CraftCost(reference, recipes);
		eligibleTemplates = (from t in resourceBootstrapNative.ResourceTemplates()
			where t.Level > 0 && t.Flags >= 0 && (t.Flags & 0x404) == 1028 && !t.HasBoundMarker && t.EffectsCount >= 0 && house.Types.Contains(t.Type) && (house.MaxItemLevel <= 0 || t.Level <= house.MaxItemLevel)
			select t).ToDictionary((ResourceTemplate t) => t.Id);
		log($"FM kit verified: {simulator.KitIdentity}; effect classes {simulator.Classes.Version} sha={simulator.Classes.Fingerprint}.");
		BuildSimulatorEntries();
	}

	private void BuildSimulatorEntries()
	{
		ExternalFmSimulator.Settings settings = this.settings.Simulator;
		simulatorEntries.Clear();
		slotCache.Clear();
		int num = 0;
		int num2 = 0;
		int num3 = 0;
		int num4 = 0;
		IReadOnlySet<int> noFmTypes = ExternalFmSimulator.NoFmTypes;
		HashSet<int> hashSet = settings.Objectives.Where((ExternalFmSimulator.Objective o) => o.Count > 0).SelectMany((ExternalFmSimulator.Objective o) => o.IncludeGids).ToHashSet();
		int[] array = (settings.AllItems ? eligibleTemplates.Keys.Order().ToArray() : settings.ItemIds);
		foreach (int num6 in array)
		{
			try
			{
				if (!eligibleTemplates.TryGetValue(num6, out ResourceTemplate value))
				{
					throw new InvalidDataException("Item not tradeable in the equipment market.");
				}
				CostResult costResult = craftCost.Calculate(num6);
				if (!(costResult.Cost > (decimal?)0m))
				{
					goto IL_013e;
				}
				decimal? cost = costResult.Cost;
				decimal num7 = long.MaxValue;
				if ((cost.GetValueOrDefault() > num7) & cost.HasValue)
				{
					goto IL_013e;
				}
				SimulatorTemplate simulatorTemplate = simulatorSource.GetSimulatorTemplate(num6);
				ExternalFmSimulator.Request request = null;
				bool flag = value.Level < settings.MinFmLevel && hashSet.Contains(num6);
				if (noFmTypes.Contains(value.Type))
				{
					num2++;
				}
				else if (value.Level < settings.MinFmLevel && !flag)
				{
					num3++;
				}
				else
				{
					try
					{
						request = ExternalFmSimulator.CreateRequest(simulatorTemplate, 0, simulator.Classes);
					}
					catch (InvalidDataException ex) when (settings.AllItems)
					{
						num4++;
						log($"FM simulator craft only gid={num6}: {ex.Message}");
					}
				}
				if (!(request == null) || settings.AllItems)
				{
					string[] array2 = ((request == null) ? Array.Empty<string>() : simulator.ApplicableProfiles(request.Item));
					if (settings.PerfectRolls && array2.Length > 1)
					{
						array2 = ((!array2.Contains("Standard")) ? array2.Take(1).ToArray() : new string[1] { "Standard" });
					}
					int[] array3 = ((request != null && native is IEquipmentFinishing equipmentFinishing && equipmentFinishing.HasNeutralDamage(num6)) ? WeaponElements.Of(request.Item.Stats.Select((ExternalFmSimulator.Stat s) => s.Key)) : null);
					simulatorEntries.Add(num6, new SimulatorEntry(num6, (long)decimal.Ceiling(costResult.Cost.Value), value.Level, value.Type, simulatorTemplate, request, array2, ExternalFmSimulator.MinimizedMaluses(simulatorTemplate), FamilyKey(num6, "Simulateur Naturel"), flag && request != null, (array3 != null && array3.Length > 1) ? array3 : null));
				}
				goto end_IL_00bd;
				IL_013e:
				num++;
				end_IL_00bd:;
			}
			catch (Exception ex2)
			{
				log($"FM simulator skipped GID {num6}: {ex2.GetBaseException().Message}");
			}
		}
		int num8 = simulatorEntries.Values.Count((SimulatorEntry e) => e.Request != null);
		long num9 = TargetTotal();
		string value2 = string.Join(',', from o in settings.Objectives
			where o.Count > 0
			select $"{o.Key}x{o.Count}[{o.MinLevel}-{o.MaxLevel}{((o.ItemTypes.Length != 0) ? (" types " + string.Join('/', o.ItemTypes)) : "")}{((o.IncludeGids.Length != 0) ? (" +gids " + string.Join('/', o.IncludeGids)) : "")}{((o.MaxListings > 0) ? (" max " + o.MaxListings) : "")}]");
		log($"FM simulator {settings.Version}: catalogue={eligibleTemplates.Count}, FM={num8}, craft_only={simulatorEntries.Count - num8} (no_fm_type={num2}, below_level={num3}, unsupported={num4}), missing_price={num}, publish={this.settings.Publish}.");
		log($"FM weapon elements: weapons={simulatorEntries.Values.Count((SimulatorEntry e) => e.WeaponElements.Length > 1)}, versions={simulatorEntries.Values.Sum((SimulatorEntry e) => e.WeaponElements.Length)}, potion={85}%; rare rolls from level {settings.Pricing.QualityMinLevel}: perfect={settings.Tuning.PerfectChance:P1}, near_perfect={settings.Tuning.NearPerfectChance:P1}; rules={((simulator.KitRules() == null) ? "kit" : "server")}.");
		log($"FM stock policy: craft={settings.CraftStock}/GID, min_fm_per_item={settings.MinFmListingsPerItem}, perfect={settings.PerfectRolls}, profiles={string.Join(',', settings.Profiles.Select((string p) => $"{p}:{simulatorEntries.Values.Count((SimulatorEntry e) => e.Profiles.Contains(p))}"))}, objectives={value2}, target={num9}, cap={this.settings.MaxTotalListings}, max_age_hours={settings.MaxListingAgeHours}.");
		if (num9 > this.settings.MaxTotalListings)
		{
			log($"FM stock policy warning: target {num9} exceeds maxTotalListings {this.settings.MaxTotalListings}; some GIDs will stay below target.");
		}
		Volatile.Write(ref soldGids, simulatorEntries.Keys.ToHashSet());
	}

	private ExternalFmSimulator.Objective[] ActiveObjectives()
	{
		ExternalFmSimulator.Settings settings = this.settings.Simulator;
		ExternalFmSimulator.Objective[] array = settings.Objectives.Where((ExternalFmSimulator.Objective o) => o.Count > 0).ToArray();
		if (settings.PerfectRolls || settings.MinFmListingsPerItem <= 0 || !array.All((ExternalFmSimulator.Objective o) => o.Key != FillObjective.Key))
		{
			return array;
		}
		return array.Append(FillObjective).ToArray();
	}

	private int CountFor(ExternalFmSimulator.Objective o, SimulatorEntry entry, string profile, long now)
	{
		if (o != FillObjective)
		{
			return o.Count;
		}
		int num = FillCount(entry, profile, now);
		if (entry.WeaponElements.Length > 1 && entry.Request != null && Applies(FillObjective, entry, profile) && unavailableUntil.GetValueOrDefault($"{entry.Gid}|{profile}|{FillObjective.Key}") <= now)
		{
			num = Math.Max(num, entry.WeaponElements.Length - ProfileAssured(entry, profile, now));
		}
		return num;
	}

	private int ProfileAssured(SimulatorEntry entry, string profile, long now)
	{
		return settings.Simulator.Objectives.Where((ExternalFmSimulator.Objective o) => o.Count > 0 && o.MaxListings <= 0 && o.Share <= 0m && Applies(o, entry, profile) && unavailableUntil.GetValueOrDefault($"{entry.Gid}|{profile}|{o.Key}") <= now).Sum((ExternalFmSimulator.Objective o) => o.Count);
	}

	private int AssuredFm(SimulatorEntry entry, long now)
	{
		if (assuredCache.TryGetValue(entry.Gid, out var value))
		{
			return value;
		}
		ExternalFmSimulator.Settings settings = this.settings.Simulator;
		int num = 0;
		if (entry.Request != null)
		{
			string[] profiles = entry.Profiles;
			foreach (string text in profiles)
			{
				ExternalFmSimulator.Objective[] objectives = settings.Objectives;
				foreach (ExternalFmSimulator.Objective objective in objectives)
				{
					if (objective.Count > 0 && objective.MaxListings <= 0 && objective.Share <= 0m && Applies(objective, entry, text) && unavailableUntil.GetValueOrDefault($"{entry.Gid}|{text}|{objective.Key}") <= now)
					{
						num += objective.Count;
					}
				}
			}
		}
		return assuredCache[entry.Gid] = num;
	}

	private string[] FillProfiles(SimulatorEntry entry, long now)
	{
		return entry.Profiles.Where((string p) => Applies(FillObjective, entry, p) && unavailableUntil.GetValueOrDefault($"{entry.Gid}|{p}|{FillObjective.Key}") <= now).ToArray();
	}

	private int FillCount(SimulatorEntry entry, string profile, long now)
	{
		ExternalFmSimulator.Settings settings = this.settings.Simulator;
		if (settings.MinFmListingsPerItem <= 0)
		{
			return 0;
		}
		int num = Math.Max(0, settings.MinFmListingsPerItem - AssuredFm(entry, now));
		if (num == 0)
		{
			return 0;
		}
		string[] array = FillProfiles(entry, now);
		int num2 = Array.IndexOf(array, profile);
		if (num2 < 0)
		{
			return 0;
		}
		return num / array.Length + ((num2 < num % array.Length) ? 1 : 0);
	}

	private int CraftTarget(SimulatorEntry entry, long now)
	{
		ExternalFmSimulator.Settings settings = this.settings.Simulator;
		if (settings.PerfectRolls)
		{
			return settings.PerfectCopies;
		}
		if (settings.MinFmListingsPerItem <= settings.CraftStock || FillProfiles(entry, now).Length != 0)
		{
			return settings.CraftStock;
		}
		return Math.Max(settings.CraftStock, settings.MinFmListingsPerItem - AssuredFm(entry, now));
	}

	private long EffectiveCap(ExternalFmSimulator.Objective o)
	{
		if (o.MaxListings <= 0 && o.Share <= 0m)
		{
			return 0L;
		}
		long val = ((o.MaxListings > 0) ? o.MaxListings : long.MaxValue);
		if (o.Share > 0m)
		{
			int num = simulatorEntries.Values.Count((SimulatorEntry e) => e.Request != null && e.Profiles.Any((string p) => Applies(o, e, p)));
			val = Math.Min(val, (long)Math.Ceiling((decimal)num * o.Share));
		}
		return Math.Max(val, 0L);
	}

	private long TargetTotal()
	{
		_ = settings.Simulator;
		long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
		assuredCache.Clear();
		long num = ((IEnumerable<SimulatorEntry>)simulatorEntries.Values).Sum((Func<SimulatorEntry, long>)((SimulatorEntry e) => CraftTarget(e, now)));
		SimulatorEntry[] fm = simulatorEntries.Values.Where((SimulatorEntry e) => e.Request != null).ToArray();
		return num + ActiveObjectives().Sum(delegate(ExternalFmSimulator.Objective o)
		{
			long num2 = fm.Sum((SimulatorEntry e) => e.Profiles.Where((string p) => Applies(o, e, p)).Sum((Func<string, long>)((string p) => CountFor(o, e, p, now))));
			long num3 = EffectiveCap(o);
			return (num3 <= 0) ? num2 : Math.Min(num2, num3);
		});
	}

	public string RequestRegen(string arguments)
	{
		string[] array = arguments.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
		string text = ((array.Length == 0) ? "all" : array[0].ToLowerInvariant());
		bool flag;
		switch (text)
		{
		case "status":
		case "etat":
		case "état":
			flag = true;
			break;
		default:
			flag = false;
			break;
		}
		if (flag)
		{
			return status;
		}
		HashSet<int> hashSet = new HashSet<int>();
		string text2 = text;
		if (array.All((string w) => int.TryParse(w, NumberStyles.None, CultureInfo.InvariantCulture, out var _)))
		{
			string[] array2 = array;
			foreach (string s in array2)
			{
				hashSet.Add(int.Parse(s, CultureInfo.InvariantCulture));
			}
			text2 = "gid";
		}
		else
		{
			switch (text)
			{
			case "all":
			case "tout":
			case "fm":
			case "craft":
			case "reload":
			case "stop":
				flag = true;
				break;
			default:
				flag = false;
				break;
			}
			if (!flag || array.Length > 1)
			{
				return "Argument inconnu « " + arguments + " ». Tapez .economy help.";
			}
		}
		Settings settings = null;
		if (text2 != "stop" && policyLoader != null)
		{
			try
			{
				settings = policyLoader();
				int num = settings.MaxAddsPerCycle;
				flag = ((num < 1 || num > 100000) ? true : false);
				bool flag2 = flag;
				if (!flag2)
				{
					int maxTotalListings = settings.MaxTotalListings;
					bool flag3 = ((maxTotalListings < 1 || maxTotalListings > 100000) ? true : false);
					flag2 = flag3;
				}
				if (flag2)
				{
					throw new InvalidDataException("maxAddsPerCycle ou maxTotalListings hors limites.");
				}
				ExternalFmSimulator.Validate(settings.Simulator ?? throw new InvalidDataException("Simulator section missing."));
				simulator.CheckProfiles(settings.Simulator);
				this.settings.Simulator.ApplyPolicyCheck(settings.Simulator);
			}
			catch (Exception ex)
			{
				return "Configuration refusée, rien n'est fait : " + ex.GetBaseException().Message;
			}
		}
		Volatile.Write(ref pendingRegen, new RegenRequest(text2, hashSet, settings));
		return text2 switch
		{
			"reload" => "Rechargement de la politique demandé ; les annonces devenues non conformes seront remplacées.", 
			"stop" => "Arrêt demandé : la file de régénération sera vidée.", 
			"gid" => "Régénération demandée pour GID " + string.Join(',', hashSet) + " (politique rechargée). Suivi : .economy status.", 
			_ => "Régénération « " + text2 + " » demandée (politique rechargée). Suivi : .economy status.", 
		};
	}

	private void ApplyRegen(RegenRequest request, long now)
	{
		if (request.Policy != null)
		{
			settings.Simulator.ApplyPolicy(request.Policy.Simulator);
			settings.MaxAddsPerCycle = request.Policy.MaxAddsPerCycle;
			settings.MaxTotalListings = request.Policy.MaxTotalListings;
			simulatorBatchLimit = settings.MaxAddsPerCycle;
			unavailableUntil.Clear();
			seedFailures.Clear();
			diagnostics = new SettingsPage.Diagnostics();
			BuildSimulatorEntries();
			lastReload = DateTimeOffset.FromUnixTimeSeconds(now).ToLocalTime().ToString("dd/MM HH:mm:ss", CultureInfo.InvariantCulture);
			pageDirty = true;
		}
		if (request.Scope == "stop")
		{
			state.Regen.Clear();
			Save();
			log("FM regen: queue cleared.");
			return;
		}
		if (request.Scope == "reload")
		{
			log("FM regen: policy reloaded.");
			return;
		}
		HashSet<int> hashSet = state.Regen.ToHashSet();
		foreach (KeyValuePair<int, string> listing in state.Listings)
		{
			listing.Deconstruct(out var key, out var value);
			int item = key;
			string family = value;
			Slot slot = SlotOf(family);
			value = request.Scope;
			if (value switch
			{
				"fm" => (object)slot != null && !slot.Natural, 
				"craft" => slot?.Natural ?? false, 
				"gid" => slot != null && request.Gids.Contains(slot.Gid), 
				_ => true, 
			})
			{
				hashSet.Add(item);
			}
		}
		state.Regen = hashSet.Order().ToList();
		Save();
		log($"FM regen requested: scope={request.Scope}{((request.Gids.Count > 0) ? (" gids=" + string.Join(',', request.Gids)) : "")}, queued={state.Regen.Count}, policy_reloaded={request.Policy != null}.");
	}

	private void Save()
	{
		string text = statePath + ".tmp";
		File.WriteAllText(text, JsonSerializer.Serialize(state));
		File.Move(text, statePath, overwrite: true);
	}

	public void RequestRestock()
	{
		Volatile.Write(ref restockRequested, 1);
	}

	public bool Stop(TimeSpan timeout)
	{
		stopping.Cancel();
		try
		{
			return simulatorBatch?.Wait(timeout) ?? true;
		}
		catch (AggregateException)
		{
			return true;
		}
	}

	public void Step(long now)
	{
		Task<Answer[]> task = simulatorBatch;
		if ((task != null && !task.IsCompleted) || (Interlocked.Exchange(ref restockRequested, 0) != 1 && (now < nextRun || (ran && !settings.Renew && simulatorBatch == null))))
		{
			return;
		}
		nextRun = now + settings.RefreshSeconds;
		List<EquipmentListing> list = native.EquipmentListings(1262, seller.AccountId).ToList();
		HashSet<int> ids = list.Select((EquipmentListing x) => x.Id).ToHashSet();
		int[] array = state.Listings.Keys.Where((int id) => !ids.Contains(id)).ToArray();
		int[] array2 = array;
		foreach (int key in array2)
		{
			state.Listings.Remove(key);
			state.Traces.Remove(key);
		}
		array2 = state.Traces.Keys.Where((int id) => !state.Listings.ContainsKey(id)).ToArray();
		foreach (int key2 in array2)
		{
			state.Traces.Remove(key2);
		}
		if (array.Length != 0)
		{
			Save();
		}
		StepSimulator(list, now);
		Dictionary<int, long> dictionary = new Dictionary<int, long>();
		if (settings.Publish)
		{
			foreach (EquipmentListing item in list)
			{
				if (state.Traces.TryGetValue(item.Id, out ListingTrace value) && !(value.Mode != "Natural") && value.Rare == null && (!dictionary.TryGetValue(item.ItemId, out var value2) || item.Price < value2))
				{
					dictionary[item.ItemId] = item.Price;
				}
			}
		}
		craftOffers = dictionary;
	}

	private string FamilyKey(int gid, string profile)
	{
		return JsonSerializer.Serialize(new FamilyKey(gid, profile, 0, "none", settings.Simulator.Version));
	}

	private Slot? SlotOf(string family)
	{
		if (slotCache.TryGetValue(family, out Slot value))
		{
			return value;
		}
		Slot slot = null;
		try
		{
			FamilyKey familyKey = JsonSerializer.Deserialize<FamilyKey>(family);
			if (familyKey != null)
			{
				if (familyKey.Profile == "Simulateur Naturel")
				{
					slot = new Slot(familyKey.Gid, Natural: true, "", "");
				}
				else if (familyKey.Profile == "Simulateur Normal")
				{
					slot = new Slot(familyKey.Gid, Natural: false, "Standard", "Normal");
				}
				else if (familyKey.Profile.StartsWith("FM|", StringComparison.Ordinal))
				{
					string[] array = familyKey.Profile.Split('|');
					if (array != null && array.Length == 3)
					{
						slot = new Slot(familyKey.Gid, Natural: false, array[1], array[2]);
					}
				}
			}
		}
		catch (JsonException)
		{
		}
		slotCache[family] = slot;
		return slot;
	}

	private void StepSimulator(List<EquipmentListing> listings, long now)
	{
		ExternalFmSimulator.Settings cfg = settings.Simulator;
		if (simulatorBatch == null)
		{
			RegenRequest regenRequest = Interlocked.Exchange(ref pendingRegen, null);
			if ((object)regenRequest != null)
			{
				ApplyRegen(regenRequest, now);
			}
		}
		if (startupPurge == null)
		{
			HashSet<int> known = state.Listings.Keys.ToHashSet();
			startupPurge = (from l in listings
				where cfg.RegenerateOnStartup || !known.Contains(l.Id)
				select l.Id).ToHashSet();
			log($"FM startup cleanup: {(cfg.RegenerateOnStartup ? "full regeneration" : "unknown listings only")}, to_withdraw={startupPurge.Count}, known={known.Count}, seller_listings={listings.Count}.");
		}
		assuredCache.Clear();
		ExternalFmSimulator.Objective[] array = ActiveObjectives();
		Dictionary<int, int> dictionary = new Dictionary<int, int>();
		Dictionary<(int Gid, string Profile, string Objective), int> forged = new Dictionary<(int, string, string), int>();
		Dictionary<(int Gid, string Profile), Dictionary<int, int>> elementCounts = new Dictionary<(int, string), Dictionary<int, int>>();
		List<int> list = new List<int>();
		List<int> list2 = new List<int>();
		string Objective;
		int? Element;
		foreach (KeyValuePair<int, string> listing in state.Listings)
		{
			listing.Deconstruct(out var key, out Objective);
			int num = key;
			string family = Objective;
			Slot slot = SlotOf(family);
			if (slot == null)
			{
				continue;
			}
			ListingTrace valueOrDefault = state.Traces.GetValueOrDefault(num);
			string objectiveKey = (slot.Natural ? "" : VariantKey(array, slot.Objective, valueOrDefault));
			int num2;
			if (!slot.Natural)
			{
				ExternalFmSimulator.Objective objective = array.FirstOrDefault((ExternalFmSimulator.Objective objective3) => objective3.Key == objectiveKey);
				if (objective != null && objective.MaxAgeHours > 0)
				{
					num2 = objective.MaxAgeHours;
					goto IL_0279;
				}
			}
			num2 = cfg.MaxListingAgeHours;
			goto IL_0279;
			IL_0279:
			int num3 = num2;
			if (num3 > 0 && valueOrDefault != null && valueOrDefault.CreatedUnix > 0 && valueOrDefault.CreatedUnix < now - (long)num3 * 3600L)
			{
				list2.Add(num);
			}
			SimulatorEntry value;
			if ((valueOrDefault?.Perfect ?? false) != cfg.PerfectRolls)
			{
				list.Add(num);
			}
			else if (valueOrDefault != null && native is IEquipmentFinishing equipmentFinishing && (valueOrDefault.Signature != cfg.Signature.Wanted || valueOrDefault.Hunting != (cfg.Hunting.Applies(valueOrDefault.Seed) && equipmentFinishing.IsWeapon(slot.Gid))))
			{
				list.Add(num);
			}
			else if (slot.Natural && valueOrDefault != null && !cfg.PerfectRolls && simulatorEntries.TryGetValue(slot.Gid, out value) && valueOrDefault.Rare != RareRolls.Draw(valueOrDefault.Seed, value.Level, value.Request != null, cfg))
			{
				list.Add(num);
			}
			else if (!slot.Natural)
			{
				Element = valueOrDefault?.Element;
				if (Element.HasValue)
				{
					int valueOrDefault2 = Element.GetValueOrDefault();
					if (simulatorEntries.TryGetValue(slot.Gid, out SimulatorEntry value2) && !value2.WeaponElements.Contains(valueOrDefault2))
					{
						list.Add(num);
					}
				}
			}
			if (slot.Natural)
			{
				dictionary[slot.Gid] = dictionary.GetValueOrDefault(slot.Gid) + 1;
				continue;
			}
			Dictionary<int, int> dictionary4;
			if (!elementCounts.TryGetValue((slot.Gid, slot.Profile), out Dictionary<int, int> value3))
			{
				Dictionary<int, int> dictionary2 = (elementCounts[(slot.Gid, slot.Profile)] = new Dictionary<int, int>());
				dictionary4 = dictionary2;
			}
			else
			{
				dictionary4 = value3;
			}
			Dictionary<int, int> dictionary5 = dictionary4;
			int? num4;
			if (valueOrDefault == null)
			{
				Element = null;
				num4 = Element;
			}
			else
			{
				num4 = valueOrDefault.Element;
			}
			Element = num4;
			int key2 = Element ?? 100;
			dictionary5[key2] = dictionary5.GetValueOrDefault(key2) + 1;
			(int, string, string) key3 = (slot.Gid, slot.Profile, objectiveKey);
			forged[key3] = forged.GetValueOrDefault(key3) + 1;
			if (simulatorEntries.TryGetValue(slot.Gid, out SimulatorEntry value4) && (value4.Request == null || !value4.Profiles.Contains(slot.Profile) || !Allowed(array, value4, slot.Profile, slot.Objective, valueOrDefault)))
			{
				list.Add(num);
			}
		}
		state.Regen.RemoveAll((int id) => !state.Listings.ContainsKey(id));
		Dictionary<string, int> dictionary6 = (from x in forged
			group x by x.Key.Objective).ToDictionary((IGrouping<string, KeyValuePair<(int Gid, string Profile, string Objective), int>> g) => g.Key, (IGrouping<string, KeyValuePair<(int Gid, string Profile, string Objective), int>> g) => g.Sum((KeyValuePair<(int Gid, string Profile, string Objective), int> x) => x.Value));
		Dictionary<string, long> caps = array.ToDictionary((ExternalFmSimulator.Objective objective3) => objective3.Key, EffectiveCap);
		startupPurge.IntersectWith(listings.Select((EquipmentListing l) => l.Id));
		int[] array2 = startupPurge.Concat(list).Concat(list2).Concat(state.Regen)
			.Distinct()
			.Order()
			.ToArray();
		if (array2.Length != 0 && simulatorBatch == null && native is ISyntheticListingControl syntheticListingControl)
		{
			Dictionary<int, EquipmentListing> dictionary7 = listings.ToDictionary((EquipmentListing l) => l.Id);
			int num5 = 0;
			if (native is ISyntheticListingBatchControl syntheticListingBatchControl)
			{
				List<MarketListing> list3 = new List<MarketListing>();
				foreach (int item10 in array2.Take(settings.MaxAddsPerCycle))
				{
					if (dictionary7.TryGetValue(item10, out var value5))
					{
						list3.Add(new MarketListing(item10, value5.ItemId, 1, value5.Price));
						continue;
					}
					state.Regen.Remove(item10);
					startupPurge.Remove(item10);
				}
				try
				{
					IReadOnlyList<int> readOnlyList = syntheticListingBatchControl.RemoveListings(1262, seller, list3);
					foreach (int item11 in readOnlyList)
					{
						Forget(item11);
						listings.Remove(dictionary7[item11]);
					}
					num5 = readOnlyList.Count;
				}
				catch (Exception ex)
				{
					log("FM batch withdrawal failed: " + ex.GetBaseException().Message);
				}
			}
			else
			{
				foreach (int item12 in array2.Take(settings.MaxAddsPerCycle))
				{
					if (!dictionary7.TryGetValue(item12, out var value6))
					{
						state.Regen.Remove(item12);
						startupPurge.Remove(item12);
						continue;
					}
					try
					{
						syntheticListingControl.RemoveUnpricedListing(1262, seller, new MarketListing(item12, value6.ItemId, 1, value6.Price));
						state.Listings.Remove(item12);
						state.Traces.Remove(item12);
						state.Regen.Remove(item12);
						startupPurge.Remove(item12);
						listings.Remove(value6);
						num5++;
					}
					catch (Exception ex2)
					{
						log($"FM listing {item12} not withdrawn: {ex2.GetBaseException().Message}");
						break;
					}
				}
			}
			Save();
			log($"FM policy migration: withdrawn={num5}, remaining={array2.Length - num5} (non_compliant={list.Count}, expired={list2.Count}, regen={state.Regen.Count}, startup={startupPurge.Count}).");
			UpdateStatus(dictionary, forged, $"retraits en cours : {array2.Length - num5} restants");
			return;
		}
		int num6 = settings.MaxTotalListings - state.Listings.Count;
		if (simulatorBatch == null)
		{
			List<(SimulatorEntry, int, string, ExternalFmSimulator.Objective, int?)> list4 = new List<(SimulatorEntry, int, string, ExternalFmSimulator.Objective, int?)>();
			int num7 = Math.Max(0, Math.Min(num6, simulatorBatchLimit));
			CapSelection capSelection = new CapSelection();
			foreach (ExternalFmSimulator.Objective o in array.Where((ExternalFmSimulator.Objective objective3) => caps.GetValueOrDefault(objective3.Key) > 0))
			{
				capSelection.Choose(o.Key, simulatorEntries.Values.Where((SimulatorEntry e) => e.Request != null).SelectMany((SimulatorEntry e) => from p in e.Profiles
					where Applies(o, e, p) && unavailableUntil.GetValueOrDefault($"{e.Gid}|{p}|{o.Key}") <= now && forged.GetValueOrDefault((e.Gid, p, o.Key)) < o.Count
					select (Gid: e.Gid, p: p)), (int)Math.Min(2147483647L, caps[o.Key] - dictionary6.GetValueOrDefault(o.Key)));
			}
			foreach (SimulatorEntry value16 in simulatorEntries.Values)
			{
				if (list4.Count >= num7)
				{
					break;
				}
				int num8 = CraftTarget(value16, now);
				for (int num9 = dictionary.GetValueOrDefault(value16.Gid); num9 < num8; num9++)
				{
					if (list4.Count >= num7)
					{
						break;
					}
					list4.Add((value16, RandomNumberGenerator.GetInt32(int.MaxValue), "", null, null));
				}
				if (value16.Request == null)
				{
					continue;
				}
				string[] profiles = value16.Profiles;
				foreach (string text in profiles)
				{
					ExternalFmSimulator.Objective[] array3 = array;
					foreach (ExternalFmSimulator.Objective objective2 in array3)
					{
						if (!Applies(objective2, value16, text) || !capSelection.Allows(objective2, value16.Gid, text) || unavailableUntil.GetValueOrDefault($"{value16.Gid}|{text}|{objective2.Key}") > now)
						{
							continue;
						}
						int num11 = CountFor(objective2, value16, text, now);
						for (int num12 = forged.GetValueOrDefault((value16.Gid, text, objective2.Key)); num12 < num11; num12++)
						{
							if (list4.Count >= num7)
							{
								break;
							}
							list4.Add((value16, RandomNumberGenerator.GetInt32(int.MaxValue), text, objective2, NextElement(value16, text)));
						}
					}
				}
			}
			if (list4.Count > 0)
			{
				(SimulatorEntry Entry, int Seed, string Profile, ExternalFmSimulator.Objective? Objective, int? Element)[] snapshot = list4.ToArray();
				Dictionary<string, double> tuning = cfg.Tuning.ToKit();
				Dictionary<string, object> rules = simulator.KitRules();
				simulatorBatch = Task.Run(async delegate
				{
					(SimulatorEntry Entry, int Seed, string Profile, ExternalFmSimulator.Objective Objective, int? Element)[] fm = snapshot.Where(((SimulatorEntry Entry, int Seed, string Profile, ExternalFmSimulator.Objective Objective, int? Element) x) => x.Objective != null).ToArray();
					ExternalFmSimulator.Request[] requests = fm.Select(((SimulatorEntry Entry, int Seed, string Profile, ExternalFmSimulator.Objective Objective, int? Element) x) => x.Entry.Request with
					{
						Seed = x.Seed,
						Mode = x.Objective.Mode,
						Stat = x.Objective.Stat,
						Profile = x.Profile,
						Second = (x.Objective.Secondary ? new bool?(true) : ((bool?)null)),
						Tuning = tuning,
						Families = simulator.CustomFamilies(x.Profile),
						Rules = rules
					}).ToArray();
					Stopwatch clock = Stopwatch.StartNew();
					int num26 = ((requests.Length < 400) ? 1 : Math.Clamp(Environment.ProcessorCount - 2, 1, 8));
					simulatorWorkers = num26;
					ExternalFmSimulator.Request[][] source = ((requests.Length == 0) ? Array.Empty<ExternalFmSimulator.Request[]>() : requests.Chunk((requests.Length + num26 - 1) / num26).ToArray());
					ExternalFmSimulator.Result[] source2 = ((requests.Length != 0) ? (await Task.WhenAll(source.Select((ExternalFmSimulator.Request[] part) => simulator.GenerateAsync(part, stopping.Token)))).SelectMany((ExternalFmSimulator.Result[] r) => r).ToArray() : Array.Empty<ExternalFmSimulator.Result>());
					simulatorRequests = requests.Length;
					simulatorMilliseconds = clock.Elapsed.TotalMilliseconds;
					return source2.Select((ExternalFmSimulator.Result r, int i) => new Answer(r with
					{
						Profile = fm[i].Profile
					}, fm[i].Objective.Key, fm[i].Element)).Concat(from x in snapshot
						where x.Objective == null
						select new Answer(new ExternalFmSimulator.Result(x.Entry.Gid, x.Seed, null, null, "Natural", null), "", null)).ToArray();
				});
				simulatorBatch.ContinueWith(delegate
				{
					Volatile.Write(ref restockRequested, 1);
					BatchReady?.Invoke();
				}, TaskScheduler.Default);
				UpdateStatus(dictionary, forged, $"génération en cours : lot de {list4.Count}");
			}
			else
			{
				ran = true;
				UpdateStatus(dictionary, forged, "stock complet (hors refus du kit)");
			}
			return;
		}
		Task<Answer[]> task = simulatorBatch;
		simulatorBatch = null;
		ran = true;
		double num13 = 0.0;
		double value7 = 0.0;
		int num14 = 0;
		int num15 = 0;
		int num16 = 0;
		int num17 = 0;
		Stopwatch stopwatch = new Stopwatch();
		Dictionary<string, ExternalFmSimulator.Objective> dictionary8 = array.ToDictionary((ExternalFmSimulator.Objective objective3) => objective3.Key);
		List<(SimulatorEntry, ExternalFmSimulator.Result, string, string, GeneratedEquipment, long, ListingTrace, int?)> list5 = new List<(SimulatorEntry, ExternalFmSimulator.Result, string, string, GeneratedEquipment, long, ListingTrace, int?)>();
		List<string> list6 = new List<string>();
		try
		{
			Answer[] result = task.GetAwaiter().GetResult();
			for (int key = 0; key < result.Length; key++)
			{
				result[key].Deconstruct(out ExternalFmSimulator.Result Result, out Objective, out Element);
				ExternalFmSimulator.Result result2 = Result;
				string text2 = Objective;
				int? num18 = Element;
				if (!simulatorEntries.TryGetValue(result2.Gid, out SimulatorEntry value8))
				{
					continue;
				}
				bool flag = result2.Mode == "Natural";
				if (num6 <= 0)
				{
					break;
				}
				(int, string, string) key4 = (value8.Gid, result2.Profile ?? "", text2);
				ExternalFmSimulator.Objective value9;
				int num19 = (flag ? CraftTarget(value8, now) : (dictionary8.TryGetValue(text2, out value9) ? CountFor(value9, value8, result2.Profile ?? "", now) : 0));
				if ((flag ? dictionary.GetValueOrDefault(value8.Gid) : forged.GetValueOrDefault(key4)) >= num19)
				{
					continue;
				}
				if (!flag)
				{
					long valueOrDefault3 = caps.GetValueOrDefault(text2);
					if (valueOrDefault3 > 0 && dictionary6.GetValueOrDefault(text2) >= valueOrDefault3)
					{
						continue;
					}
				}
				string key5 = $"{value8.Gid}|{result2.Profile}|{text2}";
				int num10;
				if (!flag && result2.Error != null)
				{
					num16++;
					bool flag2 = StructuralRefusals.Any((string code) => result2.Error.Contains(code, StringComparison.Ordinal));
					num10 = (seedFailures[key5] = seedFailures.GetValueOrDefault(key5) + 1);
					int num21 = num10;
					if (flag2 || num21 >= 5)
					{
						unavailableUntil[key5] = long.MaxValue;
					}
					diagnostics.Refusal(Code(result2.Error), text2, result2.Gid);
					list6.Add($"FM objective refused gid={result2.Gid} profile={result2.Profile} objective={text2}{(flag2 ? " (rule, until reload)" : ((num21 >= 5) ? $" ({num21} seeds, until reload)" : ""))}: {result2.Error}");
					continue;
				}
				GeneratedEquipment generatedEquipment = null;
				bool perfectRolls = cfg.PerfectRolls;
				string text3 = null;
				int missing = 0;
				try
				{
					stopwatch.Restart();
					int key6;
					if (flag && perfectRolls)
					{
						Dictionary<int, int> dictionary9 = ExternalFmSimulator.PerfectValues(value8.Template, simulator.Classes);
						foreach (KeyValuePair<int, int> maluse in value8.Maluses)
						{
							maluse.Deconstruct(out num10, out key6);
							int key7 = num10;
							int value10 = key6;
							dictionary9[key7] = value10;
						}
						generatedEquipment = native.PreparePlannedEquipment(result2.Gid, result2.Seed, value8.Template.Lines.Select((SimulatorTemplateLine l) => l.Line).ToArray(), dictionary9);
					}
					else
					{
						if (flag)
						{
							string text4 = RareRolls.Draw(result2.Seed, value8.Level, value8.Request != null, cfg);
							if (text4 != null)
							{
								Dictionary<int, int> dictionary10 = RareRolls.Values(value8.Template, simulator.Classes, text4, result2.Seed, cfg.Pricing.NearPerfectMaxMissingPoints, out missing);
								foreach (KeyValuePair<int, int> maluse2 in value8.Maluses)
								{
									maluse2.Deconstruct(out key6, out num10);
									int key8 = key6;
									int value11 = num10;
									dictionary10[key8] = value11;
								}
								generatedEquipment = native.PreparePlannedEquipment(result2.Gid, result2.Seed, value8.Template.Lines.Select((SimulatorTemplateLine l) => l.Line).ToArray(), dictionary10);
								text3 = text4;
								goto IL_1665;
							}
						}
						if (flag)
						{
							generatedEquipment = simulatorSource.PrepareNaturalEquipment(result2.Gid, result2.Seed);
						}
						else
						{
							SimulatorTemplate template = value8.Template;
							ExternalFmSimulator.Forged forged2 = ExternalFmSimulator.ValidateForged(template, result2, simulator.Classes);
							foreach (KeyValuePair<int, int> maluse3 in value8.Maluses)
							{
								maluse3.Deconstruct(out num10, out key6);
								int key9 = num10;
								int value12 = key6;
								forged2.Values[key9] = value12;
							}
							if (perfectRolls)
							{
								foreach (KeyValuePair<int, int> item13 in ExternalFmSimulator.PerfectValues(template, simulator.Classes))
								{
									item13.Deconstruct(out key6, out num10);
									int num22 = key6;
									int value13 = num10;
									if (!forged2.OverEffects.Contains(num22))
									{
										forged2.Values[num22] = value13;
									}
								}
							}
							NativeTemplateLine[] expectedTemplate = template.Lines.Select((SimulatorTemplateLine l) => l.Line).ToArray();
							GeneratedEquipment generatedEquipment2;
							if (!(native is IForgedEquipmentMarket forgedEquipmentMarket))
							{
								if (forged2.OverEffects.Count != 0 || forged2.AddedEffects.Count != 0)
								{
									throw new InvalidOperationException("Native adapter cannot build over/exo items.");
								}
								generatedEquipment2 = native.PreparePlannedEquipment(result2.Gid, result2.Seed, expectedTemplate, forged2.Values);
							}
							else
							{
								generatedEquipment2 = forgedEquipmentMarket.PrepareForgedEquipment(result2.Gid, result2.Seed, expectedTemplate, forged2.Values, forged2.OverEffects, forged2.AddedEffects);
							}
							generatedEquipment = generatedEquipment2;
						}
					}
					goto IL_1665;
					IL_1665:
					bool hunting = false;
					if (native is IEquipmentFinishing equipmentFinishing2)
					{
						hunting = cfg.Hunting.Applies(result2.Seed) && equipmentFinishing2.IsWeapon(result2.Gid);
						generatedEquipment = equipmentFinishing2.Finish(generatedEquipment, cfg.Signature.Wanted, hunting, num18);
					}
					num13 += stopwatch.Elapsed.TotalMilliseconds;
					num14++;
					string text5 = (flag ? "Natural" : result2.Mode);
					string item = (flag ? value8.Natural : FamilyKey(value8.Gid, "FM|" + result2.Profile + "|" + text2));
					int? obj;
					if (!flag)
					{
						obj = (perfectRolls ? new int?(0) : ExternalFmSimulator.MissingPoints(value8.Request.Item, result2));
					}
					else if (text3 == null)
					{
						Element = null;
						obj = Element;
					}
					else
					{
						obj = missing;
					}
					int? num23 = obj;
					decimal? quality = (flag ? ExternalFmSimulator.NaturalQuality(value8.Template, generatedEquipment.SerializedEffects) : result2.Quality);
					ExternalFmSimulator.PricingSettings pricing = cfg.Pricing;
					long craft = value8.Craft;
					int level = value8.Level;
					string? stat = (flag ? null : result2.Stat);
					int? missingPoints;
					if (!perfectRolls)
					{
						missingPoints = num23;
					}
					else
					{
						Element = null;
						missingPoints = Element;
					}
					long num24 = pricing.Price(craft, level, text5, stat, missingPoints, flag ? null : result2.Secondary, quality, flag ? ((decimal?)null) : result2.Bonus, flag ? ((decimal?)null) : simulator.ExtraWeight(result2), perfectRolls);
					if (!settings.Publish)
					{
						list6.Add($"FM simulator preview gid={result2.Gid} seed={result2.Seed} mode={text5} profile={result2.Profile ?? "-"} price={num24} effects={generatedEquipment.SerializedEffects}.");
						market.DiscardEquipment(generatedEquipment);
						continue;
					}
					ListingTrace obj2 = new ListingTrace
					{
						Seed = result2.Seed,
						Mode = text5,
						Signature = ((native is IEquipmentFinishing) ? cfg.Signature.Wanted : null),
						Hunting = hunting,
						Engine = (flag ? "jondo-native" : cfg.Version),
						Classes = (flag ? "" : (simulator.Classes.Version + ":" + simulator.Classes.Fingerprint)),
						Quality = (flag ? ((decimal?)null) : result2.Quality),
						Profile = (flag ? null : result2.Profile),
						Stat = result2.Stat,
						Bonus = result2.Bonus,
						CreatedUnix = now,
						Stat2 = result2.Secondary?.Stat,
						Mode2 = result2.Secondary?.Mode
					};
					ExternalFmSimulator.Extra? secondary = result2.Secondary;
					int? bonus;
					if ((object)secondary == null)
					{
						Element = null;
						bonus = Element;
					}
					else
					{
						bonus = secondary.Bonus;
					}
					obj2.Bonus2 = bonus;
					obj2.MissingPoints = num23;
					obj2.Perfect = perfectRolls;
					obj2.Rare = text3;
					obj2.Element = num18;
					ListingTrace item2 = obj2;
					list5.Add((value8, result2, text2, item, generatedEquipment, num24, item2, num23));
					if (flag)
					{
						dictionary[value8.Gid] = dictionary.GetValueOrDefault(value8.Gid) + 1;
					}
					else
					{
						forged[key4] = forged.GetValueOrDefault(key4) + 1;
						dictionary6[text2] = dictionary6.GetValueOrDefault(text2) + 1;
						seedFailures.Remove(key5);
					}
					num6--;
				}
				catch (Exception ex3)
				{
					num17++;
					if (generatedEquipment != null)
					{
						market.DiscardEquipment(generatedEquipment);
					}
					list6.Add($"FM simulator GID {result2.Gid} failed: {ex3.GetBaseException().Message}");
					diagnostics.Failure(ex3.GetBaseException().Message, text2, result2.Gid);
					if (!flag)
					{
						unavailableUntil[key5] = now + 600;
					}
				}
			}
			if (list5.Count > 0)
			{
				stopwatch.Restart();
				IReadOnlyList<int> readOnlyList4;
				try
				{
					IReadOnlyList<int> readOnlyList3;
					if (!(native is IBulkEquipmentMarket bulkEquipmentMarket))
					{
						IReadOnlyList<int> readOnlyList2 = list5.Select<(SimulatorEntry, ExternalFmSimulator.Result, string, string, GeneratedEquipment, long, ListingTrace, int?), int>(((SimulatorEntry Entry, ExternalFmSimulator.Result Result, string Objective, string Family, GeneratedEquipment Item, long Price, ListingTrace Trace, int? Missing) r) => native.PublishTrackedEquipment(1262, seller, r.Item, r.Price)).ToArray();
						readOnlyList3 = readOnlyList2;
					}
					else
					{
						readOnlyList3 = bulkEquipmentMarket.PublishEquipmentBatch(1262, seller, list5.Select<(SimulatorEntry, ExternalFmSimulator.Result, string, string, GeneratedEquipment, long, ListingTrace, int?), EquipmentToPublish>(((SimulatorEntry Entry, ExternalFmSimulator.Result Result, string Objective, string Family, GeneratedEquipment Item, long Price, ListingTrace Trace, int? Missing) r) => new EquipmentToPublish(r.Item, r.Price)).ToArray());
					}
					readOnlyList4 = readOnlyList3;
				}
				catch (Exception ex4)
				{
					startupPurge = null;
					num17 += list5.Count;
					diagnostics.Failure("Publication groupée : " + ex4.GetBaseException().Message, "", list5[0].Item1.Gid);
					throw;
				}
				finally
				{
					foreach (var item14 in list5)
					{
						market.DiscardEquipment(item14.Item5);
					}
				}
				if (readOnlyList4.Count != list5.Count || readOnlyList4.Any((int id) => id <= 0))
				{
					startupPurge = null;
					throw new InvalidOperationException("Publication identities uncertain; unknown listings will be withdrawn.");
				}
				value7 = stopwatch.Elapsed.TotalMilliseconds;
				for (int num25 = 0; num25 < list5.Count; num25++)
				{
					(SimulatorEntry, ExternalFmSimulator.Result, string, string, GeneratedEquipment, long, ListingTrace, int?) tuple = list5[num25];
					SimulatorEntry item3 = tuple.Item1;
					ExternalFmSimulator.Result item4 = tuple.Item2;
					string item5 = tuple.Item4;
					GeneratedEquipment item6 = tuple.Item5;
					long item7 = tuple.Item6;
					ListingTrace item8 = tuple.Item7;
					int? item9 = tuple.Rest.Item1;
					state.Listings[readOnlyList4[num25]] = item5;
					state.Traces[readOnlyList4[num25]] = item8;
					listings.Add(new EquipmentListing(readOnlyList4[num25], item6.ItemId, item7, item6.SerializedEffects));
					num15++;
					DefaultInterpolatedStringHandler defaultInterpolatedStringHandler = new DefaultInterpolatedStringHandler(100, 15);
					defaultInterpolatedStringHandler.AppendLiteral("FM simulator listed id=");
					defaultInterpolatedStringHandler.AppendFormatted(readOnlyList4[num25]);
					defaultInterpolatedStringHandler.AppendLiteral(" gid=");
					defaultInterpolatedStringHandler.AppendFormatted(item4.Gid);
					defaultInterpolatedStringHandler.AppendLiteral(" seed=");
					defaultInterpolatedStringHandler.AppendFormatted(item4.Seed);
					defaultInterpolatedStringHandler.AppendLiteral(" mode=");
					defaultInterpolatedStringHandler.AppendFormatted(item8.Mode);
					defaultInterpolatedStringHandler.AppendLiteral(" profile=");
					defaultInterpolatedStringHandler.AppendFormatted(item4.Profile ?? "-");
					defaultInterpolatedStringHandler.AppendLiteral(" target=");
					defaultInterpolatedStringHandler.AppendFormatted(item4.Stat ?? "-");
					defaultInterpolatedStringHandler.AppendLiteral(" bonus=");
					defaultInterpolatedStringHandler.AppendFormatted(item4.Bonus?.ToString(CultureInfo.InvariantCulture) ?? "-");
					ExternalFmSimulator.Extra secondary2 = item4.Secondary;
					defaultInterpolatedStringHandler.AppendFormatted(((object)secondary2 != null) ? $" second={secondary2.Mode}:{secondary2.Stat}+{secondary2.Bonus}" : "");
					defaultInterpolatedStringHandler.AppendFormatted((item8.Rare != null) ? (" rare=" + item8.Rare) : "");
					Element = item8.Element;
					object value14;
					if (Element.HasValue)
					{
						int valueOrDefault4 = Element.GetValueOrDefault();
						value14 = " element=" + WeaponElements.Name(valueOrDefault4);
					}
					else
					{
						value14 = "";
					}
					defaultInterpolatedStringHandler.AppendFormatted((string?)value14);
					defaultInterpolatedStringHandler.AppendLiteral(" q=");
					defaultInterpolatedStringHandler.AppendFormatted(item4.Quality?.ToString(CultureInfo.InvariantCulture) ?? "");
					defaultInterpolatedStringHandler.AppendLiteral(" missing=");
					defaultInterpolatedStringHandler.AppendFormatted(item9?.ToString(CultureInfo.InvariantCulture) ?? "-");
					defaultInterpolatedStringHandler.AppendLiteral(" craft=");
					defaultInterpolatedStringHandler.AppendFormatted(item3.Craft);
					defaultInterpolatedStringHandler.AppendLiteral(" price=");
					defaultInterpolatedStringHandler.AppendFormatted(item7);
					defaultInterpolatedStringHandler.AppendLiteral(" effects=");
					defaultInterpolatedStringHandler.AppendFormatted(item6.SerializedEffects);
					defaultInterpolatedStringHandler.AppendLiteral(".");
					list6.Add(defaultInterpolatedStringHandler.ToStringAndClear());
				}
			}
			stopwatch.Restart();
			if (settings.Publish)
			{
				Save();
			}
			else
			{
				nextRun = now + 300;
			}
			double totalMilliseconds = stopwatch.Elapsed.TotalMilliseconds;
			IFormatProvider invariantCulture = CultureInfo.InvariantCulture;
			DefaultInterpolatedStringHandler handler = new DefaultInterpolatedStringHandler(146, 11, invariantCulture);
			handler.AppendLiteral("FM simulator batch timing: kit_requests=");
			handler.AppendFormatted(simulatorRequests);
			handler.AppendLiteral(" kit_workers=");
			handler.AppendFormatted(simulatorWorkers);
			handler.AppendLiteral(" kit_ms=");
			handler.AppendFormatted(simulatorMilliseconds, "0");
			handler.AppendLiteral(" built=");
			handler.AppendFormatted(num14);
			handler.AppendLiteral(" build_ms=");
			handler.AppendFormatted(num13, "0");
			handler.AppendLiteral(" published=");
			handler.AppendFormatted(num15);
			handler.AppendLiteral(" publish_ms=");
			handler.AppendFormatted(value7, "0");
			handler.AppendLiteral(" bulk=");
			handler.AppendFormatted(native is IBulkEquipmentMarket bulkEquipmentMarket2 && bulkEquipmentMarket2.BulkTransactions);
			handler.AppendLiteral(" state_save_ms=");
			handler.AppendFormatted(totalMilliseconds, "0");
			handler.AppendLiteral(" kit_refused=");
			handler.AppendFormatted(num16);
			handler.AppendLiteral(" failures=");
			handler.AppendFormatted(num17);
			handler.AppendLiteral(".");
			list6.Add(string.Create(invariantCulture, ref handler));
			log(string.Join('\n', list6));
			UpdateStatus(dictionary, forged, $"dernier lot : {num15} publiés, {num16} refusés par le kit, {num17} échecs");
			if (num15 > 0 && settings.Publish)
			{
				StepSimulator(listings, now);
			}
		}
		catch (Exception ex5)
		{
			if (list6.Count > 0)
			{
				log(string.Join('\n', list6));
			}
			log("FM simulator batch failed: " + ex5.GetBaseException().Message);
			simulatorBatchLimit = Math.Max(1, simulatorBatchLimit / 2);
			nextRun = now + 10;
		}
		void Forget(int id)
		{
			state.Listings.Remove(id);
			state.Traces.Remove(id);
			state.Regen.Remove(id);
			startupPurge.Remove(id);
		}
		int? NextElement(SimulatorEntry entry, string profile)
		{
			if (entry.WeaponElements.Length <= 1)
			{
				return null;
			}
			Dictionary<int, int> dictionary13;
			if (!elementCounts.TryGetValue((entry.Gid, profile), out Dictionary<int, int> value15))
			{
				Dictionary<int, int> dictionary11 = (elementCounts[(entry.Gid, profile)] = new Dictionary<int, int>());
				dictionary13 = dictionary11;
			}
			else
			{
				dictionary13 = value15;
			}
			Dictionary<int, int> counts = dictionary13;
			int num26 = entry.WeaponElements.MinBy((int e) => counts.GetValueOrDefault(e));
			counts[num26] = counts.GetValueOrDefault(num26) + 1;
			return num26;
		}
	}

	private void UpdateStatus(Dictionary<int, int> craft, Dictionary<(int Gid, string Profile, string Objective), int> forged, string activity)
	{
		long num = TargetTotal();
		status = $"Stock FM : {state.Listings.Count} annonces ({craft.Values.Sum()} craft, {forged.Values.Sum()} FM), cible environ {num}, plafond {this.settings.MaxTotalListings}. File regen : {state.Regen.Count}. Politique : {lastReload}. Activité : {activity}.";
		if (Environment.TickCount64 - pageWritten < 15000 && !pageDirty)
		{
			return;
		}
		pageWritten = Environment.TickCount64;
		pageDirty = false;
		try
		{
			ExternalFmSimulator.Settings settings = this.settings.Simulator;
			Dictionary<string, long> inSale = (from x in forged
				group x by x.Key.Objective).ToDictionary((Func<IGrouping<string, KeyValuePair<(int, string, string), int>>, string>)((IGrouping<string, KeyValuePair<(int Gid, string Profile, string Objective), int>> g) => g.Key), (Func<IGrouping<string, KeyValuePair<(int, string, string), int>>, long>)((IGrouping<string, KeyValuePair<(int Gid, string Profile, string Objective), int>> g) => g.Sum((KeyValuePair<(int Gid, string Profile, string Objective), int> x) => x.Value)));
			SimulatorEntry[] fm = simulatorEntries.Values.Where((SimulatorEntry e) => e.Request != null).ToArray();
			SettingsPage.ObjectiveRow[] rows = settings.Objectives.Select(delegate(ExternalFmSimulator.Objective o)
			{
				long num2 = EffectiveCap(o);
				long num3 = fm.Sum((SimulatorEntry e) => (long)e.Profiles.Count((string p) => Applies(o, e, p)) * (long)o.Count);
				return new SettingsPage.ObjectiveRow(o, inSale.GetValueOrDefault(o.Key), (num2 > 0) ? Math.Min(num3, num2) : num3, num2);
			}).ToArray();
			string text = "";
			try
			{
				text = PageExtra?.Invoke() ?? "";
			}
			catch (Exception ex)
			{
				text = "<p class=\"todo\">Section des autres HDV indisponible : " + WebUtility.HtmlEncode(ex.Message) + "</p>";
			}
			string contents = SettingsPage.Render(this.settings, settings, rows, state.Listings.Count, craft.Values.Sum(), forged.Values.Sum(), num, state.Regen.Count, activity, lastReload, diagnostics, text);
			string text2 = Path.Combine(Path.GetDirectoryName(statePath), "parametres.html");
			string text3 = text2 + ".tmp";
			File.WriteAllText(text3, contents);
			File.Move(text3, text2, overwrite: true);
		}
		catch (Exception ex2) when (((ex2 is IOException || ex2 is UnauthorizedAccessException) ? 1 : 0) != 0)
		{
			log("Settings page not written: " + ex2.Message);
		}
	}

	private static string Code(string error)
	{
		int num = error.IndexOf(':');
		if (num <= 0)
		{
			return error.Trim();
		}
		return error.Substring(0, num).Trim();
	}

	private static bool Applies(ExternalFmSimulator.Objective o, SimulatorEntry e, string profile)
	{
		if (e.Request != null && (!e.Restricted || o.IncludeGids.Contains(e.Gid)))
		{
			return o.AppliesTo(e.Gid, e.Level, e.Type, profile, e.Request.Item);
		}
		return false;
	}

	private static string VariantKey(ExternalFmSimulator.Objective[] objectives, string objectiveKey, ListingTrace? trace)
	{
		bool flag;
		if (trace != null)
		{
			string mode = trace.Mode;
			if (mode == "Over" || mode == "Exo")
			{
				flag = true;
				goto IL_0041;
			}
		}
		flag = false;
		goto IL_0041;
		IL_0041:
		if (flag)
		{
			bool second = trace.Stat2 != null;
			ExternalFmSimulator.Objective objective = objectives.FirstOrDefault((ExternalFmSimulator.Objective o) => o.Mode == trace.Mode && o.Stat == trace.Stat && o.Secondary == second) ?? objectives.FirstOrDefault((ExternalFmSimulator.Objective o) => o.Mode == trace.Mode && o.Stat == null);
			if (objective != null)
			{
				return objective.Key;
			}
		}
		return objectiveKey;
	}

	private static bool Allowed(ExternalFmSimulator.Objective[] objectives, SimulatorEntry owner, string profile, string objectiveKey, ListingTrace? trace)
	{
		if (trace == null)
		{
			goto IL_0062;
		}
		switch (trace.Mode)
		{
		case "Over":
		case "Exo":
		case "Normal":
			break;
		default:
			goto IL_0062;
		}
		bool flag = true;
		goto IL_0064;
		IL_0062:
		flag = false;
		goto IL_0064;
		IL_0064:
		if (!flag)
		{
			return objectives.Any((ExternalFmSimulator.Objective o) => o.Key == objectiveKey);
		}
		return objectives.Any((ExternalFmSimulator.Objective o) => o.Mode == trace.Mode && (o.Stat == null || (o.Stat == trace.Stat && o.Secondary == (trace.Stat2 != null))) && Applies(o, owner, profile));
	}
}
