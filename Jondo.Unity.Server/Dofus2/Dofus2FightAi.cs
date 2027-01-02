namespace Jondo.Unity.Server.Dofus2;

internal sealed partial class Dofus2Fighter
{
    /// <summary>How many turns it has started, and what it has cast: this turn, on whom this turn, and in which turn last.</summary>
    public int Turns { get; private set; }
    private readonly Dictionary<int, int> _casts = [];
    private readonly Dictionary<(int Spell, int Target), int> _castsOn = [];
    private readonly Dictionary<int, int> _lastCast = [];

    /// <summary>How many times it has cast each spell since the fight began, for the tests.</summary>
    internal Dictionary<int, int> Casts { get; } = [];
    private List<Dofus2SpellLevel>? _arsenal;

    public void StartTurn()
    {
        Turns++;
        _casts.Clear();
        _castsOn.Clear();
        (Strolls, Settled) = (0, false);
    }

    public void Note(Dofus2SpellLevel spell, Dofus2Fighter? target)
    {
        _casts[spell.SpellId] = _casts.GetValueOrDefault(spell.SpellId) + 1;
        _lastCast[spell.SpellId] = Turns;
        Casts[spell.SpellId] = Casts.GetValueOrDefault(spell.SpellId) + 1;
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

    public int TimesCast(Dofus2SpellLevel spell) => _casts.GetValueOrDefault(spell.SpellId);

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

    private const int MonsterBlow = 213;

    private List<Dofus2SpellLevel> ArsenalOf()
    {
        if (Double) return [];
        if (Player is { } player)
            return [.. Dofus2Belongings.SpellsOf(player).Select(player.SpellOf).Append(Dofus2Weapons.BlowOf(player)).OfType<Dofus2SpellLevel>()];
        if (Bot?.Sheet is { } sheet) return sheet.Arsenal();
        var spells = Kind?.SpellsAt(Grade)
                     ?? (Bot?.Spells ?? []).Select(id => Dofus2Spells.Level(id, 1)).OfType<Dofus2SpellLevel>().Where(s => s.Damages.Count > 0).ToList();
        bool hurts = spells.Any(s => s.Effects.Select(Dofus2Effects.Row).Any(r => Dofus2Effects.DamageElement(r.EffectId) != 0));
        // A monster's plain blow is the client's spell for it (Frappe), which most of those with no other have.
        if ((Kind is null || !hurts && (Summoner is null || spells.Count == 0))
            && Dofus2Spells.Level(Kind is null ? Dofus2Spells.Punch : MonsterBlow, Kind is null ? 1 : Math.Clamp(Grade, 1, 6)) is { } punch)
            spells.Add(punch);
        return spells;
    }
}

/// <summary>The turns the server plays: monsters, summons and simulated Kolizeum characters.</summary>
internal sealed partial class Dofus2Fight
{
    /// <summary>The most casts in one turn, and the most summons a monster keeps at once.</summary>
    private const int MostCasts = 24, MostSummons = 4;

    /// <summary>
    /// It thinks of one thing at a time, and again after each, until nothing is left worth doing (Dofus2FightMind).
    /// A player who left passes.
    /// </summary>
    internal async Task AiTurnAsync(Dofus2Fighter fighter)
    {
        if (fighter.Player is not null) return;
        await FightOnAsync(fighter);
        // Images end the turn: they are for when there is nothing else left to do.
        if (fighter.Alive && !_endsTurn && !Decided && ImagesPlan(fighter) is { } trick) await CastAsync(fighter, trick.Spell, trick.Cell);
    }

    /// <summary>A whole turn as the fight plays it, without its clock or its clients: how the tests watch these minds.</summary>
    internal async Task RehearseTurnAsync(Dofus2Fighter fighter, bool plays = true)
    {
        _endsTurn = false;
        fighter.Punished.Clear();
        fighter.StartTurn();
        fighter.TurnCell = fighter.Cell;
        CountDown(fighter);
        (fighter.Ap, fighter.Mp) = (fighter.MaxAp, fighter.MaxMp);
        CountDownMarks(fighter);
        GrowBombs(fighter);
        await EachTurnAsync(fighter);
        await GlyphsAsync(fighter, LayGlyph);
        if (plays && fighter.Alive && !Decided && !fighter.Buffs.Any(b => b.EffectId == 140)) await AiTurnAsync(fighter);
        if (fighter.Alive && !Decided) await GlyphsAsync(fighter, LayEndGlyph);
    }

    internal IReadOnlyList<Dofus2Fighter> Board => _fighters;

    /// <summary>How far it has come and what life everybody has left, for whoever wonders why it does not end.</summary>
    internal string Standing => $"round {_round}: " + string.Join(", ", _fighters.ToArray().Select(f => $"{f.Kind?.Id ?? f.Id}{(f.Summoner is null ? "" : " (called)")} {f.Life}/{f.MaxLife} at {f.Cell}"));

    private async Task FightOnAsync(Dofus2Fighter fighter)
    {
        for (int moves = 0; moves < MostCasts && fighter.Alive && !_endsTurn && !Decided; moves++)
        {
            if (Think(fighter) is not { } thought) return;
            if (thought.Cast is { } plan) await CastAsync(fighter, plan.Spell, plan.Cell);
            else await WalkAsync(fighter, thought.Reach!, thought.To);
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
            if (!fighter.Ready(spell) || fighter.Kind is null && !HasSlotFor(fighter, spell)) continue;
            // Whatever its data lets it, one a turn is enough.
            if (fighter.HasCast(spell)) continue;
            // Nor does a player spend each turn on calling again what dies at once, and leave itself nothing to hurt with.
            if (fighter.Kind is null && fighter.CastLately(spell, CallsAgainAfter)) continue;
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
        // A trap is for whoever comes: laid between it and the nearest foe, next to that one, and on nobody.
        if (row.EffectId == LayTrap)
        {
            if (Nearest(caster) is not { } comes || Dofus2Maps.Distance(cell, comes.Cell) > 2 || Dofus2Maps.Distance(cell, from) >= Dofus2Maps.Distance(comes.Cell, from)
                || _marks.Any(m => m.IsTrap && m.Cells.Contains(cell)) || Dofus2Spells.Level(row.DiceNum, Math.Max(1, row.DiceSide)) is not { } hidden) return 0;
            var under = Dofus2Effects.Cells(row, from, cell);
            if (_fighters.Any(f => f.Alive && under.Contains(f.Cell))) return 0;
            return Dofus2Effects.RowsOf(hidden, false).Where(r => Dofus2Effects.Takes(r, caster, comes)).Sum(r => WorthOn(caster, comes, hidden, r)) * 0.5;
        }
        // A glyph is worth what it would do to those on it, if they do not walk off first.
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

    /// <summary>
    /// What a row does to one fighter for the caster's side, in life points: what it takes from a foe or gives an ally, now
    /// or while it lasts. Everything else is brought to the same scale by the blows it adds, saves or takes away.
    /// </summary>
    internal static double WorthOn(Dofus2Fighter caster, Dofus2Fighter target, Dofus2SpellLevel spell, Dofus2EffectRow row)
    {
        int side = caster.Team == target.Team ? 1 : -1;
        double dice = row.Average;
        // Something that lasts and is already there from this spell is not worth setting again, but for what piles up: each time less.
        double fresh = 1;
        if (row.Duration != 0 || Dofus2Effects.IsStat(row.EffectId))
        {
            int there = target.Buffs.Count(b => b.SpellId == spell.SpellId && b.Source == caster);
            if (there > 0)
            {
                bool piles = row.Duration != 0 && (Dofus2Effects.IsStat(row.EffectId) || Dofus2Effects.DamageElement(row.EffectId) != 0);
                if (!piles || spell.MaxStack > 0 && target.Buffs.Count(b => b.SpellId == spell.SpellId && b.Source == caster && b.Row.EffectId == row.EffectId) >= spell.MaxStack)
                    return 0;
                fresh = 1 / (1 + there * 0.5);
            }
        }
        // Anything that is not life, by the blow it takes the place of: a point of movement is never worth a bite.
        double boost = Math.Max(caster.Might.PerAp * 0.6, Math.Min(5 + caster.Level * 0.15, caster.Might.PerAp * 1.2));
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
                144 or 82 => dice,
                >= 275 and <= 279 => (caster.MaxLife - caster.Life) * dice / 100,
                >= 1067 and <= 1071 => target.Life * dice / 100,
                >= 85 and <= 89 => caster.Life * dice / 100,
                672 => caster.MaxLife * dice / 200,
                _ => Expected(caster, target, row.EffectId, dice),
            };
            // Of Rekop's four ways only one comes out.
            double loss = Math.Min(target.Life + target.Shield, spell.SpellId == Rekop ? blow / 4 : blow * Math.Clamp(row.Duration, 1, 3)) * fresh;
            // Felling someone is worth more than the life it had left: it plays no more, so nothing else done to it with the
            // same turn is worth as much. And so is going on with whoever is nearly down.
            double worth = loss >= target.Life ? loss * 1.5 + caster.Might.PerAp * caster.MaxAp : loss * (1.25 - 0.25 * target.Life / Math.Max(1, target.MaxLife));
            // What it loses brings its end nearer, and with it the end of its own blows. Without this, somebody whose blows are
            // weak against it (a Manitas resists nine tenths of everything) heals and weakens it for ever.
            if (side < 0) worth += Math.Min(1, loss / Math.Max(1, target.Life)) * Math.Min(target.Might.PerAp * target.MaxAp, caster.MaxLife) * 2;
            // A summon falls with its master: that one first, unless the summon is all there is.
            if (side < 0 && target.Summoner is not null) worth *= target.Still ? 0.3 : 0.6;
            if (side < 0 && Dofus2Effects.StealsLife(row.EffectId)) worth += Math.Min(loss / 2, caster.MaxLife - caster.Life) * 0.8;
            return -side * worth;
        }
        if (Dofus2Effects.Heals(row.EffectId))
        {
            double healed = row.EffectId switch
            {
                143 => dice,
                1109 => target.MaxLife * dice / 100,
                _ => dice * (100 + Math.Max(0, Stat(caster, "intelligence"))) / 100 + Stat(caster, "heal"),
            };
            // A scratch can wait; somebody about to fall cannot.
            double urge = 0.2 + 1.5 * (1 - (double)target.Life / Math.Max(1, target.MaxLife));
            // Another summon can be called: it is not worth the turns it takes to keep one up.
            if (side > 0 && target.Summoner is not null && caster.Summoner is null) urge *= 0.4;
            return side * Math.Min(target.MaxLife - target.Life, healed * Math.Clamp(row.Duration, 1, 3)) * urge * fresh;
        }
        if (Dofus2Effects.Steal(row.EffectId, out var steal) && Dofus2Effects.Shown(steal.Loss, out var lost) && Dofus2Effects.Shown(steal.Gain, out var gained))
            return side > 0 ? (target == caster ? 0 : -boost)
                : (StatWorth(target, lost.Stat, dice, row.Duration, boost) + StatWorth(caster, gained.Stat, dice, row.Duration, boost)) * fresh;
        if (Dofus2Effects.Shown(row.EffectId, out var stat))
        {
            double amount = row.EffectId is 1078 or 1033 ? target.MaxLife * dice / 100 : row.EffectId == 1039 ? caster.MaxLife * dice / 100
                : row.EffectId == 1048 ? target.Life * dice / 100 : dice;
            return side * stat.Sign * StatWorth(target, stat.Stat, amount, row.Duration, boost) * fresh;
        }
        return row.EffectId switch
        {
            // A summon made to go off (the Xelor's needle), or a monster (a shell), does not count its own end as a loss.
            141 => target == caster && (caster.Summoner is not null || caster.Kind is not null) ? 0 : side * -1.5 * target.Life,
            // A turn it does not play is a turn of blows.
            140 => side * -Math.Min(target.Might.PerAp * target.MaxAp, target.MaxLife),
            150 or 765 or 788 or 293 => side * boost,
            // Whoever shoots is glad to have them farther, whoever does not to have them nearer.
            5 or 1103 => side < 0 ? caster.Might.Shoots ? boost / 2 : 1 : 0,
            6 => side < 0 ? caster.Might.Shoots ? 0.5 : boost / 2 : 0,
            130 => side < 0 && target.Player is { Progress.Kamas: > 0 } ? boost : 0,
            109 => -Math.Min(caster.Life, dice) / 2,
            950 when row.Value == Invulnerable => side * 3 * boost,
            950 => StateWorth(caster, target, row.Value, side, boost),
            951 when side > 0 && target == caster && target.Holds(row.Value) => StateWorth(caster, target, row.Value, side, boost),
            952 => target.Holds(row.Value) ? -side * boost : 0,
            Lowest or Highest or HealsWhoHits => -side * boost,
            // A poison on the points spent: some monsters have a spell that does nothing else. Its worth is INFERRED.
            OnApSpent or OnMpSpent => -side * boost,
            Immunity => side * boost,
            _ => 0,
        };
    }

    /// <summary>What so much of a stat comes to for whoever holds it, over the turns it lasts: three at most, the fight may be over by then.</summary>
    private static double StatWorth(Dofus2Fighter holder, string stat, double amount, int duration, double boost)
    {
        int turns = duration < 0 ? 3 : Math.Clamp(duration, 1, 3);
        var might = holder.Might;
        double turn = might.PerAp * holder.MaxAp;
        double raised = 100 + Math.Max(0, holder.Stat(Dofus2Fighter.CharacteristicOf(might.Element)) + holder.Stat("power"));
        double blows = turn / Math.Max(1, might.PerCast);
        return stat switch
        {
            "ap" => Math.Min(amount, holder.MaxAp) * might.PerAp * turns,
            "power" => turn * amount / raised * turns,
            "strength" or "chance" or "agility" or "intelligence" =>
                stat == Dofus2Fighter.CharacteristicOf(might.Element) ? turn * amount / raised * turns : boost / 4,
            "damage" => amount * blows * turns,
            "physicalDamage" => might.Element is 97 or 100 ? amount * blows * turns : 0,
            "critical" => turn * amount / 100 * turns,
            "shield" => amount * 0.5,
            "vitality" => amount * 0.3,
            "allResist" => amount * (5 + holder.Level) / 20 * turns,
            // To walk or to reach farther is not a blow: two foes side by side need neither.
            "range" => boost * (might.Shoots ? 0.5 : 0.25),
            "mp" => boost * 0.5,
            _ => boost,
        };
    }

    /// <summary>A state is worth what its holder can do with it that it cannot without, less what it keeps it from; or the other way, to lose one.</summary>
    private static double StateWorth(Dofus2Fighter caster, Dofus2Fighter target, int state, int side, double boost)
    {
        bool held = target.Holds(state);
        if (side < 0)
            return !held && Dofus2Spells.State(state).NoSpell ? Math.Min(target.Might.PerAp * target.MaxAp, target.MaxLife) : 0;
        if (target != caster) return 0;
        var states = caster.Buffs.Select(b => b.State).Where(caster.Holds).Where(s => s != state).ToHashSet();
        double without = TurnIn(caster, states), with = Dofus2Spells.State(state).NoSpell ? 0 : TurnIn(caster, [.. states, state]);
        bool opens = caster.Arsenal.Any(s => s.StatesRequired.Contains(state));
        // For the turns it lasts, and a little besides: what it opens may do more than hurt.
        double gain = (with - without) * 2 + (opens ? boost : 0);
        return held ? -gain : gain;
    }

    /// <summary>The life a whole turn of blows takes in these states, each spell as often as it can be cast on one foe.</summary>
    private static double TurnIn(Dofus2Fighter caster, HashSet<int> states)
    {
        double takes = 0;
        int ap = caster.MaxAp;
        foreach (var (spell, hit) in caster.Arsenal.Where(s => s.StatesRequired.All(states.Contains) && !s.StatesForbidden.Any(states.Contains))
                     .Select(s => (Spell: s, Hit: caster.HitOf(s))).Where(s => s.Hit > 0).OrderByDescending(s => s.Hit))
        {
            int cost = Math.Max(1, spell.ApCost), times = spell.CastInterval > 0 ? 1 : ap / cost;
            if (spell.MaxCastPerTurn > 0) times = Math.Min(times, spell.MaxCastPerTurn);
            if (spell.MaxCastPerTarget > 0) times = Math.Min(times, spell.MaxCastPerTarget);
            times = Math.Min(times, ap / cost);
            takes += times * cost * hit;
            ap -= times * cost;
        }
        return takes;
    }

    /// <summary>
    /// What a blow takes off, as the fight will reckon it: the element's characteristic and damage bonuses,
    /// and what the target resists of it.
    /// </summary>
    private static double Expected(Dofus2Fighter caster, Dofus2Fighter target, int effect, double dice)
    {
        int element = Dofus2Effects.DamageElement(effect);
        double blow = caster.Blow(element, dice) + Stat(caster, ElementOf(element) + "Damage");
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
