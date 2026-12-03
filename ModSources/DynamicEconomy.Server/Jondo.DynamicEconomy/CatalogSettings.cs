namespace Jondo.DynamicEconomy;

/// <summary>
/// Réglages des autres HDV (section « catalog » de config.json) : paramètres par HDV (paliers de prix, exemplaires, plafond)
/// et règles par catégorie d'objets (tailles de lot, source et plafond du prix, objets sans prix moyen). Première règle applicable retenue.
/// </summary>
public sealed class CatalogSettings
{
    public Dictionary<int, HouseSettings> Houses { get; set; } = new();
    public List<Rule> Rules { get; set; } = new();
    /// <summary>
    /// Prix par groupe (cosmetics, pets, mounts, montiliers) : plafond sur le prix de référence, ou prix unique pour tous les objets
    /// du groupe ; montant 0 = prix de référence. Appliqué après les règles.
    /// </summary>
    public Dictionary<string, GroupPrice> Prices { get; set; } = new();
    /// <summary>
    /// Niveaux mis en vente par groupe (pets, mounts) : « min » (objet neuf), « max » (niveau le plus haut) ou un nombre.
    /// Une annonce par niveau. Absent ou vide : l'objet tel que le modèle le donne.
    /// </summary>
    public Dictionary<string, string[]> Levels { get; set; } = new();
    /// <summary>Hôtels à lots que le mod garnit (case « Vente ») ; absent = tous. Un hôtel retiré voit ses annonces retirées. L'HDV des équipements suit equipmentFamilies.enabled.</summary>
    public int[]? Sell { get; set; }
    public bool Sells(int house) => house == 1262 || Sell == null || Sell.Contains(house);

    /// <summary>Niveaux visés pour un objet, ou null si son groupe n'en a pas.</summary>
    public string[]? LevelKeys(int house, int type)
        => GroupOf(house, type) is "pets" or "mounts" && Levels.TryGetValue(GroupOf(house, type)!, out var keys) && keys is { Length: > 0 } ? keys : null;

    /// <summary>Niveau concret d'une clé dans la plage de l'objet.</summary>
    public static int ResolveLevel(string key, int min, int max) => key switch
    {
        "min" => min,
        "max" => max,
        _ => Math.Clamp(int.Parse(key, System.Globalization.CultureInfo.InvariantCulture), min, max),
    };

    public sealed class GroupPrice
    {
        /// <summary>« cap » : plafond sur le prix de référence ; « fixed » : prix unique pour tout le groupe.</summary>
        public string Mode { get; set; } = "cap";
        /// <summary>Montant en kamas par objet ; 0 = prix de référence.</summary>
        public long Amount { get; set; }
        /// <summary>Montant par niveau (clés de <see cref="Levels"/>) ; absent ou 0 : <see cref="Amount"/>.</summary>
        public Dictionary<string, long> Levels { get; set; } = new();
        public long AmountFor(string? level) => level != null && Levels.TryGetValue(level, out long a) && a > 0 ? a : Amount;
        /// <summary>Prix d'un objet de ce groupe à partir de son prix de référence : prix unique, ou plafond ; 0 : référence.</summary>
        public decimal Apply(decimal reference, string? level)
        {
            long amount = AmountFor(level);
            if (amount <= 0) return reference;
            return Mode == "fixed" ? amount : Math.Min(reference, amount);
        }
        /// <summary>Vrai si le groupe vend aussi les objets sans prix de référence (prix unique fixé).</summary>
        public bool SellsUnpriced => Mode == "fixed" && (Amount > 0 || Levels.Values.Any(a => a > 0));
    }

    /// <summary>Groupes de prix : cosmétiques (HDV 1267), familiers (18), montures (331 à 333), montiliers (121).</summary>
    public static string? GroupOf(int house, int type) => house == 1267 ? "cosmetics" : type switch
    {
        18 => "pets", 121 => "montiliers", 331 or 332 or 333 => "mounts", _ => null,
    };

    /// <summary>Prix du groupe de l'objet, s'il en a un.</summary>
    public GroupPrice? PriceFor(int house, int type)
        => GroupOf(house, type) is { } group && Prices.TryGetValue(group, out var price) ? price : null;

    public sealed class HouseSettings
    {
        public string Name { get; set; } = "";
        /// <summary>
        /// Paliers de prix maintenus en même temps pour chaque objet et taille de lot : palier k = prix de base × (1 + k × tierStepPercent %).
        /// Prix fixes : un lot acheté est remis aussitôt à son palier. 1 = un seul prix.
        /// </summary>
        public int Tiers { get; set; } = 1;
        public decimal TierStepPercent { get; set; } = 10;
        /// <summary>Annonces identiques maintenues par palier.</summary>
        public int CopiesPerTier { get; set; } = 2;
        /// <summary>Plafond d'annonces du plugin dans cet HDV ; 0 = catalogMaxListingsPerHouse.</summary>
        public int MaxListings { get; set; }
    }

    public sealed class Rule
    {
        public string Name { get; set; } = "";
        /// <summary>Filtres : chaque liste non vide doit contenir l'objet (HDV, type d'objet, GID).</summary>
        public int[] Houses { get; set; } = Array.Empty<int>();
        public int[] ItemTypes { get; set; } = Array.Empty<int>();
        public int[] Gids { get; set; } = Array.Empty<int>();
        /// <summary>Tailles de lot permises (vide = tailles natives de l'HDV).</summary>
        public int[] Lots { get; set; } = Array.Empty<int>();
        /// <summary>Prix unitaire maximal ; 0 = aucun plafond propre.</summary>
        public long MaxUnitPrice { get; set; }
        /// <summary>Met aussi en vente les objets sans prix moyen (au prix unpricedPrice).</summary>
        public bool IncludeUnpriced { get; set; }
        /// <summary>Prix unitaire d'un objet sans prix moyen ; 0 = médiane des prix des objets de la même règle (plafond compris).</summary>
        public long UnpricedPrice { get; set; }
        /// <summary>
        /// Met aussi en vente les objets non échangeables ou non vendables d'après leur modèle (indicateurs 1028),
        /// pourvu que leur type soit accepté par l'HDV. Les objets liés (effet 981) restent écartés.
        /// </summary>
        public bool IncludeNonTradable { get; set; }
        /// <summary>Objets jamais mis en vente.</summary>
        public bool Exclude { get; set; }

        public bool Matches(int house, int type, int gid) =>
            (Houses.Length == 0 || Houses.Contains(house)) && (ItemTypes.Length == 0 || ItemTypes.Contains(type)) && (Gids.Length == 0 || Gids.Contains(gid));
    }

    private static readonly Dictionary<int, string> TypeNames = new()
    {
        [18] = "familier", [121] = "montilier", [331] = "dragodinde", [332] = "muldo", [333] = "volkorne", [209] = "nourriture de familier",
        [328] = "âme d'archimonstre", [327] = "âme de gardien de donjon", [83] = "pierre d'âme",
    };
    /// <summary>Nom lisible d'un type d'objet pour la page de réglages (numéro seul s'il n'est pas connu).</summary>
    public static string TypeName(int type) => TypeNames.TryGetValue(type, out var n) ? $"{type} {n}" : type.ToString(System.Globalization.CultureInfo.InvariantCulture);

    private static readonly HouseSettings Flat = new();
    public HouseSettings House(int id) => Houses.TryGetValue(id, out var h) ? h : Flat;
    public Rule? Match(int house, int type, int gid) => Rules.FirstOrDefault(r => r.Matches(house, type, gid));

    public void Validate()
    {
        foreach (var (id, h) in Houses)
            if (id is < 1261 or > 1267 || h == null || h.Tiers is < 1 or > 20 || h.TierStepPercent is <= 0 or > 100 || h.CopiesPerTier is < 1 or > 20 || h.MaxListings is < 0 or > 200000)
                throw new InvalidDataException($"catalog.houses.{id} invalide (tiers 1..20, tierStepPercent ]0..100], copiesPerTier 1..20, maxListings 0..200000).");
        foreach (var (group, price) in Prices)
        {
            if (group is not ("cosmetics" or "pets" or "mounts" or "montiliers"))
                throw new InvalidDataException($"Prix : groupe inconnu « {group} » (cosmetics, pets, mounts, montiliers).");
            if (price == null || price.Mode is not ("cap" or "fixed"))
                throw new InvalidDataException($"Prix « {group} » : le mode doit être plafond (cap) ou prix unique (fixed).");
            if (price.Amount is < 0 or > 1_000_000_000 || price.Levels == null || price.Levels.Values.Any(a => a is < 0 or > 1_000_000_000))
                throw new InvalidDataException($"Prix « {group} » : chaque montant doit être compris entre 0 et 1 000 000 000 kamas.");
        }
        foreach (var (group, keys) in Levels)
        {
            if (group is not ("pets" or "mounts"))
                throw new InvalidDataException($"Niveaux : groupe inconnu « {group} » (pets, mounts).");
            if (keys == null || keys.Any(k => k is not ("min" or "max") && !(int.TryParse(k, out int n) && n is >= 0 and <= 200)))
                throw new InvalidDataException($"Niveaux « {group} » : « min », « max » ou un niveau de 0 à 200.");
        }
        foreach (var r in Rules)
        {
            if (r == null || r.Houses == null || r.ItemTypes == null || r.Gids == null || r.Lots == null)
                throw new InvalidDataException("catalog.rules : règle incomplète.");
            if (r.MaxUnitPrice < 0 || r.UnpricedPrice < 0 || r.Lots.Any(q => q is not (1 or 10 or 100 or 1000)))
                throw new InvalidDataException($"catalog.rules « {r.Name} » : prix négatif ou taille de lot autre que 1, 10, 100, 1000.");
        }
    }

    /// <summary>Réglages par défaut (« à réfléchir » pour les valeurs que le porteur du projet n'a pas fixées).</summary>
    public static CatalogSettings Default() => new()
    {
        Houses = new()
        {
            [1261] = new() { Name = "Ressources", Tiers = 1, CopiesPerTier = 5, MaxListings = 45000 },
            [1263] = new() { Name = "Consommables", Tiers = 1, CopiesPerTier = 5, MaxListings = 20000 },
            [1264] = new() { Name = "Runes", Tiers = 1, CopiesPerTier = 5, MaxListings = 5000 },
            [1265] = new() { Name = "Créatures", Tiers = 1, CopiesPerTier = 2 },
            [1266] = new() { Name = "Âmes", Tiers = 1, CopiesPerTier = 2 },
            [1267] = new() { Name = "Cosmétiques", Tiers = 1, CopiesPerTier = 2 },
        },
        Rules = new()
        {
            new() { Name = "Familiers", ItemTypes = new[] { 18 }, Lots = new[] { 1 }, IncludeUnpriced = true },
            new() { Name = "Montiliers", ItemTypes = new[] { 121 }, Lots = new[] { 1 } },
            new() { Name = "Dragodindes, Muldos, Volkornes", ItemTypes = new[] { 331, 332, 333 }, Lots = new[] { 1 } },
            new() { Name = "Âmes d'archimonstre", ItemTypes = new[] { 328 }, Lots = new[] { 1 } },
            // Jondo ne produit pas ces objets (la capture donne des pierres pleines) et n'implémente pas leur effet 4057 ;
            // leur contenu, relu du modèle, affiche des créatures inconnues.
            new() { Name = "Âmes de gardien de donjon", ItemTypes = new[] { 327 }, Exclude = true },
            new() { Name = "Cosmétiques", Houses = new[] { 1267 }, IncludeUnpriced = true, IncludeNonTradable = true },
        },
        Prices = new()
        {
            ["cosmetics"] = new() { Mode = "cap", Amount = 1_000_000 },
            ["pets"] = new() { Mode = "cap", Levels = new() { ["min"] = 1_000_000, ["80"] = 1_000_000, ["max"] = 1_000_000 } },
            ["mounts"] = new() { Mode = "cap", Levels = new() { ["min"] = 0, ["max"] = 0 } },
            ["montiliers"] = new() { Mode = "cap", Amount = 10_000_000 },
        },
        Levels = new() { ["pets"] = new[] { "min" }, ["mounts"] = new[] { "min" } },
    };
}
