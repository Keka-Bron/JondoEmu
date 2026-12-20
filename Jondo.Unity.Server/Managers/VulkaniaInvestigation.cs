namespace Jondo.Unity.Server.Managers;

/// <summary>Régisse's analyser identifies one suspect. The alibi points at a different interview.</summary>
internal static class VulkaniaInvestigation
{
    // DPLN, Une enquête alambiquée - Résolution. IDs follow the five ADC replies,
    // with an intentional gap in the client's item catalogue before Seb Hultur.
    private static readonly (int Result, int Interview)[] Routes =
    [
        (12534, 4815), // Liselle -> Seb
        (12535, 4811), // Otto -> Liselle
        (12536, 4814), // Stok -> Stak
        (12537, 4813), // Stak -> Stok
        (12539, 4812)  // Seb -> Otto
    ];

    internal static int Interview(Func<int, int> carried)
    {
        int selected = 0;
        foreach (var route in Routes)
        {
            if (carried(route.Result) <= 0) continue;
            if (selected != 0) return 0;
            selected = route.Interview;
        }
        return selected;
    }

    internal static IReadOnlyList<(int Item, int Count)> Analysis(int seed, Func<int, int> carried)
    {
        // A retry after the inventory write must not supply a second answer.
        if (Routes.Any(r => carried(r.Result) > 0)) return [];
        return [(Routes[(int)((uint)seed % Routes.Length)].Result, 1)];
    }
}
