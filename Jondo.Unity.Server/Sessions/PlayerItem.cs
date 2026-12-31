using System.Collections.Generic;

namespace Jondo.Unity.Server;

/// <summary>One item in a character's inventory snapshot.</summary>
public class PlayerItem
{
    public long Uid { get; set; }
    public int ItemId { get; set; }
    public int Quantity { get; set; }
    public int Position { get; set; }
    public Dictionary<int, int> Effects { get; set; } = new();

    /// <summary>
    /// The stored effects, [[effect, value, die, side], ...]. Preserve these on save:
    /// <see cref="Effects"/> alone loses the dice, including weapon damage rolls.
    /// </summary>
    public string RawEffects { get; set; } = "";
}
