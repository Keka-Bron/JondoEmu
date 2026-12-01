namespace Jondo.Unity.ServerMods;

/// <summary>Changes how a stored effect is shown to a player, without changing the item or its statistics.</summary>
public interface IItemEffectPresentation
{
    /// <summary>Returns null for the native presentation, or uses action zero to hide the original effect.</summary>
    ItemEffectPresentation? Present(int action, long value, string? text, string language);
}

public sealed record ItemEffectPresentation(int Action, string? Text = null, bool First = false);
