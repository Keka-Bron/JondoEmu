using System.Collections.Generic;

namespace Jondo.Unity.Server;

/// <summary>Slot and characteristic bonuses cached for one equipped item.</summary>
public class EquippedItemInfo
{
    public int Slot { get; set; }
    public Dictionary<int, int> Stats { get; } = new();
}
