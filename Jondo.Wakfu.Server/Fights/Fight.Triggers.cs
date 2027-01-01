using Jondo.Wakfu.Server.Data;

namespace Jondo.Wakfu.Server.Fights;

/// <summary>What waits on somebody for something to happen, and is set off or taken away by it.</summary>
public sealed partial class Fight
{
    /// <summary>However effects set each other off, after so many in one go something is wrong and they stop.</summary>
    private const int MostSetOff = 500;

    /// <summary>One inside the other they would end the whole server long before that many: they stop as well when there is no stack left.</summary>
    private bool MaySetOff => _setOff < MostSetOff && System.Runtime.CompilerServices.RuntimeHelpers.TryEnsureSufficientExecutionStack();

    /// <summary>What is being carried out because of something else: nothing sets itself off again.</summary>
    private readonly HashSet<(int Effect, long Caster, long Target)> _goingOn = [];
    private int _setOff;

    /// <summary>The spell being cast, for the conditions that ask for it.</summary>
    internal FightSpell? Casting { get; private set; }

    /// <summary>An event of the fight itself, such as a turn that starts.</summary>
    /// <summary>What starts some turns after it was cast: whose turns they are, and how many are left.</summary>
    private readonly List<(Fighter Clock, int Turns, Action Starts)> _later = [];

    internal void Later(Fighter clock, int turns, Action starts) => _later.Add((clock, turns, starts));

    /// <summary>A turn of somebody starts: what was waiting for that many of them begins.</summary>
    internal void StartDelayed(Fighter fighter)
    {
        List<Action> now = [];
        for (int at = 0; at < _later.Count; at++)
        {
            (Fighter clock, int turns, Action starts) = _later[at];
            if (clock != fighter)
                continue;
            _later[at] = (clock, turns - 1, starts);
            if (turns > 1)
                continue;
            now.Add(starts);
            _later.RemoveAt(at--);
        }

        foreach (Action starts in now)
            starts();
    }

    internal void Raise(int id, Fighter who, Fighter? target = null) => Raise(Happening.Of(id, who, target), Moment.Event);

    // A round is shared by the whole arena. Listeners interested in anybody still fire only once.
    internal void Broadcast(int id)
    {
        _setOff = 0;
        Raise(new Happening(new HashSet<int> { id }, null, null) { ToAll = true }, Moment.Event);
    }

    /// <summary>What waits for somebody to pay with its points comes in at the same moments as with an effect.</summary>
    private void RaisePaid(Fighter who, int action, int movement, int wakfu, FightSpell? spell)
    {
        Happening paid = FightEvent.Paid(who, action, movement, wakfu, spell);
        foreach (Moment moment in new[] { Moment.BeforeWorkingOut, Moment.BeforeDoing, Moment.AfterDoing, Moment.AfterAll })
            Raise(paid, moment);
    }

    /// <summary>The same for what the lock of an enemy takes, of each kind of points by itself.</summary>
    private void RaiseLockCost(Fighter who, int action, int movement)
    {
        foreach (Happening cost in new[] { (action, 0), (0, movement) }.Where(each => each.Item1 + each.Item2 > 0).Select(each => FightEvent.LockCost(who, each.Item1, each.Item2)))
            foreach (Moment moment in new[] { Moment.BeforeWorkingOut, Moment.BeforeDoing, Moment.AfterDoing, Moment.AfterAll })
                if (who.Present)
                    Raise(cost, moment);
    }

    /// <summary>
    /// Sets off all that was waiting for something, and takes away what lasted only until then. The order is that of the client
    /// (feg.L and fen): first what whoever does it has on for what it does, then what whoever it is done to has on, and then what
    /// waits for anybody, one fighter after another. In each of them the highest priority goes first, then the lowest row and then
    /// what was put on first; so it does not matter where something is worn, nor whether it is a passive spell or a sublimation.
    /// </summary>
    internal void Raise(Happening what, Moment moment)
    {
        if (what.Effect?.Has(EffectMark.Silent) == true)
            return;
        bool quiet = what.Effect is { } effect && (effect.Quiet || effect.Has(EffectMark.Quiet));
        List<Lasting> ended = [], ready = [];
        Dictionary<Fighter, int> places = [];
        foreach (Lasting each in Holders.SelectMany(fighter => fighter.Lasting))
        {
            places.TryAdd(each.Holder, places.Count);
            if (each.Holder.Gone || each.Effect == what.Effect || (quiet && !each.Effect.Has(EffectMark.AlwaysSetOff)) || !Concerns(each, what))
                continue;
            if (moment is Moment.AfterDoing or Moment.Event && (Meets(each.Effect, 2, what) || (each.State?.EndedBy.Any(what.Ids.Contains) ?? false)))
                ended.Add(each);
            if (each.Waits && Meets(each.Effect, (int)moment, what))
                ready.Add(each);
        }

        // Once something is done the client sets off what waited for it and only then takes away what lasted until then (Qj.a, its
        // moments 3 and 4); no row says which goes first in an event, and there what is put on by it has to last to the next one.
        // A fall is two events in one, falling and doing it for good: what goes off with the first and ends with the second, as the mimic that somebody has inside, does go off.
        bool GoesFirst(Lasting each) => moment == Moment.Event && ready.Contains(each) && each.Effect.Triggers[(int)moment].Any(id => what.Ids.Contains(id) && !each.Effect.Triggers[2].Contains(id));
        List<Lasting> after = moment == Moment.AfterDoing ? ended : [.. ended.Where(GoesFirst)];
        ended.Except(after).ToList().ForEach(TakeAway);
        foreach (Lasting each in ready.OrderBy(each => what.ToAll ? 0 : Turn(each.Effect.Listens)).ThenBy(each => places[each.Holder])
            .ThenByDescending(each => each.Effect.Priority).ThenBy(each => each.Effect.Id).ThenBy(each => each.Uid))
            if (!each.Holder.Gone && each.Holder.Lasting.Contains(each))
                SetOff(each, what);
        after.ForEach(TakeAway);

        static int Turn(TriggerListener listens) => listens switch { TriggerListener.Caster => 0, TriggerListener.Anybody => 2, _ => 1 };
    }

    private static bool Meets(SpellEffect effect, int list, Happening what) =>
        effect.Triggers.ElementAtOrDefault(list) is { Count: > 0 } ids && ids.Any(what.Ids.Contains);

    private static bool Concerns(Lasting waiting, Happening what) => what.ToAll || waiting.Effect.Listens switch
    {
        TriggerListener.Caster => what.Caster == waiting.Holder,
        TriggerListener.Anybody => true,
        _ => what.Target == waiting.Holder,
    };

    /// <summary>
    /// The fight is about to end, and what somebody brought to it from the world and waits for that does its part in what it gives, such as a flask of wisdom.
    /// What has been put on in the fight goes with it.
    /// </summary>
    private void RaiseEnd()
    {
        if (_phase != FightPhase.Going)
            return;
        _setOff = 0;
        var end = new Happening(new HashSet<int> { FightEvent.FightEnds }, null, null) { ToAll = true };
        foreach (Lasting each in Holders.SelectMany(holder => holder.Lasting)
                     .Where(each => each is { Waits: true, Source.State: { OutlivesFights: true, IsSeen: true } } && Meets(each.Effect, (int)Moment.Event, end)).ToList())
            if (!each.Holder.Gone && each.Holder.Lasting.Contains(each))
                SetOff(each, end);
    }

    private void SetOff(Lasting waiting, Happening what)
    {
        Fighter? target = waiting.Effect.HitsWhenSetOff switch
        {
            TriggerRole.Holder => waiting.Holder,
            TriggerRole.Other => waiting.Caster,
            TriggerRole.OutsideCaster => what.Caster,
            TriggerRole.OutsideTarget => what.OutsideTarget,
            _ => waiting.Target,
        };
        Fighter? caster = waiting.Effect.CastsWhenSetOff switch
        {
            TriggerRole.Holder => waiting.Holder,
            TriggerRole.Other => waiting.Target,
            TriggerRole.OutsideCaster => what.Caster,
            TriggerRole.OutsideTarget => what.OutsideTarget,
            _ => waiting.Caster,
        };
        bool onCell = target is null && what.Aimed is not null && EffectAction.IsOnCells(waiting.Effect);
        (int, long, long) goingOn = (waiting.Effect.Id, caster?.Id ?? 0, target?.Id ?? 0);
        if (Over || caster is null || caster.Gone || target?.Gone == true || target is null && !onCell
            || waiting.Run is null || waiting.Times > 0 && waiting.Pending >= waiting.Times
            || !MaySetOff || !_goingOn.Add(goingOn))
            return;
        _setOff++;
        waiting.Pending++;
        try
        {
            if (waiting.Run.SetOff(waiting, caster, target, what) && waiting.Times > 0 && --waiting.Times == 0)
                TakeAway(waiting);
        }
        finally
        {
            waiting.Pending--;
            _goingOn.Remove(goingOn);
        }
    }
}
