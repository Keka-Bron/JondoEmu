using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Jondo.ModApi;

namespace Jondo.DynamicEconomy;

public sealed class PricingCache
{
	private sealed class Snapshot
	{
		public string Fingerprint { get; set; } = "";

		public Dictionary<int, CostResult> Values { get; set; } = new Dictionary<int, CostResult>();
	}

	private readonly string path;

	private readonly CraftCost calculator;

	private Dictionary<int, CostResult> values = new Dictionary<int, CostResult>();

	private bool dirty;

	public string Fingerprint { get; }

	public bool CacheHit { get; private set; }

	public PricingCache(string path, PriceReference reference, IReadOnlyList<MarketRecipe> recipes)
	{
		this.path = path;
		calculator = new CraftCost(reference, recipes);
		var value = new
		{
			Version = 1,
			Sources = reference.Sources,
			Recipes = recipes.OrderBy((MarketRecipe x) => x.ResultId).ToArray()
		};
		Fingerprint = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(value))));
		if (!File.Exists(path))
		{
			return;
		}
		try
		{
			Snapshot snapshot = JsonSerializer.Deserialize<Snapshot>(File.ReadAllText(path));
			if (snapshot?.Fingerprint == Fingerprint && snapshot.Values != null && snapshot.Values.All<KeyValuePair<int, CostResult>>(delegate(KeyValuePair<int, CostResult> x)
			{
				if (x.Key > 0 && x.Value != null && x.Value.Missing != null)
				{
					if (x.Value.Cost.HasValue)
					{
						decimal? cost = x.Value.Cost;
						return (cost.GetValueOrDefault() > default(decimal)) & cost.HasValue;
					}
					return true;
				}
				return false;
			}))
			{
				values = snapshot.Values;
				CacheHit = true;
			}
		}
		catch (Exception ex) when (((ex is JsonException || ex is IOException || ex is UnauthorizedAccessException) ? 1 : 0) != 0)
		{
		}
	}

	public CostResult Calculate(int gid)
	{
		if (values.TryGetValue(gid, out CostResult value))
		{
			return value;
		}
		value = calculator.Calculate(gid);
		values[gid] = value;
		dirty = true;
		return value;
	}

	public void Save()
	{
		if (dirty)
		{
			string sourceFileName = path + ".tmp";
			File.WriteAllText(sourceFileName, JsonSerializer.Serialize(new Snapshot
			{
				Fingerprint = Fingerprint,
				Values = values
			}));
			File.Move(sourceFileName, path, overwrite: true);
			dirty = false;
		}
	}
}
