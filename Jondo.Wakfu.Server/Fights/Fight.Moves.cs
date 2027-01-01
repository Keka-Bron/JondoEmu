using Jondo.Wakfu.Protocol.Messages;

namespace Jondo.Wakfu.Server.Fights;

/// <summary>What a player does with its fighter besides walking: looking another way, and going round its dial.</summary>
public sealed partial class Fight
{
    /// <summary>
    /// The arrows of the interface and their keys, while places are being taken and in the turn of each one. It matters: blows
    /// from the side and from behind are harder.
    /// </summary>
    public Task FaceAsync(WakfuConnection client, long who, int direction) => DoAsync(() =>
    {
        Fighter? fighter = IsPlacing ? CanPlace(client) ? _fighters.Find(each => each.Id == who && each.Who.Client == client && !each.Gone) : null
            : Mine(client) is { } own && own.Id == who ? own : null;
        if (fighter is not null)
            Face(fighter, direction);
    });

    private void Face(Fighter fighter, int direction)
    {
        if (!fighter.Alive || direction is not (1 or 3 or 5 or 7) || fighter.Direction == direction
            || fighter.Has(FightProperty.CannotBeTurned) || fighter.Has(FightProperty.CannotTurnItself))
            return;
        fighter.Direction = direction;
        Tell(new FighterTurned(Id, NextNumber(), fighter.Id, direction));
    }

    /// <summary>Whoever the server plays, and has ended up walking away, looks at the nearest of its enemies before its turn ends: it gave them its back.</summary>
    internal void LookAtThem(Fighter fighter)
    {
        if (!Over && fighter is { Present: true, HasWalkedLast: true }
            && _fighters.Where(each => each.Team != fighter.Team && each.Present && each.Visible && each.CarriedBy is null).MinBy(fighter.DistanceTo) is { } enemy)
            Face(fighter, Towards(fighter.Cell, NearestOf(enemy, fighter.Cell)));
    }

    private bool _hitFromBehind;

    /// <summary>The guide of the lesson about positions asks for a blow "in the right area of effect to deal maximum damage": it is from behind.</summary>
    private int InLesson(Fighter caster, Fighter target, int amount)
    {
        if (Against?.Ordeal.FromBehind != true || target.Team == caster.Team || target.Team == 0)
            return amount;
        if (!Blow.IsFromBehind(caster, target))
            return Math.Min(amount, target.Health - 1);
        _hitFromBehind = true;
        return amount;
    }

    /// <summary>What a Xelor pays to go from one hour of its dial to another: "for a single WP", whatever way there is between.</summary>
    private const int DialCost = 1;

    private bool IsOnOwnHour(Fighter fighter, Cell cell) => _zones.Exists(zone => zone.Row.Kind == "HOUR" && zone.Caster == fighter && zone.Covers(cell));

    /// <summary>
    /// It is no way out of the reach of an enemy: the client adds to that point what is lost on leaving the cell, as for any other
    /// way, and does not let one go who cannot pay it (dbZ.ffV and dbZ.a).
    /// </summary>
    private bool GoByDial(Fighter fighter, Cell hour)
    {
        Cell before = fighter.Cell;
        var (action, movement) = LossAt(fighter, before);
        if (action > fighter.ActionPoints || movement > fighter.MovementPoints)
            return false;
        Fighter? holds = action + movement > 0 ? LockedBy(fighter, before).FirstOrDefault() : null;
        fighter.WakfuPoints -= DialCost;
        fighter.ActionPoints -= action;
        fighter.MovementPoints -= movement;
        fighter.Cell = hour;
        fighter.Direction = Towards(before, hour);
        Tell(new FighterMove(Id, NextNumber(), fighter.Id, fighter.Direction, [before, hour]) { Way = FighterMove.OnDial });
        Tell(EffectExecution.Spend(Id, NextNumber(), fighter.Id, action, movement, DialCost));
        PutDown(fighter.CarriedBy);
        RaisePaid(fighter, 0, 0, DialCost, null);
        RaiseLockCost(fighter, action, movement);
        Raise(FightEvent.ByDial, fighter);
        if (holds is { Present: true } && fighter.Present)
            Raise(FightEvent.Locked, holds, fighter);
        if (fighter.Present && fighter.Cell == hour)
            Moved(fighter, before);
        Tell(new FightActionsEnd(Id));
        Finish();
        return true;
    }
}
