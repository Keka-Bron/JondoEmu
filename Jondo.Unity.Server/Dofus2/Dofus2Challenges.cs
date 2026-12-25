using Jondo.Dofus2.Data;
using Jondo.Unity.Server.Managers;

namespace Jondo.Unity.Server.Dofus2;

/// <summary>
/// The challenges a fight against monsters is given when it begins. Which exist comes from the client
/// (Challenge.d2o); it only has their texts, so what each is worth, which ones exclude each other and what they ask
/// of a group come from the later client's data the other world uses (<see cref="Challenges"/>).
/// </summary>
internal static class Dofus2Challenges
{
    public const int Zombie = 1, Statue = 2, Volunteer = 3, Reprieve = 4, Thrifty = 5, Versatile = 6, Gardener = 7, Nomad = 8,
        Barbarian = 9, Cruel = 10, Mystic = 11, Undertaker = 12, RoyalCasino = 14, SpiderLover = 15, Untouchable = 17, Incurable = 18,
        CleanHands = 19, Elemental = 20, MoveAlong = 21, TimeFlies = 22, OutOfSight = 23, Limited = 24, Orderly = 25, Females = 28,
        Males = 29, SmallFirst = 30, Focus = 31, Elitist = 32, Survivor = 33, Unpredictable = 34, HiredKiller = 35, Bold = 36,
        Sticky = 37, Blitzkrieg = 38, Anchorite = 39, Coward = 40, Impetuous = 41, TwoForOne = 42, Selfless = 43, Sharing = 44,
        Duel = 45, OneEach = 46, Contamination = 47, MuleFirst = 48, MulesAlive = 49, Gift = 50;

    /// <summary>The spell each of these wants cast as soon as it can be.</summary>
    public static readonly IReadOnlyDictionary<int, int> Wanted =
        new Dictionary<int, int> { [Gardener] = 367, [Undertaker] = 373, [RoyalCasino] = 101, [SpiderLover] = 370 };

    /// <summary>
    /// A secondary character has at most this percent of the highest level on its side. The later client's data gives
    /// SmallFirst to sides whose lowest level is between 20 and 70 percent of the highest: the wider gap is MuleFirst's.
    /// </summary>
    private const int SecondaryPercent = 20;

    /// <summary>The Gift only asks for the victory: it is passed over all but one time in this many, and is worth little.</summary>
    private const int GiftOdds = 4, GiftPercent = 5;

    /// <summary>Classes that can hurt without a direct blow: traps, glyphs, poisons, pushes or summons.</summary>
    private static readonly int[] Indirect = [1, 2, 4, 10, 13, 15];

    private const int Usual = 50;

    private static List<int> _ids = [];

    public static void Open(string clientFolder) => Known(D2oFile.Open(Path.Combine(clientFolder, "data", "common", "Challenge.d2o"))
        .ReadAll().Select(c => Convert.ToInt32(c["id"])));

    internal static void Known(IEnumerable<int> ids) => _ids = [.. ids.Where(id => id <= Gift).Order()];

    internal sealed record Member(int Level, int Breed, bool Female, IReadOnlyCollection<int> Spells);

    /// <summary>What a challenge is worth, in experience and in loot. The later data no longer has 48 to 50: the first two are worth what their likes are.</summary>
    public static int PercentOf(int id) => id switch
    {
        MuleFirst => PercentOf(SmallFirst),
        MulesAlive => PercentOf(Survivor),
        Gift => GiftPercent,
        _ => Challenges.Get(id) is { Percent: > 0 } known ? known.Percent : Usual,
    };

    private static bool HasSecondary(IReadOnlyList<Member> side) =>
        side.Count > 1 && side.Min(m => m.Level) * 100 <= side.Max(m => m.Level) * SecondaryPercent;

    internal static bool Clash(int a, int b) =>
        a == b || Challenges.Get(a)?.Incompatible.Contains(b) == true || Challenges.Get(b)?.Incompatible.Contains(a) == true
        || (a, b) is (Females, Males) or (Males, Females);

    /// <summary>Whether a challenge makes sense for this side against these monsters.</summary>
    internal static bool Suits(int id, IReadOnlyList<Member> side, IReadOnlyList<int> monsters)
    {
        int total = side.Sum(m => m.Level);
        if (total <= 4) return false;
        if (Wanted.TryGetValue(id, out int spell)) return side.Any(m => m.Spells.Contains(spell));
        return id switch
        {
            Volunteer or Reprieve or Focus or Elitist or HiredKiller => monsters.Count > 1,
            Unpredictable => monsters.Count > 1 && side.Count > 1,
            Cruel or Orderly => monsters.Distinct().Count() > 1,
            Survivor or Sticky or Anchorite or Duel or Contamination => side.Count > 1,
            Elemental => side.Count > 1,
            SmallFirst => side.Count > 1 && monsters.Count > 1 && side.Select(m => m.Level).Distinct().Count() > 1,
            MuleFirst => monsters.Count > 1 && HasSecondary(side),
            MulesAlive => HasSecondary(side),
            Bold => monsters.Count < 5,
            Barbarian => total > 40,
            Thrifty or Blitzkrieg => total > 89 && (id != Blitzkrieg || side.Count > 1),
            CleanHands => total > 14 && side.All(m => Indirect.Contains(m.Breed)),
            TwoForOne => monsters.Count is 2 or 4 or 6 or 8,
            Sharing or OneEach => side.Count > 1 && monsters.Count >= side.Count,
            Females or Males => side.Any(m => m.Female) && side.Any(m => !m.Female),
            _ => true,
        };
    }

    /// <summary>The challenges a fight is given: this many, none against another.</summary>
    public static List<int> Draw(int count, IReadOnlyList<Member> side, IReadOnlyList<int> monsters, Random random)
    {
        var drawn = new List<int>();
        foreach (int id in _ids.OrderBy(_ => random.Next()).ToList())
        {
            if (drawn.Count == count) break;
            if (id == Gift && random.Next(GiftOdds) != 0) continue;
            if (Suits(id, side, monsters) && !drawn.Any(d => Clash(d, id))) drawn.Add(id);
        }
        return drawn;
    }
}
