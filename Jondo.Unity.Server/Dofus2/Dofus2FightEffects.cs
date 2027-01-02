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

    /// <summary>Where it stood when the fight began; -1, it came in later.</summary>
    public int FirstCell { get; set; } = -1;

    /// <summary>Where its turn started.</summary>
    public int TurnCell { get; set; }

    /// <summary>GameActionFightInvisibilityStateEnum: 1 invisible, 3 visible. Its own side is told 2 instead of 1.</summary>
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

    private Dofus2Fighter? At(int cell) => _fighters.FirstOrDefault(f => f.Alive && f.Cell == cell && f.CarriedBy is null);

    // ----- casting --------------------------------------------------------------------------------------------

    internal async Task CastAsync(Dofus2Fighter caster, Dofus2SpellLevel spell, int cell)
    {
        caster.Ap -= spell.ApCost;
        WasCast(caster, spell.SpellId);
        if (cell != caster.Cell) caster.Direction = Dofus2Maps.Direction(caster.Cell, cell);
        bool failure = spell.CriticalFailure > 0 && Dofus2Effects.Dice.Next(Math.Max(2, spell.CriticalFailure - Stat(caster, "fumble"))) == 0;
        // A failed cast counts neither for the spell's interval nor for its casts in the turn: the client keeps
        // count of the others only (FightSequenceFrame), and would go on offering a spell refused here.
        if (!failure) caster.Note(spell, At(cell));
        bool critical = !failure && spell.CriticalHit > 0 && spell.Criticals.Count > 0
                        && Dofus2Effects.Dice.Next(Math.Max(2, spell.CriticalHit - Stat(caster, "critical"))) == 0;
        int sequence = SequenceOf(spell);
        // FightSpellCastCriticalEnum: 1 normal, 2 critical hit, 3 critical failure.
        uint outcome = (uint)(failure ? 3 : critical ? 2 : 1);
        var messages = new List<NetworkMessage>
        {
            new SequenceStartMessage { SequenceType = sequence, AuthorId = caster.Id },
            spell.WeaponGid != 0 ? Struck(caster, spell, cell, outcome) : new GameActionFightSpellCastMessage
            {
                ActionId = 300, SourceId = caster.Id, TargetId = At(cell)?.Id ?? 0, DestinationCellId = cell, Critical = outcome, SilentCast = false,
                SpellId = (uint)spell.SpellId, SpellLevel = (uint)spell.Level,
            },
            new GameActionFightPointsVariationMessage { ActionId = 102, SourceId = caster.Id, TargetId = caster.Id, Delta = -spell.ApCost },
        };
        if (failure) _endsTurn = spell.CriticalFailureEndsTurn;
        else
        {
            _casting = caster;
            _weaponType = spell.WeaponType;
            _criticalBlow = critical;
            Apply(caster, spell, cell, critical, messages);
            _criticalBlow = false;
            _casting = null;
            _weaponType = 0;
        }
        Spent(caster, OnApSpent, spell.ApCost, messages);
        messages.Add(new SequenceEndMessage { ActionId = (uint)NextAction(), AuthorId = caster.Id, SequenceType = sequence });
        if (_newcomers) messages.Add(TurnList());
        _newcomers = false;
        await Task.WhenAll(Present.Select(h => h.Player!.Connection.SendAsync(SeenBy(h, caster, ToSide(h.Team, messages))))
            .Concat(Watching.Select(w => w.Connection.SendAsync(SeenBy(null, caster, ToSide(null, messages))))).ToList());
        await TellNewsAsync();
        await TellKamasAsync();
        await SpringAsync();
    }

    private const int Corruption = 59, Weakened = 42;

    /// <summary>It goes off at once or one, two or three turns later, the harder the later, its text says: its rows are the four ways, one of which comes out.</summary>
    internal const int Rekop = 114;

    private static List<Dofus2EffectRow> OfOneTurn(List<Dofus2EffectRow> rows)
    {
        var turns = rows.Select(r => r.Duration).Distinct().ToList();
        int turn = turns[Dofus2Effects.Dice.Next(turns.Count)];
        return [.. rows.Where(r => r.Duration == turn)
            .Select(r => turn == 0 ? r : r with { Rule = new Dofus2RowRule(Dofus2Trigger.Delayed, 0, turn, null, -1, false) })];
    }

    /// <summary>What a spell does on a cell; one that comes from a mark starts from the mark's middle, not from its author.</summary>
    private void Apply(Dofus2Fighter caster, Dofus2SpellLevel spell, int cell, bool critical, List<NetworkMessage> messages, Dofus2Mark? mark = null)
    {
        // Every row looks at where the fighters stood when the spell landed, not where its other rows left them.
        int from = mark?.Cell ?? caster.Cell;
        _sidestepped.Clear();
        var rows = Rows(Dofus2Effects.Draw(Dofus2Effects.RowsOf(spell, critical), Dofus2Effects.Dice.Next));
        if (spell.SpellId == Rekop) rows = OfOneTurn(rows);
        var stood = _fighters.Where(f => f.Alive).ToLookup(f => f.Cell);
        var returned = mark is null ? Returned(caster, spell, rows, cell, messages) : null;
        // A pulse drives its caster's own movement points into the blow (Púlsar).
        bool drained = rows.Any(r => r.EffectId == 1015);
        // A charge strengthens whoever makes it, not the enemy it lands on (Furia, Boliche): their texts say so, their rows do not.
        bool charges = rows.Any(r => r.EffectId == 1042);
        // Corrupción takes its caster's weapon away, not its target's: again the text says so and the row does not.
        bool disarms = spell.SpellId == Corruption;
        // Carnívora eats a summon, its text says; the rest of it is for its caster, though no row says so.
        bool eats = spell.SpellId == Carnivorous;
        if (eats && At(cell)?.Summoner is null) return;
        // Cast on one's own cell while carrying (Vértigo, Aeroataque): it is for whoever is carried, their texts say, not the carrier.
        bool onLoad = mark is null && cell == caster.Cell && spell.StatesRequired.Contains(Carrier);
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
            if (row.Rule?.To is { } to)
                targets = to.CasterOnly ? [caster] : [.. Dofus2Effects.Cells(row, from, cell).SelectMany(c => stood[c]).Distinct()
                    .Where(f => !(onLoad && f == caster) && to.Takes(caster, f))];
            else if (row.Mask == Dofus2Effects.CasterOnly || row.EffectId == 120 || drained && row.EffectId == 169
                || charges && row.EffectId is 112 or 414
                || disarms && row.EffectId == 950 && row.Value == Weakened
                || eats && row.EffectId != 141
                // A starting spell is cast on oneself, whoever its rows name.
                || row.Shape == 'P' && Dofus2StartSpells.IsStart(spell.SpellId)
                // Propóleos and Golosepeo wait for a blow on their caster's own cell, but their rows name its enemies.
                || spell.Range == 0 && row.Shape == 'P' && Dofus2Triggers.Of(spell.SpellId, row) != Dofus2Trigger.None) targets = [caster];
            else
            {
                targets = [.. Dofus2Effects.Cells(row, from, cell)
                    .SelectMany(c => stood[c]).Distinct()
                    .Where(f => !(onLoad && f == caster) && Dofus2Effects.Takes(row.Mask, caster, f) && Meant(rows, index, caster, f))];
                // Pushes start with the farthest, so that nobody stops the one behind; pulls with the nearest.
                if (row.EffectId is 5 or 1103) targets = [.. targets.OrderByDescending(f => Dofus2Maps.Distance(cell, f.Cell))];
                else if (row.EffectId == 6) targets = [.. targets.OrderBy(f => Dofus2Maps.Distance(cell, f.Cell))];
            }
            foreach (var target in targets)
                if (target.Alive) OnTarget(caster, target == returned ? caster : target, spell, row, from, cell, messages);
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
            case RaisesLast or RaisesLastToo:
                Raise(caster, row, cell, messages);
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
            case Throws:
                Throw(caster, cell, messages);
                return true;
            default:
                return false;
        }
    }

    private void OnTarget(Dofus2Fighter caster, Dofus2Fighter target, Dofus2SpellLevel spell, Dofus2EffectRow row, int from, int cell,
                          List<NetworkMessage> messages, bool setOff = false)
    {
        int effect = row.EffectId;
        if (target.Buffs.Any(b => b.EffectId == Immunity && b.Row.DiceNum == spell.SpellId))
        {
            if (!messages.OfType<GameActionFightSpellImmunityMessage>().Any(m => m.TargetId == target.Id && m.SpellId == spell.SpellId))
                messages.Add(new GameActionFightSpellImmunityMessage
                {
                    ActionId = Immunity, SourceId = caster.Id, TargetId = target.Id, SpellId = (uint)spell.SpellId,
                });
            return;
        }
        if (!setOff && Dofus2Triggers.Of(spell.SpellId, row) is not Dofus2Trigger.None and var on)
        {
            Wait(caster, target, spell, row, on, messages);
            return;
        }
        if (Dofus2Effects.DamageElement(effect) != 0 || Dofus2Effects.Heals(effect))
        {
            // With a duration it waits for the target's turns; otherwise it lands now.
            if (row.Duration != 0) Add(caster, target, spell, row, messages);
            else if (Dofus2Effects.Heals(effect) || !Sidestepped(caster, target, from, messages)) Vital(caster, target, spell.SpellId, row, messages);
            return;
        }
        if (Dofus2Effects.Steal(effect, out var steal))
        {
            int taken = Change(caster, target, spell, row with { EffectId = steal.Loss }, Dice(caster, target, row), messages);
            if (taken > 0) Change(caster, caster, spell, row with { EffectId = steal.Gain }, taken, messages);
            return;
        }
        if (Dofus2Effects.IsStat(effect))
        {
            int amount = effect switch
            {
                1078 or 1033 => target.MaxLife * Dice(caster, target, row) / 100,
                // Trance and Mascarada: "temporarily", their descriptions say, so the life comes back with the buff.
                1048 => target.Life * Dice(caster, target, row) / 100,
                1039 => caster.MaxLife * Dice(caster, target, row) / 100,
                _ => Dice(caster, target, row),
            };
            Change(caster, target, spell, row, amount, messages);
            return;
        }
        var look = target.LookUid;
        int visibility = target.Visibility;
        switch (effect)
        {
            case 5 or 6 or 1103:
                Push(caster, target, row, from, cell, messages);
                break;
            case 8:
                if (target != caster && !Fixed(target) && caster.CarriedBy is null && target.CarriedBy is null) Swap(caster, target, messages);
                break;
            case 1099 when row.Duration != 0:
                // It goes back at the end of its turn.
                Add(caster, target, spell, row, messages);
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
                // The client keeps the states: only death takes them off, and so what switches one off (INFERRED). What came with the fight stays too (INFERRED):
                // without it a boss that begins invulnerable would be so for good.
                foreach (var buff in target.Buffs.Where(b => b.State < 0 && b.EffectId is not (950 or 951 or 952) && !StaysOn(b.SpellId)).ToList())
                    Remove(target, buff);
                messages.Add(new GameActionFightDispellMessage { ActionId = 132, SourceId = caster.Id, TargetId = target.Id });
                Reseen(caster, target, look, visibility, messages);
                break;
            case 406 when row.Duration != 0 && row.Value == spell.SpellId:
                // What the spell sets goes when it is over (Karcham): see LetGo.
                break;
            case 406:
                // The client writes that the spell wears off, even on somebody that never had it.
                if (target.Buffs.Where(b => b.SpellId == row.Value).ToList() is not { Count: > 0 } worn) break;
                foreach (var buff in worn) Remove(target, buff);
                messages.Add(new GameActionFightDispellSpellMessage { ActionId = 406, SourceId = caster.Id, TargetId = target.Id, SpellId = (uint)row.Value });
                Reseen(caster, target, look, visibility, messages);
                break;
            case 1075:
                int turns = Math.Max(row.DiceNum, row.Value);
                foreach (var buff in target.Buffs.Where(b => !b.Endless).ToList())
                    if ((buff.Turns -= turns) <= 0) Remove(target, buff);
                messages.Add(new GameActionFightModifyEffectsDurationMessage { ActionId = 1075, SourceId = caster.Id, TargetId = target.Id, Delta = -turns });
                Reseen(caster, target, look, visibility, messages);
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
            case 784:
                // Back to where it stood when the fight began.
                if (target.FirstCell >= 0 && !Fixed(target) && Free(target.FirstCell)) Teleport(caster, target, target.FirstCell, messages);
                break;
            case OnBlow or OnTurnEnd when row.Duration == 0 && row.Rule?.To is not null:
                // Whoever it takes casts the spell there and then.
                if (Dofus2Spells.Level(row.DiceNum, Math.Max(1, row.DiceSide)) is { } next)
                    Apart(() => Apply(target, next, target.Cell, false, messages));
                break;
            case OnBlow when row.Duration == 0:
                // The spell carries a row for each evolution: only the first one counts.
                if (row.DiceNum == FirstEvolution) Evolve(caster, target, messages);
                break;
            case 109:
                Lose(caster, caster, Dice(caster, target, row), messages);
                break;
            case Sidesteps or 950 or 952 or Lowest or Highest or HealsWhoHits or Immunity or 140 or 150 or 293 or 765 or 788 or Grows or Reflects or Doubles or Shares or OnApSpent or OnMpSpent or OnBlow or OnTurnEnd:
                Add(caster, target, spell, row, messages);
                break;
            case Dofus2Weapons.Mastery:
                Add(caster, target, spell, row, messages);
                break;
            case 149 or 333 or 335:
                Dress(caster, target, spell, row, messages);
                break;
            case Carries:
                Carry(caster, target, spell, messages);
                break;
            case 130:
                StealKamas(caster, target, row.Roll(), messages);
                break;
            case 1015:
                Vital(caster, target, spell.SpellId, Fire(row.Roll() * caster.Mp / Math.Max(1, caster.MaxMp)), messages);
                break;
            case 1045:
                HoldBack(caster, target, row, messages);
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

    /// <summary>The state in which nothing takes life away.</summary>
    private const int Invulnerable = 56;

    /// <summary>Its caster's dice always roll their lowest, or whoever is hit takes the highest; it heals whoever hits it; a spell does nothing to it.</summary>
    private const int Lowest = 781, Highest = 782, HealsWhoHits = 786, Immunity = 1044;

    private static int Dice(Dofus2Fighter caster, Dofus2Fighter target, Dofus2EffectRow row) =>
        caster.Buffs.Any(b => b.EffectId == Lowest) ? row.DiceNum
        : target.Buffs.Any(b => b.EffectId == Highest) ? Math.Max(row.DiceNum, row.DiceSide)
        : row.Roll();

    /// <summary>What the blow being dealt comes from: a critical hit, a trap.</summary>
    private bool _criticalBlow, _trapBlow;

    /// <summary>A damage, life steal or heal row, on one fighter, now.</summary>
    private void Vital(Dofus2Fighter caster, Dofus2Fighter target, int spellId, Dofus2EffectRow row, List<NetworkMessage> messages)
    {
        int effect = row.EffectId;
        if (Dofus2Effects.Heals(effect))
        {
            int healed = Dice(caster, target, row);
            Heal(caster, target, effect switch
            {
                143 => healed,
                // What a boss comes in with heals by the number its text gives, whatever its characteristics.
                _ when caster.Kind is not null && _setOff.Count > 0 => healed,
                1109 => target.MaxLife * healed / 100,
                _ => healed * (100 + Math.Max(0, Stat(caster, "intelligence"))) / 100 + Stat(caster, "heal") + Worn(caster, spellId, Dofus2SpellBoosts.Heal),
            }, messages);
            return;
        }
        int element = Dofus2Effects.DamageElement(effect);
        int rolled = Dice(caster, target, row);
        int damage;
        if (effect is >= 85 and <= 89) damage = caster.Life * rolled / 100;
        else if (effect is >= 275 and <= 279) damage = (caster.MaxLife - caster.Life) * rolled / 100;
        else if (effect is >= 1067 and <= 1071) damage = target.Life * rolled / 100;
        else if (effect is 82 or 144) damage = rolled;
        else if (effect == 672)
        {
            // Punishment: most at half the caster's life, nothing at none or all of it.
            double left = (double)caster.Life / Math.Max(1, caster.MaxLife);
            double curve = Math.Cos(2 * Math.PI * (left - 0.5)) + 1;
            damage = (int)(rolled / 100.0 * caster.MaxLife * curve * curve / 4);
        }
        else
        {
            // A characteristic raises its element's blows: strength earth and neutral, intelligence fire, chance
            // water, agility air (base * (100 + characteristic + power) / 100, plus the damage bonuses).
            int roll = rolled + caster.Buffs.Where(b => b.BoostedSpell == spellId && spellId != 0).Sum(b => b.Delta)
                       + Worn(caster, spellId, Dofus2SpellBoosts.BaseDamage);
            int stat = Stat(caster, element switch { 96 => "chance", 98 => "agility", 99 => "intelligence", _ => "strength" });
            damage = roll * Math.Max(0, 100 + stat + Stat(caster, "power") + MasteryOf(caster, spellId) + (_blast?.Power ?? 0)
                                          + (_trapBlow ? Stat(caster, "trapPower") : 0)) / 100
                     + Worn(caster, spellId, Dofus2SpellBoosts.Damage)
                     + Stat(caster, "damage") + Stat(caster, ElementOf(element) + "Damage")
                     + (element is 97 or 100 ? Stat(caster, "physicalDamage") : 0) + (_trapBlow ? Stat(caster, "trapDamage") : 0);
            if (_criticalBlow) damage = Math.Max(0, damage + Stat(caster, "criticalDamage") - Stat(target, "criticalResist"));
        }
        int lost = Hit(caster, target, element, Faded(damage, target), messages);
        if (lost > 0 && caster.Alive && Dofus2Effects.StealsLife(effect)) Heal(caster, caster, lost / 2, messages);
    }

    /// <summary>What the caster's items add to that very spell.</summary>
    private static int Worn(Dofus2Fighter caster, int spellId, uint type) =>
        spellId == 0 ? 0 : (caster.Player?.SpellBoosts ?? caster.Bot?.Sheet?.Boosts)?.Sum(spellId, type) ?? 0;

    private static string ElementOf(int element) => element switch { 96 => "water", 97 => "earth", 98 => "air", 99 => "fire", _ => "neutral" };

    /// <summary>What a player's resistances stop at, as the client shows them (FighterInfo.as).</summary>
    private const int MostResist = 50;

    /// <summary>A blow of an element: the target's resistances and shields, whoever takes it for it, and the reflection.</summary>
    private int Hit(Dofus2Fighter caster, Dofus2Fighter target, int element, int damage, List<NetworkMessage> messages)
    {
        if (target.Buffs.FirstOrDefault(b => b.EffectId == 765 && b.Source.Alive && b.Source != target) is { } guard) target = guard.Source;
        var resist = target.Resist;
        string name = ElementOf(element);
        int percent = element switch { 96 => resist.Water, 97 => resist.Earth, 98 => resist.Air, 99 => resist.Fire, _ => resist.Neutral };
        int kept = Stat(target, name + "Reduction") + target.Bonus(element is 97 or 100 ? "physicalReduction" : "magicReduction");
        if (target.Player is not null)
        {
            // Some items only guard against other players.
            if (caster.Kind is null)
            {
                string against = "pvp" + char.ToUpperInvariant(name[0]) + name[1..];
                percent += Stat(target, against + "Resist");
                kept += Stat(target, against + "Reduction");
            }
            percent = Math.Min(percent, MostResist);
        }
        damage = (damage - kept) * (100 - Math.Min(percent, 100)) / 100;
        Struck(caster, target, element, false, messages);
        if (damage <= 0) return 0;
        int reduction = Math.Min(damage, LessOf(caster, target));
        if (reduction > 0)
        {
            damage -= reduction;
            messages.Add(new GameActionFightReduceDamagesMessage { ActionId = 105, SourceId = caster.Id, TargetId = target.Id, Amount = (uint)reduction });
        }
        if (Gambled(caster, target, damage, messages) is not { } blow) return 0;
        damage = Shared(caster, target, blow, messages);
        Attacked(caster, target, element);
        int lost = Lose(caster, target, damage, messages);
        int reflected = Math.Min(Stat(target, "reflect"), lost);
        if (reflected > 0 && caster != target && caster.Alive)
        {
            messages.Add(new GameActionFightReflectDamagesMessage { ActionId = 107, SourceId = target.Id, TargetId = caster.Id, Amount = (uint)reflected });
            Lose(target, caster, reflected, messages);
        }
        if (lost > 0 && target.Alive && caster != target)
        {
            Punish(target, lost, messages);
            if (caster.Alive)
                foreach (var given in target.Buffs.Where(b => b.EffectId == HealsWhoHits).ToList()) Heal(target, caster, lost * given.Row.Value / 100, messages);
        }
        if (lost > 0)
        {
            Answer(caster, target, messages);
            Struck(caster, target, element, true, messages);
        }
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
        if (!target.Alive || amount <= 0 || target.Holds(Invulnerable)) return 0;
        if (target.Image)
        {
            Vanish(target.Summoner!, [target], messages);
            return 0;
        }
        // What a monster and whatever it calls take from their foes is as much of it as the operator wants.
        if (source.Team != target.Team && source.Wild) amount = Math.Max(1, (int)((long)amount * Dofus2Rules.Current.MonsterStrengthPercent / 100));
        int shield = Math.Min(target.Shield, amount);
        int loss = Math.Min(amount - shield, target.Life);
        int eroded = Math.Min(loss * Math.Clamp(target.Bonus("erosion"), 0, 100) / 100, target.MaxLife - 1);
        target.Shield -= shield;
        target.Life -= loss;
        target.Eroded += eroded;
        target.Life = Math.Min(target.Life, target.MaxLife);
        Hurt(target, loss + shield);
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

    private void Heal(Dofus2Fighter source, Dofus2Fighter target, int amount, List<NetworkMessage> messages)
    {
        amount = Math.Min(amount, target.MaxLife - target.Life);
        if (!target.Alive || amount <= 0 || target.Holds(Incurable)) return;
        target.Life += amount;
        Healed(source, target);
        messages.Add(new GameActionFightLifePointsGainMessage { ActionId = 108, SourceId = source.Id, TargetId = target.Id, Delta = (uint)amount });
        SetOff(target, Dofus2Trigger.Healed, messages);
    }

    private void Died(Dofus2Fighter source, Dofus2Fighter target, List<NetworkMessage> messages)
    {
        PartWith(target, messages);
        Fell(source, target);
        if (target.Summoner is null && !target.Image) _fallen.Add(target);
        messages.Add(new GameActionFightDeathMessage { ActionId = 103, SourceId = source.Id, TargetId = target.Id });
        var last = target.Buffs.Where(b => b.On.HasFlag(Dofus2Trigger.Died) && b.EffectId is (OnBlow or OnTurnEnd)).ToList();
        Forget(target);
        foreach (var mark in _marks.Where(m => m.Author == target).ToList())
        {
            _marks.Remove(mark);
            messages.AddRange(Gone(mark));
        }
        SummonsFall(target, messages);
        foreach (var buff in last)
            if (!Decided && Dofus2Spells.Level(buff.Row.DiceNum, Math.Max(1, buff.Row.DiceSide)) is { } next)
                Apart(() => Apply(target, next, target.Cell, false, messages));
    }

    /// <summary>What a dead fighter held and what it had set on the others goes with it: the client takes it off on its own.</summary>
    private void Forget(Dofus2Fighter dead)
    {
        Unlink(dead);
        dead.Buffs.Clear();
        foreach (var fighter in _fighters)
            foreach (var buff in fighter.Buffs.Where(b => b.Source == dead).ToList()) Remove(fighter, buff);
    }

    // ----- lasting effects ------------------------------------------------------------------------------------

    /// <summary>A fighter's stat: its sheet and items, and what the fight has changed.</summary>
    private static int Stat(Dofus2Fighter fighter, string stat) => fighter.Stat(stat);

    private static bool Holds(Dofus2Fighter fighter, int state) => fighter.Holds(state);

    /// <summary>
    /// A row that changes a stat by so much: lasting, or on the spot when it has no duration (AP and MP only: any
    /// other stat lasts the turn). AP and MP taken away can be dodged, one by one. What changed comes back.
    /// </summary>
    private int Change(Dofus2Fighter caster, Dofus2Fighter target, Dofus2SpellLevel spell, Dofus2EffectRow row, int amount, List<NetworkMessage> messages)
    {
        int changed = Changed(caster, target, spell, row, amount, messages);
        // Dodged or not, somebody has tried to take them.
        if (amount > 0 && caster.Team != target.Team && row.EffectId is 101 or 168 or 127 or 169)
            SetOff(target, row.EffectId is 101 or 168 ? Dofus2Trigger.ApTaken : Dofus2Trigger.MpTaken, messages);
        return changed;
    }

    private int Changed(Dofus2Fighter caster, Dofus2Fighter target, Dofus2SpellLevel spell, Dofus2EffectRow row, int amount, List<NetworkMessage> messages)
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
        // A pulse uses up the points that are left: the client takes the number it is told, below nought too.
        if (row.EffectId == 169 && caster == target && Dofus2Effects.RowsOf(spell, false).Any(r => r.EffectId == 1015))
            amount = Math.Min(amount, target.Mp);
        if (amount <= 0 || !Dofus2Effects.Shown(row.EffectId, out var stat)) return 0;
        if (stat.Sign < 0) TookFrom(caster, target, stat.Stat);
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
        double attack = Math.Max(1, Stat(caster, "wisdom") / 10.0 + Stat(caster, ap ? "removeAp" : "removeMp"));
        double dodge = Math.Max(1, Stat(target, "wisdom") / 10.0 + Stat(target, ap ? "dodgeAp" : "dodgeMp"));
        for (int i = 0; i < amount && left > 0; i++)
        {
            if (Dofus2Effects.Dice.NextDouble() >= Math.Clamp(0.5 * attack / dodge * left / max, 0.1, 0.9)) continue;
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
            var same = target.Buffs.Where(b => b.SpellId == spellId && b.EffectId == row.EffectId && b.Row.Value == row.Value
                && (row.EffectId is not (293 or Immunity or OnBlow or OnTurnEnd) || b.Row.DiceNum == row.DiceNum) && b.Row.Rule == row.Rule && !_setOff.Contains(b)).ToList();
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
        if (row.EffectId == Grows)
        {
            // The clients have neither a word nor a drawing for it: the look says it.
            messages.Add(Dressed(caster, target));
            return;
        }
        AbstractFightDispellableEffect effect = row.EffectId switch
        {
            950 => new FightTemporaryBoostStateEffect { Delta = 1, StateId = row.Value },
            Dofus2Weapons.Mastery => new FightTemporaryBoostWeaponDamagesEffect { Delta = row.DiceSide, WeaponTypeId = row.DiceNum },
            Immunity => new FightTemporarySpellImmunityEffect { ImmuneSpellId = row.DiceNum },
            293 => new FightTemporarySpellBoostEffect { Delta = row.Value, BoostedSpellId = (uint)row.DiceNum },
            _ when stat is not null => new FightTemporaryBoostEffect { Delta = Math.Abs(delta) },
            _ => new FightTriggeredEffect { Param1 = row.DiceNum, Param2 = row.DiceSide, Param3 = row.Value, Delay = 0 },
        };
        effect.Uid = buff.Uid;
        effect.TargetId = target.Id;
        effect.TurnDuration = buff.Turns;
        effect.Dispelable = row.EffectId is 950 or 952 || StaysOn(spellId) ? FightDispellableEnum.DISPELLABLE_BY_DEATH : FightDispellableEnum.DISPELLABLE;
        effect.SpellId = (uint)spellId;
        (buff.Shown, buff.Effect) = ((uint)shown, effect);
        messages.Add(new GameActionFightDispellableEffectMessage { ActionId = (uint)shown, SourceId = caster.Id, Effect = effect });
        if (row.EffectId == 150) messages.Add(Seen(caster, target));
        if (row.EffectId is 149 or 333 or 335) messages.Add(Dressed(caster, target));
        if (row.EffectId == 950) SetOff(target, Dofus2Trigger.StateOn, messages, b => b.Row.Rule?.State == row.Value);
    }

    /// <summary>What is part of whoever carries it, and no spell takes off: what a monster comes with, and a bomb's growth.</summary>
    private static bool StaysOn(int spell) => spell == Ignition || Dofus2StartSpells.IsStart(spell);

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
            case "vitality":
                int left = Math.Min(target.Life + delta, target.MaxLife);
                // Nobody dies of a bonus that ends, but the clients just subtract: what was forgiven is told them later.
                if (left < 1) target.Forgiven += 1 - left;
                target.Life = Math.Max(1, left);
                break;
            case "shield": target.Shield = Math.Max(0, target.Shield + delta); break;
        }
    }

    internal static void Remove(Dofus2Fighter target, Dofus2Buff buff)
    {
        if (!target.Buffs.Remove(buff)) return;
        target.Punished.Remove(buff.Uid);
        if (target.Alive) Applied(target, buff, -1);
    }

    /// <summary>A lasting effect taken off before its time.</summary>
    private static void Dispel(Dofus2Fighter source, Dofus2Fighter target, Dofus2Buff buff, List<NetworkMessage> messages)
    {
        Remove(target, buff);
        if (buff.EffectId != Grows)
            messages.Add(new GameActionFightDispellEffectMessage { ActionId = (uint)buff.EffectId, SourceId = source.Id, TargetId = target.Id, BoostUID = buff.Uid });
        if (buff.EffectId == 150) messages.Add(Seen(source, target));
        if (buff.EffectId is 149 or 333 or 335 or Grows) messages.Add(Dressed(source, target));
    }

    /// <summary>
    /// A turn starts: what its fighter had set loses a turn, on whoever it is. The client counts the same on its
    /// own; only a fighter seen again has to be told.
    /// </summary>
    internal List<NetworkMessage> CountDown(Dofus2Fighter playing)
    {
        var seen = new List<NetworkMessage>();
        foreach (var fighter in _fighters)
            foreach (var buff in fighter.Buffs.Where(b => b.AliveSource == playing.Id && !b.Endless).ToList())
            {
                if (--buff.Turns > 0) continue;
                Remove(fighter, buff);
                if (buff.EffectId == 150) seen.Add(Seen(fighter, fighter));
                if (buff.EffectId is 149 or 333 or 335 or Grows) seen.Add(Dressed(fighter, fighter));
            }
        // The client only listens to these inside a sequence.
        return seen.Count == 0 ? [] :
        [
            new SequenceStartMessage { SequenceType = 1, AuthorId = playing.Id },
            .. seen,
            new SequenceEndMessage { ActionId = (uint)NextAction(), AuthorId = playing.Id, SequenceType = 1 },
        ];
    }

    /// <summary>The damage and heals that wait for each turn of whoever carries them.</summary>
    internal async Task EachTurnAsync(Dofus2Fighter fighter)
    {
        var waiting = fighter.Buffs.Where(b => b.On.HasFlag(Dofus2Trigger.TurnStart)
            || b.On == Dofus2Trigger.None && (Dofus2Effects.DamageElement(b.EffectId) != 0 || Dofus2Effects.Heals(b.EffectId))).ToList();
        // What begins later counts the turns of whoever had set it.
        _fresh.Clear();
        var late = _fighters.SelectMany(f => f.Buffs.Where(b => b.On.HasFlag(Dofus2Trigger.Delayed) && b.AliveSource == fighter.Id && --b.Delay <= 0)
            .Select(b => (Holder: f, Buff: b))).ToList();
        var images = ImagesOf(fighter).ToList();
        var forgiven = _fighters.Where(f => f.Forgiven > 0).ToList();
        if (waiting.Count == 0 && late.Count == 0 && images.Count == 0 && forgiven.Count == 0) return;
        var messages = new List<NetworkMessage> { new SequenceStartMessage { SequenceType = 1, AuthorId = fighter.Id } };
        foreach (var one in forgiven)
        {
            if (one.Alive)
                messages.Add(new GameActionFightLifePointsGainMessage { ActionId = 108, SourceId = one.Id, TargetId = one.Id, Delta = (uint)one.Forgiven });
            one.Forgiven = 0;
        }
        Vanish(fighter, images, messages);
        _beginning = true;
        foreach (var (holder, buff) in late)
        {
            SetOff(holder, buff, messages);
            if (holder.Buffs.Contains(buff)) Dispel(buff.Source, holder, buff, messages);
        }
        foreach (var buff in waiting)
            if (buff.On != Dofus2Trigger.None) SetOff(fighter, buff, messages);
            else if (fighter.Alive && !Decided && fighter.Buffs.Contains(buff)) Vital(buff.Source, fighter, buff.SpellId, buff.Row, messages);
        _beginning = false;
        messages.Add(new SequenceEndMessage { ActionId = (uint)NextAction(), AuthorId = fighter.Id, SequenceType = 1 });
        await SendAsync([.. messages]);
        await SpringAsync();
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
                     (stats.NeutralElementResistPercent, "neutralResist"), (stats.PAAttack, "removeAp"), (stats.PMAttack, "removeMp"),
                     (stats.NeutralElementReduction, "neutralReduction"), (stats.EarthElementReduction, "earthReduction"),
                     (stats.WaterElementReduction, "waterReduction"), (stats.AirElementReduction, "airReduction"),
                     (stats.FireElementReduction, "fireReduction"), (stats.NeutralDamageBonus, "neutralDamage"),
                     (stats.EarthDamageBonus, "earthDamage"), (stats.WaterDamageBonus, "waterDamage"), (stats.AirDamageBonus, "airDamage"),
                     (stats.FireDamageBonus, "fireDamage"), (stats.PushDamageBonus, "pushDamage"), (stats.PushDamageReduction, "pushResist"),
                     (stats.CriticalDamageBonus, "criticalDamage"), (stats.CriticalDamageReduction, "criticalResist"),
                     (stats.CriticalMiss, "fumble"), (stats.TackleBlock, "tackleBlock"), (stats.TackleEvade, "tackleEvade"),
                     (stats.DodgePALostProbability, "dodgeAp"), (stats.DodgePMLostProbability, "dodgeMp"),
                 })
            characteristic.ContextModif += fighter.Bonus(stat);
        foreach (var tackle in new[] { stats.TackleBlock, stats.TackleEvade }) tackle.ContextModif += fighter.Bonus("agility") / 10;
        foreach (var points in new[] { stats.PAAttack, stats.PMAttack, stats.DodgePALostProbability, stats.DodgePMLostProbability })
            points.ContextModif += fighter.Bonus("wisdom") / 10;
        return sheet;
    }

    // ----- moved by a spell -----------------------------------------------------------------------------------

    private HashSet<int> Occupied(Dofus2Fighter but) => _fighters.Where(f => f.Alive && f != but && f.CarriedBy != but && but.CarriedBy != f).Select(f => f.Cell).ToHashSet();

    private void Push(Dofus2Fighter caster, Dofus2Fighter target, Dofus2EffectRow row, int from, int cell, List<NetworkMessage> messages)
    {
        if (Fixed(target) || target.CarriedBy is not null) return;
        var push = Zone.Push(cell, from, target.Cell, row.EffectId == 6 ? -row.DiceNum : row.DiceNum, Walkable, Occupied(target));
        int start = target.Cell;
        bool arrived = Slide(caster, target, push.ToCell, messages);
        if (target.Cell != start) SetOff(target, Dofus2Trigger.Pushed, messages);
        if (!arrived || row.EffectId != 5 || push.BlockedCells <= 0) return;
        // Stopped short: each cell left over hurts, more the higher the pusher's level.
        int damage = (8 + Dofus2Effects.Dice.Next(1, 9) * caster.Level / 50) * push.BlockedCells + Stat(caster, "pushDamage");
        var wall = push.BlockerCell >= 0 ? At(push.BlockerCell) : null;
        Lose(caster, target, damage - Stat(target, "pushResist"), messages);
        if (wall is not null) Lose(caster, wall, damage / 2 - Stat(wall, "pushResist"), messages);
        SetOff(target, wall is null ? Dofus2Trigger.Crashed : Dofus2Trigger.Crashed | Dofus2Trigger.CrashedOn, messages);
    }

    /// <summary>Whether it got there: a trap on the way stops it.</summary>
    private bool Slide(Dofus2Fighter source, Dofus2Fighter target, int to, List<NetworkMessage> messages)
    {
        if (to == target.Cell || to < 0) return true;
        int stop = UpToTrap([target.Cell, to], target)[^1];
        messages.Add(new GameActionFightSlideMessage { ActionId = 5, SourceId = source.Id, TargetId = target.Id, StartCellId = target.Cell, EndCellId = stop });
        target.Cell = stop;
        _moved.Add(target);
        SetOff(target, Dofus2Trigger.Moved, messages);
        return target.Cell == to;
    }

    private void Teleport(Dofus2Fighter source, Dofus2Fighter target, int to, List<NetworkMessage> messages)
    {
        if (target.CarriedBy is not null)
        {
            Drop(target, to, messages);
            return;
        }
        if (to == target.Cell) return;
        messages.Add(new GameActionFightTeleportOnSameMapMessage { ActionId = 4, SourceId = source.Id, TargetId = target.Id, CellId = to });
        target.Cell = to;
        _moved.Add(target);
        SetOff(target, Dofus2Trigger.Moved, messages);
    }

    private void Swap(Dofus2Fighter caster, Dofus2Fighter target, List<NetworkMessage> messages)
    {
        (caster.Cell, target.Cell) = (target.Cell, caster.Cell);
        _moved.UnionWith([caster, target]);
        messages.Add(new GameActionFightExchangePositionsMessage
        {
            ActionId = 8, SourceId = caster.Id, TargetId = target.Id, CasterCellId = caster.Cell, TargetCellId = target.Cell,
        });
        SetOff(caster, Dofus2Trigger.Moved, messages);
        SetOff(target, Dofus2Trigger.Moved, messages);
    }
}
