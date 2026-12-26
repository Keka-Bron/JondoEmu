using System.Text.RegularExpressions;
using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Server.Data;

namespace Jondo.Wakfu.Server.Homes;

/// <summary>
/// How a creature feels, which is what it gives according to. The client names six moods and says which food, water and
/// kennels there are, but not how they add up: that is ours.
/// </summary>
public static partial class WellBeing
{
    /// <summary>The traits of the client for the moods, from the worst.</summary>
    public const int Worst = 93, Best = 5;

    /// <param name="food">The quality of what it has eaten; null when there was nothing for it.</param>
    /// <param name="water">Whether it has drunk.</param>
    /// <param name="kennel">Whether it has a kennel of its family.</param>
    /// <param name="cared">Whether somebody has been with it.</param>
    public static int Of(int? food, bool water, bool kennel, bool cared)
    {
        int others = (water ? 1 : 0) + (kennel ? 1 : 0) + (cared ? 1 : 0);
        return food is { } quality ? Math.Min(Best, 1 + Math.Min(quality, 1) + others) : Math.Min(1, others);
    }

    /// <summary>What a creature gives after a cycle in which it has felt like that.</summary>
    public static IReadOnlyList<(int Item, int Quantity)> Gifts(LootList list, int mood, Random luck)
    {
        LootListEntry[] things = [.. list.Entries.Where(entry => entry.Always && entry.List is null).OrderBy(entry => entry.Fewest)];
        LootListEntry[] chests = [.. list.Entries.Where(entry => entry.Always && entry.List is not null).OrderBy(entry => entry.Item)];
        List<(int, int)> gifts = [];
        if (mood > 0 && things.Length > 0)
            gifts.AddRange(LootList.Take(things[Math.Min(mood, things.Length) - 1], luck));
        foreach (LootListEntry chest in chests.Take(mood >= Best ? 2 : mood >= Best - 1 || (things.Length == 0 && mood >= Best / 2) ? 1 : 0))
            gifts.AddRange(One(chest.List!, luck));
        if (mood >= Best)
            gifts.AddRange((list with { Entries = [.. list.Entries.Where(entry => !entry.Always)] }).Draw(luck));
        return gifts;
    }

    /// <summary>Of the many things that a list has for certain, each for a case that the client does not tell, one; and whatever luck brings.</summary>
    private static IEnumerable<(int Item, int Quantity)> One(LootList list, Random luck)
    {
        LootListEntry[] certain = [.. list.Entries.Where(entry => entry.Always)];
        IEnumerable<(int, int)> first = certain.Length > 0 ? LootList.Take(certain[luck.Next(certain.Length)], luck) : [];
        return first.Concat((list with { Entries = [.. list.Entries.Where(entry => !entry.Always)] }).Draw(luck));
    }

    /// <summary>Whether what a building does is for a creature.</summary>
    public static bool IsFor(RanchEffect effect, RanchCreature creature) =>
        Family().Match(effect.When) is not { Success: true } match || int.Parse(match.Groups[1].Value) == creature.Family;

    [GeneratedRegex(@"GetRanchMonsterFamilyId\(\) == (\d+)")]
    private static partial Regex Family();
}
