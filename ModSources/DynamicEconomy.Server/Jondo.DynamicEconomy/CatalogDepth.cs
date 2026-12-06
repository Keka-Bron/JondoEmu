namespace Jondo.DynamicEconomy;

/// <summary>
/// Exemplaires de chaque lot des hôtels à lots, fixés par le mod et non réglables : 5 pour ce qui s'achète en masse (ressources,
/// consommables, runes, créatures hors familiers, montures et montiliers), 2 pour le reste. Un lot acheté est remis aussitôt au même
/// prix : les exemplaires ne servent que de marge. Un plafond de sécurité commun borne le total des annonces.
/// </summary>
public static class CatalogDepth
{
    public const int Mass = 5;
    public const int Other = 2;

    /// <summary>Plafond de sécurité des hôtels à lots : le plan compte environ 66 000 lots (décembre 2026), marge d'environ 50 %.</summary>
    public const int SafetyCap = 100_000;

    /// <summary>Familiers (18), montiliers (121), montures (331 dragodindes, 332 muldos, 333 volkornes) : achetés à l'unité.</summary>
    private static readonly HashSet<int> Collectibles = new() { 18, 121, 331, 332, 333 };

    public static int Of(int house, int type) =>
        house is 1261 or 1263 or 1264 || (house == 1265 && !Collectibles.Contains(type)) ? Mass : Other;
}
