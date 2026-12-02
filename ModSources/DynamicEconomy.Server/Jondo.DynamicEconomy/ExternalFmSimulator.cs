using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Jondo.Fm;
using Jondo.ModApi;

namespace Jondo.DynamicEconomy;

public sealed class ExternalFmSimulator
{
	public sealed class Objective
	{
		public string Mode { get; set; } = "Over";

		public string? Stat { get; set; }

		public int MinLevel { get; set; } = 1;

		public int MaxLevel { get; set; } = 200;

		public int Count { get; set; } = 1;

		public int[] ItemTypes { get; set; } = Array.Empty<int>();

		public string[] Profiles { get; set; } = Array.Empty<string>();

		public int[] IncludeGids { get; set; } = Array.Empty<int>();

		public int MaxListings { get; set; }

		public int MaxAgeHours { get; set; }

		public decimal Share { get; set; }

		public int NaturalMaxBelow { get; set; }

		public bool Secondary { get; set; }

		public string Status { get; set; } = "provisoire";

		public string Key => ((Stat == null) ? Mode : (Mode + ":" + Stat)) + (Secondary ? "+second" : "");

		public bool AppliesTo(int gid, int level, int type, string profile, Item item)
		{
			if (((level >= MinLevel && level <= MaxLevel) || IncludeGids.Contains(gid)) && (ItemTypes.Length == 0 || ItemTypes.Contains(type)) && (Profiles.Length == 0 || Profiles.Contains(profile)) && (Stat == null || Mode == "Normal" || (Mode == "Over" == item.Stats.Any((Stat s) => s.Key == Stat && s.High > 0) && (Mode == "Over" || item.Stats.All((Stat s) => s.Key != Stat)))) && (NaturalMaxBelow <= 0 || Mode != "Over" || Stat == null || item.Stats.All((Stat s) => s.Key != Stat || s.High < NaturalMaxBelow)))
			{
				if (!(Mode != "Over") && Stat != null)
				{
					return item.Stats.Any((Stat s) => s.Key != Stat && s.High > 0);
				}
				return true;
			}
			return false;
		}
	}

	public sealed class ExceptionalRule
	{
		public long Fixed { get; set; } = 1000000L;

		public decimal Percent { get; set; }

		public int VitaBonus { get; set; } = 150;

		public int ResBonus { get; set; } = 4;

		public int PercentBonus { get; set; } = 2;
	}

	public sealed class TuningSettings
	{
		public double VitaExceptionalChance { get; set; } = 0.005;

		public double PercentRareChance { get; set; } = 0.001;

		public double ResRareChance { get; set; } = 0.005;

		public decimal PerfectChance { get; set; } = 0.005m;

		public decimal NearPerfectChance { get; set; } = 0.02m;

		public Dictionary<string, double> ToKit()
		{
			return new Dictionary<string, double>
			{
				["vita_exceptional_chance"] = VitaExceptionalChance,
				["percent_rare_chance"] = PercentRareChance,
				["res_rare_chance"] = ResRareChance
			};
		}
	}

	public sealed class PriceBand
	{
		public decimal Percent { get; set; }

		public long Min { get; set; }

		public long Max { get; set; }

		public decimal Apply(decimal craft)
		{
			return Math.Clamp(craft * Percent / 100m, Min, Max);
		}
	}

	public sealed class PricingSettings
	{
		public static readonly string[] Order = new string[9] { "craft", "vita", "res", "pctDamage", "invoc", "po", "nearPerfect", "paPm", "perfect" };

		public Dictionary<string, PriceBand> Categories { get; set; } = new Dictionary<string, PriceBand>
		{
			["craft"] = new PriceBand
			{
				Percent = 20m,
				Min = 1000L,
				Max = 400000L
			},
			["vita"] = new PriceBand
			{
				Percent = 25m,
				Min = 2000L,
				Max = 500000L
			},
			["res"] = new PriceBand
			{
				Percent = 30m,
				Min = 5000L,
				Max = 750000L
			},
			["pctDamage"] = new PriceBand
			{
				Percent = 35m,
				Min = 7500L,
				Max = 850000L
			},
			["invoc"] = new PriceBand
			{
				Percent = 40m,
				Min = 10000L,
				Max = 1000000L
			},
			["po"] = new PriceBand
			{
				Percent = 50m,
				Min = 20000L,
				Max = 1500000L
			},
			["nearPerfect"] = new PriceBand
			{
				Percent = 60m,
				Min = 50000L,
				Max = 2000000L
			},
			["paPm"] = new PriceBand
			{
				Percent = 80m,
				Min = 100000L,
				Max = 3000000L
			},
			["perfect"] = new PriceBand
			{
				Percent = 100m,
				Min = 200000L,
				Max = 5000000L
			}
		};

		public int QualityMinLevel { get; set; } = 190;

		public int NearPerfectMaxMissingPoints { get; set; } = 2;

		public long MaxPrice { get; set; } = 1000000000L;

		public string Status { get; set; } = "provisoire";

		public decimal ExtraWeightBonusPercent { get; set; } = 2m;

		public decimal QualityBonusPercent { get; set; } = 5m;

		public ExceptionalRule Exceptional { get; set; } = new ExceptionalRule();

		public static string? CategoryOf(string? stat)
		{
			switch (stat)
			{
			case "vita":
				return "vita";
			case "pa":
			case "pm":
				return "paPm";
			case "po":
				return "po";
			case "invoc":
				return "invoc";
			default:
				if (!ElementalResistances.Contains(stat))
				{
					if (stat == "pct_res_melee" || stat == "pct_res_distance")
					{
						return "res";
					}
					if (PercentStats.Contains(stat))
					{
						return "pctDamage";
					}
					break;
				}
				return "res";
			case null:
				break;
			}
			return null;
		}

		public string Category(int level, string mode, string? stat, int? missingPoints, Extra? secondary = null)
		{
			List<string> list = new List<string> { "craft" };
			if ((mode == "Over" || mode == "Exo") ? true : false)
			{
				string text = CategoryOf(stat);
				if (text != null)
				{
					list.Add(text);
				}
				string text2 = CategoryOf(secondary?.Stat);
				if (text2 != null)
				{
					list.Add(text2);
				}
			}
			bool flag;
			switch (mode)
			{
			case "Over":
			case "Exo":
			case "Natural":
				flag = true;
				break;
			default:
				flag = false;
				break;
			}
			if (flag && missingPoints.HasValue)
			{
				int valueOrDefault = missingPoints.GetValueOrDefault();
				if (level >= QualityMinLevel)
				{
					if (valueOrDefault == 0)
					{
						list.Add("perfect");
					}
					else if (valueOrDefault <= NearPerfectMaxMissingPoints)
					{
						list.Add("nearPerfect");
					}
				}
			}
			return list.OrderBy((string c) => Array.IndexOf(Order, c)).Last();
		}

		public bool IsExceptional(string mode, string? stat, decimal? bonus)
		{
			decimal valueOrDefault = default(decimal);
			int num;
			if (bonus.HasValue)
			{
				valueOrDefault = bonus.GetValueOrDefault();
				num = ((stat != null) ? 1 : 0);
			}
			else
			{
				num = 0;
			}
			bool flag = (byte)num != 0;
			if (flag)
			{
				bool flag2 = (mode == "Over" && stat == "vita" && valueOrDefault >= (decimal)Exceptional.VitaBonus) || (mode == "Exo" && ElementalResistances.Contains(stat) && valueOrDefault >= (decimal)Exceptional.ResBonus);
				if (!flag2)
				{
					bool flag3 = ((mode == "Exo" || mode == "Over") ? true : false);
					flag2 = flag3 && PercentStats.Contains(stat) && valueOrDefault >= (decimal)Exceptional.PercentBonus;
				}
				flag = flag2;
			}
			return flag;
		}

		public long Price(long craft, int level, string mode, string? stat, int? missingPoints, Extra? secondary = null, decimal? quality = null, decimal? bonus = null, decimal? extraWeight = null, bool perfectMode = false)
		{
			string text = Category(level, mode, stat, missingPoints, secondary);
			decimal num = (perfectMode ? ((decimal)craft + Categories["craft"].Apply(craft)) : ((decimal)craft));
			decimal d = ((perfectMode && text == "craft") ? num : (num + Categories[text].Apply(num)));
			if (quality.HasValue)
			{
				decimal valueOrDefault = quality.GetValueOrDefault();
				d *= 1m + QualityBonusPercent / 100m * Math.Clamp(valueOrDefault, 0m, 1m);
			}
			if (extraWeight.HasValue)
			{
				decimal valueOrDefault2 = extraWeight.GetValueOrDefault();
				if (valueOrDefault2 > 0m)
				{
					d *= 1m + ExtraWeightBonusPercent / 100m * Math.Min(1m, valueOrDefault2 / 101m);
				}
			}
			if (IsExceptional(mode, stat, bonus))
			{
				d += (decimal)Exceptional.Fixed + (decimal)craft * Exceptional.Percent / 100m;
			}
			return (long)Math.Clamp(decimal.Ceiling(d), 1m, MaxPrice);
		}

		public void Validate()
		{
			bool flag = Categories == null || Order.Any((string c) => !Categories.TryGetValue(c, out PriceBand value) || value == null || value.Percent < 0m || value.Min < 0 || value.Min > value.Max) || Categories.Keys.Any((string k) => !Order.Contains(k));
			if (!flag)
			{
				long maxPrice = MaxPrice;
				bool flag2 = ((maxPrice < 1 || maxPrice > 1000000000) ? true : false);
				flag = flag2;
			}
			bool flag3 = flag;
			if (!flag3)
			{
				int qualityMinLevel = QualityMinLevel;
				bool flag2 = ((qualityMinLevel < 1 || qualityMinLevel > 200) ? true : false);
				flag3 = flag2;
			}
			bool flag4 = flag3;
			if (!flag4)
			{
				int qualityMinLevel = NearPerfectMaxMissingPoints;
				bool flag2 = ((qualityMinLevel < 1 || qualityMinLevel > 20) ? true : false);
				flag4 = flag2;
			}
			bool flag5 = flag4;
			if (!flag5)
			{
				decimal qualityBonusPercent = QualityBonusPercent;
				bool flag2 = ((qualityBonusPercent < 0m || qualityBonusPercent > 100m) ? true : false);
				flag5 = flag2;
			}
			bool flag6 = flag5;
			if (!flag6)
			{
				decimal qualityBonusPercent = ExtraWeightBonusPercent;
				bool flag2 = ((qualityBonusPercent < 0m || qualityBonusPercent > 20m) ? true : false);
				flag6 = flag2;
			}
			if (flag6 || Exceptional == null || Exceptional.Fixed < 0 || Exceptional.Percent < 0m || Exceptional.VitaBonus < 1 || Exceptional.ResBonus < 1 || Exceptional.PercentBonus < 1)
			{
				throw new InvalidDataException("Invalid FM pricing: the categories craft, vita, res, pctDamage, invoc, po, nearPerfect, paPm, perfect are required.");
			}
			for (int num = 1; num < Order.Length; num++)
			{
				PriceBand priceBand = Categories[Order[num - 1]];
				PriceBand priceBand2 = Categories[Order[num]];
				if (priceBand2.Percent < priceBand.Percent || priceBand2.Min < priceBand.Min || priceBand2.Max < priceBand.Max)
				{
					throw new InvalidDataException($"FM pricing order broken: {Order[num]} must not be cheaper than {Order[num - 1]} (percent, min and max).");
				}
			}
		}
	}

	public sealed class Settings
	{
		public string Engine { get; set; } = "python";

		public string PythonPath { get; set; } = "";

		public string KitDirectory { get; set; } = "";

		public string BridgePath { get; set; } = "";

		public string Version { get; set; } = "dynamiceconomy-fm-v0.9.31";

		public int[] ItemIds { get; set; } = Array.Empty<int>();

		public bool AllItems { get; set; }

		public int TimeoutSeconds { get; set; } = 30;

		public string EffectClassesPath { get; set; } = "fm-effect-classes.json";

		public int CraftStock { get; set; } = 3;

		public int MinFmListingsPerItem { get; set; } = 10;

		public string[] Profiles { get; set; } = new string[1] { "Standard" };

		public Objective[] Objectives { get; set; } = new Objective[2]
		{
			new Objective
			{
				Mode = "Over",
				Stat = "vita"
			},
			new Objective
			{
				Mode = "Exo"
			}
		};

		public int MinFmLevel { get; set; } = 20;

		public PricingSettings Pricing { get; set; } = new PricingSettings();

		public int MaxListingAgeHours { get; set; }

		public bool RegenerateOnStartup { get; set; }

		public TuningSettings Tuning { get; set; } = new TuningSettings();

		public SignatureSettings Signature { get; set; } = new SignatureSettings();

		public HuntingSettings Hunting { get; set; } = new HuntingSettings();

		public bool PerfectRolls { get; set; }

		public int PerfectCopies { get; set; } = 1;

		public ExoApMpSettings? ExoApMp { get; set; }

		public CustomProfile[] CustomProfiles { get; set; } = Array.Empty<CustomProfile>();

		public Dictionary<string, KitProfileSetting>? KitProfiles { get; set; }

		public GoalSettings? Goals { get; set; }

		public RuleSettings Rules { get; set; } = new RuleSettings();

		public void Resolve()
		{
			if (KitProfiles != null)
			{
				Profiles = new string[1] { "Standard" }.Concat(from p in KitProfiles
					where p.Value?.Active ?? false
					select p.Key).Distinct().ToArray();
			}
			ExtraItem[] array = ExoApMp?.Items;
			if (array != null)
			{
				ExoApMp.Pa = (from i in array
					where i?.Pa ?? false
					select i.Gid).Distinct().ToArray();
				ExoApMp.Pm = (from i in array
					where i?.Pm ?? false
					select i.Gid).Distinct().ToArray();
			}
			if (Goals != null)
			{
				Objectives = Goals.ToObjectives(ExoApMp ?? new ExoApMpSettings(), Profiles ?? Array.Empty<string>());
			}
			else
			{
				ExoApMpSettings exoApMp = ExoApMp;
				if (exoApMp != null)
				{
					Objective[] array2 = Objectives ?? Array.Empty<Objective>();
					foreach (Objective objective in array2)
					{
						bool flag = objective == null || objective.Mode != "Exo";
						if (!flag)
						{
							string stat = objective.Stat;
							bool flag2 = ((stat == "pa" || stat == "pm") ? true : false);
							flag = !flag2;
						}
						if (!flag)
						{
							objective.ItemTypes = exoApMp.ItemTypes ?? Array.Empty<int>();
							objective.IncludeGids = ((objective.Stat == "pa") ? exoApMp.Pa : exoApMp.Pm) ?? Array.Empty<int>();
							if (objective.Stat == "pm" && objective.Secondary)
							{
								objective.Share = exoApMp.PmAccompaniedChance;
							}
						}
					}
				}
			}
			CustomProfile[] array3 = CustomProfiles ?? Array.Empty<CustomProfile>();
			for (int num = 0; num < array3.Length; num++)
			{
				string text = array3[num]?.Name;
				if (text != null && text.Length > 0 && !(Profiles ?? Array.Empty<string>()).Contains(text))
				{
					Profiles = (Profiles ?? Array.Empty<string>()).Append(text).ToArray();
				}
			}
		}

		public void ApplyPolicyCheck(Settings fresh)
		{
			if (fresh.Engine != Engine || fresh.Version != Version || fresh.KitDirectory != KitDirectory || fresh.PythonPath != PythonPath || fresh.BridgePath != BridgePath || fresh.EffectClassesPath != EffectClassesPath || fresh.AllItems != AllItems || !fresh.ItemIds.SequenceEqual(ItemIds))
			{
				throw new InvalidDataException("kit, chemins ou liste d'objets modifiés : redémarrage nécessaire.");
			}
		}

		public void ApplyPolicy(Settings fresh)
		{
			ApplyPolicyCheck(fresh);
			CraftStock = fresh.CraftStock;
			MinFmListingsPerItem = fresh.MinFmListingsPerItem;
			Profiles = fresh.Profiles;
			Objectives = fresh.Objectives;
			MinFmLevel = fresh.MinFmLevel;
			Pricing = fresh.Pricing;
			MaxListingAgeHours = fresh.MaxListingAgeHours;
			TimeoutSeconds = fresh.TimeoutSeconds;
			Tuning = fresh.Tuning;
			PerfectRolls = fresh.PerfectRolls;
			PerfectCopies = fresh.PerfectCopies;
			Signature = fresh.Signature;
			Hunting = fresh.Hunting;
			ExoApMp = fresh.ExoApMp;
			CustomProfiles = fresh.CustomProfiles;
			Goals = fresh.Goals;
			Rules = fresh.Rules;
		}
	}

	public sealed class Goal
	{
		public int MinLevel { get; set; } = 1;

		public int MaxLevel { get; set; } = 200;

		public decimal Share { get; set; } = 1m;

		public int Count { get; set; } = 1;

		public int OverBelow { get; set; }
	}

	public sealed class GoalSettings
	{
		public static readonly string[] Elements = new string[4] { "res_terre", "res_feu", "res_eau", "res_air" };

		public static readonly string[] PctDamageStats = new string[4] { "pct_do_arme", "pct_do_melee", "pct_do_sort", "pct_do_distance" };

		public static readonly string[] PctResStats = new string[2] { "pct_res_melee", "pct_res_distance" };

		public const decimal PaAccompaniedShare = 0.25m;

		public const int SporadicMaxAgeHours = 24;

		public Goal Vita { get; set; } = new Goal
		{
			MinLevel = 20,
			Count = 2,
			OverBelow = 450
		};

		public Goal Res { get; set; } = new Goal
		{
			MinLevel = 190,
			OverBelow = 15
		};

		public Goal PctDamage { get; set; } = new Goal
		{
			MinLevel = 190,
			OverBelow = 6
		};

		public Goal PctRes { get; set; } = new Goal
		{
			MinLevel = 190,
			OverBelow = 10
		};

		public Goal Po { get; set; } = new Goal
		{
			MinLevel = 200,
			Share = 0.25m
		};

		public Goal Invoc { get; set; } = new Goal
		{
			MinLevel = 200,
			Share = 0.25m
		};

		public Goal Pa { get; set; } = new Goal
		{
			MinLevel = 150
		};

		public Goal Pm { get; set; } = new Goal
		{
			MinLevel = 150
		};

		public IEnumerable<(string Name, Goal Goal)> All()
		{
			return new(string, Goal)[8]
			{
				("vita", Vita),
				("res", Res),
				("pctDamage", PctDamage),
				("pctRes", PctRes),
				("po", Po),
				("invoc", Invoc),
				("pa", Pa),
				("pm", Pm)
			};
		}

		public Objective[] ToObjectives(ExoApMpSettings exo, string[] profiles)
		{
			List<Objective> list = new List<Objective>();
			bool flag = profiles.Contains("Standard");
			Both(Vita, new string[1] { "vita" });
			Both(Res, Elements);
			Both(PctDamage, PctDamageStats);
			Both(PctRes, PctResStats);
			(string, Goal)[] array = new(string, Goal)[2]
			{
				("po", Po),
				("invoc", Invoc)
			};
			for (int i = 0; i < array.Length; i++)
			{
				(string, Goal) tuple = array[i];
				Objective objective = Make(stat: tuple.Item1, g: tuple.Item2, mode: "Exo");
				objective.Profiles = ((!flag) ? Array.Empty<string>() : new string[1] { "Standard" });
				if (!flag)
				{
					objective.Count = 0;
				}
				objective.MaxAgeHours = 24;
				list.Add(objective);
			}
			(string, Goal, int[], decimal)[] array2 = new(string, Goal, int[], decimal)[2]
			{
				("pa", Pa, exo.Pa, 0.25m),
				("pm", Pm, exo.Pm, exo.PmAccompaniedChance)
			};
			for (int i = 0; i < array2.Length; i++)
			{
				(string, Goal, int[], decimal) tuple2 = array2[i];
				string item = tuple2.Item1;
				Goal item2 = tuple2.Item2;
				int[] item3 = tuple2.Item3;
				decimal item4 = tuple2.Item4;
				Objective objective2 = Make(item2, "Exo", item);
				Objective objective3 = Make(item2, "Exo", item);
				objective3.Secondary = true;
				objective3.Share = item4;
				objective3.Count = ((!(item4 <= 0m)) ? objective3.Count : 0);
				Objective[] array3 = new Objective[2] { objective2, objective3 };
				foreach (Objective obj in array3)
				{
					obj.ItemTypes = exo.ItemTypes ?? Array.Empty<int>();
					obj.IncludeGids = item3 ?? Array.Empty<int>();
				}
				list.Add(objective2);
				list.Add(objective3);
			}
			return list.ToArray();
			void Both(Goal g, IEnumerable<string> stats)
			{
				foreach (string stat in stats)
				{
					if (g.OverBelow > 0)
					{
						list.Add(Make(g, "Over", stat));
					}
					list.Add(Make(g, "Exo", stat));
				}
			}
			static Objective Make(Goal g, string mode, string stat)
			{
				return new Objective
				{
					Mode = mode,
					Stat = stat,
					MinLevel = g.MinLevel,
					MaxLevel = g.MaxLevel,
					Count = ((!(g.Share <= 0m)) ? g.Count : 0),
					Share = ((g.Share >= 1m) ? 0m : g.Share),
					NaturalMaxBelow = ((mode == "Over") ? g.OverBelow : 0),
					Status = "objectif regroupé"
				};
			}
		}

		public void Validate()
		{
			foreach (var item3 in All())
			{
				string item = item3.Name;
				Goal item2 = item3.Goal;
				bool flag = item2 == null;
				if (!flag)
				{
					int minLevel = item2.MinLevel;
					bool flag2 = ((minLevel < 1 || minLevel > 200) ? true : false);
					flag = flag2;
				}
				bool flag3 = flag;
				if (!flag3)
				{
					int minLevel = item2.MaxLevel;
					bool flag2 = ((minLevel < 1 || minLevel > 200) ? true : false);
					flag3 = flag2;
				}
				bool flag4 = flag3 || item2.MinLevel > item2.MaxLevel;
				if (!flag4)
				{
					decimal share = item2.Share;
					bool flag2 = ((share < 0m || share > 1m) ? true : false);
					flag4 = flag2;
				}
				bool flag5 = flag4;
				if (!flag5)
				{
					int minLevel = item2.Count;
					bool flag2 = ((minLevel < 0 || minLevel > 20) ? true : false);
					flag5 = flag2;
				}
				bool flag6 = flag5;
				if (!flag6)
				{
					int minLevel = item2.OverBelow;
					bool flag2 = ((minLevel < 0 || minLevel > 100000) ? true : false);
					flag6 = flag2;
				}
				if (flag6)
				{
					throw new InvalidDataException("Objectif « " + GoalName(item) + " » : niveaux de 1 à 200 dans l'ordre, apparition de 0 à 100 %, 0 à 20 jets.");
				}
				flag6 = item2.OverBelow > 0;
				if (flag6)
				{
					switch (item)
					{
					case "po":
					case "invoc":
					case "pa":
					case "pm":
						flag5 = true;
						break;
					default:
						flag5 = false;
						break;
					}
					flag6 = flag5;
				}
				if (flag6)
				{
					throw new InvalidDataException("Objectif « " + GoalName(item) + " » : exo seulement, pas de seuil d'over.");
				}
			}
		}

		public static string GoalName(string name)
		{
			return name switch
			{
				"vita" => "Vitalité", 
				"res" => "Résistance élémentaire", 
				"pctDamage" => "% dommages", 
				"pctRes" => "% résistance", 
				"po" => "Portée", 
				"invoc" => "Invocation", 
				"pa" => "Exo PA", 
				"pm" => "Exo PM", 
				_ => name, 
			};
		}
	}

	public sealed class Tolerance
	{
		public int Base { get; set; }

		public int Heavy { get; set; }
	}

	public sealed class RuleSettings
	{
		public static readonly IReadOnlyDictionary<string, string[]> ToleranceKeys = new Dictionary<string, string[]>
		{
			["damage"] = new string[1] { "dommages" },
			["vita"] = new string[1] { "vita" },
			["characteristics"] = new string[4] { "force", "intel", "chance", "agi" },
			["puissance"] = new string[1] { "puissance" },
			["wisdomProspecting"] = new string[2] { "sag", "pp" }
		};

		public string[] Ranking { get; set; } = Array.Empty<string>();

		public Dictionary<string, Tolerance> Tolerances { get; set; } = new Dictionary<string, Tolerance>();

		public decimal? LastRanksFloor { get; set; }

		public void Validate()
		{
			if (Ranking == null || Tolerances == null)
			{
				throw new InvalidDataException("Règles du simulateur manquantes.");
			}
			if (Ranking.Length != 0 && (Ranking.Length != SacrificeFamilies.Count || !Ranking.ToHashSet().SetEquals(SacrificeFamilies)))
			{
				throw new InvalidDataException("Ordre des sacrifices : chaque famille une fois.");
			}
			bool flag3;
			foreach (KeyValuePair<string, Tolerance> tolerance2 in Tolerances)
			{
				tolerance2.Deconstruct(out var key, out var value);
				string key2 = key;
				Tolerance tolerance = value;
				bool flag = !ToleranceKeys.ContainsKey(key2) || tolerance == null;
				if (!flag)
				{
					int num = tolerance.Base;
					bool flag2 = ((num < 0 || num > 1000) ? true : false);
					flag = flag2;
				}
				flag3 = flag;
				if (!flag3)
				{
					int num = tolerance.Heavy;
					bool flag2 = ((num < 0 || num > 1000) ? true : false);
					flag3 = flag2;
				}
				if (flag3)
				{
					throw new InvalidDataException("Tolérances : des points de 0 à 1 000, pour les dommages, la Vitalité, les caractéristiques, la Puissance, la Sagesse et la Prospection.");
				}
			}
			decimal? lastRanksFloor = LastRanksFloor;
			if (lastRanksFloor.HasValue)
			{
				decimal valueOrDefault = lastRanksFloor.GetValueOrDefault();
				if (valueOrDefault < 0m || valueOrDefault > 1m)
				{
					flag3 = true;
					goto IL_0153;
				}
			}
			flag3 = false;
			goto IL_0153;
			IL_0153:
			if (flag3)
			{
				throw new InvalidDataException("Frein des deux derniers rangs : de 0 à 100 % du maximum.");
			}
		}

		public Dictionary<string, object>? ToKit(IReadOnlyDictionary<string, int> heavyFrom)
		{
			Dictionary<string, object> dictionary = new Dictionary<string, object>();
			if (Ranking.Length != 0)
			{
				dictionary["ranking"] = Ranking;
			}
			Dictionary<string, object> dictionary2 = new Dictionary<string, object>();
			foreach (KeyValuePair<string, Tolerance> tolerance2 in Tolerances)
			{
				tolerance2.Deconstruct(out var key, out var value);
				string key2 = key;
				Tolerance tolerance = value;
				string[] array = ToleranceKeys[key2];
				foreach (string key3 in array)
				{
					if (heavyFrom.TryGetValue(key3, out var value2))
					{
						dictionary2[key3] = new Dictionary<string, int>
						{
							["base"] = tolerance.Base,
							["heavy"] = tolerance.Heavy,
							["heavy_from"] = value2
						};
					}
				}
			}
			if (dictionary2.Count > 0)
			{
				dictionary["tolerances"] = dictionary2;
			}
			decimal? lastRanksFloor = LastRanksFloor;
			if (lastRanksFloor.HasValue)
			{
				decimal valueOrDefault = lastRanksFloor.GetValueOrDefault();
				if (heavyFrom.ContainsKey("sag"))
				{
					dictionary["last_ranks_floor"] = (double)valueOrDefault;
				}
			}
			if (dictionary.Count != 0)
			{
				return dictionary;
			}
			return null;
		}
	}

	public sealed class KitProfileSetting
	{
		public bool Active { get; set; } = true;
	}

	public sealed class ExtraItem
	{
		public int Gid { get; set; }

		public bool Pa { get; set; }

		public bool Pm { get; set; }
	}

	public sealed class ExoApMpSettings
	{
		public ExtraItem[]? Items { get; set; }

		public int[] ItemTypes { get; set; } = new int[2] { 9, 82 };

		public int[] Pa { get; set; } = Array.Empty<int>();

		public int[] Pm { get; set; } = Array.Empty<int>();

		public decimal PmAccompaniedChance { get; set; } = 0.05m;
	}

	public sealed class CustomProfile
	{
		public string Name { get; set; } = "";

		public string Detection { get; set; } = "";

		public string Max1 { get; set; } = "";

		public string Max2 { get; set; } = "";

		public string[] Kept => new string[2] { Max1, Max2 }.Where((string f) => !string.IsNullOrEmpty(f)).Distinct().ToArray();
	}

	public sealed class SignatureSettings
	{
		public bool Enabled { get; set; } = true;

		public string Name { get; set; } = "Econome";

		public string? Wanted
		{
			get
			{
				if (!Enabled)
				{
					return null;
				}
				return Name.Trim();
			}
		}
	}

	public sealed class HuntingSettings
	{
		public string Mode { get; set; } = "share";

		public int Percent { get; set; } = 10;

		public bool Applies(int seed)
		{
			if (!(Mode == "all"))
			{
				if (Percent > 0)
				{
					return (int)((uint)seed % 100u) < Percent;
				}
				return false;
			}
			return true;
		}
	}

	public record Stat(string Key, int Low, int High, string Category, string Family);

	public record Item(string Key, string Name, int Level, IReadOnlyList<Stat> Stats);

	public record Request(int Gid, int Seed, Item Item, string Mode = "Normal", string? Stat = null, string Profile = "Standard", bool? Second = null, Dictionary<string, double>? Tuning = null, string[]? Families = null, Dictionary<string, object>? Rules = null);

	public record Extra(string Stat, string Mode, int Bonus);

	public record Result(int Gid, int Seed, Dictionary<string, int>? Stats, decimal? Quality, string? Mode, string? Error, string? Stat = null, decimal? Bonus = null, string? Profile = null, Extra? Secondary = null);

	private record Response(string Version, Result[] Results);

	public record Forged(Dictionary<int, int> Values, HashSet<int> OverEffects, Dictionary<int, int> AddedEffects);

	public static readonly IReadOnlySet<string> ElementalResistances = new HashSet<string> { "res_neutre", "res_terre", "res_feu", "res_eau", "res_air" };

	public static readonly IReadOnlySet<string> CriticalStats = new HashSet<string> { "pa", "pm", "po", "invoc" };

	public static readonly IReadOnlySet<int> NoFmTypes = new HashSet<int> { 151, 23, 217 };

	public static readonly IReadOnlySet<string> PercentStats = new HashSet<string> { "pct_do_arme", "pct_do_melee", "pct_do_sort", "pct_do_distance", "pct_res_distance", "pct_res_melee" };

	public static readonly IReadOnlySet<string> SacrificeFamilies = new HashSet<string>
	{
		"piege", "pods", "renvoi", "soins", "esquive", "res_pou", "do_pou", "tacle", "retrait", "res_fixe",
		"res_crit", "fuite", "initiative", "pp", "sag"
	};

	private static readonly JsonSerializerOptions Json = new JsonSerializerOptions(JsonSerializerDefaults.Web);

	private readonly Settings settings;

	private readonly string pythonPath = "";

	private readonly string kitDirectory = "";

	private readonly string bridgePath = "";

	private readonly NaturalSimulator? native;

	public string KitIdentity { get; }

	public FmEffectClasses Classes { get; }

	public IReadOnlyDictionary<string, IReadOnlySet<string>> KitProfiles { get; }

	public Settings Options => settings;

	public IReadOnlyDictionary<string, decimal> RuneWeights { get; }

	public IReadOnlyDictionary<string, int> KitHeavyFrom { get; }

	public static decimal? NaturalQuality(SimulatorTemplate template, string serializedEffects)
	{
		Dictionary<int, long> values = new Dictionary<int, long>();
		try
		{
			foreach (JsonElement item in JsonDocument.Parse(serializedEffects).RootElement.EnumerateArray())
			{
				if (item.ValueKind == JsonValueKind.Array && item.GetArrayLength() >= 2 && item[0].ValueKind == JsonValueKind.Number && item[1].ValueKind == JsonValueKind.Number)
				{
					values.TryAdd(item[0].GetInt32(), item[1].GetInt64());
				}
			}
		}
		catch (JsonException)
		{
			return null;
		}
		decimal[] array = (from l in template.Lines
			where l.ScalarWeighted && !l.Malus && l.Line.Max > l.Line.Min && values.ContainsKey(l.Line.EffectId)
			select Math.Clamp((decimal)(values[l.Line.EffectId] - l.Line.Min) / (decimal)(l.Line.Max - l.Line.Min), 0m, 1m)).ToArray();
		if (array.Length != 0)
		{
			return array.Average();
		}
		return null;
	}

	public static void Validate(Settings settings)
	{
		settings.Goals?.Validate();
		(settings.Rules ?? throw new InvalidDataException("Règles du simulateur manquantes.")).Validate();
		if ((settings.Objectives ?? Array.Empty<Objective>()).Any((Objective o) => o?.Stat == "res_neutre"))
		{
			throw new InvalidDataException("La résistance Neutre n'est jamais un objectif (ni exo ni over).");
		}
		int perfectCopies = settings.PerfectCopies;
		if ((perfectCopies < 1 || perfectCopies > 20) ? true : false)
		{
			throw new InvalidDataException("Jets parfaits : de 1 à 20 exemplaires par objet.");
		}
		ExoApMpSettings exoApMp = settings.ExoApMp;
		bool flag = exoApMp != null;
		bool flag2;
		bool flag3;
		if (flag)
		{
			flag2 = exoApMp.ItemTypes == null || exoApMp.Pa == null || exoApMp.Pm == null || exoApMp.Pa.Concat(exoApMp.Pm).Any((int g) => g <= 0);
			if (!flag2)
			{
				decimal pmAccompaniedChance = exoApMp.PmAccompaniedChance;
				flag3 = ((pmAccompaniedChance < 0m || pmAccompaniedChance > 1m) ? true : false);
				flag2 = flag3;
			}
			flag = flag2;
		}
		if (flag)
		{
			throw new InvalidDataException("Exo PA / PM : types et objets ajoutés valides, chance du PM accompagné entre 0 et 100 %.");
		}
		CustomProfile[] array = settings.CustomProfiles ?? Array.Empty<CustomProfile>();
		CustomProfile[] array2 = array;
		foreach (CustomProfile customProfile in array2)
		{
			flag = customProfile == null;
			if (!flag)
			{
				int length = customProfile.Name.Trim().Length;
				flag2 = ((length < 1 || length > 30) ? true : false);
				flag = flag2;
			}
			if (flag || !SacrificeFamilies.Contains(customProfile.Detection) || new string[2] { customProfile.Max1, customProfile.Max2 }.Any((string f) => !string.IsNullOrEmpty(f) && !SacrificeFamilies.Contains(f)) || customProfile.Kept.Length == 0)
			{
				throw new InvalidDataException("Profil créé « " + customProfile?.Name + " » : un nom de 1 à 30 caractères, une caractéristique de détection et une ou deux caractéristiques gardées au maximum.");
			}
		}
		if (array.Select((CustomProfile c) => c.Name.Trim()).Distinct<string>(StringComparer.OrdinalIgnoreCase).Count() != array.Length)
		{
			throw new InvalidDataException("Profils créés : deux profils portent le même nom.");
		}
		flag = settings.Signature == null || settings.Signature.Name == null;
		if (!flag)
		{
			perfectCopies = settings.Signature.Name.Trim().Length;
			flag2 = ((perfectCopies < 1 || perfectCopies > 40) ? true : false);
			flag = flag2;
		}
		if (flag)
		{
			throw new InvalidDataException("Signature : le nom doit compter de 1 à 40 caractères.");
		}
		flag = settings.Hunting == null;
		string mode;
		if (!flag)
		{
			mode = settings.Hunting.Mode;
			flag3 = ((mode == "all" || mode == "share") ? true : false);
			flag = !flag3;
		}
		flag2 = flag;
		if (!flag2)
		{
			perfectCopies = settings.Hunting.Percent;
			flag3 = ((perfectCopies < 0 || perfectCopies > 100) ? true : false);
			flag2 = flag3;
		}
		if (flag2)
		{
			throw new InvalidDataException("Armes de chasse : « toutes » ou une part comprise entre 0 et 100 %.");
		}
		mode = settings.Engine;
		flag2 = ((mode == "native" || mode == "python") ? true : false);
		flag = !flag2 || string.IsNullOrWhiteSpace(settings.Version) || (settings.Engine == "python" && new string[3] { settings.PythonPath, settings.KitDirectory, settings.BridgePath }.Any(string.IsNullOrWhiteSpace));
		if (!flag)
		{
			perfectCopies = settings.TimeoutSeconds;
			bool flag4 = ((perfectCopies < 1 || perfectCopies > 120) ? true : false);
			flag = flag4;
		}
		flag3 = flag;
		if (!flag3)
		{
			perfectCopies = settings.CraftStock;
			bool flag4 = ((perfectCopies < 0 || perfectCopies > 20) ? true : false);
			flag3 = flag4;
		}
		bool flag5 = flag3;
		if (!flag5)
		{
			perfectCopies = settings.MinFmListingsPerItem;
			bool flag4 = ((perfectCopies < 0 || perfectCopies > 100) ? true : false);
			flag5 = flag4;
		}
		bool flag6 = flag5;
		if (!flag6)
		{
			perfectCopies = settings.MinFmLevel;
			bool flag4 = ((perfectCopies < 1 || perfectCopies > 200) ? true : false);
			flag6 = flag4;
		}
		bool flag7 = flag6 || settings.Profiles == null || settings.Profiles.Length == 0 || settings.Profiles.Distinct().Count() != settings.Profiles.Length || settings.Objectives == null || settings.Objectives.Any(delegate(Objective o)
		{
			bool flag13 = o == null;
			if (!flag13)
			{
				bool flag14;
				switch (o.Mode)
				{
				case "Normal":
				case "Over":
				case "Exo":
					flag14 = true;
					break;
				default:
					flag14 = false;
					break;
				}
				flag13 = !flag14;
			}
			bool flag15 = flag13 || o.MinLevel > o.MaxLevel || (o.Mode == "Normal" && o.Stat != null);
			if (!flag15)
			{
				int count = o.Count;
				bool flag14 = ((count < 0 || count > 20) ? true : false);
				flag15 = flag14;
			}
			bool flag16 = flag15 || o.ItemTypes == null || o.Profiles == null || o.Profiles.Any((string p) => !settings.Profiles.Contains(p)) || o.IncludeGids == null || o.IncludeGids.Any((int g) => g <= 0) || o.MaxListings < 0;
			if (!flag16)
			{
				int count = o.MaxAgeHours;
				bool flag14 = ((count < 0 || count > 8760) ? true : false);
				flag16 = flag14;
			}
			bool flag17 = flag16;
			if (!flag17)
			{
				decimal share = o.Share;
				bool flag14 = ((share < 0m || share > 1m) ? true : false);
				flag17 = flag14;
			}
			return flag17 || o.NaturalMaxBelow < 0 || (o.Secondary && (!(o.Mode == "Exo") || o.Stat == null || !CriticalStats.Contains(o.Stat)));
		}) || settings.Objectives.Select((Objective o) => o.Key).Distinct().Count() != settings.Objectives.Length;
		if (!flag7)
		{
			perfectCopies = settings.MaxListingAgeHours;
			bool flag4 = ((perfectCopies < 0 || perfectCopies > 8760) ? true : false);
			flag7 = flag4;
		}
		bool flag8 = flag7 || settings.Pricing == null || settings.Tuning == null;
		if (!flag8)
		{
			double vitaExceptionalChance = settings.Tuning.VitaExceptionalChance;
			bool flag4 = ((vitaExceptionalChance < 0.0 || vitaExceptionalChance > 1.0) ? true : false);
			flag8 = flag4;
		}
		bool flag9 = flag8;
		if (!flag9)
		{
			double vitaExceptionalChance = settings.Tuning.PercentRareChance;
			bool flag4 = ((vitaExceptionalChance < 0.0 || vitaExceptionalChance > 1.0) ? true : false);
			flag9 = flag4;
		}
		bool flag10 = flag9;
		if (!flag10)
		{
			double vitaExceptionalChance = settings.Tuning.ResRareChance;
			bool flag4 = ((vitaExceptionalChance < 0.0 || vitaExceptionalChance > 1.0) ? true : false);
			flag10 = flag4;
		}
		bool flag11 = flag10;
		if (!flag11)
		{
			decimal pmAccompaniedChance = settings.Tuning.PerfectChance;
			bool flag4 = ((pmAccompaniedChance < 0m || pmAccompaniedChance > 1m) ? true : false);
			flag11 = flag4;
		}
		bool flag12 = flag11;
		if (!flag12)
		{
			decimal pmAccompaniedChance = settings.Tuning.NearPerfectChance;
			bool flag4 = ((pmAccompaniedChance < 0m || pmAccompaniedChance > 1m) ? true : false);
			flag12 = flag4;
		}
		if (flag12 || settings.Tuning.PerfectChance + settings.Tuning.NearPerfectChance > 1m || settings.ItemIds == null || (settings.AllItems ? ((byte)settings.ItemIds.Length != 0) : (settings.ItemIds.Length == 0)) || settings.ItemIds.Any((int id) => id <= 0) || settings.ItemIds.Distinct().Count() != settings.ItemIds.Length)
		{
			throw new InvalidDataException("Invalid external FM configuration.");
		}
		settings.Pricing.Validate();
	}

	public ExternalFmSimulator(Settings settings, string directory)
	{
		this.settings = settings;
		Validate(settings);
		if (settings.Engine == "native")
		{
			if (settings.Version != NaturalSimulator.Version)
			{
				throw new InvalidDataException("Version du moteur FM intégrée : " + NaturalSimulator.Version + ".");
			}
			native = new NaturalSimulator();
			KitIdentity = NaturalSimulator.Version + " (C#)";
			Classes = FmEffectClasses.LoadEmbedded();
			if (Classes.Kit != settings.Version)
			{
				throw new InvalidDataException("Le classement des effets ne correspond pas au moteur intégré.");
			}
			KitProfiles = NaturalSimulator.KitProfiles;
			KitHeavyFrom = NaturalSimulator.HeavyThresholds;
			RuneWeights = NaturalSimulator.RuneWeights;
			CheckProfiles(settings);
			return;
		}
		pythonPath = Path.GetFullPath(settings.PythonPath, directory);
		kitDirectory = Path.GetFullPath(settings.KitDirectory, directory);
		bridgePath = Path.GetFullPath(settings.BridgePath, directory);
		if (!File.Exists(pythonPath) || !File.Exists(bridgePath) || !File.Exists(Path.Combine(kitDirectory, "dynamiceconomy_fm.py")))
		{
			throw new FileNotFoundException("External FM Python, bridge or simulator missing.");
		}
		KitIdentity = VerifyKit(kitDirectory, settings.Version);
		if (string.IsNullOrWhiteSpace(settings.EffectClassesPath))
		{
			throw new InvalidDataException("FM effect classes path missing.");
		}
		Classes = FmEffectClasses.Load(Path.GetFullPath(settings.EffectClassesPath, directory));
		if (Classes.Kit != settings.Version)
		{
			throw new InvalidDataException($"FM effect classes target {Classes.Kit}, not {settings.Version}.");
		}
		KitProfiles = LoadKitProfiles(kitDirectory);
		KitHeavyFrom = LoadKitHeavyFrom(kitDirectory);
		RuneWeights = LoadRuneWeights(kitDirectory);
		CheckProfiles(settings);
	}

	public void CheckProfiles(Settings candidate)
	{
		HashSet<string> customs = (candidate.CustomProfiles ?? Array.Empty<CustomProfile>()).Select((CustomProfile c) => c.Name).ToHashSet();
		string[] array = customs.Where(KitProfiles.ContainsKey).ToArray();
		if (array.Length != 0)
		{
			throw new InvalidDataException("Profil créé portant le nom d'un profil du kit : " + string.Join(", ", array) + ".");
		}
		string[] array2 = candidate.Profiles.Where((string p) => !KitProfiles.ContainsKey(p) && !customs.Contains(p)).ToArray();
		if (array2.Length != 0)
		{
			throw new InvalidDataException("FM profiles unknown to the kit: " + string.Join(',', array2) + ".");
		}
	}

	private CustomProfile? Custom(string profile)
	{
		return (settings.CustomProfiles ?? Array.Empty<CustomProfile>()).FirstOrDefault((CustomProfile c) => c.Name == profile);
	}

	public string[]? CustomFamilies(string profile)
	{
		return Custom(profile)?.Kept;
	}

	private static IReadOnlyDictionary<string, decimal> LoadRuneWeights(string kit)
	{
		using JsonDocument jsonDocument = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(kit, "poids_runes.json")));
		Dictionary<string, decimal> dictionary = new Dictionary<string, decimal>();
		foreach (JsonElement item in jsonDocument.RootElement.GetProperty("lignes").EnumerateArray())
		{
			if (item.TryGetProperty("key", out var value) && item.TryGetProperty("poids_par_point", out var value2) && value2.TryGetDecimal(out var value3))
			{
				dictionary[value.GetString()] = value3;
			}
		}
		return dictionary;
	}

	public decimal? ExtraWeight(Result result)
	{
		string mode = result.Mode;
		bool flag = ((mode == "Over" || mode == "Exo") ? true : false);
		if (flag && result.Stat != null)
		{
			decimal? bonus = result.Bonus;
			if (bonus.HasValue && bonus.GetValueOrDefault() > 0m && RuneWeights.TryGetValue(result.Stat, out var value))
			{
				decimal value2 = result.Bonus.Value * value;
				Extra secondary = result.Secondary;
				if ((object)secondary != null && RuneWeights.TryGetValue(secondary.Stat, out var value3))
				{
					value2 += (decimal)secondary.Bonus * value3;
				}
				return value2;
			}
		}
		return null;
	}

	public Dictionary<string, object>? KitRules()
	{
		if (KitHeavyFrom.Count != 0)
		{
			return settings.Rules.ToKit(KitHeavyFrom);
		}
		return null;
	}

	private static IReadOnlyDictionary<string, int> LoadKitHeavyFrom(string kit)
	{
		using JsonDocument jsonDocument = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(kit, "config.json")));
		if (!jsonDocument.RootElement.TryGetProperty("tolerances", out var value) || value.ValueKind != JsonValueKind.Object)
		{
			return new Dictionary<string, int>();
		}
		return (from t in value.EnumerateObject()
			where t.Value.TryGetProperty("heavy_from", out var _)
			select t).ToDictionary((JsonProperty t) => t.Name, (JsonProperty t) => t.Value.GetProperty("heavy_from").GetInt32());
	}

	private static IReadOnlyDictionary<string, IReadOnlySet<string>> LoadKitProfiles(string kit)
	{
		using JsonDocument jsonDocument = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(kit, "config.json")));
		if (!jsonDocument.RootElement.TryGetProperty("profiles", out var value) || value.ValueKind != JsonValueKind.Object)
		{
			return new Dictionary<string, IReadOnlySet<string>> { ["Standard"] = new HashSet<string>() };
		}
		return ((IEnumerable<JsonProperty>)value.EnumerateObject()).ToDictionary((Func<JsonProperty, string>)((JsonProperty p) => p.Name), (Func<JsonProperty, IReadOnlySet<string>>)((JsonProperty p) => (from x in p.Value.EnumerateArray()
			select x.GetString()).ToHashSet()));
	}

	public static string VerifyKit(string kitDirectory, string expectedVersion)
	{
		string path = Path.Combine(kitDirectory, "MANIFEST.json");
		if (!File.Exists(path))
		{
			throw new InvalidDataException("FM kit has no MANIFEST.json: use an extracted reference kit, not a working copy.");
		}
		byte[] array = File.ReadAllBytes(path);
		using JsonDocument jsonDocument = JsonDocument.Parse(array);
		if (jsonDocument.RootElement.TryGetProperty("version", out var value) && value.ValueKind == JsonValueKind.String)
		{
			JsonElement value2 = jsonDocument.RootElement;
			if (value2.TryGetProperty("fichiers", out var value3) && value3.ValueKind == JsonValueKind.Object)
			{
				if ("dynamiceconomy-fm-v" + value.GetString() != expectedVersion)
				{
					throw new InvalidDataException($"FM kit version {value.GetString()} differs from configured {expectedVersion}.");
				}
				string fullPath = Path.GetFullPath(kitDirectory);
				int num = 0;
				foreach (JsonProperty item in value3.EnumerateObject())
				{
					string fullPath2 = Path.GetFullPath(Path.Combine(fullPath, item.Name));
					if (!fullPath2.StartsWith(fullPath + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) || !File.Exists(fullPath2))
					{
						throw new InvalidDataException("FM kit file missing: " + item.Name + ".");
					}
					using FileStream source = File.OpenRead(fullPath2);
					string a = Convert.ToHexString(SHA256.HashData(source));
					value2 = item.Value;
					if (!string.Equals(a, value2.GetString(), StringComparison.OrdinalIgnoreCase))
					{
						throw new InvalidDataException("FM kit file altered: " + item.Name + ".");
					}
					num++;
				}
				string[] array2 = new string[3] { "dynamiceconomy_fm.py", "config.json", "poids_runes.json" };
				foreach (string text in array2)
				{
					if (!value3.TryGetProperty(text, out value2))
					{
						throw new InvalidDataException("FM kit manifest omits " + text + ".");
					}
				}
				string value4 = Convert.ToHexString(SHA256.HashData(array)).Substring(0, 16);
				return $"{expectedVersion} files={num} manifest={value4}";
			}
		}
		throw new InvalidDataException("Invalid FM kit manifest.");
	}

	public static Request CreateRequest(SimulatorTemplate template, int seed, FmEffectClasses classes)
	{
		NativeTemplateLine[] source = EligibleLines(template, classes).ToArray();
		Stat[] array = source.Select(delegate(NativeTemplateLine line)
		{
			if (!classes.Effects.TryGetValue(line.EffectId, out FmEffectClasses.EffectClass value))
			{
				throw new InvalidDataException($"GID {template.Gid}: unsupported FM effect {line.EffectId}.");
			}
			return new Stat(value.Key, line.Min, line.Max, value.Category, value.Family);
		}).ToArray();
		if (array.Length == 0)
		{
			throw new InvalidDataException($"GID {template.Gid}: no FM line (spell or technical effects only).");
		}
		if (array.Any((Stat s) => s.Low < 1) || array.Select((Stat s) => s.Key).Distinct().Count() != array.Length || source.Any((NativeTemplateLine l) => template.Lines.Count((SimulatorTemplateLine t) => t.Line.EffectId == l.EffectId) != 1))
		{
			throw new InvalidDataException($"GID {template.Gid}: ambiguous FM lines.");
		}
		string text = template.Gid.ToString(CultureInfo.InvariantCulture);
		return new Request(template.Gid, seed, new Item(text, text, template.Level, array));
	}

	public string[] ApplicableProfiles(Item item)
	{
		return settings.Profiles.Where(delegate(string p)
		{
			CustomProfile custom = Custom(p);
			IReadOnlySet<string> families;
			return (custom == null) ? (KitProfiles.TryGetValue(p, out families) && (families.Count == 0 || item.Stats.Any((Stat s) => s.Category == "sacrifice" && families.Contains(s.Family)))) : item.Stats.Any((Stat s) => s.Category == "sacrifice" && s.Family == custom.Detection);
		}).ToArray();
	}

	public static int? MissingPoints(Item item, Result result)
	{
		if (result.Stats == null || item.Stats.All((Stat s) => s.Low == s.High))
		{
			return null;
		}
		return item.Stats.Sum((Stat s) => (!result.Stats.TryGetValue(s.Key, out var value)) ? s.High : Math.Max(0, s.High - value));
	}

	public static Dictionary<int, int> MinimizedMaluses(SimulatorTemplate template)
	{
		return template.Lines.Where((SimulatorTemplateLine l) => l.Malus && l.ScalarWeighted && template.Lines.Count((SimulatorTemplateLine t) => t.Line.EffectId == l.Line.EffectId) == 1).ToDictionary((SimulatorTemplateLine l) => l.Line.EffectId, (SimulatorTemplateLine l) => Math.Min(l.Line.Min, l.Line.Max));
	}

	public static Dictionary<int, int> Validate(SimulatorTemplate template, Result result, FmEffectClasses classes)
	{
		Forged forged = ValidateForged(template, result, classes);
		if (forged.OverEffects.Count != 0 || forged.AddedEffects.Count != 0)
		{
			throw new InvalidDataException("Invalid Normal jet returned by FM simulator.");
		}
		return forged.Values;
	}

	public static Forged ValidateForged(SimulatorTemplate template, Result result, FmEffectClasses classes)
	{
		FmEffectClasses classes2 = classes;
		SimulatorTemplate template2 = template;
		Result result2 = result;
		NativeTemplateLine[] array = EligibleLines(template2, classes2).ToArray();
		bool flag;
		switch (result2.Mode)
		{
		case "Normal":
		case "Over":
		case "Exo":
			flag = true;
			break;
		default:
			flag = false;
			break;
		}
		bool flag2 = !flag || result2.Stats == null;
		bool flag3;
		if (!flag2)
		{
			decimal? quality = result2.Quality;
			if (quality.HasValue)
			{
				decimal valueOrDefault = quality.GetValueOrDefault();
				if (valueOrDefault < 0m || valueOrDefault > 1m)
				{
					flag3 = true;
					goto IL_00cc;
				}
			}
			flag3 = false;
			goto IL_00cc;
		}
		goto IL_00d0;
		IL_00cc:
		flag2 = flag3;
		goto IL_00d0;
		IL_00d0:
		if (flag2)
		{
			throw new InvalidDataException("Invalid jet returned by FM simulator.");
		}
		if (result2.Mode != "Normal" && (string.IsNullOrEmpty(result2.Stat) || !(result2.Bonus > (decimal?)0m)))
		{
			throw new InvalidDataException("Over/Exo jet without target or bonus.");
		}
		Extra secondary = result2.Secondary;
		flag2 = secondary != null;
		if (flag2)
		{
			flag = result2.Mode != "Exo";
			if (!flag)
			{
				string mode = secondary.Mode;
				flag3 = ((mode == "Over" || mode == "Exo") ? true : false);
				flag = !flag3;
			}
			flag2 = flag || secondary.Bonus <= 0 || secondary.Stat == result2.Stat;
		}
		if (flag2)
		{
			throw new InvalidDataException("Invalid secondary extra returned by FM simulator.");
		}
		int num = array.Length + ((result2.Mode == "Exo") ? 1 : 0) + ((secondary?.Mode == "Exo") ? 1 : 0);
		if (result2.Stats.Count != num)
		{
			throw new InvalidDataException("FM simulator returned an unexpected set of lines.");
		}
		Dictionary<int, int> dictionary = new Dictionary<int, int>();
		HashSet<int> hashSet = new HashSet<int>();
		NativeTemplateLine[] array2 = array;
		int num2 = 0;
		while (num2 < array2.Length)
		{
			NativeTemplateLine nativeTemplateLine = array2[num2];
			if (!classes2.Effects.TryGetValue(nativeTemplateLine.EffectId, out FmEffectClasses.EffectClass value) || !result2.Stats.TryGetValue(value.Key, out var value2) || value2 <= 0)
			{
				throw new InvalidDataException($"Simulator value missing for effect {nativeTemplateLine.EffectId}.");
			}
			bool num3 = result2.Mode == "Over" && value.Key == result2.Stat;
			bool flag4 = (object)secondary != null && secondary.Mode == "Over" && value.Key == secondary.Stat;
			int num4;
			if (!num3)
			{
				num4 = ((flag4 ? (value2 != nativeTemplateLine.Max + secondary.Bonus) : (value2 > nativeTemplateLine.Max)) ? 1 : 0);
			}
			else
			{
				if (value2 <= nativeTemplateLine.Max)
				{
					goto IL_03c2;
				}
				decimal num5 = value2;
				decimal valueOrDefault = nativeTemplateLine.Max;
				decimal? bonus = result2.Bonus;
				decimal? quality = (decimal?)valueOrDefault + bonus;
				num4 = (((num5 > quality.GetValueOrDefault()) & quality.HasValue) ? 1 : 0);
			}
			if (num4 == 0)
			{
				if (num3 || flag4)
				{
					hashSet.Add(nativeTemplateLine.EffectId);
				}
				dictionary.Add(nativeTemplateLine.EffectId, value2);
				num2++;
				continue;
			}
			goto IL_03c2;
			IL_03c2:
			throw new InvalidDataException($"Simulator value outside bounds for effect {nativeTemplateLine.EffectId}.");
		}
		if ((result2.Mode == "Over" || ((object)secondary != null && secondary.Mode == "Over")) && hashSet.Count != 1)
		{
			throw new InvalidDataException("Over target is not a natural FM line.");
		}
		Dictionary<int, int> added = new Dictionary<int, int>();
		if (result2.Mode == "Exo")
		{
			Add(result2.Stat, result2.Bonus.Value);
		}
		if ((object)secondary != null && secondary.Mode == "Exo")
		{
			Add(secondary.Stat, secondary.Bonus);
		}
		return new Forged(dictionary, hashSet, added);
		void Add(string stat, decimal num6)
		{
			FmEffectClasses.EffectClass effect = classes2.Effects.Values.SingleOrDefault((FmEffectClasses.EffectClass e) => e.Key == stat) ?? throw new InvalidDataException("Exo target " + stat + " has no Jondo effect.");
			if (template2.Lines.Any((SimulatorTemplateLine l) => l.Line.EffectId == effect.Id) || added.ContainsKey(effect.Id) || !result2.Stats.TryGetValue(effect.Key, out var value3) || value3 <= 0 || (decimal)value3 != num6)
			{
				throw new InvalidDataException("Exo line invalid or already present.");
			}
			added.Add(effect.Id, value3);
		}
	}

	public static Dictionary<int, int> PerfectValues(SimulatorTemplate template, FmEffectClasses classes)
	{
		return (from l in EligibleLines(template, classes)
			where template.Lines.Count((SimulatorTemplateLine t) => t.Line.EffectId == l.EffectId) == 1
			select l).ToDictionary((NativeTemplateLine l) => l.EffectId, (NativeTemplateLine l) => Math.Max(l.Min, l.Max));
	}

	private static IEnumerable<NativeTemplateLine> EligibleLines(SimulatorTemplate template, FmEffectClasses classes)
	{
		return from line in template.Lines
			where line.ScalarWeighted && !line.Malus && !classes.TechnicalEffects.Contains(line.Line.EffectId)
			select line.Line;
	}

	public async Task<Result[]> GenerateAsync(Request[] requests, CancellationToken cancel = default(CancellationToken))
	{
		if (native != null)
		{
			CancellationTokenSource nativeTimeout = CancellationTokenSource.CreateLinkedTokenSource(cancel);
			try
			{
				nativeTimeout.CancelAfter(TimeSpan.FromSeconds(settings.TimeoutSeconds));
				try
				{
					return await Task.Run(() => GenerateNative(native, requests, nativeTimeout.Token), nativeTimeout.Token);
				}
				catch (OperationCanceledException) when (!cancel.IsCancellationRequested)
				{
					throw new TimeoutException("FM simulator timed out.");
				}
			}
			finally
			{
				if (nativeTimeout != null)
				{
					((IDisposable)nativeTimeout).Dispose();
				}
			}
		}
		ProcessStartInfo processStartInfo = new ProcessStartInfo(pythonPath)
		{
			UseShellExecute = false,
			CreateNoWindow = true,
			WorkingDirectory = kitDirectory,
			RedirectStandardInput = true,
			RedirectStandardOutput = true,
			RedirectStandardError = true,
			StandardInputEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false),
			StandardOutputEncoding = Encoding.UTF8,
			StandardErrorEncoding = Encoding.UTF8
		};
		processStartInfo.ArgumentList.Add(bridgePath);
		processStartInfo.ArgumentList.Add(kitDirectory);
		using Process process = Process.Start(processStartInfo) ?? throw new IOException("Could not launch the FM simulator.");
		using CancellationTokenSource timeout = CancellationTokenSource.CreateLinkedTokenSource(cancel);
		timeout.CancelAfter(TimeSpan.FromSeconds(settings.TimeoutSeconds));
		try
		{
			Task<string> output = process.StandardOutput.ReadToEndAsync(timeout.Token);
			Task<string> errors = process.StandardError.ReadToEndAsync(timeout.Token);
			await process.StandardInput.WriteAsync(JsonSerializer.Serialize(requests, Json).AsMemory(), timeout.Token);
			process.StandardInput.Close();
			await process.WaitForExitAsync(timeout.Token);
			string text = await errors;
			if (process.ExitCode != 0)
			{
				throw new InvalidDataException($"FM simulator exited with code {process.ExitCode}: {text.Trim()}");
			}
			Response response = JsonSerializer.Deserialize<Response>(await output, Json);
			if (response == null || response.Version != settings.Version || response.Results == null || !response.Results.Select((Result x) => (Gid: x.Gid, Seed: x.Seed)).SequenceEqual(requests.Select((Request x) => (Gid: x.Gid, Seed: x.Seed))))
			{
				throw new InvalidDataException("FM simulator version or response identity mismatch.");
			}
			return response.Results;
		}
		catch (OperationCanceledException) when (timeout.IsCancellationRequested && !cancel.IsCancellationRequested)
		{
			throw new TimeoutException("FM simulator timed out.");
		}
		finally
		{
			if (!process.HasExited)
			{
				process.Kill(entireProcessTree: true);
			}
		}
	}

	private static Result[] GenerateNative(NaturalSimulator simulator, Request[] requests, CancellationToken cancel)
	{
		Result[] array = new Result[requests.Length];
		for (int i = 0; i < requests.Length; i++)
		{
			cancel.ThrowIfCancellationRequested();
			Request request = requests[i];
			NaturalSimulator.Item item = new NaturalSimulator.Item(request.Item.Key, request.Item.Level, request.Item.Stats.Select((Stat line) => new NaturalSimulator.Stat(line.Key, line.Low, line.High, line.Category, line.Family)).ToArray());
			NaturalSimulator.Rules rules = null;
			Dictionary<string, object> rules2 = request.Rules;
			if (rules2 != null)
			{
				Dictionary<string, object> dictionary = rules2.GetValueOrDefault("tolerances") as Dictionary<string, object>;
				rules = new NaturalSimulator.Rules(rules2.GetValueOrDefault("ranking") as string[], dictionary?.ToDictionary((KeyValuePair<string, object> entry) => entry.Key, delegate(KeyValuePair<string, object> entry)
				{
					Dictionary<string, int> dictionary2 = (Dictionary<string, int>)entry.Value;
					return new NaturalSimulator.Tolerance(dictionary2["base"], dictionary2["heavy"], dictionary2["heavy_from"]);
				}), rules2.GetValueOrDefault("last_ranks_floor") as double?);
			}
			NaturalSimulator.Jet jet = simulator.Generate(item, request.Seed, request.Profile, request.Families, rules, cancel, request.Mode, request.Stat, request.Second, request.Tuning);
			int num = i;
			int gid = request.Gid;
			int seed = request.Seed;
			Dictionary<string, int> stats = jet.Stats?.ToDictionary();
			decimal? quality = (decimal?)jet.Quality;
			string mode = ((jet.Stats == null) ? null : request.Mode);
			string? error = jet.Error;
			string? stat = jet.Stat;
			decimal? bonus = jet.Bonus;
			string profile = request.Profile;
			NaturalSimulator.Extra secondary = jet.Secondary;
			array[num] = new Result(gid, seed, stats, quality, mode, error, stat, bonus, profile, ((object)secondary != null) ? new Extra(secondary.Stat, secondary.Mode, secondary.Bonus) : null);
		}
		return array;
	}
}
