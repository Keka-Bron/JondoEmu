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
    /// The elements its class can live by at a level: those it has about as many spells to hit with as of its best one. One
    /// that only goes in diagonal counts for less than half: with a foe beside it there is no throwing it.
    /// </summary>
    public static IReadOnlyList<Element> ElementsOf(int breed, int level)
    {
        const double inDiagonal = 0.4;
        var hits = Dofus2Spells.Known(breed, level).Select(id => Dofus2Spells.Level(id, 1)!)
            .Select(s => (Counts: s.InDiagonal && !s.InLine ? inDiagonal : 1,
                          Of: Dofus2Effects.RowsOf(s, false).Select(r => Dofus2Effects.DamageElement(r.EffectId)).ToHashSet())).ToList();
        var counts = Elements.Select(e => (Element: e, Spells: hits.Where(h => e.Damages.Any(h.Of.Contains)).Sum(h => h.Counts))).ToList();
        double most = counts.Max(c => c.Spells);
        if (most == 0) return Elements;
        return [.. counts.Where(c => c.Spells * 2 >= most).Select(c => c.Element)];
    }

    /// <summary>
    /// What came with its level: the points go to its element, with a part for its life, and to that element's spells.
    /// The client sends the same, a request each.
    /// </summary>
    public static IEnumerable<NetworkMessage> Growth(Dofus2Player me, Element element)
    {
        int points = me.Progress.StatsPoints, health = points / 4;
        if (health > 0) yield return new StatsUpgradeRequestMessage { StatId = Vitality, BoostPoint = (uint)health };
        if (points > health) yield return new StatsUpgradeRequestMessage { StatId = (uint)element.Stat, BoostPoint = (uint)(points - health) };

        foreach (var (id, level) in SpellPlan(Dofus2Belongings.SpellsOf(me), me.Level, element, me.Progress.SpellsPoints, me.Progress.SpellLevel))
            for (int has = me.Progress.SpellLevel(id); has < level; has++) yield return new SpellUpgradeRequestMessage { SpellId = (uint)id };
    }

    /// <summary>
    /// The level of each of its spells for so many points: those of its element to the top first, then what does not hit,
    /// then the rest. A level costs as many points as the one before it is.
    /// </summary>
    public static Dictionary<int, int> SpellPlan(IReadOnlyList<int> spells, int characterLevel, Element element, int points, Func<int, int>? has = null)
    {
        var plan = spells.ToDictionary(id => id, id => has?.Invoke(id) ?? 1);
        foreach (int id in spells.OrderBy(Rank).ThenByDescending(id => Dofus2Spells.Level(id, 1)!.MinPlayerLevel))
        {
            int top = Math.Min(Dofus2Spells.LevelCount(id), characterLevel >= 100 ? 6 : 5);
            while (plan[id] < top && points >= plan[id] && Dofus2Spells.Level(id, plan[id] + 1)!.MinPlayerLevel <= characterLevel) points -= plan[id]++;
        }
        return plan;

        int Rank(int id)
        {
            var hits = Dofus2Effects.RowsOf(Dofus2Spells.Level(id, 1)!, false).Select(r => Dofus2Effects.DamageElement(r.EffectId)).Where(e => e != 0).ToList();
            bool bombs = Dofus2Effects.RowsOf(Dofus2Spells.Level(id, 1)!, false).Any(r => r.EffectId is 1008 or 1009);
            return hits.Any(element.Damages.Contains) ? 0 : bombs || hits.Count == 0 ? 1 : 2;
        }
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

    /// <summary>
    /// Empties the bag of what it picked up the time before, dresses it anew for its level (Dofus2BotDress) when it has
    /// outgrown what it wears, and gives it food. It is out of the world: it comes in with all of it on.
    /// </summary>
    public static void Pack(long characterId, int breed, int level, Element element, Random dice)
    {
        var bag = Dofus2Items.Load(characterId);
        foreach (var loot in bag.Where(i => i.Position == Dofus2Items.Bag).ToList()) Dofus2Items.Consume(loot);
        var worn = bag.Where(i => i.Position != Dofus2Items.Bag && i.Quantity > 0).ToList();
        int newest = worn.Select(i => Dofus2Items.Template(i.Gid)?.Level ?? 0).DefaultIfEmpty(0).Max();
        if (worn.Count < Fewest || newest < level - Outgrown)
        {
            foreach (var old in worn) Dofus2Items.Consume(old);
            foreach (var item in Dofus2BotDress.Of(breed, level, element, dice))
                bag.Add(Dofus2Items.Insert(characterId, item.Gid, 1, item.Position, item.Effects));
        }
        foreach (var food in new[] { FoodFor(level), Tonic.Value })
            if (food is not null) Dofus2Items.Give(characterId, bag, food.Id, FoodCount);
    }

    /// <summary>With fewer things on than these it was dressed before there was anything better.</summary>
    private const int Fewest = 9;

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
