using Jondo.Dofus2.Protocol;

namespace Jondo.Unity.Server.Dofus2;

/// <summary>
/// The transformations worn in a boost's slot: what disguises give, when one ends (at a step, at a fight) and the
/// alignment some of them pretend.
/// </summary>
internal static class Dofus2Transformations
{
    private const int EndsOnStep = 760, PretendedSide = 649;

    /// <summary>
    /// The disguises that carry no effect in any data, and the transformation each gives. The disguise potions
    /// 9044-9057 are the same series and their 3.6 effect names these same transformations.
    /// </summary>
    internal static readonly Dictionary<int, int> Disguises = new()
    {
        [2211] = 2214, [2212] = 2215, [2213] = 2216, [2217] = 2218, [2219] = 2220, [2221] = 2222, [2223] = 2224, [2225] = 2226,
        [2227] = 2228, [2229] = 2230, [2231] = 2232, [2236] = 2234, [2237] = 2235, [9058] = 2348, [7042] = 9912,
    };

    private static IEnumerable<Dofus2Item> Worn(Dofus2Player player) =>
        player.Inventory.Where(i => Dofus2Boosts.IsSlot(i.Position)).ToList();

    private static bool Has(Dofus2Item item, int effect) =>
        Dofus2Items.Template(item.Gid) is { } template && Dofus2ItemUse.LinesOf(template).Any(l => l.Id == effect);

    internal static bool EndsWalking(Dofus2Item item) => Has(item, EndsOnStep) || Dofus2Disguises.EndsOnStep(item.Gid);

    /// <summary>A disguise says in its description that a fight ends it; what a step ends, a fight does too.</summary>
    internal static bool EndsFighting(Dofus2Item item) => Dofus2ItemNames.EndsAtFight(item.Gid) || EndsWalking(item);

    public static Task WalkedAsync(Dofus2Player player) => EndAsync(player, EndsWalking);

    /// <summary>
    /// Before the character is made a fighter, so that it comes in with its own looks. Not awaited: a fight is put
    /// together without waiting for anybody's connection.
    /// </summary>
    public static void FightStarts(Dofus2Player player) => _ = EndAsync(player, EndsFighting);

    /// <summary>Takes away the transformations that match; the item goes with them.</summary>
    public static async Task<bool> EndAsync(Dofus2Player player, Func<Dofus2Item, bool> ends)
    {
        var over = Worn(player).Where(ends).ToList();
        if (over.Count == 0) return false;
        var messages = new List<NetworkMessage>();
        foreach (var item in over) Dofus2Inventory.Take(player, item, item.Quantity, messages);
        await Dofus2Boosts.SendAsync(player, messages, looks: true);
        return true;
    }

    /// <summary>The side a disguise pretends, or null.</summary>
    internal static int? SideOf(Dofus2Player player) => Worn(player).Select(i => Dofus2Items.Template(i.Gid)).OfType<Dofus2ItemTemplate>()
        .SelectMany(Dofus2ItemUse.LinesOf).Where(l => l.Id == PretendedSide).Select(l => (int?)l.Value).FirstOrDefault();

    /// <summary>Others see the pretended side; its wings need a grade, which who has no city lacks.</summary>
    public static void Dress(Dofus2Player player, GameRolePlayCharacterInformations actor)
    {
        if (SideOf(player) is not { } side) return;
        actor.AlignmentInfos.AlignmentSide = side;
        actor.AlignmentInfos.AlignmentGrade = Math.Max(1, actor.AlignmentInfos.AlignmentGrade);
    }
}
