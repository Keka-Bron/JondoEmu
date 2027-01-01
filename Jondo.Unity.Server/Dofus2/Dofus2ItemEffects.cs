using System.Globalization;
using Jondo.Dofus2.Protocol;
using Jondo.Unity.Server.Managers;

namespace Jondo.Unity.Server.Dofus2;

/// <summary>
/// The effects of an item a character owns: what it rolls when it is made, what is kept of it, and how the client is
/// told. Only what differs from one item to the next is stored; the rest is the template's.
/// </summary>
internal static class Dofus2ItemEffects
{
    // Effects.d2o
    public const int LifePoints = 800, Corpulence = 806, LastFood = 807, LastMeal = 808, FightsLeft = 811;
    public const int LivingGid = 970, Mood = 971, Skin = 972, Category = 973, LivingExperience = 974;
    public const int Improved = 940;

    private static readonly int[] Linked = [981, 982, 983];

    /// <summary>The super types (ItemTypes.d2o) of what is worn, and of the boosts that go to a slot of their own.</summary>
    private static readonly HashSet<int> Worn = [1, 2, 3, 4, 5, 7, 8, 10, 11, 12, 13];

    private const int WeaponType = 2, PetType = 12, LearnJob = 603;

    public static bool IsWorn(Dofus2ItemTemplate template) => Worn.Contains(template.SuperType);

    public static bool IsBoost(Dofus2ItemTemplate template) => template.SuperType is >= 15 and <= 20;

    /// <summary>A weapon's own hits, which every copy has alike.</summary>
    private static bool IsHit(Dofus2ItemTemplate template, int effect) =>
        template.SuperType == WeaponType && effect is >= 91 and <= 101 or 108;

    /// <summary>What a new copy of an item has of its own: its rolls, a boost's fights, a pet's or a living object's state.</summary>
    /// <param name="best">The best of each roll instead of one at random: the most of what it adds, the least of what it takes.</param>
    public static List<(int EffectId, int Value)> Fresh(Dofus2ItemTemplate template, bool best = false)
    {
        if (Dofus2LivingObjects.CategoryOf(template.Id) is > 0 and var category)
            return [(Mood, 1), (Skin, 1), (Category, category), (LivingExperience, 0), (LastMeal, Now())];

        var effects = new List<(int, int)>();
        if (!IsWorn(template) && !IsBoost(template)) return effects;
        foreach (var line in IsBoost(template) ? Dofus2ItemUse.LinesOf(template) : template.Lines)
        {
            if (line.Id == FightsLeft && line.Value > 0) effects.Add((line.Id, line.Value));
            else if (line is { Num: > 0, Value: 0 } && !IsHit(template, line.Id))
                effects.Add((line.Id, !best ? Random.Shared.Next(line.Num, Math.Max(line.Num, line.Side) + 1)
                    : Dofus2Stats.StatOf(line.Id) is { Sign: < 0 } ? line.Num : Math.Max(line.Num, line.Side)));
        }
        if (template.SuperType == PetType) Dofus2Pets.Born(template.Id, effects);
        return effects;
    }

    /// <summary>
    /// The stored effects as they are read: consumables and resources had a roll of their own in the first versions of
    /// this server, which kept two of them from stacking.
    /// </summary>
    public static List<(int EffectId, int Value)> Kept(int gid, List<(int EffectId, int Value)> effects)
    {
        if (effects.Count == 0 || Dofus2Items.Template(gid) is not { } template || IsWorn(template) || IsBoost(template)) return effects;
        effects.RemoveAll(e => Dofus2Stats.IsCharacteristic(e.EffectId));
        return effects;
    }

    /// <summary>
    /// The effects as the client reads them: its own (one number), then the template's others with their three numbers
    /// (a weapon's hits, what a potion heals), which it takes from the item and not from its file.
    /// </summary>
    public static List<ObjectEffect> Shown(Dofus2Item item)
    {
        var shown = new List<ObjectEffect>();
        bool grows = Pets.IsPet(item.Gid);
        foreach (var (effect, value) in item.Effects)
        {
            // A pet's level and experience are this server's own count: 2.7.6 has no text for them.
            if (effect is Pets.Level or Pets.Experience) continue;
            if (effect == Dofus2MountItems.MountEffect) { shown.AddRange(Dofus2MountItems.Describe(effect, value)); continue; }
            if (effect == Dofus2Captures.SoulEffect) { shown.Add(Dofus2Captures.Soul(value)); continue; }
            if (effect is Dofus2Wraps.WrappedBy or Dofus2Wraps.For or Dofus2Bounties.Target)
            {
                shown.Add(new ObjectEffectString { ActionId = (uint)effect, Value = Dofus2JobStore.NameOf(value) });
                continue;
            }
            if (effect is Dofus2SoulFragments.Holds or Dofus2Wraps.Contents) continue;
            if (Dofus2ForgedEffects.IsMark(effect))
            {
                if (Dofus2ForgedEffects.Mark(effect, value) is { } mark) shown.Add(mark);
                continue;
            }
            shown.Add(effect == LastMeal ? Date(effect, value)
                : effect == Corpulence ? Fatness(value)
                : new ObjectEffectInteger { ActionId = (uint)effect, Value = (uint)Math.Max(0, value) });
        }
        if (Dofus2Captures.PowerOf(item.Gid) is { } power) shown.Add(power);
        foreach (var line in Dofus2Items.Template(item.Gid)?.Lines ?? [])
        {
            // What the template of a pet that grows says is where it gets to, not what it has.
            if (item.Effects.Any(e => e.EffectId == line.Id) || (grows && Dofus2Pets.Grows(item.Gid, line.Id))) continue;
            var (action, low, high) = Dofus2ForgedEffects.Turn(item, line.Id, line.Num, line.Side);
            // The client looks for the job a manual teaches in the first number; the file has it in the third.
            if (action == LearnJob && low == 0) low = line.Value;
            shown.Add(new ObjectEffectDice
            {
                ActionId = (uint)action, DiceNum = (uint)Math.Max(0, low), DiceSide = (uint)Math.Max(0, high),
                DiceConst = (uint)Math.Max(0, line.Value),
            });
        }
        return shown;
    }

    /// <summary>The body of a pet: too fat above 0, too thin below (the client compares each number with 6).</summary>
    private static ObjectEffect Fatness(int value) => new ObjectEffectDice
    {
        ActionId = Corpulence, DiceNum = 0, DiceSide = value > 0 ? 7u : 0, DiceConst = value < 0 ? 7u : 0,
    };

    private static ObjectEffect Date(int effect, int minutes)
    {
        var at = DateTimeOffset.FromUnixTimeSeconds(minutes * 60L).ToLocalTime();
        // The client counts the months from 0.
        return new ObjectEffectDate
        {
            ActionId = (uint)effect, Year = (uint)at.Year, Month = (uint)at.Month - 1, Day = (uint)at.Day,
            Hour = (uint)at.Hour, Minute = (uint)at.Minute,
        };
    }

    /// <summary>The time an effect keeps: minutes since 1970.</summary>
    public static int Now() => (int)(DateTimeOffset.UtcNow.ToUnixTimeSeconds() / 60);

    public static int Get(Dofus2Item item, int effect, int none = 0)
    {
        foreach (var (id, value) in item.Effects) if (id == effect) return value;
        return none;
    }

    public static void Set(Dofus2Item item, int effect, int value)
    {
        int at = item.Effects.FindIndex(e => e.EffectId == effect);
        if (at < 0) item.Effects.Add((effect, value));
        else item.Effects[at] = (effect, value);
    }

    /// <summary>An item that stays with its owner: not exchangeable, or tied to its account (2.7.6's own effects).</summary>
    public static bool IsLinked(Dofus2Item item) =>
        item.Effects.Any(e => Linked.Contains(e.EffectId)) || Dofus2Items.Template(item.Gid)?.Lines.Any(l => Linked.Contains(l.Id)) == true;

    public static string Text(long number) => number.ToString(CultureInfo.InvariantCulture);
}
