using Jondo.Dofus2.Protocol;
using Jondo.Unity.World.Maps;

namespace Jondo.Unity.Server.Dofus2;

internal sealed partial class Dofus2Fighter
{
    /// <summary>What the fight has set on this fighter and still lasts.</summary>
    public List<Dofus2Buff> Buffs { get; } = [];

    /// <summary>What each punishment has already given back this turn, by its uid.</summary>
    public Dictionary<uint, int> Punished { get; } = [];

    public int Shield { get; set; }

    /// <summary>Life lost for the rest of the fight: the maximum goes down by it.</summary>
    public int Eroded { get; set; }

    /// <summary>Where its turn started.</summary>
    public int TurnCell { get; set; }

    /// <summary>GameActionFightInvisibilityStateEnum: 1 invisible, 3 visible.</summary>
    public int Visibility => Buffs.Any(b => b.EffectId == 150) ? 1 : 3;

    /// <summary>What the fight adds to one of its stats, or takes from it.</summary>
    public int Bonus(string stat) => Buffs.Where(b => b.Stat == stat).Sum(b => b.Delta);
}

/// <summary>What spells do in a 2.x fight: every row of the client's spell data, by its effect id.</summary>
internal sealed partial class Dofus2Fight
{
    /// <summary>The state nobody can be moved out of (Arraigado).</summary>
    private const int Rooted = 6;

    private static readonly HashSet<int> Unknown = [];
    private uint _buffUid;
    private HashSet<int>? _walkable;

    /// <summary>The spell just cast ends its caster's turn.</summary>
    private bool _endsTurn;

    internal bool EndsTurn => _endsTurn;

    private HashSet<int> Walkable => _walkable ??= Enumerable.Range(0, 560).Where(c => Dofus2Maps.IsWalkableInFight(_mapId, c)).ToHashSet();

    private Dofus2Fighter? At(int cell) => _fighters.FirstOrDefault(f => f.Alive && f.Cell == cell);

    // ----- casting --------------------------------------------------------------------------------------------

    internal async Task CastAsync(Dofus2Fighter caster, Dofus2SpellLevel spell, int cell)
    {
        caster.Ap -= spell.ApCost;
        caster.Note(spell, At(cell));
        if (cell != caster.Cell) caster.Direction = Dofus2Maps.Direction(caster.Cell, cell);
        bool failure = spell.CriticalFailure > 0 && Random.Shared.Next(Math.Max(2, spell.CriticalFailure)) == 0;
        bool critical = !failure && spell.CriticalHit > 0 && spell.Criticals.Count > 0
                        && Random.Shared.Next(Math.Max(2, spell.CriticalHit - Stat(caster, "critical"))) == 0;
        var messages = new List<NetworkMessage>
        {
            new SequenceStartMessage { SequenceType = 1, AuthorId = caster.Id },
            new GameActionFightSpellCastMessage
            {
                // FightSpellCastCriticalEnum: 1 normal, 2 critical hit, 3 critical failure.
                ActionId = 300, SourceId = caster.Id, TargetId = At(cell)?.Id ?? 0, DestinationCellId = cell,
                Critical = (uint)(failure ? 3 : critical ? 2 : 1), SilentCast = false,
                SpellId = (uint)spell.SpellId, SpellLevel = (uint)spell.Level,
            },
            new GameActionFightPointsVariationMessage { ActionId = 102, SourceId = caster.Id, TargetId = caster.Id, Delta = -spell.ApCost },
        };
        if (failure) _endsTurn = spell.CriticalFailureEndsTurn;
        else Apply(caster, spell, cell, critical, messages);
        messages.Add(new SequenceEndMessage { ActionId = (uint)NextAction(), AuthorId = caster.Id, SequenceType = 1 });
        if (_newcomers) messages.Add(TurnList());
        _newcomers = false;
        await Task.WhenAll(Present.Select(h => h.Player!.Connection.SendAsync(SeenBy(h, caster, messages))));
        await SpringAsync();
    }

    /// <summary>What a spell does on a cell; one that comes from a mark starts from the mark's middle, not from its author.</summary>
    private void Apply(Dofus2Fighter caster, Dofus2SpellLevel spell, int cell, bool critical, List<NetworkMessage> messages, Dofus2Mark? mark = null)
    {
        // Every row looks at where the fighters stood when the spell landed, not where its other rows left them.
        int from = mark?.Cell ?? caster.Cell;
        var rows = Rows(Dofus2Effects.Draw(Dofus2Effects.RowsOf(spell, critical), Random.Shared.Next));
        var stood = new Dictionary<int, Dofus2Fighter>();
        foreach (var fighter in _fighters.Where(f => f.Alive)) stood[fighter.Cell] = fighter;
        for (int index = 0; index < rows.Count; index++)
        {
            var row = rows[index];
            if (Decided) return;
            if (row.EffectId is LayTrap or LayGlyph or LayEndGlyph)
            {
                Lay(caster, spell, row, from, cell, messages);
                continue;
            }
            if (OnCells(caster, row, from, cell, messages)) continue;
            List<Dofus2Fighter> targets;
            if (row.Mask == Dofus2Effects.CasterOnly || row.EffectId == 120) targets = [caster];
            else
            {
                targets = [.. Dofus2Effects.Cells(row, from, cell)
                    .Select(c => stood.GetValueOrDefault(c)).OfType<Dofus2Fighter>().Distinct()
                    .Where(f => Dofus2Effects.Takes(row.Mask, caster, f) && Meant(rows, index, caster, f))];
                // Pushes start with the farthest, so that nobody stops the one behind; pulls with the nearest.
                if (row.EffectId is 5 or 1103) targets = [.. targets.OrderByDescending(f => Dofus2Maps.Distance(cell, f.Cell))];
                else if (row.EffectId == 6) targets = [.. targets.OrderBy(f => Dofus2Maps.Distance(cell, f.Cell))];
            }
            foreach (var target in targets)
                if (target.Alive) OnTarget(caster, target, spell, row, from, cell, messages);
        }
    }

    /// <summary>The rows about a cell rather than whoever is on it: teleports and walks of the caster.</summary>
    private bool OnCells(Dofus2Fighter caster, Dofus2EffectRow row, int from, int cell, List<NetworkMessage> messages)
    {
        switch (row.EffectId)
        {
            case 4:
                if (Free(cell)) Teleport(caster, caster, cell, messages);
                return true;
            case SummonDouble or Summon or SummonStill or SummonInstead:
                SummonAt(caster, row, cell, messages);
                return true;
            case MirrorImages or MonsterImages:
                Mirror(caster, row, from, cell, messages);
                return true;
            case PutsBomb:
                PutBomb(caster, row, cell, messages);
                return true;
            case 1031:
                // Every spell with this row aims at an empty cell: the turn that ends is the caster's.
                _endsTurn = true;
                return true;
            case 1041 or 1042:
                // The caster goes towards the cell it aimed at, or steps back from it.
                if (Zone.DisplacementDirection(from, cell) is not { } way) return true;
                int sign = row.EffectId == 1042 ? 1 : -1;
                var walk = Zone.PushAlong(caster.Cell, way.Dx * sign, way.Dy * sign, Zone.StepsFor(row.DiceNum, way.Dx, way.Dy),
                    Walkable, Occupied(caster));
                Slide(caster, caster, walk.ToCell, messages);
                return true;
            case 783:
                // Whoever is next to the caster, in the line aimed at, goes back as far as that cell.
                if (Zone.DisplacementDirection(from, cell) is not { } line) return true;
                var (x, y) = Dofus2Maps.Point(from);
                if (At(Dofus2Maps.CellAt(x + line.Dx, y + line.Dy)) is not { } pushed || Fixed(pushed)) return true;
                var (toX, toY) = Dofus2Maps.Point(cell);
                int steps = Math.Max(Math.Abs(toX - x), Math.Abs(toY - y)) - 1;
                Slide(caster, pushed, Zone.PushAlong(pushed.Cell, line.Dx, line.Dy, steps, Walkable, Occupied(pushed)).ToCell, messages);
                return true;
            default:
                return false;
        }
    }

    private void OnTarget(Dofus2Fighter caster, Dofus2Fighter target, Dofus2SpellLevel spell, Dofus2EffectRow row, int from, int cell,
                          List<NetworkMessage> messages)
    {
        int effect = row.EffectId;
        if (Dofus2Effects.DamageElement(effect) != 0 || Dofus2Effects.Heals(effect))
        {
            // With a duration it waits for the target's turns; otherwise it lands now.
            if (row.Duration != 0) Add(caster, target, spell, row, messages);
            else Vital(caster, target, spell.SpellId, row, messages);
            return;
        }
        if (Dofus2Effects.Steal(effect, out var steal))
        {
            int taken = Change(caster, target, spell, row with { EffectId = steal.Loss }, row.Roll(), messages);
            if (taken > 0) Change(caster, caster, spell, row with { EffectId = steal.Gain }, taken, messages);
            return;
        }
        if (Dofus2Effects.IsStat(effect))
        {
            int amount = effect switch
            {
                1078 or 1033 => target.MaxLife * row.Roll() / 100,
                1039 => caster.MaxLife * row.Roll() / 100,
                _ => row.Roll(),
            };
            Change(caster, target, spell, row, amount, messages);
            return;
        }
        switch (effect)
        {
            case 5 or 6 or 1103:
                Push(caster, target, row, from, cell, messages);
                break;
            case 8:
                if (target != caster && !Fixed(target)) Swap(caster, target, messages);
                break;
            case 1099:
                if (Free(target.TurnCell)) Teleport(caster, target, target.TurnCell, messages);
                break;
            case 141:
                target.Life = 0;
                messages.Add(new GameActionFightKillMessage { ActionId = 141, SourceId = caster.Id, TargetId = target.Id });
                Died(caster, target, messages);
                break;
            case 90:
                // The caster gives part of its own life.
                int given = Math.Min(caster.Life - 1, caster.Life * row.Roll() / 100);
                if (given <= 0 || target == caster) break;
                Lose(caster, caster, given, messages);
                Heal(caster, target, given, messages);
                break;
            case 132:
                foreach (var buff in target.Buffs.ToList()) Remove(target, buff);
                messages.Add(new GameActionFightDispellMessage { ActionId = 132, SourceId = caster.Id, TargetId = target.Id });
                break;
            case 406:
                foreach (var buff in target.Buffs.Where(b => b.SpellId == row.Value).ToList()) Remove(target, buff);
                messages.Add(new GameActionFightDispellSpellMessage { ActionId = 406, SourceId = caster.Id, TargetId = target.Id, SpellId = (uint)row.Value });
                break;
            case 1075:
                int turns = Math.Max(row.DiceNum, row.Value);
                foreach (var buff in target.Buffs.Where(b => !b.Endless).ToList())
                    if ((buff.Turns -= turns) <= 0) Remove(target, buff);
                messages.Add(new GameActionFightModifyEffectsDurationMessage { ActionId = 1075, SourceId = caster.Id, TargetId = target.Id, Delta = -turns });
                break;
            case 951:
                foreach (var buff in target.Buffs.Where(b => b.State == row.Value).ToList()) Dispel(caster, target, buff, messages);
                break;
            case 202:
                foreach (var buff in target.Buffs.Where(b => b.EffectId == 150).ToList()) Dispel(caster, target, buff, messages);
                break;
            case Explodes or BombCombo:
                OnBomb(caster, target, spell, row, messages);
                break;
            case 950 when row.Value == Powder || row.Value is >= 121 and <= 123:
                OnBomb(caster, target, spell, row, messages);
                break;
            case 950 or 140 or 150 or 293 or 765 or 788:
                Add(caster, target, spell, row, messages);
                break;
            case 666:
                break;
            default:
                bool first;
                lock (Unknown) first = Unknown.Add(effect);
                if (first) Dofus2Log.Info(Tag, $"spell {spell.SpellId}: effect {effect} does nothing yet");
                break;
        }
    }

    // ----- life -----------------------------------------------------------------------------------------------

    /// <summary>A damage, life steal or heal row, on one fighter, now.</summary>
    private void Vital(Dofus2Fighter caster, Dofus2Fighter target, int spellId, Dofus2EffectRow row, List<NetworkMessage> messages)
    {
        int effect = row.EffectId;
        if (Dofus2Effects.Heals(effect))
        {
            Heal(caster, target, effect == 1109
                ? target.MaxLife * row.Roll() / 100
                : row.Roll() * (100 + Math.Max(0, Stat(caster, "intelligence"))) / 100 + Stat(caster, "heal"), messages);
            return;
        }
        int element = Dofus2Effects.DamageElement(effect);
        int damage;
        if (effect is >= 85 and <= 89) damage = caster.Life * row.Roll() / 100;
        else if (effect == 82) damage = row.Roll();
        else if (effect == 672)
        {
            // Punishment: most at half the caster's life, nothing at none or all of it.
            double left = (double)caster.Life / Math.Max(1, caster.MaxLife);
            double curve = Math.Cos(2 * Math.PI * (left - 0.5)) + 1;
            damage = (int)(row.Roll() / 100.0 * caster.MaxLife * curve * curve / 4);
        }
        else
        {
            // A characteristic raises its element's blows: strength earth and neutral, intelligence fire, chance
            // water, agility air (base * (100 + characteristic + power) / 100, plus the damage bonuses).
            int roll = row.Roll() + caster.Buffs.Where(b => b.BoostedSpell == spellId && spellId != 0).Sum(b => b.Delta);
            int stat = Stat(caster, element switch { 96 => "chance", 98 => "agility", 99 => "intelligence", _ => "strength" });
            damage = roll * Math.Max(0, 100 + stat + Stat(caster, "power") + (_blast?.Power ?? 0)) / 100 + Stat(caster, "damage")
                     + (element is 97 or 100 ? Stat(caster, "physicalDamage") : 0);
        }
        int lost = Hit(caster, target, element, Faded(damage, target), messages);
        if (lost > 0 && caster.Alive && Dofus2Effects.StealsLife(effect)) Heal(caster, caster, lost / 2, messages);
    }

    /// <summary>A blow of an element: the target's resistances and shields, whoever takes it for it, and the reflection.</summary>
    private int Hit(Dofus2Fighter caster, Dofus2Fighter target, int element, int damage, List<NetworkMessage> messages)
    {
        if (target.Buffs.FirstOrDefault(b => b.EffectId == 765 && b.Source.Alive && b.Source != target) is { } guard) target = guard.Source;
        var resist = target.Resist;
        var (name, percent) = element switch
        {
            96 => ("water", resist.Water), 97 => ("earth", resist.Earth), 98 => ("air", resist.Air), 99 => ("fire", resist.Fire),
            _ => ("neutral", resist.Neutral),
        };
        damage = (damage - target.Bonus(name + "Reduction")) * (100 - Math.Min(percent, 100)) / 100;
        if (damage <= 0) return 0;
        int reduction = Math.Min(damage, target.Bonus("reduction"));
        if (reduction > 0)
        {
            damage -= reduction;
            messages.Add(new GameActionFightReduceDamagesMessage { ActionId = 105, SourceId = caster.Id, TargetId = target.Id, Amount = (uint)reduction });
        }
        int lost = Lose(caster, target, damage, messages);
        int reflected = Math.Min(target.Bonus("reflect"), lost);
        if (reflected > 0 && caster != target && caster.Alive)
        {
            messages.Add(new GameActionFightReflectDamagesMessage { ActionId = 107, SourceId = target.Id, TargetId = caster.Id, Amount = (uint)reflected });
            Lose(target, caster, reflected, messages);
        }
        if (lost > 0 && target.Alive && caster != target) Punish(target, lost, messages);
        return lost;
    }

    /// <summary>A Sacrier's punishments: what it loses comes back as a stat, up to so much a turn.</summary>
    private void Punish(Dofus2Fighter target, int lost, List<NetworkMessage> messages)
    {
        foreach (var punishment in target.Buffs.Where(b => b.EffectId == 788).ToList())
        {
            var row = punishment.Row;
            int already = target.Punished.GetValueOrDefault(punishment.Uid);
            int gain = Math.Min(lost, row.DiceSide - already);
            if (gain <= 0 || !Dofus2Effects.Shown(row.DiceNum, out var stat)) continue;
            target.Punished[punishment.Uid] = already + gain;
            Set(target, target, punishment.SpellId, row with { EffectId = row.DiceNum, Duration = Math.Max(1, row.Value) },
                stat.Stat, stat.Sign * gain, stat.Shown, 0, messages);
        }
    }

    /// <summary>Life (and shield before it) that goes, and the death it may bring. What was lost comes back.</summary>
    private int Lose(Dofus2Fighter source, Dofus2Fighter target, int amount, List<NetworkMessage> messages)
    {
        if (!target.Alive || amount <= 0) return 0;
        if (target.Image)
        {
            Vanish(target.Summoner!, [target], messages);
            return 0;
        }
        int shield = Math.Min(target.Shield, amount);
        int loss = Math.Min(amount - shield, target.Life);
        int eroded = Math.Min(loss * Math.Clamp(target.Bonus("erosion"), 0, 100) / 100, target.MaxLife - 1);
        target.Shield -= shield;
        target.Life -= loss;
        target.Eroded += eroded;
        target.Life = Math.Min(target.Life, target.MaxLife);
        messages.Add(shield > 0
            ? new GameActionFightLifeAndShieldPointsLostMessage
            {
                ActionId = 100, SourceId = source.Id, TargetId = target.Id, Loss = (uint)loss, PermanentDamages = (uint)eroded, ShieldLoss = (uint)shield,
            }
            : new GameActionFightLifePointsLostMessage
            {
                ActionId = 100, SourceId = source.Id, TargetId = target.Id, Loss = (uint)loss, PermanentDamages = (uint)eroded,
            });
        // Under Pólvora a bomb that dies goes off: it falls with its explosion.
        if (!target.Alive && target.Bomb is not null && Holds(target, Powder)) _lit.Add(target);
        else if (!target.Alive) Died(source, target, messages);
        else Vanish(target, ImagesOf(target), messages);
        return loss + shield;
    }

    private static void Heal(Dofus2Fighter source, Dofus2Fighter target, int amount, List<NetworkMessage> messages)
    {
        amount = Math.Min(amount, target.MaxLife - target.Life);
        if (!target.Alive || amount <= 0) return;
        target.Life += amount;
        messages.Add(new GameActionFightLifePointsGainMessage { ActionId = 108, SourceId = source.Id, TargetId = target.Id, Delta = (uint)amount });
    }

    private void Died(Dofus2Fighter source, Dofus2Fighter target, List<NetworkMessage> messages)
    {
        messages.Add(new GameActionFightDeathMessage { ActionId = 103, SourceId = source.Id, TargetId = target.Id });
        Forget(target);
        foreach (var mark in _marks.Where(m => m.Author == target).ToList())
        {
            _marks.Remove(mark);
            messages.Add(Gone(mark));
        }
        SummonsFall(target, messages);
    }

    /// <summary>What a dead fighter held and what it had set on the others goes with it: the client takes it off on its own.</summary>
    private void Forget(Dofus2Fighter dead)
    {
        dead.Buffs.Clear();
        foreach (var fighter in _fighters)
            foreach (var buff in fighter.Buffs.Where(b => b.Source == dead).ToList()) Remove(fighter, buff);
    }

    // ----- lasting effects ------------------------------------------------------------------------------------

    /// <summary>A fighter's stat: its sheet and items, and what the fight has changed.</summary>
    private static int Stat(Dofus2Fighter fighter, string stat) => fighter.Bonus(stat) + (fighter.Player is { } player
        ? stat is "strength" or "intelligence" or "chance" or "agility" or "wisdom" ? player.Total(stat) : player.Gear.GetValueOrDefault(stat)
        : fighter.Bot is { } bot && stat == "power" ? bot.Power : 0);

    private static bool Holds(Dofus2Fighter fighter, int state) => fighter.Buffs.Any(b => b.State == state);

    /// <summary>
    /// A row that changes a stat by so much: lasting, or on the spot when it has no duration (AP and MP only: any
    /// other stat lasts the turn). AP and MP taken away can be dodged, one by one. What changed comes back.
    /// </summary>
    private int Change(Dofus2Fighter caster, Dofus2Fighter target, Dofus2SpellLevel spell, Dofus2EffectRow row, int amount, List<NetworkMessage> messages)
    {
        if (row.EffectId is 101 or 127)
        {
            bool ap = row.EffectId == 101;
            int taken = Undodged(caster, target, ap, amount);
            if (taken < amount)
                messages.Add(new GameActionFightDodgePointLossMessage
                {
                    ActionId = (uint)(ap ? 308 : 309), SourceId = caster.Id, TargetId = target.Id, Amount = (uint)(amount - taken),
                });
            amount = taken;
        }
        if (amount <= 0 || !Dofus2Effects.Shown(row.EffectId, out var stat)) return 0;
        if (row.Duration == 0 && stat.Stat is "ap" or "mp")
        {
            int delta = stat.Sign * amount;
            if (stat.Stat == "ap") target.Ap += delta = Math.Max(delta, -target.Ap);
            else target.Mp += delta = Math.Max(delta, -target.Mp);
            if (delta != 0)
                messages.Add(new GameActionFightPointsVariationMessage { ActionId = (uint)stat.Shown, SourceId = caster.Id, TargetId = target.Id, Delta = delta });
            return Math.Abs(delta);
        }
        Set(caster, target, spell.SpellId, row, stat.Stat, stat.Sign * amount, stat.Shown, spell.MaxStack, messages);
        return amount;
    }

    /// <summary>
    /// How many of the points a removal really takes: each one goes with half the ratio of the caster's wisdom to
    /// the target's dodge, scaled by the points the target still has.
    /// </summary>
    private static int Undodged(Dofus2Fighter caster, Dofus2Fighter target, bool ap, int amount)
    {
        if (caster == target) return amount;
        int max = Math.Max(1, ap ? target.MaxAp : target.MaxMp), left = ap ? target.Ap : target.Mp, taken = 0;
        double attack = Math.Max(1, Stat(caster, "wisdom") / 10.0);
        double dodge = Math.Max(1, Stat(target, "wisdom") / 10.0 + Stat(target, ap ? "dodgeAp" : "dodgeMp"));
        for (int i = 0; i < amount && left > 0; i++)
        {
            if (Random.Shared.NextDouble() >= Math.Clamp(0.5 * attack / dodge * left / max, 0.1, 0.9)) continue;
            taken++;
            left--;
        }
        return taken;
    }

    private void Add(Dofus2Fighter caster, Dofus2Fighter target, Dofus2SpellLevel spell, Dofus2EffectRow row, List<NetworkMessage> messages) =>
        Set(caster, target, spell.SpellId, row, null, row.EffectId == 293 ? row.Value : 0, row.EffectId, spell.MaxStack, messages);

    /// <summary>
    /// A lasting effect on a fighter. The client changes its own copy of the stats when it hears of it, so nothing
    /// else is sent for the points it gives or takes, neither now nor when it runs out.
    /// </summary>
    private void Set(Dofus2Fighter caster, Dofus2Fighter target, int spellId, Dofus2EffectRow row, string? stat, int delta, int shown,
                     int maxStack, List<NetworkMessage> messages)
    {
        if (!target.Alive) return;
        if (maxStack > 0)
        {
            var same = target.Buffs.Where(b => b.SpellId == spellId && b.EffectId == row.EffectId && b.Row.Value == row.Value).ToList();
            for (int i = 0; i <= same.Count - maxStack; i++) Dispel(caster, target, same[i], messages);
        }
        var buff = new Dofus2Buff
        {
            Uid = ++_buffUid, EffectId = row.EffectId, SpellId = spellId, Source = caster,
            AliveSource = _turn >= 0 && _turn < _fighters.Count ? _fighters[_turn].Id : caster.Id,
            Turns = row.Duration == 0 ? 1 : row.Duration, Stat = stat, Delta = delta, Row = row,
            State = row.EffectId == 950 ? row.Value : -1, BoostedSpell = row.EffectId == 293 ? row.DiceNum : 0,
        };
        target.Buffs.Add(buff);
        Applied(target, buff, 1);
        AbstractFightDispellableEffect effect = row.EffectId switch
        {
            950 => new FightTemporaryBoostStateEffect { Delta = 1, StateId = row.Value },
            293 => new FightTemporarySpellBoostEffect { Delta = row.Value, BoostedSpellId = (uint)row.DiceNum },
            _ when stat is not null => new FightTemporaryBoostEffect { Delta = Math.Abs(delta) },
            _ => new FightTriggeredEffect { Param1 = row.DiceNum, Param2 = row.DiceSide, Param3 = row.Value, Delay = 0 },
        };
        effect.Uid = buff.Uid;
        effect.TargetId = target.Id;
        effect.TurnDuration = buff.Turns;
        effect.Dispelable = row.EffectId == 950 ? FightDispellableEnum.DISPELLABLE_BY_DEATH : FightDispellableEnum.DISPELLABLE;
        effect.SpellId = (uint)spellId;
        messages.Add(new GameActionFightDispellableEffectMessage { ActionId = (uint)shown, SourceId = caster.Id, Effect = effect });
        if (row.EffectId == 150) messages.Add(Seen(caster, target));
    }

    private static GameActionFightInvisibilityMessage Seen(Dofus2Fighter source, Dofus2Fighter target) =>
        new() { ActionId = 150, SourceId = source.Id, TargetId = target.Id, State = target.Visibility };

    /// <summary>What a stat change does at once besides counting in the sums: life, AP, MP and shield.</summary>
    private static void Applied(Dofus2Fighter target, Dofus2Buff buff, int sign)
    {
        int delta = buff.Delta * sign;
        switch (buff.Stat)
        {
            case "ap": target.Ap = Math.Max(0, target.Ap + delta); break;
            case "mp": target.Mp = Math.Max(0, target.Mp + delta); break;
            case "vitality": target.Life = Math.Max(1, Math.Min(target.Life + delta, target.MaxLife)); break;
            case "shield": target.Shield = Math.Max(0, target.Shield + delta); break;
        }
    }

    private static void Remove(Dofus2Fighter target, Dofus2Buff buff)
    {
        if (!target.Buffs.Remove(buff)) return;
        target.Punished.Remove(buff.Uid);
        if (target.Alive) Applied(target, buff, -1);
    }

    /// <summary>A lasting effect taken off before its time.</summary>
    private static void Dispel(Dofus2Fighter source, Dofus2Fighter target, Dofus2Buff buff, List<NetworkMessage> messages)
    {
        Remove(target, buff);
        messages.Add(new GameActionFightDispellEffectMessage { ActionId = (uint)buff.EffectId, SourceId = source.Id, TargetId = target.Id, BoostUID = buff.Uid });
        if (buff.EffectId == 150) messages.Add(Seen(source, target));
    }

    /// <summary>
    /// A turn starts: what its fighter had set loses a turn, on whoever it is. The client counts the same on its
    /// own; only a fighter seen again has to be told.
    /// </summary>
    private List<NetworkMessage> CountDown(Dofus2Fighter playing)
    {
        var seen = new List<NetworkMessage>();
        foreach (var fighter in _fighters)
            foreach (var buff in fighter.Buffs.Where(b => b.AliveSource == playing.Id && !b.Endless).ToList())
            {
                if (--buff.Turns > 0) continue;
                Remove(fighter, buff);
                if (buff.EffectId == 150) seen.Add(Seen(fighter, fighter));
            }
        return seen;
    }

    /// <summary>The damage and heals that wait for each turn of whoever carries them.</summary>
    internal async Task EachTurnAsync(Dofus2Fighter fighter)
    {
        var waiting = fighter.Buffs.Where(b => Dofus2Effects.DamageElement(b.EffectId) != 0 || Dofus2Effects.Heals(b.EffectId)).ToList();
        var images = ImagesOf(fighter).ToList();
        if (waiting.Count == 0 && images.Count == 0) return;
        var messages = new List<NetworkMessage> { new SequenceStartMessage { SequenceType = 1, AuthorId = fighter.Id } };
        Vanish(fighter, images, messages);
        foreach (var buff in waiting)
            if (fighter.Alive && !Decided) Vital(buff.Source, fighter, buff.SpellId, buff.Row, messages);
        messages.Add(new SequenceEndMessage { ActionId = (uint)NextAction(), AuthorId = fighter.Id, SequenceType = 1 });
        await SendAsync([.. messages]);
    }

    /// <summary>The sheet of a player in the fight: its own, and what the fight has changed as context bonuses.</summary>
    private static CharacterStatsListMessage SheetOf(Dofus2Fighter fighter)
    {
        var sheet = Dofus2World.StatsOf(fighter.Player!, fighter.Life, fighter.Ap, fighter.Mp);
        var stats = sheet.Stats;
        stats.MaxLifePoints = (uint)fighter.MaxLife;
        foreach (var (characteristic, stat) in new[]
                 {
                     (stats.Vitality, "vitality"), (stats.Wisdom, "wisdom"), (stats.Strength, "strength"), (stats.Intelligence, "intelligence"),
                     (stats.Chance, "chance"), (stats.Agility, "agility"), (stats.Range, "range"), (stats.CriticalHit, "critical"),
                     (stats.HealBonus, "heal"), (stats.AllDamagesBonus, "damage"), (stats.DamagesBonusPercent, "power"),
                     (stats.Initiative, "initiative"), (stats.Prospecting, "prospecting"), (stats.ActionPoints, "ap"), (stats.MovementPoints, "mp"),
                     (stats.SummonableCreaturesBoost, "summons"), (stats.Reflect, "reflect"),
                     (stats.EarthElementResistPercent, "earthResist"), (stats.WaterElementResistPercent, "waterResist"),
                     (stats.AirElementResistPercent, "airResist"), (stats.FireElementResistPercent, "fireResist"),
                     (stats.NeutralElementResistPercent, "neutralResist"),
                 })
            characteristic.ContextModif += fighter.Bonus(stat);
        return sheet;
    }

    // ----- moved by a spell -----------------------------------------------------------------------------------

    private HashSet<int> Occupied(Dofus2Fighter but) => _fighters.Where(f => f.Alive && f != but).Select(f => f.Cell).ToHashSet();

    private void Push(Dofus2Fighter caster, Dofus2Fighter target, Dofus2EffectRow row, int from, int cell, List<NetworkMessage> messages)
    {
        if (Fixed(target)) return;
        var push = Zone.Push(cell, from, target.Cell, row.EffectId == 6 ? -row.DiceNum : row.DiceNum, Walkable, Occupied(target));
        if (!Slide(caster, target, push.ToCell, messages)) return;
        if (row.EffectId != 5 || push.BlockedCells <= 0) return;
        // Stopped short: each cell left over hurts, more the higher the pusher's level.
        int damage = (8 + Random.Shared.Next(1, 9) * caster.Level / 50) * push.BlockedCells + caster.Bonus("pushDamage");
        var wall = push.BlockerCell >= 0 ? At(push.BlockerCell) : null;
        Lose(caster, target, damage, messages);
        if (wall is not null) Lose(caster, wall, damage / 2, messages);
    }

    /// <summary>Whether it got there: a trap on the way stops it.</summary>
    private bool Slide(Dofus2Fighter source, Dofus2Fighter target, int to, List<NetworkMessage> messages)
    {
        if (to == target.Cell || to < 0) return true;
        int stop = UpToTrap([target.Cell, to], target)[^1];
        messages.Add(new GameActionFightSlideMessage { ActionId = 5, SourceId = source.Id, TargetId = target.Id, StartCellId = target.Cell, EndCellId = stop });
        target.Cell = stop;
        _moved.Add(target);
        return stop == to;
    }

    private void Teleport(Dofus2Fighter source, Dofus2Fighter target, int to, List<NetworkMessage> messages)
    {
        if (to == target.Cell) return;
        messages.Add(new GameActionFightTeleportOnSameMapMessage { ActionId = 4, SourceId = source.Id, TargetId = target.Id, CellId = to });
        target.Cell = to;
        _moved.Add(target);
    }

    private void Swap(Dofus2Fighter caster, Dofus2Fighter target, List<NetworkMessage> messages)
    {
        (caster.Cell, target.Cell) = (target.Cell, caster.Cell);
        _moved.UnionWith([caster, target]);
        messages.Add(new GameActionFightExchangePositionsMessage
        {
            ActionId = 8, SourceId = caster.Id, TargetId = target.Id, CasterCellId = caster.Cell, TargetCellId = target.Cell,
        });
    }
}
