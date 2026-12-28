namespace Jondo.Unity.Server.Dofus2;

internal sealed partial class Dofus2Fighter
{
    /// <summary>How many turns it has started, and what it has cast: this turn, on whom this turn, and in which turn last.</summary>
    public int Turns { get; private set; }
    private readonly Dictionary<int, int> _casts = [];
    private readonly Dictionary<(int Spell, int Target), int> _castsOn = [];
    private readonly Dictionary<int, int> _lastCast = [];
    private List<Dofus2SpellLevel>? _arsenal;

    public void StartTurn()
    {
        Turns++;
        _casts.Clear();
        _castsOn.Clear();
    }

    public void Note(Dofus2SpellLevel spell, Dofus2Fighter? target)
    {
        _casts[spell.SpellId] = _casts.GetValueOrDefault(spell.SpellId) + 1;
        _lastCast[spell.SpellId] = Turns;
        if (target is not null) _castsOn[(spell.SpellId, target.Id)] = _castsOn.GetValueOrDefault((spell.SpellId, target.Id)) + 1;
    }

    /// <summary>It has the AP for the spell, has not cast it too often this turn, has let its interval pass and is in a state to.</summary>
    public bool Ready(Dofus2SpellLevel spell) =>
        spell.ApCost <= Ap && Turns > spell.InitialCooldown
        && (spell.MaxCastPerTurn <= 0 || _casts.GetValueOrDefault(spell.SpellId) < spell.MaxCastPerTurn)
        && (spell.CastInterval <= 0 || !_lastCast.TryGetValue(spell.SpellId, out int last) || Turns - last >= spell.CastInterval)
        && Turns >= Waits.GetValueOrDefault(spell.SpellId) && StatesAllow(spell);

    /// <summary>How many more times this turn it may cast the spell on that one, its points aside.</summary>
    public int CastsLeft(Dofus2SpellLevel spell, Dofus2Fighter? target)
    {
        int left = spell.CastInterval > 0 ? 1 : int.MaxValue;
        if (spell.MaxCastPerTurn > 0) left = Math.Min(left, spell.MaxCastPerTurn - _casts.GetValueOrDefault(spell.SpellId));
        if (spell.MaxCastPerTarget > 0 && target is not null) left = Math.Min(left, spell.MaxCastPerTarget - _castsOn.GetValueOrDefault((spell.SpellId, target.Id)));
        return Math.Max(0, left);
    }

    public bool HasCast(Dofus2SpellLevel spell) => _casts.ContainsKey(spell.SpellId);

    /// <summary>Whether it cast the spell in one of its last turns before this one.</summary>
    public bool CastLately(Dofus2SpellLevel spell, int turns) => _lastCast.TryGetValue(spell.SpellId, out int last) && Turns - last < turns;

    public bool ReadyOn(Dofus2SpellLevel spell, Dofus2Fighter? target) =>
        target is null || spell.MaxCastPerTarget <= 0 || _castsOn.GetValueOrDefault((spell.SpellId, target.Id)) < spell.MaxCastPerTarget;

    /// <summary>
    /// What the server casts for it: a monster's own spells, a simulated character's damaging ones. Whoever has
    /// nothing to hurt with punches, but for a double and a summon that is not there to fight.
    /// </summary>
    public IReadOnlyList<Dofus2SpellLevel> Arsenal => _arsenal ??= ArsenalOf();

    /// <summary>A spell it has been refused: it does without it for the rest of the fight.</summary>
    public void GiveUp(int spellId) => (_arsenal ??= ArsenalOf()).RemoveAll(s => s.SpellId == spellId);

    private List<Dofus2SpellLevel> ArsenalOf()
    {
        if (Double) return [];
        if (Player is { } player)
            return [.. Dofus2Belongings.SpellsOf(player).Select(player.SpellOf).Append(Dofus2Weapons.BlowOf(player)).OfType<Dofus2SpellLevel>()];
        var spells = Kind?.SpellsAt(Grade)
                     ?? (Bot?.Spells ?? []).Select(id => Dofus2Spells.Level(id, 1)).OfType<Dofus2SpellLevel>().Where(s => s.Damages.Count > 0).ToList();
        bool hurts = spells.Any(s => s.Effects.Select(Dofus2Effects.Row).Any(r => Dofus2Effects.DamageElement(r.EffectId) != 0));
        if ((Kind is null || !hurts && (Summoner is null || spells.Count == 0))
            && Dofus2Spells.Level(Dofus2Spells.Punch, Kind is null ? 1 : Math.Clamp(Grade, 1, 5)) is { } punch)
            spells.Add(punch);
        return spells;
    }
}

/// <summary>The turns the server plays: monsters, summons and simulated Kolizeum characters.</summary>
internal sealed partial class Dofus2Fight
{
    /// <summary>The most casts in one turn, and the most summons a monster keeps at once.</summary>
    private const int MostCasts = 12, MostSummons = 4;

    /// <summary>
    /// It summons if it can; then casts whatever does its side the most good for its AP from where it stands, walks
    /// to the nearest cell something can be cast from when nothing can, and to the nearest enemy when there is none.
    /// A player who left passes.
    /// </summary>
    internal async Task AiTurnAsync(Dofus2Fighter fighter)
    {
        if (fighter.Player is not null) return;
        await FightOnAsync(fighter);
        // Images end the turn: they are for when there is nothing else left to do.
        if (fighter.Alive && !_endsTurn && !Decided && ImagesPlan(fighter) is { } trick) await CastAsync(fighter, trick.Spell, trick.Cell);
    }

    private async Task FightOnAsync(Dofus2Fighter fighter)
    {
        for (int casts = 0; casts < MostCasts && fighter.Alive && !_endsTurn && !Decided; casts++)
        {
            if ((OpensUp(fighter) ?? SummonPlan(fighter) ?? BestCast(fighter, fighter.Cell)) is { } plan)
            {
                await CastAsync(fighter, plan.Spell, plan.Cell);
                continue;
            }
            if (fighter.Mp <= 0 || Nearest(fighter) is not { } foe) return;
            var reach = Reachable(fighter.Cell, fighter.Mp);
            int stop = reach.Keys.Where(c => c != fighter.Cell).OrderBy(c => reach[c].Steps)
                .FirstOrDefault(c => BestCast(fighter, c) is not null && Arrives(fighter, reach, c), -1);
            bool attacks = stop >= 0;
            if (!attacks) stop = Closest(fighter, foe, reach);
            await WalkAsync(fighter, reach, stop);
            if (!attacks) return;
        }
    }

    /// <summary>The cell of those it can walk to that leaves it the shortest way to a foe.</summary>
    private int Closest(Dofus2Fighter fighter, Dofus2Fighter foe, Dictionary<int, (int Previous, int Steps)> reach)
    {
        var way = WayTo(foe.Cell, fighter.Cell);
        return reach.Keys.OrderBy(c => way.GetValueOrDefault(c, int.MaxValue)).ThenBy(c => Dofus2Maps.Distance(c, foe.Cell))
            .ThenBy(c => reach[c].Steps).First();
    }

    private Dofus2Fighter? Nearest(Dofus2Fighter fighter) => _fighters.Where(f => f.Alive && f.Team != fighter.Team && f.Visibility == 3)
        .OrderBy(f => Dofus2Maps.Distance(fighter.Cell, f.Cell)).ThenBy(f => f.Life).FirstOrDefault();

    // ----- choosing -------------------------------------------------------------------------------------------

    private sealed record Plan(Dofus2SpellLevel Spell, int Cell, double Worth);

    /// <summary>
    /// The spell with which a boss drops its own invulnerability, once it holds the states it asks for (Kordis, the Tengu).
    /// That it casts it as soon as it can is INFERRED.
    /// </summary>
    private Plan? OpensUp(Dofus2Fighter fighter)
    {
        if (!fighter.Holds(Invulnerable)) return null;
        foreach (var spell in fighter.Arsenal.Where(fighter.Ready))
        {
            var rows = Dofus2Effects.RowsOf(spell, false);
            if (rows.FirstOrDefault(r => r.EffectId == 952 && r.Value == Invulnerable) is not { EffectId: 952 } opens) continue;
            if (spell.StatesRequired.Any(r => r != Invulnerable) && CanAim(fighter, spell, fighter.Cell, fighter.Cell)) return new Plan(spell, fighter.Cell, 0);
            // One cast at somebody else that opens its caster: at whoever the rest of it takes, or at anybody.
            if (opens.Rule?.To?.CasterOnly != true) continue;
            var aimed = _fighters.Where(f => f.Alive && f != fighter && f.CarriedBy is null && (f.Team == fighter.Team || f.Visibility == 3)
                                             && fighter.ReadyOn(spell, f) && CanAim(fighter, spell, fighter.Cell, f.Cell))
                .OrderByDescending(f => rows.Any(r => r.EffectId == SummonInstead && Dofus2Effects.Takes(r, fighter, f)))
                .ThenBy(f => Dofus2Maps.Distance(fighter.Cell, f.Cell)).FirstOrDefault();
            if (aimed is not null) return new Plan(spell, aimed.Cell, 0);
        }
        return null;
    }

    private const int CallsAgainAfter = 3;

    /// <summary>The first summon it can bring in, or dead ally it can bring back, as near an enemy as the spell lets it.</summary>
    private Plan? SummonPlan(Dofus2Fighter fighter)
    {
        if (Nearest(fighter) is not { } foe) return null;
        bool room = SummonsOf(fighter).Count() < MostSummons, fallen = LastFallen(fighter.Team) is not null;
        foreach (var spell in fighter.Arsenal)
        {
            if (!spell.Effects.Any(e => Dofus2Effects.Row(e).EffectId switch
                {
                    SummonDouble or Summon or SummonStill => room,
                    RaisesLast or RaisesLastToo => fallen,
                    _ => false,
                })) continue;
            if (!fighter.Ready(spell) || fighter.Player is not null && !HasSlotFor(fighter, spell)) continue;
            // Whatever its data lets it, one a turn is enough.
            if (fighter.HasCast(spell)) continue;
            // Nor does a player spend each turn on calling again what dies at once, and leave itself nothing to hurt with.
            if (fighter.Player is not null && fighter.CastLately(spell, CallsAgainAfter)) continue;
            int cell = Walkable.Where(c => Free(c) && CanAim(fighter, spell, fighter.Cell, c))
                .OrderBy(c => Dofus2Maps.Distance(c, foe.Cell)).ThenBy(c => c).FirstOrDefault(-1);
            if (cell >= 0) return new Plan(spell, cell, 0);
        }
        return null;
    }

    /// <summary>The images it can surround itself with, as near an enemy as the spell takes it.</summary>
    private Plan? ImagesPlan(Dofus2Fighter fighter)
    {
        if (Nearest(fighter) is not { } foe) return null;
        foreach (var spell in fighter.Arsenal.Where(fighter.Ready))
        {
            var row = spell.Effects.Select(Dofus2Effects.Row).FirstOrDefault(r => r.EffectId is MirrorImages or MonsterImages);
            if (row.EffectId == 0) continue;
            int cell = Walkable.Where(c => Free(c) && CanAim(fighter, spell, fighter.Cell, c) && ImageCells(row, fighter.Cell, c).Any(Free))
                .OrderBy(c => Dofus2Maps.Distance(c, foe.Cell)).ThenBy(c => c).FirstOrDefault(-1);
            if (cell >= 0) return new Plan(spell, cell, 0);
        }
        return null;
    }

    /// <summary>The cast that does the most good for its AP from a cell, or none that does any; of some spells only when told which.</summary>
    private Plan? BestCast(Dofus2Fighter fighter, int from, Func<Dofus2SpellLevel, bool>? among = null)
    {
        Plan? best = null;
        foreach (var (plan, _) in Casts(fighter, from, among))
            if (plan.Worth > (best?.Worth ?? 0)) best = plan;
        return best;
    }

    /// <summary>Every cast from a cell that does some good, its worth by the AP, and whom it is aimed at.</summary>
    private IEnumerable<(Plan Plan, Dofus2Fighter Aimed)> Casts(Dofus2Fighter fighter, int from, Func<Dofus2SpellLevel, bool>? among)
    {
        foreach (var spell in fighter.Arsenal)
        {
            if (!fighter.Ready(spell) || among?.Invoke(spell) == false) continue;
            var rows = Dofus2Effects.RowsOf(spell, false);
            if (rows.Any(r => Summons(r.EffectId))) continue;
            bool eats = spell.SpellId == Carnivorous;
            foreach (var aimed in _fighters.Where(f => f.Alive && (f.Team == fighter.Team || f.Visibility == 3)))
            {
                int cell = aimed == fighter ? from : aimed.Cell;
                if (eats && aimed.Summoner is null) continue;
                if (!fighter.ReadyOn(spell, aimed) || !CanAim(fighter, spell, from, cell)) continue;
                double worth = rows.Sum(r => Worth(fighter, spell, r, from, cell)) / Math.Max(1, spell.ApCost);
                if (worth > 0) yield return (new Plan(spell, cell, worth), aimed);
            }
        }
    }

    /// <summary>The rules of where a spell can be aimed: its range, line, sight, and whether the cell must be empty or taken.</summary>
    private bool CanAim(Dofus2Fighter fighter, Dofus2SpellLevel spell, int from, int cell)
    {
        int distance = Dofus2Maps.Distance(from, cell);
        if (spell.InLine || spell.InDiagonal)
        {
            var (x, y) = Dofus2Maps.Point(from);
            var (toX, toY) = Dofus2Maps.Point(cell);
            bool line = x == toX || y == toY, diagonal = Math.Abs(x - toX) == Math.Abs(y - toY);
            if (!(spell.InLine && line || spell.InDiagonal && diagonal)) return false;
            // On the diagonal the client counts steps, not cells walked: the next cell that way is at range 1.
            if (diagonal) distance = Math.Abs(x - toX);
        }
        if (distance < spell.MinRange || distance > ReachOf(fighter, spell)) return false;
        bool taken = cell == from || At(cell) is { } there && there != fighter;
        if (spell.NeedsFreeCell && taken || spell.NeedsTakenCell && !taken) return false;
        // Somebody invisible hides nothing: the client could not show why the cast is refused.
        return !spell.NeedsSight || Dofus2Sight.Clear(from, cell, c => Dofus2Maps.LetsSightThrough(_mapId, c),
            c => At(c) is { } between && between != fighter && (between.Team == fighter.Team || between.Visibility == 3));
    }

    /// <summary>What a row is worth to the caster's side, about in life points: what it takes from foes and gives allies.</summary>
    private double Worth(Dofus2Fighter caster, Dofus2SpellLevel spell, Dofus2EffectRow row, int from, int cell)
    {
        // A glyph is worth what it would do to those on it, if they do not walk off first. Traps need a clear cell.
        if (row.EffectId is LayGlyph or LayEndGlyph)
        {
            if (_marks.Any(m => m.Author == caster && m.SpellId == spell.SpellId)
                || Dofus2Spells.Level(row.DiceNum, Math.Max(1, row.DiceSide)) is not { } laid) return 0;
            var on = Dofus2Effects.Cells(row, from, cell);
            return Dofus2Effects.RowsOf(laid, false).Sum(r => _fighters
                .Where(f => f.Alive && f != caster && on.Contains(f.Cell) && Dofus2Effects.Takes(row, caster, f)
                            && Dofus2Effects.Takes(r, caster, f))
                .Sum(f => WorthOn(caster, f, laid, r))) * 0.5;
        }
        var cells = Dofus2Effects.Cells(row, from, cell);
        double worth = 0;
        bool charges = spell.Effects.Any(e => Dofus2Effects.Row(e).EffectId == 1042);
        foreach (var target in _fighters.Where(f => f.Alive && (f.Team == caster.Team || f.Visibility == 3)))
        {
            // A charge strengthens whoever makes it, as Apply does (Furia, Boliche).
            bool taken = (row.Rule?.To is { } to ? to.CasterOnly : row.Mask == Dofus2Effects.CasterOnly || row.EffectId == 120 || charges && row.EffectId is 112 or 414)
                ? target == caster
                : cells.Contains(target == caster ? from : target.Cell) && Dofus2Effects.Takes(row, caster, target);
            if (taken) worth += WorthOn(caster, target, spell, row);
        }
        return row.Random > 0 ? worth * row.Random / 100 : worth;
    }

    internal static double WorthOn(Dofus2Fighter caster, Dofus2Fighter target, Dofus2SpellLevel spell, Dofus2EffectRow row)
    {
        int side = caster.Team == target.Team ? 1 : -1;
        double dice = row.DiceSide > row.DiceNum ? (row.DiceNum + row.DiceSide) / 2.0 : row.DiceNum;
        // Something that lasts and is already there from this spell is not worth setting again.
        bool lasts = row.Duration != 0 || Dofus2Effects.IsStat(row.EffectId);
        if (lasts && target.Buffs.Any(b => b.SpellId == spell.SpellId && b.Source == caster)) return 0;
        double boost = 5 + caster.Level * 0.15;
        // What waits does nothing yet: it counts as any boost or malus does. That it is worth the cast is INFERRED.
        if (Dofus2Triggers.Of(spell.SpellId, row) != Dofus2Trigger.None)
            return row.EffectId switch
            {
                950 or 951 or 952 => 0,
                OnBlow => side < 0 || target == caster ? boost : 0,
                _ when Dofus2Effects.Heals(row.EffectId) => side * boost,
                _ when Dofus2Effects.Shown(row.EffectId, out var later) => side * later.Sign * boost,
                _ => -side * boost,
            };
        if (Dofus2Effects.DamageElement(row.EffectId) != 0)
        {
            if (target.Holds(Invulnerable)) return 0;
            double blow = row.EffectId switch
            {
                144 => dice,
                >= 275 and <= 279 => (caster.MaxLife - caster.Life) * dice / 100,
                >= 1067 and <= 1071 => target.Life * dice / 100,
                >= 85 and <= 89 => caster.Life * dice / 100,
                672 => caster.MaxLife * dice / 200,
                _ when caster.Player is null => dice * Math.Max(0, 100 + Stat(caster, "power")) / 100 + Stat(caster, "damage"),
                _ => Expected(caster, target, row.EffectId, dice),
            };
            double loss = Math.Min(target.Life + target.Shield, blow * Math.Clamp(row.Duration, 1, 3));
            // Felling someone is worth more than the life it had left.
            return -side * (loss >= target.Life ? loss * 1.5 : loss);
        }
        if (Dofus2Effects.Heals(row.EffectId))
            return side * Math.Min(target.MaxLife - target.Life, row.EffectId == 1109 ? target.MaxLife * dice / 100 : dice) * 0.8;
        if (Dofus2Effects.Steal(row.EffectId, out _)) return -side * boost;
        if (Dofus2Effects.Shown(row.EffectId, out var stat)) return side * stat.Sign * boost;
        return row.EffectId switch
        {
            // A summon made to go off (the Xelor's needle) does not count its own end as a loss.
            141 => target == caster && caster.Summoner is not null ? 0 : side * -1.5 * target.Life,
            140 => side * -2 * boost,
            150 or 765 or 788 or 293 => side * boost,
            5 or 6 or 1103 => side < 0 ? 1 : 0,
            130 => side < 0 && target.Player is { Progress.Kamas: > 0 } ? boost : 0,
            109 => -Math.Min(caster.Life, dice) / 2,
            950 when row.Value == Invulnerable => side * 3 * boost,
            952 => target.Holds(row.Value) ? -side * boost : 0,
            Lowest or Highest or HealsWhoHits => -side * boost,
            // A poison on the points spent: some monsters have a spell that does nothing else. Its worth is INFERRED.
            OnApSpent or OnMpSpent => -side * boost,
            Immunity => side * boost,
            _ => 0,
        };
    }

    /// <summary>
    /// What a character's blow takes off, as the fight will reckon it: the element's characteristic and damage bonuses,
    /// and what the target resists of it.
    /// </summary>
    private static double Expected(Dofus2Fighter caster, Dofus2Fighter target, int effect, double dice)
    {
        int element = Dofus2Effects.DamageElement(effect);
        int stat = Stat(caster, element switch { 96 => "chance", 98 => "agility", 99 => "intelligence", _ => "strength" });
        double blow = dice * Math.Max(0, 100 + stat + Stat(caster, "power")) / 100
                      + Stat(caster, "damage") + Stat(caster, ElementOf(element) + "Damage")
                      + (element is 97 or 100 ? Stat(caster, "physicalDamage") : 0);
        var resist = target.Resist;
        int percent = element switch { 96 => resist.Water, 97 => resist.Earth, 98 => resist.Air, 99 => resist.Fire, _ => resist.Neutral };
        return Math.Max(0, (blow - Stat(target, ElementOf(element) + "Reduction")) * (100 - Math.Min(percent, 100)) / 100);
    }

    // ----- walking --------------------------------------------------------------------------------------------

    /// <summary>The cells it can walk to in so many steps (no diagonals, around fighters and holes) and from where.</summary>
    private Dictionary<int, (int Previous, int Steps)> Reachable(int from, int steps)
    {
        var reach = new Dictionary<int, (int Previous, int Steps)> { [from] = (-1, 0) };
        var queue = new Queue<int>([from]);
        while (queue.TryDequeue(out int cell))
        {
            if (reach[cell].Steps >= steps) continue;
            var (x, y) = Dofus2Maps.Point(cell);
            foreach (var (dx, dy) in new[] { (1, 0), (-1, 0), (0, 1), (0, -1) })
            {
                int next = Dofus2Maps.CellAt(x + dx, y + dy);
                if (next < 0 || reach.ContainsKey(next) || !Free(next)) continue;
                reach[next] = (cell, reach[cell].Steps + 1);
                queue.Enqueue(next);
            }
        }
        return reach;
    }

    /// <summary>
    /// How many steps each cell is from a foe, walls and holes included: the nearest cell as the crow flies may be a dead
    /// end. The others on the board are walked around, unless they shut the way: then it goes as far as they let it.
    /// </summary>
    private Dictionary<int, int> WayTo(int foe, int from)
    {
        var around = Flood(c => c == from || Free(c));
        return around.ContainsKey(from) ? around : Flood(Walkable.Contains);

        Dictionary<int, int> Flood(Func<int, bool> open)
        {
            var steps = new Dictionary<int, int> { [foe] = 0 };
            var queue = new Queue<int>([foe]);
            while (queue.TryDequeue(out int cell))
            {
                var (x, y) = Dofus2Maps.Point(cell);
                foreach (var (dx, dy) in new[] { (1, 0), (-1, 0), (0, 1), (0, -1) })
                {
                    int next = Dofus2Maps.CellAt(x + dx, y + dy);
                    if (next < 0 || steps.ContainsKey(next) || !open(next)) continue;
                    steps[next] = steps[cell] + 1;
                    queue.Enqueue(next);
                }
            }
            return steps;
        }
    }

    private static List<int> PathTo(Dictionary<int, (int Previous, int Steps)> reach, int to)
    {
        var path = new List<int>();
        for (int c = to; c >= 0; c = reach[c].Previous) path.Add(c);
        path.Reverse();
        return path;
    }

    /// <summary>Whether the foes it leaves on the way let it get that far.</summary>
    private bool Arrives(Dofus2Fighter fighter, Dictionary<int, (int Previous, int Steps)> reach, int to)
    {
        var path = PathTo(reach, to);
        return HoldsOn(fighter, path).Steps == path.Count - 1;
    }

    private async Task WalkAsync(Dofus2Fighter fighter, Dictionary<int, (int Previous, int Steps)> reach, int to)
    {
        var path = PathTo(reach, to);
        if (path.Count < 2) return;
        var keys = new List<uint>();
        for (int i = 0; i < path.Count; i++)
        {
            int dir = i + 1 < path.Count ? Dofus2Maps.Direction(path[i], path[i + 1]) : Dofus2Maps.Direction(path[i - 1], path[i]);
            keys.Add((uint)(dir << 12 | path[i]));
        }
        await SendMoveAsync(fighter, keys, to, path.Count - 1);
    }
}
