using Jondo.Dofus2.Protocol;
using Jondo.Unity.Server.Managers;

namespace Jondo.Unity.Server.Dofus2;

/// <summary>
/// The effects of an item as its owner sees them: the characteristics are numbers, the damage of a weapon a range that
/// the template gives and a potion may have turned to an element, and a signature the name of whoever left it.
/// </summary>
internal static class Dofus2ForgedEffects
{
    /// <summary>"Converts the damage": the effect of the potions, kept on the weapon as element * 1000 + percentage.</summary>
    public const int Converted = 700;

    private const int NeutralSteal = 95, NeutralDamage = 100, Heals = 108;

    /// <summary>The element of a potion (its effect's dice side) and the damage and steal effects it turns the neutral ones into.</summary>
    private static readonly Dictionary<int, (int Damage, int Steal)> Elements = new()
    {
        [53] = (96, 91), [54] = (97, 92), [55] = (99, 94), [56] = (98, 93),
    };

    public static bool IsElement(int stat) => Elements.ContainsKey(stat);

    private static bool IsDamage(int effect) => effect is >= 91 and <= NeutralDamage or Heals;

    /// <summary>What a weapon does when it hits, line by line.</summary>
    public static IEnumerable<(int Effect, int Min, int Max)> DamageOf(Dofus2Item item) =>
        (Dofus2Items.Template(item.Gid)?.Lines ?? []).Where(l => IsDamage(l.Id)).Select(l => Turn(item, l.Id, l.Num, l.Side));

    /// <summary>One line of a weapon as a potion left it: the neutral ones of a converted weapon have an element and lose a share.</summary>
    public static (int Effect, int Min, int Max) Turn(Dofus2Item item, int effect, int min, int max)
    {
        int converted = item.Effects.FirstOrDefault(e => e.EffectId == Converted).Value;
        if (effect is not (NeutralDamage or NeutralSteal) || !Elements.TryGetValue(converted / 1000, out var element)) return (effect, min, max);
        return (effect == NeutralDamage ? element.Damage : element.Steal, Share(min), Share(max));

        int Share(int damage) => damage <= 0 ? 0 : Math.Max(1, damage * (converted % 1000) / 100);
    }

    /// <summary>A mark smithmagic leaves on an item: null when the client is not told of it.</summary>
    public static ObjectEffect? Mark(int effect, int value) => effect is Forgemagic.CraftedBy or Forgemagic.ModifiedBy
        ? new ObjectEffectString { ActionId = (uint)effect, Value = Dofus2JobStore.NameOf(value) } : null;

    public static bool IsMark(int effect) => effect is Forgemagic.PoolEffect or Converted or Forgemagic.CraftedBy or Forgemagic.ModifiedBy;

    /// <summary>A weapon whose blows are neutral, so that a potion has something to turn.</summary>
    public static bool HasNeutralDamage(Dofus2Item item) =>
        Dofus2Items.Template(item.Gid)?.Effects.Any(e => e.EffectId is NeutralDamage or NeutralSteal) == true;
}
