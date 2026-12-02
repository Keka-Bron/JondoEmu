using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
using Jondo.ModApi;

namespace Jondo.DynamicEconomy;

public sealed class LotPolicy
{
	public sealed class Settings
	{
		public long Max10 { get; set; } = 10000000L;

		public long Max100 { get; set; } = 5000000L;

		public long Max1000 { get; set; } = 500000L;

		public int[] UnlimitedGids { get; set; } = new int[2] { 14635, 15263 };

		public int[] ExcludedGids { get; set; } = new int[2] { 1557, 1558 };

		public int MinBulkRecipeQuantity { get; set; } = 100;

		public int MinBulkRecipeCount { get; set; } = 3;
	}

	private readonly Settings settings;

	private readonly HashSet<int> unlimited;

	private readonly HashSet<int> eligible;

	private readonly HashSet<int> excluded;

	private readonly HashSet<int> boss;

	private readonly HashSet<int> nonSimpleRunes;

	private readonly HashSet<int> exclusiveBoss50;

	public string Fingerprint { get; }

	public LotPolicy(Settings settings, LotSourceEvidence evidence, IReadOnlyList<MarketRecipe>? recipes = null)
	{
		this.settings = settings ?? throw new ArgumentNullException("settings");
		if (settings.Max10 < 1 || settings.Max100 < 1 || settings.Max1000 < 1 || settings.MinBulkRecipeQuantity < 1 || settings.MinBulkRecipeCount < 2 || settings.UnlimitedGids == null || settings.ExcludedGids == null)
		{
			throw new InvalidDataException("Invalid lot limits.");
		}
		unlimited = settings.UnlimitedGids.ToHashSet();
		excluded = settings.ExcludedGids.ToHashSet();
		boss = evidence.BossDrops.ToHashSet();
		nonSimpleRunes = (evidence.Runes ?? new HashSet<int>()).Except(evidence.SimpleRunes).ToHashSet();
		exclusiveBoss50 = (evidence.ExclusiveBoss50 ?? new HashSet<int>()).Except(evidence.Harvested).Except(evidence.Runes ?? new HashSet<int>()).Except(unlimited)
			.ToHashSet();
		if (recipes != null)
		{
			exclusiveBoss50.ExceptWith(recipes.Select((MarketRecipe x) => x.ResultId));
		}
		if (recipes != null && evidence.Runes != null)
		{
			foreach (MarketRecipe recipe in recipes)
			{
				if (evidence.Runes.Contains(recipe.ResultId) && recipe.Ingredients.Any((RecipePart i) => evidence.Runes.Contains(i.ItemId)))
				{
					nonSimpleRunes.Add(recipe.ResultId);
				}
			}
		}
		eligible = evidence.Harvested.Concat(evidence.SimpleRunes).ToHashSet();
		if (recipes != null)
		{
			foreach (IGrouping<int, (int, int)> item in from x in recipes.SelectMany((MarketRecipe r) => from i in r.Ingredients
					where i.Quantity >= settings.MinBulkRecipeQuantity
					select (ItemId: i.ItemId, ResultId: r.ResultId)).Distinct()
				group x by x.ItemId)
			{
				if (item.Count() >= settings.MinBulkRecipeCount)
				{
					eligible.Add(item.Key);
				}
			}
		}
		Fingerprint = Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new
		{
			Version = 2,
			Max10 = settings.Max10,
			Max100 = settings.Max100,
			Max1000 = settings.Max1000,
			Unlimited = unlimited.Order().ToArray(),
			Excluded = excluded.Order().ToArray(),
			Eligible = eligible.Order().ToArray(),
			Boss = boss.Order().ToArray(),
			ExclusiveBoss50 = exclusiveBoss50.Order().ToArray(),
			NonSimpleRunes = nonSimpleRunes.Order().ToArray()
		})));
	}

	public bool Allows(int gid, int quantity, long totalPrice)
	{
		if (gid <= 0 || totalPrice <= 0)
		{
			return false;
		}
		bool flag;
		switch (quantity)
		{
		case 1:
		case 10:
		case 100:
		case 1000:
			flag = true;
			break;
		default:
			flag = false;
			break;
		}
		if (!flag)
		{
			return false;
		}
		if (quantity >= 100 && exclusiveBoss50.Contains(gid))
		{
			return false;
		}
		flag = quantity == 1000;
		if (flag)
		{
			bool flag2 = (uint)(gid - 1557) <= 1u;
			flag = flag2;
		}
		if (flag)
		{
			return false;
		}
		if (unlimited.Contains(gid))
		{
			return true;
		}
		return quantity switch
		{
			1 => true, 
			10 => totalPrice <= settings.Max10, 
			100 => totalPrice <= settings.Max100, 
			1000 => !boss.Contains(gid) && !excluded.Contains(gid) && !nonSimpleRunes.Contains(gid) && eligible.Contains(gid) && totalPrice <= settings.Max1000, 
			_ => false, 
		};
	}
}
