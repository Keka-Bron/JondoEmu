namespace Jondo.Unity.ServerMods;

/// <summary>Optionally changes the effects of an item made by a recipe before delivery. Null leaves the effects alone.</summary>
public interface IItemCraftEffects
{
    string? CraftedEffects(int itemId, int itemType, string effects);
}
