using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Server.Data;

namespace Jondo.Wakfu.Server.Fights;

/// <summary>What effects do to those in the fight, told to the clients as it happens.</summary>
public sealed partial class Fight
{
    /// <summary>What decides by lot; a test may put its own.</summary>
    internal Random Lots { private get; init; } = Random.Shared;

    internal int Next(int below) => Lots.Next(below);

    internal bool Luck(float percent) => percent >= 100 || Lots.NextSingle() * 100 < percent;

    /// <summary>Tells of an effect and gives back how much it came to.</summary>
    internal int Show(Fighter caster, Fighter target, SpellEffect effect, int value)
    {
        Tell(Of(caster, target, effect, value));
        return value;
    }

    /// <summary>Tells of a characteristic that is so much from now on.</summary>
    internal int ShowSet(Fighter caster, Fighter target, SpellEffect effect, int value, bool most)
    {
        Tell(Of(caster, target, effect, value) with { SetsMost = most });
        return value;
    }

    internal int Hurt(Fighter caster, Fighter target, SpellEffect effect, int amount)
    {
        if (caster != target && !effect.Has(EffectMark.CannotBeBlocked) && target.Stat(FighterStat.Block) is > 0 and var block && Luck(block))
            amount = Blow.AfterBlock(amount);
        int taken = target.Hurt(amount, effect.Has(EffectMark.ThroughArmor));
        if (taken > 0)
            Show(caster, target, effect, taken);
        if (!target.Alive)
            Dies(caster, target);
        return taken;
    }

    internal void Kill(Fighter caster, Fighter target, SpellEffect effect)
    {
        target.Fall();
        Show(caster, target, effect, 0);
        Dies(caster, target);
    }

    /// <summary>Tells of a death, sets off what waited for it and lets go of all that the dead one had on.</summary>
    private void Dies(Fighter killer, Fighter dead)
    {
        Tell(new FighterDeath(Id, NextNumber(), dead.Id));
        Raise(FightEvent.Death, killer, dead);
        dead.Lasting.Clear();
        foreach (Fighter summon in _fighters.Where(each => each.Summoner == dead && each.Alive).ToList())
        {
            summon.Fall();
            Dies(killer, summon);
        }
    }

    internal int Heal(Fighter caster, Fighter target, SpellEffect effect, int amount) =>
        target.Heal(amount) is > 0 and var given ? Show(caster, target, effect, given) : 0;

    internal int Arm(Fighter caster, Fighter target, SpellEffect effect, int amount)
    {
        int room = target.RoomForArmor;
        target.Armor += amount;
        Tell(Of(caster, target, effect, amount) with { Room = room });
        return amount;
    }

    /// <summary>Makes somebody look another way; the client's numbers from 6 on go by where both look and stand.</summary>
    internal void Turn(Fighter caster, Fighter target, SpellEffect effect, int how)
    {
        const int theSame = 6, against = 7, casterToTarget = 8, targetToCaster = 9, round = 11;
        Fighter who = how == casterToTarget ? caster : target;
        int way = how switch
        {
            theSame => caster.Direction,
            against => (caster.Direction + 4) % 8,
            casterToTarget => Towards(caster.Cell, target.Cell),
            targetToCaster => Towards(target.Cell, caster.Cell),
            round => (target.Direction + 4) % 8,
            _ => who.Direction,
        };
        if (way == who.Direction)
            return;
        who.Direction = way;
        Show(caster, who, effect, way);
    }

    /// <summary>Goes the other way from a cell, as far as it can.</summary>
    internal void GoAway(Fighter who, Cell cell, int cells, SpellEffect effect)
    {
        if (who.Cell == cell)
            return;
        (int x, int y) = EffectArea.Step(Towards(cell, who.Cell));
        Slide(who, who, effect, cells, at => (at.X + x, at.Y + y));
    }

    /// <summary>Pushes somebody away from another, or pulls it closer with a number below zero, until something is in the way.</summary>
    internal void Shove(Fighter from, Fighter who, int cells, SpellEffect effect)
    {
        if (from.Cell == who.Cell || who.Has(FightProperty.Stabilized) || who.Has(FightProperty.Rooted) || who.Has(FightProperty.CannotBeMoved))
            return;
        (int x, int y) = EffectArea.Step(cells > 0 ? Towards(from.Cell, who.Cell) : Towards(who.Cell, from.Cell));
        Slide(from, who, effect, Math.Abs(cells), at => (at.X + x, at.Y + y));
    }

    /// <summary>Brings somebody near a cell, as far as it can and leaving some cells between.</summary>
    internal void Approach(Fighter who, Cell cell, int left, SpellEffect effect) =>
        Slide(who, who, effect, Math.Max(0, Arena.Distance(who.Cell, cell) - left), at =>
        {
            (int x, int y) = EffectArea.Step(Towards(at, cell));
            return (at.X + x, at.Y + y);
        });

    private void Slide(Fighter caster, Fighter who, SpellEffect effect, int most, Func<Cell, (int X, int Y)> next)
    {
        List<Cell> path = [];
        for (Cell at = who.Cell; path.Count < most; path.Add(at))
        {
            (int x, int y) = next(at);
            if (Arena.At(x, y) is not { } cell || !Arena.Around(at).Contains(cell) || StandingAt(cell) is not null)
                break;
            at = cell;
        }

        if (path.Count == 0)
            return;
        Cell before = who.Cell;
        who.Cell = path[^1];
        Tell(Of(caster, who, effect, path.Count) with { Path = path });
        Moved(who, before);
    }

    internal void Teleport(Fighter caster, Fighter who, Cell cell, SpellEffect effect)
    {
        if (StandingAt(cell) is not null)
            return;
        Cell before = who.Cell;
        who.Cell = cell;
        Tell(Of(caster, who, effect, 0) with { Lands = cell });
        Moved(who, before);
    }

    internal void Swap(Fighter caster, Fighter other, SpellEffect effect)
    {
        if (caster == other)
            return;
        (caster.Cell, other.Cell) = (other.Cell, caster.Cell);
        Tell(Of(caster, other, effect, 0) with { Lands = caster.Cell, OtherLands = other.Cell });
        (Cell first, Cell second) = (other.Cell, caster.Cell);
        Moved(caster, first);
        Moved(other, second);
    }

    /// <summary>Puts on somebody a characteristic that is not its own; without turns to last, or a state behind, it is for good.</summary>
    internal int PutOn(Fighter caster, Fighter target, SpellEffect effect, int value, int turns, Lasting? state, Zone? from, bool shown)
    {
        Stay(new Lasting(NextNumber(), effect, caster, target, turns == 0 && !effect.EndsWithTurn ? -1 : turns)
        {
            Value = value, Source = state, From = from, EndsWithTurn = effect.EndsWithTurn, Shown = shown && target.Who.Kind != ActorKind.Ground,
        });
        if (EffectAction.Boosts(effect.Action) is { } more && Says(effect, 1))
            target.Give(more, value);
        else if (effect.Action == EffectAction.ActionPointsLower)
            target.ActionPoints = Math.Max(0, target.ActionPoints - value);
        else if (effect.Action == EffectAction.MovementPointsLower)
            target.MovementPoints = Math.Max(0, target.MovementPoints - value);
        else if (effect.Action == EffectAction.WakfuPointsLower)
            target.WakfuPoints = Math.Min(target.WakfuPoints, target.MostWakfuPoints);
        return value;
    }

    /// <summary>What a spell costs to somebody whom something else has made cast it.</summary>
    internal void Pay(Fighter who, FightSpell spell)
    {
        who.ActionPoints -= spell.Cost;
        who.MovementPoints -= spell.MovementCost;
        who.WakfuPoints -= spell.WakfuCost;
        Tell(EffectExecution.Spend(Id, NextNumber(), who.Id, spell.Cost, spell.MovementCost, spell.WakfuCost));
    }

    private static bool Says(SpellEffect effect, int index) => effect.Values.Count > index && effect.Values[index].Rounded(1) != 0;

    internal Lasting PutOn(Fighter caster, Fighter target, SpellEffect effect, SpellState state, int level, Zone? from) => Stay(
        new Lasting(NextNumber(), effect, caster, target, state.Turns.Rounded(level) is > 0 and var turns ? turns : -1)
        {
            State = state, Level = level, From = from, Shown = target.Who.Kind != ActorKind.Ground, EndsWithTurn = state.EndsWithTurn, Clock = state.CountsCasterTurns ? caster : target,
        });

    internal Lasting Stay(Lasting what)
    {
        if (what.State is null && what.Turns >= 0 && what.Effect.NotThisTurn && what.Clock == Current)
            what.Turns++;
        what.Holder.Lasting.Add(what);
        if (!what.Shown)
            return what;
        Tell(new EffectApplication(Of(what)));
        Tell(Of(what));
        return what;
    }

    /// <summary>Takes away something that lasted, and with a state all that came with it.</summary>
    internal void TakeAway(Lasting what)
    {
        Fighter holder = what.Holder;
        if (!holder.Lasting.Remove(what))
            return;
        foreach (Lasting child in _fighters.SelectMany(each => each.Lasting).Where(each => each.Source == what).ToList())
            TakeAway(child);
        if (holder.Alive && EffectAction.Boosts(what.Effect.Action) is { } less && Says(what.Effect, 2))
            holder.Give(less, -what.Value);
        holder.Fit();
        if (what.Shown)
            Tell(new EffectRemoval(Of(what)));
        if (what.Zone is { } zone)
            Clear(zone, told: true);
    }

    /// <summary>A turn of somebody starts or ends: what lasts by its turns has one less, and what has none goes.</summary>
    internal void Age(Fighter fighter, bool starting)
    {
        foreach (Lasting what in _fighters.SelectMany(each => each.Lasting).Where(each => each.Clock == fighter && each.Turns >= 0).ToList())
        {
            if (starting == what.EndsWithTurn)
                continue;                                // it counts the starts of the turns, or their ends
            if (what.Turns > 0)
                what.Turns--;
            if (what.Turns == 0)
                TakeAway(what);
        }
    }

    private EffectExecution Of(Lasting what) =>
        new(Id, NextNumber(), what.State is null ? what.Effect.Action : EffectAction.State, what.Effect.Id, what.Caster.Id, what.Holder.Id, what.Value)
        {
            Stays = what.State is null && what.Zone is null,
            Origin = what.Source is { State: { } state } source ? (EffectOrigin.State, EffectExecution.StateOf(state.Id, source.Level)) : what.From is { } left ? (EffectOrigin.Area, left.Uid) : null,
            Boost = EffectAction.Boosts(what.Effect.Action) is null ? null : (Says(what.Effect, 1) ? what.Value : 0, Says(what.Effect, 2)),
            Uid = what.Uid, Ground = what.Zone is { } zone ? GroundOf(zone) : null, At = what.Zone?.Cell, State = what.State is { } own ? EffectExecution.StateOf(own.Id, what.Level) : null,
        };

    private EffectExecution Of(Fighter caster, Fighter target, SpellEffect effect, int value) =>
        new(Id, NextNumber(), effect.Action, effect.Id, caster.Id, target.Id, value);
}
