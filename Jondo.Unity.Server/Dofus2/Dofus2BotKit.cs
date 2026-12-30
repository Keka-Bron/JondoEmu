using System.Collections.Concurrent;
using Jondo.Dofus2.Protocol;

namespace Jondo.Unity.Server.Dofus2;

/// <summary>
/// What a simulated player chooses before it comes in: its character, where it appears, what it wears and eats. Its own
/// character is out of the world meanwhile, so all of it is written down where the server will read it.
/// </summary>
internal static class Dofus2BotKit
{
    /// <summary>The characteristics a point can go to, by the element that hits with each: StatsBoostTypeEnum and the name items use.</summary>
    internal sealed record Element(int Stat, string Name, int[] Damages);

    private static readonly Element[] Elements =
    [
        new(10, "strength", [97, 100]), new(13, "chance", [96]), new(14, "agility", [98]), new(15, "intelligence", [99]),
    ];

    public const int Vitality = 11;

    /// <summary>The slots it dresses, each with the super type of what goes there; the second ring's is the first one's again.</summary>
    private static readonly (int Slot, int SuperType)[] Wardrobe =
        [(0, 1), (Dofus2Weapons.Slot, 2), (2, 3), (3, 4), (4, 3), (5, 5), (6, 10), (7, 11)];

    /// <summary>Worn things this many levels below it are changed for better ones.</summary>
    private const int Outgrown = 20;

    private const int FoodCount = 60, HealEffect = 110, EnergyEffect = 139;

    // ----- the character --------------------------------------------------------------------------------------

    public static CharacterCreationRequestMessage Creation(string name, Random dice) => new()
    {
        Name = name, Breed = dice.Next(1, 15), Sex = dice.Next(2) == 0,
        Colors = [.. Enumerable.Range(0, 5).Select(_ => dice.Next(2) == 0 ? -1 : dice.Next(0x1000000))],
    };

    /// <summary>The element it lives by, always the same one for the same bot: one that its class has spells of.</summary>
    public static Element ElementOf(int breed, int number)
    {
        var hits = Dofus2Spells.Known(breed, Dofus2Experience.MaxLevel).Select(id => Dofus2Spells.Level(id, 1)!)
            .SelectMany(s => s.Damages.Select(d => d.EffectId).Distinct()).ToList();
        var weights = Elements.Select(e => hits.Count(e.Damages.Contains)).ToList();
        int roll = weights.Sum() == 0 ? 0 : new Random(number * 7919).Next(weights.Sum());
        return Elements[Math.Max(0, weights.FindIndex(w => (roll -= w) < 0))];
    }

    /// <summary>
    /// What came with its level: the points go to its element, with a part for its life, and to that element's spells;
    /// then it puts on what it brought to wear. The client sends the same, a request each.
    /// </summary>
    public static IEnumerable<NetworkMessage> Growth(Dofus2Player me, Element element)
    {
        int points = me.Progress.StatsPoints, health = points / 4;
        if (health > 0) yield return new StatsUpgradeRequestMessage { StatId = Vitality, BoostPoint = (uint)health };
        if (points > health) yield return new StatsUpgradeRequestMessage { StatId = (uint)element.Stat, BoostPoint = (uint)(points - health) };

        int left = me.Progress.SpellsPoints;
        var spells = Dofus2Belongings.SpellsOf(me).OrderByDescending(id => Dofus2Spells.Level(id, 1)!.Damages.Any(d => element.Damages.Contains(d.EffectId))).ToList();
        foreach (int id in spells)
        {
            int top = Math.Min(Dofus2Spells.LevelCount(id), me.Level >= 100 ? 6 : 5);
            for (int level = me.Progress.SpellLevel(id); level < top && left >= level && Dofus2Spells.Level(id, level + 1)!.MinPlayerLevel <= me.Level; level++)
            {
                yield return new SpellUpgradeRequestMessage { SpellId = (uint)id };
                left -= level;
            }
        }
        foreach (var (item, slot) in ToWear(me))
            yield return new ObjectSetPositionMessage { ObjectUID = (uint)item.Uid, Position = (uint)slot, Quantity = 1 };
    }

    // ----- where it appears -----------------------------------------------------------------------------------

    private const int Crowd = 3, RoomToWalk = 60, Tries = 40;

    /// <summary>
    /// A town, or the fields of monsters it can fight, away from where others of them already are. There has to be a street out
    /// of it that it can walk to: a cave with none would keep it for good.
    /// </summary>
    public static (long Map, int Cell)? PlaceFor(int level, Random dice)
    {
        for (int attempt = 0; attempt < Tries; attempt++)
        {
            long map = 0;
            if (dice.Next(100) < 35 && Dofus2Interactives.Zaaps is { Count: > 0 } zaaps) map = zaaps[dice.Next(zaaps.Count)].Map;
            else if (Dofus2Monsters.GroundsFor(level, dice) is { Count: > 0 } grounds) map = grounds[dice.Next(grounds.Count)];
            if (map == 0 || !Dofus2Maps.Exists(map) || Dofus2World.CountOn(map) >= Crowd) continue;
            int cell = Dofus2Maps.NearestWalkable(map, dice.Next(560));
            if (!Dofus2BotPaths.MayStop(map, cell)) continue;
            var reached = Dofus2Maps.Reachable(map, cell);
            if (reached.Count >= RoomToWalk && Dofus2BotPaths.WaysOut(map).Any(way => way.Cells.Any(reached.Contains))) return (map, cell);
        }
        return null;
    }

    // ----- what it wears and eats -----------------------------------------------------------------------------

    /// <summary>What a slot can take, once for all: things of a set, that ask for nothing but a level.</summary>
    private static readonly ConcurrentDictionary<int, List<Dofus2ItemTemplate>> Choices = new();

    private static List<Dofus2ItemTemplate> ChoicesOf(int superType) => Choices.GetOrAdd(superType, type => Dofus2Items.All
        .Where(t => t.SuperType == type && t.ItemSetId > 0 && t.Criteria.Length == 0 && t.Level > 0 && (type != 2 || t.Weapon is not null))
        .OrderBy(t => t.Level).ToList());

    /// <summary>What the item gives of an element, and a little for whatever else it gives.</summary>
    private static double ScoreOf(Dofus2ItemTemplate item, string stat) => item.Effects.Sum(e => Dofus2Stats.StatOf(e.EffectId) switch
    {
        { Sign: < 0 } => 0,
        { Stat: var name } when name == stat => e.Max,
        { Stat: "ap" or "mp" } => 60,
        { Stat: "vitality" } => e.Max / 4.0,
        { Stat: "wisdom" or "damage" or "range" } => e.Max / 2.0,
        _ => 0,
    });

    /// <summary>
    /// Empties the bag of what it picked up the time before, gives it something of its level for each slot whose item it
    /// has outgrown, and food. It puts them on itself, once in the world.
    /// </summary>
    public static void Pack(long characterId, int level, Element element, Random dice)
    {
        var bag = Dofus2Items.Load(characterId);
        foreach (var loot in bag.Where(i => i.Position == Dofus2Items.Bag).ToList()) Dofus2Items.Consume(loot);
        foreach (var (slot, superType) in Wardrobe)
        {
            var worn = bag.FirstOrDefault(i => i.Position == slot);
            if (worn is not null && Dofus2Items.Template(worn.Gid) is { } now && now.Level >= level - Outgrown) continue;
            var fitting = ChoicesOf(superType).Where(t => t.Level <= level && t.Level >= level - Outgrown && bag.All(i => i.Gid != t.Id || i.Quantity == 0))
                .OrderByDescending(t => ScoreOf(t, element.Name)).Take(5).ToList();
            if (fitting.Count > 0) Dofus2Items.Give(characterId, bag, fitting[dice.Next(fitting.Count)].Id, 1);
        }
        foreach (var food in new[] { FoodFor(level), Tonic.Value })
            if (food is not null) Dofus2Items.Give(characterId, bag, food.Id, FoodCount);
    }

    /// <summary>What lies in the bag to be worn, and the free slot, or the outgrown item's, that it goes to.</summary>
    public static List<(Dofus2Item Item, int Slot)> ToWear(Dofus2Player player)
    {
        var plan = new List<(Dofus2Item, int)>();
        var bag = player.Inventory.Where(i => i.Position == Dofus2Items.Bag).ToList();
        foreach (var (slot, superType) in Wardrobe)
        {
            var next = bag.FirstOrDefault(i => Dofus2Items.Template(i.Gid) is { } t && t.SuperType == superType && t.Level <= player.Level);
            if (next is null) continue;
            var worn = player.Inventory.FirstOrDefault(i => i.Position == slot);
            if (worn is not null && Dofus2Items.Template(worn.Gid)?.Level >= Dofus2Items.Template(next.Gid)!.Level) continue;
            bag.Remove(next);
            plan.Add((next, slot));
        }
        return plan;
    }

    private static int Gives(Dofus2ItemTemplate item, int effect) => item.Lines.Where(l => l.Id == effect).Select(l => Math.Max(l.Num, l.Value)).FirstOrDefault();

    private static readonly Lazy<List<Dofus2ItemTemplate>> Foods = new(() => Dofus2Items.All
        .Where(t => t is { Usable: true, Criteria: "" } && t.Weight <= 5 && t.Lines.Count > 0 && t.Lines.All(l => l.Id is HealEffect or EnergyEffect))
        .ToList());

    /// <summary>What gives the most energy, for whoever has lost a fight or two.</summary>
    private static readonly Lazy<Dofus2ItemTemplate?> Tonic = new(() => Foods.Value.Where(t => Gives(t, EnergyEffect) > 0).MaxBy(t => Gives(t, EnergyEffect)));

    /// <summary>The best food that its level can have.</summary>
    private static Dofus2ItemTemplate? FoodFor(int level) =>
        Foods.Value.Where(t => t.Level <= level && Gives(t, HealEffect) > 0).MaxBy(t => Gives(t, HealEffect));

    /// <summary>Something of the bag that brings back what is missing, and how many of it.</summary>
    public static (Dofus2Item Item, int Quantity)? Remedy(Dofus2Player player, bool energy)
    {
        int effect = energy ? EnergyEffect : HealEffect;
        int missing = energy ? Dofus2Souls.Most - Dofus2Souls.EnergyOf(player) : player.MaxLife - player.Life;
        if (missing <= 0) return null;
        foreach (var item in player.Inventory.Where(i => i.Position == Dofus2Items.Bag))
            if (Dofus2Items.Template(item.Gid) is { Usable: true } template && Gives(template, effect) is > 0 and var each)
                return (item, Math.Clamp((missing + each - 1) / each, 1, item.Quantity));
        return null;
    }
}
