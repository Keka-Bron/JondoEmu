namespace Jondo.Unity.Server.Dofus2;

/// <summary>What the best of its blows come to: the life one AP of them takes from somebody without resistances, and how far they reach.</summary>
internal sealed record Dofus2Might(double PerAp, double PerCast, int Reach, int Element)
{
    /// <summary>Somebody that hits from this far on has no business next to its foes.</summary>
    private const int FromAfar = 4;

    public bool Shoots => Reach >= FromAfar;
}

internal sealed partial class Dofus2Fighter
{
    private Dofus2Might? _might;
    private (int Turn, int Buffs, int Spells) _mightAt;

    /// <summary>What it has walked for a better place this turn, and whether it has taken the one it ends the turn on.</summary>
    public int Strolls { get; set; }
    public bool Settled { get; set; }

    public Dofus2Might Might
    {
        get
        {
            var at = (Turns, Buffs.Count, Arsenal.Count);
            if (_might is null || _mightAt != at) (_might, _mightAt) = (MightNow(), at);
            return _might;
        }
    }

    private Dofus2Might MightNow()
    {
        var blows = new List<(double PerAp, double PerCast, int Reach, int Element)>();
        foreach (var spell in Arsenal)
            if (HitOf(spell, out int element) is > 0 and var hit)
                blows.Add((hit, hit * Math.Max(1, spell.ApCost), spell.RangeBoosts ? spell.Range + Math.Max(0, Stat("range")) : spell.Range, element));
        // One that only takes shares of a life, or hurts nobody, still has to weigh what it can do.
        if (blows.Count == 0) return new(1 + Level * 0.3, 4 + Level, 1, 0);
        var best = blows.MaxBy(b => b.PerAp);
        return new(best.PerAp, best.PerCast, blows.Where(b => b.PerAp >= best.PerAp * 0.6).Max(b => b.Reach), best.Element);
    }

    public double HitOf(Dofus2SpellLevel spell) => HitOf(spell, out _);

    /// <summary>What a spell takes from whoever it is cast on, by the AP, and in which element; 0 when it is not made to hurt.</summary>
    private double HitOf(Dofus2SpellLevel spell, out int element)
    {
        double cast = 0;
        element = 0;
        foreach (var row in Dofus2Effects.RowsOf(spell, false))
        {
            if (row.EffectId is not (>= 91 and <= 100) || row.Mask == Dofus2Effects.CasterOnly || row.Rule?.To?.CasterOnly == true) continue;
            element = Dofus2Effects.DamageElement(row.EffectId);
            cast += Blow(element, row.Average) * (row.Random > 0 ? row.Random / 100.0 : 1);
        }
        return cast / Math.Max(1, spell.ApCost) / (spell.SpellId == Dofus2Fight.Rekop ? 4 : 1);
    }

    /// <summary>A blow of so much in an element, with its characteristic and its damage bonuses, before anybody resists it.</summary>
    public double Blow(int element, double dice) =>
        dice * Math.Max(0, 100 + Stat(CharacteristicOf(element)) + Stat("power")) / 100 + Stat("damage")
        + (element is 97 or 100 ? Stat("physicalDamage") : 0);

    public static string CharacteristicOf(int element) => element switch { 96 => "chance", 98 => "agility", 99 => "intelligence", _ => "strength" };
}

/// <summary>
/// How whoever the server plays makes its turn: a monster, a summon, a simulated player. It looks at every cell it can walk
/// to and at what the AP it would have left do from there, goes where they do most, spends them in the best set of casts
/// that fits in them (what strengthens first), and ends the turn where it suits it: next to its prey, or out of its way
/// if it hits from afar.
/// </summary>
internal sealed partial class Dofus2Fight
{
    private const int MostStrolls = 3;

    /// <summary>How much better another cell has to be to walk there when it can already do something where it is.</summary>
    private const double WorthAWalk = 1.15;

    /// <summary>The next thing to do: a cast, or a walk to a cell.</summary>
    private sealed record Thought(Plan? Cast, Dictionary<int, (int Previous, int Steps)>? Reach = null, int To = -1);

    private Thought? Think(Dofus2Fighter me)
    {
        if ((OpensUp(me) ?? Calls(me)) is { } first) return new(first);
        var foe = Nearest(me);
        var reach = foe is not null && me.Mp > 0 ? Reachable(me.Cell, me.Mp) : null;
        if (reach is not null && me.Strolls < MostStrolls && Stand(me, reach) is { } stand)
        {
            me.Strolls++;
            return new(null, reach, stand);
        }
        if (Choose(me) is { } cast) return new(cast);
        if (foe is null) return null;
        if (Leap(me, foe) is { } leap) return new(leap);
        if (reach is null || me.Settled) return null;
        me.Settled = true;
        int end = me.Might.Shoots && Aside(me, foe, reach) is { } aside ? aside : Closest(me, foe, reach);
        return end == me.Cell ? null : new(null, reach, end);
    }

    /// <summary>One call a turn, or it would have nothing left to hit with; as many as it can for whoever does nothing else.</summary>
    private Plan? Calls(Dofus2Fighter me) =>
        me.Arsenal.Any(Hurts) && me.Arsenal.Any(s => me.HasCast(s) && s.Effects.Any(e => Summons(Dofus2Effects.Row(e).EffectId))) ? null : SummonPlan(me);

    // ----- the cells ------------------------------------------------------------------------------------------

    /// <summary>The cell to play from, when it is clearly better than the one it is on.</summary>
    private int? Stand(Dofus2Fighter me, Dictionary<int, (int Previous, int Steps)> reach)
    {
        double best = Suits(me, me.Cell, 0, Does(me, me.Cell, me.Ap)) * WorthAWalk;
        int? stand = null;
        foreach (int cell in reach.Keys.Where(c => c != me.Cell).OrderBy(c => reach[c].Steps).ThenBy(c => c))
        {
            // What leaving a foe costs in AP counts against the cell.
            var path = PathTo(reach, cell);
            var (steps, holds) = HoldsOn(me, path);
            if (steps != path.Count - 1) continue;
            double does = Suits(me, cell, path.Count - 1, Does(me, cell, me.Ap - holds.Sum(h => h.Ap)));
            if (does > best) (best, stand) = (does, cell);
        }
        return stand;
    }

    /// <summary>Of two cells that do as much, the farther from the foes for whoever shoots, the nearer to walk to for the rest.</summary>
    private double Suits(Dofus2Fighter me, int cell, int steps, double does) => me.Might.Shoots
        ? does * (1 + 0.02 * Math.Min(Away(me, cell), me.Might.Reach))
        : does * (1 - 0.01 * steps);

    private int Away(Dofus2Fighter me, int cell) => _fighters.Where(f => f.Alive && f.Team != me.Team && f.Visibility == 3)
        .Select(f => Dofus2Maps.Distance(cell, f.Cell)).DefaultIfEmpty(0).Min();

    /// <summary>About what so many AP do from a cell: what gives the most for them first.</summary>
    private double Does(Dofus2Fighter me, int from, int ap)
    {
        double does = 0;
        foreach (var option in Options(me, from, true).OrderByDescending(o => o.Plan.Worth))
        {
            int cost = Math.Max(1, option.Plan.Spell.ApCost), times = Math.Min(ap / cost, option.Times);
            if (times <= 0) continue;
            does += times * cost * option.Plan.Worth;
            ap -= times * cost;
        }
        return does;
    }

    /// <summary>Where whoever shoots waits for its next turn: as far as it can still hit from, or as near to that as it can walk.</summary>
    private int? Aside(Dofus2Fighter me, Dofus2Fighter foe, Dictionary<int, (int Previous, int Steps)> reach)
    {
        int wanted = me.Might.Reach;
        // Too far, or with a wall in between: it has to come nearer like anybody else.
        if (Away(me, me.Cell) > wanted || !Dofus2Sight.Clear(me.Cell, foe.Cell, c => Dofus2Maps.LetsSightThrough(_mapId, c), _ => false)) return null;
        return reach.Keys.Where(c => Away(me, c) <= wanted && (c == me.Cell || Arrives(me, reach, c)))
            .OrderByDescending(c => Away(me, c)).ThenBy(c => reach[c].Steps).ThenBy(c => c).First();
    }

    /// <summary>A jump or a charge that takes it clearly nearer to somebody it cannot get at this turn.</summary>
    private Plan? Leap(Dofus2Fighter me, Dofus2Fighter foe)
    {
        const int worthIt = 3;
        if (me.Settled) return null;
        Dictionary<int, int>? way = null;
        Plan? best = null;
        int nearest = int.MaxValue;
        foreach (var spell in me.Arsenal)
        {
            if (!spell.Effects.Any(e => Dofus2Effects.Row(e).EffectId == 4) || me.HasCast(spell) || !me.Ready(spell)) continue;
            way ??= WayTo(foe.Cell, me.Cell);
            int from = way.GetValueOrDefault(me.Cell, int.MaxValue);
            // What its legs will do of it anyway does not count, nor what would take it nearer than it wants to be.
            int most = Math.Max(me.Might.Shoots ? me.Might.Reach : 1, 1);
            if (from - Math.Max(0, me.Mp) <= most) continue;
            foreach (int cell in Walkable)
            {
                int left = way.GetValueOrDefault(cell, int.MaxValue);
                if (left >= nearest || from - left < worthIt || !Free(cell) || !CanAim(me, spell, me.Cell, cell)) continue;
                (nearest, best) = (left, new Plan(spell, cell, 0));
            }
        }
        return best;
    }

    // ----- the casts ------------------------------------------------------------------------------------------

    private static bool Hurts(Dofus2SpellLevel spell) => Dofus2Effects.RowsOf(spell, false).Any(r =>
        Dofus2Effects.DamageElement(r.EffectId) != 0 && r.Mask != Dofus2Effects.CasterOnly && r.Rule?.To?.CasterOnly != true);

    private static readonly HashSet<string> ForBlows = ["ap", "power", "strength", "intelligence", "chance", "agility", "damage", "physicalDamage", "critical", "range"];

    /// <summary>What it gives is over with the turn and only makes blows better: it is for the blows of this one.</summary>
    private static bool OnlyForNow(Dofus2SpellLevel spell)
    {
        var lasting = Dofus2Effects.RowsOf(spell, false).Where(r => r.Duration != 0).ToList();
        return !Hurts(spell) && !Mends(spell) && lasting.Count > 0
            && lasting.All(r => r.Duration == 1 && Dofus2Effects.Shown(r.EffectId, out var stat) && ForBlows.Contains(stat.Stat));
    }

    private static bool Mends(Dofus2SpellLevel spell) => Dofus2Effects.RowsOf(spell, false).Any(r => Dofus2Effects.Heals(r.EffectId));

    /// <summary>A cast that does some good, and how many times more it can be made this turn.</summary>
    private readonly record struct Option(Plan Plan, int Times);

    /// <summary>
    /// Of the sets of casts that fit in its AP, the one that does most; and of that one what strengthens first, then the
    /// best blow. It thinks again after each.
    /// </summary>
    private Plan? Choose(Dofus2Fighter me)
    {
        var options = Options(me, me.Cell, false).Where(o => o.Times > 0).ToList();
        var set = BestSet(me, options);
        // To get ready for blows that do not come is to hurt oneself for nothing: some of it costs life.
        if (!set.Any(p => Hurts(p.Spell)) && set.Any(Idle)) set = BestSet(me, [.. options.Where(o => !Idle(o.Plan))]);
        return set.OrderBy(p => Hurts(p.Spell) || Mends(p.Spell)).ThenByDescending(p => p.Worth).FirstOrDefault();

        bool Idle(Plan plan) => plan.Cell == me.Cell && OnlyForNow(plan.Spell);
    }

    private static List<Plan> BestSet(Dofus2Fighter me, List<Option> options)
    {
        if (options.Count == 0) return [];
        if (options.Where(o => o.Plan.Spell.ApCost <= 0).Select(o => o.Plan).MaxBy(p => p.Worth) is { } free) return [free];
        int ap = Math.Min(me.Ap, 60);
        var best = new double[ap + 1];
        var taken = new List<int>[ap + 1];
        for (int i = 0; i <= ap; i++) taken[i] = [];
        for (int o = 0; o < options.Count; o++)
        {
            var (plan, times) = options[o];
            int cost = plan.Spell.ApCost, already = me.TimesCast(plan.Spell);
            for (int n = 0; n < Math.Min(times, ap / cost); n++)
                for (int left = ap; left >= cost; left--)
                {
                    // The same again and again is easy to read and to answer: of two that do about as much, one of each.
                    double with = best[left - cost] + plan.Worth * cost * Math.Max(0.6, 1 - 0.12 * (already + n));
                    if (with <= best[left]) continue;
                    best[left] = with;
                    taken[left] = [.. taken[left - cost], o];
                }
        }
        return [.. taken[ap].Select(o => options[o].Plan)];
    }

    /// <summary>
    /// For each spell, where it does most good from a cell, its worth by the AP. Where to stand is asked of every cell
    /// around, so <paramref name="quick"/> leaves out what does not change with the place, and the finer aims.
    /// </summary>
    private List<Option> Options(Dofus2Fighter me, int from, bool quick)
    {
        var options = new List<Option>();
        foreach (var spell in me.Arsenal)
        {
            if (!me.Ready(spell)) continue;
            var rows = Dofus2Effects.RowsOf(spell, false);
            // Nor does it pick anybody up: whoever is carried is out of everybody's reach.
            if (rows.Any(r => Summons(r.EffectId) || r.EffectId is MirrorImages or MonsterImages or Carries)) continue;
            bool hurts = Hurts(spell), mends = Mends(spell);
            // What only strengthens or weakens is cast once a turn.
            if (!hurts && !mends && me.HasCast(spell)) continue;
            if (quick && !hurts && !mends && spell.Range == 0) continue;
            Plan? best = null;
            Dofus2Fighter? on = null;
            bool eats = spell.SpellId == Carnivorous;
            foreach (var aimed in _fighters)
            {
                if (!aimed.Alive || aimed.Team != me.Team && aimed.Visibility != 3 || eats && aimed.Summoner is null) continue;
                Weigh(aimed == me ? from : aimed.Cell, aimed);
            }
            if (!eats && Loose(spell, rows, hurts, quick) is { } around)
                foreach (int cell in around) Weigh(cell, null);
            if (best is not null) options.Add(new(best, hurts || mends ? me.CastsLeft(spell, on) : Math.Min(1, me.CastsLeft(spell, on))));

            void Weigh(int cell, Dofus2Fighter? aimed)
            {
                // What heals is not for a foe, whatever it takes from it besides.
                if (mends && !hurts && aimed is not null && aimed.Team != me.Team) return;
                if (!me.ReadyOn(spell, aimed) || !CanAim(me, spell, from, cell)) return;
                double worth = (rows.Sum(r => Worth(me, spell, r, from, cell)) + OfBombs(me, rows, from, cell, aimed)) / Math.Max(1, spell.ApCost);
                if (worth > (best?.Worth ?? 0)) (best, on) = (new Plan(spell, cell, worth), aimed);
            }

            List<int>? Loose(Dofus2SpellLevel s, List<Dofus2EffectRow> all, bool blow, bool hurried)
            {
                int wide = 0;
                bool empty = s.NeedsFreeCell || all.Any(r => r.EffectId is 4 or LayTrap or PutsBomb);
                foreach (var row in all)
                    if (row.Shape is not ('P' or '\0' or 'A' or 'a')) wide = Math.Max(wide, row.Size);
                bool lays = all.Any(r => r.EffectId is LayTrap or PutsBomb);
                if (s.NeedsTakenCell || (hurried ? !(empty && blow) : !empty && wide == 0) || !blow && !lays && !all.Any(r => r.EffectId is LayGlyph or LayEndGlyph) && wide == 0) return null;
                int near = Math.Clamp(Math.Max(wide, lays ? BlastReach : 1), 1, 3), far = ReachOf(me, s);
                var foes = _fighters.Where(f => f.Alive && f.Team != me.Team && f.Visibility == 3 && Dofus2Maps.Distance(from, f.Cell) <= far + near).Select(f => f.Cell).ToList();
                if (foes.Count == 0) return null;
                return [.. Walkable.Where(c => Dofus2Maps.Distance(from, c) <= far && foes.Any(f => Dofus2Maps.Distance(f, c) <= near) && At(c) is null)];
            }
        }
        return options;
    }

    // ----- the Rogue's bombs ----------------------------------------------------------------------------------

    /// <summary>
    /// What a bomb put there, or one set off there, does. One that is put has to wait and its foe may walk away, but it
    /// grows, walls its foe in with the next one and goes off with the others for the points of one; one just put is only set
    /// off to fell somebody, and one that could still grow for a little less. The shares are ours.
    /// </summary>
    private double OfBombs(Dofus2Fighter rogue, List<Dofus2EffectRow> rows, int from, int cell, Dofus2Fighter? aimed)
    {
        const double later = 1.25, unripe = 0.7;
        double worth = 0;
        foreach (var row in rows)
        {
            if (row.EffectId == PutsBomb && Dofus2Monsters.Bomb(row.DiceNum) is { } bomb)
            {
                if (aimed is not null)
                {
                    if (aimed != rogue && Dofus2Spells.Level(bomb.Instant, row.DiceSide) is { } instant) worth += Blows(rogue, instant, cell, 0);
                    continue;
                }
                var mine = BombsOf(rogue).ToList();
                if (mine.Count >= MostBombs || Dofus2Spells.Level(bomb.Explosion, row.DiceSide) is not { } boom) continue;
                worth += Blows(rogue, boom, cell, 40) * later;
                if (Dofus2Spells.Level(bomb.Wall, row.DiceSide) is { } wall)
                    foreach (var other in mine.Where(b => b.Bomb == bomb))
                        foreach (int between in Line(cell, other.Cell))
                            if (At(between) is { } caught && caught.Team != rogue.Team) worth += Blows(rogue, wall, between, ComboOf(other));
            }
            else if (row.EffectId == Explodes && row.Duration == 0 && aimed?.Bomb is not null && aimed.Summoner == rogue && !Holds(aimed, Powder))
            {
                var chain = Chain(aimed);
                int combo = chain.Sum(ComboOf);
                double does = chain.Sum(b => Dofus2Spells.Level(b.Bomb!.Explosion, b.Grade) is { } boom ? Blows(rogue, boom, b.Cell, combo) : 0);
                int age = chain.Max(b => b.BombAge);
                bool fells = _fighters.Any(f => f.Alive && f.Team != rogue.Team && f.Summoner is null && does >= f.Life + f.Shield
                                                && chain.Any(b => Dofus2Maps.Distance(b.Cell, f.Cell) <= BlastReach));
                worth += fells || age >= 2 ? does : age == 1 ? does * unripe : 0;
            }
        }
        return worth;
    }

    /// <summary>A bomb's spell going off on a cell.</summary>
    private double Blows(Dofus2Fighter rogue, Dofus2SpellLevel spell, int cell, int combo)
    {
        double worth = 0;
        foreach (var row in Dofus2Effects.RowsOf(spell, false).Distinct())
        {
            if (Dofus2Effects.DamageElement(row.EffectId) is not (> 0 and var element)) continue;
            var on = Dofus2Effects.Cells(row, cell, cell);
            double more = 1 + combo / (100.0 + Math.Max(0, Stat(rogue, Dofus2Fighter.CharacteristicOf(element)) + Stat(rogue, "power")));
            foreach (var target in _fighters)
                if (target.Alive && target.Bomb is null && (target.Team == rogue.Team || target.Visibility == 3) && on.Contains(target.Cell) && Dofus2Effects.Takes(row, rogue, target))
                    worth += WorthOn(rogue, target, spell, row) * more;
        }
        return worth;
    }

    /// <summary>The cells between two bombs that could hold a wall; none when they could not.</summary>
    private static IEnumerable<int> Line(int a, int b)
    {
        var (x, y) = Dofus2Maps.Point(a);
        var (toX, toY) = Dofus2Maps.Point(b);
        int distance = Math.Abs(toX - x) + Math.Abs(toY - y);
        if (x != toX && y != toY || distance is < WallFrom or > WallTo) return [];
        return Enumerable.Range(1, distance - 1).Select(i => Dofus2Maps.CellAt(x + Math.Sign(toX - x) * i, y + Math.Sign(toY - y) * i));
    }
}
