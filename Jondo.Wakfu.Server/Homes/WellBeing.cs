using System.Text.RegularExpressions;
using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Server.Data;

namespace Jondo.Wakfu.Server.Homes;

/// <summary>
/// How a creature takes what is done with it, and how it shines after a wash: what the client has for its ranches, by its
/// particles. Its texts say which is more: confetti is ":D" (ranch.monster.amused), a heart ":)", the dots ":|" and a scribble ":(".
/// </summary>
public enum Reaction
{
    Indifferent = 192001,
    Amused = 192002,
    Happy = 192003,

    /// <summary>It thinks of a sweet.</summary>
    WantsTreat = 192010,
    Unhappy = 192014,
    Clean = 192015,
}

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

    /// <summary>The labels of the client for what is done with a creature.</summary>
    public const int Stroke = 477, Play = 478, Treat = 479, Brush = 480, Wash = 481, Story = 482, Lullaby = 483;

    /// <summary>The traits of the client for the outer forms that have something to brush, for the age of a creature, and for one that needs a wash.</summary>
    public const int Feathers = 10, Fur = 12, Age = 1, Dirty = 68;

    /// <summary>
    /// How a creature takes something. The client has the bubbles, but which one comes is a matter of the server: that is
    /// ours. Each family has its own tastes, always the same; the second time in a cycle leaves a creature as it was, and
    /// one that wants a treat cares for nothing else before it.
    /// </summary>
    /// <param name="before">What has been done with it before in this cycle.</param>
    public static Reaction To(int label, RanchCreature creature, IReadOnlyCollection<int> before, bool wantsTreat = false) =>
        before.Contains(label) ? Reaction.Indifferent
        : label == Treat ? Reaction.Amused
        : wantsTreat && !before.Contains(Treat) ? Reaction.Indifferent
        : TasteOf(creature, label);

    /// <summary>
    /// Ours: of all that can be done with them there is one thing that a family loves, another that it cannot stand, one that
    /// is all the same to it, and it likes the rest. Nobody likes a brush on a shell or a stone: how each one is outside the client says.
    /// </summary>
    private static Reaction TasteOf(RanchCreature creature, int label)
    {
        bool hairy = creature.Traits.Any(trait => trait is Feathers or Fur);
        if (label == Brush && !hairy)
            return Reaction.Unhappy;
        int[] things = hairy ? [Stroke, Play, Brush, Wash, Story, Lullaby] : [Stroke, Play, Wash, Story, Lullaby];
        int loves = creature.Family % things.Length, others = things.Length - 1;
        int hates = (loves + 1 + creature.Family / things.Length % others) % things.Length;
        int ignores = Enumerable.Range(1, others).Select(next => (hates + next) % things.Length).First(each => each != loves);
        int at = Array.IndexOf(things, label);
        return at == loves ? Reaction.Amused : at == hates && hairy ? Reaction.Unhappy : at == ignores ? Reaction.Indifferent : Reaction.Happy;
    }

    /// <summary>Ours: one cycle in so many a creature is after a treat.</summary>
    private const int BetweenTreats = 4;

    public static bool WantsTreat(Creature creature) => (creature.Uid + creature.Cycles) % BetweenTreats == 0 && !creature.Done.Contains(Treat);

    /// <summary>Ours: a creature is glad to be called, unless it wants a treat.</summary>
    public static Reaction ToCall(Creature creature) => WantsTreat(creature) ? Reaction.Indifferent : Reaction.Happy;

    /// <summary>Ours: one cycle in so many a creature gets dirty, whatever it does. The client only has how it is then, and what a wash does.</summary>
    private const int BetweenWashes = 3;

    public static bool GetsDirty(Creature creature) => (creature.Uid + creature.Cycles) % BetweenWashes == 0;

    /// <summary>
    /// Ours: the families that cannot stand each other, who hunts and who is hunted: chachas and rats, mulous and both sorts of
    /// gobballs, crows and tofus, skouales and pichons. The client only has how two creatures fight, with the angry eyes, for any two of them.
    /// </summary>
    private static readonly HashSet<(int, int)> Rivals = [(3, 19), (17, 4), (17, 12), (16, 5), (31, 27)];

    public static bool AreRivals(int family, int other) => Rivals.Contains((family, other)) || Rivals.Contains((other, family));

    /// <summary>The day of its life from which a creature may leave its lucky charm, as players of the game tell; the client says nothing of it.</summary>
    public const int FirstCharm = 4;

    /// <summary>What a creature gives after a cycle in which it has felt like that.</summary>
    /// <param name="day">Which one of its life it was, from 1.</param>
    public static IReadOnlyList<(int Item, int Quantity)> Gifts(LootList list, int mood, int day, Random luck)
    {
        LootListEntry[] things = [.. list.Entries.Where(entry => entry.Always && entry.List is null).OrderBy(entry => entry.Fewest)];
        LootListEntry[] chests = [.. list.Entries.Where(entry => entry.Always && entry.List is not null && !IsOfCharms(entry.List)).OrderBy(entry => entry.Item)];
        List<(int, int)> gifts = [];
        if (mood > 0 && things.Length > 0)
            gifts.AddRange(LootList.Take(things[Math.Min(mood, things.Length) - 1], luck));
        foreach (LootListEntry chest in chests.Take(mood >= Best - 1 || (things.Length == 0 && mood >= Best / 2) ? 1 : 0))
            gifts.AddRange(One(chest.List!, luck));
        if (mood >= Best)
            gifts.AddRange((list with { Entries = [.. list.Entries.Where(entry => !entry.Always)] }).Draw(luck));
        if (mood > 0 && day >= FirstCharm)
            foreach (LootList charms in list.Entries.Select(entry => entry.List).OfType<LootList>().Where(IsOfCharms))
                gifts.AddRange(charms.Entries.Where(entry => entry.Item != 0).GroupBy(entry => entry.Item)
                    .Where(charm => luck.NextDouble() * 100 < charm.Select(entry => entry.Rate).Order().ElementAt(Math.Min(mood, charm.Count()) - 1)).Select(charm => (charm.Key, 1)));
        return gifts;
    }

    /// <summary>
    /// Whether a list is that of the lucky charms of a creature: each has one, the only one with nothing for certain. It has five chances for each charm, 5 to 25 for most,
    /// and not what each is for. Ours: they are out of a hundred, one for each of the five moods that are not the worst.
    /// </summary>
    private static bool IsOfCharms(LootList list) => list.Entries.Count > 0 && list.Entries.All(entry => !entry.Always);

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
