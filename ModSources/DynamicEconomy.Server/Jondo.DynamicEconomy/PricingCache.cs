using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Jondo.ModApi;

namespace Jondo.DynamicEconomy;

/// <summary>Cache reconstruit si les sources, recettes ou la version du calcul changent.</summary>
public sealed class PricingCache
{
    private sealed class Snapshot { public string Fingerprint { get; set; } = ""; public Dictionary<int, CostResult> Values { get; set; } = new(); }
    private readonly string path;
    private readonly CraftCost calculator;
    private Dictionary<int, CostResult> values = new();
    private bool dirty;
    public string Fingerprint { get; }
    public bool CacheHit { get; private set; }
    public PricingCache(string path, PriceReference reference, IReadOnlyList<MarketRecipe> recipes)
    {
        this.path = path;
        calculator = new CraftCost(reference, recipes);
        var identity = new { Version = 1, Sources = reference.Sources, Recipes = recipes.OrderBy(x => x.ResultId).ToArray() };
        Fingerprint = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(identity))));
        if (!File.Exists(path)) return;
        try {
            var snapshot = JsonSerializer.Deserialize<Snapshot>(File.ReadAllText(path));
            if (snapshot?.Fingerprint == Fingerprint && snapshot.Values != null &&
                snapshot.Values.All(x => x.Key > 0 && x.Value != null && x.Value.Missing != null && (!x.Value.Cost.HasValue || x.Value.Cost > 0)))
            { values = snapshot.Values; CacheHit = true; }
        } catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException) { }
    }
    public CostResult Calculate(int gid)
    {
        if (values.TryGetValue(gid, out var value)) return value;
        value = calculator.Calculate(gid); values[gid] = value; dirty = true; return value;
    }
    public void Save()
    {
        if (!dirty) return;
        string temp = path + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(new Snapshot { Fingerprint = Fingerprint, Values = values }));
        File.Move(temp, path, true); dirty = false;
    }
}
