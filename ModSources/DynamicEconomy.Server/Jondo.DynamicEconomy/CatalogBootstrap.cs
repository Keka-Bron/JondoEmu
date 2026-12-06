using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Jondo.ModApi;

namespace Jondo.DynamicEconomy;

/// <summary>Complete le catalogue valorisable sans modifier les annonces existantes.</summary>
public sealed class CatalogBootstrap
{
    private sealed record Entry(int House, int Id, int Quantity, long Price, int Effects, int Type = 0, int Depth = 1, int? Level = null)
    {
        public (int House, int Id, int Quantity, int? Level) Key => (House, Id, Quantity, Level);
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
    private readonly ICompleteCatalogNative native;
    private readonly MarketSeller seller;
    private readonly string statePath;
    private readonly int maxListingsPerHouse, refreshSeconds;
    private readonly Action<string> log;
    private readonly Entry[] plan;
    private readonly HashSet<int> plannedItems;
    private readonly Progress state;
    private readonly LotPolicy? lotPolicy;
    private readonly Dictionary<int,Entry[]> entriesByGid;
    private Dictionary<int,int> counts = new();
    private Dictionary<int,int> itemsPerHouse = new();
    /// <summary>Objets prévus et annonces du mod dans un hôtel (état de la fenêtre des réglages).</summary>
    public int Items(int house) => itemsPerHouse.GetValueOrDefault(house);
    public int Listings(int house) => Volatile.Read(ref counts).GetValueOrDefault(house);
    private long nextCapLogUnix;
    private long nextDiffUnix;
    private Regen? pendingRegen;
    /// <summary>Demande de régénération : hôtels visés (vide = tous) et, pour une demande par objet, les objets visés.</summary>
    private sealed record Regen(HashSet<int> Houses, HashSet<int>? Items = null);
    private int restockRequested;
    /// <summary>Exclusion mutuelle entre comparaison complète et remise directe d'un lot acheté.</summary>
    private readonly object diffGate=new();
    private readonly Dictionary<(int House,int Id,int Quantity,int? Level),Entry> entryByKey;
    /// <summary>Entrées d'un lot (hôtel, objet, taille) : une par niveau pour un familier ou une monture.</summary>
    private readonly Dictionary<(int House,int Id,int Quantity),Entry[]> entriesByLot;
    private readonly HashSet<(int House,int Id,int Quantity,int? Level)> excluded=new();
    private readonly Entry[] baseEntries;
    private readonly HashSet<int> planHouses;
    private volatile string status="Autres HDV : démarrage.";
    private string lastCycle="aucun";
    private readonly CatalogSettings catalog;
    private readonly List<(string Rule,int Priced,int Unpriced,int Capped,int Skipped,long UnpricedPrice)> ruleStats=new();
    public int EligibleGids { get; }
    public int ExcludedGids { get; }
    public int PlannedLots => plan.Length;
    public IReadOnlyDictionary<int,long> ReferencePrices { get; }

    public CatalogBootstrap(string directory, ICompleteCatalogNative native, IResourceBootstrapNative templatesNative,
        MarketSeller seller, PriceReference reference, PricingCache pricing, long maxUnitPrice,
        int maxListingsPerHouse, int refreshSeconds, Action<string> log, CatalogSettings catalog, LotPolicy? lotPolicy = null, bool skipEquipment = false)
    {
        catalog.Validate(); this.catalog=catalog;
        this.native=native; this.seller=seller; this.maxListingsPerHouse=maxListingsPerHouse; this.refreshSeconds=refreshSeconds; this.log=log;this.lotPolicy=lotPolicy;
        statePath=Path.Combine(directory,"catalog-bootstrap-state.json");
        var houses=native.CatalogHouses();
        if(houses.Count==0 || houses.Any(h=>h.Lots.Count==0 || h.Lots.Any(q=>q<=0))) throw new InvalidDataException("Invalid native market houses.");
        var templates=templatesNative.ResourceTemplates().ToDictionary(x=>x.Id);
        var typeHouses=houses.SelectMany(h=>h.Types.Select(t=>(Type:t,House:h))).GroupBy(x=>x.Type).ToDictionary(g=>g.Key,g=>g.Select(x=>x.House).ToArray());
        var entries=new List<Entry>(); var displayPrices=new Dictionary<int,long>(); int absent=0,category=0,flags=0,bound=0,missing=0,ceiling=0,eligible=0,ruled=0;
        var stats=new Dictionary<string,RuleStat>();
        RuleStat Stat(CatalogSettings.Rule r)=>stats.TryGetValue(r.Name,out var st)?st:stats[r.Name]=new RuleStat();
        var perHouse=new Dictionary<int,int>();
        foreach(int id in reference.Ids.Order())
        {
            if(!templates.TryGetValue(id,out var item)){absent++;continue;}
            if(!typeHouses.TryGetValue(item.Type,out var possible) || possible.Length!=1 || item.Level<1 ||
                (possible[0].MaxItemLevel>0 && item.Level>possible[0].MaxItemLevel) || item.EffectsCount<0){category++;continue;}
            var house=possible[0];
            if(!catalog.Sells(house.Id))continue;
            var rule=catalog.Match(house.Id,item.Type,id);
            if(rule is {Exclude:true}){ruled++;continue;}
            if((item.Flags<0 || (item.Flags&1028)!=1028) && rule is not {IncludeNonTradable:true}){flags++;continue;}
            if(item.HasBoundMarker){bound++;continue;}
            // Objet à recette : coût récursif de ses ingrédients ; sans recette : prix de référence.
            decimal? unit=pricing.Calculate(id).Cost;
            if(unit is not >0){missing++;continue;}
            if(rule is {MaxUnitPrice:>0} && unit>rule.MaxUnitPrice){unit=rule.MaxUnitPrice;Stat(rule).Capped++;}
            // Prix du groupe (cosmétiques, familiers, montures, montiliers), niveau par niveau : prix unique, ou plafond sur la référence.
            var variants=Variants(house.Id,item.Type,id,(decimal)unit);
            var cost=new {Cost=variants.Min(v=>v.Unit)};
                // Règle de Jondo : un objet ne s'empile que si aucun de ses effets ne se tire (effet à valeur fixe) ; sinon, lots de 1 seulement.
            bool stacks=native is ICatalogStackability stacking ? stacking.CanStackCatalogItem(id) : house.Id!=1265;
            var lots=house.Id==1262 || !stacks ? house.Lots.Where(q=>q==1) : house.Lots;
            if(rule is {Lots.Length:>0}) lots=lots.Where(q=>rule.Lots.Contains(q));
            var accepted=lots.Distinct().Order().Where(q => lotPolicy == null || lotPolicy.Allows(id,q,Unit(cost.Cost)*q)).ToArray();
            if(accepted.Length==0){category++;continue;}
            eligible++; perHouse[house.Id]=perHouse.GetValueOrDefault(house.Id)+1;
            if(rule!=null){Stat(rule).Priced++;Stat(rule).Units.Add(cost.Cost);}
            displayPrices[id]=Unit(cost.Cost);
            if (skipEquipment && house.Id == 1262) continue;
            foreach(int q in accepted) foreach(var v in variants) entries.Add(new Entry(house.Id,id,q,checked(Unit(v.Unit)*q),item.EffectsCount,item.Type,Level:v.Level));
        }
        // Objets sans prix moyen, pour les règles qui le demandent (cosmétiques, familiers…) : prix fixé ou médiane de la règle.
        foreach(var item in templates.Values.OrderBy(t=>t.Id))
            {
                if(reference.TryGet(item.Id,out _) || !typeHouses.TryGetValue(item.Type,out var possible) || possible.Length!=1)continue;
                var house=possible[0];
                if(!catalog.Sells(house.Id))continue;
                var rule=catalog.Match(house.Id,item.Type,item.Id);
                var groupPrice=catalog.PriceFor(house.Id,item.Type);
                // Sans prix moyen : mis en vente si la règle le demande, ou si son groupe a un prix unique.
                if(rule is {Exclude:true} || (rule is not {IncludeUnpriced:true} && groupPrice is not {SellsUnpriced:true}))continue;
                rule??=new CatalogSettings.Rule{Name="Prix unique"};
                var stat=Stat(rule);
                if(item.Level<1 || (house.MaxItemLevel>0 && item.Level>house.MaxItemLevel) || item.EffectsCount<0 || ((item.Flags<0 || (item.Flags&1028)!=1028) && !rule.IncludeNonTradable) || item.HasBoundMarker){stat.Skipped++;continue;}
                if(skipEquipment && house.Id==1262)continue;
                decimal unit=rule.UnpricedPrice>0?rule.UnpricedPrice:Median(stat.Units);
                if(rule.MaxUnitPrice>0)unit=Math.Min(unit,rule.MaxUnitPrice);
                var unpricedVariants=Variants(house.Id,item.Type,item.Id,unit);
                unit=unpricedVariants.Min(v=>v.Unit);
                if(unit<=0){stat.Skipped++;continue;}
                stat.UnpricedPrice=(long)decimal.Ceiling(unit);
                    // Règle de Jondo : un objet ne s'empile que si aucun de ses effets ne se tire (effet à valeur fixe) ; sinon, lots de 1 seulement.
            bool stacks=native is ICatalogStackability stacking ? stacking.CanStackCatalogItem(item.Id) : house.Id!=1265;
                var lots=house.Id==1262 || !stacks ? house.Lots.Where(q=>q==1) : house.Lots;
                if(rule.Lots.Length>0) lots=lots.Where(q=>rule.Lots.Contains(q));
                var accepted=lots.Distinct().Order().Where(q => lotPolicy == null || lotPolicy.Allows(item.Id,q,Unit(unit)*q)).ToArray();
                if(accepted.Length==0){stat.Skipped++;continue;}
                stat.Unpriced++; eligible++; perHouse[house.Id]=perHouse.GetValueOrDefault(house.Id)+1;
                displayPrices[item.Id]=Math.Max(1,checked((long)decimal.Ceiling(unit)));
                foreach(int q in accepted) foreach(var v in unpricedVariants.Where(v=>v.Unit>0)) entries.Add(new Entry(house.Id,item.Id,q,checked(Unit(v.Unit)*q),item.EffectsCount,item.Type,Level:v.Level));
            }
        foreach(var (name,st) in stats) ruleStats.Add((name,st.Priced,st.Unpriced,st.Capped,st.Skipped,st.UnpricedPrice));
        pricing.Save(); EligibleGids=eligible; ExcludedGids=reference.Count-(eligible-ruleStats.Sum(r=>r.Unpriced));entriesByGid=entries.GroupBy(x=>x.Id).ToDictionary(g=>g.Key,g=>g.ToArray());
        // Un hôtel à lots que le mod ne vend plus reste suivi : ses annonces n'étant plus prévues, elles sont retirées.
        baseEntries=entries.ToArray(); planHouses=entries.Select(e=>e.House).Concat(houses.Select(h=>h.Id).Where(h=>h!=1262 && !catalog.Sells(h))).ToHashSet();
        itemsPerHouse=entries.GroupBy(e=>e.House).ToDictionary(g=>g.Key,g=>g.Select(e=>e.Id).Distinct().Count());
        entryByKey=baseEntries.GroupBy(e=>e.Key).ToDictionary(g=>g.Key,g=>g.First());
        entriesByLot=baseEntries.GroupBy(e=>(e.House,e.Id,e.Quantity)).ToDictionary(g=>g.Key,g=>g.ToArray());
        plan=entries.SelectMany(x=>Enumerable.Range(1,CatalogDepth.Of(x.House,x.Type)).Select(d=>x with {Depth=d})).ToArray();
        plannedItems=plan.Select(x=>x.Id).ToHashSet();
        ReferencePrices=displayPrices;
        string fingerprint=Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new {Version=1,seller.AccountId,Entries=plan,Catalog=catalog}))));
        state=File.Exists(statePath)?JsonSerializer.Deserialize<Progress>(File.ReadAllText(statePath)) ?? throw new InvalidDataException("Invalid catalog state."):new();
        if(state.SellerAccountId!=0 && state.SellerAccountId!=seller.AccountId) throw new InvalidDataException("Catalog seller changed.");
        if(state.Fingerprint!=fingerprint){state.Fingerprint=fingerprint;state.Cursor=0;state.NextCycleUnix=0;state.CycleCreated=0;state.CycleExisting=0;state.CycleUnsupported=0;}
        state.SellerAccountId=seller.AccountId;
        if(state.Cursor<0 || state.Cursor>plan.Length || state.TotalCreated<0)throw new InvalidDataException("Invalid catalog cursor.");
        Save();
        log($"Catalog plan: reference={reference.Count}, eligible={eligible}, excluded={ExcludedGids} (absent={absent}, category={category}, flags={flags}, bound={bound}, missing_cost={missing}, cap={ceiling}, rule_excluded={ruled}, unpriced_added={ruleStats.Sum(r=>r.Unpriced)}); listings={plan.Length}, houses={string.Join(',',perHouse.OrderBy(x=>x.Key).Select(x=>$"{x.Key}:{x.Value}"))}.");
    }
    private sealed class RuleStat { public int Priced, Unpriced, Capped, Skipped; public long UnpricedPrice; public List<decimal> Units { get; } = new(); }
    private static decimal Median(List<decimal> values)
    {
        if(values.Count==0)return 0;
        var v=values.Order().ToArray(); int m=v.Length/2;
        return v.Length%2==1?v[m]:(v[m-1]+v[m])/2;
    }
    /// <summary>Annonces visées par objet et taille de lot : paliers × exemplaires (réglages par HDV), ou profondeur unique sans section catalog.</summary>
    private static long TierPrice(long basePrice,int tier,decimal step)=>tier==0?basePrice:checked((long)decimal.Ceiling(basePrice*(1+tier*step/100m)));
    /// <summary>Prix unitaire entier (arrondi au kama supérieur, au moins 1) : un lot vaut toujours prix unitaire × taille, quelle que soit la taille.</summary>
    private static long Unit(decimal cost)=>Math.Max(1,checked((long)decimal.Ceiling(cost)));
    /// <summary>Palier d'un lot calculé sur le prix unitaire puis multiplié par la taille : même prix à l'unité pour toutes les tailles.</summary>
    private static long LotTierPrice(Entry e,int tier,decimal step)=>checked(TierPrice(e.Price/e.Quantity,tier,step)*e.Quantity);

    /// <summary>
    /// Cycle : compare l'état visé (objets × tailles × profondeur) aux annonces du vendeur et publie tout le manque d'un coup
    /// (transactions groupées quand le host les propose). Exécuté au plus toutes les refreshSeconds, aussitôt après un achat ou un .regen.
    /// </summary>
    public void Step(int batchSize)
    {
        if(batchSize<1)throw new ArgumentOutOfRangeException(nameof(batchSize));
        long now=DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var regen=Interlocked.Exchange(ref pendingRegen,null);
        bool restock=Interlocked.Exchange(ref restockRequested,0)==1;
        if(regen==null && !restock && now<nextDiffUnix)return;
        nextDiffUnix=now+refreshSeconds;
        lock(diffGate)
        {
            if(regen!=null) Withdraw(regen.Houses, regen.Items);
            Diff(now);
        }
    }

    /// <summary>Offre du plugin (palier le moins cher) pour un objet et une taille de lot ; null si le plugin ne le vend pas.</summary>
    /// <remarks>Familier ou monture en plusieurs niveaux : le prix le plus bas, le niveau du lot d'un joueur n'étant pas connu ici.</remarks>
    public long? OfferPrice(int house,int gid,int quantity)
        =>entriesByLot.TryGetValue((house,gid,quantity),out var lot) && lot.Where(e=>!excluded.Contains(e.Key)).ToArray() is {Length:>0} open ? open.Min(e=>e.Price) : null;

    /// <summary>
    /// Variantes de prix d'un objet : une par niveau mis en vente pour un familier ou une monture (si l'hôte sait les fabriquer),
    /// sinon une seule, sans niveau. Le prix du groupe (prix unique ou plafond) s'applique niveau par niveau.
    /// </summary>
    private (int? Level, decimal Unit)[] Variants(int house,int type,int gid,decimal reference)
    {
        var group=catalog.PriceFor(house,type);
        var keys=catalog.LevelKeys(house,type);
        if(keys!=null && native is ICatalogGrowth growth && growth.GrowthLevels(gid) is var (min,max))
            return keys.Select(k=>(Level:(int?)CatalogSettings.ResolveLevel(k,min,max),Key:k)).DistinctBy(x=>x.Level)
                .Select(x=>(x.Level,group?.Apply(reference,x.Key)??reference)).ToArray();
        return new[]{((int?)null,group?.Apply(reference,null)??reference)};
    }

    /// <summary>
    /// Remise directe d'un lot acheté, au même prix, sans comparaison complète (quelques millisecondes). Faux si le lot n'est pas prévu
    /// ou si son prix n'est pas un palier : la comparaison complète s'en charge alors. Un surplus éventuel (vente annulée par Jondo) est
    /// retiré à la comparaison suivante.
    /// </summary>
    public bool RestockNow(int house,int gid,int quantity,long price)
    {
        // Prix fixe : une seule entrée doit correspondre ; plusieurs niveaux au même prix : la comparaison complète tranche.
        if(!entriesByLot.TryGetValue((house,gid,quantity),out var lot))return false;
        var matching=lot.Where(x=>!excluded.Contains(x.Key) && LotTierPrice(x,0,0)==price).ToArray();
        if(matching.Length!=1)return false;
        var e=matching[0];
        var timer=System.Diagnostics.Stopwatch.StartNew();
        lock(diffGate)
        {
            if(native is IBulkCatalogMarket bulk)
            {
                var result=bulk.PublishCatalogBatch(seller,new[]{new CatalogToPublish(house,gid,quantity,price,e.Effects,e.Level)});
                if(result.Count!=1 || result[0].Refusal!=null)return false;
            }
            else if(e.Level!=null)return false;
            else native.PublishCatalogItem(house,seller,gid,quantity,price,e.Effects);
        }
        log($"Catalog restock: house={house}, gid={gid} x{quantity}, price={price}, ms={timer.ElapsedMilliseconds}.");
        return true;
    }

    /// <summary>Un joueur vient d'acheter une annonce du vendeur : la prochaine étape compare aussitôt et remet le lot au même prix. Appelable depuis le fil réseau.</summary>
    public void RequestRestock()=>Volatile.Write(ref restockRequested,1);

    /// <summary>.economy regen sur les hôtels à lots : hôtels visés (vide = tous ceux du catalogue). Appelé depuis le fil réseau.</summary>
    public string RequestRegen(IReadOnlyCollection<int> houses)
    {
        var unknown=houses.Where(h=>!planHouses.Contains(h)).ToArray();
        if(unknown.Length>0)return $"Hôtels inconnus du catalogue : {string.Join(',',unknown)}.";
        Volatile.Write(ref pendingRegen,new Regen(houses.ToHashSet()));
        return "Régénération des hôtels à lots demandée.";
    }

    /// <summary>Vrai si le catalogue vend cet objet.</summary>
    public bool Sells(int gid)=>plannedItems.Contains(gid);

    /// <summary>.economy regen &lt;numéros&gt; : retire puis remet les lots de ces objets, dans tous les hôtels du catalogue.</summary>
    public string RequestItems(IReadOnlyCollection<int> items)
    {
        Volatile.Write(ref pendingRegen,new Regen(new HashSet<int>(),items.ToHashSet()));
        return $"Régénération demandée pour {items.Count} objet(s) des hôtels à lots.";
    }

    public string Status => status;

    private void Withdraw(HashSet<int> houses, HashSet<int>? items)
    {
        var timer=System.Diagnostics.Stopwatch.StartNew();
        var targets=native.SnapshotCatalogListings(seller.AccountId).Where(x=>planHouses.Contains(x.HouseId) && (houses.Count==0 || houses.Contains(x.HouseId))
            && (items==null || items.Contains(x.ItemId))).ToList();
        int removed=0;
        foreach(var group in targets.GroupBy(x=>x.HouseId))
        {
            var wanted=group.Select(x=>new MarketListing(x.Id,x.ItemId,x.Quantity,x.Price)).ToList();
            if(native is ISyntheticListingBatchControl batch) removed+=batch.RemoveListings(group.Key,seller,wanted).Count;
            else if(native is ISyntheticListingControl control) foreach(var l in wanted){control.RemoveUnpricedListing(group.Key,seller,l);removed++;}
        }
        excluded.Clear();
        log($"Catalog regen: houses={(houses.Count==0?"all":string.Join(',',houses.Order()))}{(items==null?"":", items="+string.Join(',',items.Order()))}, withdrawn={removed}/{targets.Count}, ms={timer.ElapsedMilliseconds}.");
    }

    private void Diff(long now)
    {
        var timer=System.Diagnostics.Stopwatch.StartNew();
        var snapshot=native.SnapshotCatalogListings(seller.AccountId);
        if(snapshot.Any(x=>x.AccountId!=seller.AccountId))throw new InvalidDataException("Unexpected catalog seller.");
        // Un niveau ne compte que pour un objet vendu par niveaux : un montilier, sans niveaux en vente, porte quand même le niveau 0
        // de Jondo (effet 2821) ; lu tel quel, il ne correspondait à aucune clé prévue et repartait en surplus à chaque cycle.
        var levelled=baseEntries.Where(e=>e.Level!=null).Select(e=>(e.House,e.Id)).ToHashSet();
        var mine=snapshot.Where(x=>planHouses.Contains(x.HouseId))
            .Select(x=>x.Level!=null && !levelled.Contains((x.HouseId,x.ItemId)) ? x with { Level=null } : x).ToList();
        counts=mine.GroupBy(x=>x.HouseId).ToDictionary(g=>g.Key,g=>g.Count());
        var wanted=new List<(Entry Entry,long Quote)>();
        int capped=0;
        var byKey=mine.GroupBy(x=>(x.HouseId,x.ItemId,x.Quantity,x.Level)).ToDictionary(g=>g.Key,g=>g.ToList());
        // Annonces en trop (au-delà des exemplaires d'un palier) ou que plus aucune règle ne prévoit : retirées dans ce cycle.
        var surplus=new List<OwnedCatalogListing>();
        var planned=baseEntries.Select(e=>e.Key).ToHashSet();
        foreach(var (key,list) in byKey) if(!planned.Contains(key) && !excluded.Contains(key)) surplus.AddRange(list);
        foreach(var l in surplus) counts[l.HouseId]--;
        foreach(var item in baseEntries)
        {
            var key=item.Key;
            if(excluded.Contains(key))continue;
            {
                // Prix fixe et profondeur fixe : une annonce à un autre prix (ancienne configuration, prix de référence modifié) est
                // retirée et remplacée au bon prix ; tout exemplaire manquant est remis aussitôt.
                const int tiers=1;
                int copies=CatalogDepth.Of(item.House,item.Type);
                var tierPrices=new[]{LotTierPrice(item,0,0)};
                var have=new int[tiers];
                foreach(var listing in byKey.GetValueOrDefault(key) ?? new List<OwnedCatalogListing>())
                {
                    // Palier de ce prix exact ; si plusieurs paliers ont ce prix (arrondi d'un objet bon marché), le moins rempli.
                    int best=-1;
                    for(int k=0;k<tiers;k++) if(tierPrices[k]==listing.Price && (best<0 || have[k]<have[best])) best=k;
                    if(best<0 || have[best]>=copies){surplus.Add(listing);counts[item.House]--;continue;}
                    have[best]++;
                }
                bool full=false;
                for(int k=0;k<tiers && !full;k++)
                    for(int c=have[k];c<copies;c++)
                    {
                        if(mine.Count-surplus.Count+wanted.Count>=CatalogDepth.SafetyCap){capped++;full=true;break;}
                        if(lotPolicy != null && !lotPolicy.Allows(item.Id,item.Quantity,tierPrices[k])){full=true;break;}
                        wanted.Add((item,tierPrices[k]));counts[item.House]=counts.GetValueOrDefault(item.House)+1;
                    }
            }
        }
        int created=0,refused=0;
        // Récapitulatif des refus par HDV et par motif (chiffres masqués), avec un exemple : le détail n'est journalisé que pour les 20 premiers.
        var refusals=new Dictionary<(int House,string Reason),(int Count,int Gid,int Quantity)>();
        void Refused(int house,int gid,int quantity,int? level,string reason)
        {
            refused++;excluded.Add((house,gid,quantity,level));
            if(refused<=20)log($"Catalog excluded: house={house}, gid={gid}, quantity={quantity}: {reason}");
            var key=(house,System.Text.RegularExpressions.Regex.Replace(reason,@"\d+","#"));
            refusals[key]=refusals.TryGetValue(key,out var r)?(r.Count+1,r.Gid,r.Quantity):(1,gid,quantity);
        }
        if(wanted.Count>0)
        {
            if(native is IBulkCatalogMarket bulk)
            {
                var results=bulk.PublishCatalogBatch(seller,wanted.Select(w=>new CatalogToPublish(w.Entry.House,w.Entry.Id,w.Entry.Quantity,w.Quote,w.Entry.Effects,w.Entry.Level)).ToArray());
                for(int i=0;i<results.Count;i++)
                {
                    if(results[i].Refusal is { } refusal)Refused(wanted[i].Entry.House,wanted[i].Entry.Id,wanted[i].Entry.Quantity,wanted[i].Entry.Level,refusal);
                    else created++;
                }
            }
            else foreach(var (item,quote) in wanted)
            {
                if(item.Level!=null){Refused(item.House,item.Id,item.Quantity,item.Level,"the host publishes no levelled item one by one");continue;}
                try{native.PublishCatalogItem(item.House,seller,item.Id,item.Quantity,quote,item.Effects);created++;}
                catch(UnsupportedCatalogItemException ex){Refused(item.House,item.Id,item.Quantity,item.Level,ex.Message);}
            }
            state.TotalCreated+=created;state.CycleCreated=created;state.CycleUnsupported=refused;Save();
            if(capped>0 && now>=nextCapLogUnix){log($"Catalog safety cap reached: {capped} lots skipped (cap={CatalogDepth.SafetyCap}).");nextCapLogUnix=now+60;}
            log($"Catalog cycle: published={created}, refused={refused}, capped={capped}, listings={mine.Count+created}, ms={timer.ElapsedMilliseconds}.");
            foreach(var ((house,reason),(count,gid,quantity)) in refusals.OrderByDescending(r=>r.Value.Count))
                log($"Catalog refusals: house={house}, count={count}, reason=\"{reason}\" (e.g. gid={gid} x{quantity}).");
        }
        int withdrawn=0;
        if(surplus.Count>0)
        {
            foreach(var group in surplus.GroupBy(x=>x.HouseId))
            {
                var listings=group.Select(x=>new MarketListing(x.Id,x.ItemId,x.Quantity,x.Price)).ToList();
                if(native is ISyntheticListingBatchControl batch) withdrawn+=batch.RemoveListings(group.Key,seller,listings).Count;
                else if(native is ISyntheticListingControl control) foreach(var l in listings){control.RemoveUnpricedListing(group.Key,seller,l);withdrawn++;}
            }
            log($"Catalog surplus withdrawn: {withdrawn}/{surplus.Count} (off-tier price, beyond tier copies or no longer planned), houses={string.Join(',',surplus.GroupBy(x=>x.HouseId).OrderBy(g=>g.Key).Select(g=>$"{g.Key}:{g.Count()}"))}.");
            var gone=surplus.Select(x=>x.Id).ToHashSet(); mine.RemoveAll(l=>gone.Contains(l.Id));
        }
        lastCycle=$"{DateTimeOffset.FromUnixTimeSeconds(now).ToLocalTime():HH:mm:ss} : {created} publiées, {refused} refusées, {capped} au plafond";
        status=$"Autres HDV : {mine.Count+created} annonces ({string.Join(", ",counts.OrderBy(x=>x.Key).Select(x=>$"{x.Key} : {x.Value}"))}), plafond de sécurité {CatalogDepth.SafetyCap:N0}, {excluded.Count} lots refusés par le serveur. Dernier cycle {lastCycle}.";
    }

    /// <summary>Section HTML de parametres.html pour les autres HDV.</summary>
    public string RenderSection()
    {
        var html=new StringBuilder();
        var fr=System.Globalization.CultureInfo.GetCultureInfo("fr-FR");
        string E(object? v)=>System.Net.WebUtility.HtmlEncode(v is long or int or decimal ? string.Format(fr,"{0:N0}",v) : Convert.ToString(v,fr) ?? "");
        string List(int[] values,Func<int,string>? name=null)=>values.Length==0?"tous":string.Join(", ",values.Select(v=>name==null?v.ToString(fr):name(v)));
        html.Append("<h2>Autres HDV</h2><p class=\"muted\">Ressources, consommables, runes, créatures, âmes, cosmétiques. À chaque cycle, le plugin compare l'état visé aux annonces en vente et publie tout le manque d'un coup.</p>");
        {
            html.Append("<h3>Hôtels</h3><p class=\"muted\">Prix fixes, exemplaires fixés par le mod : 5 pour ce qui s'achète en masse, 2 pour familiers, montures, montiliers, âmes et cosmétiques. Dès qu'un lot est acheté, le plugin le remet au même prix : jamais de manque.</p>");
            html.Append("<table><tr><th>HDV</th><th class=\"n\">Objets</th><th class=\"n\">Annonces visées</th><th class=\"n\">En vente</th></tr>");
            foreach(var house in planHouses.Order())
            {
                int items=baseEntries.Where(e=>e.House==house).Select(e=>e.Id).Distinct().Count();
                long target=baseEntries.Where(e=>e.House==house).Sum(e=>(long)CatalogDepth.Of(e.House,e.Type));
                html.Append($"<tr><td>{E(house)} {E(catalog.House(house).Name)}</td><td class=\"n\">{E(items)}</td><td class=\"n\">{E(target)}</td><td class=\"n\">{E(counts.GetValueOrDefault(house))}</td></tr>");
            }
            html.Append($"</table><p class=\"note\">Plafond de sécurité commun aux hôtels à lots : {E(CatalogDepth.SafetyCap)} annonces.</p>");
            html.Append("<h3>Règles par catégorie</h3><p class=\"muted\">Lues dans l'ordre : la première qui correspond à l'objet s'applique. Un objet sans règle suit le fonctionnement général : coût de craft, tailles natives, objets avec prix moyen uniquement.</p>");
            html.Append("<table><tr><th>Règle</th><th>HDV / types / GID</th><th>Lots</th><th class=\"n\">Plafond unitaire</th><th>Sans prix moyen</th><th class=\"n\">Avec prix</th><th class=\"n\">Sans prix</th><th class=\"n\">Plafonnés</th><th class=\"n\">Écartés</th></tr>");
            foreach(var r in catalog.Rules)
            {
                var st=ruleStats.FirstOrDefault(x=>x.Rule==r.Name);
                string filter=$"{(r.Houses.Length>0?"HDV "+List(r.Houses)+" ":"")}{(r.ItemTypes.Length>0?"types "+List(r.ItemTypes,t=>CatalogSettings.TypeName(t))+" ":"")}{(r.Gids.Length>0?"GID "+List(r.Gids):"")}".Trim();
                string unpriced=r.Exclude?"—":!r.IncludeUnpriced?"non":r.UnpricedPrice>0?$"oui, {E(r.UnpricedPrice)}":$"oui, médiane{(st.UnpricedPrice>0?" ("+E(st.UnpricedPrice)+")":"")}";
                html.Append($"<tr><td>{E(r.Name)}{(r.Exclude?" <span class=\"todo\">exclu</span>":"")}</td><td>{E(filter==""?"tous":filter)}</td><td>{E(r.Lots.Length==0?"natifs":string.Join(", ",r.Lots.Select(q=>"×"+q)))}</td><td class=\"n\">{(r.MaxUnitPrice>0?E(r.MaxUnitPrice):"—")}</td><td>{unpriced}</td><td class=\"n\">{E(st.Priced)}</td><td class=\"n\">{E(st.Unpriced)}</td><td class=\"n\">{E(st.Capped)}</td><td class=\"n\">{E(st.Skipped)}</td></tr>");
            }
            html.Append("</table><p class=\"note\">Réglage : <code>catalog.rules</code> — <code>name</code>, <code>houses</code>, <code>itemTypes</code>, <code>gids</code>, <code>lots</code>, <code>maxUnitPrice</code>, <code>includeUnpriced</code>, <code>unpricedPrice</code> (0 = médiane de la règle), <code>exclude</code>. « Écartés » : objets sans prix non échangeables, liés, de niveau non accepté ou sans taille de lot permise.</p>");
        }
        html.Append($"<p class=\"note\"><b>Dernier cycle :</b> {E(lastCycle)}. Lots refusés par le serveur (objet non accepté, effets indisponibles) : {E(excluded.Count)}.</p>");
        html.Append("<table><tr><th>Réglage</th><th>Valeur</th><th>Ce que ça fait</th></tr>");
        void Row(string k,object v,string role)=>html.Append($"<tr><td><code>{E(k)}</code></td><td>{E(v)}</td><td class=\"muted\">{E(role)}</td></tr>");
        Row("catalogMaxListingsPerHouse",maxListingsPerHouse,"Plafond par défaut d'annonces du plugin par HDV.");
        Row("catalogRefreshSeconds",refreshSeconds,"Filet de sécurité : délai maximal entre deux comparaisons état visé / annonces (un achat déclenche une comparaison immédiate).");
        html.Append("</table>");
        return html.ToString();
    }
    private void Save(){string temp=statePath+".tmp";File.WriteAllText(temp,JsonSerializer.Serialize(state));File.Move(temp,statePath,true);}
}
