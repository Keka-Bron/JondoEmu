using Jondo.ModApi;

namespace Jondo.DynamicEconomy;

public sealed record CostResult(decimal? Cost, IReadOnlyList<int> Missing, bool Cycle, bool Invalid);

/// <summary>Les recettes priment toujours sur le prix de marche du resultat.</summary>
public sealed class CraftCost
{
    private readonly Func<int, decimal?> priceOf;
    private readonly Dictionary<int, MarketRecipe> recipes;
    private readonly Dictionary<int, decimal> memo = new();
    private readonly object gate = new();
    public CraftCost(PriceReference prices, IEnumerable<MarketRecipe> recipes)
        : this(id => prices.TryGet(id, out var value) ? value : null, recipes) { }
    // La source doit être une photographie immuable pour la durée de ce calculateur.
    public CraftCost(Func<int, decimal?> priceOf, IEnumerable<MarketRecipe> recipes)
    {
        this.priceOf = priceOf ?? throw new ArgumentNullException(nameof(priceOf));
        this.recipes = recipes.ToDictionary(r => r.ResultId);
    }
    public CostResult Calculate(int gid)
    {
        lock (gate) return CalculateLocked(gid);
    }
    private CostResult CalculateLocked(int gid)
    {
        var missing = new HashSet<int>(); var active = new HashSet<int>();
        bool cycle = false, invalid = false;
        decimal? Visit(int id)
        {
            if (id <= 0) { invalid = true; return null; }
            if (memo.TryGetValue(id, out var cached)) return cached;
            if (!recipes.TryGetValue(id, out var recipe))
            {
                var value = priceOf(id);
                if (value is not > 0) { missing.Add(id); return null; }
                memo[id] = value.Value; return value.Value;
            }
            if (!active.Add(id)) { cycle = true; return null; }
            decimal sum = 0; bool complete = true;
            if (recipe.Ingredients.Count == 0) { invalid = true; complete = false; }
            foreach (var ingredient in recipe.Ingredients)
            {
                if (ingredient.Quantity <= 0) { invalid = true; complete = false; continue; }
                decimal? part = Visit(ingredient.ItemId);
                if (!part.HasValue) { complete = false; continue; }
                try { sum = checked(sum + part.Value * ingredient.Quantity); }
                catch (OverflowException) { invalid = true; complete = false; }
            }
            active.Remove(id);
            if (!complete) return null;
            memo[id] = sum; return sum;
        }
        decimal? cost = Visit(gid);
        return new CostResult(cost, missing.Order().ToArray(), cycle, invalid);
    }
}
