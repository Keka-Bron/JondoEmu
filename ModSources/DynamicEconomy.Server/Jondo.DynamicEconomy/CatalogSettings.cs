using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

namespace Jondo.DynamicEconomy;

public sealed class CatalogSettings
{
	public sealed class GroupPrice
	{
		public string Mode { get; set; } = "cap";

		public long Amount { get; set; }

		public Dictionary<string, long> Levels { get; set; } = new Dictionary<string, long>();

		public bool SellsUnpriced
		{
			get
			{
				if (Mode == "fixed")
				{
					if (Amount <= 0)
					{
						return Levels.Values.Any((long a) => a > 0);
					}
					return true;
				}
				return false;
			}
		}

		public long AmountFor(string? level)
		{
			if (level == null || !Levels.TryGetValue(level, out var value) || value <= 0)
			{
				return Amount;
			}
			return value;
		}

		public decimal Apply(decimal reference, string? level)
		{
			long num = AmountFor(level);
			if (num <= 0)
			{
				return reference;
			}
			if (!(Mode == "fixed"))
			{
				return Math.Min(reference, num);
			}
			return num;
		}
	}

	public sealed class HouseSettings
	{
		public string Name { get; set; } = "";

		public int Tiers { get; set; } = 1;

		public decimal TierStepPercent { get; set; } = 10m;

		public int CopiesPerTier { get; set; } = 2;

		public int MaxListings { get; set; }
	}

	public sealed class Rule
	{
		public string Name { get; set; } = "";

		public int[] Houses { get; set; } = Array.Empty<int>();

		public int[] ItemTypes { get; set; } = Array.Empty<int>();

		public int[] Gids { get; set; } = Array.Empty<int>();

		public int[] Lots { get; set; } = Array.Empty<int>();

		public long MaxUnitPrice { get; set; }

		public bool IncludeUnpriced { get; set; }

		public long UnpricedPrice { get; set; }

		public bool IncludeNonTradable { get; set; }

		public bool Exclude { get; set; }

		public bool Matches(int house, int type, int gid)
		{
			if ((Houses.Length == 0 || Houses.Contains(house)) && (ItemTypes.Length == 0 || ItemTypes.Contains(type)))
			{
				if (Gids.Length != 0)
				{
					return Gids.Contains(gid);
				}
				return true;
			}
			return false;
		}
	}

	private static readonly Dictionary<int, string> TypeNames = new Dictionary<int, string>
	{
		[18] = "familier",
		[121] = "montilier",
		[331] = "dragodinde",
		[332] = "muldo",
		[333] = "volkorne",
		[209] = "nourriture de familier",
		[328] = "âme d'archimonstre",
		[327] = "âme de gardien de donjon",
		[83] = "pierre d'âme"
	};

	private static readonly HouseSettings Flat = new HouseSettings();

	public Dictionary<int, HouseSettings> Houses { get; set; } = new Dictionary<int, HouseSettings>();

	public List<Rule> Rules { get; set; } = new List<Rule>();

	public Dictionary<string, GroupPrice> Prices { get; set; } = new Dictionary<string, GroupPrice>();

	public Dictionary<string, string[]> Levels { get; set; } = new Dictionary<string, string[]>();

	public int[]? Sell { get; set; }

	public bool Sells(int house)
	{
		if (house != 1262 && Sell != null)
		{
			return Sell.Contains(house);
		}
		return true;
	}

	public string[]? LevelKeys(int house, int type)
	{
		string text = GroupOf(house, type);
		bool flag = ((text == "pets" || text == "mounts") ? true : false);
		if (!flag || !Levels.TryGetValue(GroupOf(house, type), out string[] value) || value == null || value.Length <= 0)
		{
			return null;
		}
		return value;
	}

	public static int ResolveLevel(string key, int min, int max)
	{
		if (!(key == "min"))
		{
			if (key == "max")
			{
				return max;
			}
			return Math.Clamp(int.Parse(key, CultureInfo.InvariantCulture), min, max);
		}
		return min;
	}

	public static string? GroupOf(int house, int type)
	{
		if (house == 1267)
		{
			return "cosmetics";
		}
		string result;
		switch (type)
		{
		case 18:
			result = "pets";
			break;
		case 121:
			result = "montiliers";
			break;
		case 331:
		case 332:
		case 333:
			result = "mounts";
			break;
		default:
			result = null;
			break;
		}
		return result;
	}

	public GroupPrice? PriceFor(int house, int type)
	{
		string text = GroupOf(house, type);
		if (text == null || !Prices.TryGetValue(text, out GroupPrice value))
		{
			return null;
		}
		return value;
	}

	public static string TypeName(int type)
	{
		if (!TypeNames.TryGetValue(type, out string value))
		{
			return type.ToString(CultureInfo.InvariantCulture);
		}
		return $"{type} {value}";
	}

	public HouseSettings House(int id)
	{
		if (!Houses.TryGetValue(id, out HouseSettings value))
		{
			return Flat;
		}
		return value;
	}

	public Rule? Match(int house, int type, int gid)
	{
		return Rules.FirstOrDefault((Rule r) => r.Matches(house, type, gid));
	}

	public void Validate()
	{
		foreach (KeyValuePair<int, HouseSettings> house in Houses)
		{
			house.Deconstruct(out var key, out var value);
			int num = key;
			HouseSettings houseSettings = value;
			bool flag = ((num < 1261 || num > 1267) ? true : false);
			bool flag2 = flag || houseSettings == null;
			if (!flag2)
			{
				key = houseSettings.Tiers;
				bool flag3 = ((key < 1 || key > 20) ? true : false);
				flag2 = flag3;
			}
			bool flag4 = flag2;
			if (!flag4)
			{
				decimal tierStepPercent = houseSettings.TierStepPercent;
				bool flag3 = ((tierStepPercent <= 0m || tierStepPercent > 100m) ? true : false);
				flag4 = flag3;
			}
			bool flag5 = flag4;
			if (!flag5)
			{
				key = houseSettings.CopiesPerTier;
				bool flag3 = ((key < 1 || key > 20) ? true : false);
				flag5 = flag3;
			}
			bool flag6 = flag5;
			if (!flag6)
			{
				key = houseSettings.MaxListings;
				bool flag3 = ((key < 0 || key > 200000) ? true : false);
				flag6 = flag3;
			}
			if (flag6)
			{
				throw new InvalidDataException($"catalog.houses.{num} invalide (tiers 1..20, tierStepPercent ]0..100], copiesPerTier 1..20, maxListings 0..200000).");
			}
		}
		string key2;
		foreach (KeyValuePair<string, GroupPrice> price in Prices)
		{
			price.Deconstruct(out key2, out var value2);
			string text = key2;
			GroupPrice groupPrice = value2;
			bool flag6;
			switch (text)
			{
			case "cosmetics":
			case "pets":
			case "mounts":
			case "montiliers":
				flag6 = true;
				break;
			default:
				flag6 = false;
				break;
			}
			if (!flag6)
			{
				throw new InvalidDataException("Prix : groupe inconnu « " + text + " » (cosmetics, pets, mounts, montiliers).");
			}
			flag6 = groupPrice == null;
			if (!flag6)
			{
				key2 = groupPrice.Mode;
				bool flag5 = ((key2 == "cap" || key2 == "fixed") ? true : false);
				flag6 = !flag5;
			}
			if (flag6)
			{
				throw new InvalidDataException("Prix « " + text + " » : le mode doit être plafond (cap) ou prix unique (fixed).");
			}
			long amount = groupPrice.Amount;
			flag6 = ((amount < 0 || amount > 1000000000) ? true : false);
			if (flag6 || groupPrice.Levels == null || groupPrice.Levels.Values.Any((long a) => (a < 0 || a > 1000000000) ? true : false))
			{
				throw new InvalidDataException("Prix « " + text + " » : chaque montant doit être compris entre 0 et 1 000 000 000 kamas.");
			}
		}
		foreach (KeyValuePair<string, string[]> level in Levels)
		{
			level.Deconstruct(out key2, out var value3);
			string text2 = key2;
			string[] array = value3;
			if ((!(text2 == "pets") && !(text2 == "mounts")) || 1 == 0)
			{
				throw new InvalidDataException("Niveaux : groupe inconnu « " + text2 + " » (pets, mounts).");
			}
			if (array == null || array.Any((string k) => ((!(k == "min") && !(k == "max")) || 1 == 0) && (!int.TryParse(k, out var result) || result < 0 || result > 200)))
			{
				throw new InvalidDataException("Niveaux « " + text2 + " » : « min », « max » ou un niveau de 0 à 200.");
			}
		}
		foreach (Rule rule in Rules)
		{
			if (rule == null || rule.Houses == null || rule.ItemTypes == null || rule.Gids == null || rule.Lots == null)
			{
				throw new InvalidDataException("catalog.rules : règle incomplète.");
			}
			if (rule.MaxUnitPrice < 0 || rule.UnpricedPrice < 0 || rule.Lots.Any(delegate(int q)
			{
				bool flag7;
				switch (q)
				{
				case 1:
				case 10:
				case 100:
				case 1000:
					flag7 = true;
					break;
				default:
					flag7 = false;
					break;
				}
				return !flag7;
			}))
			{
				throw new InvalidDataException("catalog.rules « " + rule.Name + " » : prix négatif ou taille de lot autre que 1, 10, 100, 1000.");
			}
		}
	}

	public static CatalogSettings Default()
	{
		CatalogSettings catalogSettings = new CatalogSettings();
		catalogSettings.Houses = new Dictionary<int, HouseSettings>
		{
			[1261] = new HouseSettings
			{
				Name = "Ressources",
				Tiers = 1,
				CopiesPerTier = 5,
				MaxListings = 45000
			},
			[1263] = new HouseSettings
			{
				Name = "Consommables",
				Tiers = 1,
				CopiesPerTier = 5,
				MaxListings = 20000
			},
			[1264] = new HouseSettings
			{
				Name = "Runes",
				Tiers = 1,
				CopiesPerTier = 5,
				MaxListings = 5000
			},
			[1265] = new HouseSettings
			{
				Name = "Créatures",
				Tiers = 1,
				CopiesPerTier = 2
			},
			[1266] = new HouseSettings
			{
				Name = "Âmes",
				Tiers = 1,
				CopiesPerTier = 2
			},
			[1267] = new HouseSettings
			{
				Name = "Cosmétiques",
				Tiers = 1,
				CopiesPerTier = 2
			}
		};
		catalogSettings.Rules = new List<Rule>
		{
			new Rule
			{
				Name = "Familiers",
				ItemTypes = new int[1] { 18 },
				Lots = new int[1] { 1 },
				IncludeUnpriced = true
			},
			new Rule
			{
				Name = "Montiliers",
				ItemTypes = new int[1] { 121 },
				Lots = new int[1] { 1 }
			},
			new Rule
			{
				Name = "Dragodindes, Muldos, Volkornes",
				ItemTypes = new int[3] { 331, 332, 333 },
				Lots = new int[1] { 1 }
			},
			new Rule
			{
				Name = "Âmes d'archimonstre",
				ItemTypes = new int[1] { 328 },
				Lots = new int[1] { 1 }
			},
			new Rule
			{
				Name = "Âmes de gardien de donjon",
				ItemTypes = new int[1] { 327 },
				Exclude = true
			},
			new Rule
			{
				Name = "Cosmétiques",
				Houses = new int[1] { 1267 },
				IncludeUnpriced = true,
				IncludeNonTradable = true
			}
		};
		catalogSettings.Prices = new Dictionary<string, GroupPrice>
		{
			["cosmetics"] = new GroupPrice
			{
				Mode = "cap",
				Amount = 1000000L
			},
			["pets"] = new GroupPrice
			{
				Mode = "cap",
				Levels = new Dictionary<string, long>
				{
					["min"] = 1000000L,
					["80"] = 1000000L,
					["max"] = 1000000L
				}
			},
			["mounts"] = new GroupPrice
			{
				Mode = "cap",
				Levels = new Dictionary<string, long>
				{
					["min"] = 0L,
					["max"] = 0L
				}
			},
			["montiliers"] = new GroupPrice
			{
				Mode = "cap",
				Amount = 10000000L
			}
		};
		catalogSettings.Levels = new Dictionary<string, string[]>
		{
			["pets"] = new string[1] { "min" },
			["mounts"] = new string[1] { "min" }
		};
		return catalogSettings;
	}
}
