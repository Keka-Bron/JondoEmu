using Jondo.ModApi;

namespace Jondo.DynamicEconomy;

/// <summary>
/// Jets rares Parfait et Presque parfait (décision du responsable FM, 1er décembre 2026) : à partir du niveau 190 (seuil fixe), un
/// jet craft devient, avec la chance réglée, un jet parfait (toutes les lignes au maximum, malus au minimum) ou presque parfait (1 à 2
/// points manquants au total, comme la catégorie de prix). Le tirage dépend de la seed seule : une annonce se revérifie à tout moment.
/// </summary>
public static class RareRolls
{
    public const string Perfect = "perfect", NearPerfect = "nearPerfect";

    /// <summary>Jet rare d'un jet craft, ou null. <paramref name="forgeable"/> : la fiche a des lignes FM (sinon rien de rare).</summary>
    public static string? Draw(int seed, int level, bool forgeable, ExternalFmSimulator.Settings cfg)
    {
        if (!forgeable || cfg.PerfectRolls || cfg.Tuning is not { } tuning || level < cfg.Pricing.QualityMinLevel) return null;
        double u = Unit(seed, 1);
        if (u < (double)tuning.PerfectChance) return Perfect;
        if (u < (double)(tuning.PerfectChance + tuning.NearPerfectChance)) return NearPerfect;
        return null;
    }

    /// <summary>Valeurs des lignes FM du jet rare ; <paramref name="missing"/> : points retirés sous le maximum.</summary>
    public static Dictionary<int, int> Values(SimulatorTemplate template, FmEffectClasses classes, string rare, int seed, int maxMissing, out int missing)
    {
        var values = ExternalFmSimulator.PerfectValues(template, classes);
        missing = 0;
        if (rare != NearPerfect) return values;
        var ranges = template.Lines.Select(l => l.Line).Where(l => values.ContainsKey(l.EffectId)).ToDictionary(l => l.EffectId, l => Math.Min(l.Min, l.Max));
        int wanted = 1 + (int)(Mix((uint)seed ^ (2UL << 32)) % (ulong)Math.Max(1, maxMissing));
        for (int i = 0; i < wanted; i++)
        {
            var candidates = values.Where(v => v.Value > ranges[v.Key]).Select(v => v.Key).Order().ToArray();
            if (candidates.Length == 0) break;
            int effect = candidates[(int)(Mix((uint)seed ^ ((ulong)(3 + i) << 32)) % (ulong)candidates.Length)];
            values[effect]--;
            missing++;
        }
        return values;
    }

    /// <summary>Tirage uniforme dans [0, 1) propre à la seed et au sel, indépendant du choix de l'arme de chasse (seed % 100).</summary>
    private static double Unit(int seed, ulong salt) => (Mix((uint)seed ^ (salt << 32)) >> 11) * (1.0 / (1UL << 53));

    /// <summary>SplitMix64 : mélange stable d'une version à l'autre (une annonce garde son verdict).</summary>
    private static ulong Mix(ulong z)
    {
        z += 0x9E3779B97F4A7C15UL;
        z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
        z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
        return z ^ (z >> 31);
    }
}
