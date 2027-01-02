using System.Collections.Concurrent;
using System.Text.RegularExpressions;
using Jondo.Dofus2.Protocol;
using Jondo.Unity.Server.Managers;

namespace Jondo.Unity.Server.Dofus2;

/// <summary>
/// What a simulated player wears: whole sets of the 2.07 client's own items for its element and level, with the AP and MP of
/// the amulets, rings, Dofus and capes of those years. It is looked for the way a player tries a build: a set as a start,
/// then each slot changed for whatever does the whole more good, until nothing does.
/// </summary>
internal static class Dofus2BotDress
{
    private const int DofusType = 13, PetType = 12, WeaponType = 2, HatSlot = 6, PetSlot = 8, FirstDofus = 9, LastDofus = 14;

    /// <summary>The AP and MP of a fighter that has everything: what the sheet stops at in those years, and what every one of them has at level 200.</summary>
    public const int FullAp = 12, FullMp = 6;

    /// <summary>The level from which nobody is without them.</summary>
    private const int ForgedFrom = 180;

    /// <summary>The slots, each with the super type of what goes there.</summary>
    private static readonly (int Slot, int SuperType)[] Wardrobe =
    [
        (0, 1), (Dofus2Weapons.Slot, WeaponType), (2, 3), (4, 3), (3, 4), (5, 5), (HatSlot, 10), (7, 11), (PetSlot, PetType),
        (9, DofusType), (10, DofusType), (11, DofusType), (12, DofusType), (13, DofusType), (LastDofus, DofusType),
    ];

    // The stats the search adds up, in this order; the rest of an item does not count for it.
    private static readonly string[] Counted =
    [
        "strength", "intelligence", "chance", "agility", "vitality", "wisdom", "power", "damage", "critical", "ap", "mp", "range",
        "earthDamage", "fireDamage", "waterDamage", "airDamage", "neutralDamage",
        "earthResist", "fireResist", "waterResist", "airResist", "neutralResist", "heal", "summons", "initiative",
    ];

    private static readonly Dictionary<string, int> Place = Counted.Select((stat, i) => (stat, i)).ToDictionary(s => s.stat, s => s.i);

    private static int At(string stat) => Place[stat];

    // ----- what an item is worth ------------------------------------------------------------------------------

    private sealed record Piece(Dofus2ItemTemplate Item, double[] Gives, IReadOnlyList<(int EffectId, int Min, int Max)> Effects, double Strikes);

    private static readonly ConcurrentDictionary<int, List<Piece>> Pieces = new();

    private static List<Piece> PiecesOf(int superType) => Pieces.GetOrAdd(superType, type => Dofus2Items.All
        .Where(t => t.SuperType == type && t.Level > 0 && (type != WeaponType || t.Weapon is not null) && !IsOfTheStaff(t) && Readable(t.Criteria))
        .Select(t => new Piece(t, Sum(type == PetType ? Grown(t) : t.Effects), type == PetType ? Grown(t) : t.Effects, 0))
        .Where(p => type != PetType || p.Effects.Count > 0 && Dofus2PetLooks.Has(p.Item.Id) && !Dofus2PetLooks.IsMount(p.Item.Id))
        .ToList());

    /// <summary>The client has the staff's own items too: hundreds of everything at level 1.</summary>
    private static bool IsOfTheStaff(Dofus2ItemTemplate item) => item.SuperType != DofusType && item.Level < 20
        && item.Effects.Any(e => Dofus2Stats.StatOf(e.EffectId) is { Sign: > 0, Stat: not "initiative" and not "pods" } && e.Max >= 50);

    /// <summary>A pet that has eaten all it can.</summary>
    private static IReadOnlyList<(int EffectId, int Min, int Max)> Grown(Dofus2ItemTemplate pet) => !Pets.IsPet(pet.Id) ? []
        : [.. Pets.Fed(pet.Id, Pets.Fresh(pet.Id), Pets.ExperienceAt(Pets.TopLevel), out _, out _)
            .Where(e => Dofus2Stats.IsCharacteristic(e.Effect)).Select(e => (e.Effect, (int)e.Value, (int)e.Value))];

    private static double[] Sum(IEnumerable<(int EffectId, int Min, int Max)> effects)
    {
        var sum = new double[Counted.Length];
        foreach (var (effect, min, max) in effects)
            if (Dofus2Stats.StatOf(effect) is { } stat && Place.TryGetValue(stat.Stat, out int at)) sum[at] += stat.Sign > 0 ? max : -min;
        return sum;
    }

    // ----- what an item asks for ------------------------------------------------------------------------------

    private static readonly Regex Asks = new(@"^(CS|CI|CC|CA|CV|CW|CP|CM|PG|PZ)([<>=!])(\d+)$", RegexOptions.Compiled);

    private static readonly ConcurrentDictionary<string, (string What, char How, int Much)[]?> Read = new();

    /// <summary>A condition this can answer: characteristics, AP, MP and class. Quests, trades and sides are for somebody with a past.</summary>
    private static (string What, char How, int Much)[]? Conditions(string criteria) => Read.GetOrAdd(criteria, text =>
    {
        if (text.Length == 0) return [];
        var all = text.Split('&').Select(part => Asks.Match(part.Trim())).ToList();
        return all.Any(m => !m.Success) ? null : [.. all.Select(m => (m.Groups[1].Value, m.Groups[2].Value[0], int.Parse(m.Groups[3].Value)))];
    });

    private static bool Readable(string criteria) => Conditions(criteria) is not null;

    private static bool Meets(Piece piece, double[] total, int ap, int mp, int breed)
    {
        foreach (var (what, how, much) in Conditions(piece.Item.Criteria)!)
        {
            double has = what switch
            {
                "CS" => total[At("strength")], "CI" => total[At("intelligence")], "CC" => total[At("chance")], "CA" => total[At("agility")],
                "CV" => total[At("vitality")], "CW" => total[At("wisdom")], "CP" => ap, "CM" => mp, "PG" => breed, _ => 1,
            };
            if (!(how switch { '<' => has < much, '>' => has > much, '!' => has != much, _ => has == much })) return false;
        }
        return true;
    }

    // ----- the whole ------------------------------------------------------------------------------------------

    /// <summary>What each characteristic of a character starts from before it wears anything.</summary>
    public static Dictionary<string, int> Base(int breed, int level, Dofus2BotKit.Element element)
    {
        // Whoever goes to an arena has drunk its scrolls: a hundred and one of each from the middle of the game on. INFERRED.
        int scrolls = level >= 100 ? 101 : level >= 60 ? 50 : 0;
        int points = 5 * (level - 1), own = 0;
        while (Dofus2Spells.StatCost(breed, element.Stat, own) is var (cost, gain) && cost <= 3 && points >= cost)
        {
            points -= cost;
            own += gain;
        }
        var (lifeCost, lifeGain) = Dofus2Spells.StatCost(breed, Dofus2BotKit.Vitality, 0);
        var all = new[] { "strength", "intelligence", "chance", "agility", "wisdom" }.ToDictionary(s => s, _ => scrolls);
        all[element.Name] += own;
        all["vitality"] = scrolls + points / lifeCost * lifeGain;
        return all;
    }

    private sealed class Search(int breed, int level, Dofus2BotKit.Element element)
    {
        private readonly Dictionary<string, int> _base = Base(breed, level, element);
        private readonly string[] _resists = ["earthResist", "fireResist", "waterResist", "airResist", "neutralResist"];
        private readonly string _own = element.Damages[0] switch { 96 => "waterDamage", 97 => "earthDamage", 98 => "airDamage", _ => "fireDamage" };
        private readonly int _baseAp = level >= 100 ? 7 : 6;

        // The AP of whoever has everything come with the levels.
        private int WantedAp => level >= 180 ? FullAp : level >= 120 ? 10 : level >= 60 ? 9 : 8;
        private int WantedMp => level >= 180 ? FullMp : level >= 100 ? 5 : 4;

        public double Worth(Piece?[] worn)
        {
            var total = new double[Counted.Length];
            foreach (var (stat, value) in _base) total[At(stat)] = value;
            double strikes = 0;
            Dictionary<int, int>? sets = null;
            for (int slot = 0; slot < worn.Length; slot++)
            {
                if (worn[slot] is not { } piece) continue;
                for (int i = 0; i < total.Length; i++) total[i] += piece.Gives[i];
                strikes += piece.Item.SuperType == WeaponType ? Strikes(piece.Item) : 0;
                if (piece.Item.ItemSetId > 0) (sets ??= [])[piece.Item.ItemSetId] = sets.GetValueOrDefault(piece.Item.ItemSetId) + 1;
            }
            foreach (var (set, pieces) in sets ?? [])
                if (pieces > 1)
                {
                    var bonus = BonusOf(set, pieces);
                    for (int i = 0; i < total.Length; i++) total[i] += bonus[i];
                }
            int ap = _baseAp + (int)total[At("ap")], mp = Dofus2Player.BaseMovementPoints + (int)total[At("mp")];
            // Something it could not wear with the rest on is as good as nothing.
            double refused = 0;
            foreach (var piece in worn)
                if (piece is not null && !Meets(piece, total, ap, mp, breed)) refused += 3000;
            double hits = total[At(element.Name)] + total[At("power")];
            double flat = total[At("damage")] + total[At(_own)];
            // About the life a turn of it takes and the life it has: a blow is some thirty of dice, three or four of them a turn.
            double worth = hits * 1.5 + flat * 6 + total[At("vitality")] * 0.3 + Math.Min(50, total[At("critical")]) * 3 + total[At("wisdom")] * 0.2
                           + total[At("range")] * 30 + total[At("initiative")] * 0.02 + total[At("heal")] * 0.5 + strikes;
            foreach (string resist in _resists) worth += Math.Clamp(total[At(resist)], -50, 50) * 2.5;
            worth += Math.Min(ap, FullAp) * 90 - Short(WantedAp - ap, 500);
            worth += Math.Min(mp, FullMp) * 70 - Short(WantedMp - mp, 400);
            return worth - refused;

            // At the top the first missing point can be forged, a second one cannot.
            double Short(int missing, int price) => missing <= 0 ? 0 : level >= ForgedFrom ? price / 3.0 + (missing - 1) * 2000 : missing * price;
        }

        /// <summary>What a weapon of its element hits for, by the AP.</summary>
        private double Strikes(Dofus2ItemTemplate weapon) => weapon.Lines
            .Where(l => element.Damages.Contains(Dofus2Effects.DamageElement(l.Id))).Sum(l => (l.Num + Math.Max(l.Num, l.Side)) / 2.0)
            / Math.Max(1, weapon.Weapon!.ApCost) * 8;

        /// <summary>Things of its level, those with points from before too, each list with what suits it best on its own.</summary>
        private List<Piece> ChoicesOf(int superType)
        {
            const int kept = 45;
            var fitting = PiecesOf(superType).Where(p => p.Item.Level <= level && (superType != DofusType || level >= 100 || p.Item.Level >= 50)).ToList();
            double Alone(Piece p) => 1.5 * (p.Gives[At(element.Name)] + p.Gives[At("power")]) + 6 * (p.Gives[At("damage")] + p.Gives[At(_own)]) + p.Gives[At("vitality")] * 0.3
                                     + p.Gives[At("critical")] * 3 + p.Gives[At("ap")] * 250 + p.Gives[At("mp")] * 200 + p.Gives[At("range")] * 30
                                     + _resists.Sum(r => p.Gives[At(r)]) * 2.5 + (p.Item.SuperType == WeaponType ? Strikes(p.Item) : 0);
            return [.. fitting.OrderByDescending(Alone).Take(kept)];
        }

        public List<Piece?[]> Best(int wanted)
        {
            var choices = Wardrobe.Select(w => w.SuperType).Distinct().ToDictionary(t => t, ChoicesOf);
            var ofSets = Wardrobe.Select(w => w.SuperType).Distinct().Where(t => t != DofusType).SelectMany(PiecesOf)
                .Where(p => p.Item.ItemSetId > 0 && p.Item.Level <= level && p.Item.Level >= level - 70).GroupBy(p => p.Item.ItemSetId).Where(g => g.Count() >= 3).ToList();
            var found = new List<(double Worth, Piece?[] Worn)>();
            // Every set of its level dressed whole, with nothing else: the best of them are where to start from.
            var starts = ofSets.Select(set =>
            {
                var worn = new Piece?[Wardrobe.Length];
                foreach (var piece in set)
                {
                    int slot = Array.FindIndex(Wardrobe, 0, w => w.SuperType == piece.Item.SuperType);
                    if (worn[slot] is not null && piece.Item.SuperType == 3) slot++;
                    worn[slot] ??= piece;
                }
                return worn;
            }).OrderByDescending(Worth).Take(12).Append(new Piece?[Wardrobe.Length]);
            foreach (var start in starts)
            {
                var worn = (Piece?[])start.Clone();
                Improve(worn, choices);
                found.Add((Worth(worn), worn));
            }
            // The others are for variety: none that is clearly worse, or short of what its level asks.
            double least = found.Max(f => f.Worth) - 400;
            return [.. found.Where(f => f.Worth >= least).OrderByDescending(f => f.Worth).DistinctBy(f => string.Join(',', f.Worn.Select(p => p?.Item.Id ?? 0).Order())).Take(wanted).Select(f => f.Worn)];
        }

        private void Improve(Piece?[] worn, Dictionary<int, List<Piece>> choices)
        {
            double best = Worth(worn);
            for (bool better = true; better;)
            {
                better = false;
                for (int slot = 0; slot < worn.Length; slot++)
                {
                    var (was, kept) = (worn[slot], worn[slot]);
                    foreach (var piece in choices[Wardrobe[slot].SuperType])
                    {
                        // Two rings of a kind are for those outside the sets; one Dofus of each.
                        if (worn.Where((p, i) => i != slot && p?.Item.Id == piece.Item.Id).Any()) continue;
                        worn[slot] = piece;
                        double worth = Worth(worn);
                        if (worth > best + 0.5) (best, kept) = (worth, piece);
                    }
                    worn[slot] = kept;
                    better |= kept != was;
                }
            }
        }
    }

    private static readonly ConcurrentDictionary<(int Set, int Pieces), double[]> Bonuses = new();

    private static double[] BonusOf(int set, int pieces) => Bonuses.GetOrAdd((set, pieces),
        key => Sum(Dofus2ItemSets.Bonus(key.Set, key.Pieces).Select(b => (b.EffectId, b.Value, b.Value))));

    // ----- dressed --------------------------------------------------------------------------------------------

    private const int Ways = 3;
    private static readonly ConcurrentDictionary<(int Breed, int Level, string Element), Lazy<List<Piece?[]>>> Known = new();

    /// <summary>
    /// The clothes of one of them, worn: nearly the best of every roll, and where the whole is still a point short of what
    /// its level asks, that point forged onto one of them as the players did (one of AP and one of MP at most).
    /// </summary>
    public static List<Dofus2Item> Of(int breed, int level, Dofus2BotKit.Element element, Random dice)
    {
        var ways = Known.GetOrAdd((breed, level, element.Name), key => new(() => new Search(key.Breed, key.Level, element).Best(Ways))).Value;
        var worn = ways[dice.Next(ways.Count)];
        var items = new List<Dofus2Item>();
        for (int i = 0; i < worn.Length; i++)
        {
            if (worn[i] is not { } piece) continue;
            items.Add(new Dofus2Item
            {
                Uid = -(i + 1), Gid = piece.Item.Id, Quantity = 1, Position = Wardrobe[i].Slot,
                Effects = [.. piece.Effects.Where(e => Dofus2Stats.IsCharacteristic(e.EffectId)).Select(e => (e.EffectId, Rolled(e)))],
            });
        }
        if (level >= ForgedFrom)
        {
            var gear = Dofus2Stats.Of(items);
            Forge(111, FullAp - 7 - gear.GetValueOrDefault("ap"));
            Forge(128, FullMp - Dofus2Player.BaseMovementPoints - gear.GetValueOrDefault("mp"));
        }
        return items;

        int Rolled((int EffectId, int Min, int Max) e)
        {
            bool takes = Dofus2Stats.StatOf(e.EffectId)!.Value.Sign < 0;
            int give = (int)Math.Floor((e.Max - e.Min) * 0.15 * dice.NextDouble());
            return takes ? e.Min + give : e.Max - give;
        }

        void Forge(int effect, int missing)
        {
            if (missing > 0 && items.FirstOrDefault(i => i.Position is 3 or 4 or 5 or HatSlot or 7 && i.Effects.All(e => e.EffectId is not (111 or 128))) is { } bare)
                bare.Effects.Add((effect, 1));
        }
    }
}

/// <summary>
/// Everything a simulated Kolizeum character is: its points, its spells at the level it has paid for, and its clothes. It
/// adds up like a player's sheet, from the same rules.
/// </summary>
internal sealed class Dofus2BotSheet
{
    public int Breed { get; }
    public int Level { get; }
    public Dofus2BotKit.Element Element { get; }
    public IReadOnlyList<Dofus2Item> Worn { get; }
    public IReadOnlyDictionary<int, int> SpellLevels { get; }
    public Dofus2SpellBoosts Boosts { get; }

    private readonly Dictionary<string, int> _base, _gear;

    public Dofus2BotSheet(int breed, int level, Dofus2BotKit.Element element, Random dice)
    {
        (Breed, Level, Element) = (breed, level, element);
        _base = Dofus2BotDress.Base(breed, level, element);
        Worn = Dofus2BotDress.Of(breed, level, element, dice);
        _gear = Dofus2Stats.Of(Worn);
        Boosts = Dofus2SpellBoosts.Of(Worn);
        SpellLevels = Dofus2BotKit.SpellPlan(Dofus2Spells.Known(breed, level), level, element, level - 1);
    }

    public int Total(string stat) => _base.GetValueOrDefault(stat) + _gear.GetValueOrDefault(stat);
    public int Life => 50 + 5 * (Level - 1) + Total("vitality");
    public int ActionPoints => ServerSettings.Capped((Level >= 100 ? 7 : 6) + _gear.GetValueOrDefault("ap"), Dofus2Rules.Current.MaxActionPoints);
    public int MovementPoints => ServerSettings.Capped(Dofus2Player.BaseMovementPoints + _gear.GetValueOrDefault("mp"), Dofus2Rules.Current.MaxMovementPoints);
    public int Initiative => Total("strength") + Total("intelligence") + Total("chance") + Total("agility") + _gear.GetValueOrDefault("initiative");

    public (int Neutral, int Earth, int Water, int Air, int Fire) Resist => (Total("neutralResist"), Total("earthResist"), Total("waterResist"), Total("airResist"), Total("fireResist"));

    /// <summary>What it casts: its class's spells as its items let it cast them, and its weapon.</summary>
    public List<Dofus2SpellLevel> Arsenal()
    {
        var spells = SpellLevels.Select(s => Boosts.Apply(Dofus2Spells.Level(s.Key, s.Value))).OfType<Dofus2SpellLevel>().ToList();
        if (Worn.FirstOrDefault(i => i.Position == Dofus2Weapons.Slot) is { } weapon && Dofus2Weapons.BlowOf(weapon) is { } blow) spells.Add(blow);
        return spells;
    }

    /// <summary>It as the others see it, with its clothes and its pet.</summary>
    public EntityLook Look(bool female) => Dofus2PetLooks.With(Worn, Dofus2Looks.Character(Breed, female, default,
        Worn.Where(i => i.Position != 8).Select(i => Dofus2Items.SkinOf(i.Gid)).Where(s => s > 0)));
}
