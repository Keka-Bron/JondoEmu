using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using Jondo.Fm;
using Jondo.ModApi;

namespace Jondo.DynamicEconomy;

public sealed class ExternalFmSimulator
{
    /// <summary>Objectif FM maintenu en stock : mode du kit, caractéristique éventuelle, exemplaires et niveaux admis.</summary>
    public sealed class Objective
    {
        public string Mode { get; set; } = "Over";
        public string? Stat { get; set; }
        public int MinLevel { get; set; } = 1;
        public int MaxLevel { get; set; } = 200;
        /// <summary>exemplaires maintenus pour chaque GID et chaque profil applicable (0 = désactivé).</summary>
        public int Count { get; set; } = 1;
        /// <summary>Types d'objets admis (9 Anneau, 82 Bouclier...) ; vide = tous.</summary>
        public int[] ItemTypes { get; set; } = Array.Empty<int>();
        /// <summary>Profils admis ; vide = tous les profils configurés.</summary>
        public string[] Profiles { get; set; } = Array.Empty<string>();
        /// <summary>Exceptions : GID admis quel que soit leur niveau, y compris sous minFmLevel (Gelano, Bouclier du Bûcheron).</summary>
        public int[] IncludeGids { get; set; } = Array.Empty<int>();
        /// <summary>plafond d'annonces de cet objectif dans tout l'HDV (0 = aucun).</summary>
        public int MaxListings { get; set; }
        /// <summary>Âge maximal des annonces de cet objectif avant renouvellement (0 = réglage général maxListingAgeHours).</summary>
        public int MaxAgeHours { get; set; }
        /// <summary>part des objets admis qui portent cet objectif en même temps (0,25 = 25 %, 0 = tous) ; places tirées au hasard.</summary>
        public decimal Share { get; set; }
        /// <summary>Over seulement : la ligne visée doit avoir un maximum naturel inférieur à cette valeur (0 = pas de limite).
        /// Vitalité 450 : au-delà, la marge technique de la ligne (505) rend l'over inutile (décision FM du 28 novembre).</summary>
        public int NaturalMaxBelow { get; set; }
        /// <summary>Exo critique (PA, PM, PO, Invocation) accompagné d'un second extra : objectif distinct de l'exo seul.</summary>
        public bool Secondary { get; set; }
        /// <summary>Statut affiché dans parametres.html (validé, provisoire, à réfléchir...) ; sans effet sur la génération.</summary>
        public string Status { get; set; } = "provisoire";
        public string Key => (Stat == null ? Mode : $"{Mode}:{Stat}") + (Secondary ? "+second" : "");
        /// <summary>Niveau (ou exception), type, profil, et fiche : over d'une ligne présente, exo d'une ligne absente.</summary>
        public bool AppliesTo(int gid, int level, int type, string profile, Item item) =>
            (level >= MinLevel && level <= MaxLevel || IncludeGids.Contains(gid)) && (ItemTypes.Length == 0 || ItemTypes.Contains(type)) &&
            (Profiles.Length == 0 || Profiles.Contains(profile)) &&
            (Stat == null || Mode == "Normal" || (Mode == "Over") == item.Stats.Any(s => s.Key == Stat && s.High > 0) &&
                (Mode == "Over" || item.Stats.All(s => s.Key != Stat))) &&
            (NaturalMaxBelow <= 0 || Mode != "Over" || Stat == null || item.Stats.All(s => s.Key != Stat || s.High < NaturalMaxBelow)) &&
            // Le kit chiffre un over d'après une autre ligne FM (gros puits ou rune la plus lourde) : sans autre ligne, pas d'over.
            (Mode != "Over" || Stat == null || item.Stats.Any(s => s.Key != Stat && s.High > 0));
    }

    /// <summary>Résistances élémentaires en pourcentage, cibles d'over et d'exo du kit (extra.supported_extra_keys).</summary>
    public static readonly IReadOnlySet<string> ElementalResistances = new HashSet<string> { "res_neutre", "res_terre", "res_feu", "res_eau", "res_air" };
    /// <summary>Exos par succès critique du kit (V0.9.25 et suivants).</summary>
    public static readonly IReadOnlySet<string> CriticalStats = new HashSet<string> { "pa", "pm", "po", "invoc" };
    /// <summary>Types jamais forgemagés : Trophée (151), Dofus (23), Prysmaradite (217). Règle du jeu, non configurable.</summary>
    public static readonly IReadOnlySet<int> NoFmTypes = new HashSet<int> { 151, 23, 217 };

    /// <summary>Supplément des jets exceptionnels : montant fixe plus pourcentage du craft, et seuils de montant.</summary>
    public sealed class ExceptionalRule
    {
        public long Fixed { get; set; } = 1_000_000;
        public decimal Percent { get; set; }
        public int VitaBonus { get; set; } = 150;
        public int ResBonus { get; set; } = 4;
        public int PercentBonus { get; set; } = 2;
    }

    /// <summary>
    /// Qualité d'un jet craft (jet Jondo) : position moyenne des lignes FM dans leur fourchette (0 = minimum, 1 = maximum).
    /// Null s'il n'y a aucune ligne variable.
    /// </summary>
    public static decimal? NaturalQuality(SimulatorTemplate template, string serializedEffects)
    {
        var values = new Dictionary<int, long>();
        try
        {
            foreach (var row in JsonDocument.Parse(serializedEffects).RootElement.EnumerateArray())
                if (row.ValueKind == JsonValueKind.Array && row.GetArrayLength() >= 2 && row[0].ValueKind == JsonValueKind.Number && row[1].ValueKind == JsonValueKind.Number)
                    values.TryAdd(row[0].GetInt32(), row[1].GetInt64());
        }
        catch (JsonException) { return null; }
        var positions = template.Lines.Where(l => l.ScalarWeighted && !l.Malus && l.Line.Max > l.Line.Min && values.ContainsKey(l.Line.EffectId))
            .Select(l => Math.Clamp((decimal)(values[l.Line.EffectId] - l.Line.Min) / (l.Line.Max - l.Line.Min), 0m, 1m)).ToArray();
        return positions.Length == 0 ? null : positions.Average();
    }

    /// <summary>Probabilités réglables du kit : palier +150 des grandes Vitalités, +2 % des exos en pourcentage.</summary>
    public sealed class TuningSettings
    {
        public double VitaExceptionalChance { get; set; } = 0.005;
        public double PercentRareChance { get; set; } = 0.001;
        /// <summary>Exo de résistance sur un objet PA ou PM : 4 % au lieu de 3 % (kit V0.9.28).</summary>
        public double ResRareChance { get; set; } = 0.005;
        /// <summary>Jets rares des objets de niveau 190 et plus (seuil fixe, <see cref="PricingSettings.QualityMinLevel"/>) : un jet craft devient parfait ou presque parfait. Appliqués par le mod, pas transmis au kit.</summary>
        public decimal PerfectChance { get; set; } = 0.005m;
        public decimal NearPerfectChance { get; set; } = 0.02m;
        public Dictionary<string, double> ToKit() => new() { ["vita_exceptional_chance"] = VitaExceptionalChance, ["percent_rare_chance"] = PercentRareChance, ["res_rare_chance"] = ResRareChance };
    }

    /// <summary>Exos en pourcentage (kit V0.9.27) : % dommages armes, mêlée, sorts, distance ; % résistance mêlée et distance.</summary>
    public static readonly IReadOnlySet<string> PercentStats = new HashSet<string> { "pct_do_arme", "pct_do_melee", "pct_do_sort", "pct_do_distance", "pct_res_distance", "pct_res_melee" };

    /// <summary>Supplément d'une catégorie de prix : pourcentage du coût de craft, borné par un minimum et un maximum.</summary>
    public sealed class PriceBand
    {
        public decimal Percent { get; set; }
        public long Min { get; set; }
        public long Max { get; set; }
        public decimal Apply(decimal craft) => Math.Clamp(craft * Percent / 100m, Min, Max);
    }

    /// <summary>
    /// Prix = coût de craft + supplément de la catégorie la plus haute de l'annonce. Catégories, de la moins chère à la plus chère :
    /// craft, vita (over ou exo), res (exo), invoc, po, nearPerfect, paPm, perfect. Les runes étant gratuites, les écarts restent modérés.
    /// </summary>
    public sealed class PricingSettings
    {
        public static readonly string[] Order = { "craft", "vita", "res", "pctDamage", "invoc", "po", "nearPerfect", "paPm", "perfect" };
        /// <summary>Valeurs par défaut provisoires : seul le jet craft (20 %, de 1 000 à 400 000) est fixé par l'utilisateur.</summary>
        public Dictionary<string, PriceBand> Categories { get; set; } = new()
        {
            ["craft"] = new() { Percent = 20, Min = 1_000, Max = 400_000 },
            ["vita"] = new() { Percent = 25, Min = 2_000, Max = 500_000 },
            ["res"] = new() { Percent = 30, Min = 5_000, Max = 750_000 },
            ["pctDamage"] = new() { Percent = 35, Min = 7_500, Max = 850_000 },
            ["invoc"] = new() { Percent = 40, Min = 10_000, Max = 1_000_000 },
            ["po"] = new() { Percent = 50, Min = 20_000, Max = 1_500_000 },
            ["nearPerfect"] = new() { Percent = 60, Min = 50_000, Max = 2_000_000 },
            ["paPm"] = new() { Percent = 80, Min = 100_000, Max = 3_000_000 },
            ["perfect"] = new() { Percent = 100, Min = 200_000, Max = 5_000_000 },
        };
        /// <summary>Socle parfait (aucun point manquant) ou presque parfait (1 à NearPerfectMaxMissingPoints points manquants), à partir de QualityMinLevel.</summary>
        public int QualityMinLevel { get; set; } = 190;
        public int NearPerfectMaxMissingPoints { get; set; } = 2;
        public long MaxPrice { get; set; } = 1_000_000_000;
        public string Status { get; set; } = "provisoire";

        public static string? CategoryOf(string? stat) => stat switch
        {
            "vita" => "vita",
            "pa" or "pm" => "paPm",
            "po" => "po",
            "invoc" => "invoc",
            not null when ElementalResistances.Contains(stat) => "res",
            // Exos en pourcentage (dommages, résistances mêlée et distance) : rangés provisoirement avec les résistances.
            "pct_res_melee" or "pct_res_distance" => "res",
            not null when PercentStats.Contains(stat) => "pctDamage",
            _ => null
        };

        /// <summary>Catégorie la plus haute : jet craft, extras (principal et second), qualité du socle.</summary>
        public string Category(int level, string mode, string? stat, int? missingPoints, Extra? secondary = null)
        {
            var found = new List<string> { "craft" };
            if (mode is "Over" or "Exo")
            {
                if (CategoryOf(stat) is { } main) found.Add(main);
                if (CategoryOf(secondary?.Stat) is { } second) found.Add(second);
            }
            // Socle parfait ou presque parfait : jets forgemagés (over, exo), et jets craft devenus un jet rare (points manquants connus).
            if (mode is "Over" or "Exo" or "Natural" && missingPoints is { } missing && level >= QualityMinLevel)
            {
                if (missing == 0) found.Add("perfect");
                else if (missing <= NearPerfectMaxMissingPoints) found.Add("nearPerfect");
            }
            return found.OrderBy(c => Array.IndexOf(Order, c)).Last();
        }

        /// <summary>
        /// Poids de l'extra : jusqu'à +ExtraWeightBonusPercent % selon le poids des over et exo (montant × poids par point du kit, rapporté
        /// à 101), pour qu'un exo Vitalité 180 soit un peu moins cher qu'un 190 et que l'HDV trie proprement. 0 = sans effet.
        /// </summary>
        public decimal ExtraWeightBonusPercent { get; set; } = 2;
        /// <summary>Facteur de qualité : jusqu'à +QualityBonusPercent % selon la qualité du jet (0 à 1), pour trier une même catégorie du moins bon au meilleur.</summary>
        public decimal QualityBonusPercent { get; set; } = 5;
        /// <summary>Jets exceptionnels : over Vitalité d'au moins ExceptionalVitaBonus, exo de résistance d'au moins ExceptionalResBonus %, exo en pourcentage d'au moins ExceptionalPercentBonus %.</summary>
        public ExceptionalRule Exceptional { get; set; } = new();

        /// <summary>Le jet atteint-il un montant exceptionnel (over +150, résistance 4 %, pourcentage 2 %) ?</summary>
        public bool IsExceptional(string mode, string? stat, decimal? bonus) => bonus is { } b && stat != null && (
            mode == "Over" && stat == "vita" && b >= Exceptional.VitaBonus ||
            mode == "Exo" && ElementalResistances.Contains(stat) && b >= Exceptional.ResBonus ||
            mode is "Exo" or "Over" && PercentStats.Contains(stat) && b >= Exceptional.PercentBonus);

        /// <summary>
        /// Prix = (craft + supplément de la catégorie la plus haute) × (1 + QualityBonusPercent % × qualité) + supplément exceptionnel.
        /// </summary>
        public long Price(long craft, int level, string mode, string? stat, int? missingPoints, Extra? secondary = null, decimal? quality = null, decimal? bonus = null, decimal? extraWeight = null, bool perfectMode = false)
        {
            string category = Category(level, mode, stat, missingPoints, secondary);
            // Jets parfaits : le jet parfait coûte le prix « jet craft » ; un objectif s'ajoute au prix du jet parfait.
            decimal basis = perfectMode ? craft + Categories["craft"].Apply(craft) : craft;
            decimal price = perfectMode && category == "craft" ? basis : basis + Categories[category].Apply(basis);
            if (quality is { } q) price *= 1 + QualityBonusPercent / 100m * Math.Clamp(q, 0m, 1m);
            if (extraWeight is > 0 and var w) price *= 1 + ExtraWeightBonusPercent / 100m * Math.Min(1m, w / 101m);
            if (IsExceptional(mode, stat, bonus)) price += Exceptional.Fixed + craft * Exceptional.Percent / 100m;
            return (long)Math.Clamp(decimal.Ceiling(price), 1m, MaxPrice);
        }

        /// <summary>Toutes les catégories présentes, et pourcentage, minimum et maximum croissants dans l'ordre : l'ordre des prix tient pour tout coût de craft.</summary>
        public void Validate()
        {
            if (Categories == null || Order.Any(c => !Categories.TryGetValue(c, out var band) || band == null || band.Percent < 0 || band.Min < 0 || band.Min > band.Max) ||
                Categories.Keys.Any(k => !Order.Contains(k)) || MaxPrice is < 1 or > 1_000_000_000 ||
                QualityMinLevel is < 1 or > 200 || NearPerfectMaxMissingPoints is < 1 or > 20 || QualityBonusPercent is < 0 or > 100 || ExtraWeightBonusPercent is < 0 or > 20 ||
                Exceptional == null || Exceptional.Fixed < 0 || Exceptional.Percent < 0 || Exceptional.VitaBonus < 1 || Exceptional.ResBonus < 1 || Exceptional.PercentBonus < 1)
                throw new InvalidDataException("Invalid FM pricing: the categories craft, vita, res, pctDamage, invoc, po, nearPerfect, paPm, perfect are required.");
            for (int i = 1; i < Order.Length; i++)
            {
                PriceBand a = Categories[Order[i - 1]], b = Categories[Order[i]];
                if (b.Percent < a.Percent || b.Min < a.Min || b.Max < a.Max)
                    throw new InvalidDataException($"FM pricing order broken: {Order[i]} must not be cheaper than {Order[i - 1]} (percent, min and max).");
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
        /// <summary>Classement des effets Jondo vers les catégories du kit, relatif au dossier du plugin.</summary>
        public string EffectClassesPath { get; set; } = "fm-effect-classes.json";
        /// <summary>Jets naturels Jondo (« jets craft ») maintenus pour chaque GID.</summary>
        public int CraftStock { get; set; } = 3;
        /// <summary>
        /// jets FM minimaux par objet. Si les objectifs non plafonnés n'y suffisent pas, des jets FM simples
        /// (mode Normal, sans exo ni over) complètent, répartis entre les profils ; au-delà, rien n'est ajouté.
        /// Un objet qu'on ne forgemage pas reçoit des jets craft jusqu'à ce minimum. 0 = pas de minimum.
        /// </summary>
        public int MinFmListingsPerItem { get; set; } = 10;
        /// <summary>Profils du kit à produire ; un profil spécialisé ne s'applique qu'aux objets portant sa ligne.</summary>
        public string[] Profiles { get; set; } = { "Standard" };
        /// <summary>Par défaut : over de Vitalité seulement (pas d'over de résistance, décision FM), exo choisi par le kit.</summary>
        public Objective[] Objectives { get; set; } = { new() { Mode = "Over", Stat = "vita" }, new() { Mode = "Exo" } };
        /// <summary>Niveau minimal pour forgemager un objet (en dessous : jets craft seulement, sauf GID cités dans includeGids).</summary>
        public int MinFmLevel { get; set; } = 20;
        public PricingSettings Pricing { get; set; } = new();
        /// <summary>Rotation générale : heures avant qu'une annonce du plugin soit retirée et régénérée ; 0 = jamais.</summary>
        public int MaxListingAgeHours { get; set; }
        /// <summary>Au démarrage, retirer toutes les annonces du vendeur dans l'HDV 1262 et tout régénérer (sinon : seulement celles inconnues de l'état).</summary>
        public bool RegenerateOnStartup { get; set; }
        /// <summary>Probabilités de tirage transmises au kit (V0.9.27 et suivants) à chaque demande.</summary>
        public TuningSettings Tuning { get; set; } = new();
        /// <summary>Signature d'artisan des équipements du marché (comme la rune de signature).</summary>
        public SignatureSettings Signature { get; set; } = new();
        /// <summary>Armes du marché rendues armes de chasse : toutes, ou une part.</summary>
        public HuntingSettings Hunting { get; set; } = new();
        /// <summary>
        /// Jets parfaits : chaque annonce part du jet craft maximal (lignes FM au maximum, malus au minimum) ; les objectifs (over, exo)
        /// s'appliquent par-dessus. Les profils n'ont plus d'effet : un seul est produit (Standard s'il est configuré).
        /// Prix : catégorie de l'objectif, sans la catégorie « parfait ». Un changement remplace progressivement les annonces existantes.
        /// </summary>
        public bool PerfectRolls { get; set; }
        /// <summary>Jets parfaits : exemplaires du jet parfait par objet (les jets craft et le complément FM ne servent plus).</summary>
        public int PerfectCopies { get; set; } = 1;
        /// <summary>Exo PA / PM : types d'objets, objets ajoutés hors niveaux et types, chance du PM accompagné ; appliqué aux objectifs pa et pm.</summary>
        public ExoApMpSettings? ExoApMp { get; set; }
        /// <summary>Profils créés par le propriétaire : détection, et une ou deux familles gardées au maximum (transmises au kit par le pont).</summary>
        public CustomProfile[] CustomProfiles { get; set; } = Array.Empty<CustomProfile>();
        /// <summary>Profils du kit et leur case « Actif » (tableau des profils) ; présents, ils donnent <see cref="Profiles"/> (jets de base toujours compris).</summary>
        public Dictionary<string, KitProfileSetting>? KitProfiles { get; set; }
        /// <summary>Objectifs regroupés ; présents, ils remplacent <see cref="Objectives"/> (déduits à la lecture).</summary>
        public GoalSettings? Goals { get; set; }
        /// <summary>Ordre des sacrifices et tolérances transmis au kit.</summary>
        public RuleSettings Rules { get; set; } = new();

        /// <summary>
        /// Réglages dérivés, appliqués après lecture : les objectifs regroupés donnent la liste détaillée (avec la section Exo PA / PM) ;
        /// sans eux, la section Exo PA / PM règle les objectifs pa et pm existants (types, objets ajoutés, part du PM accompagné ; le PA
        /// accompagné garde sa part). Les profils créés s'ajoutent aux profils produits.
        /// </summary>
        public void Resolve()
        {
            if (KitProfiles != null)
                Profiles = new[] { "Standard" }.Concat(KitProfiles.Where(p => p.Value?.Active == true).Select(p => p.Key)).Distinct().ToArray();
            if (ExoApMp?.Items is { } items)
            {
                ExoApMp.Pa = items.Where(i => i != null && i.Pa).Select(i => i.Gid).Distinct().ToArray();
                ExoApMp.Pm = items.Where(i => i != null && i.Pm).Select(i => i.Gid).Distinct().ToArray();
            }
            if (Goals != null)
                Objectives = Goals.ToObjectives(ExoApMp ?? new ExoApMpSettings(), Profiles ?? Array.Empty<string>());
            else if (ExoApMp is { } exo)
                foreach (var o in Objectives ?? Array.Empty<Objective>())
                {
                    if (o == null || o.Mode != "Exo" || o.Stat is not ("pa" or "pm")) continue;
                    o.ItemTypes = exo.ItemTypes ?? Array.Empty<int>();
                    o.IncludeGids = (o.Stat == "pa" ? exo.Pa : exo.Pm) ?? Array.Empty<int>();
                    if (o.Stat == "pm" && o.Secondary) o.Share = exo.PmAccompaniedChance;
                }
            foreach (var custom in CustomProfiles ?? Array.Empty<CustomProfile>())
                if (custom?.Name is { Length: > 0 } name && !(Profiles ?? Array.Empty<string>()).Contains(name))
                    Profiles = (Profiles ?? Array.Empty<string>()).Append(name).ToArray();
        }

        /// <summary>Recopie la politique de stock rechargeable à chaud ; chemins, version du kit et classement restent ceux du démarrage.</summary>
        public void ApplyPolicyCheck(Settings fresh)
        {
            if (fresh.Engine != Engine || fresh.Version != Version || fresh.KitDirectory != KitDirectory || fresh.PythonPath != PythonPath ||
                fresh.BridgePath != BridgePath || fresh.EffectClassesPath != EffectClassesPath || fresh.AllItems != AllItems || !fresh.ItemIds.SequenceEqual(ItemIds))
                throw new InvalidDataException("kit, chemins ou liste d'objets modifiés : redémarrage nécessaire.");
        }

        public void ApplyPolicy(Settings fresh)
        {
            ApplyPolicyCheck(fresh);
            CraftStock = fresh.CraftStock; MinFmListingsPerItem = fresh.MinFmListingsPerItem; Profiles = fresh.Profiles; Objectives = fresh.Objectives;
            MinFmLevel = fresh.MinFmLevel;
            Pricing = fresh.Pricing; MaxListingAgeHours = fresh.MaxListingAgeHours; TimeoutSeconds = fresh.TimeoutSeconds; Tuning = fresh.Tuning;
            PerfectRolls = fresh.PerfectRolls; PerfectCopies = fresh.PerfectCopies;
            Signature = fresh.Signature; Hunting = fresh.Hunting; ExoApMp = fresh.ExoApMp; CustomProfiles = fresh.CustomProfiles;
            Goals = fresh.Goals; Rules = fresh.Rules;
        }
    }

    /// <summary>Un objectif regroupé, tel que la fenêtre des réglages le montre : niveaux, part des objets, jets en vente, seuil d'over.</summary>
    public sealed class Goal
    {
        public int MinLevel { get; set; } = 1;
        public int MaxLevel { get; set; } = 200;
        /// <summary>Part des objets admis qui portent l'objectif (1 = tous, 0 = aucun) ; places tirées au hasard.</summary>
        public decimal Share { get; set; } = 1;
        /// <summary>Jets en vente pour chaque objet (et chaque élément ou caractéristique) ; 0 = désactivé.</summary>
        public int Count { get; set; } = 1;
        /// <summary>Over seulement si le maximum naturel de la ligne est inférieur à ce seuil (0 = jamais d'over, exo seul).</summary>
        public int OverBelow { get; set; }
    }

    /// <summary>
    /// Objectifs regroupés (maquette des réglages validée le 1er décembre 2026) : une ligne par objectif, over ou exo selon l'objet.
    /// Ils remplacent la liste détaillée <see cref="Settings.Objectives"/>, qui en est déduite à la lecture (<see cref="Settings.Resolve"/>).
    /// </summary>
    public sealed class GoalSettings
    {
        public Goal Vita { get; set; } = new() { MinLevel = 20, Count = 2, OverBelow = 450 };
        /// <summary>Résistance élémentaire % : Terre, Feu, Eau, Air, jamais Neutre ; un jet par élément.</summary>
        public Goal Res { get; set; } = new() { MinLevel = 190, OverBelow = 15 };
        /// <summary>% dommages d'arme, mêlée, aux sorts, distance ; un jet par caractéristique.</summary>
        public Goal PctDamage { get; set; } = new() { MinLevel = 190, OverBelow = 6 };
        /// <summary>% résistance mêlée et distance ; un jet par caractéristique.</summary>
        public Goal PctRes { get; set; } = new() { MinLevel = 190, OverBelow = 10 };
        /// <summary>Exo Portée, jets de base seulement.</summary>
        public Goal Po { get; set; } = new() { MinLevel = 200, Share = 0.25m };
        /// <summary>Exo Invocation, jets de base seulement.</summary>
        public Goal Invoc { get; set; } = new() { MinLevel = 200, Share = 0.25m };
        /// <summary>Exo PA et PM : types et objets ajoutés dans <see cref="Settings.ExoApMp"/>.</summary>
        public Goal Pa { get; set; } = new() { MinLevel = 150 };
        public Goal Pm { get; set; } = new() { MinLevel = 150 };

        public static readonly string[] Elements = { "res_terre", "res_feu", "res_eau", "res_air" };
        public static readonly string[] PctDamageStats = { "pct_do_arme", "pct_do_melee", "pct_do_sort", "pct_do_distance" };
        public static readonly string[] PctResStats = { "pct_res_melee", "pct_res_distance" };
        /// <summary>Part fixe du PA accompagné (+ 10 Initiative ou 5 Vitalité) : pas un jet rare, sans réglage (décision FM).</summary>
        public const decimal PaAccompaniedShare = 0.25m;
        /// <summary>Âge maximal des exos Portée et Invocation avant renouvellement : les places tirées au hasard tournent chaque jour.</summary>
        public const int SporadicMaxAgeHours = 24;

        public IEnumerable<(string Name, Goal Goal)> All() => new[] { ("vita", Vita), ("res", Res), ("pctDamage", PctDamage), ("pctRes", PctRes), ("po", Po), ("invoc", Invoc), ("pa", Pa), ("pm", Pm) };

        /// <summary>Liste détaillée déduite : over et exo de chaque caractéristique, exos critiques et leurs versions accompagnées.</summary>
        public Objective[] ToObjectives(ExoApMpSettings exo, string[] profiles)
        {
            var list = new List<Objective>();
            Objective Make(Goal g, string mode, string stat) => new()
            {
                Mode = mode, Stat = stat, MinLevel = g.MinLevel, MaxLevel = g.MaxLevel, Count = g.Share <= 0 ? 0 : g.Count,
                Share = g.Share >= 1 ? 0 : g.Share, NaturalMaxBelow = mode == "Over" ? g.OverBelow : 0, Status = "objectif regroupé"
            };
            void Both(Goal g, IEnumerable<string> stats)
            {
                foreach (string stat in stats)
                {
                    if (g.OverBelow > 0) list.Add(Make(g, "Over", stat));
                    list.Add(Make(g, "Exo", stat));
                }
            }
            bool standard = profiles.Contains("Standard");
            Both(Vita, new[] { "vita" });
            Both(Res, Elements);
            Both(PctDamage, PctDamageStats);
            Both(PctRes, PctResStats);
            foreach (var (stat, g) in new[] { ("po", Po), ("invoc", Invoc) })
            {
                var o = Make(g, "Exo", stat);
                // Jets de base seulement : sans le profil Standard, l'objectif n'a pas d'objet.
                o.Profiles = standard ? new[] { "Standard" } : Array.Empty<string>();
                if (!standard) o.Count = 0;
                o.MaxAgeHours = SporadicMaxAgeHours;
                list.Add(o);
            }
            foreach (var (stat, g, gids, accompanied) in new[] { ("pa", Pa, exo.Pa, PaAccompaniedShare), ("pm", Pm, exo.Pm, exo.PmAccompaniedChance) })
            {
                var alone = Make(g, "Exo", stat);
                var second = Make(g, "Exo", stat);
                second.Secondary = true;
                second.Share = accompanied;
                second.Count = accompanied <= 0 ? 0 : second.Count;
                foreach (var o in new[] { alone, second }) { o.ItemTypes = exo.ItemTypes ?? Array.Empty<int>(); o.IncludeGids = gids ?? Array.Empty<int>(); }
                list.Add(alone);
                list.Add(second);
            }
            return list.ToArray();
        }

        public void Validate()
        {
            foreach (var (name, g) in All())
                if (g == null || g.MinLevel is < 1 or > 200 || g.MaxLevel is < 1 or > 200 || g.MinLevel > g.MaxLevel || g.Share is < 0 or > 1 || g.Count is < 0 or > 20 || g.OverBelow is < 0 or > 100000)
                    throw new InvalidDataException($"Objectif « {GoalName(name)} » : niveaux de 1 à 200 dans l'ordre, apparition de 0 à 100 %, 0 à 20 jets.");
                else if (g.OverBelow > 0 && name is "po" or "invoc" or "pa" or "pm")
                    throw new InvalidDataException($"Objectif « {GoalName(name)} » : exo seulement, pas de seuil d'over.");
        }

        public static string GoalName(string name) => name switch
        {
            "vita" => "Vitalité", "res" => "Résistance élémentaire", "pctDamage" => "% dommages", "pctRes" => "% résistance",
            "po" => "Portée", "invoc" => "Invocation", "pa" => "Exo PA", "pm" => "Exo PM", _ => name
        };
    }

    /// <summary>Une tolérance réglable : points perdus sous le maximum, de base et à 100 de poids (seuil lu dans le kit).</summary>
    public sealed class Tolerance
    {
        public int Base { get; set; }
        public int Heavy { get; set; }
    }

    /// <summary>
    /// Règles transmises au kit (V0.9.30 et suivants) à chaque demande : ordre des sacrifices (le coefficient appartient au rang) et
    /// tolérances. Les tolérances de Force, Intelligence, Chance et Agilité sont réglées ensemble, comme dans la fenêtre.
    /// </summary>
    public sealed class RuleSettings
    {
        /// <summary>Familles de sacrifice, la première sacrifiée d'abord ; vide = ordre validé du kit.</summary>
        public string[] Ranking { get; set; } = Array.Empty<string>();
        /// <summary>damage, vita, characteristics (force, intel, chance, agi), puissance, wisdomProspecting (sag, pp) ; une clé absente garde la valeur du kit.</summary>
        public Dictionary<string, Tolerance> Tolerances { get; set; } = new();
        /// <summary>Frein des deux derniers rangs : sous cette part du maximum, perdre un point de plus devient très improbable (kit V0.9.31) ; null = valeur du kit.</summary>
        public decimal? LastRanksFloor { get; set; }

        public static readonly IReadOnlyDictionary<string, string[]> ToleranceKeys = new Dictionary<string, string[]>
        {
            ["damage"] = new[] { "dommages" }, ["vita"] = new[] { "vita" }, ["characteristics"] = new[] { "force", "intel", "chance", "agi" },
            ["puissance"] = new[] { "puissance" }, ["wisdomProspecting"] = new[] { "sag", "pp" }
        };

        public void Validate()
        {
            if (Ranking == null || Tolerances == null) throw new InvalidDataException("Règles du simulateur manquantes.");
            if (Ranking.Length > 0 && (Ranking.Length != SacrificeFamilies.Count || !Ranking.ToHashSet().SetEquals(SacrificeFamilies)))
                throw new InvalidDataException("Ordre des sacrifices : chaque famille une fois.");
            foreach (var (key, t) in Tolerances)
                if (!ToleranceKeys.ContainsKey(key) || t == null || t.Base is < 0 or > 1000 || t.Heavy is < 0 or > 1000)
                    throw new InvalidDataException("Tolérances : des points de 0 à 1 000, pour les dommages, la Vitalité, les caractéristiques, la Puissance, la Sagesse et la Prospection.");
            if (LastRanksFloor is < 0 or > 1)
                throw new InvalidDataException("Frein des deux derniers rangs : de 0 à 100 % du maximum.");
        }

        /// <summary>Règles au format du kit ; les seuils « à 100 de poids » sont ceux du kit vérifié. Null si rien n'est réglé.</summary>
        public Dictionary<string, object>? ToKit(IReadOnlyDictionary<string, int> heavyFrom)
        {
            var rules = new Dictionary<string, object>();
            if (Ranking.Length > 0) rules["ranking"] = Ranking;
            var tolerances = new Dictionary<string, object>();
            foreach (var (key, t) in Tolerances)
                foreach (string stat in ToleranceKeys[key])
                    if (heavyFrom.TryGetValue(stat, out int from))
                        tolerances[stat] = new Dictionary<string, int> { ["base"] = t.Base, ["heavy"] = t.Heavy, ["heavy_from"] = from };
            if (tolerances.Count > 0) rules["tolerances"] = tolerances;
            // Frein réglable depuis V0.9.31 (le kit porte alors la tolérance de la Sagesse).
            if (LastRanksFloor is { } floor && heavyFrom.ContainsKey("sag")) rules["last_ranks_floor"] = (double)floor;
            return rules.Count == 0 ? null : rules;
        }
    }

    public sealed class KitProfileSetting
    {
        public bool Active { get; set; } = true;
    }

    /// <summary>Un objet ajouté pour l'exo PA ou PM en dehors des niveaux et des types.</summary>
    public sealed class ExtraItem
    {
        public int Gid { get; set; }
        public bool Pa { get; set; }
        public bool Pm { get; set; }
    }

    public sealed class ExoApMpSettings
    {
        /// <summary>Objets ajoutés, avec leurs cases PA et PM (tableau de la fenêtre) ; présents, ils donnent <see cref="Pa"/> et <see cref="Pm"/>.</summary>
        public ExtraItem[]? Items { get; set; }
        /// <summary>Types d'objets qui peuvent recevoir un exo PA ou PM (9 Anneau, 82 Bouclier...).</summary>
        public int[] ItemTypes { get; set; } = { 9, 82 };
        /// <summary>Objets ajoutés pour l'exo PA, quels que soient leur niveau et leur type.</summary>
        public int[] Pa { get; set; } = Array.Empty<int>();
        /// <summary>Objets ajoutés pour l'exo PM, quels que soient leur niveau et leur type.</summary>
        public int[] Pm { get; set; } = Array.Empty<int>();
        /// <summary>Part des objets admis qui reçoivent un exo PM accompagné (jet rare).</summary>
        public decimal PmAccompaniedChance { get; set; } = 0.05m;
    }

    /// <summary>Un profil créé : il s'applique aux objets qui portent la famille de détection et garde au maximum Max1 et Max2.</summary>
    public sealed class CustomProfile
    {
        public string Name { get; set; } = "";
        public string Detection { get; set; } = "";
        public string Max1 { get; set; } = "";
        public string Max2 { get; set; } = "";
        public string[] Kept => new[] { Max1, Max2 }.Where(f => !string.IsNullOrEmpty(f)).Distinct().ToArray();
    }

    /// <summary>Familles de sacrifice du kit, celles qu'un profil peut détecter et garder au maximum.</summary>
    public static readonly IReadOnlySet<string> SacrificeFamilies = new HashSet<string>
        { "piege", "pods", "renvoi", "soins", "esquive", "res_pou", "do_pou", "tacle", "retrait", "res_fixe", "res_crit", "fuite", "initiative", "pp", "sag" };

    public sealed class SignatureSettings
    {
        public bool Enabled { get; set; } = true;
        public string Name { get; set; } = "Econome";
        /// <summary>Signature attendue sur une annonce : le nom, ou null si les objets ne sont pas signés.</summary>
        public string? Wanted => Enabled ? Name.Trim() : null;
    }

    public sealed class HuntingSettings
    {
        /// <summary>« all » : toutes les armes ; « share » : une part des armes, tirée par la seed du jet.</summary>
        public string Mode { get; set; } = "share";
        public int Percent { get; set; } = 10;
        /// <summary>Choix déterministe par seed : la même annonce reçoit toujours la même réponse, revérifiable à tout moment.</summary>
        public bool Applies(int seed) => Mode == "all" || (Percent > 0 && (int)((uint)seed % 100) < Percent);
    }

    public static void Validate(Settings settings)
    {
        settings.Goals?.Validate();
        (settings.Rules ?? throw new InvalidDataException("Règles du simulateur manquantes.")).Validate();
        if ((settings.Objectives ?? Array.Empty<Objective>()).Any(o => o?.Stat == "res_neutre"))
            throw new InvalidDataException("La résistance Neutre n'est jamais un objectif (ni exo ni over).");
        if (settings.PerfectCopies is < 1 or > 20)
            throw new InvalidDataException("Jets parfaits : de 1 à 20 exemplaires par objet.");
        if (settings.ExoApMp is { } exo && (exo.ItemTypes == null || exo.Pa == null || exo.Pm == null || exo.Pa.Concat(exo.Pm).Any(g => g <= 0) || exo.PmAccompaniedChance is < 0 or > 1))
            throw new InvalidDataException("Exo PA / PM : types et objets ajoutés valides, chance du PM accompagné entre 0 et 100 %.");
        var customs = settings.CustomProfiles ?? Array.Empty<CustomProfile>();
        foreach (var c in customs)
            if (c == null || c.Name.Trim().Length is < 1 or > 30 || !SacrificeFamilies.Contains(c.Detection) ||
                new[] { c.Max1, c.Max2 }.Any(f => !string.IsNullOrEmpty(f) && !SacrificeFamilies.Contains(f)) || c.Kept.Length == 0)
                throw new InvalidDataException($"Profil créé « {c?.Name} » : un nom de 1 à 30 caractères, une caractéristique de détection et une ou deux caractéristiques gardées au maximum.");
        if (customs.Select(c => c.Name.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).Count() != customs.Length)
            throw new InvalidDataException("Profils créés : deux profils portent le même nom.");
        if (settings.Signature == null || settings.Signature.Name == null || settings.Signature.Name.Trim().Length is < 1 or > 40)
            throw new InvalidDataException("Signature : le nom doit compter de 1 à 40 caractères.");
        if (settings.Hunting == null || settings.Hunting.Mode is not ("all" or "share") || settings.Hunting.Percent is < 0 or > 100)
            throw new InvalidDataException("Armes de chasse : « toutes » ou une part comprise entre 0 et 100 %.");
        if (settings.Engine is not ("native" or "python") || string.IsNullOrWhiteSpace(settings.Version) ||
            (settings.Engine == "python" && new[] { settings.PythonPath, settings.KitDirectory, settings.BridgePath }.Any(string.IsNullOrWhiteSpace)) ||
            settings.TimeoutSeconds is < 1 or > 120 ||
            settings.CraftStock is < 0 or > 20 || settings.MinFmListingsPerItem is < 0 or > 100 || settings.MinFmLevel is < 1 or > 200 ||
            settings.Profiles == null || settings.Profiles.Length == 0 || settings.Profiles.Distinct().Count() != settings.Profiles.Length ||
            settings.Objectives == null ||
            settings.Objectives.Any(o => o == null || o.Mode is not ("Normal" or "Over" or "Exo") ||
                o.MinLevel > o.MaxLevel || (o.Mode == "Normal" && o.Stat != null) || o.Count is < 0 or > 20 ||
                o.ItemTypes == null || o.Profiles == null || o.Profiles.Any(p => !settings.Profiles.Contains(p)) ||
                o.IncludeGids == null || o.IncludeGids.Any(g => g <= 0) || o.MaxListings < 0 || o.MaxAgeHours is < 0 or > 8760 || o.Share is < 0 or > 1 || o.NaturalMaxBelow < 0 ||
                (o.Secondary && !(o.Mode == "Exo" && o.Stat != null && CriticalStats.Contains(o.Stat)))) ||
            settings.Objectives.Select(o => o.Key).Distinct().Count() != settings.Objectives.Length ||
            settings.MaxListingAgeHours is < 0 or > 8760 ||
            settings.Pricing == null || settings.Tuning == null ||
            settings.Tuning.VitaExceptionalChance is < 0 or > 1 || settings.Tuning.PercentRareChance is < 0 or > 1 || settings.Tuning.ResRareChance is < 0 or > 1 ||
            settings.Tuning.PerfectChance is < 0 or > 1 || settings.Tuning.NearPerfectChance is < 0 or > 1 || settings.Tuning.PerfectChance + settings.Tuning.NearPerfectChance > 1 ||
            settings.ItemIds == null || (settings.AllItems ? settings.ItemIds.Length != 0 : settings.ItemIds.Length == 0) ||
            settings.ItemIds.Any(id => id <= 0) || settings.ItemIds.Distinct().Count() != settings.ItemIds.Length)
            throw new InvalidDataException("Invalid external FM configuration.");
        settings.Pricing.Validate();
    }

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private readonly Settings settings;
    private readonly string pythonPath = "";
    private readonly string kitDirectory = "";
    private readonly string bridgePath = "";
    private readonly NaturalSimulator? native;

    public record Stat(string Key, int Low, int High, string Category, string Family);
    public record Item(string Key, string Name, int Level, IReadOnlyList<Stat> Stats);
    public record Request(int Gid, int Seed, Item Item, string Mode = "Normal", string? Stat = null, string Profile = "Standard", bool? Second = null,
        Dictionary<string, double>? Tuning = null, string[]? Families = null, Dictionary<string, object>? Rules = null);
    /// <summary>Second extra d'un exo critique : caractéristique, Over ou Exo, montant.</summary>
    public record Extra(string Stat, string Mode, int Bonus);
    public record Result(int Gid, int Seed, Dictionary<string,int>? Stats, decimal? Quality, string? Mode, string? Error,
        string? Stat = null, decimal? Bonus = null, string? Profile = null, Extra? Secondary = null);
    private record Response(string Version, Result[] Results);
    /// <summary>Valeurs à appliquer au jet natif : lignes FM, lignes en over et lignes ajoutées (exo).</summary>
    public record Forged(Dictionary<int,int> Values, HashSet<int> OverEffects, Dictionary<int,int> AddedEffects);

    public ExternalFmSimulator(Settings settings, string directory)
    {
        this.settings = settings;
        Validate(settings);
        if (settings.Engine == "native")
        {
            if (settings.Version != NaturalSimulator.Version) throw new InvalidDataException($"Version du moteur FM intégrée : {NaturalSimulator.Version}.");
            native = new NaturalSimulator();
            KitIdentity = NaturalSimulator.Version + " (C#)";
            Classes = FmEffectClasses.LoadEmbedded();
            if (Classes.Kit != settings.Version) throw new InvalidDataException("Le classement des effets ne correspond pas au moteur intégré.");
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
            throw new FileNotFoundException("External FM Python, bridge or simulator missing.");
        KitIdentity = VerifyKit(kitDirectory, settings.Version);
        if (string.IsNullOrWhiteSpace(settings.EffectClassesPath)) throw new InvalidDataException("FM effect classes path missing.");
        Classes = FmEffectClasses.Load(Path.GetFullPath(settings.EffectClassesPath, directory));
        if (Classes.Kit != settings.Version)
            throw new InvalidDataException($"FM effect classes target {Classes.Kit}, not {settings.Version}.");
        KitProfiles = LoadKitProfiles(kitDirectory);
        KitHeavyFrom = LoadKitHeavyFrom(kitDirectory);
        RuneWeights = LoadRuneWeights(kitDirectory);
        CheckProfiles(settings);
    }

    public void CheckProfiles(Settings candidate)
    {
        var customs = (candidate.CustomProfiles ?? Array.Empty<CustomProfile>()).Select(c => c.Name).ToHashSet();
        var clash = customs.Where(KitProfiles.ContainsKey).ToArray();
        if (clash.Length > 0) throw new InvalidDataException($"Profil créé portant le nom d'un profil du kit : {string.Join(", ", clash)}.");
        var unknown = candidate.Profiles.Where(p => !KitProfiles.ContainsKey(p) && !customs.Contains(p)).ToArray();
        if (unknown.Length > 0) throw new InvalidDataException($"FM profiles unknown to the kit: {string.Join(',', unknown)}.");
    }

    private CustomProfile? Custom(string profile) => (settings.CustomProfiles ?? Array.Empty<CustomProfile>()).FirstOrDefault(c => c.Name == profile);

    /// <summary>Familles gardées au maximum par un profil créé (envoyées au kit avec la demande) ; null pour un profil du kit.</summary>
    public string[]? CustomFamilies(string profile) => Custom(profile)?.Kept;

    /// <summary>Version, nombre de fichiers et empreinte du manifeste du kit vérifié.</summary>
    public string KitIdentity { get; }
    public FmEffectClasses Classes { get; }
    /// <summary>Profils déclarés par le kit (config.json › profiles) : familles maintenues au maximum.</summary>
    public IReadOnlyDictionary<string, IReadOnlySet<string>> KitProfiles { get; }
    public Settings Options => settings;

    /// <summary>Poids par point des caractéristiques (poids_runes.json du kit vérifié).</summary>
    public IReadOnlyDictionary<string, decimal> RuneWeights { get; }

    private static IReadOnlyDictionary<string, decimal> LoadRuneWeights(string kit)
    {
        using var doc = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(kit, "poids_runes.json")));
        var result = new Dictionary<string, decimal>();
        foreach (var line in doc.RootElement.GetProperty("lignes").EnumerateArray())
            if (line.TryGetProperty("key", out var key) && line.TryGetProperty("poids_par_point", out var weight) && weight.TryGetDecimal(out decimal w))
                result[key.GetString()!] = w;
        return result;
    }

    /// <summary>Poids des extras d'un jet (principal et second) : montant × poids par point ; null pour un jet sans extra ou un poids inconnu.</summary>
    public decimal? ExtraWeight(Result result)
    {
        if (result.Mode is not ("Over" or "Exo") || result.Stat == null || result.Bonus is not > 0 || !RuneWeights.TryGetValue(result.Stat, out var w)) return null;
        decimal total = result.Bonus.Value * w;
        if (result.Secondary is { } s && RuneWeights.TryGetValue(s.Stat, out var w2)) total += s.Bonus * w2;
        return total;
    }

    /// <summary>Seuils « à 100 de poids » des tolérances du kit (config.json › tolerances, V0.9.30 et suivants) ; vide pour un kit plus ancien.</summary>
    public IReadOnlyDictionary<string, int> KitHeavyFrom { get; }

    /// <summary>Règles à transmettre au kit pour chaque demande ; null sans réglage ou pour un kit sans tolérances réglables.</summary>
    public Dictionary<string, object>? KitRules() => KitHeavyFrom.Count == 0 ? null : settings.Rules.ToKit(KitHeavyFrom);

    private static IReadOnlyDictionary<string, int> LoadKitHeavyFrom(string kit)
    {
        using var config = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(kit, "config.json")));
        if (!config.RootElement.TryGetProperty("tolerances", out var table) || table.ValueKind != JsonValueKind.Object) return new Dictionary<string, int>();
        return table.EnumerateObject().Where(t => t.Value.TryGetProperty("heavy_from", out _)).ToDictionary(t => t.Name, t => t.Value.GetProperty("heavy_from").GetInt32());
    }

    private static IReadOnlyDictionary<string, IReadOnlySet<string>> LoadKitProfiles(string kit)
    {
        using var config = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(kit, "config.json")));
        if (!config.RootElement.TryGetProperty("profiles", out var profiles) || profiles.ValueKind != JsonValueKind.Object)
            return new Dictionary<string, IReadOnlySet<string>> { ["Standard"] = new HashSet<string>() };
        return profiles.EnumerateObject().ToDictionary(p => p.Name, p => (IReadOnlySet<string>)p.Value.EnumerateArray().Select(x => x.GetString()!).ToHashSet());
    }

    /// <summary>
    /// Le kit doit être une copie extraite et intacte : chaque fichier de MANIFEST.json est contrôlé
    /// et la version du manifeste doit correspondre à la version attendue par la configuration.
    /// </summary>
    public static string VerifyKit(string kitDirectory, string expectedVersion)
    {
        string manifestPath = Path.Combine(kitDirectory, "MANIFEST.json");
        if (!File.Exists(manifestPath))
            throw new InvalidDataException("FM kit has no MANIFEST.json: use an extracted reference kit, not a working copy.");
        byte[] manifestBytes = File.ReadAllBytes(manifestPath);
        using var manifest = JsonDocument.Parse(manifestBytes);
        if (!manifest.RootElement.TryGetProperty("version", out var version) || version.ValueKind != JsonValueKind.String ||
            !manifest.RootElement.TryGetProperty("fichiers", out var files) || files.ValueKind != JsonValueKind.Object)
            throw new InvalidDataException("Invalid FM kit manifest.");
        if ("dynamiceconomy-fm-v" + version.GetString() != expectedVersion)
            throw new InvalidDataException($"FM kit version {version.GetString()} differs from configured {expectedVersion}.");
        string root = Path.GetFullPath(kitDirectory);
        int count = 0;
        foreach (var file in files.EnumerateObject())
        {
            string path = Path.GetFullPath(Path.Combine(root, file.Name));
            if (!path.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) || !File.Exists(path))
                throw new InvalidDataException($"FM kit file missing: {file.Name}.");
            using var stream = File.OpenRead(path);
            string hash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(stream));
            if (!string.Equals(hash, file.Value.GetString(), StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException($"FM kit file altered: {file.Name}.");
            count++;
        }
        foreach (string required in new[] { "dynamiceconomy_fm.py", "config.json", "poids_runes.json" })
            if (!files.TryGetProperty(required, out _)) throw new InvalidDataException($"FM kit manifest omits {required}.");
        string digest = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(manifestBytes))[..16];
        return $"{expectedVersion} files={count} manifest={digest}";
    }

    public static Request CreateRequest(SimulatorTemplate template, int seed, FmEffectClasses classes)
    {
        var lines = EligibleLines(template, classes).ToArray();
        var stats = lines.Select(line =>
        {
            if (!classes.Effects.TryGetValue(line.EffectId, out var rule))
                throw new InvalidDataException($"GID {template.Gid}: unsupported FM effect {line.EffectId}.");
            return new Stat(rule.Key, line.Min, line.Max, rule.Category, rule.Family);
        }).ToArray();
        // Le kit refuse une fiche vide (objets à effets de sorts seuls, par exemple) : jets craft seulement.
        if (stats.Length == 0)
            throw new InvalidDataException($"GID {template.Gid}: no FM line (spell or technical effects only).");
        // Unicité exigée sur les seules lignes FM : les dégâts d'arme dupliqués restent ceux du jet natif.
        if (stats.Any(s => s.Low < 1) || stats.Select(s => s.Key).Distinct().Count() != stats.Length ||
            lines.Any(l => template.Lines.Count(t => t.Line.EffectId == l.EffectId) != 1))
            throw new InvalidDataException($"GID {template.Gid}: ambiguous FM lines.");
        // R = 0 (seulement PA, PM, PO ou invocations, comme le Gelano) : Q est indéfini et le mode Normal n'a pas de sens,
        // mais le kit produit l'exo (et l'over d'une ligne existante) ; la fiche reste donc forgeable.
        string key = template.Gid.ToString(CultureInfo.InvariantCulture);
        return new(template.Gid, seed, new(key, key, template.Level, stats));
    }

    /// <summary>Profils configurés applicables à une fiche : Standard, ou une ligne sacrifiable de la famille du profil.</summary>
    public string[] ApplicableProfiles(Item item) => settings.Profiles.Where(p => Custom(p) is { } custom
        ? item.Stats.Any(s => s.Category == "sacrifice" && s.Family == custom.Detection)
        : KitProfiles.TryGetValue(p, out var families) && (families.Count == 0 || item.Stats.Any(s => s.Category == "sacrifice" && families.Contains(s.Family)))).ToArray();

    /// <summary>
    /// Points manquants du socle : somme, sur les lignes FM, des points sous le maximum naturel (une ligne en over compte 0).
    /// Null si aucune ligne n'est variable (Gelano) : la perfection n'y a pas de sens.
    /// </summary>
    public static int? MissingPoints(Item item, Result result)
    {
        if (result.Stats == null || item.Stats.All(s => s.Low == s.High)) return null;
        return item.Stats.Sum(s => result.Stats.TryGetValue(s.Key, out int value) ? Math.Max(0, s.High - value) : s.High);
    }

    /// <summary>Malus ramenés au bas de leur plage (moindre pénalité), hors poids et hors Q.</summary>
    public static Dictionary<int,int> MinimizedMaluses(SimulatorTemplate template) => template.Lines
        .Where(l => l.Malus && l.ScalarWeighted && template.Lines.Count(t => t.Line.EffectId == l.Line.EffectId) == 1)
        .ToDictionary(l => l.Line.EffectId, l => Math.Min(l.Line.Min, l.Line.Max));

    public static Dictionary<int,int> Validate(SimulatorTemplate template, Result result, FmEffectClasses classes)
    {
        var forged = ValidateForged(template, result, classes);
        if (forged.OverEffects.Count != 0 || forged.AddedEffects.Count != 0) throw new InvalidDataException("Invalid Normal jet returned by FM simulator.");
        return forged.Values;
    }

    /// <summary>Contrôle la réponse du kit contre les bornes natives et la traduit en effets Jondo.</summary>
    public static Forged ValidateForged(SimulatorTemplate template, Result result, FmEffectClasses classes)
    {
        var lines = EligibleLines(template, classes).ToArray();
        if (result.Mode is not ("Normal" or "Over" or "Exo") || result.Stats == null || result.Quality is < 0 or > 1)
            throw new InvalidDataException("Invalid jet returned by FM simulator.");
        bool extra = result.Mode != "Normal";
        if (extra && (string.IsNullOrEmpty(result.Stat) || result.Bonus is not > 0))
            throw new InvalidDataException("Over/Exo jet without target or bonus.");
        var second = result.Secondary;
        if (second != null && (result.Mode != "Exo" || second.Mode is not ("Over" or "Exo") || second.Bonus <= 0 || second.Stat == result.Stat))
            throw new InvalidDataException("Invalid secondary extra returned by FM simulator.");
        int expected = lines.Length + (result.Mode == "Exo" ? 1 : 0) + (second?.Mode == "Exo" ? 1 : 0);
        if (result.Stats.Count != expected) throw new InvalidDataException("FM simulator returned an unexpected set of lines.");
        var values = new Dictionary<int,int>();
        var overs = new HashSet<int>();
        foreach (var line in lines)
        {
            if (!classes.Effects.TryGetValue(line.EffectId, out var rule) || !result.Stats.TryGetValue(rule.Key, out int value) || value <= 0)
                throw new InvalidDataException($"Simulator value missing for effect {line.EffectId}.");
            bool over = result.Mode == "Over" && rule.Key == result.Stat;
            // Second extra en over (exo critique) : compté depuis le maximum naturel, montant exact.
            bool secondOver = second is { Mode: "Over" } && rule.Key == second.Stat;
            if (over ? value <= line.Max || value > line.Max + result.Bonus : secondOver ? value != line.Max + second!.Bonus : value > line.Max)
                throw new InvalidDataException($"Simulator value outside bounds for effect {line.EffectId}.");
            if (over || secondOver) overs.Add(line.EffectId);
            values.Add(line.EffectId, value);
        }
        if ((result.Mode == "Over" || second is { Mode: "Over" }) && overs.Count != 1) throw new InvalidDataException("Over target is not a natural FM line.");
        var added = new Dictionary<int,int>();
        void Add(string stat, decimal bonus)
        {
            var effect = classes.Effects.Values.SingleOrDefault(e => e.Key == stat)
                ?? throw new InvalidDataException($"Exo target {stat} has no Jondo effect.");
            if (template.Lines.Any(l => l.Line.EffectId == effect.Id) || added.ContainsKey(effect.Id) || !result.Stats.TryGetValue(effect.Key, out int value) || value <= 0 || value != bonus)
                throw new InvalidDataException("Exo line invalid or already present.");
            added.Add(effect.Id, value);
        }
        if (result.Mode == "Exo") Add(result.Stat!, result.Bonus!.Value);
        if (second is { Mode: "Exo" }) Add(second.Stat, second.Bonus);
        return new(values, overs, added);
    }

    /// <summary>Lignes FM d'une fiche au maximum naturel (jets parfaits).</summary>
    public static Dictionary<int,int> PerfectValues(SimulatorTemplate template, FmEffectClasses classes) =>
        EligibleLines(template, classes).Where(l => template.Lines.Count(t => t.Line.EffectId == l.EffectId) == 1).ToDictionary(l => l.EffectId, l => Math.Max(l.Min, l.Max));

    private static IEnumerable<NativeTemplateLine> EligibleLines(SimulatorTemplate template, FmEffectClasses classes) => template.Lines
        .Where(line => line.ScalarWeighted && !line.Malus && !classes.TechnicalEffects.Contains(line.Line.EffectId)).Select(line => line.Line);

    public async Task<Result[]> GenerateAsync(Request[] requests, CancellationToken cancel = default)
    {
        if (native != null)
        {
            using var nativeTimeout = CancellationTokenSource.CreateLinkedTokenSource(cancel);
            nativeTimeout.CancelAfter(TimeSpan.FromSeconds(settings.TimeoutSeconds));
            try { return await Task.Run(() => GenerateNative(native, requests, nativeTimeout.Token), nativeTimeout.Token); }
            catch (OperationCanceledException) when (!cancel.IsCancellationRequested)
            { throw new TimeoutException("FM simulator timed out."); }
        }
        var info = new ProcessStartInfo(pythonPath)
        {
            UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = kitDirectory,
            RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
            StandardInputEncoding = new UTF8Encoding(false), StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8
        };
        info.ArgumentList.Add(bridgePath);
        info.ArgumentList.Add(kitDirectory);
        using var process = Process.Start(info) ?? throw new IOException("Could not launch the FM simulator.");
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        timeout.CancelAfter(TimeSpan.FromSeconds(settings.TimeoutSeconds));
        try
        {
            var output = process.StandardOutput.ReadToEndAsync(timeout.Token);
            var errors = process.StandardError.ReadToEndAsync(timeout.Token);
            await process.StandardInput.WriteAsync(JsonSerializer.Serialize(requests, Json).AsMemory(), timeout.Token);
            process.StandardInput.Close();
            await process.WaitForExitAsync(timeout.Token);
            var stderr = await errors;
            if (process.ExitCode != 0)
                throw new InvalidDataException($"FM simulator exited with code {process.ExitCode}: {stderr.Trim()}");
            var response = JsonSerializer.Deserialize<Response>(await output, Json);
            if (response == null || response.Version != settings.Version || response.Results == null ||
                !response.Results.Select(x => (x.Gid, x.Seed)).SequenceEqual(requests.Select(x => (x.Gid, x.Seed))))
                throw new InvalidDataException("FM simulator version or response identity mismatch.");
            return response.Results;
        }
        catch (OperationCanceledException) when (timeout.IsCancellationRequested && !cancel.IsCancellationRequested)
        {
            throw new TimeoutException("FM simulator timed out.");
        }
        finally
        {
            if (!process.HasExited) process.Kill(entireProcessTree: true);
        }
    }

    private static Result[] GenerateNative(NaturalSimulator simulator, Request[] requests, CancellationToken cancel)
    {
        var result = new Result[requests.Length];
        for (int i = 0; i < requests.Length; i++)
        {
            cancel.ThrowIfCancellationRequested();
            var request = requests[i];
            var item = new NaturalSimulator.Item(request.Item.Key, request.Item.Level, request.Item.Stats.Select(line =>
                new NaturalSimulator.Stat(line.Key, line.Low, line.High, line.Category, line.Family)).ToArray());
            NaturalSimulator.Rules? rules = null;
            if (request.Rules is { } configured)
            {
                var tolerances = configured.GetValueOrDefault("tolerances") as Dictionary<string, object>;
                rules = new(configured.GetValueOrDefault("ranking") as string[], tolerances?.ToDictionary(entry => entry.Key, entry =>
                {
                    var tolerance = (Dictionary<string, int>)entry.Value;
                    return new NaturalSimulator.Tolerance(tolerance["base"], tolerance["heavy"], tolerance["heavy_from"]);
                }), configured.GetValueOrDefault("last_ranks_floor") as double?);
            }
            var jet = simulator.Generate(item, request.Seed, request.Profile, request.Families, rules, cancel,
                request.Mode, request.Stat, request.Second, request.Tuning);
            result[i] = new(request.Gid, request.Seed, jet.Stats?.ToDictionary(), (decimal?)jet.Quality,
                jet.Stats == null ? null : request.Mode, jet.Error, jet.Stat, jet.Bonus, request.Profile,
                jet.Secondary is { } extra ? new Extra(extra.Stat, extra.Mode, extra.Bonus) : null);
        }
        return result;
    }
}
