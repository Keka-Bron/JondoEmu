using System.Collections.Generic;
using System.Linq;

namespace Jondo.DynamicEconomy;

public static class WeaponElements
{
	public const int Neutral = 100;

	public const int Water = 96;

	public const int Air = 98;

	public const int Fire = 99;

	public const int PotionPercent = 85;

	public static int[] Of(IEnumerable<string> statKeys)
	{
		HashSet<string> hashSet = statKeys.ToHashSet();
		List<int> elements = new List<int>();
		if (hashSet.Contains("force"))
		{
			Add(100);
		}
		if (hashSet.Contains("intel"))
		{
			Add(99);
		}
		if (hashSet.Contains("chance"))
		{
			Add(96);
		}
		if (hashSet.Contains("agi"))
		{
			Add(98);
		}
		if (hashSet.Contains("puissance"))
		{
			Add(100);
			Add(99);
			Add(96);
			Add(98);
		}
		if (elements.Count == 0)
		{
			Add(100);
		}
		return elements.Order().Reverse().ToArray();
		void Add(int e)
		{
			if (!elements.Contains(e))
			{
				elements.Add(e);
			}
		}
	}

	public static string Name(int element)
	{
		return element switch
		{
			99 => "Feu", 
			96 => "Eau", 
			98 => "Air", 
			_ => "Neutre", 
		};
	}
}
