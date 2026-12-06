using Jondo.ModApi;
using System.Security.Cryptography;
using System.Text.Json;

namespace Jondo.DynamicEconomy;

/// <summary>Formats des annonces, sans limite sur la disponibilite totale.</summary>
public sealed class LotPolicy
{
    public sealed class Settings
    {
        public long Max10 { get; set; } = 10_000_000;
        public long Max100 { get; set; } = 5_000_000;
        public long Max1000 { get; set; } = 500_000;
        public int[] UnlimitedGids { get; set; } = { 14635, 15263 };
        public int[] ExcludedGids { get; set; } = { 1557, 1558 };
        public int MinBulkRecipeQuantity { get; set; } = 100;
        public int MinBulkRecipeCount { get; set; } = 3;
    }
    private readonly Settings settings;
    private readonly HashSet<int> unlimited, eligible, excluded, boss, nonSimpleRunes, exclusiveBoss50;
    public string Fingerprint { get; }
    public LotPolicy(Settings settings, LotSourceEvidence evidence, IReadOnlyList<MarketRecipe>? recipes = null)
    {
        this.settings=settings ?? throw new ArgumentNullException(nameof(settings));
        if(settings.Max10<1 || settings.Max100<1 || settings.Max1000<1 || settings.MinBulkRecipeQuantity<1 || settings.MinBulkRecipeCount<2 || settings.UnlimitedGids==null || settings.ExcludedGids==null)
            throw new InvalidDataException("Invalid lot limits.");
        unlimited=settings.UnlimitedGids.ToHashSet(); excluded=settings.ExcludedGids.ToHashSet(); boss=evidence.BossDrops.ToHashSet();
        nonSimpleRunes=(evidence.Runes ?? new HashSet<int>()).Except(evidence.SimpleRunes).ToHashSet();
        exclusiveBoss50=(evidence.ExclusiveBoss50 ?? new HashSet<int>()).Except(evidence.Harvested).Except(evidence.Runes ?? new HashSet<int>()).Except(unlimited).ToHashSet();
        if(recipes != null) exclusiveBoss50.ExceptWith(recipes.Select(x=>x.ResultId));
        if(recipes != null && evidence.Runes != null)
            foreach(var recipe in recipes)
                if(evidence.Runes.Contains(recipe.ResultId) && recipe.Ingredients.Any(i=>evidence.Runes.Contains(i.ItemId))) nonSimpleRunes.Add(recipe.ResultId);
        eligible=evidence.Harvested.Concat(evidence.SimpleRunes).ToHashSet();
        if(recipes != null)
            foreach(var group in recipes.SelectMany(r=>r.Ingredients.Where(i=>i.Quantity>=settings.MinBulkRecipeQuantity).Select(i=>(i.ItemId,r.ResultId))).Distinct().GroupBy(x=>x.ItemId))
                if(group.Count()>=settings.MinBulkRecipeCount) eligible.Add(group.Key);
        Fingerprint=Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new {Version=2,settings.Max10,settings.Max100,settings.Max1000,Unlimited=unlimited.Order().ToArray(),Excluded=excluded.Order().ToArray(),Eligible=eligible.Order().ToArray(),Boss=boss.Order().ToArray(),ExclusiveBoss50=exclusiveBoss50.Order().ToArray(),NonSimpleRunes=nonSimpleRunes.Order().ToArray()})));
    }
    public bool Allows(int gid,int quantity,long totalPrice)
    {
        if(gid<=0 || totalPrice<=0) return false;
        if(quantity is not (1 or 10 or 100 or 1000)) return false;
        if(quantity>=100 && exclusiveBoss50.Contains(gid)) return false;
        if(quantity==1000 && gid is 1557 or 1558) return false;
        if(unlimited.Contains(gid)) return true;
        return quantity switch {
            1=>true,
            10=>totalPrice<=settings.Max10,
            100=>totalPrice<=settings.Max100,
            1000=>!boss.Contains(gid) && !excluded.Contains(gid) && !nonSimpleRunes.Contains(gid) && eligible.Contains(gid) && totalPrice<=settings.Max1000,
            _=>false
        };
    }
}
