using Jondo.Unity.Server.Managers;

namespace Jondo.Unity.Server.Dofus2;

/// <summary>
/// What an item gives back in the crusher, as players measured it in 2011, before the 2.27 changed it (the 3.6 has
/// Managers/Breaking.cs): each line gives up to two thirds of its value, a tenth more or less, in runes of its own.
/// </summary>
internal static class Dofus2Crusher
{
    private const double MostGiven = 2.0 / 3, Swing = 0.1;

    /// <summary>The weights the rates were measured with, where they are not the ones of smithmagic.</summary>
    private static readonly Dictionary<int, double> Weights = new()
    {
        [111] = 100, [128] = 90, [117] = 51, [115] = 30, [182] = 30, [112] = 20, [178] = 20,
        [414] = 10, [416] = 10, [420] = 10, [422] = 5, [424] = 5, [426] = 5, [428] = 5, [430] = 5, [124] = 3, [176] = 3,
    };

    private static double WeightOf(int effect) => Weights.TryGetValue(effect, out double weight) ? weight : Forgemagic.WeightOf(effect);

    /// <summary>How much of each point of a line comes back.</summary>
    internal static double RateOf(int itemLevel, int effect, int value)
    {
        double weight = WeightOf(effect);
        if (weight <= 0) return 0;
        double first = Math.Min(MostGiven, 0.015 * itemLevel * itemLevel / Math.Pow(weight, 1.25));
        return Math.Min(MostGiven, first + (value - 1) / weight * (MostGiven - first));
    }

    /// <summary>The runes of an item: template and how many.</summary>
    internal static Dictionary<int, int> Crush(int itemLevel, IEnumerable<(int Effect, int Value)> lines, Random dice)
    {
        var runes = new Dictionary<int, int>();
        foreach (var (effect, value) in lines)
        {
            if (value <= 0 || Forgemagic.InfoOf(effect) is { IsMalus: true } or { IsWeaponDamage: true }) continue;
            var sizes = SizesOf(effect);
            if (sizes.Count == 0) continue;
            double points = value * RateOf(itemLevel, effect, value) * (1 - Swing + 2 * Swing * dice.NextDouble());
            foreach (var (gid, count) in Split(points, sizes, dice))
                if (count > 0) runes[gid] = runes.GetValueOrDefault(gid) + count;
        }
        return runes;
    }

    /// <summary>A big rune never comes alone: two small ones with each Pa, and two such lots with each Ra.</summary>
    private static IEnumerable<(int Gid, int Count)> Split(double points, List<Forgemagic.Rune> sizes, Random dice)
    {
        var counts = new int[sizes.Count];
        for (int size = sizes.Count - 1; size > 0; size--)
        {
            int lot = Enumerable.Range(0, size + 1).Sum(i => sizes[i].Points << (size - i));
            int lots = (int)(points / lot);
            points -= lots * lot;
            for (int i = 0; i <= size; i++) counts[i] += lots << (size - i);
        }
        double small = points / sizes[0].Points;
        counts[0] += (int)small + (dice.NextDouble() < small - (int)small ? 1 : 0);
        return sizes.Select((rune, i) => (rune.Gid, counts[i]));
    }

    /// <summary>The runes of a characteristic, from the small one to the Ra.</summary>
    private static List<Forgemagic.Rune> SizesOf(int effect) => Dofus2Items.All
        .Where(t => t.TypeId == Forgemagic.RuneType).Select(Dofus2Jobs.RuneOf)
        .OfType<Forgemagic.Rune>().Where(r => r.Effect == effect).OrderBy(r => r.Points).ToList();
}
