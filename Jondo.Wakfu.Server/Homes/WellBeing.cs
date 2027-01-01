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

    /// <summary>
    /// What a creature leaves after a day in which it has felt like that: of its chest, some powder, what a trapper takes from such a monster alive and what it often
    /// drops, and at times what it seldom does; from its fourth day on its charm, at times, and something else very seldom. The client has one list for each creature
    /// and says nothing of when: that this comes each day and the rest at its end is by players of the game, and by its monsters, whose harvests ask for them dead or not.
    /// </summary>
    /// <param name="day">Which one of its life it was, from 1.</param>
    public static IReadOnlyList<(int Item, int Quantity)> Gifts(LootList list, int mood, int day, Random luck)
    {
        List<(int, int)> gifts = [];
        if (mood <= 0)
            return gifts;
        foreach (LootList chest in list.Entries.Where(entry => entry.Always).Select(entry => entry.List).OfType<LootList>().Where(inside => !IsOfCharms(inside)))
            foreach (var thing in chest.Entries.Where(entry => entry.Item != 0).GroupBy(entry => entry.Item))
                gifts.AddRange(thing.Any(entry => !entry.Always) ? AtTimes(thing, mood, luck) : HelpingsOf([.. thing], mood, luck));
        if (mood >= Best)
            gifts.AddRange((list with { Entries = [.. list.Entries.Where(entry => !entry.Always)] }).Draw(luck));
        if (day >= FirstCharm)
            foreach (LootList charms in list.Entries.Select(entry => entry.List).OfType<LootList>().Where(IsOfCharms))
                foreach (var charm in charms.Entries.Where(entry => entry.Item != 0).GroupBy(entry => entry.Item))
                    gifts.AddRange(AtTimes(charm, mood, luck));
        return gifts;
    }

    /// <summary>
    /// What a creature leaves when its life ends: the part of it that a trapper only gets from such a monster once it is dead, in one of the three amounts of its list.
    /// The older it has grown, the more, as players tell. A few have no such part, and leave nothing.
    /// </summary>
    /// <param name="day">The last day of its life, from 1.</param>
    public static IReadOnlyList<(int Item, int Quantity)> Remains(LootList list, int day, Random luck)
    {
        LootListEntry[] sizes = [.. list.Entries.Where(entry => entry.Always && entry.List is null && entry.Item != 0).OrderBy(entry => entry.Fewest)];
        return sizes.Length == 0 ? [] : [.. LootList.Take(sizes[Math.Min(Grown.Count(age => day >= age), sizes.Length - 1)], luck)];
    }

    /// <summary>Ours: the days of its life from which a creature leaves the second and the third of the three amounts of its carcass: about a third of them die in each.</summary>
    private static readonly int[] Grown = [9, 15];

    /// <summary>
    /// Ours: of how many parts the age of a creature in days is its chance of dying on one, and the most that it gets to be. Players tell that they live 12 days on average,
    /// some more and some less, and that the chance grows with their age: with these it is 12.1, and half of them live between 7 and 15. With a most, those that were already
    /// old when it was 30 days for all do not go at once.
    /// </summary>
    private const double Frailty = 90, MostFrail = 0.15;

    public static double ChanceOfDying(int day) => Math.Min(day / Frailty, MostFrail);

    /// <summary>Whether a day is the last one of a creature. It is always the same for the same one, however many times it is looked at.</summary>
    public static bool IsTheLast(long account, long uid, int day)
    {
        ulong mixed = unchecked((ulong)account * 0x9E3779B97F4A7C15 ^ (ulong)uid * 0xC2B2AE3D27D4EB4F ^ (ulong)day * 0x165667B19E3779F9);
        foreach (ulong by in (ReadOnlySpan<ulong>)[0xBF58476D1CE4E5B9, 0x94D049BB133111EB])
            mixed = unchecked((mixed ^ mixed >> 30) * by);
        return (mixed ^ mixed >> 31) / (double)ulong.MaxValue < ChanceOfDying(day);
    }

    /// <summary>
    /// What does not come every day. It has five chances, 10 to 50 for what is rare and 5 to 25 for most charms, and not what each is for. Ours: they are out of a hundred,
    /// one for each of the five moods that are not the worst. What is rare comes from one to three at a time, and has three more entries of one that are certain, in every
    /// creature: on a day when it comes, each of those may come with it, by the same chance, up to <see cref="MostRare"/> in all. So the one that feels best leaves three or
    /// four on two days of five, and a poor one on one of 23. Players tell that it goes by how it feels and is looked after, and that the best may leave three or four.
    /// </summary>
    private static IEnumerable<(int Item, int Quantity)> AtTimes(IEnumerable<LootListEntry> thing, int mood, Random luck)
    {
        LootListEntry[] chances = [.. thing.Where(entry => !entry.Always).OrderBy(entry => entry.Rate)];
        LootListEntry chance = chances[Math.Min(mood, chances.Length) - 1];
        bool Comes() => luck.NextDouble() * 100 < chance.Rate;
        if (!Comes())
            return [];
        return LootList.Take(chance, luck).Concat(thing.Where(entry => entry.Always && Comes()).SelectMany(entry => LootList.Take(entry, luck)))
            .GroupBy(gift => gift.Item).Select(same => (same.Key, Math.Min(MostRare, same.Sum(gift => gift.Quantity)))).ToList();
    }

    /// <summary>The most that a creature leaves in a day of what it seldom does, as players tell.</summary>
    private const int MostRare = 4;

    /// <summary>
    /// Ours: how many of the small entries of the powder come with the large one, by how a creature feels, from the worst, which leaves nothing at all. Players tell of 28 a day
    /// on average for one that lacks nothing, of 18 for such a Bow Meow, whose small entries are smaller in the client, and of about half for one that feels poorly: with these
    /// it is 27 and 19 for the best, and 12 and 10 for a poor one. Three of the eleven that there are never come.
    /// </summary>
    private static readonly int[] Helpings = [0, 2, 3, 5, 6, 8];

    /// <summary>
    /// What comes of the entries of something that always comes, all together. Most have one; the powder has one of seven and eleven small ones, and the client does not say
    /// what each is for. Ours: the large one each day, and the more of the others the better it feels.
    /// </summary>
    private static IEnumerable<(int Item, int Quantity)> HelpingsOf(LootListEntry[] all, int mood, Random luck) =>
        all.OrderByDescending(entry => entry.Fewest).Take(1 + Helpings[Math.Clamp(mood, 0, Best)])
            .SelectMany(entry => LootList.Take(entry, luck)).GroupBy(gift => gift.Item).Select(same => (same.Key, same.Sum(gift => gift.Quantity)));

    /// <summary>
    /// Whether a list is that of the lucky charms of a creature: each has one, the only one with nothing for certain.
    /// </summary>
    private static bool IsOfCharms(LootList list) => list.Entries.Count > 0 && list.Entries.All(entry => !entry.Always);

    /// <summary>Whether what a building does is for a creature.</summary>
    public static bool IsFor(RanchEffect effect, RanchCreature creature) =>
        Family().Match(effect.When) is not { Success: true } match || int.Parse(match.Groups[1].Value) == creature.Family;

    [GeneratedRegex(@"GetRanchMonsterFamilyId\(\) == (\d+)")]
    private static partial Regex Family();
}
