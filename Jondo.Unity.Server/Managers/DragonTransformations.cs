using System.Collections.Generic;
using System.Linq;
using Jondo.Unity.Server.Handlers;

namespace Jondo.Unity.Server.Managers;

/// <summary>The anniversary potions change the character on the map until the next fight.</summary>
internal static class DragonTransformations
{
    // The corresponding appearance pets are in a different order from the potions.
    private static int Pet(int alteration) => alteration switch
    {
        847 => 20662, // Rafal
        848 => 20663, // Brial
        849 => 20666, // Mikhal
        850 => 20667, // Kourial
        851 => 20664, // Dakal
        852 => 20665, // Salar
        _ => 0
    };

    internal static bool IsPotion(int item, IReadOnlyList<DatabaseManager.ItemEffectData> effects)
        => item is >= 32515 and <= 32520 && effects.Count == 2
            && effects.Any(e => e.EffectId == BonusItemHandler.GainAlteration && e.DiceNum == 847 + item - 32515)
            && effects.Any(e => e.EffectId == 949 && e.Value == 1);

    internal static int Current(long character)
        => Alterations.Of(character).LastOrDefault(a => Pet(a.Id) != 0)?.Id ?? 0;

    // 3.6.10.11 has the 149 effect, but no longer supplies the look for
    // appearances 3036–3041. Reuse the corresponding pet's bones in that case.
    internal static string? Look(int alteration)
    {
        int pet = Pet(alteration);
        if (pet == 0) return null;
        var definition = AlterationCatalogue.Of(alteration);
        if (definition == null) return null;
        long appearance = definition.Effects.FirstOrDefault(e => e.Effect == SlotLooks.ChangesAppearance).Value;
        if (appearance <= 0) return null;
        if (Cosmetics.LookOfAppearance((int)appearance) is { } measured) return measured;
        return Cosmetics.PetOf(pet) is { Bones: > 0 } model ? $"{{{model.Bones}}}" : null;
    }
}
