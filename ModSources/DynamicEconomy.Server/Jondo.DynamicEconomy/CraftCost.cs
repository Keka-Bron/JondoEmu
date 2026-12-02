using System;
using System.Collections.Generic;
using System.Linq;
using Jondo.ModApi;

namespace Jondo.DynamicEconomy;

public sealed class CraftCost
{
	private readonly Func<int, decimal?> priceOf;

	private readonly Dictionary<int, MarketRecipe> recipes;

	private readonly Dictionary<int, decimal> memo = new Dictionary<int, decimal>();

	private readonly object gate = new object();

	public CraftCost(PriceReference prices, IEnumerable<MarketRecipe> recipes)
		: this((int id) => (!prices.TryGet(id, out var price)) ? ((decimal?)null) : new decimal?(price), recipes)
	{
	}

	public CraftCost(Func<int, decimal?> priceOf, IEnumerable<MarketRecipe> recipes)
	{
		this.priceOf = priceOf ?? throw new ArgumentNullException("priceOf");
		this.recipes = recipes.ToDictionary((MarketRecipe r) => r.ResultId);
	}

	public CostResult Calculate(int gid)
	{
		lock (gate)
		{
			return CalculateLocked(gid);
		}
	}

	private CostResult CalculateLocked(int gid)
	{
		HashSet<int> missing = new HashSet<int>();
		HashSet<int> active = new HashSet<int>();
		bool cycle = false;
		bool invalid = false;
		return new CostResult(Visit(gid), missing.Order().ToArray(), cycle, invalid);
		decimal? Visit(int id)
		{
			if (id <= 0)
			{
				invalid = true;
				return null;
			}
			if (memo.TryGetValue(id, out var value))
			{
				return value;
			}
			if (!recipes.TryGetValue(id, out MarketRecipe value2))
			{
				decimal? num = priceOf(id);
				if (!(num > (decimal?)0m))
				{
					missing.Add(id);
					return null;
				}
				memo[id] = num.Value;
				return num.Value;
			}
			if (!active.Add(id))
			{
				cycle = true;
				return null;
			}
			decimal value3 = default(decimal);
			bool flag = true;
			if (value2.Ingredients.Count == 0)
			{
				invalid = true;
				flag = false;
			}
			foreach (RecipePart ingredient in value2.Ingredients)
			{
				if (ingredient.Quantity <= 0)
				{
					invalid = true;
					flag = false;
				}
				else
				{
					decimal? num2 = Visit(ingredient.ItemId);
					if (!num2.HasValue)
					{
						flag = false;
					}
					else
					{
						try
						{
							value3 += num2.Value * (decimal)ingredient.Quantity;
						}
						catch (OverflowException)
						{
							invalid = true;
							flag = false;
						}
					}
				}
			}
			active.Remove(id);
			if (!flag)
			{
				return null;
			}
			memo[id] = value3;
			return value3;
		}
	}
}
