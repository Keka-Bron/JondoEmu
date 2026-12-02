using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Threading;

namespace Jondo.Fm;

public sealed class NaturalSimulator
{
	private sealed class Refused : Exception
	{
		public Refused(string code)
			: base(code)
		{
		}
	}

	public sealed record Stat(string Key, int Low, int High, string Category, string Family = "");

	public sealed record Item(string Key, int Level, IReadOnlyList<Stat> Stats);

	public sealed record Tolerance(int Base, int Heavy, int HeavyFrom);

	public sealed record Rules(IReadOnlyList<string>? Ranking = null, IReadOnlyDictionary<string, Tolerance>? Tolerances = null, double? LastRanksFloor = null);

	public sealed record Extra(string Stat, string Mode, int Bonus);

	public sealed record Jet(IReadOnlyDictionary<string, int>? Stats, double? Quality, string? Error = null, string? Stat = null, int? Bonus = null, Extra? Secondary = null);

	private sealed record Line(Stat Stat, double Weight)
	{
		public string Key => Stat.Key;

		public string Family => Stat.Family;

		public string Category => Stat.Category;

		public int Low => Stat.Low;

		public int High => Stat.High;

		public int Step
		{
			get
			{
				if (!(Key == "pods"))
				{
					return 1;
				}
				return 2;
			}
		}
	}

	private readonly record struct Loss(int Weight, int Points, double Mass);

	private readonly record struct State(int Deficit, int Points);

	private static readonly JsonElement Config = LoadResource("Jondo.Fm.Rules.json");

	private static readonly JsonElement QualityConfig = Config.GetProperty("qualite");

	private static readonly JsonElement Core = Config.GetProperty("core");

	private static readonly JsonElement Common = Core.GetProperty("common");

	private static readonly Dictionary<string, JsonElement> WeightRows = LoadResource("Jondo.Fm.Weights.json").GetProperty("lignes").EnumerateArray().ToDictionary((JsonElement row) => row.GetProperty("key").GetString());

	private static readonly Dictionary<string, (double Weight, string Status)> Weights = WeightRows.Values.ToDictionary((JsonElement row) => row.GetProperty("key").GetString(), (JsonElement row) => (Number(row, "poids_par_point"), row.GetProperty("statut").GetString()));

	private static readonly Dictionary<string, string[]> Profiles = Config.GetProperty("profiles").EnumerateObject().ToDictionary((JsonProperty row) => row.Name, (JsonProperty row) => (from value in row.Value.EnumerateArray()
		select value.GetString()).ToArray());

	private static readonly Dictionary<string, Tolerance> Tolerances = Config.GetProperty("tolerances").EnumerateObject().ToDictionary((JsonProperty row) => row.Name, (JsonProperty row) => new Tolerance(row.Value.GetProperty("base").GetInt32(), row.Value.GetProperty("heavy").GetInt32(), row.Value.GetProperty("heavy_from").GetInt32()));

	private static readonly (string Family, double Weight)[] Ranking = new(string, double)[15]
	{
		("piege", 3.5),
		("pods", 3.5),
		("renvoi", 3.2),
		("soins", 3.0),
		("esquive", 2.6),
		("res_pou", 2.55),
		("do_pou", 2.35),
		("tacle", 1.98),
		("retrait", 1.86),
		("res_fixe", 1.74),
		("res_crit", 1.6),
		("fuite", 1.44),
		("initiative", 1.38),
		("pp", 1.28),
		("sag", 1.1)
	};

	private static readonly Dictionary<string, double> Wells = new Dictionary<string, double>
	{
		["pa"] = 100.0,
		["pm"] = 90.0,
		["po"] = 51.0,
		["invoc"] = 30.0
	};

	private static JsonElement ExtraConfig => Config.GetProperty("extra");

	private static JsonElement Vitality => ExtraConfig.GetProperty("vitality");

	private static JsonElement CriticalConfig => ExtraConfig.GetProperty("critical");

	private static JsonElement Resistances => ExtraConfig.GetProperty("resistance_percent");

	private static JsonElement Percent => ExtraConfig.GetProperty("percent_damage");

	private static JsonElement StrategyConfig => Config.GetProperty("strategy");

	public static string Version => "dynamiceconomy-fm-v" + Config.GetProperty("schema_version").GetString();

	public static IReadOnlyDictionary<string, decimal> RuneWeights => WeightRows.ToDictionary<KeyValuePair<string, JsonElement>, string, decimal>((KeyValuePair<string, JsonElement> row) => row.Key, (KeyValuePair<string, JsonElement> row) => Unit(row.Key));

	public static IReadOnlyDictionary<string, IReadOnlySet<string>> KitProfiles => Profiles.ToDictionary<KeyValuePair<string, string[]>, string, IReadOnlySet<string>>((KeyValuePair<string, string[]> row) => row.Key, (KeyValuePair<string, string[]> row) => row.Value.ToHashSet());

	public static IReadOnlyDictionary<string, int> HeavyThresholds => Tolerances.ToDictionary<KeyValuePair<string, Tolerance>, string, int>((KeyValuePair<string, Tolerance> row) => row.Key, (KeyValuePair<string, Tolerance> row) => row.Value.HeavyFrom);

	private static int Integer(JsonElement row, string key)
	{
		return row.GetProperty(key).GetInt32();
	}

	private static string[] Names(JsonElement list)
	{
		return (from value in list.EnumerateArray()
			select value.GetString()).ToArray();
	}

	private static bool IsResistance(string key)
	{
		if (key != "vita")
		{
			return Names(ExtraConfig.GetProperty("supported_extra_keys")).Contains(key);
		}
		return false;
	}

	private static decimal Unit(string key)
	{
		return WeightRows[key].GetProperty("poids_par_point").GetDecimal();
	}

	private static decimal ExtraUnit(string key)
	{
		if (!(key == "vita"))
		{
			if (!IsResistance(key))
			{
				return Unit(key);
			}
			return Resistances.GetProperty("weight").GetDecimal();
		}
		return Vitality.GetProperty("weight").GetDecimal();
	}

	private static PythonRandom Rng(Item item, string scope, string mode, int seed)
	{
		return new PythonRandom(FormattableString.Invariant(FormattableStringFactory.Create("{0}|{1}|{2}|{3}|{4}", Core.GetProperty("rng_namespace").GetString(), item.Key, scope, mode, seed)));
	}

	private static double Chance(IReadOnlyDictionary<string, double>? tuning, string name, JsonElement config, string key)
	{
		double num = tuning?.GetValueOrDefault(name, Number(config, key)) ?? Number(config, key);
		if (!double.IsFinite(num) || num < 0.0 || num > 1.0)
		{
			throw new Refused("Réglage " + name + " invalide");
		}
		return num;
	}

	private static (string Stat, int Bonus, int? OrdinaryCeiling) AutomaticExtra(Item item, List<Line> lines, Line[] wells, double reference, string family, string mode, string? requested, int seed, IReadOnlyDictionary<string, double>? tuning)
	{
		PythonRandom pythonRandom = Rng(item, "Montant", mode, seed);
		bool over = mode == "Over";
		int num = Integer(ExtraConfig, "resistance_from_level");
		int num2 = Integer(Vitality, "over_max_level");
		bool flag = item.Level < num;
		JsonElement property = Vitality.GetProperty("large_over");
		JsonElement property2 = property.GetProperty("tiers");
		int num3 = Integer(property2, "courant");
		int num4 = Integer(property2, "exceptionnel");
		int overLimit = Integer(ExtraConfig, "over_line_weight_limit");
		int num5 = Integer(ExtraConfig, "extra_weight_limit");
		Line line = lines.Find((Line line4) => line4.Key == "vita");
		int? ordinaryCeiling = null;
		int num12;
		string stat;
		if (flag || (requested == "vita" && item.Level <= num2))
		{
			if ((requested != null && !(requested == "vita")) || 1 == 0)
			{
				throw new Refused("OBJECTIF_HORS_NIVEAU");
			}
			if (over != (line != null))
			{
				throw new Refused("OVER_EXO_INCOMPATIBLE_AVEC_FICHE");
			}
			if ((object)line != null && line.High <= 0)
			{
				throw new Refused("OVER_MALUS_NON_ARBITRE");
			}
			bool flag2 = over && line.High >= Integer(property, "min_natural_max");
			decimal headroom = VitalityHeadroom(line);
			bool flag3 = flag2 && (decimal)num3 <= headroom && item.Level < num2;
			if (flag3)
			{
				bool flag4 = flag;
				if (!flag4)
				{
					bool flag5;
					switch (family)
					{
					case "PO":
					case "INVOC":
					case "NONE":
						flag5 = true;
						break;
					default:
						flag5 = false;
						break;
					}
					flag4 = flag5;
				}
				flag3 = flag4;
			}
			if (flag3)
			{
				try
				{
					int num6 = VitalityCeiling(lines, wells, reference, line);
					if (num6 > 0 && (flag || num6 < num3))
					{
						ordinaryCeiling = num6;
					}
				}
				catch (Refused refused) when (refused.Message == "SOURCE_PUITS_VITALITE_NON_MODELISEE")
				{
				}
			}
			int step = Integer(Vitality, "step");
			double num7 = Number(Vitality, "normal_sigma_to_edge");
			int[] array;
			double center;
			if (flag2 && (!ordinaryCeiling.HasValue || ordinaryCeiling >= num3))
			{
				array = new int[2] { num3, num4 }.Where((int amount) => (decimal)amount <= (((decimal?)ordinaryCeiling) ?? headroom) && amount % step == 0).ToArray();
				center = num3;
				int num8 = Integer(property, "rarity_ramp_from_level");
				double num9 = Math.Clamp((double)(item.Level - num8) / (double)(num2 - num8), 0.0, 1.0);
				num7 += num9 * (Number(property, "sigma_distance_at_max_level") - num7);
			}
			else
			{
				int num10 = ordinaryCeiling ?? VitalityCeiling(lines, wells, reference, line);
				int num11 = Math.Max(step, num10 - Integer(Vitality, "range_width"));
				array = Amounts(num11, num10, step);
				center = (double)(num11 + num10) / 2.0;
			}
			if (array.Length == 0)
			{
				throw new Refused("AUCUN_BONUS_VITALITE_ADMISSIBLE");
			}
			num12 = ((!flag2 || !array.SequenceEqual(new int[2] { num3, num4 })) ? ChooseVitality(pythonRandom, array, center, num7) : ((pythonRandom.NextDouble() < Chance(tuning, "vita_exceptional_chance", property, "exceptional_chance")) ? num4 : num3));
			stat = "vita";
			if (flag2 && item.Level < num2 && num12 != num3 && num12 != num4 && (!ordinaryCeiling.HasValue || num12 > ordinaryCeiling))
			{
				throw new Refused("BONUS_VITALITE_HORS_PALIERS");
			}
		}
		else if (requested != null && Names(Percent.GetProperty("keys")).Contains<string>(requested))
		{
			stat = requested;
			if (item.Level < Integer(Percent, "from_level") || (over && !Names(Percent.GetProperty("over_keys")).Contains(stat)))
			{
				throw new Refused("OBJECTIF_HORS_NIVEAU");
			}
			Line line2 = lines.Find((Line line4) => line4.Key == stat);
			if (over != (line2 != null))
			{
				throw new Refused("OVER_EXO_INCOMPATIBLE_AVEC_FICHE");
			}
			num12 = ((pythonRandom.NextDouble() < Chance(tuning, "percent_rare_chance", Percent, "rare_chance")) ? Integer(Percent, "rare_bonus") : Integer(Percent, "bonus"));
			if (line2 != null)
			{
				if (line2.High <= 0)
				{
					throw new Refused("OVER_MALUS_NON_ARBITRE");
				}
				if ((decimal)(line2.High + num12) * ExtraUnit(stat) > (decimal)overLimit)
				{
					num12 = Integer(Percent, "bonus");
				}
			}
		}
		else
		{
			if (requested != null && !IsResistance(requested))
			{
				throw new Refused("OBJECTIF_HORS_NIVEAU");
			}
			Dictionary<string, Line> byKey = lines.ToDictionary((Line line4) => line4.Key);
			string[] array2 = Names(ExtraConfig.GetProperty("supported_extra_keys")).Where(IsResistance).Where(delegate(string key)
			{
				if (!over)
				{
					return !byKey.ContainsKey(key);
				}
				Line value;
				return byKey.TryGetValue(key, out value) && value.High > 0 && (requested != null || (decimal)(value.High + 1) * ExtraUnit(key) <= (decimal)overLimit);
			}).Order<string>(StringComparer.Ordinal)
				.ToArray();
			if (requested != null && !array2.Contains<string>(requested))
			{
				throw new Refused("OVER_EXO_INCOMPATIBLE_AVEC_FICHE");
			}
			if (array2.Length == 0)
			{
				throw new Refused("AUCUNE_RESISTANCE_ADMISSIBLE");
			}
			stat = requested ?? pythonRandom.Choice(array2);
			num12 = Integer(Resistances.GetProperty("target_by_well"), family);
			int num13 = Integer(Resistances.GetProperty("max_bonus_by_well"), family);
			if (num13 > num12 && pythonRandom.NextDouble() < Chance(tuning, "res_rare_chance", Resistances, "rare_chance"))
			{
				num12 = num13;
			}
			if (over)
			{
				num12 = Math.Min(num12, (int)decimal.Floor((decimal)overLimit / ExtraUnit(stat) - (decimal)byKey[stat].High));
			}
			if (num12 < 1)
			{
				throw new Refused("PLAFOND_LIGNE_OVER_101");
			}
		}
		decimal num14 = ExtraUnit(stat);
		if ((decimal)num12 * num14 > (decimal)num5)
		{
			throw new Refused("PLAFOND_EXTRAS_101");
		}
		if (over)
		{
			Line line3 = lines.First((Line line4) => line4.Key == stat);
			if (Unit(line3.Key) != num14)
			{
				throw new Refused("POIDS_FICHE_INCOHERENT");
			}
			if ((decimal)(line3.High + num12) * num14 > (decimal)overLimit)
			{
				throw new Refused("PLAFOND_LIGNE_OVER_101");
			}
		}
		return (Stat: stat, Bonus: num12, OrdinaryCeiling: ordinaryCeiling);
	}

	private static int[] Amounts(int low, int high, int step)
	{
		if (low <= high)
		{
			return (from index in Enumerable.Range(0, (high - low) / step + 1)
				select low + index * step).ToArray();
		}
		return Array.Empty<int>();
	}

	private static int ChooseVitality(PythonRandom rng, int[] amounts, double center, double sigmaDistance)
	{
		if (amounts.Length == 1)
		{
			return amounts[0];
		}
		double radius = Math.Max(center - (double)amounts[0], (double)amounts[^1] - center);
		return Pick(amounts.Select((int amount) => (amount: amount, Math.Exp(-0.5 * Math.Pow(((double)amount - center) / (radius / sigmaDistance), 2.0)))).ToArray(), rng);
	}

	private static decimal VitalityHeadroom(Line? vitality)
	{
		decimal num = ExtraUnit("vita");
		decimal num2 = (decimal)Integer(ExtraConfig, "extra_weight_limit") / num;
		if (!(vitality == null))
		{
			return Math.Min(num2, (decimal)Integer(ExtraConfig, "over_line_weight_limit") / num - (decimal)vitality.High);
		}
		return num2;
	}

	private static int VitalityCeiling(List<Line> lines, Line[] wells, double residual, Line? vitality)
	{
		JsonElement property = ExtraConfig.GetProperty("vitality_curve");
		Dictionary<string, double> dictionary = lines.Where((Line line2) => line2.High > 0 && line2.Key != "vita").ToDictionary((Line line2) => line2.Key, (Line line2) => (double)line2.High * line2.Weight);
		string key;
		double num;
		if (wells.Length != 0)
		{
			Line line = wells.OrderByDescending((Line line2) => line2.Weight).First();
			double weight = line.Weight;
			key = line.Key;
			num = weight;
			residual += wells.Sum((Line line2) => (double)line2.High * line2.Weight) - num;
		}
		else
		{
			(double, string)[] array = (from entry in lines.Where((Line line2) => line2.High > 0 && line2.Key != "vita").SelectMany((Line line2) => from rune in WeightRows[line2.Key].GetProperty("runes").EnumerateArray()
					where rune.GetProperty("statut").GetString() == "OK" && Integer(rune, "bonus") > 0 && Integer(rune, "bonus") <= line2.High
					select (Weight: Number(rune, "poids_rune"), Key: line2.Key))
				orderby entry.Weight descending
				select entry).ThenByDescending<(double, string), string>(((double Weight, string Key) entry) => entry.Key, StringComparer.Ordinal).ToArray();
			if (array.Length == 0)
			{
				throw new Refused("SOURCE_PUITS_VITALITE_NON_MODELISEE");
			}
			(double, string) tuple = array[0];
			num = tuple.Item1;
			key = tuple.Item2;
			residual -= num;
		}
		dictionary[key] -= num;
		dictionary = dictionary.Where((KeyValuePair<string, double> entry) => entry.Value > 0.0).ToDictionary();
		double[] array2 = dictionary.Values.Append(0.0).Append(0.0).OrderDescending()
			.Take(2)
			.ToArray();
		double num2 = dictionary.Values.Sum();
		double num3 = ((num2 == 0.0) ? 0.0 : (dictionary.Values.Sum((double num10) => num10 * num10) / num2));
		double num4 = dictionary.Where((KeyValuePair<string, double> entry) => IsResistance(entry.Key)).Sum((KeyValuePair<string, double> entry) => entry.Value);
		double num5 = ((vitality == null) ? 0.0 : ((double)vitality.High * vitality.Weight));
		double x = residual / (residual + num);
		double num6 = Number(property, "repair_factor") * double.LogP1(dictionary.Count) * Math.Pow(x, 2.0) * Wells["invoc"] / num;
		double num7 = 0.0;
		if (residual != 0.0)
		{
			JsonElement property2 = property.GetProperty("composition");
			double d = Number(property2, "intercept") + (Number(property2, "weighted_mean") * num3 + Number(property2, "dispersion") * (array2[0] - num3) + Number(property2, "elemental_resistances") * num4 + Number(property2, "dominance") * (array2[0] - array2[1]) + Number(property2, "natural_vitality") * num5) / residual;
			num7 = Math.Pow(residual / num, Number(property, "load_exponent")) * Math.Exp(d);
		}
		double num8 = Number(property, "base_bonus") * Math.Pow(num / Wells["pa"], Number(property, "well_exponent"));
		int num9 = Integer(Vitality, "step");
		return Math.Min(num9 * (int)Math.Floor(num8 / (1.0 + num7 + num6) / (double)num9 + 0.5), num9 * (int)decimal.Floor(VitalityHeadroom(vitality) / (decimal)num9));
	}

	private static (string? Anchor, double Kappa, PythonRandom Rng) Strategy(Item item, string profile, int seed, Line[] lines, Loss[][] options, Dictionary<string, double> jitter, int deficit, double capacity, double reference, string family, string stat, int bonus)
	{
		JsonElement strategyConfig = StrategyConfig;
		double num = (double)deficit / 10.0;
		double num2 = ((reference == 0.0) ? 0.0 : Math.Min(1.0, num / (Number(strategyConfig, "relative_loss_scale") * reference)));
		double num3 = Math.Min(1.0, num / Math.Max(capacity, 1.0));
		double num4 = Math.Min(1.0, (double)((decimal)bonus * ExtraUnit(stat)) / Number(strategyConfig, "bonus_scale"));
		double num5 = Number(strategyConfig.GetProperty("family_factor"), family) * num2 * (0.5 * num3 + 0.5 * num4);
		PythonRandom pythonRandom = new PythonRandom(FormattableString.Invariant(FormattableStringFactory.Create("{0}|{1}|{2}|{3}", Config.GetProperty("strategy_rng_namespace").GetString(), item.Key, profile, seed)));
		double num6 = pythonRandom.Uniform(Number(strategyConfig, "variability_min"), Number(strategyConfig, "variability_max"));
		double num7 = Number(strategyConfig, "max_kappa");
		bool flag = pythonRandom.NextDouble() < num5;
		if (num == 0.0 || !flag)
		{
			return (Anchor: null, Kappa: 0.0, Rng: pythonRandom);
		}
		List<(string, double)> list = new List<(string, double)>();
		for (int i = 0; i < lines.Length; i++)
		{
			Line line = lines[i];
			if (line.High > 1 && jitter.TryGetValue(line.Key, out var value))
			{
				double num8 = (from option in options[i]
					where option.Mass > 0.0
					select (double)option.Weight / 10.0).DefaultIfEmpty().Max();
				if (num8 > 0.0)
				{
					list.Add((line.Key, value * Math.Min(1.0, num8 / num)));
				}
			}
		}
		if (list.Count != 0)
		{
			return (Anchor: Pick(list, pythonRandom), Kappa: Math.Min(num7, num7 * num5 * num6), Rng: pythonRandom);
		}
		return (Anchor: null, Kappa: 0.0, Rng: pythonRandom);
	}

	private static int ConcentratedBonus(Item item, List<Line> lines, Dictionary<string, int> values, int seed, string mode, string stat, int ceiling, bool centered, string? anchor, double kappa, int deficit, int bonus, PythonRandom rng)
	{
		int num = Integer(Vitality.GetProperty("large_over").GetProperty("tiers"), "courant");
		if (ceiling >= num)
		{
			return bonus;
		}
		decimal num2 = ((anchor == null) ? 0m : ((decimal)(lines.First((Line line) => line.Key == anchor).High - values[anchor]) * Unit(anchor)));
		bool flag = kappa > 0.0 && 2m * num2 > (decimal)deficit / 10m;
		decimal num3 = ExtraUnit(stat);
		if (!centered)
		{
			if (!flag || !(num2 >= (decimal)(num - ceiling) * num3))
			{
				return bonus;
			}
			return num;
		}
		if (flag && num2 >= (decimal)num * num3 && rng.NextDouble() < kappa / Number(StrategyConfig, "max_kappa"))
		{
			return num;
		}
		if (!flag || num2 < (decimal)bonus * num3)
		{
			int num4 = Integer(Vitality, "step");
			int num5 = Math.Max(num4, ceiling - Integer(Vitality, "range_width"));
			double num6 = (double)(num5 + ceiling) / 2.0;
			if ((double)bonus > num6)
			{
				return ChooseVitality(Rng(item, "Montant", mode, seed), Amounts(num5, (int)Math.Floor(num6 / (double)num4) * num4, num4), num6, Number(Vitality, "normal_sigma_to_edge"));
			}
		}
		return bonus;
	}

	private Jet Critical(Item item, int seed, string profile, IReadOnlyCollection<string>? custom, Rules? rules, CancellationToken cancel, string stat, bool? second, List<Line> lines, double reference)
	{
		Dictionary<string, Line> dictionary = lines.ToDictionary((Line line) => line.Key);
		if (dictionary.ContainsKey(stat))
		{
			return new Jet(null, null, "OVER_EXO_INCOMPATIBLE_AVEC_FICHE");
		}
		int num = Integer(CriticalConfig.GetProperty("bonus"), stat);
		int num2 = Integer(ExtraConfig, "extra_weight_limit");
		decimal num3 = (decimal)num * Unit(stat);
		if (num3 > (decimal)num2)
		{
			return new Jet(null, null, "PLAFOND_EXTRAS_101");
		}
		Jet jet = ((reference > 0.0) ? Generate(item, seed, profile, custom, rules, cancel) : new Jet(lines.ToDictionary((Line line) => line.Key, (Line line) => line.High), null));
		if (jet.Stats == null)
		{
			return jet;
		}
		Dictionary<string, int> dictionary2 = new Dictionary<string, int>(jet.Stats) { [stat] = num };
		Extra extra = null;
		decimal num4 = Math.Min((decimal)num2 - num3, CriticalConfig.GetProperty("secondary_max_weight").GetDecimal());
		PythonRandom pythonRandom = Rng(item, profile, "ExoCritique:" + stat, seed);
		if ((second ?? (pythonRandom.NextDouble() < Number(CriticalConfig, "secondary_chance"))) && num4 > 0m)
		{
			JsonElement value;
			string[] array = (CriticalConfig.GetProperty("secondary_by_stat").TryGetProperty(stat, out value) ? Names(value) : Array.Empty<string>());
			List<(string, string, Line, int[])> list = new List<(string, string, Line, int[])>();
			foreach (JsonProperty item2 in CriticalConfig.GetProperty("secondary").EnumerateObject())
			{
				string name = item2.Name;
				bool flag = IsResistance(name);
				string text = (flag ? "res" : name);
				if (name == stat || !Weights.ContainsKey(name) || !array.Contains(text) || (flag && item.Level < Integer(ExtraConfig, "resistance_from_level")))
				{
					continue;
				}
				Line valueOrDefault = dictionary.GetValueOrDefault(name);
				if (!(valueOrDefault != null) || !(valueOrDefault.High <= 0 || flag))
				{
					decimal weight = Unit(name);
					decimal top = ((valueOrDefault == null) ? num4 : Math.Min(num4, (decimal)Integer(ExtraConfig, "over_line_weight_limit") - (decimal)valueOrDefault.High * weight));
					int num5 = Integer(item2.Value, "step");
					int high = Integer(item2.Value, "max");
					int[] array2 = (from amount in Amounts(num5, high, num5)
						where (decimal)amount * weight <= top
						select amount).ToArray();
					if (array2.Length != 0)
					{
						list.Add((name, text, valueOrDefault, array2));
					}
				}
			}
			if (list.Count > 0)
			{
				string group = pythonRandom.Choice(list.Select<(string, string, Line, int[]), string>(((string Key, string Group, Line Line, int[] Amounts) option) => option.Group).Distinct().Order<string>(StringComparer.Ordinal)
					.ToArray());
				(string, string, Line, int[]) tuple = pythonRandom.Choice(list.Where<(string, string, Line, int[])>(((string Key, string Group, Line Line, int[] Amounts) option) => option.Group == group).ToArray());
				int num6 = pythonRandom.Choice(tuple.Item4);
				dictionary2[tuple.Item1] = (tuple.Item3?.High ?? 0) + num6;
				extra = new Extra(tuple.Item1, (tuple.Item3 == null) ? "Exo" : "Over", num6);
			}
		}
		if (second == true && extra == null)
		{
			return new Jet(null, null, "SECOND_EXTRA_IMPOSSIBLE");
		}
		return new Jet(dictionary2, Measure(lines, dictionary2, reference), null, stat, num, extra);
	}

	public Jet Generate(Item item, int seed, string profile = "Standard", IReadOnlyCollection<string>? customFamilies = null, Rules? rules = null, CancellationToken cancellationToken = default(CancellationToken), string mode = "Normal", string? stat = null, bool? second = null, IReadOnlyDictionary<string, double>? tuning = null)
	{
		if (item.Stats.Count == 0 || item.Stats.Select((Stat stat2) => stat2.Key).Distinct().Count() != item.Stats.Count)
		{
			return new Jet(null, null, "Fiche vide ou clés dupliquées");
		}
		HashSet<string> families = (customFamilies ?? Profiles[profile]).ToHashSet<string>(StringComparer.Ordinal);
		IReadOnlyList<string> readOnlyList = rules?.Ranking;
		IReadOnlyList<string> readOnlyList3;
		if (readOnlyList == null || readOnlyList.Count <= 0)
		{
			IReadOnlyList<string> readOnlyList2 = Ranking.Select(((string Family, double Weight) row) => row.Family).ToArray();
			readOnlyList3 = readOnlyList2;
		}
		else
		{
			readOnlyList3 = readOnlyList;
		}
		IReadOnlyList<string> order = readOnlyList3;
		if (order.Count != Ranking.Length || !order.ToHashSet().SetEquals(Ranking.Select(((string Family, double Weight) row) => row.Family)))
		{
			throw new ArgumentException("Ordre des sacrifices invalide.", "rules");
		}
		if (families.Count > 0 && !item.Stats.Any((Stat stat2) => stat2.Category == "sacrifice" && families.Contains(stat2.Family)))
		{
			return new Jet(null, null, "PROFIL_SANS_LIGNE");
		}
		List<Line> lines = new List<Line>(item.Stats.Count);
		bool flag;
		string item2;
		foreach (Stat stat2 in item.Stats)
		{
			if (!Weights.TryGetValue(stat2.Key, out (double, string) value))
			{
				return new Jet(null, null, "CARACTERISTIQUE_SANS_REFERENTIEL: " + stat2.Key);
			}
			item2 = value.Item2;
			if ((!(item2 == "VERIFIE_2_TABLES") && !(item2 == "VALIDE_EXPERT")) || 1 == 0)
			{
				return new Jet(null, null, "POIDS_NON_ARBITRE_CONFLIT_SOURCES: " + stat2.Key);
			}
			Line line = new Line(stat2, value.Item1);
			flag = line.Low > line.High || (line.High > 0 && line.Low < 1) || (line.High <= 0 && line.Category != "protected") || !double.IsFinite(line.Weight) || line.Weight <= 0.0 || Math.Abs(line.Weight * 10.0 * (double)line.Step - Math.Round(line.Weight * 10.0 * (double)line.Step)) > 1E-09;
			if (!flag)
			{
				bool flag2;
				if (line.Category == "special")
				{
					flag2 = !Wells.TryGetValue(line.Key, out var value2) || value2 != line.Weight;
				}
				else
				{
					bool flag3;
					switch (line.Category)
					{
					case "sacrifice":
					case "tolerance":
					case "protected":
						flag3 = true;
						break;
					default:
						flag3 = false;
						break;
					}
					flag2 = !flag3 || (Wells.ContainsKey(line.Key) && line.High > 0);
				}
				flag = flag2;
			}
			if (flag || (line.Category == "sacrifice" && !order.Contains(line.Family)))
			{
				return new Jet(null, null, "Ligne ou poids invalide : " + line.Key);
			}
			lines.Add(line);
		}
		Line[] wells = lines.Where((Line line6) => line6.Category == "special").ToArray();
		Line line2 = wells.OrderByDescending((Line line6) => line6.Weight).FirstOrDefault();
		double num = lines.Where((Line line6) => line6.High > 0).Sum((Line line6) => (double)line6.High * line6.Weight);
		double referenceWeight = num - wells.Sum((Line line6) => (double)line6.High * line6.Weight);
		Dictionary<string, int> dictionary = lines.ToDictionary((Line line6) => line6.Key, (Line line6) => line6.High);
		item2 = mode;
		flag = ((item2 == "Over" || item2 == "Exo") ? true : false);
		bool extraMode = flag;
		if (!extraMode && (mode != "Normal" || stat != null))
		{
			return new Jet(null, null, "Mode ou objectif invalide");
		}
		JsonElement value3;
		bool flag4 = mode == "Exo" && stat != null && CriticalConfig.GetProperty("bonus").TryGetProperty(stat, out value3);
		if (second.HasValue && !flag4)
		{
			return new Jet(null, null, "Un second extra exige un exo PA, PM, PO ou Invocation");
		}
		if (flag4)
		{
			return Critical(item, seed, profile, customFamilies, rules, cancellationToken, stat, second, lines, referenceWeight);
		}
		if (referenceWeight == 0.0 && !extraMode)
		{
			if (item.Level >= 200)
			{
				return new Jet(null, null, "R_ZERO_NORMAL_NON_DEFINI");
			}
			return new Jet(dictionary, null);
		}
		double qMin;
		double qMax;
		if (referenceWeight != 0.0)
		{
			(qMin, qMax) = QualityWindow(line2, num, referenceWeight);
		}
		else
		{
			double num2 = 1.0;
			double num3 = 1.0;
			qMax = num3;
			qMin = num2;
		}
		string text = line2?.Key.ToUpperInvariant() ?? "NONE";
		flag = extraMode;
		if (flag)
		{
			bool flag2;
			switch (text)
			{
			case "PO":
			case "INVOC":
			case "NONE":
				flag2 = true;
				break;
			default:
				flag2 = false;
				break;
			}
			flag = flag2;
		}
		bool flag5 = flag;
		flag = extraMode;
		if (flag)
		{
			bool flag2 = ((stat == null || stat == "vita") ? true : false);
			flag = flag2;
		}
		bool flag6 = flag && item.Level < Integer(ExtraConfig, "resistance_from_level");
		if (flag6 && referenceWeight > 0.0 && line2 != null && num - line2.Weight < line2.Weight)
		{
			qMin = (qMax = 1.0);
		}
		int num4 = 0;
		int? num5 = null;
		if (extraMode)
		{
			try
			{
				(stat, num4, num5) = AutomaticExtra(item, lines, wells, referenceWeight, text, mode, stat, seed, tuning);
			}
			catch (Refused refused)
			{
				return new Jet(null, null, refused.Message);
			}
		}
		PythonRandom rng = Rng(item, profile, "Normal", seed);
		Line[] ordered = lines.Where((Line line6) => line6.Category == "tolerance" || DamageCap(line6) > 0).Concat(order.SelectMany((string family) => lines.Where((Line line6) => line6.Category == "sacrifice" && line6.Family == family))).ToArray();
		Dictionary<string, double> jitter = new Dictionary<string, double>();
		double sigma = Number(Common, "jitter_sigma");
		int i;
		for (i = 0; i < order.Count; i++)
		{
			foreach (Line item3 in ordered.Where((Line line6) => line6.Category == "sacrifice" && line6.Family == order[i] && !Locked(line6)))
			{
				jitter[item3.Key] = Ranking[i].Weight * Math.Exp(rng.Gaussian(sigma));
			}
		}
		double target = ((referenceWeight == 0.0) ? 1.0 : (flag6 ? CenteredTarget(rng, qMin, qMax) : rng.Uniform(qMin, qMax)));
		double num6 = (qMin + qMax) / 2.0;
		Dictionary<string, int> forced = new Dictionary<string, int>();
		Line[] array = ordered;
		foreach (Line line3 in array)
		{
			int num8 = DamageCap(line3);
			if (num8 > 0 && !families.Contains(line3.Family))
			{
				if (!OverLine(line3) && (!extraMode || (target != 1.0 && referenceWeight != 0.0)) && target < num6 && rng.NextDouble() < Number(Common, "heavy_damage_low_q_minus_one_probability"))
				{
					forced[line3.Key] = ForcedLoss(num8);
				}
				continue;
			}
			flag = !OverLine(line3) && !Locked(line3) && line3.Category == "sacrifice";
			if (flag)
			{
				item2 = line3.Family;
				bool flag2 = ((item2 == "sag" || item2 == "pp") ? true : false);
				flag = flag2;
			}
			if (flag)
			{
				Tolerance tolerance = ToleranceFor(line3.Family);
				if ((object)tolerance != null && tolerance.Heavy > 0 && line3.High >= tolerance.HeavyFrom)
				{
					forced[line3.Key] = ForcedLoss(tolerance.Heavy);
				}
			}
		}
		double num9 = 0.0;
		array = ordered;
		foreach (Line line4 in array)
		{
			if (extraMode)
			{
				num9 += (double)(from option in Options(line4, jitter.GetValueOrDefault(line4.Key, 1.0), restrict: true)
					select option.Weight).DefaultIfEmpty().Max();
			}
			else if (!Locked(line4))
			{
				num9 = ((!(line4.Category == "sacrifice")) ? (num9 + (from option in Options(line4, 1.0, restrict: true)
					select (double)option.Weight / 10.0).DefaultIfEmpty().Max()) : (num9 + (double)((line4.High - line4.Low) / line4.Step * line4.Step) * line4.Weight));
			}
		}
		if (extraMode)
		{
			num9 /= 10.0;
		}
		double floor = 1.0 - num9 / referenceWeight;
		bool auto = extraMode && !flag5 && lines.Any(delegate(Line line6)
		{
			string category = line6.Category;
			return (category == "sacrifice" || category == "tolerance") ? true : false;
		});
		bool flag7 = ((!extraMode) ? ((wells.Length == 0 || target < floor - 1E-12) && (item.Level >= 200 || num9 > 1E-12)) : (flag5 || (auto && referenceWeight > 0.0 && target < floor - 1E-12)));
		int limit = (extraMode ? ((int)Math.Round(referenceWeight * (1.0 - qMin) * 10.0 + 1E-08)) : int.MaxValue);
		var (array2, array3, list) = Feasible(flag7, limit);
		if (list.Count == 0 && (extraMode ? auto : (wells.Length != 0)) && flag7)
		{
			(array2, array3, list) = Feasible(permit: false, limit);
		}
		if (list.Count == 0)
		{
			(State, double)[] array4 = (from entry in array3[0]
				where IsReachable(entry.Key, entry.Value)
				select (Key: entry.Key, QualityOf(entry.Key))).ToArray();
			if (array4.Length == 0 || referenceWeight == 0.0)
			{
				return new Jet(null, null, extraMode ? "DOMAINE_OVER_EXO_VIDE" : "DOMAINE_NORMAL_VIDE");
			}
			double closest = array4.Min(((State Key, double) entry) => Gap(entry.Item2));
			list = (from entry in array4
				where Math.Abs(Gap(entry.Item2) - closest) < 1E-12
				select (Key: entry.Item1, 0.0)).ToList();
		}
		double peak = list.Max<(State, double)>(((State Key, double Mass) entry) => entry.Mass);
		State state = Pick(list.Select<(State, double), (State, double)>(((State Key, double Mass) entry) => (Key: entry.Key, Math.Exp(entry.Mass - peak))).ToArray(), rng);
		int deficit = state.Deficit;
		string anchor = null;
		double kappa = 0.0;
		PythonRandom rng2 = null;
		if (flag5)
		{
			(anchor, kappa, rng2) = Strategy(item, profile, seed, ordered, array2, jitter, deficit, num9, referenceWeight, text, stat, num4);
			if (anchor != null && kappa > 0.0)
			{
				for (int num10 = 0; num10 < array2.Length; num10++)
				{
					Line line5 = ordered[num10];
					if (jitter.ContainsKey(line5.Key) && !OverLine(line5) && line5.High > 1)
					{
						Loss[] source = (from loss2 in array2[num10]
							where loss2.Mass > 0.0
							select loss2 with
							{
								Mass = Math.Log(loss2.Mass) + kappa * ((line5.Key == anchor) ? ((double)loss2.Weight / 10.0 * ((double)loss2.Points / (double)(line5.High - 1))) : ((double)((loss2.Points > 0) ? (-5) : 0)))
							}).ToArray();
						double top = source.Max((Loss loss2) => loss2.Mass);
						array2[num10] = source.Select((Loss loss2) => loss2 with
						{
							Mass = Math.Exp(loss2.Mass - top)
						}).ToArray();
					}
				}
				array3 = BuildSuffix(array2, deficit);
			}
		}
		for (int num11 = 0; num11 < ordered.Length; num11++)
		{
			List<((int, State), double)> list2 = new List<((int, State), double)>();
			Loss[] array5 = array2[num11];
			for (int num7 = 0; num7 < array5.Length; num7++)
			{
				Loss loss = array5[num7];
				for (int num12 = 0; num12 <= ((!extraMode) ? 2 : 0); num12++)
				{
					if (extraMode || Math.Min(2, loss.Points + num12) == state.Points)
					{
						State state2 = new State(state.Deficit - loss.Weight, num12);
						if (array3[num11 + 1].TryGetValue(state2, out var value4) && (!extraMode || value4 > 0.0))
						{
							list2.Add(((loss.Points, state2), loss.Mass * value4));
						}
					}
				}
			}
			var (num13, state3) = Pick(list2, rng);
			dictionary[ordered[num11].Key] -= num13;
			state = state3;
		}
		if (flag5 && num5.HasValue)
		{
			int valueOrDefault = num5.GetValueOrDefault();
			num4 = ConcentratedBonus(item, lines, dictionary, seed, mode, stat, valueOrDefault, flag6, anchor, kappa, deficit, num4, rng2);
		}
		if (mode == "Over")
		{
			dictionary[stat] += num4;
		}
		if (mode == "Exo")
		{
			dictionary[stat] = num4;
		}
		return new Jet(dictionary, Measure(lines, dictionary, referenceWeight), null, stat, extraMode ? new int?(num4) : ((int?)null));
		Dictionary<State, double>[] BuildSuffix(Loss[][] losses, int num18)
		{
			Dictionary<State, double>[] array6 = new Dictionary<State, double>[losses.Length + 1];
			int num14 = array6.Length - 1;
			Dictionary<State, double> dictionary2 = new Dictionary<State, double>();
			State key = default(State);
			dictionary2[key] = 1.0;
			array6[num14] = dictionary2;
			for (int num15 = losses.Length - 1; num15 >= 0; num15--)
			{
				cancellationToken.ThrowIfCancellationRequested();
				Dictionary<State, double> dictionary3 = new Dictionary<State, double>();
				Loss[] array7 = losses[num15];
				for (int j = 0; j < array7.Length; j++)
				{
					Loss loss2 = array7[j];
					foreach (KeyValuePair<State, double> item4 in array6[num15 + 1])
					{
						item4.Deconstruct(out key, out var value5);
						State state4 = key;
						double num16 = value5;
						int num17 = loss2.Weight + state4.Deficit;
						if (num17 <= num18)
						{
							State key2 = new State(num17, (!extraMode) ? Math.Min(2, loss2.Points + state4.Points) : 0);
							dictionary3[key2] = dictionary3.GetValueOrDefault(key2) + loss2.Mass * num16;
						}
					}
				}
				double top2 = dictionary3.Values.DefaultIfEmpty().Max();
				array6[num15] = ((top2 > 0.0) ? dictionary3.ToDictionary((KeyValuePair<State, double> entry) => entry.Key, (KeyValuePair<State, double> entry) => entry.Value / top2) : new Dictionary<State, double>());
			}
			return array6;
		}
		int DamageCap(Line line6)
		{
			bool flag8 = line6.Key.StartsWith("do_", StringComparison.Ordinal);
			if (flag8)
			{
				string category = line6.Category;
				bool flag9 = ((category == "protected" || category == "tolerance") ? true : false);
				flag8 = flag9;
			}
			if (!flag8)
			{
				return 0;
			}
			return Limit(line6, "dommages");
		}
		(Loss[][] Options, Dictionary<State, double>[] Suffix, List<(State Key, double Mass)> Candidates) Feasible(bool permit, int limit2)
		{
			double num14 = Number(Common, "target_width");
			double num15 = Number(Common, "alpha");
			double num16 = Number(Common, "beta");
			Loss[][] array6 = ordered.Select((Line line6) => Options(line6, jitter.GetValueOrDefault(line6.Key, 1.0), !permit)).ToArray();
			Dictionary<State, double>[] array7 = BuildSuffix(array6, limit2);
			double num17 = (extraMode ? 1E-12 : 0.0);
			List<(State, double)> list3 = new List<(State, double)>();
			foreach (var (state5, mass) in array7[0])
			{
				if (IsReachable(state5, mass))
				{
					double num19 = QualityOf(state5);
					if (!(num19 < qMin - num17) && !(num19 > qMax + num17) && (!((extraMode ? auto : (wells.Length != 0)) && permit) || !(num19 >= floor - 1E-12)))
					{
						list3.Add((state5, (referenceWeight == 0.0) ? 0.0 : (-0.5 * Math.Pow((num19 - target) / num14, 2.0) + num15 * num19 - num16 * 60.0 * Math.Pow(num19, 12.0))));
					}
				}
			}
			return (Options: array6, Suffix: array7, Candidates: list3);
		}
		int ForcedLoss(int cap)
		{
			if (cap != 1)
			{
				return 1 + (int)(rng.NextDouble() * (double)cap);
			}
			return 1;
		}
		double Gap(double q)
		{
			if (!(q < qMin))
			{
				return q - qMax;
			}
			return qMin - q;
		}
		bool IsReachable(State state4, double mass)
		{
			if (extraMode || item.Level < 200 || state4.Points == 2)
			{
				return mass > 0.0;
			}
			return false;
		}
		int Limit(Line line6, string key)
		{
			Tolerance tolerance2 = ToleranceFor(key);
			if ((object)tolerance2 == null)
			{
				return 0;
			}
			if (line6.High < tolerance2.HeavyFrom)
			{
				return tolerance2.Base;
			}
			return tolerance2.Heavy;
		}
		bool Locked(Line line6)
		{
			string category = line6.Category;
			if ((!(category == "protected") && !(category == "special")) || 1 == 0)
			{
				return families.Contains(line6.Family);
			}
			return true;
		}
		Loss[] Options(Line line6, double coefficient, bool restrict)
		{
			if (OverLine(line6))
			{
				return new Loss[1]
				{
					new Loss(0, 0, 1.0)
				};
			}
			int ticks = (int)Math.Round(line6.Weight * 10.0);
			int valueOrDefault2 = forced.GetValueOrDefault(line6.Key);
			if (DamageCap(line6) > 0 && !families.Contains(line6.Family))
			{
				if (valueOrDefault2 <= 0 || (line6.High - valueOrDefault2 >= 1 && (!restrict || line6.High - valueOrDefault2 >= line6.Low)))
				{
					return new Loss[1]
					{
						new Loss(valueOrDefault2 * ticks, valueOrDefault2, 1.0)
					};
				}
				return Array.Empty<Loss>();
			}
			if (Locked(line6))
			{
				return new Loss[1]
				{
					new Loss(0, 0, 1.0)
				};
			}
			int num14 = (restrict ? (line6.High - line6.Low) : (line6.High - 1));
			if (line6.Category == "tolerance")
			{
				return (from points in Enumerable.Range(0, Math.Min(num14, Limit(line6, line6.Key)) + 1)
					select new Loss(points * ticks, points, Math.Exp(-0.06 * (double)points + 0.05 * Math.Sin((double)points * 1.5)))).ToArray();
			}
			string family = line6.Family;
			IReadOnlyList<string> readOnlyList4 = order;
			int num15;
			if (!(family == readOnlyList4[readOnlyList4.Count - 1]))
			{
				string family2 = line6.Family;
				IReadOnlyList<string> readOnlyList5 = order;
				num15 = ((family2 == readOnlyList5[readOnlyList5.Count - 2]) ? 1 : 0);
			}
			else
			{
				num15 = 1;
			}
			bool flag8 = (byte)num15 != 0;
			double num16 = (flag8 ? Math.Round((double)line6.High * (rules?.LastRanksFloor ?? Number(Common, "last_ranks_soft_floor_ratio"))) : 1.0);
			double num17 = Number(Common, "lambda");
			double y = Number(Common, "gamma");
			double num18 = Number(Common, "fragility_80");
			double num19 = Number(Common, "last_ranks_soft_floor_penalty");
			double[] logs = new double[num14 + 1];
			for (int num20 = 0; num20 < num14; num20++)
			{
				double num21 = line6.High - num20;
				double num22 = Math.Max(0.0, (num21 / (double)line6.High - 0.8) / 0.2);
				double x = Math.Max(0.0, num16 - num21 + 1.0);
				double num23 = Math.Log(coefficient) - num17 * Math.Pow((double)num20 / (double)Math.Max(1, num14), y) + double.LogP1(num18 * num22 * num22) - (flag8 ? (num19 * Math.Pow(x, 1.25)) : 0.0);
				logs[num20 + 1] = logs[num20] + line6.Weight / 5.0 * num23;
			}
			int minimum = Math.Min(valueOrDefault2, num14);
			int[] source2 = (from step in Enumerable.Range(0, num14 / line6.Step + 1)
				select step * line6.Step into points
				where points >= minimum
				select points).ToArray();
			double top2 = source2.Max((int points) => logs[points]);
			return source2.Select((int points) => new Loss((line6.Step == 1) ? (points * ticks) : ((int)Math.Round((double)points * line6.Weight * 10.0)), points, Math.Exp(logs[points] - top2))).ToArray();
		}
		bool OverLine(Line line6)
		{
			if (mode == "Over")
			{
				return line6.Key == stat;
			}
			return false;
		}
		double QualityOf(State state4)
		{
			if (referenceWeight != 0.0)
			{
				return 1.0 - (double)state4.Deficit / 10.0 / referenceWeight;
			}
			return 1.0;
		}
		Tolerance? ToleranceFor(string key)
		{
			return rules?.Tolerances?.GetValueOrDefault(key) ?? Tolerances.GetValueOrDefault(key);
		}
	}

	private static double? Measure(IReadOnlyList<Line> lines, IReadOnlyDictionary<string, int> values, double reference)
	{
		if (reference == 0.0)
		{
			return null;
		}
		double num = lines.Where((Line line) => line.High > 0).Sum((Func<Line, double>)WeightOf);
		double num2 = lines.Where((Line line) => line.Category == "special").Sum((Func<Line, double>)WeightOf);
		return (num - num2) / reference;
		double WeightOf(Line line)
		{
			return (double)Math.Min(values[line.Key], line.High) * line.Weight;
		}
	}

	private static (double Min, double Max) QualityWindow(Line? dominant, double maximum, double remaining)
	{
		JsonElement property = QualityConfig.GetProperty("anchor_THl");
		string text = dominant?.Key.ToUpperInvariant() ?? "NONE";
		double num3;
		double num4;
		double num5;
		if (property.TryGetProperty(text, out var value))
		{
			double num = Number(value, "R_ref");
			double num2 = Number(value, "Q_min");
			num3 = Number(value, "Q_max");
			num4 = num2;
			num5 = num;
		}
		else
		{
			JsonElement property2 = QualityConfig.GetProperty("intermediate_well");
			double fraction = Math.Pow(dominant.Weight / Number(property2, "W_pm"), Number(property2, "interpolation_exponent"));
			num5 = Number(property2.GetProperty("R_ref"), text);
			num4 = Interpolate(property, "Q_min", fraction);
			num3 = Interpolate(property, "Q_max", fraction);
		}
		JsonElement property3 = QualityConfig.GetProperty("R_scaling");
		double num6 = Number(property3, "perfect_cap_R");
		double value2 = ((remaining >= num5) ? num4 : (1.0 - (1.0 - num4) * Math.Pow(remaining / num5, Number(property3, "lower_exponent"))));
		double value3 = ((remaining >= num5) ? num3 : ((remaining <= num6) ? 1.0 : (1.0 - (1.0 - num3) * Math.Pow((remaining - num6) / (num5 - num6), Number(property3, "upper_exponent")))));
		value2 = Math.Clamp(value2, 0.0, 1.0);
		value3 = Math.Clamp(value3, value2, 1.0);
		if (dominant == null)
		{
			return (Min: value2, Max: value3);
		}
		JsonElement property4 = QualityConfig.GetProperty("upper_bound_by_well_share");
		double num7 = Math.Max(num6, dominant.Weight * (1.0 / Number(property4, "perfect_share") - 1.0));
		JsonElement value4;
		double num8 = num5 + (property4.GetProperty("reference_secondary_well_weight").TryGetProperty(text, out value4) ? value4.GetDouble() : 0.0);
		double num9 = Math.Clamp((maximum - dominant.Weight - num7) / (num8 - num7), 0.0, 1.0);
		double num10 = Math.Max(value2, 1.0 - (1.0 - num3) * num9);
		return (Min: value2, Max: (Math.Abs(num10 - value3) <= 1E-12) ? value3 : num10);
	}

	private static double Interpolate(JsonElement anchors, string key, double fraction)
	{
		double num = Number(anchors.GetProperty("NONE"), key);
		return num + (Number(anchors.GetProperty("PM"), key) - num) * fraction;
	}

	private static T Pick<T>(IReadOnlyList<(T Key, double Mass)> choices, PythonRandom rng)
	{
		double num = choices.Sum<(T, double)>(((T Key, double Mass) choice) => Math.Max(0.0, choice.Mass));
		if (num <= 0.0)
		{
			throw new InvalidDataException("Aucune transition de masse positive.");
		}
		double num2 = rng.NextDouble() * num;
		foreach (var choice in choices)
		{
			T item = choice.Key;
			double item2 = choice.Mass;
			num2 -= Math.Max(0.0, item2);
			if (num2 <= 0.0)
			{
				return item;
			}
		}
		return choices[choices.Count - 1].Key;
	}

	private static double Number(JsonElement row, string key)
	{
		return row.GetProperty(key).GetDouble();
	}

	private static JsonElement LoadResource(string name)
	{
		using Stream utf8Json = typeof(NaturalSimulator).Assembly.GetManifestResourceStream(name) ?? throw new InvalidDataException("Ressource FM manquante : " + name + ".");
		using JsonDocument jsonDocument = JsonDocument.Parse(utf8Json);
		return jsonDocument.RootElement.Clone();
	}

	private static double CenteredTarget(PythonRandom rng, double min, double max)
	{
		double num = rng.Uniform(0.0013498980316300959, 0.9986501019683699);
		double num2 = num - 0.5;
		double num3;
		if (Math.Abs(num2) <= 0.425)
		{
			double x = 0.180625 - num2 * num2;
			num3 = num2 * Polynomial(x, new double[8] { 3.3871328727963665, 133.14166789178438, 1971.5909503065513, 13731.69376550946, 45921.95393154987, 67265.7709270087, 33430.57558358813, 2509.0809287301227 }) / Polynomial(x, new double[8] { 1.0, 42.31333070160091, 687.1870074920579, 5394.196021424751, 21213.794301586597, 39307.89580009271, 28729.085735721943, 5226.495278852854 });
		}
		else
		{
			double x2 = Math.Sqrt(0.0 - Math.Log((num2 < 0.0) ? num : (1.0 - num))) - 1.6;
			num3 = Math.CopySign(Polynomial(x2, new double[8] { 1.4234371107496835, 4.630337846156546, 5.769497221460691, 3.6478483247632045, 1.2704582524523684, 0.2417807251774506, 0.022723844989269184, 0.0007745450142783414 }) / Polynomial(x2, new double[8] { 1.0, 2.053191626637759, 1.6763848301838038, 0.6897673349851, 0.14810397642748008, 0.015198666563616457, 0.0005475938084995345, 1.0507500716444169E-09 }), num2);
		}
		return min + (max - min) * (num3 + 3.0) / 6.0;
	}

	private static double Polynomial(double x, ReadOnlySpan<double> coefficients)
	{
		double num = coefficients[coefficients.Length - 1];
		for (int num2 = coefficients.Length - 2; num2 >= 0; num2--)
		{
			num = num * x + coefficients[num2];
		}
		return num;
	}
}
