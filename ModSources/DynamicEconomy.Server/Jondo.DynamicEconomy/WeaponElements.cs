namespace Jondo.DynamicEconomy;

/// <summary>
/// Changement d'élément des armes du marché (décision du responsable FM, 1er décembre 2026) : les dommages Neutre d'une arme sont
/// mis en vente dans chaque élément que portent ses caractéristiques, au moins une version par élément et par profil. Force laisse
/// Neutre, Intelligence donne Feu, Chance Eau, Agilité Air, Puissance les quatre. Toujours actif, sans réglage.
/// </summary>
public static class WeaponElements
{
    public const int Neutral = 100, Water = 96, Air = 98, Fire = 99;

    /// <summary>
    /// Rendement de la potion de forgemagie la plus forte : les potions du jeu (type 26, effet 700 « Cambia el elemento de ataque »)
    /// gardent 50 % ou 85 % des dommages (lu dans world.db le 1er décembre 2026). « Au maximum » : 85 %.
    /// </summary>
    public const int PotionPercent = 85;

    /// <summary>Éléments d'une arme, d'après les clés du kit de ses lignes FM ; Neutre seul si aucune ne donne d'élément.</summary>
    public static int[] Of(IEnumerable<string> statKeys)
    {
        var keys = statKeys.ToHashSet();
        var elements = new List<int>();
        void Add(int e) { if (!elements.Contains(e)) elements.Add(e); }
        if (keys.Contains("force")) Add(Neutral);
        if (keys.Contains("intel")) Add(Fire);
        if (keys.Contains("chance")) Add(Water);
        if (keys.Contains("agi")) Add(Air);
        if (keys.Contains("puissance")) { Add(Neutral); Add(Fire); Add(Water); Add(Air); }
        if (elements.Count == 0) Add(Neutral);
        return elements.Order().Reverse().ToArray();
    }

    public static string Name(int element) => element switch { Fire => "Feu", Water => "Eau", Air => "Air", _ => "Neutre" };
}
