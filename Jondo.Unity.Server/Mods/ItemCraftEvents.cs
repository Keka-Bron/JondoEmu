using Jondo.Unity.Server.Managers;
using Jondo.Unity.ServerMods;

namespace Jondo.Unity.Server.Mods;

internal static class ItemCraftEvents
{
    internal static IReadOnlyList<Equipment.ItemEffect> Effects(int itemId, int itemType, IReadOnlyList<Equipment.ItemEffect> original)
    {
        var hooks = ServerModHooks.All<IItemCraftEffects>();
        if (hooks.Count == 0) return original;
        string effects = Forgemagic.Serialize(original);
        bool changed = false;
        foreach (var hook in hooks)
        {
            try
            {
                if (hook.CraftedEffects(itemId, itemType, effects) is not { } replacement) continue;
                effects = replacement;
                changed = true;
            }
            catch (Exception ex) { Console.WriteLine($"[Server mods] A craft effects hook failed: {ex.Message}"); }
        }
        return changed ? Equipment.ParseEffects(effects) : original;
    }
}
