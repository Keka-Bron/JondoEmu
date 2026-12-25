using Jondo.Dofus2.Protocol;

namespace Jondo.Unity.Server.Dofus2;

/// <summary>
/// What is worn comes off by itself when its wearer stops meeting its level or its conditions: a piece of gear
/// taken off, a characteristic reset, another city, a job forgotten, a quest finished. Not in the middle of a fight.
/// </summary>
internal static class Dofus2Wearing
{
    /// <summary>"You do not meet certain conditions."</summary>
    private const int Unmet = 1;

    /// <summary>Whether a worn item may stay on. Boosts and their kind are not worn.</summary>
    internal static bool Stays(Dofus2Player player, Dofus2Item item) =>
        item.Position == Dofus2Items.Bag || Dofus2Boosts.IsSlot(item.Position)
        || Dofus2Items.Template(item.Gid) is not { } template
        || (template.Level <= player.Level && Dofus2ItemCriteria.Meets(player, template));

    /// <summary>Takes off what may not stay on, again and again: a hat that comes off can take the ring that needed it.</summary>
    public static bool Settle(Dofus2Player player, List<NetworkMessage> messages)
    {
        bool any = false;
        while (player.Inventory.FirstOrDefault(i => !Stays(player, i)) is { } item)
        {
            Dofus2Inventory.ToBag(player, item, messages);
            any = true;
        }
        if (any) messages.Add(Dofus2Belongings.Line(1, Unmet));
        return any;
    }

    /// <summary>Looks at everything worn, after something else than the gear changed.</summary>
    public static async Task CheckAsync(Dofus2Player player)
    {
        if (!Dofus2Inventory.CanChange(player) || player.Inventory.All(i => Stays(player, i))) return;
        await Dofus2Inventory.ChangedAsync(player, Dofus2Inventory.Worn(player), [], true);
    }
}
