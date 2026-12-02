using System.Collections.Generic;

namespace Jondo.DynamicEconomy;

public static class CatalogDepth
{
	public const int Mass = 5;

	public const int Other = 2;

	public const int SafetyCap = 100000;

	private static readonly HashSet<int> Collectibles = new HashSet<int> { 18, 121, 331, 332, 333 };

	public static int Of(int house, int type)
	{
		bool flag = ((house == 1261 || (uint)(house - 1263) <= 1u) ? true : false);
		if (!flag && (house != 1265 || Collectibles.Contains(type)))
		{
			return 2;
		}
		return 5;
	}
}
