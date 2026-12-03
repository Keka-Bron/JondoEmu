using System.Text.Json;

namespace Jondo.Fm;

/// <summary>Portage du générateur public du kit FM V0.9.31.</summary>
public sealed partial class NaturalSimulator
{
    public static string Version => "dynamiceconomy-fm-v" + Config.GetProperty("schema_version").GetString();
    public static IReadOnlyDictionary<string, decimal> RuneWeights => WeightRows.ToDictionary(row => row.Key, row => Unit(row.Key));
    public static IReadOnlyDictionary<string, IReadOnlySet<string>> KitProfiles =>
        Profiles.ToDictionary(row => row.Key, row => (IReadOnlySet<string>)row.Value.ToHashSet());
    public static IReadOnlyDictionary<string, int> HeavyThresholds => Tolerances.ToDictionary(row => row.Key, row => row.Value.HeavyFrom);

    public sealed record Stat(string Key, int Low, int High, string Category, string Family = "");
    public sealed record Item(string Key, int Level, IReadOnlyList<Stat> Stats);
    public sealed record Tolerance(int Base, int Heavy, int HeavyFrom);
    public sealed record Rules(IReadOnlyList<string>? Ranking = null, IReadOnlyDictionary<string, Tolerance>? Tolerances = null,
        double? LastRanksFloor = null);
    public sealed record Extra(string Stat, string Mode, int Bonus);
    public sealed record Jet(IReadOnlyDictionary<string, int>? Stats, double? Quality, string? Error = null,
        string? Stat = null, int? Bonus = null, Extra? Secondary = null);

    private static readonly JsonElement Config = LoadResource("Jondo.Fm.Rules.json");
    private static readonly JsonElement QualityConfig = Config.GetProperty("qualite");
    private static readonly JsonElement Core = Config.GetProperty("core");
    private static readonly JsonElement Common = Core.GetProperty("common");
    private static readonly Dictionary<string, JsonElement> WeightRows =
        LoadResource("Jondo.Fm.Weights.json").GetProperty("lignes").EnumerateArray().ToDictionary(
            row => row.GetProperty("key").GetString()!);
    private static readonly Dictionary<string, (double Weight, string Status)> Weights =
        WeightRows.Values.ToDictionary(
            row => row.GetProperty("key").GetString()!,
            row => (Number(row, "poids_par_point"), row.GetProperty("statut").GetString()!));
    private static readonly Dictionary<string, string[]> Profiles = Config.GetProperty("profiles").EnumerateObject()
        .ToDictionary(row => row.Name, row => row.Value.EnumerateArray().Select(value => value.GetString()!).ToArray());
    private static readonly Dictionary<string, Tolerance> Tolerances = Config.GetProperty("tolerances").EnumerateObject()
        .ToDictionary(row => row.Name, row => new Tolerance(row.Value.GetProperty("base").GetInt32(),
            row.Value.GetProperty("heavy").GetInt32(), row.Value.GetProperty("heavy_from").GetInt32()));
    private static readonly (string Family, double Weight)[] Ranking =
    [
        ("piege", 3.50), ("pods", 3.50), ("renvoi", 3.20), ("soins", 3.00), ("esquive", 2.60),
        ("res_pou", 2.55), ("do_pou", 2.35), ("tacle", 1.98), ("retrait", 1.86), ("res_fixe", 1.74),
        ("res_crit", 1.60), ("fuite", 1.44), ("initiative", 1.38), ("pp", 1.28), ("sag", 1.10),
    ];
    private static readonly Dictionary<string, double> Wells = new() { ["pa"] = 100, ["pm"] = 90, ["po"] = 51, ["invoc"] = 30 };

    private sealed record Line(Stat Stat, double Weight)
    {
        public string Key => Stat.Key;
        public string Family => Stat.Family;
        public string Category => Stat.Category;
        public int Low => Stat.Low;
        public int High => Stat.High;
        public int Step => Key == "pods" ? 2 : 1;
    }

    private readonly record struct Loss(int Weight, int Points, double Mass);
    private readonly record struct State(int Deficit, int Points);

    public Jet Generate(Item item, int seed, string profile = "Standard", IReadOnlyCollection<string>? customFamilies = null,
        Rules? rules = null, CancellationToken cancellationToken = default, string mode = "Normal", string? stat = null,
        bool? second = null, IReadOnlyDictionary<string, double>? tuning = null)
    {
        if (item.Stats.Count == 0 || item.Stats.Select(line => line.Key).Distinct().Count() != item.Stats.Count)
            return new(null, null, "Fiche vide ou clés dupliquées");
        var families = (customFamilies ?? Profiles[profile]).ToHashSet(StringComparer.Ordinal);
        var order = rules?.Ranking is { Count: > 0 } customOrder ? customOrder : Ranking.Select(row => row.Family).ToArray();
        if (order.Count != Ranking.Length || !order.ToHashSet().SetEquals(Ranking.Select(row => row.Family)))
            throw new ArgumentException("Ordre des sacrifices invalide.", nameof(rules));
        if (families.Count > 0 && !item.Stats.Any(line => line.Category == "sacrifice" && families.Contains(line.Family)))
            return new(null, null, "PROFIL_SANS_LIGNE");

        var lines = new List<Line>(item.Stats.Count);
        foreach (var characteristic in item.Stats)
        {
            if (!Weights.TryGetValue(characteristic.Key, out var reference))
                return new(null, null, $"CARACTERISTIQUE_SANS_REFERENTIEL: {characteristic.Key}");
            if (reference.Status is not ("VERIFIE_2_TABLES" or "VALIDE_EXPERT"))
                return new(null, null, $"POIDS_NON_ARBITRE_CONFLIT_SOURCES: {characteristic.Key}");
            var line = new Line(characteristic, reference.Weight);
            if (line.Low > line.High || (line.High > 0 && line.Low < 1) ||
                (line.High <= 0 && line.Category != "protected") ||
                !double.IsFinite(line.Weight) || line.Weight <= 0 ||
                Math.Abs(line.Weight * 10 * line.Step - Math.Round(line.Weight * 10 * line.Step)) > 1e-9 ||
                (line.Category == "special" ? !Wells.TryGetValue(line.Key, out var well) || well != line.Weight :
                    line.Category is not ("sacrifice" or "tolerance" or "protected") || (Wells.ContainsKey(line.Key) && line.High > 0)) ||
                (line.Category == "sacrifice" && !order.Contains(line.Family)))
                return new(null, null, $"Ligne ou poids invalide : {line.Key}");
            lines.Add(line);
        }

        var wells = lines.Where(line => line.Category == "special").ToArray();
        var dominant = wells.OrderByDescending(line => line.Weight).FirstOrDefault();
        double maximum = lines.Where(line => line.High > 0).Sum(line => line.High * line.Weight);
        double referenceWeight = maximum - wells.Sum(line => line.High * line.Weight);
        var values = lines.ToDictionary(line => line.Key, line => line.High);
        bool extraMode = mode is "Over" or "Exo";
        if (!extraMode && (mode != "Normal" || stat != null)) return new(null, null, "Mode ou objectif invalide");
        bool critical = mode == "Exo" && stat != null && CriticalConfig.GetProperty("bonus").TryGetProperty(stat, out _);
        if (second != null && !critical) return new(null, null, "Un second extra exige un exo PA, PM, PO ou Invocation");
        if (critical)
            return Critical(item, seed, profile, customFamilies, rules, cancellationToken, stat!, second, lines, referenceWeight);
        if (referenceWeight == 0)
        {
            if (!extraMode) return item.Level < 200 ? new(values, null) : new(null, null, "R_ZERO_NORMAL_NON_DEFINI");
        }
        var (qMin, qMax) = referenceWeight == 0 ? (1.0, 1.0) : QualityWindow(dominant, maximum, referenceWeight);
        string wellFamily = dominant?.Key.ToUpperInvariant() ?? "NONE";
        bool concentration = extraMode && wellFamily is "PO" or "INVOC" or "NONE";
        bool centered = extraMode && (stat is null or "vita") && item.Level < Integer(ExtraConfig, "resistance_from_level");
        if (centered && referenceWeight > 0 && dominant != null && maximum - dominant.Weight < dominant.Weight)
            qMin = qMax = 1;
        int bonus = 0;
        int? ordinaryCeiling = null;
        if (extraMode)
        {
            try
            {
                (stat, bonus, ordinaryCeiling) = AutomaticExtra(item, lines, wells, referenceWeight, wellFamily, mode, stat, seed, tuning);
            }
            catch (Refused exception) { return new(null, null, exception.Message); }
        }
        var rng = Rng(item, profile, "Normal", seed);
        var ordered = lines.Where(line => line.Category == "tolerance" || DamageCap(line) > 0)
            .Concat(order.SelectMany(family => lines.Where(line => line.Category == "sacrifice" && line.Family == family))).ToArray();
        var jitter = new Dictionary<string, double>();
        double sigma = Number(Common, "jitter_sigma");
        for (int i = 0; i < order.Count; i++)
        {
            foreach (var line in ordered.Where(line => line.Category == "sacrifice" && line.Family == order[i] && !Locked(line)))
                jitter[line.Key] = Ranking[i].Weight * Math.Exp(rng.Gaussian(sigma));
        }

        double target = referenceWeight == 0 ? 1 : centered ? CenteredTarget(rng, qMin, qMax) : rng.Uniform(qMin, qMax);
        double middle = (qMin + qMax) / 2;
        var forced = new Dictionary<string, int>();
        foreach (var line in ordered)
        {
            int cap = DamageCap(line);
            if (cap > 0 && !families.Contains(line.Family))
            {
                if (!OverLine(line) && (!extraMode || (target != 1 && referenceWeight != 0)) &&
                    target < middle && rng.NextDouble() < Number(Common, "heavy_damage_low_q_minus_one_probability"))
                    forced[line.Key] = ForcedLoss(cap);
            }
            else if (!OverLine(line) && !Locked(line) && line.Category == "sacrifice" && line.Family is "sag" or "pp" &&
                ToleranceFor(line.Family) is { Heavy: > 0 } heavy && line.High >= heavy.HeavyFrom)
                forced[line.Key] = ForcedLoss(heavy.Heavy);
        }

        double capacity = 0;
        foreach (var line in ordered)
        {
            if (extraMode)
            {
                capacity += Options(line, jitter.GetValueOrDefault(line.Key, 1), restrict: true).Select(option => option.Weight).DefaultIfEmpty().Max();
                continue;
            }
            if (Locked(line)) continue;
            if (line.Category == "sacrifice")
                capacity += (line.High - line.Low) / line.Step * line.Step * line.Weight;
            else
                capacity += Options(line, 1, restrict: true).Select(option => option.Weight / 10.0).DefaultIfEmpty().Max();
        }
        if (extraMode) capacity /= 10;
        double floor = 1 - capacity / referenceWeight;
        bool auto = extraMode && !concentration && lines.Any(line => line.Category is "sacrifice" or "tolerance");
        bool permitUnderMin = extraMode ? concentration || (auto && referenceWeight > 0 && target < floor - 1e-12) :
            (wells.Length == 0 || target < floor - 1e-12) && (item.Level >= 200 || capacity > 1e-12);
        int upper = extraMode ? (int)Math.Round(referenceWeight * (1 - qMin) * 10 + 1e-8) : int.MaxValue;
        var (options, suffix, candidates) = Feasible(permitUnderMin, upper);
        if (candidates.Count == 0 && (extraMode ? auto : wells.Length > 0) && permitUnderMin)
            (options, suffix, candidates) = Feasible(false, upper);
        if (candidates.Count == 0)
        {
            var reachable = suffix[0].Where(entry => IsReachable(entry.Key, entry.Value))
                .Select(entry => (entry.Key, QualityOf(entry.Key))).ToArray();
            if (reachable.Length == 0 || referenceWeight == 0)
                return new(null, null, extraMode ? "DOMAINE_OVER_EXO_VIDE" : "DOMAINE_NORMAL_VIDE");
            double Gap(double q) => q < qMin ? qMin - q : q - qMax;
            double closest = reachable.Min(entry => Gap(entry.Item2));
            candidates = reachable.Where(entry => Math.Abs(Gap(entry.Item2) - closest) < 1e-12)
                .Select(entry => (entry.Key, 0.0)).ToList();
        }

        double peak = candidates.Max(entry => entry.Mass);
        var remaining = Pick(candidates.Select(entry => (entry.Key, Math.Exp(entry.Mass - peak))).ToArray(), rng);
        int deficit = remaining.Deficit;
        string? anchor = null;
        double kappa = 0;
        PythonRandom? strategyRng = null;
        if (concentration)
        {
            (anchor, kappa, strategyRng) = Strategy(item, profile, seed, ordered, options, jitter, deficit, capacity, referenceWeight, wellFamily, stat!, bonus);
            if (anchor != null && kappa > 0)
            {
                for (int i = 0; i < options.Length; i++)
                {
                    var line = ordered[i];
                    if (!jitter.ContainsKey(line.Key) || OverLine(line) || line.High <= 1) continue;
                    var tilted = options[i].Where(loss => loss.Mass > 0).Select(loss => loss with
                    {
                        Mass = Math.Log(loss.Mass) + kappa * (line.Key == anchor
                            ? loss.Weight / 10.0 * (loss.Points / (double)(line.High - 1)) : loss.Points > 0 ? -5 : 0)
                    }).ToArray();
                    double top = tilted.Max(loss => loss.Mass);
                    options[i] = tilted.Select(loss => loss with { Mass = Math.Exp(loss.Mass - top) }).ToArray();
                }
                suffix = BuildSuffix(options, deficit);
            }
        }
        for (int i = 0; i < ordered.Length; i++)
        {
            var choices = new List<((int Loss, State Next) Key, double Mass)>();
            foreach (var loss in options[i])
            {
                for (int rest = 0; rest <= (extraMode ? 0 : 2); rest++)
                {
                    if (!extraMode && Math.Min(2, loss.Points + rest) != remaining.Points) continue;
                    var state = new State(remaining.Deficit - loss.Weight, rest);
                    if (suffix[i + 1].TryGetValue(state, out double mass) && (!extraMode || mass > 0))
                        choices.Add(((loss.Points, state), loss.Mass * mass));
                }
            }
            var (points, next) = Pick(choices, rng);
            values[ordered[i].Key] -= points;
            remaining = next;
        }
        if (concentration && ordinaryCeiling is { } ceiling)
            bonus = ConcentratedBonus(item, lines, values, seed, mode, stat!, ceiling, centered, anchor, kappa, deficit, bonus, strategyRng!);
        if (mode == "Over") values[stat!] += bonus;
        if (mode == "Exo") values[stat!] = bonus;
        return new(values, Measure(lines, values, referenceWeight), Stat: stat, Bonus: extraMode ? bonus : null);

        bool Locked(Line line) => line.Category is "protected" or "special" || families.Contains(line.Family);
        Tolerance? ToleranceFor(string key) => rules?.Tolerances?.GetValueOrDefault(key) ?? Tolerances.GetValueOrDefault(key);
        int Limit(Line line, string key) => ToleranceFor(key) is { } config ? line.High >= config.HeavyFrom ? config.Heavy : config.Base : 0;
        int DamageCap(Line line) => line.Key.StartsWith("do_", StringComparison.Ordinal) && line.Category is "protected" or "tolerance"
            ? Limit(line, "dommages") : 0;
        int ForcedLoss(int cap) => cap == 1 ? 1 : 1 + (int)(rng.NextDouble() * cap);
        bool OverLine(Line line) => mode == "Over" && line.Key == stat;
        double QualityOf(State state) => referenceWeight == 0 ? 1 : 1 - state.Deficit / 10.0 / referenceWeight;
        bool IsReachable(State state, double mass) => (extraMode || item.Level < 200 || state.Points == 2) && mass > 0;

        Loss[] Options(Line line, double coefficient, bool restrict)
        {
            if (OverLine(line)) return [new(0, 0, 1)];
            int ticks = (int)Math.Round(line.Weight * 10);
            int minForced = forced.GetValueOrDefault(line.Key);
            if (DamageCap(line) > 0 && !families.Contains(line.Family))
                return minForced > 0 && (line.High - minForced < 1 || (restrict && line.High - minForced < line.Low))
                    ? [] : [new(minForced * ticks, minForced, 1)];
            if (Locked(line)) return [new(0, 0, 1)];
            int maxLoss = restrict ? line.High - line.Low : line.High - 1;
            if (line.Category == "tolerance")
                return Enumerable.Range(0, Math.Min(maxLoss, Limit(line, line.Key)) + 1).Select(points =>
                    new Loss(points * ticks, points, Math.Exp(-0.06 * points + 0.05 * Math.Sin(points * 1.5)))).ToArray();

            bool braked = line.Family == order[^1] || line.Family == order[^2];
            double brakeFloor = braked ? Math.Round(line.High * (rules?.LastRanksFloor ?? Number(Common, "last_ranks_soft_floor_ratio"))) : 1;
            double lambda = Number(Common, "lambda"), gamma = Number(Common, "gamma");
            double fragility = Number(Common, "fragility_80"), penalty = Number(Common, "last_ranks_soft_floor_penalty");
            var logs = new double[maxLoss + 1];
            for (int lost = 0; lost < maxLoss; lost++)
            {
                double current = line.High - lost;
                double ratio = Math.Max(0, (current / line.High - 0.8) / 0.2);
                double below = Math.Max(0, brakeFloor - current + 1);
                double stepLog = Math.Log(coefficient) - lambda * Math.Pow((double)lost / Math.Max(1, maxLoss), gamma)
                    + double.LogP1(fragility * ratio * ratio) - (braked ? penalty * Math.Pow(below, 1.25) : 0);
                logs[lost + 1] = logs[lost] + line.Weight / 5 * stepLog;
            }
            int minimum = Math.Min(minForced, maxLoss);
            int[] kept = Enumerable.Range(0, maxLoss / line.Step + 1).Select(step => step * line.Step).Where(points => points >= minimum).ToArray();
            double top = kept.Max(points => logs[points]);
            return kept.Select(points => new Loss(line.Step == 1 ? points * ticks : (int)Math.Round(points * line.Weight * 10),
                points, Math.Exp(logs[points] - top))).ToArray();
        }

        (Loss[][] Options, Dictionary<State, double>[] Suffix, List<(State Key, double Mass)> Candidates) Feasible(bool permit, int limit)
        {
            double width = Number(Common, "target_width"), alpha = Number(Common, "alpha"), beta = Number(Common, "beta");
            var losses = ordered.Select(line => Options(line, jitter.GetValueOrDefault(line.Key, 1), !permit)).ToArray();
            var states = BuildSuffix(losses, limit);
            double epsilon = extraMode ? 1e-12 : 0;
            var eligible = new List<(State Key, double Mass)>();
            foreach (var (state, mass) in states[0])
            {
                if (!IsReachable(state, mass)) continue;
                double q = QualityOf(state);
                if (q < qMin - epsilon || q > qMax + epsilon || ((extraMode ? auto : wells.Length > 0) && permit && q >= floor - 1e-12))
                    continue;
                eligible.Add((state, referenceWeight == 0 ? 0 : -0.5 * Math.Pow((q - target) / width, 2) + alpha * q - beta * 60 * Math.Pow(q, 12)));
            }
            return (losses, states, eligible);
        }

        Dictionary<State, double>[] BuildSuffix(Loss[][] losses, int limit)
        {
            var states = new Dictionary<State, double>[losses.Length + 1];
            states[^1] = new() { [default] = 1 };
            for (int i = losses.Length - 1; i >= 0; i--)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var totals = new Dictionary<State, double>();
                foreach (var loss in losses[i])
                {
                    foreach (var (rest, mass) in states[i + 1])
                    {
                        int weight = loss.Weight + rest.Deficit;
                        if (weight > limit) continue;
                        var key = new State(weight, extraMode ? 0 : Math.Min(2, loss.Points + rest.Points));
                        totals[key] = totals.GetValueOrDefault(key) + loss.Mass * mass;
                    }
                }
                double top = totals.Values.DefaultIfEmpty().Max();
                states[i] = top > 0 ? totals.ToDictionary(entry => entry.Key, entry => entry.Value / top) : [];
            }

            return states;
        }
    }

    private static double? Measure(IReadOnlyList<Line> lines, IReadOnlyDictionary<string, int> values, double reference)
    {
        if (reference == 0) return null;
        double WeightOf(Line line) => Math.Min(values[line.Key], line.High) * line.Weight;
        double final = lines.Where(line => line.High > 0).Sum(WeightOf);
        double wells = lines.Where(line => line.Category == "special").Sum(WeightOf);
        return (final - wells) / reference;
    }

    private static (double Min, double Max) QualityWindow(Line? dominant, double maximum, double remaining)
    {
        var anchors = QualityConfig.GetProperty("anchor_THl");
        string family = dominant?.Key.ToUpperInvariant() ?? "NONE";
        double basis, low, high;
        if (anchors.TryGetProperty(family, out var anchor))
        {
            (basis, low, high) = (Number(anchor, "R_ref"), Number(anchor, "Q_min"), Number(anchor, "Q_max"));
        }
        else
        {
            var intermediate = QualityConfig.GetProperty("intermediate_well");
            double fraction = Math.Pow(dominant!.Weight / Number(intermediate, "W_pm"), Number(intermediate, "interpolation_exponent"));
            basis = Number(intermediate.GetProperty("R_ref"), family);
            low = Interpolate(anchors, "Q_min", fraction);
            high = Interpolate(anchors, "Q_max", fraction);
        }
        var scale = QualityConfig.GetProperty("R_scaling");
        double cap = Number(scale, "perfect_cap_R");
        double min = remaining >= basis ? low : 1 - (1 - low) * Math.Pow(remaining / basis, Number(scale, "lower_exponent"));
        double max = remaining >= basis ? high : remaining <= cap ? 1 :
            1 - (1 - high) * Math.Pow((remaining - cap) / (basis - cap), Number(scale, "upper_exponent"));
        min = Math.Clamp(min, 0, 1);
        max = Math.Clamp(max, min, 1);
        if (dominant == null) return (min, max);
        var share = QualityConfig.GetProperty("upper_bound_by_well_share");
        double plateau = Math.Max(cap, dominant.Weight * (1 / Number(share, "perfect_share") - 1));
        var secondary = share.GetProperty("reference_secondary_well_weight");
        double reference = basis + (secondary.TryGetProperty(family, out var weight) ? weight.GetDouble() : 0);
        double progress = Math.Clamp((maximum - dominant.Weight - plateau) / (reference - plateau), 0, 1);
        double upper = Math.Max(min, 1 - (1 - high) * progress);
        return (min, Math.Abs(upper - max) <= 1e-12 ? max : upper);
    }

    private static double Interpolate(JsonElement anchors, string key, double fraction)
    {
        double low = Number(anchors.GetProperty("NONE"), key);
        return low + (Number(anchors.GetProperty("PM"), key) - low) * fraction;
    }

    private static T Pick<T>(IReadOnlyList<(T Key, double Mass)> choices, PythonRandom rng)
    {
        double total = choices.Sum(choice => Math.Max(0, choice.Mass));
        if (total <= 0) throw new InvalidDataException("Aucune transition de masse positive.");
        double target = rng.NextDouble() * total;
        foreach (var (key, mass) in choices)
        {
            target -= Math.Max(0, mass);
            if (target <= 0) return key;
        }
        return choices[^1].Key;
    }

    private static double Number(JsonElement row, string key) => row.GetProperty(key).GetDouble();

    private static JsonElement LoadResource(string name)
    {
        using var stream = typeof(NaturalSimulator).Assembly.GetManifestResourceStream(name)
            ?? throw new InvalidDataException($"Ressource FM manquante : {name}.");
        using var json = JsonDocument.Parse(stream);
        return json.RootElement.Clone();
    }
}
