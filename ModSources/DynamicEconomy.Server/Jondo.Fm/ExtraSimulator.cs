using System.Text.Json;

namespace Jondo.Fm;

public sealed partial class NaturalSimulator
{
    private static JsonElement ExtraConfig => Config.GetProperty("extra");
    private static JsonElement Vitality => ExtraConfig.GetProperty("vitality");
    private static JsonElement CriticalConfig => ExtraConfig.GetProperty("critical");
    private static JsonElement Resistances => ExtraConfig.GetProperty("resistance_percent");
    private static JsonElement Percent => ExtraConfig.GetProperty("percent_damage");
    private static JsonElement StrategyConfig => Config.GetProperty("strategy");

    private sealed class Refused(string code) : Exception(code);
    private static int Integer(JsonElement row, string key) => row.GetProperty(key).GetInt32();
    private static string[] Names(JsonElement list) => list.EnumerateArray().Select(value => value.GetString()!).ToArray();
    private static bool IsResistance(string key) => key != "vita" && Names(ExtraConfig.GetProperty("supported_extra_keys")).Contains(key);
    private static decimal Unit(string key) => WeightRows[key].GetProperty("poids_par_point").GetDecimal();
    private static decimal ExtraUnit(string key) => key == "vita" ? Vitality.GetProperty("weight").GetDecimal() :
        IsResistance(key) ? Resistances.GetProperty("weight").GetDecimal() : Unit(key);

    private static PythonRandom Rng(Item item, string scope, string mode, int seed) =>
        new(FormattableString.Invariant($"{Core.GetProperty("rng_namespace").GetString()}|{item.Key}|{scope}|{mode}|{seed}"));

    private static double Chance(IReadOnlyDictionary<string, double>? tuning, string name, JsonElement config, string key)
    {
        double chance = tuning?.GetValueOrDefault(name, Number(config, key)) ?? Number(config, key);
        if (!double.IsFinite(chance) || chance < 0 || chance > 1) throw new Refused($"Réglage {name} invalide");
        return chance;
    }

    private static (string Stat, int Bonus, int? OrdinaryCeiling) AutomaticExtra(Item item, List<Line> lines, Line[] wells,
        double reference, string family, string mode, string? requested, int seed, IReadOnlyDictionary<string, double>? tuning)
    {
        var rng = Rng(item, "Montant", mode, seed);
        bool over = mode == "Over";
        int resistanceLevel = Integer(ExtraConfig, "resistance_from_level");
        int maximumLevel = Integer(Vitality, "over_max_level");
        bool lowLevel = item.Level < resistanceLevel;
        var large = Vitality.GetProperty("large_over");
        var tiers = large.GetProperty("tiers");
        int ordinary = Integer(tiers, "courant"), exceptional = Integer(tiers, "exceptionnel");
        int overLimit = Integer(ExtraConfig, "over_line_weight_limit");
        int extraLimit = Integer(ExtraConfig, "extra_weight_limit");
        var vitality = lines.Find(line => line.Key == "vita");
        int? ordinaryCeiling = null;
        int bonus;
        string stat;
        if (lowLevel || (requested == "vita" && item.Level <= maximumLevel))
        {
            if (requested is not (null or "vita")) throw new Refused("OBJECTIF_HORS_NIVEAU");
            if (over != (vitality != null)) throw new Refused("OVER_EXO_INCOMPATIBLE_AVEC_FICHE");
            if (vitality is { High: <= 0 }) throw new Refused("OVER_MALUS_NON_ARBITRE");
            bool hasTiers = over && vitality!.High >= Integer(large, "min_natural_max");
            decimal headroom = VitalityHeadroom(vitality);
            if (hasTiers && ordinary <= headroom && item.Level < maximumLevel && (lowLevel || family is "PO" or "INVOC" or "NONE"))
            {
                try
                {
                    int ceiling = VitalityCeiling(lines, wells, reference, vitality);
                    if (ceiling > 0 && (lowLevel || ceiling < ordinary)) ordinaryCeiling = ceiling;
                }
                catch (Refused error) when (error.Message == "SOURCE_PUITS_VITALITE_NON_MODELISEE") { }
            }
            int step = Integer(Vitality, "step");
            int[] amounts;
            double center;
            double sigmaDistance = Number(Vitality, "normal_sigma_to_edge");
            if (hasTiers && (ordinaryCeiling == null || ordinaryCeiling >= ordinary))
            {
                amounts = new[] { ordinary, exceptional }.Where(amount => amount <= (ordinaryCeiling ?? headroom) && amount % step == 0).ToArray();
                center = ordinary;
                int start = Integer(large, "rarity_ramp_from_level");
                double part = Math.Clamp((double)(item.Level - start) / (maximumLevel - start), 0, 1);
                sigmaDistance += part * (Number(large, "sigma_distance_at_max_level") - sigmaDistance);
            }
            else
            {
                int ceiling = ordinaryCeiling ?? VitalityCeiling(lines, wells, reference, vitality);
                int lower = Math.Max(step, ceiling - Integer(Vitality, "range_width"));
                amounts = Amounts(lower, ceiling, step);
                center = (lower + ceiling) / 2.0;
            }
            if (amounts.Length == 0) throw new Refused("AUCUN_BONUS_VITALITE_ADMISSIBLE");
            bonus = hasTiers && amounts.SequenceEqual(new[] { ordinary, exceptional })
                ? rng.NextDouble() < Chance(tuning, "vita_exceptional_chance", large, "exceptional_chance") ? exceptional : ordinary
                : ChooseVitality(rng, amounts, center, sigmaDistance);
            stat = "vita";
            if (hasTiers && item.Level < maximumLevel && bonus != ordinary && bonus != exceptional &&
                (ordinaryCeiling == null || bonus > ordinaryCeiling))
                throw new Refused("BONUS_VITALITE_HORS_PALIERS");
        }
        else if (requested != null && Names(Percent.GetProperty("keys")).Contains(requested))
        {
            stat = requested;
            if (item.Level < Integer(Percent, "from_level") || (over && !Names(Percent.GetProperty("over_keys")).Contains(stat)))
                throw new Refused("OBJECTIF_HORS_NIVEAU");
            var line = lines.Find(line => line.Key == stat);
            if (over != (line != null)) throw new Refused("OVER_EXO_INCOMPATIBLE_AVEC_FICHE");
            bonus = rng.NextDouble() < Chance(tuning, "percent_rare_chance", Percent, "rare_chance")
                ? Integer(Percent, "rare_bonus") : Integer(Percent, "bonus");
            if (line != null)
            {
                if (line.High <= 0) throw new Refused("OVER_MALUS_NON_ARBITRE");
                if ((line.High + bonus) * ExtraUnit(stat) > overLimit) bonus = Integer(Percent, "bonus");
            }
        }
        else
        {
            if (requested != null && !IsResistance(requested)) throw new Refused("OBJECTIF_HORS_NIVEAU");
            var byKey = lines.ToDictionary(line => line.Key);
            var eligible = Names(ExtraConfig.GetProperty("supported_extra_keys")).Where(IsResistance)
                .Where(key => over ? byKey.TryGetValue(key, out var line) && line.High > 0 &&
                    (requested != null || (line.High + 1) * ExtraUnit(key) <= overLimit) : !byKey.ContainsKey(key))
                .Order(StringComparer.Ordinal).ToArray();
            if (requested != null && !eligible.Contains(requested)) throw new Refused("OVER_EXO_INCOMPATIBLE_AVEC_FICHE");
            if (eligible.Length == 0) throw new Refused("AUCUNE_RESISTANCE_ADMISSIBLE");
            stat = requested ?? rng.Choice(eligible);
            bonus = Integer(Resistances.GetProperty("target_by_well"), family);
            int ceiling = Integer(Resistances.GetProperty("max_bonus_by_well"), family);
            if (ceiling > bonus && rng.NextDouble() < Chance(tuning, "res_rare_chance", Resistances, "rare_chance"))
                bonus = ceiling;
            if (over) bonus = Math.Min(bonus, (int)decimal.Floor(overLimit / ExtraUnit(stat) - byKey[stat].High));
            if (bonus < 1) throw new Refused("PLAFOND_LIGNE_OVER_101");
        }
        decimal unit = ExtraUnit(stat);
        if (bonus * unit > extraLimit) throw new Refused("PLAFOND_EXTRAS_101");
        if (over)
        {
            var line = lines.First(line => line.Key == stat);
            if (Unit(line.Key) != unit) throw new Refused("POIDS_FICHE_INCOHERENT");
            if ((line.High + bonus) * unit > overLimit) throw new Refused("PLAFOND_LIGNE_OVER_101");
        }
        return (stat, bonus, ordinaryCeiling);
    }

    private static int[] Amounts(int low, int high, int step) =>
        low > high ? [] : Enumerable.Range(0, (high - low) / step + 1).Select(index => low + index * step).ToArray();

    private static int ChooseVitality(PythonRandom rng, int[] amounts, double center, double sigmaDistance)
    {
        if (amounts.Length == 1) return amounts[0];
        double radius = Math.Max(center - amounts[0], amounts[^1] - center);
        return Pick(amounts.Select(amount => (amount, Math.Exp(-0.5 * Math.Pow((amount - center) / (radius / sigmaDistance), 2)))).ToArray(), rng);
    }

    private static decimal VitalityHeadroom(Line? vitality)
    {
        decimal unit = ExtraUnit("vita");
        decimal maximum = Integer(ExtraConfig, "extra_weight_limit") / unit;
        return vitality == null ? maximum : Math.Min(maximum, Integer(ExtraConfig, "over_line_weight_limit") / unit - vitality.High);
    }

    private static int VitalityCeiling(List<Line> lines, Line[] wells, double residual, Line? vitality)
    {
        var rule = ExtraConfig.GetProperty("vitality_curve");
        var weights = lines.Where(line => line.High > 0 && line.Key != "vita").ToDictionary(line => line.Key, line => line.High * line.Weight);
        double well;
        string source;
        if (wells.Length > 0)
        {
            var dominant = wells.OrderByDescending(line => line.Weight).First();
            (well, source) = (dominant.Weight, dominant.Key);
            residual += wells.Sum(line => line.High * line.Weight) - well;
        }
        else
        {
            var eligible = lines.Where(line => line.High > 0 && line.Key != "vita")
                .SelectMany(line => WeightRows[line.Key].GetProperty("runes").EnumerateArray()
                    .Where(rune => rune.GetProperty("statut").GetString() == "OK" && Integer(rune, "bonus") > 0 && Integer(rune, "bonus") <= line.High)
                    .Select(rune => (Weight: Number(rune, "poids_rune"), line.Key)))
                .OrderByDescending(entry => entry.Weight).ThenByDescending(entry => entry.Key, StringComparer.Ordinal).ToArray();
            if (eligible.Length == 0) throw new Refused("SOURCE_PUITS_VITALITE_NON_MODELISEE");
            (well, source) = eligible[0];
            residual -= well;
        }
        weights[source] -= well;
        weights = weights.Where(entry => entry.Value > 0).ToDictionary();
        double[] biggest = weights.Values.Append(0).Append(0).OrderDescending().Take(2).ToArray();
        double total = weights.Values.Sum();
        double average = total == 0 ? 0 : weights.Values.Sum(weight => weight * weight) / total;
        double resists = weights.Where(entry => IsResistance(entry.Key)).Sum(entry => entry.Value);
        double vitWeight = vitality == null ? 0 : vitality.High * vitality.Weight;
        double share = residual / (residual + well);
        double repair = Number(rule, "repair_factor") * double.LogP1(weights.Count) * Math.Pow(share, 2) * Wells["invoc"] / well;
        double pressure = 0;
        if (residual != 0)
        {
            var c = rule.GetProperty("composition");
            double composition = Number(c, "intercept") +
                (Number(c, "weighted_mean") * average + Number(c, "dispersion") * (biggest[0] - average) +
                 Number(c, "elemental_resistances") * resists + Number(c, "dominance") * (biggest[0] - biggest[1]) +
                 Number(c, "natural_vitality") * vitWeight) / residual;
            pressure = Math.Pow(residual / well, Number(rule, "load_exponent")) * Math.Exp(composition);
        }
        double basis = Number(rule, "base_bonus") * Math.Pow(well / Wells["pa"], Number(rule, "well_exponent"));
        int step = Integer(Vitality, "step");
        int bonus = step * (int)Math.Floor(basis / (1 + pressure + repair) / step + 0.5);
        return Math.Min(bonus, step * (int)decimal.Floor(VitalityHeadroom(vitality) / step));
    }

    private static (string? Anchor, double Kappa, PythonRandom Rng) Strategy(Item item, string profile, int seed, Line[] lines,
        Loss[][] options, Dictionary<string, double> jitter, int deficit, double capacity, double reference, string family,
        string stat, int bonus)
    {
        var rule = StrategyConfig;
        double loss = deficit / 10.0;
        double relative = reference == 0 ? 0 : Math.Min(1, loss / (Number(rule, "relative_loss_scale") * reference));
        double pressure = Math.Min(1, loss / Math.Max(capacity, 1));
        double extra = Math.Min(1, (double)(bonus * ExtraUnit(stat)) / Number(rule, "bonus_scale"));
        double need = Number(rule.GetProperty("family_factor"), family) * relative * (0.5 * pressure + 0.5 * extra);
        var rng = new PythonRandom(FormattableString.Invariant($"{Config.GetProperty("strategy_rng_namespace").GetString()}|{item.Key}|{profile}|{seed}"));
        double variation = rng.Uniform(Number(rule, "variability_min"), Number(rule, "variability_max"));
        double max = Number(rule, "max_kappa");
        bool wantsAnchor = rng.NextDouble() < need;
        if (loss == 0 || !wantsAnchor) return (null, 0, rng);
        var candidates = new List<(string Key, double Mass)>();
        for (int i = 0; i < lines.Length; i++)
        {
            var line = lines[i];
            if (line.High <= 1 || !jitter.TryGetValue(line.Key, out double coefficient)) continue;
            double depth = options[i].Where(option => option.Mass > 0).Select(option => option.Weight / 10.0).DefaultIfEmpty().Max();
            if (depth > 0) candidates.Add((line.Key, coefficient * Math.Min(1, depth / loss)));
        }
        return candidates.Count == 0 ? (null, 0, rng) : (Pick(candidates, rng), Math.Min(max, max * need * variation), rng);
    }

    private static int ConcentratedBonus(Item item, List<Line> lines, Dictionary<string, int> values, int seed, string mode,
        string stat, int ceiling, bool centered, string? anchor, double kappa, int deficit, int bonus, PythonRandom rng)
    {
        int tier = Integer(Vitality.GetProperty("large_over").GetProperty("tiers"), "courant");
        if (ceiling >= tier) return bonus;
        decimal loss = anchor == null ? 0 : (lines.First(line => line.Key == anchor).High - values[anchor]) * Unit(anchor);
        bool concentrated = kappa > 0 && 2 * loss > deficit / 10m;
        decimal unit = ExtraUnit(stat);
        if (!centered) return concentrated && loss >= (tier - ceiling) * unit ? tier : bonus;
        if (concentrated && loss >= tier * unit && rng.NextDouble() < kappa / Number(StrategyConfig, "max_kappa"))
            return tier;
        if (!concentrated || loss < bonus * unit)
        {
            int step = Integer(Vitality, "step");
            int low = Math.Max(step, ceiling - Integer(Vitality, "range_width"));
            double center = (low + ceiling) / 2.0;
            if (bonus > center)
                return ChooseVitality(Rng(item, "Montant", mode, seed), Amounts(low, (int)Math.Floor(center / step) * step, step),
                    center, Number(Vitality, "normal_sigma_to_edge"));
        }
        return bonus;
    }

    private Jet Critical(Item item, int seed, string profile, IReadOnlyCollection<string>? custom, Rules? rules,
        CancellationToken cancel, string stat, bool? second, List<Line> lines, double reference)
    {
        var byKey = lines.ToDictionary(line => line.Key);
        if (byKey.ContainsKey(stat)) return new(null, null, "OVER_EXO_INCOMPATIBLE_AVEC_FICHE");
        int bonus = Integer(CriticalConfig.GetProperty("bonus"), stat);
        int limit = Integer(ExtraConfig, "extra_weight_limit");
        decimal main = bonus * Unit(stat);
        if (main > limit) return new(null, null, "PLAFOND_EXTRAS_101");
        var basis = reference > 0 ? Generate(item, seed, profile, custom, rules, cancel) :
            new Jet(lines.ToDictionary(line => line.Key, line => line.High), null);
        if (basis.Stats == null) return basis;
        var values = new Dictionary<string, int>(basis.Stats) { [stat] = bonus };
        Extra? secondary = null;
        decimal room = Math.Min(limit - main, CriticalConfig.GetProperty("secondary_max_weight").GetDecimal());
        var rng = Rng(item, profile, "ExoCritique:" + stat, seed);
        bool wanted = second ?? (rng.NextDouble() < Number(CriticalConfig, "secondary_chance"));
        if (wanted && room > 0)
        {
            string[] groups = CriticalConfig.GetProperty("secondary_by_stat").TryGetProperty(stat, out var configured)
                ? Names(configured) : [];
            var options = new List<(string Key, string Group, Line? Line, int[] Amounts)>();
            foreach (var entry in CriticalConfig.GetProperty("secondary").EnumerateObject())
            {
                string key = entry.Name;
                bool resistance = IsResistance(key);
                string group = resistance ? "res" : key;
                if (key == stat || !Weights.ContainsKey(key) || !groups.Contains(group) ||
                    (resistance && item.Level < Integer(ExtraConfig, "resistance_from_level"))) continue;
                var line = byKey.GetValueOrDefault(key);
                if (line != null && (line.High <= 0 || resistance)) continue;
                decimal weight = Unit(key);
                decimal top = line == null ? room : Math.Min(room, Integer(ExtraConfig, "over_line_weight_limit") - line.High * weight);
                int step = Integer(entry.Value, "step");
                int cap = Integer(entry.Value, "max");
                int[] amounts = Amounts(step, cap, step).Where(amount => amount * weight <= top).ToArray();
                if (amounts.Length > 0) options.Add((key, group, line, amounts));
            }
            if (options.Count > 0)
            {
                string group = rng.Choice(options.Select(option => option.Group).Distinct().Order(StringComparer.Ordinal).ToArray());
                var chosen = rng.Choice(options.Where(option => option.Group == group).ToArray());
                int amount = rng.Choice(chosen.Amounts);
                values[chosen.Key] = (chosen.Line?.High ?? 0) + amount;
                secondary = new(chosen.Key, chosen.Line == null ? "Exo" : "Over", amount);
            }
        }
        if (second == true && secondary == null) return new(null, null, "SECOND_EXTRA_IMPOSSIBLE");
        return new(values, Measure(lines, values, reference), Stat: stat, Bonus: bonus, Secondary: secondary);
    }
}
