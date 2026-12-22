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

    /// <summary>It has the AP for the spell, has not cast it too often this turn and has let its interval pass.</summary>
    public bool Ready(Dofus2SpellLevel spell) =>
        spell.ApCost <= Ap && Turns > spell.InitialCooldown
        && (spell.MaxCastPerTurn <= 0 || _casts.GetValueOrDefault(spell.SpellId) < spell.MaxCastPerTurn)
        && (spell.CastInterval <= 0 || !_lastCast.TryGetValue(spell.SpellId, out int last) || Turns - last >= spell.CastInterval);

    public bool HasCast(Dofus2SpellLevel spell) => _casts.ContainsKey(spell.SpellId);

    public bool ReadyOn(Dofus2SpellLevel spell, Dofus2Fighter? target) =>
        target is null || spell.MaxCastPerTarget <= 0 || _castsOn.GetValueOrDefault((spell.SpellId, target.Id)) < spell.MaxCastPerTarget;

    /// <summary>
    /// What the server casts for it: a monster's own spells, a simulated character's damaging ones. Whoever has
    /// nothing to hurt with punches, but for a double and a summon that is not there to fight.
    /// </summary>
    public IReadOnlyList<Dofus2SpellLevel> Arsenal => _arsenal ??= ArsenalOf();

    private List<Dofus2SpellLevel> ArsenalOf()
    {
        if (Double) return [];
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
            if ((SummonPlan(fighter) ?? BestCast(fighter, fighter.Cell)) is { } plan)
            {
                await CastAsync(fighter, plan.Spell, plan.Cell);
                continue;
            }
            if (fighter.Mp <= 0 || Nearest(fighter) is not { } foe) return;
            var reach = Reachable(fighter.Cell, fighter.Mp);
            int stop = reach.Keys.Where(c => c != fighter.Cell).OrderBy(c => reach[c].Steps)
                .FirstOrDefault(c => BestCast(fighter, c) is not null, -1);
            bool attacks = stop >= 0;
            if (!attacks) stop = reach.Keys.OrderBy(c => Dofus2Maps.Distance(c, foe.Cell)).ThenBy(c => reach[c].Steps).First();
            await WalkAsync(fighter, reach, stop);
            if (!attacks) return;
        }
    }

    private Dofus2Fighter? Nearest(Dofus2Fighter fighter) => _fighters.Where(f => f.Alive && f.Team != fighter.Team && f.Visibility == 3)
        .OrderBy(f => Dofus2Maps.Distance(fighter.Cell, f.Cell)).ThenBy(f => f.Life).FirstOrDefault();

    // ----- choosing -------------------------------------------------------------------------------------------

    private sealed record Plan(Dofus2SpellLevel Spell, int Cell, double Worth);

    /// <summary>The first summon it can bring in, as near an enemy as the spell lets it.</summary>
    private Plan? SummonPlan(Dofus2Fighter fighter)
    {
        if (SummonsOf(fighter).Count() >= MostSummons || Nearest(fighter) is not { } foe) return null;
        foreach (var spell in fighter.Arsenal)
        {
            if (!spell.Effects.Any(e => Dofus2Effects.Row(e).EffectId is SummonDouble or Summon or SummonStill)) continue;
            if (!fighter.Ready(spell)) continue;
            // Whatever its data lets it, one a turn is enough.
            if (fighter.HasCast(spell)) continue;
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

    /// <summary>The cast that does the most good for its AP from a cell, or none that does any.</summary>
    private Plan? BestCast(Dofus2Fighter fighter, int from)
    {
        Plan? best = null;
        foreach (var spell in fighter.Arsenal)
        {
            if (!fighter.Ready(spell)) continue;
            var rows = spell.Effects.Select(Dofus2Effects.Row).ToList();
            if (rows.Any(r => Summons(r.EffectId))) continue;
            foreach (var aimed in _fighters.Where(f => f.Alive && (f.Team == fighter.Team || f.Visibility == 3)))
            {
                int cell = aimed == fighter ? from : aimed.Cell;
                if (!fighter.ReadyOn(spell, aimed) || !CanAim(fighter, spell, from, cell)) continue;
                double worth = rows.Sum(r => Worth(fighter, spell, r, from, cell)) / Math.Max(1, spell.ApCost);
                if (worth > 0 && worth > (best?.Worth ?? 0)) best = new Plan(spell, cell, worth);
            }
        }
        return best;
    }

    /// <summary>The rules of where a spell can be aimed: its range, line, sight, and whether the cell must be empty or taken.</summary>
    private bool CanAim(Dofus2Fighter fighter, Dofus2SpellLevel spell, int from, int cell)
    {
        int distance = Dofus2Maps.Distance(from, cell);
        if (distance < spell.MinRange || distance > ReachOf(fighter, spell)) return false;
        bool taken = cell == from || At(cell) is { } there && there != fighter;
        if (spell.NeedsFreeCell && taken || spell.NeedsTakenCell && !taken) return false;
        if (spell.InLine || spell.InDiagonal)
        {
            var (x, y) = Dofus2Maps.Point(from);
            var (toX, toY) = Dofus2Maps.Point(cell);
            bool line = x == toX || y == toY, diagonal = Math.Abs(x - toX) == Math.Abs(y - toY);
            if (!(spell.InLine && line || spell.InDiagonal && diagonal)) return false;
        }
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
            return laid.Effects.Select(Dofus2Effects.Row).Sum(r => _fighters
                .Where(f => f.Alive && f != caster && on.Contains(f.Cell) && Dofus2Effects.Takes(row.Mask, caster, f)
                            && Dofus2Effects.Takes(r.Mask, caster, f))
                .Sum(f => WorthOn(caster, f, laid, r))) * 0.5;
        }
        var cells = Dofus2Effects.Cells(row, from, cell);
        double worth = 0;
        foreach (var target in _fighters.Where(f => f.Alive && (f.Team == caster.Team || f.Visibility == 3)))
        {
            bool taken = row.Mask == Dofus2Effects.CasterOnly || row.EffectId == 120
                ? target == caster
                : cells.Contains(target == caster ? from : target.Cell) && Dofus2Effects.Takes(row.Mask, caster, target);
            if (taken) worth += WorthOn(caster, target, spell, row);
        }
        return row.Random > 0 ? worth * row.Random / 100 : worth;
    }

    private static double WorthOn(Dofus2Fighter caster, Dofus2Fighter target, Dofus2SpellLevel spell, Dofus2EffectRow row)
    {
        int side = caster.Team == target.Team ? 1 : -1;
        double dice = row.DiceSide > row.DiceNum ? (row.DiceNum + row.DiceSide) / 2.0 : row.DiceNum;
        // Something that lasts and is already there from this spell is not worth setting again.
        bool lasts = row.Duration != 0 || Dofus2Effects.IsStat(row.EffectId);
        if (lasts && target.Buffs.Any(b => b.SpellId == spell.SpellId && b.Source == caster)) return 0;
        double boost = 5 + caster.Level * 0.15;
        if (Dofus2Effects.DamageElement(row.EffectId) != 0)
        {
            double blow = row.EffectId switch
            {
                >= 85 and <= 89 => caster.Life * dice / 100,
                672 => caster.MaxLife * dice / 200,
                _ => dice * Math.Max(0, 100 + Stat(caster, "power")) / 100 + Stat(caster, "damage"),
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
            141 => side * -1.5 * target.Life,
            140 => side * -2 * boost,
            150 or 765 or 788 or 293 => side * boost,
            5 or 6 or 1103 => side < 0 ? 1 : 0,
            _ => 0,
        };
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

    private async Task WalkAsync(Dofus2Fighter fighter, Dictionary<int, (int Previous, int Steps)> reach, int to)
    {
        var path = new List<int>();
        for (int c = to; c >= 0; c = reach[c].Previous) path.Add(c);
        path.Reverse();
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
