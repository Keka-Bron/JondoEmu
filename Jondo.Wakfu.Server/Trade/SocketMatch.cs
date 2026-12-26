using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Server.Builds;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.Items;

namespace Jondo.Wakfu.Server.Trade;

/// <summary>Whether the sockets of an item are those somebody looks for.</summary>
public static class SocketMatch
{
    private static bool Fits(int wanted, int colour) => wanted switch
    {
        WantedSocket.Anything => true,
        WantedSocket.Some => colour != 0,
        _ => wanted == colour,
    };

    public static bool Fits(IReadOnlyList<int> wanted, IReadOnlyList<Socket> has, bool inOrder)
    {
        int places = Math.Max(wanted.Count, has.Count);
        int[] colours = [.. Enumerable.Range(0, places).Select(place => place < has.Count ? has[place].Colour : 0)];
        int[] asked = [.. Enumerable.Range(0, places).Select(place => place < wanted.Count ? wanted[place] : WantedSocket.None)];
        if (inOrder)
            return asked.Zip(colours).All(each => Fits(each.First, each.Second));
        List<int> left = [.. colours];
        foreach (int each in asked.OrderBy(each => each >= WantedSocket.Some ? each : 0))    // the ones that take anything choose last
            if (left.FindIndex(colour => Fits(each, colour)) is var at and >= 0)
                left.RemoveAt(at);
            else
                return false;
        return true;
    }
}

/// <summary>The characteristics the market can be searched by, by the client's own numbers.</summary>
public static class SearchedStat
{
    private static readonly FighterStat[] Elements = [FighterStat.FireMastery, FighterStat.EarthMastery, FighterStat.WaterMastery, FighterStat.AirMastery];
    private static readonly FighterStat[] Shields = [FighterStat.FireResistance, FighterStat.EarthResistance, FighterStat.WaterResistance, FighterStat.AirResistance];

    private static readonly Dictionary<int, FighterStat> Plain = new()
    {
        [1] = FighterStat.Health, [2] = FighterStat.ActionPoints, [3] = FighterStat.MovementPoints, [4] = FighterStat.WakfuPoints,
        [5] = FighterStat.ElementalMastery, [14] = FighterStat.CriticalMastery, [15] = FighterStat.RearMastery, [16] = FighterStat.MeleeMastery,
        [17] = FighterStat.DistanceMastery, [18] = FighterStat.BerserkMastery, [19] = FighterStat.ElementalResistance,
        [28] = FighterStat.CriticalResistance, [29] = FighterStat.RearResistance, [30] = FighterStat.HealingMastery, [31] = FighterStat.CriticalHit,
        [32] = FighterStat.Block, [33] = FighterStat.Initiative, [34] = FighterStat.Range, [35] = FighterStat.Dodge, [36] = FighterStat.Lock,
        [38] = FighterStat.Willpower, [39] = FighterStat.ArmorGiven, [40] = FighterStat.ArmorReceived,
    };

    private const int FirstMastery = 6, FirstResistance = 20, Both = 2;

    /// <param name="someMastery">What it gives in the elements its owner chose, whichever they are.</param>
    public static int Of(int which, Bonuses all, OwnedItem item, int someMastery, int someResistance)
    {
        if (Plain.TryGetValue(which, out FighterStat stat))
            return all[stat];
        return which >= FirstResistance ? OfElement(which - FirstResistance, Shields, FighterStat.ElementalResistance, item.Resistance, someResistance)
            : OfElement(which - FirstMastery, Elements, FighterStat.ElementalMastery, item.Damage, someMastery);

        // Each element comes twice: only what is always its own, and with what the item can give in any.
        int OfElement(int place, FighterStat[] elements, FighterStat every, int chosen, int some)
        {
            if (place < 0 || place >= elements.Length * Both)
                return 0;
            FighterStat one = elements[place / Both];
            bool has = (chosen & 1 << (int)ItemEffects.Four[one - elements[0]]) != 0;
            int own = all[every] + all[one] - (has ? some : 0);
            return place % Both == 0 ? own : own + some;
        }
    }
}
