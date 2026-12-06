using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using Jondo.ModApi;

namespace Jondo.DynamicEconomy;

/// <summary>
/// Stock d'équipements de l'HDV 1262 produit par le simulateur FM : jets craft (naturels) et jets forgés par objectif et profil,
/// suivis par annonce (famille et trace de régénération) dans equipment-family-state.json.
/// </summary>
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
    /// <summary>Ce qu'il faut pour régénérer une annonce : GID (famille), seed, mode, version du moteur et du classement.</summary>
    public sealed class ListingTrace { public int Seed { get; set; } public string Mode { get; set; }=""; public string? Profile { get; set; } public string? Stat { get; set; } public decimal? Bonus { get; set; } public string Engine { get; set; }=""; public string Classes { get; set; }=""; public decimal? Quality { get; set; } public long CreatedUnix { get; set; } public string? Stat2 { get; set; } public string? Mode2 { get; set; } public int? Bonus2 { get; set; } public int? MissingPoints { get; set; } public bool Perfect { get; set; } public string? Signature { get; set; } public bool Hunting { get; set; } public string? Rare { get; set; } public int? Element { get; set; } }
    /// <summary>Regen : annonces du plugin à retirer pour régénération (commande .regen), persistées pour reprendre après un arrêt.</summary>
    private sealed class State { public int Version { get; set; }=1; public Dictionary<int,string> Listings { get; set; }=new(); public Dictionary<int,ListingTrace> Traces { get; set; }=new(); public List<int> Regen { get; set; }=new(); }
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
    private readonly Dictionary<string,long> unavailableUntil=new();
    private readonly ExternalFmSimulator simulator;
    /// <summary>Request null : jets craft (naturels) seulement. Profiles : profils FM applicables à l'objet. Craft : coût de craft, base des prix.</summary>
    private sealed record SimulatorEntry(int Gid, long Craft, int Level, int Type, SimulatorTemplate Template, ExternalFmSimulator.Request? Request, string[] Profiles, Dictionary<int,int> Maluses, string Natural, bool Restricted = false, int[]? Elements = null)
    {
        /// <summary>Éléments de l'arme quand il y en a plusieurs ; vide sinon (aucune version à assurer).</summary>
        public int[] WeaponElements => Elements ?? Array.Empty<int>();
    }
    private sealed record RegenRequest(string Scope, HashSet<int> Gids, Settings? Policy);
    private RegenRequest? pendingRegen;
    private readonly Func<Settings>? policyLoader;
    private Dictionary<int,ResourceTemplate> eligibleTemplates = new();
    private CraftCost? craftCost;
    private volatile string status = "Stock FM en cours de démarrage.";
    private string lastReload = "configuration du démarrage";
    /// <summary>Refus du kit liés à la fiche ou au niveau : inutile de redemander avant un rechargement de politique.</summary>
    private static readonly string[] StructuralRefusals = { "OVER_EXO_INCOMPATIBLE_AVEC_FICHE", "OBJECTIF_HORS_NIVEAU", "AUCUNE_RESISTANCE_ADMISSIBLE", "OVER_MALUS_NON_ARBITRE", "AUCUN_BONUS_VITALITE_ADMISSIBLE", "SECOND_EXTRA_IMPOSSIBLE", "SOURCE_PUITS_VITALITE_NON_MODELISEE" };
    /// <summary>Lecture d'une clé de famille : jet craft, ou jet FM d'un profil et d'un objectif.</summary>
    private sealed record Slot(int Gid, bool Natural, string Profile, string Objective);
    private readonly Dictionary<string,Slot?> slotCache = new();
    private readonly ISimulatorEquipmentTemplates simulatorSource;
    private readonly Dictionary<int,SimulatorEntry> simulatorEntries = new();
    private Dictionary<int, long> craftOffers = new();
    private HashSet<int> soldGids = new();

    /// <summary>Objets vendus et annonces du stock (état de la fenêtre des réglages).</summary>
    public int ItemCount => Volatile.Read(ref soldGids).Count;
    public int ListingCount => state.Listings.Count;
    /// <summary>Objets qui reçoivent un profil (colonne « Objets » des profils).</summary>
    public int ProfileItems(string profile) => simulatorEntries.Values.Count(e => e.Profiles.Contains(profile));

    /// <summary>Vrai si l'HDV des équipements vend cet objet (lisible depuis le fil réseau).</summary>
    public bool Sells(int gid) => Volatile.Read(ref soldGids).Contains(gid);
    public long? CraftOfferPrice(int gid) => craftOffers.TryGetValue(gid, out long price) ? price : null;
    private int simulatorBatchLimit;
    private Task<Answer[]>? simulatorBatch;
    private volatile int simulatorRequests;
    private volatile int simulatorWorkers = 1;
    private double simulatorMilliseconds;
    public EquipmentFamilyStock(string directory,Settings settings,ICalibratedEquipmentMarket native,IEquipmentMarket market,MarketSeller seller,PriceReference reference,IReadOnlyList<MarketRecipe> recipes,Action<string> log,Func<Settings>? policyLoader=null,
        string? packageDirectory = null)
    {
        this.policyLoader=policyLoader;
        if(settings.RefreshSeconds<1 || settings.MaxAddsPerCycle is <1 or >100000 || settings.MaxTotalListings is <1 or >100000)throw new InvalidDataException("Invalid FM stock settings.");
        if(settings.Simulator==null)throw new InvalidDataException("The FM stock requires its simulator section.");
        this.settings=settings;this.native=native;this.market=market;this.seller=seller;this.reference=reference;this.recipes=recipes;this.log=log;
        statePath=Path.Combine(directory,"equipment-family-state.json");
        state=File.Exists(statePath)?JsonSerializer.Deserialize<State>(File.ReadAllText(statePath)) ?? throw new InvalidDataException("Invalid FM stock state."):new();
        if(state.Version!=1 || state.Listings==null)throw new InvalidDataException("Invalid FM stock state.");
        state.Traces ??= new();
        state.Regen ??= new();
        if (native is not ISimulatorEquipmentTemplates source || native is not IResourceBootstrapNative catalogue || native is not ICompleteCatalogNative houses)
            throw new InvalidOperationException("Native simulator catalogue unavailable.");
        var house = houses.CatalogHouses().Single(h => h.Id == 1262 && h.Lots.Contains(1));
        simulatorSource = source;
        simulator = new ExternalFmSimulator(settings.Simulator, packageDirectory ?? directory);
        simulatorBatchLimit = settings.MaxAddsPerCycle;
        craftCost = new CraftCost(reference, recipes);
        eligibleTemplates = catalogue.ResourceTemplates().Where(t => t.Level > 0 && t.Flags >= 0 && (t.Flags & 1028) == 1028 &&
            !t.HasBoundMarker && t.EffectsCount >= 0 && house.Types.Contains(t.Type) &&
            (house.MaxItemLevel <= 0 || t.Level <= house.MaxItemLevel)).ToDictionary(t => t.Id);
        log($"FM kit verified: {simulator.KitIdentity}; effect classes {simulator.Classes.Version} sha={simulator.Classes.Fingerprint}.");
        BuildSimulatorEntries();
    }

    /// <summary>Entrées par GID selon la politique courante (types sans FM, niveau minimal, profils) ; rappelée après rechargement.</summary>
    private void BuildSimulatorEntries()
    {
        var cfgSim = settings.Simulator!;
        simulatorEntries.Clear();
        slotCache.Clear();
        int missingPrices = 0, noFmType = 0, lowLevel = 0, unsupported = 0;
        var noFm = ExternalFmSimulator.NoFmTypes;
        // Exceptions de niveau (Gelano, boucliers de niveau 1) : FM permise sous minFmLevel pour les seuls objectifs qui les citent.
        var exceptions = cfgSim.Objectives.Where(o => o.Count > 0).SelectMany(o => o.IncludeGids).ToHashSet();
        foreach (int gid in cfgSim.AllItems ? eligibleTemplates.Keys.Order().ToArray() : cfgSim.ItemIds)
        {
            try
            {
                if (!eligibleTemplates.TryGetValue(gid, out var item)) throw new InvalidDataException("Item not tradeable in the equipment market.");
                var cost = craftCost!.Calculate(gid);
                if (cost.Cost is not > 0 || cost.Cost > long.MaxValue) { missingPrices++; continue; }
                var template = simulatorSource!.GetSimulatorTemplate(gid);
                ExternalFmSimulator.Request? request = null;
                bool restricted = item.Level < cfgSim.MinFmLevel && exceptions.Contains(gid);
                if (noFm.Contains(item.Type)) noFmType++;
                else if (item.Level < cfgSim.MinFmLevel && !restricted) lowLevel++;
                else
                {
                    try { request = ExternalFmSimulator.CreateRequest(template, 0, simulator!.Classes); }
                    catch (InvalidDataException ex) when (cfgSim.AllItems)
                    { unsupported++; log($"FM simulator craft only gid={gid}: {ex.Message}"); }
                }
                if (request == null && !cfgSim.AllItems) continue;
                var profiles = request == null ? Array.Empty<string>() : simulator!.ApplicableProfiles(request.Item);
                // Jets parfaits : tous les profils donneraient le même objet ; un seul est produit.
                if (cfgSim.PerfectRolls && profiles.Length > 1) profiles = profiles.Contains("Standard") ? new[] { "Standard" } : profiles.Take(1).ToArray();
                // Arme à dommages Neutre : une version par élément de ses caractéristiques (Force Neutre, Intelligence Feu...).
                int[]? elements = request != null && native is IEquipmentFinishing finishing && finishing.HasNeutralDamage(gid)
                    ? WeaponElements.Of(request.Item.Stats.Select(s => s.Key)) : null;
                simulatorEntries.Add(gid, new(gid, checked((long)decimal.Ceiling(cost.Cost.Value)), item.Level, item.Type, template, request, profiles,
                    ExternalFmSimulator.MinimizedMaluses(template), FamilyKey(gid, "Simulateur Naturel"), restricted && request != null,
                    elements is { Length: > 1 } ? elements : null));
            }
            catch (Exception ex) { log($"FM simulator skipped GID {gid}: {ex.GetBaseException().Message}"); }
        }
        int fmEntries = simulatorEntries.Values.Count(e => e.Request != null);
        long target = TargetTotal();
        string objectives = string.Join(',', cfgSim.Objectives.Where(o => o.Count > 0)
            .Select(o => $"{o.Key}x{o.Count}[{o.MinLevel}-{o.MaxLevel}{(o.ItemTypes.Length > 0 ? " types " + string.Join('/', o.ItemTypes) : "")}{(o.IncludeGids.Length > 0 ? " +gids " + string.Join('/', o.IncludeGids) : "")}{(o.MaxListings > 0 ? " max " + o.MaxListings : "")}]"));
        log($"FM simulator {cfgSim.Version}: catalogue={eligibleTemplates.Count}, FM={fmEntries}, craft_only={simulatorEntries.Count - fmEntries} (no_fm_type={noFmType}, below_level={lowLevel}, unsupported={unsupported}), missing_price={missingPrices}, publish={settings.Publish}.");
        log($"FM weapon elements: weapons={simulatorEntries.Values.Count(e => e.WeaponElements.Length > 1)}, versions={simulatorEntries.Values.Sum(e => e.WeaponElements.Length)}, potion={WeaponElements.PotionPercent}%; rare rolls from level {cfgSim.Pricing.QualityMinLevel}: perfect={cfgSim.Tuning.PerfectChance:P1}, near_perfect={cfgSim.Tuning.NearPerfectChance:P1}; rules={(simulator!.KitRules() == null ? "kit" : "server")}.");
        log($"FM stock policy: craft={cfgSim.CraftStock}/GID, min_fm_per_item={cfgSim.MinFmListingsPerItem}, perfect={cfgSim.PerfectRolls}, profiles={string.Join(',', cfgSim.Profiles.Select(p => $"{p}:{simulatorEntries.Values.Count(e => e.Profiles.Contains(p))}"))}, objectives={objectives}, target={target}, cap={settings.MaxTotalListings}, max_age_hours={cfgSim.MaxListingAgeHours}.");
        if (target > settings.MaxTotalListings) log($"FM stock policy warning: target {target} exceeds maxTotalListings {settings.MaxTotalListings}; some GIDs will stay below target.");
        Volatile.Write(ref soldGids, simulatorEntries.Keys.ToHashSet());
    }

    /// <summary>Objectifs actifs : nombre d'exemplaires positif, plus le complément du minimum de jets FM.</summary>
    private ExternalFmSimulator.Objective[] ActiveObjectives()
    {
        var cfg = settings.Simulator!;
        var active = cfg.Objectives.Where(o => o.Count > 0).ToArray();
        // Complément « jets FM simples » du minimum par objet, sauf si la configuration définit déjà un objectif Normal.
        // Jets parfaits : le complément de jets FM simples donnerait des copies identiques du jet parfait.
        return !cfg.PerfectRolls && cfg.MinFmListingsPerItem > 0 && active.All(o => o.Key != FillObjective.Key)
            ? active.Append(FillObjective).ToArray() : active;
    }

    /// <summary>Objectif interne du minimum de jets FM par objet : jets FM simples, nombre propre à chaque objet et profil.</summary>
    private static readonly ExternalFmSimulator.Objective FillObjective = new() { Mode = "Normal", Count = 0, Status = "minimum FM" };
    private readonly Dictionary<int, int> assuredCache = new();

    /// <summary>Exemplaires visés d'un objectif pour un objet et un profil (le complément varie d'un objet à l'autre).</summary>
    private int CountFor(ExternalFmSimulator.Objective o, SimulatorEntry entry, string profile, long now)
    {
        if (!ReferenceEquals(o, FillObjective)) return o.Count;
        int fill = FillCount(entry, profile, now);
        // Arme à plusieurs éléments : au moins une version par élément dans chaque profil, complétée en jets FM simples.
        if (entry.WeaponElements.Length > 1 && entry.Request != null && Applies(FillObjective, entry, profile) &&
            unavailableUntil.GetValueOrDefault($"{entry.Gid}|{profile}|{FillObjective.Key}") <= now)
            fill = Math.Max(fill, entry.WeaponElements.Length - ProfileAssured(entry, profile, now));
        return fill;
    }

    /// <summary>Jets FM d'un profil assurés par les objectifs non plafonnés, applicables et non refusés (complément exclu).</summary>
    private int ProfileAssured(SimulatorEntry entry, string profile, long now) =>
        settings.Simulator!.Objectives.Where(o => o.Count > 0 && o.MaxListings <= 0 && o.Share <= 0 && Applies(o, entry, profile) &&
            unavailableUntil.GetValueOrDefault($"{entry.Gid}|{profile}|{o.Key}") <= now).Sum(o => o.Count);

    /// <summary>Jets FM assurés par les objectifs non plafonnés, applicables et non refusés pour cet objet (complément exclu).</summary>
    private int AssuredFm(SimulatorEntry entry, long now)
    {
        if (assuredCache.TryGetValue(entry.Gid, out int cached)) return cached;
        var cfg = settings.Simulator!;
        int fm = 0;
        if (entry.Request != null)
            foreach (string profile in entry.Profiles)
            {
                foreach (var o in cfg.Objectives)
                    if (o.Count > 0 && o.MaxListings <= 0 && o.Share <= 0 && Applies(o, entry, profile) && unavailableUntil.GetValueOrDefault($"{entry.Gid}|{profile}|{o.Key}") <= now)
                        fm += o.Count;
            }
        return assuredCache[entry.Gid] = fm;
    }

    /// <summary>Profils d'un objet qui peuvent recevoir le complément (objet forgemageable, non restreint, complément non refusé).</summary>
    private string[] FillProfiles(SimulatorEntry entry, long now) =>
        entry.Profiles.Where(p => Applies(FillObjective, entry, p) && unavailableUntil.GetValueOrDefault($"{entry.Gid}|{p}|{FillObjective.Key}") <= now).ToArray();

    /// <summary>Complément de jets FM simples pour un profil : manque au minimum, réparti entre les profils admis.</summary>
    private int FillCount(SimulatorEntry entry, string profile, long now)
    {
        var cfg = settings.Simulator!;
        if (cfg.MinFmListingsPerItem <= 0) return 0;
        int deficit = Math.Max(0, cfg.MinFmListingsPerItem - AssuredFm(entry, now));
        if (deficit == 0) return 0;
        var profiles = FillProfiles(entry, now);
        int index = Array.IndexOf(profiles, profile);
        if (index < 0) return 0;
        return deficit / profiles.Length + (index < deficit % profiles.Length ? 1 : 0);
    }

    /// <summary>Jets craft visés : CraftStock ; un objet sans complément FM possible monte jusqu'au minimum en jets craft.</summary>
    private int CraftTarget(SimulatorEntry entry, long now)
    {
        var cfg = settings.Simulator!;
        // Jets parfaits : les jets « craft » sont les exemplaires du jet parfait.
        if (cfg.PerfectRolls) return cfg.PerfectCopies;
        if (cfg.MinFmListingsPerItem <= cfg.CraftStock || FillProfiles(entry, now).Length > 0) return cfg.CraftStock;
        return Math.Max(cfg.CraftStock, cfg.MinFmListingsPerItem - AssuredFm(entry, now));
    }

    /// <summary>Plafond d'annonces d'un objectif : maxListings, et/ou part (share) des objets auxquels il s'applique ; 0 = aucun.</summary>
    private long EffectiveCap(ExternalFmSimulator.Objective o)
    {
        if (o.MaxListings <= 0 && o.Share <= 0) return 0;
        long cap = o.MaxListings > 0 ? o.MaxListings : long.MaxValue;
        if (o.Share > 0)
        {
            int gids = simulatorEntries.Values.Count(e => e.Request != null && e.Profiles.Any(p => Applies(o, e, p)));
            cap = Math.Min(cap, (long)Math.Ceiling(gids * o.Share));
        }
        return Math.Max(cap, 0);
    }

    /// <summary>Stock visé (estimation, avant refus éventuels du kit) : jets craft, plus jets FM, objectifs plafonnés.</summary>
    private long TargetTotal()
    {
        var cfg = settings.Simulator!;
        long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        assuredCache.Clear();
        long craftTarget = simulatorEntries.Values.Sum(e => (long)CraftTarget(e, now));
        var fm = simulatorEntries.Values.Where(e => e.Request != null).ToArray();
        return craftTarget + ActiveObjectives().Sum(o =>
        {
            long wanted = fm.Sum(e => e.Profiles.Where(p => Applies(o, e, p)).Sum(p => (long)CountFor(o, e, p, now)));
            long cap = EffectiveCap(o);
            return cap > 0 ? Math.Min(wanted, cap) : wanted;
        });
    }

    /// <summary>
    /// Commande de chat .regen, appelée sur le fil réseau : valide la demande (et la configuration) puis la confie au prochain cycle.
    /// </summary>
    public string RequestRegen(string arguments)
    {
        string[] words = arguments.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        string first = words.Length == 0 ? "all" : words[0].ToLowerInvariant();
        if (first is "status" or "etat" or "état") return status;
        var gids = new HashSet<int>();
        string scope = first;
        if (words.All(w => int.TryParse(w, NumberStyles.None, CultureInfo.InvariantCulture, out _)))
        {
            foreach (string w in words) gids.Add(int.Parse(w, CultureInfo.InvariantCulture));
            scope = "gid";
        }
        else if (first is not ("all" or "tout" or "fm" or "craft" or "reload" or "stop") || words.Length > 1)
            return $"Argument inconnu « {arguments} ». Tapez .economy help.";
        Settings? policy = null;
        if (scope != "stop" && policyLoader != null)
        {
            try
            {
                policy = policyLoader();
                if (policy.MaxAddsPerCycle is < 1 or > 100000 || policy.MaxTotalListings is < 1 or > 100000)
                    throw new InvalidDataException("maxAddsPerCycle ou maxTotalListings hors limites.");
                ExternalFmSimulator.Validate(policy.Simulator ?? throw new InvalidDataException("Simulator section missing."));
                simulator.CheckProfiles(policy.Simulator);
                settings.Simulator!.ApplyPolicyCheck(policy.Simulator);
            }
            catch (Exception ex) { return $"Configuration refusée, rien n'est fait : {ex.GetBaseException().Message}"; }
        }
        Volatile.Write(ref pendingRegen, new RegenRequest(scope, gids, policy));
        return scope switch
        {
            "reload" => "Rechargement de la politique demandé ; les annonces devenues non conformes seront remplacées.",
            "stop" => "Arrêt demandé : la file de régénération sera vidée.",
            "gid" => $"Régénération demandée pour GID {string.Join(',', gids)} (politique rechargée). Suivi : .economy status.",
            _ => $"Régénération « {scope} » demandée (politique rechargée). Suivi : .economy status."
        };
    }

    /// <summary>Applique une demande .regen au début d'un cycle, hors lot en cours du kit.</summary>
    private void ApplyRegen(RegenRequest request, long now)
    {
        if (request.Policy != null)
        {
            settings.Simulator!.ApplyPolicy(request.Policy.Simulator!);
            settings.MaxAddsPerCycle = request.Policy.MaxAddsPerCycle; settings.MaxTotalListings = request.Policy.MaxTotalListings;
            simulatorBatchLimit = settings.MaxAddsPerCycle;
            unavailableUntil.Clear(); seedFailures.Clear(); diagnostics = new();
            BuildSimulatorEntries();
            lastReload = DateTimeOffset.FromUnixTimeSeconds(now).ToLocalTime().ToString("dd/MM HH:mm:ss", CultureInfo.InvariantCulture);
            pageDirty = true;
        }
        if (request.Scope == "stop") { state.Regen.Clear(); Save(); log("FM regen: queue cleared."); return; }
        if (request.Scope == "reload") { log("FM regen: policy reloaded."); return; }
        var queued = state.Regen.ToHashSet();
        foreach (var (id, family) in state.Listings)
        {
            var slot = SlotOf(family);
            bool match = request.Scope switch
            {
                "fm" => slot is { Natural: false },
                "craft" => slot is { Natural: true },
                "gid" => slot != null && request.Gids.Contains(slot.Gid),
                _ => true
            };
            if (match) queued.Add(id);
        }
        state.Regen = queued.Order().ToList();
        Save();
        log($"FM regen requested: scope={request.Scope}{(request.Gids.Count > 0 ? " gids=" + string.Join(',', request.Gids) : "")}, queued={state.Regen.Count}, policy_reloaded={request.Policy != null}.");
    }
    private void Save()
    {
        string tmp=statePath+".tmp";File.WriteAllText(tmp,JsonSerializer.Serialize(state));File.Move(tmp,statePath,true);
    }
    /// <summary>Un jet du vendeur vient d'être acheté : la prochaine étape remplace aussitôt. Appelable depuis le fil réseau.</summary>
    public void RequestRestock() => Volatile.Write(ref restockRequested, 1);
    /// <summary>Appelé quand un lot du kit est prêt, pour publier sans attendre le cycle suivant.</summary>
    public Action? BatchReady { get; set; }
    /// <summary>Un lot du kit est en cours : le stock ne doit pas être reconstruit maintenant.</summary>
    public bool Busy => simulatorBatch is { IsCompleted: false };

    private readonly CancellationTokenSource stopping = new();

    /// <summary>Arrêt du mod : interrompt le lot du simulateur (ses processus Python sont tués) et l'attend au plus <paramref name="timeout"/>.</summary>
    public bool Stop(TimeSpan timeout)
    {
        stopping.Cancel();
        try { return simulatorBatch?.Wait(timeout) ?? true; }
        catch (AggregateException) { return true; }
    }
    private int restockRequested;

    public void Step(long now)
    {
        if(simulatorBatch is { IsCompleted: false })return;
        bool forced = Interlocked.Exchange(ref restockRequested, 0) == 1;
        if(!forced && (now<nextRun || (ran&&!settings.Renew&&simulatorBatch==null)))return;
        nextRun=now+settings.RefreshSeconds;
        var listings=native.EquipmentListings(1262,seller.AccountId).ToList();
        var ids=listings.Select(x=>x.Id).ToHashSet();
        var removed=state.Listings.Keys.Where(id=>!ids.Contains(id)).ToArray();
        foreach(int id in removed){state.Listings.Remove(id);state.Traces.Remove(id);}
        foreach(int id in state.Traces.Keys.Where(id=>!state.Listings.ContainsKey(id)).ToArray())state.Traces.Remove(id);
        if(removed.Length>0)Save();
        StepSimulator(listings, now);
        var offers = new Dictionary<int, long>();
        if (settings.Publish)
            foreach (var listing in listings)
            {
                if (!state.Traces.TryGetValue(listing.Id, out var trace) || trace.Mode != "Natural" || trace.Rare != null) continue;
                if (!offers.TryGetValue(listing.ItemId, out long price) || listing.Price < price)
                    offers[listing.ItemId] = listing.Price;
            }
        craftOffers = offers;
    }

    private string FamilyKey(int gid, string profile) =>
        JsonSerializer.Serialize(new FamilyKey(gid, profile, 0, "none", settings.Simulator!.Version));

    /// <summary>
    /// « Simulateur Naturel » : jet craft. « FM|profil|objectif » : jet forgé. « Simulateur Normal » : ancien jet Normal du profil Standard.
    /// La version du kit n'intervient pas : une annonce reste comptée après un changement de version.
    /// </summary>
    private Slot? SlotOf(string family)
    {
        if (slotCache.TryGetValue(family, out var cached)) return cached;
        Slot? slot = null;
        try
        {
            var key = JsonSerializer.Deserialize<FamilyKey>(family);
            if (key != null)
            {
                if (key.Profile == "Simulateur Naturel") slot = new(key.Gid, true, "", "");
                else if (key.Profile == "Simulateur Normal") slot = new(key.Gid, false, "Standard", "Normal");
                else if (key.Profile.StartsWith("FM|", StringComparison.Ordinal) && key.Profile.Split('|') is { Length: 3 } parts)
                    slot = new(key.Gid, false, parts[1], parts[2]);
            }
        }
        catch (JsonException) { }
        slotCache[family] = slot;
        return slot;
    }

    private void StepSimulator(List<EquipmentListing> listings, long now)
    {
        var cfg = settings.Simulator!;
        if (simulatorBatch == null && Interlocked.Exchange(ref pendingRegen, null) is { } request) ApplyRegen(request, now);
        if (startupPurge == null)
        {
            // Démarrage : annonces du vendeur inconnues de l'état (lot coupé par un arrêt brutal), ou toutes si regenerateOnStartup.
            var known = state.Listings.Keys.ToHashSet();
            startupPurge = listings.Where(l => cfg.RegenerateOnStartup || !known.Contains(l.Id)).Select(l => l.Id).ToHashSet();
            log($"FM startup cleanup: {(cfg.RegenerateOnStartup ? "full regeneration" : "unknown listings only")}, to_withdraw={startupPurge.Count}, known={known.Count}, seller_listings={listings.Count}.");
        }
        assuredCache.Clear();
        var objectives = ActiveObjectives();
        // Stock suivi par GID : jets craft, et jets FM par profil et objectif.
        var craft = new Dictionary<int,int>();
        var forged = new Dictionary<(int Gid, string Profile, string Objective),int>();
        var elementCounts = new Dictionary<(int Gid, string Profile), Dictionary<int,int>>();
        var nonCompliant = new List<int>();
        var expired = new List<int>();
        foreach (var (id, family) in state.Listings)
        {
            var slot = SlotOf(family);
            if (slot == null) continue;
            var trace = state.Traces.GetValueOrDefault(id);
            // Rotation : âge propre à l'objectif (exo PO sporadique...) ou réglage général.
            string objectiveKey = slot.Natural ? "" : VariantKey(objectives, slot.Objective, trace);
            int maxAge = !slot.Natural && objectives.FirstOrDefault(o => o.Key == objectiveKey) is { MaxAgeHours: > 0 } aged ? aged.MaxAgeHours : cfg.MaxListingAgeHours;
            if (maxAge > 0 && trace is { CreatedUnix: > 0 } && trace.CreatedUnix < now - maxAge * 3600L) expired.Add(id);
            // Bascule jets parfaits / jets réalistes : les annonces de l'autre mode sont remplacées.
            if ((trace?.Perfect == true) != cfg.PerfectRolls) nonCompliant.Add(id);
            // Signature ou arme de chasse qui ne correspondent plus aux réglages : l'annonce est remplacée.
            else if (trace != null && native is IEquipmentFinishing finishing &&
                (trace.Signature != cfg.Signature.Wanted || trace.Hunting != (cfg.Hunting.Applies(trace.Seed) && finishing.IsWeapon(slot.Gid))))
                nonCompliant.Add(id);
            // Jet rare (parfait, presque parfait) : décidé par la seed et les chances réglées ; un changement de chance remplace l'annonce.
            else if (slot.Natural && trace != null && !cfg.PerfectRolls && simulatorEntries.TryGetValue(slot.Gid, out var naturalOwner) &&
                trace.Rare != RareRolls.Draw(trace.Seed, naturalOwner.Level, naturalOwner.Request != null, cfg))
                nonCompliant.Add(id);
            // Élément d'arme hors des éléments de l'objet (classement modifié) : l'annonce est remplacée.
            else if (!slot.Natural && trace?.Element is { } element && simulatorEntries.TryGetValue(slot.Gid, out var armed) && !armed.WeaponElements.Contains(element))
                nonCompliant.Add(id);
            if (slot.Natural) { craft[slot.Gid] = craft.GetValueOrDefault(slot.Gid) + 1; continue; }
            var counts = elementCounts.TryGetValue((slot.Gid, slot.Profile), out var known) ? known : elementCounts[(slot.Gid, slot.Profile)] = new();
            int listed = trace?.Element ?? WeaponElements.Neutral;
            counts[listed] = counts.GetValueOrDefault(listed) + 1;
            var key = (slot.Gid, slot.Profile, objectiveKey);
            forged[key] = forged.GetValueOrDefault(key) + 1;
            // Non conforme : objet sans FM (trophée, Dofus...), profil retiré ou non applicable, ou contenu qu'aucun objectif actif
            // n'autorise. Le contenu se lit dans la trace (mode et caractéristique réellement produits, par exemple un over de
            // résistance quand seul l'over Vitalité est permis) ; à défaut de trace, la clé de l'objectif fait foi.
            if (simulatorEntries.TryGetValue(slot.Gid, out var owner) &&
                (owner.Request == null || !owner.Profiles.Contains(slot.Profile) || !Allowed(objectives, owner, slot.Profile, slot.Objective, trace)))
                nonCompliant.Add(id);
        }
        state.Regen.RemoveAll(id => !state.Listings.ContainsKey(id));
        var perObjective = forged.GroupBy(x => x.Key.Objective).ToDictionary(g => g.Key, g => g.Sum(x => x.Value));
        var caps = objectives.ToDictionary(o => o.Key, EffectiveCap);
        // Une annonce que la politique n'autorise plus (configuration modifiée) est toujours remplacée : c'est ainsi qu'un changement s'applique.
        startupPurge.IntersectWith(listings.Select(l => l.Id));
        var withdrawals = startupPurge.Concat(nonCompliant).Concat(expired).Concat(state.Regen).Distinct().Order().ToArray();
        if (withdrawals.Length > 0 && simulatorBatch == null && native is ISyntheticListingControl control)
        {
            var byId = listings.ToDictionary(l => l.Id);
            int withdrawn = 0;
            void Forget(int id) { state.Listings.Remove(id); state.Traces.Remove(id); state.Regen.Remove(id); startupPurge.Remove(id); }
            if (native is ISyntheticListingBatchControl batchControl)
            {
                var chunk = new List<MarketListing>();
                foreach (int id in withdrawals.Take(settings.MaxAddsPerCycle))
                    if (byId.TryGetValue(id, out var l)) chunk.Add(new MarketListing(id, l.ItemId, 1, l.Price)); else { state.Regen.Remove(id); startupPurge.Remove(id); }
                try
                {
                    var done = batchControl.RemoveListings(1262, seller, chunk);
                    foreach (int id in done) { Forget(id); listings.Remove(byId[id]); }
                    withdrawn = done.Count;
                }
                catch (Exception ex) { log($"FM batch withdrawal failed: {ex.GetBaseException().Message}"); }
            }
            else foreach (int id in withdrawals.Take(settings.MaxAddsPerCycle))
            {
                if (!byId.TryGetValue(id, out var listing)) { state.Regen.Remove(id); startupPurge.Remove(id); continue; }
                try
                {
                    control.RemoveUnpricedListing(1262, seller, new MarketListing(id, listing.ItemId, 1, listing.Price));
                    state.Listings.Remove(id); state.Traces.Remove(id); state.Regen.Remove(id); startupPurge.Remove(id); listings.Remove(listing);
                    withdrawn++;
                }
                catch (Exception ex) { log($"FM listing {id} not withdrawn: {ex.GetBaseException().Message}"); break; }
            }
            Save();
            log($"FM policy migration: withdrawn={withdrawn}, remaining={withdrawals.Length - withdrawn} (non_compliant={nonCompliant.Count}, expired={expired.Count}, regen={state.Regen.Count}, startup={startupPurge.Count}).");
            UpdateStatus(craft, forged, $"retraits en cours : {withdrawals.Length - withdrawn} restants");
            return;
        }
        int remaining = settings.MaxTotalListings - state.Listings.Count;
        if (simulatorBatch == null)
        {
            var batch = new List<(SimulatorEntry Entry, int Seed, string Profile, ExternalFmSimulator.Objective? Objective, int? Element)>();
            int? NextElement(SimulatorEntry entry, string profile)
            {
                if (entry.WeaponElements.Length <= 1) return null;
                var counts = elementCounts.TryGetValue((entry.Gid, profile), out var known) ? known : elementCounts[(entry.Gid, profile)] = new();
                int element = entry.WeaponElements.MinBy(e => counts.GetValueOrDefault(e));
                counts[element] = counts.GetValueOrDefault(element) + 1;
                return element;
            }
            int limit = Math.Max(0, Math.Min(remaining, simulatorBatchLimit));
            // Objectifs plafonnés (sporadiques) : les places libres sont tirées au hasard parmi tous les objets et profils admis.
            var capped = new CapSelection();
            foreach (var o in objectives.Where(o => caps.GetValueOrDefault(o.Key) > 0))
                    capped.Choose(o.Key, simulatorEntries.Values.Where(e => e.Request != null)
                        .SelectMany(e => e.Profiles.Where(p => Applies(o, e, p) && unavailableUntil.GetValueOrDefault($"{e.Gid}|{p}|{o.Key}") <= now &&
                            forged.GetValueOrDefault((e.Gid, p, o.Key)) < o.Count).Select(p => (e.Gid, p))),
                        (int)Math.Min(int.MaxValue, caps[o.Key] - perObjective.GetValueOrDefault(o.Key)));
            foreach (var entry in simulatorEntries.Values)
            {
                if (batch.Count >= limit) break;
                int craftTarget = CraftTarget(entry, now);
                for (int i = craft.GetValueOrDefault(entry.Gid); i < craftTarget && batch.Count < limit; i++)
                    batch.Add((entry, RandomNumberGenerator.GetInt32(int.MaxValue), "", null, null));
                if (entry.Request == null) continue;
                foreach (string profile in entry.Profiles)
                    foreach (var o in objectives)
                    {
                        if (!Applies(o, entry, profile) || !capped.Allows(o, entry.Gid, profile) || unavailableUntil.GetValueOrDefault($"{entry.Gid}|{profile}|{o.Key}") > now) continue;
                        int count = CountFor(o, entry, profile, now);
                        for (int i = forged.GetValueOrDefault((entry.Gid, profile, o.Key)); i < count && batch.Count < limit; i++)
                            batch.Add((entry, RandomNumberGenerator.GetInt32(int.MaxValue), profile, o, NextElement(entry, profile)));
                    }
            }
            if (batch.Count > 0)
            {
                var snapshot = batch.ToArray();
                var tuning = cfg.Tuning.ToKit();
                var rules = simulator!.KitRules();
                simulatorBatch = Task.Run(async () =>
                {
                    var fm = snapshot.Where(x => x.Objective != null).ToArray();
                    var requests = fm.Select(x => x.Entry.Request! with { Seed = x.Seed, Mode = x.Objective!.Mode, Stat = x.Objective.Stat, Profile = x.Profile, Second = x.Objective.Secondary ? true : null, Tuning = tuning, Families = simulator!.CustomFamilies(x.Profile), Rules = rules }).ToArray();
                    var clock = Stopwatch.StartNew();
                    // Kit en parallèle : le moteur Python est mono-cœur ; un processus par part, ordre des réponses conservé.
                    int workers = requests.Length < 400 ? 1 : Math.Clamp(Environment.ProcessorCount - 2, 1, 8);
                    simulatorWorkers = workers;
                    // Lot sans demande au kit (jets craft seuls) : aucune part, la taille d'une part n'est jamais nulle.
                    var parts = requests.Length == 0 ? Array.Empty<ExternalFmSimulator.Request[]>() : requests.Chunk((requests.Length + workers - 1) / workers).ToArray();
                    var results = requests.Length == 0 ? Array.Empty<ExternalFmSimulator.Result>()
                        : (await Task.WhenAll(parts.Select(part => simulator!.GenerateAsync(part, stopping.Token)))).SelectMany(r => r).ToArray();
                    simulatorRequests = requests.Length;
                    simulatorMilliseconds = clock.Elapsed.TotalMilliseconds;
                    // L'objectif demandé accompagne chaque réponse, y compris en cas de refus du kit.
                    var answered = results.Select((r, i) => new Answer(r with { Profile = fm[i].Profile }, fm[i].Objective!.Key, fm[i].Element));
                    return answered.Concat(snapshot.Where(x => x.Objective == null)
                        .Select(x => new Answer(new ExternalFmSimulator.Result(x.Entry.Gid, x.Seed, null, null, "Natural", null), "", null))).ToArray();
                });
                simulatorBatch.ContinueWith(_ => { Volatile.Write(ref restockRequested, 1); BatchReady?.Invoke(); }, TaskScheduler.Default);
                UpdateStatus(craft, forged, $"génération en cours : lot de {batch.Count}");
            }
            else { ran = true; UpdateStatus(craft, forged, "stock complet (hors refus du kit)"); }
            return;
        }

        var finished = simulatorBatch;
        simulatorBatch = null;
        ran = true;
        double buildMilliseconds = 0, publishMilliseconds = 0;
        int built = 0, published = 0, refused = 0, failures = 0;
        var timer = new Stopwatch();
        var byKey = objectives.ToDictionary(o => o.Key);
        // Annonces prêtes, publiées ensuite d'un coup ; les compteurs les comptent déjà pour ne pas dépasser les objectifs.
        var ready = new List<(SimulatorEntry Entry, ExternalFmSimulator.Result Result, string Objective, string Family, GeneratedEquipment Item, long Price, ListingTrace Trace, int? Missing)>();
        var lines = new List<string>();
        try
        {
            foreach (var (result, objective, element) in finished.GetAwaiter().GetResult())
            {
                if (!simulatorEntries.TryGetValue(result.Gid, out var entry)) continue;
                bool natural = result.Mode == "Natural";
                if (remaining <= 0) break;
                var forgedKey = (entry.Gid, result.Profile ?? "", objective);
                int wanted = natural ? CraftTarget(entry, now) : byKey.TryGetValue(objective, out var wantedObjective) ? CountFor(wantedObjective, entry, result.Profile ?? "", now) : 0;
                if ((natural ? craft.GetValueOrDefault(entry.Gid) : forged.GetValueOrDefault(forgedKey)) >= wanted) continue;
                if (!natural && caps.GetValueOrDefault(objective) is > 0 and var cap && perObjective.GetValueOrDefault(objective) >= cap) continue;
                string unavailableKey = $"{entry.Gid}|{result.Profile}|{objective}";
                if (!natural && result.Error != null)
                {
                    // Refus lié à la fiche ou au niveau (règle ou limite du kit) : plus redemandé avant le prochain rechargement.
                    // Autre refus (aucun jet pour cette seed) : nouvelle seed au lot suivant, au plus SeedAttempts fois de suite.
                    refused++;
                    bool structural = StructuralRefusals.Any(code => result.Error.Contains(code, StringComparison.Ordinal));
                    int attempts = seedFailures[unavailableKey] = seedFailures.GetValueOrDefault(unavailableKey) + 1;
                    if (structural || attempts >= SeedAttempts) unavailableUntil[unavailableKey] = long.MaxValue;
                    diagnostics.Refusal(Code(result.Error), objective, result.Gid);
                    lines.Add($"FM objective refused gid={result.Gid} profile={result.Profile} objective={objective}{(structural ? " (rule, until reload)" : attempts >= SeedAttempts ? $" ({attempts} seeds, until reload)" : "")}: {result.Error}");
                    continue;
                }
                GeneratedEquipment? item = null;
                bool perfect = cfg.PerfectRolls;
                string? rareKind = null;
                int rareMissing = 0;
                try
                {
                    timer.Restart();
                    if (natural && perfect)
                    {
                        var values = ExternalFmSimulator.PerfectValues(entry.Template, simulator!.Classes);
                        foreach (var (effect, value) in entry.Maluses) values[effect] = value;
                        item = native.PreparePlannedEquipment(result.Gid, result.Seed, entry.Template.Lines.Select(l => l.Line).ToArray(), values);
                    }
                    else if (natural && RareRolls.Draw(result.Seed, entry.Level, entry.Request != null, cfg) is { } rare)
                    {
                        var values = RareRolls.Values(entry.Template, simulator!.Classes, rare, result.Seed, cfg.Pricing.NearPerfectMaxMissingPoints, out rareMissing);
                        foreach (var (effect, value) in entry.Maluses) values[effect] = value;
                        item = native.PreparePlannedEquipment(result.Gid, result.Seed, entry.Template.Lines.Select(l => l.Line).ToArray(), values);
                        rareKind = rare;
                    }
                    else if (natural) item = simulatorSource!.PrepareNaturalEquipment(result.Gid, result.Seed);
                    else
                    {
                        var template = entry.Template;
                        var plan = ExternalFmSimulator.ValidateForged(template, result, simulator!.Classes);
                        foreach (var (effect, value) in entry.Maluses) plan.Values[effect] = value;
                        if (perfect)
                            foreach (var (effect, value) in ExternalFmSimulator.PerfectValues(template, simulator!.Classes))
                                if (!plan.OverEffects.Contains(effect)) plan.Values[effect] = value;
                        var templateLines = template.Lines.Select(l => l.Line).ToArray();
                        item = native is IForgedEquipmentMarket forge
                            ? forge.PrepareForgedEquipment(result.Gid, result.Seed, templateLines, plan.Values, plan.OverEffects, plan.AddedEffects)
                            : plan.OverEffects.Count == 0 && plan.AddedEffects.Count == 0
                                ? native.PreparePlannedEquipment(result.Gid, result.Seed, templateLines, plan.Values)
                                : throw new InvalidOperationException("Native adapter cannot build over/exo items.");
                    }
                    // Finitions par l'hôte : signature d'artisan, arme de chasse (armes seulement).
                    bool hunting = false;
                    if (native is IEquipmentFinishing finish)
                    {
                        hunting = cfg.Hunting.Applies(result.Seed) && finish.IsWeapon(result.Gid);
                        item = finish.Finish(item, cfg.Signature.Wanted, hunting, element);
                    }
                    buildMilliseconds += timer.Elapsed.TotalMilliseconds; built++;
                    string mode = natural ? "Natural" : result.Mode!;
                    string family = natural ? entry.Natural : FamilyKey(entry.Gid, $"FM|{result.Profile}|{objective}");
                    int? missing = natural ? rareKind != null ? rareMissing : null : perfect ? 0 : ExternalFmSimulator.MissingPoints(entry.Request!.Item, result);
                    decimal? quality = natural ? ExternalFmSimulator.NaturalQuality(entry.Template, item.SerializedEffects) : result.Quality;
                    // Jets parfaits : prix de la catégorie de l'objectif, sans la catégorie « parfait » (sinon tout l'HDV serait à ce prix).
                    long price = cfg.Pricing.Price(entry.Craft, entry.Level, mode, natural ? null : result.Stat, perfect ? null : missing, natural ? null : result.Secondary, quality, natural ? null : result.Bonus, natural ? null : simulator!.ExtraWeight(result), perfect);
                    if (!settings.Publish)
                    {
                        lines.Add($"FM simulator preview gid={result.Gid} seed={result.Seed} mode={mode} profile={result.Profile ?? "-"} price={price} effects={item.SerializedEffects}.");
                        market.DiscardEquipment(item);
                        continue;
                    }
                    var trace = new ListingTrace { Seed = result.Seed, Mode = mode, Signature = native is IEquipmentFinishing ? cfg.Signature.Wanted : null, Hunting = hunting, Engine = natural ? "jondo-native" : cfg.Version,
                        Classes = natural ? "" : $"{simulator!.Classes.Version}:{simulator.Classes.Fingerprint}", Quality = natural ? null : result.Quality,
                        Profile = natural ? null : result.Profile, Stat = result.Stat, Bonus = result.Bonus, CreatedUnix = now,
                        Stat2 = result.Secondary?.Stat, Mode2 = result.Secondary?.Mode, Bonus2 = result.Secondary?.Bonus, MissingPoints = missing, Perfect = perfect, Rare = rareKind, Element = element };
                    ready.Add((entry, result, objective, family, item, price, trace, missing));
                    if (natural) craft[entry.Gid] = craft.GetValueOrDefault(entry.Gid) + 1;
                    else { forged[forgedKey] = forged.GetValueOrDefault(forgedKey) + 1; perObjective[objective] = perObjective.GetValueOrDefault(objective) + 1; seedFailures.Remove(unavailableKey); }
                    remaining--;
                }
                catch (Exception ex)
                {
                    failures++;
                    if (item != null) market.DiscardEquipment(item);
                    lines.Add($"FM simulator GID {result.Gid} failed: {ex.GetBaseException().Message}");
                    diagnostics.Failure(ex.GetBaseException().Message, objective, result.Gid);
                    // Erreur du plugin ou du serveur, pas une règle : pause fixe pour ne pas boucler, signalée dans la page.
                    if (!natural) unavailableUntil[unavailableKey] = now + 600;
                }
            }

            if (ready.Count > 0)
            {
                timer.Restart();
                IReadOnlyList<int> ids;
                try
                {
                    ids = native is IBulkEquipmentMarket bulkMarket
                        ? bulkMarket.PublishEquipmentBatch(1262, seller, ready.Select(r => new EquipmentToPublish(r.Item, r.Price)).ToArray())
                        : ready.Select(r => native.PublishTrackedEquipment(1262, seller, r.Item, r.Price)).ToArray();
                }
                catch (Exception ex)
                {
                    // Une partie a pu être publiée sans que ses identifiants soient connus : nouveau contrôle des annonces inconnues au prochain cycle.
                    startupPurge = null;
                    failures += ready.Count;
                    diagnostics.Failure("Publication groupée : " + ex.GetBaseException().Message, "", ready[0].Entry.Gid);
                    throw;
                }
                finally { foreach (var r in ready) market.DiscardEquipment(r.Item); }
                if (ids.Count != ready.Count || ids.Any(id => id <= 0)) { startupPurge = null; throw new InvalidOperationException("Publication identities uncertain; unknown listings will be withdrawn."); }
                publishMilliseconds = timer.Elapsed.TotalMilliseconds;
                for (int i = 0; i < ready.Count; i++)
                {
                    var (entry, result, objective, family, item, price, trace, missing) = ready[i];
                    state.Listings[ids[i]] = family;
                    state.Traces[ids[i]] = trace;
                    listings.Add(new EquipmentListing(ids[i], item.ItemId, price, item.SerializedEffects));
                    published++;
                    lines.Add($"FM simulator listed id={ids[i]} gid={result.Gid} seed={result.Seed} mode={trace.Mode} profile={result.Profile ?? "-"} target={result.Stat ?? "-"} bonus={result.Bonus?.ToString(CultureInfo.InvariantCulture) ?? "-"}{(result.Secondary is { } s2 ? $" second={s2.Mode}:{s2.Stat}+{s2.Bonus}" : "")}{(trace.Rare != null ? $" rare={trace.Rare}" : "")}{(trace.Element is { } el ? $" element={WeaponElements.Name(el)}" : "")} q={result.Quality?.ToString(CultureInfo.InvariantCulture) ?? ""} missing={missing?.ToString(CultureInfo.InvariantCulture) ?? "-"} craft={entry.Craft} price={price} effects={item.SerializedEffects}.");
                }
            }
            timer.Restart();
            if (settings.Publish) Save();
            else nextRun = now + 300;
            double saveMilliseconds = timer.Elapsed.TotalMilliseconds;
            lines.Add(string.Create(CultureInfo.InvariantCulture,
                $"FM simulator batch timing: kit_requests={simulatorRequests} kit_workers={simulatorWorkers} kit_ms={simulatorMilliseconds:0} built={built} build_ms={buildMilliseconds:0} published={published} publish_ms={publishMilliseconds:0} bulk={(native is IBulkEquipmentMarket { BulkTransactions: true })} state_save_ms={saveMilliseconds:0} kit_refused={refused} failures={failures}."));
            log(string.Join('\n', lines));
            UpdateStatus(craft, forged, $"dernier lot : {published} publiés, {refused} refusés par le kit, {failures} échecs");
            if (published > 0 && settings.Publish) StepSimulator(listings, now);
        }
        catch (Exception ex)
        {
            if (lines.Count > 0) log(string.Join('\n', lines));
            log($"FM simulator batch failed: {ex.GetBaseException().Message}");
            simulatorBatchLimit = Math.Max(1, simulatorBatchLimit / 2);
            nextRun = now + 10;
        }
    }

    /// <summary>État lisible depuis le fil réseau (.regen status) : chaîne recalculée à chaque cycle.</summary>
    private void UpdateStatus(Dictionary<int,int> craft, Dictionary<(int Gid, string Profile, string Objective),int> forged, string activity)
    {
        long target = TargetTotal();
        status = $"Stock FM : {state.Listings.Count} annonces ({craft.Values.Sum()} craft, {forged.Values.Sum()} FM), cible environ {target}, plafond {settings.MaxTotalListings}. " +
                 $"File regen : {state.Regen.Count}. Politique : {lastReload}. Activité : {activity}.";
        if (Environment.TickCount64 - pageWritten < 15_000 && !pageDirty) return;
        pageWritten = Environment.TickCount64; pageDirty = false;
        try
        {
            var cfg = settings.Simulator!;
            var inSale = forged.GroupBy(x => x.Key.Objective).ToDictionary(g => g.Key, g => (long)g.Sum(x => x.Value));
            var fm = simulatorEntries.Values.Where(e => e.Request != null).ToArray();
            var rows = cfg.Objectives.Select(o =>
            {
                long cap = EffectiveCap(o);
                long wanted = fm.Sum(e => e.Profiles.Count(p => Applies(o, e, p)) * (long)o.Count);
                return new SettingsPage.ObjectiveRow(o, inSale.GetValueOrDefault(o.Key), cap > 0 ? Math.Min(wanted, cap) : wanted, cap);
            }).ToArray();
            string extra = "";
            try { extra = PageExtra?.Invoke() ?? ""; } catch (Exception ex) { extra = $"<p class=\"todo\">Section des autres HDV indisponible : {System.Net.WebUtility.HtmlEncode(ex.Message)}</p>"; }
            string html = SettingsPage.Render(settings, cfg, rows, state.Listings.Count, craft.Values.Sum(), forged.Values.Sum(), target, state.Regen.Count, activity, lastReload, diagnostics, extra);
            string path = Path.Combine(Path.GetDirectoryName(statePath)!, "parametres.html"), tmp = path + ".tmp";
            File.WriteAllText(tmp, html); File.Move(tmp, path, true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { log($"Settings page not written: {ex.Message}"); }
    }
    private long pageWritten = -1_000_000;
    /// <summary>Section HTML ajoutée à parametres.html (autres HDV), fournie par le plugin.</summary>
    public Func<string>? PageExtra { get; set; }
    private HashSet<int>? startupPurge;
    private const int SeedAttempts = 5;
    private readonly Dictionary<string,int> seedFailures = new();
    private SettingsPage.Diagnostics diagnostics = new();
    private static string Code(string error) { int colon = error.IndexOf(':'); return colon > 0 ? error[..colon].Trim() : error.Trim(); }
    private bool pageDirty = true;

    private sealed record Answer(ExternalFmSimulator.Result Result, string Objective, int? Element);

    /// <summary>Une entrée « exception » (sous minFmLevel) n'accepte que les objectifs qui la citent dans includeGids.</summary>
    private static bool Applies(ExternalFmSimulator.Objective o, SimulatorEntry e, string profile) =>
        e.Request != null && (!e.Restricted || o.IncludeGids.Contains(e.Gid)) && o.AppliesTo(e.Gid, e.Level, e.Type, profile, e.Request.Item);

    /// <summary>Places libres des objectifs plafonnés, tirées au hasard à chaque planification.</summary>
    private sealed class CapSelection
    {
        private readonly Dictionary<string, HashSet<(int Gid, string Profile)>> chosen = new();
        public void Choose(string key, IEnumerable<(int Gid, string Profile)> candidates, int room)
        {
            var pool = candidates.ToArray();
            RandomNumberGenerator.Shuffle(pool.AsSpan());
            chosen[key] = pool.Take(Math.Max(0, room)).ToHashSet();
        }
        public bool Allows(ExternalFmSimulator.Objective o, int gid, string profile) =>
            !chosen.TryGetValue(o.Key, out var set) || set.Contains((gid, profile));
    }

    /// <summary>Objectif de couverture auquel une annonce est comptée : stat exacte de la trace, sinon objectif générique du mode, sinon clé d'origine.</summary>
    private static string VariantKey(ExternalFmSimulator.Objective[] objectives, string objectiveKey, ListingTrace? trace)
    {
        if (trace is { Mode: "Over" or "Exo" })
        {
            bool second = trace.Stat2 != null;
            var match = objectives.FirstOrDefault(o => o.Mode == trace.Mode && o.Stat == trace.Stat && o.Secondary == second) ??
                        objectives.FirstOrDefault(o => o.Mode == trace.Mode && o.Stat == null);
            if (match != null) return match.Key;
        }
        return objectiveKey;
    }

    private static bool Allowed(ExternalFmSimulator.Objective[] objectives, SimulatorEntry owner, string profile, string objectiveKey, ListingTrace? trace) =>
        trace is { Mode: "Over" or "Exo" or "Normal" }
            ? objectives.Any(o => o.Mode == trace.Mode && (o.Stat == null || o.Stat == trace.Stat && o.Secondary == (trace.Stat2 != null)) && Applies(o, owner, profile))
            : objectives.Any(o => o.Key == objectiveKey);

}
