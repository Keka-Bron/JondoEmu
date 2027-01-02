using Jondo.Dofus2.Protocol;

namespace Jondo.Unity.Server.Dofus2;

internal sealed partial class Dofus2Fighter
{
    /// <summary>The turn from which a spell another one held back can be cast again.</summary>
    public Dictionary<int, int> Waits { get; } = [];

    private Dofus2Buff? LookBuff => Buffs.LastOrDefault(b => b.EffectId is 149 or 333 or 335);
    public (uint Dress, int Size) LookUid => (LookBuff?.Uid ?? 0, Size);

    /// <summary>How big it is, in hundredths of its own size.</summary>
    public int Size => 100 + Buffs.Where(b => b.EffectId == Dofus2Fight.Grows).Sum(b => b.Row.DiceNum);

    /// <summary>What it looks like now: its own look, or the one a spell gives it, as big as the spells make it.</summary>
    public EntityLook CurrentLook => Dofus2SpellLooks.Sized(LookBuff is { } buff ? Dofus2SpellLooks.Of(Look, buff.Row.Value) : Look, Size);

    /// <summary>A breed's female skin ends in 1 (breed * 10 + 1).</summary>
    public bool Female => Original.Player is { } player ? player.Character.Sex == 1 : Look.Skins.Count > 0 && Look.Skins[0] % 10 == 1;

    /// <summary>Whether it is in a state that nothing keeps switched off (effect 952).</summary>
    public bool Holds(int state) => state >= 0 && Buffs.Any(b => b.State == state) && !Buffs.Any(b => b.EffectId == 952 && b.On == Dofus2Trigger.None && b.Row.Value == state);

    /// <summary>
    /// The states it holds let it cast the spell, as the client reads them (CurrentPlayedFighterManager.canCastThisSpell):
    /// a state that keeps from casting spares the spells that ask for it. A blow, with a weapon or without, is stopped by
    /// both kinds, and the archer's state only lets a bow strike.
    /// </summary>
    public bool StatesAllow(Dofus2SpellLevel spell)
    {
        var held = Buffs.Select(b => b.State).Where(Holds).ToHashSet();
        if (spell.StatesRequired.Any(s => !held.Contains(s)) || spell.StatesForbidden.Any(held.Contains)) return false;
        return held.All(s => spell.SpellId == Dofus2Spells.Punch
            ? Dofus2Spells.State(s) is { NoFight: false, NoSpell: false } && (s != Archer || spell.WeaponType == Dofus2Weapons.Bow)
            : !Dofus2Spells.State(s).NoSpell || spell.StatesRequired.Contains(s));
    }
}

/// <summary>The looks the spells of the 2.x client give, by the number their row carries.</summary>
internal static class Dofus2SpellLooks
{
    /// <summary>
    /// What hangs from a mount as its rider. A rider sits on a body of its own, which the client puts back on foot
    /// (TiphonUtility.getLookWithoutMount): 1084 for 44, 1068 for 113 and 1202 for 453.
    /// </summary>
    private const uint Rider = 2;

    public static EntityLook Of(EntityLook own, int id)
    {
        if (own.Subentities.FirstOrDefault(s => s.BindingPointCategory == Rider) is not { } seat) return OnFoot(own, id, false);
        return new()
        {
            BonesId = own.BonesId, Skins = [.. own.Skins], IndexedColors = [.. own.IndexedColors], Scales = [.. own.Scales],
            Subentities = [.. own.Subentities.Select(s => s != seat ? s : new SubEntity
            {
                BindingPointCategory = s.BindingPointCategory, BindingPointIndex = s.BindingPointIndex,
                SubEntityLook = OnFoot(s.SubEntityLook, id, true),
            })],
        };
    }

    /// <summary>The same look so many hundredths of its size.</summary>
    public static EntityLook Sized(EntityLook look, int size) => size == 100 ? look : new()
    {
        BonesId = look.BonesId, Skins = [.. look.Skins], IndexedColors = [.. look.IndexedColors],
        Scales = look.Scales.Count == 0 ? [size] : [.. look.Scales.Select(s => s * size / 100)], Subentities = [.. look.Subentities],
    };

    private static EntityLook OnFoot(EntityLook own, int id, bool rides) => id switch
    {
        667 => With(own, rides ? 1084u : 44),
        729 => With(own, rides ? 1068u : 113),
        // The Zobal's masks: a body of their own, and the mask as one more skin.
        102 => With(own, 1575, 1443), 105 => With(own, 1575, 1448),
        103 => With(own, 1576, 1449), 106 => With(own, 1576, 1450),
        1035 => With(own, own.BonesId, 1955),
        874 => Dofus2Looks.Parse(rides ? "{1202|||80}" : "{453|||80}"),
        671 => Dofus2Looks.Parse("{77|||120}"),
        _ => own,
    };

    private static EntityLook With(EntityLook own, uint bones, params uint[] skins) => new()
    {
        BonesId = bones, Skins = [.. own.Skins, .. skins], IndexedColors = [.. own.IndexedColors], Scales = [.. own.Scales],
        Subentities = [.. own.Subentities],
    };
}

/// <summary>What answers something that happens: a blow, points spent, a turn that ends.</summary>
internal sealed partial class Dofus2Fight
{
    private const int Sidesteps = 9, Reflects = 106, Doubles = 79, Shares = 1061, OnApSpent = 131, OnMpSpent = 1046, OnBlow = 792, OnTurnEnd = 793;

    /// <summary>It makes its target so many hundredths bigger.</summary>
    internal const int Grows = 1060;

    /// <summary>A turret's two evolutions, and the spells that bring them.</summary>
    private const int EvolvedOnce = 134, EvolvedTwice = 135, FirstEvolution = 3281, SecondEvolution = 3282;

    /// <summary>The players whose kamas a theft has changed: they are told once the spell is.</summary>
    private readonly HashSet<Dofus2Player> _paid = [];

    private static GameActionFightChangeLookMessage Dressed(Dofus2Fighter source, Dofus2Fighter target) =>
        new() { ActionId = 149, SourceId = source.Id, TargetId = target.Id, EntityLook = target.CurrentLook };

    /// <summary>What the client does not see by itself when several effects go at once: looks and invisibility.</summary>
    private static void Reseen(Dofus2Fighter source, Dofus2Fighter target, (uint Dress, int Size) look, int visibility, List<NetworkMessage> messages)
    {
        if (target.LookUid != look) messages.Add(Dressed(source, target));
        if (target.Visibility != visibility) messages.Add(Seen(source, target));
    }

    private void Dress(Dofus2Fighter caster, Dofus2Fighter target, Dofus2SpellLevel spell, Dofus2EffectRow row, List<NetworkMessage> messages)
    {
        // A mask has a row for each sex, and 0 is the fighter's own look.
        if (row.Value is 102 or 103 && target.Female || row.Value is 105 or 106 && !target.Female) return;
        if (row.Value == 0) messages.Add(Dressed(caster, target));
        else Add(caster, target, spell, row, messages);
    }

    /// <summary>Whoever sends the spell back to its caster (Reenvío): one that takes life or AP, of a level it can return.</summary>
    private Dofus2Fighter? Returned(Dofus2Fighter caster, Dofus2SpellLevel spell, IReadOnlyList<Dofus2EffectRow> rows, int cell, List<NetworkMessage> messages)
    {
        if (spell.SpellId == Dofus2Spells.Punch || At(cell) is not { } target || target.Team == caster.Team) return null;
        if (!rows.Any(r => Dofus2Effects.DamageElement(r.EffectId) != 0 || r.EffectId is 84 or 101 or 168)) return null;
        if (!target.Buffs.Any(b => b.EffectId == Reflects && b.On == Dofus2Trigger.None && spell.Level <= b.Row.DiceSide && Dofus2Effects.Dice.Next(100) < b.Row.Value)) return null;
        messages.Add(new GameActionFightReflectSpellMessage { ActionId = Reflects, SourceId = caster.Id, TargetId = target.Id });
        return target;
    }

    /// <summary>A blow that luck doubles or turns into a heal (Ruleta); null when the heal took its place.</summary>
    private int? Gambled(Dofus2Fighter caster, Dofus2Fighter target, int damage, List<NetworkMessage> messages)
    {
        foreach (var bet in target.Buffs.Where(b => b.EffectId == Doubles))
        {
            if (Dofus2Effects.Dice.Next(100) >= bet.Row.Value)
            {
                Heal(caster, target, damage * bet.Row.DiceSide, messages);
                return null;
            }
            damage *= bet.Row.DiceNum;
        }
        return damage;
    }

    /// <summary>A blow shared among the allies one caster has bound (Fracción): each takes the same part. What is left for the target.</summary>
    private int Shared(Dofus2Fighter caster, Dofus2Fighter target, int damage, List<NetworkMessage> messages)
    {
        if (target.Buffs.FirstOrDefault(b => b.EffectId == Shares) is not { } bond) return damage;
        var bound = _fighters.Where(f => f.Alive && f != target && f.Team == target.Team && f.Summoner is null
                                         && f.Buffs.Any(b => b.EffectId == Shares && b.Source == bond.Source)).ToList();
        int part = damage / (bound.Count + 1);
        foreach (var other in bound) Lose(caster, other, part, messages);
        return part;
    }

    /// <summary>Who has rolled its sidestep against the blow that is landing, and whether it got away.</summary>
    private readonly Dictionary<Dofus2Fighter, bool> _sidestepped = [];

    /// <summary>
    /// Elusión: so many chances in a hundred of getting out of a close combat blow by stepping back. One roll covers every
    /// damage row of the blow, and it only answers a fighter that strikes from the next cell, never a mark or a poison.
    /// </summary>
    private bool Sidestepped(Dofus2Fighter attacker, Dofus2Fighter target, int from, List<NetworkMessage> messages)
    {
        if (_sidestepped.TryGetValue(target, out bool away)) return away;
        if (_casting != attacker || attacker == target || from != attacker.Cell || Dofus2Maps.Distance(from, target.Cell) != 1) return false;
        if (target.Buffs.FirstOrDefault(b => b.EffectId == Sidesteps && b.On == Dofus2Trigger.None) is not { } step) return false;
        away = Dofus2Effects.Dice.Next(100) < step.Row.DiceNum;
        _sidestepped[target] = away;
        if (away) Push(target, target, new Dofus2EffectRow(6, -step.Row.DiceSide, 0, 0, 0, 0, 'P', 0, 0, 0), from, target.Cell, messages);
        return away;
    }

    /// <summary>What a fighter hit from the next cell answers (Remisión): the attacker is pushed away.</summary>
    private void Answer(Dofus2Fighter attacker, Dofus2Fighter target, List<NetworkMessage> messages)
    {
        if (!attacker.Alive || !target.Alive || attacker == target || Dofus2Maps.Distance(attacker.Cell, target.Cell) != 1) return;
        foreach (var buff in target.Buffs.Where(b => b.EffectId == OnBlow && b.On == Dofus2Trigger.None).ToList())
            if (Dofus2Spells.Level(buff.Row.DiceNum, buff.Row.DiceSide) is { } answer)
                foreach (var row in Dofus2Effects.RowsOf(answer, false).Where(r => r.EffectId == 5))
                    Push(target, attacker, row, target.Cell, attacker.Cell, messages);
    }

    /// <summary>A row that does nothing yet: it stays on its target until what it waits for happens, or its time is over.</summary>
    private void Wait(Dofus2Fighter caster, Dofus2Fighter target, Dofus2SpellLevel spell, Dofus2EffectRow row, Dofus2Trigger on, List<NetworkMessage> messages)
    {
        if (!target.Alive) return;
        if (row.EffectId is 950 or 951 or 952)
        {
            // The rows of a boss's moods are a block for each element: one of each is enough, and the client shows none.
            target.Buffs.RemoveAll(b => b.On != Dofus2Trigger.None && b.SpellId == spell.SpellId && b.EffectId == row.EffectId && b.Row.Value == row.Value);
            target.Buffs.Add(new Dofus2Buff
            {
                Uid = ++_buffUid, EffectId = row.EffectId, SpellId = spell.SpellId, Source = caster,
                AliveSource = _turn >= 0 && _turn < _fighters.Count ? _fighters[_turn].Id : caster.Id,
                Turns = row.Rule is { Delay: > 0 } ? -1 : row.Duration, Row = row, On = on, Spell = spell, Delay = row.Rule?.Delay ?? 0,
            });
            return;
        }
        int delay = row.Rule?.Delay ?? 0;
        // Until it begins, one that comes later neither runs out nor is shortened.
        Add(caster, target, spell, delay > 0 ? row with { Duration = -1 } : row, messages);
        var waiting = target.Buffs[^1];
        (waiting.On, waiting.Spell, waiting.Row, waiting.Delay) = (on, spell, row, delay);
        if (waiting.Effect is FightTriggeredEffect told) told.Delay = delay;
    }

    /// <summary>The rows that are doing what they waited for: none sets itself off again.</summary>
    private readonly HashSet<Dofus2Buff> _setOff = [];

    /// <summary>What a fighter carries that waited for this. A state goes in after the ones it takes the place of have gone.</summary>
    private void SetOff(Dofus2Fighter holder, Dofus2Trigger what, List<NetworkMessage> messages, Func<Dofus2Buff, bool>? only = null)
    {
        foreach (var buff in holder.Buffs.Where(b => (b.On & what) != 0 && only?.Invoke(b) != false).OrderBy(b => b.EffectId == 950).ToList())
            SetOff(holder, buff, messages);
    }

    private void SetOff(Dofus2Fighter holder, Dofus2Buff buff, List<NetworkMessage> messages)
    {
        if (!holder.Alive || Decided || !holder.Buffs.Contains(buff) || buff.Spell is not { } spell) return;
        // Neither does a wound open another one.
        bool wound = Dofus2Effects.DamageElement(buff.EffectId) != 0;
        if (wound && _setOff.Any(b => Dofus2Effects.DamageElement(b.EffectId) != 0) || !_setOff.Add(buff)) return;
        try { Apart(SetItOff); }
        finally { _setOff.Remove(buff); }

        void SetItOff()
        {
            var row = buff.Row;
            if (row.EffectId is OnBlow or OnTurnEnd)
            {
                if (Dofus2Spells.Level(row.DiceNum, Math.Max(1, row.DiceSide)) is { } next) Apply(holder, next, holder.Cell, false, messages);
                return;
            }
            if (Dofus2Triggers.TurnsOf(spell.SpellId, row) is > 0 and var turns) row = row with { Duration = turns };
            if (wound || Dofus2Effects.Heals(row.EffectId) || row.EffectId is 951) row = row with { Duration = 0 };
            OnTarget(buff.Source, holder, spell, row, buff.Source.Cell, holder.Cell, messages, true);
        }
    }

    /// <summary>What a blow sets off is no part of it: neither its critical hit, nor its trap, nor its sidestep.</summary>
    private void Apart(Action what)
    {
        var (casting, critical, trap, sidestepped) = (_casting, _criticalBlow, _trapBlow, _sidestepped.ToList());
        (_casting, _criticalBlow, _trapBlow) = (null, false, false);
        try { what(); }
        finally
        {
            (_casting, _criticalBlow, _trapBlow) = (casting, critical, trap);
            _sidestepped.Clear();
            foreach (var (who, away) in sidestepped) _sidestepped[who] = away;
        }
    }

    /// <summary>
    /// A blow sets off what waits for one, for its element, or for one from the next cell or from farther. A boss's mood
    /// changes even if the blow takes no life, and so does what waits for a summon's or for any from the next cell; the rest needs it to have taken some.
    /// </summary>
    private void Struck(Dofus2Fighter attacker, Dofus2Fighter target, int element, bool took, List<NetworkMessage> messages)
    {
        if (attacker == target || target.Buffs.All(b => b.On == Dofus2Trigger.None)) return;
        var what = Dofus2Triggers.Of(element) | Dofus2Trigger.Blow;
        // A mark or a poison comes from nowhere.
        if (_casting == attacker) what |= Dofus2Maps.Distance(attacker.Cell, target.Cell) == 1 ? Dofus2Trigger.Melee | Dofus2Trigger.StruckClose : Dofus2Trigger.Ranged;
        if (attacker.Summoner is not null) what |= Dofus2Trigger.BySummon;
        SetOff(target, what, messages, b => (b.EffectId is 950 or 951 || (b.On & (Dofus2Trigger.BySummon | Dofus2Trigger.StruckClose)) != 0) != took);
    }

    /// <summary>Points spent that cost life: so much for every so many.</summary>
    private void Spent(Dofus2Fighter fighter, int effect, int points, List<NetworkMessage> messages)
    {
        foreach (var buff in fighter.Buffs.Where(b => b.EffectId == effect).ToList())
        {
            int amount = points / Math.Max(1, buff.Row.DiceNum) * buff.Row.DiceSide;
            if (amount > 0 && fighter.Alive && !Decided) Vital(buff.Source, fighter, 0, Fire(amount), messages);
        }
    }

    /// <summary>A walk that leaves the cell next to a foe sets off what that one keeps for it, once for each time.</summary>
    private void Left(Dofus2Fighter walker, List<int> path, List<NetworkMessage> messages)
    {
        foreach (var foe in _fighters.Where(f => f.Alive && f.Team != walker.Team && f.Buffs.Any(b => b.On.HasFlag(Dofus2Trigger.LeftContact))).ToList())
            for (int i = 1; i < path.Count; i++)
                if (Dofus2Maps.Distance(path[i - 1], foe.Cell) == 1 && Dofus2Maps.Distance(path[i], foe.Cell) != 1) SetOff(foe, Dofus2Trigger.LeftContact, messages);
    }

    private static Dofus2EffectRow Fire(int amount) => new(99, amount, amount, 0, 0, 0, 'P', 0, 0, 0);

    /// <summary>The effects that wait for the end of the turn of whoever holds them.</summary>
    internal async Task LastEffectsAsync(Dofus2Fighter fighter)
    {
        var waiting = fighter.Buffs.Where(b => b.On == Dofus2Trigger.None ? b.EffectId is 1099 or OnTurnEnd : b.On.HasFlag(Dofus2Trigger.TurnEnd)).ToList();
        if (waiting.Count == 0) return;
        var messages = new List<NetworkMessage>();
        foreach (var buff in waiting)
        {
            if (!fighter.Alive || Decided) break;
            if (buff.On != Dofus2Trigger.None) SetOff(fighter, buff, messages);
            else if (buff.EffectId == 1099)
            {
                if (Free(fighter.TurnCell)) Teleport(buff.Source, fighter, fighter.TurnCell, messages);
            }
            else if (Dofus2Spells.Level(buff.Row.DiceNum, buff.Row.DiceSide) is { } late) Apply(buff.Source, late, fighter.Cell, false, messages);
        }
        if (messages.Count > 0) await SequenceAsync(fighter, messages);
        await SpringAsync();
    }

    private Task SequenceAsync(Dofus2Fighter fighter, List<NetworkMessage> messages) => SendAsync(
    [
        new SequenceStartMessage { SequenceType = 1, AuthorId = fighter.Id }, .. messages,
        new SequenceEndMessage { ActionId = (uint)NextAction(), AuthorId = fighter.Id, SequenceType = 1 },
    ]);

    /// <summary>A turret grows once, and once more. Only what has a spell that asks for the evolution can.</summary>
    private void Evolve(Dofus2Fighter caster, Dofus2Fighter target, List<NetworkMessage> messages)
    {
        if (target.Kind?.SpellsAt(target.Grade).Any(s => s.StatesRequired.Contains(EvolvedOnce) || s.StatesForbidden.Contains(EvolvedOnce)) != true
            || Holds(target, EvolvedTwice)) return;
        bool again = Holds(target, EvolvedOnce);
        foreach (var buff in target.Buffs.Where(b => b.State == EvolvedOnce).ToList()) Dispel(caster, target, buff, messages);
        if (Dofus2Spells.Level(again ? SecondEvolution : FirstEvolution, 1) is { } evolution) Apply(caster, evolution, target.Cell, false, messages);
    }

    /// <summary>
    /// Kamas taken from a monster, or out of a player's own. A monster robs players too (the coffers have no other
    /// spell); that it keeps what it took is INFERRED, the client's data does not say where the kamas go.
    /// </summary>
    private void StealKamas(Dofus2Fighter caster, Dofus2Fighter target, int amount, List<NetworkMessage> messages)
    {
        if (target.Summoner is not null || target.Team == caster.Team || target.Bot is not null) return;
        if (caster.Player is null && target.Player is null) return;
        if (target.Player is { } robbed)
        {
            lock (Dofus2Ledger.Gate)
            {
                amount = (int)Math.Min(amount, robbed.Progress.Kamas);
                robbed.Progress.Kamas -= amount;
            }
            _paid.Add(robbed);
        }
        if (amount <= 0) return;
        if (caster.Player is { } thief)
        {
            lock (Dofus2Ledger.Gate) thief.Progress.Kamas += amount;
            _paid.Add(thief);
        }
        messages.Add(new GameActionFightStealKamaMessage { ActionId = 130, SourceId = caster.Id, TargetId = target.Id, Amount = (uint)amount });
    }

    private async Task TellKamasAsync()
    {
        foreach (var player in _paid)
        {
            player.Progress.Save();
            await player.Connection.SendAsync(new KamasUpdateMessage { KamasTotal = (int)Math.Min(player.Progress.Kamas, int.MaxValue) });
        }
        _paid.Clear();
    }

    private void HoldBack(Dofus2Fighter caster, Dofus2Fighter target, Dofus2EffectRow row, List<NetworkMessage> messages)
    {
        target.Waits[row.DiceNum] = Math.Max(target.Waits.GetValueOrDefault(row.DiceNum), target.Turns + row.Value);
        messages.Add(new GameActionFightSpellCooldownVariationMessage
        {
            ActionId = 1045, SourceId = caster.Id, TargetId = target.Id, SpellId = (uint)row.DiceNum, Value = row.Value,
        });
    }
}
