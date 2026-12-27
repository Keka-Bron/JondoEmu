namespace Jondo.Unity.Server.Dofus2;

/// <summary>
/// The random loot of the operator's settings: besides what is its own, a beaten monster can leave a handful of things
/// of about its level, equipment now and then and what is eaten, drunk or read the rest of the time.
/// </summary>
internal static class Dofus2RandomLoot
{
    private const int Fewest = 2, Most = 5, Window = 10, EquipmentPercent = 30;

    private static IReadOnlyDictionary<int, Dofus2ItemTemplate>? _of;
    private static (List<Dofus2ItemTemplate> Worn, List<Dofus2ItemTemplate> Used) _pools = ([], []);

    /// <summary>Only what has a price: the client's data keep things of the staff and of tests too.</summary>
    private static (List<Dofus2ItemTemplate> Worn, List<Dofus2ItemTemplate> Used) Pools(IReadOnlyDictionary<int, Dofus2ItemTemplate> items)
    {
        if (ReferenceEquals(_of, items)) return _pools;
        var sold = items.Values.Where(i => i.Price > 0 && i.Level > 0).ToList();
        var pools = (sold.Where(i => Dofus2Items.SlotsFor(i.Id).Length > 0 && i.Effects.Any(e => Dofus2Stats.IsCharacteristic(e.EffectId))).ToList(),
                     sold.Where(i => i.Usable && Dofus2Items.SlotsFor(i.Id).Length == 0).ToList());
        (_pools, _of) = (pools, items);
        return pools;
    }

    /// <summary>Puts in a character's loot what the monsters it has beaten leave by luck.</summary>
    public static void Add(Dictionary<int, int> loot, IEnumerable<int> monsterLevels, double chancePercent, Random dice)
    {
        var (worn, used) = Pools(Dofus2Items.ById);
        foreach (int level in monsterLevels)
        {
            if (dice.NextDouble() * 100 >= chancePercent) continue;
            for (int n = dice.Next(Fewest, Most + 1); n > 0; n--)
            {
                var pool = dice.Next(100) < EquipmentPercent ? worn : used;
                var fits = pool.Where(i => Math.Abs(i.Level - level) <= Window).ToList();
                if (fits.Count == 0) continue;
                int gid = fits[dice.Next(fits.Count)].Id;
                loot[gid] = loot.GetValueOrDefault(gid) + 1;
            }
        }
    }
}
