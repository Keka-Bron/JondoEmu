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

    /// <summary>Has the clients play what an effect is only there to show, on somebody or on a cell.</summary>
    internal void Play(Fighter caster, Fighter? target, SpellEffect effect, Cell cell, IReadOnlyList<(int Field, long Value)>? detail = null)
    {
        if (effect.Script <= 0 && !effect.PlaysOnce)
            return;
        var played = new EffectExecution(Id, NextNumber(), effect.Action, effect.Id, caster.Id, target is null || target.Who.Kind == ActorKind.Ground ? EffectExecution.Nobody : target.Id, 0)
            { At = cell, Detail = detail ?? [], SetOff = effect.Waits };
        Tell(played);
        if (effect.Script is PaintsTheGround or CleansTheGround)
            _painted = effect.Script == PaintsTheGround ? played : null;
    }

    /// <summary>The two scripts of the client that colour the ground around somebody by the side it is seen from, and that take the colours away.</summary>
    private const int PaintsTheGround = 4142960, CleansTheGround = 4142961;

    /// <summary>
    /// The colours that are on the ground. They are no area and the client keeps them by itself, and the state of the first lesson of the dojo (7884) puts them
    /// only once: whoever comes back with a client that has just begun is told of them again.
    /// </summary>
    private EffectExecution? _painted;

    /// <summary>The state takes its colours away when whoever has it falls. A fight that is given up ends before that, and they would stay in the client on the floor of the next one.</summary>
    private void CleanTheGround()
    {
        const long cleans = 353151;
        if (_painted is { } colours)
            Tell(colours with { Number = NextNumber(), EffectUid = cleans });
        _painted = null;
    }

    /// <summary>Tells of a characteristic that is so much from now on.</summary>
    internal int ShowSet(Fighter caster, Fighter target, SpellEffect effect, int value, bool most)
    {
        Tell(Of(caster, target, effect, value) with { SetsMost = most });
        return value;
    }

    /// <summary>Leaves somebody with as much of something as another one has, or a share of it, and room for as much.</summary>
    /// <param name="had">
    /// What there was of it as the effect began to wait for what sets it off: the client works it out then (fbo.baV), "at its application". What an Osamodas calls is so as its
    /// master was when the fight began, and not as it is when it comes: it does not come wounded.
    /// </param>
    internal int CopyOnce(Fighter caster, Fighter target, SpellEffect effect, FighterStat stat, int share, (int Now, int Most)? had = null)
    {
        int Share(int amount) => Blow.Percent(amount, share);
        (int now, int most) = had ?? caster.Gauge(stat);
        (now, most) = (Share(now), stat is FighterStat.Health or FighterStat.WakfuPoints or FighterStat.ActionPoints or FighterStat.MovementPoints
            ? Share(most) : int.MaxValue);
        switch (stat)
        {
            case FighterStat.Armor:
                target.SetArmor(now);
                (now, most) = target.Gauge(stat);
                break;
            case FighterStat.Health:
                target.SetHealth(Math.Max(1, most), most: true);
                target.SetHealth(now, most: false);
                (now, most) = target.Gauge(stat);
                break;
            case FighterStat.WakfuPoints:
                target.SetWakfuPoints(Math.Max(0, most), most: true);
                target.SetWakfuPoints(now, most: false);
                (now, most) = target.Gauge(stat);
                break;
            case FighterStat.ActionPoints or FighterStat.MovementPoints:
                (now, most) = (Math.Max(0, now), Math.Max(0, most));
                target.SetPoints(stat == FighterStat.ActionPoints, most, everyTurn: true); // its turns begin with all that the other one can have
                target.SetPoints(stat == FighterStat.ActionPoints, now, everyTurn: false);
                break;
            default:
                target.SetStat(stat, now);
                break;
        }

        Tell(Of(caster, target, effect, now) with { Detail = [(10, most), (12, (int)stat)] });
        return now;
    }

    /// <summary>
    /// Whether a blow is blocked. It is drawn as the blow is worked out (fbI.C of the client): what waits for it to be done knows
    /// already, and may take more off it or put more on.
    /// </summary>
    internal bool Blocks(Fighter caster, Fighter target, SpellEffect effect) =>
        caster != target && !effect.Has(EffectMark.CannotBeBlocked) && target.Stat(FighterStat.Block) is > 0 and var block && Luck(block);

    internal int Hurt(Fighter caster, Fighter target, SpellEffect effect, int amount, Happening hit)
    {
        if (!target.Alive || amount <= 0 || target == _patient || IsCryptGuardian(target) || IsHideoutGuard(target))
            return 0;
        if (StrikeHideoutBarrel(caster, target))
            return 0;
        // A death reaction may cause another blow before this one returns.
        if (hit.Blocked)
        {
            amount = Blow.AfterBlock(amount);
            hit.IsAlso(FightEvent.BlockedBlow);
        }
        int taken = target.Hurt(amount, effect.Has(EffectMark.ThroughArmor));
        // The client is told the whole blow, and keeps by itself the health that cannot be taken (fju.of): so it still counts, and sets off what it does, at one.
        bool scores = target == Scored;
        long before = Score;
        if (scores)
            (taken, Score) = (amount, Score + amount);
        if (taken > 0 && DefendingMilo && target.Alive && target.Who.Breed == 4152
            && target.Castable.FirstOrDefault(s => s.Id == 5828) is { } work)
            new SpellRun(this, work).TakeState(target, 4489, 1);
        // The client writes the whole blow over whoever falls, and takes no more health away than there was (fbI.a and fju.of of its classes). A heal it does cut
        // to what there was room for (fbH.fSe), and so does Heal. Whoever something keeps alive loses only what is told.
        if (taken > 0)
            Show(caster, target, effect, target.Alive ? taken : amount);
        if (scores)
        {
            ShowScore();
            ScoreGrows(target, before);
        }
        if (!target.Alive && _patient != null && _zones.Find(z => z.Row.Id == 630 && z.Body == target) is { } barrel)
            BreakBarrel(barrel);
        else if (!target.Alive && target.Who.Kind == ActorKind.Ground)
        {
            if (ZoneOf(target) is { } broken)
                Break(broken, caster);
        }
        else if (!target.Alive)
            Dies(caster, target);
        return taken;
    }

    /// <param name="quiet">Whether nothing that waits for somebody to be knocked out hears of it.</param>
    internal void Kill(Fighter caster, Fighter target, SpellEffect effect, bool quiet = false)
    {
        if (!target.Alive || IsCryptGuardian(target) || BlocksHideoutKill(target, effect.Id) || target == _patient && effect.Id != 107114)
            return;
        // The ending of a boss with a score asks twice for the state of it: once to fall himself, and then, without it, to do away with the players.
        if (target.Team == 0 && Contest is { Reached: > 0 } && Scored is { Alive: false })
            return;
        if (effect.Action == EffectAction.SendAway && StaysForIt(target))
            _gotAway.Add(target);
        target.Fall();
        Show(caster, target, effect, 0);
        if (effect.Action == EffectAction.Kill && target.Who.Kind == ActorKind.Player)
            _outOfPlay.Add(target);                      // the client leaves it no round to be raised in; a knock-out does
        Dies(caster, target, quiet);
    }

    // A revival during either death notification interrupts cleanup. The fighter
    // still has its original listeners, including any reaction currently in use.
    private readonly HashSet<Fighter> _pendingDeaths = [];

    /// <summary>Whether somebody has just fallen and those that wait for a death are hearing of it.</summary>
    internal bool IsFalling(Fighter fighter) => _pendingDeaths.Contains(fighter);

    /// <summary>A share of a blow or of a heal goes to somebody else, as if it had been for them; what is left goes on.</summary>
    /// <param name="most">No more than this; zero is no limit.</param>
    internal int TakeShare(Fighter target, Happening cause, int percent, int most)
    {
        int part = (int)((long)cause.Value * Math.Clamp(percent, 0, 100) / 100);
        if (most > 0)
            part = Math.Min(part, most);
        if (part <= 0 || cause is not { Effect: { } effect, Caster: { } from })
            return 0;
        bool heals = EffectAction.HealElement(effect.Action) is not null;
        if (!heals && effect.DamageElement is null)
            return 0;
        cause.Value -= part;
        return heals ? Heal(from, target, effect, part)
            : Hurt(from, target, effect, part, new Happening(cause.Ids, from, target) { Effect = effect, Spell = cause.Spell, Indirect = cause.Indirect, Critical = cause.Critical, Blocked = Blocks(from, target, effect) });
    }

    /// <summary>Takes from somebody all that its passive spells and what it is by nature have put on it.</summary>
    /// <param name="says">The state that asks for it, which stays: in the games of the client it is also what the player is by nature.</param>
    internal void WithoutPassives(Fighter target, Lasting? says = null)
    {
        HashSet<int> rows = [], states = [];
        foreach (FightSpell passive in target.Who.Passives)
        {
            if (passive.Id < 0)                          // what somebody is, and not a spell of the tables
                states.Add(-passive.Id);
            Stack<SpellEffect> left = new(passive.Effects);
            while (passive.Id >= 0 && left.TryPop(out SpellEffect? effect))
                if (rows.Add(effect.Id))
                    foreach (SpellEffect inside in passive.Inside(effect))
                        left.Push(inside);
        }

        foreach (Lasting each in target.Lasting.Where(each => each != says && each.Source is null && (rows.Contains(each.Effect.Id) || each.State is { } state && states.Contains(state.Id))).ToList())
            TakeAway(each);
    }

    /// <summary>Tells of a death, sets off what waited for it and lets go of all that the dead one had on.</summary>
    private void Dies(Fighter killer, Fighter dead, bool quiet = false)
    {
        // Normal damage, instant kills, withdrawals and summons all remove a turn on the client.
        _someoneFell = true;
        _fallen.Add(dead);
        if (killer != dead && killer.Team == dead.Team && dead.Who is { IsPlayer: true } && killer.Who is { IsPlayer: true, Client: { } betrayer })
            Betrayers.Add(betrayer);
        bool canRise = CanBeRaised(dead);
        if (dead.RoundsDown is { } rounds)
            dead.RoundsDown = dead.Lasting.Exists(each => each.Effect.Action == EffectAction.FewestRoundsDown && each.Value > 0) ? null
                : rounds + dead.Lasting.Where(each => each.Effect.Action == EffectAction.MoreRoundsDown).Sum(each => each.Value);
        if (!canRise)
            _outOfPlay.Add(dead);
        Tell(new FighterDeath(Id, NextNumber(), dead.Id) { CanBeRaised = canRise });
        _pendingDeaths.Add(dead);
        Raise(FightEvent.Death, killer, dead);
        if (!_pendingDeaths.Contains(dead))
            return;
        if (!quiet)
            Raise(new Happening(new HashSet<int>(canRise ? [FightEvent.KnockedOut] : [FightEvent.KnockedOut, FightEvent.DiesForGood]), killer, dead), Moment.Event);
        if (!_pendingDeaths.Remove(dead) || dead.Alive)
            return;
        if (!canRise)
            Raise(FightEvent.OutOfPlay, killer, dead);
        if (dead is { Captive: { } place, Summoner: { } master })
            master.CameBack[place] = _round;
        // Movement has already been paid for when a reaction kills the
        // carrier, but the passenger may still be at the preceding cell.
        Fighter? passenger = dead.Carries;
        PutDown(dead);
        if (passenger is { Present: true } && passenger.Cell != dead.Cell)
        {
            Cell before = passenger.Cell;
            passenger.Cell = dead.Cell;
            Moved(passenger, before);
        }
        PutDown(dead.CarriedBy);
        TellLetGo();
        foreach (Lasting ground in dead.Lasting.Where(each => each.Zone is not null).ToList())
            TakeAway(ground);
        if (dead.Lasting.Find(each => each.Effect.Action == EffectAction.ChangeSide) is { } first)
            dead.Team = first.Before;
        // Remove dependent effects even when a state has conferred them on
        // somebody else. What only counts its turns goes on, a turn for each round (AgeOfTheFallen).
        foreach (Lasting state in dead.Lasting.Where(each => each.State is not null).ToList())
            TakeAway(state);
        dead.Lasting.Clear();
        foreach (Fighter summon in _fighters.Where(each => each.Summoner == dead && each.Present && !each.IndependentSummon && !StaysForIt(each)).ToList())
        {
            summon.Fall();
            Dies(killer, summon);
        }
    }

    /// <summary>Only players can be brought back, and not for ever.</summary>
    private readonly HashSet<Fighter> _outOfPlay = [];
    internal bool IsOutOfPlay(Fighter fighter) => fighter.Gone || _outOfPlay.Contains(fighter);
    internal bool CanBeRaised(Fighter fighter) =>
        fighter.Who.Kind == ActorKind.Player && fighter.Summoner is null
        && !IsOutOfPlay(fighter) && !fighter.Has(FightProperty.CannotBeRaised);

    /// <summary>Somebody knocked out plays again, where it fell; the passive spells it had come with it.</summary>
    internal int Rise(Fighter caster, Fighter target, SpellEffect effect, int health)
    {
        if (target.Alive || !CanBeRaised(target) || !IsFree(target.Cell))
            return 0;
        target.Rise(health);
        target.Raised = true;
        bool interrupted = _pendingDeaths.Remove(target);
        int restored = target.Health;
        _fallen.Remove(target);
        Show(caster, target, effect, restored);
        Tell(new FighterBack(Id, NextNumber(), target.Id));
        if (!interrupted)
            foreach (FightSpell passive in target.Who.Passives)
                if (target.Present)
                    new SpellRun(this, passive).Stand(target);
        if (target.Present)
            Moved(target, null);
        if (target.Present)
            Raise(FightEvent.ComesBack, caster, target);
        return restored;
    }

    /// <summary>Takes somebody up: from then on it goes wherever the other one does.</summary>
    internal bool Carry(Fighter caster, Fighter target, SpellEffect effect)
    {
        if (caster == target || caster.Carries is not null || caster.CarriedBy is not null || target.CarriedBy is not null || target.Carries is not null
            || target.Has(FightProperty.CannotBeCarried) || ResistsMovement(target))
            return false;
        Cell before = target.Cell;
        (caster.Carries, caster.CarriesBy, target.CarriedBy, target.Cell) = (target, effect.Id, caster, caster.Cell);
        Show(caster, target, effect, 0);
        Moved(target, before);
        return true;
    }

    /// <summary>Whoever was taken up stands by itself again, on the same cell or wherever it is going.</summary>
    private void PutDown(Fighter? carrier)
    {
        if (carrier?.Carries is not { } load)
            return;
        (carrier.Carries, load.CarriedBy) = (null, null);
        _letGo.Add((carrier, load));
    }

    /// <summary>Those who have just been let go of, and by whom: it is heard once they are where they come to.</summary>
    private readonly List<(Fighter Carrier, Fighter Load)> _letGo = [];

    private void TellLetGo()
    {
        while (_letGo is [var (carrier, load), ..])
        {
            _letGo.RemoveAt(0);
            Raise(FightEvent.LetGo, carrier, load);
        }
    }

    /// <summary>Throws whoever is taken up to a cell, or to the first free one of the area there.</summary>
    internal bool Throw(Fighter caster, Cell cell, IEnumerable<Cell> around, SpellEffect effect, bool overAnything)
    {
        if (caster.Carries is not { } load)
            return false;
        List<Cell> free = overAnything && Arena.At(cell.X, cell.Y) == cell ? [cell] : [.. new[] { cell }.Concat(around).Where(IsFree).Take(1)];
        if (free.Count == 0)
            return false;
        Cell before = load.Cell;
        PutDown(caster);
        load.Cell = free[0];
        Tell(Of(caster, load, effect, 0) with { Lands = load.Cell, Detail = [(17, overAnything ? 1 : 0)] });
        Moved(load, before);
        return true;
    }

    /// <summary>Somebody is of the other side for as long as it lasts.</summary>
    internal void ChangeSide(Fighter caster, Fighter target, SpellEffect effect, int side, int turns, Lasting? state)
    {
        if (side is not (0 or 1))
            return;
        int before = target.Team;
        target.Team = side;
        Stay(new Lasting(NextNumber(), effect, caster, target, turns == 0 && !effect.EndsWithTurn ? -1 : turns)
        {
            Value = side, Before = before, Source = state, EndsWithTurn = effect.EndsWithTurn,
        });
    }

    internal int Heal(Fighter caster, Fighter target, SpellEffect effect, int amount) =>
        target.Heal(amount) is > 0 and var given ? Show(caster, target, effect, given) : 0;

    internal int Arm(Fighter caster, Fighter target, SpellEffect effect, int amount)
    {
        int room = target.RoomForArmor;
        amount = Math.Clamp(amount, 0, room);
        if (amount == 0)
            return 0;
        target.Armor += amount;
        Tell(Of(caster, target, effect, amount) with { Room = room });
        return amount;
    }

    /// <summary>Makes somebody look another way; the client's numbers from 6 on go by where both look and stand.</summary>
    internal void Turn(Fighter caster, Fighter target, SpellEffect effect, int how, Cell cell)
    {
        const int toCell = 0, atRandom = 5, theSame = 6, against = 7, casterToTarget = 8, targetToCaster = 9, aside = 10, round = 11;
        if (how == atRandom)
            how = 1 + Next(4);
        Fighter who = how == casterToTarget ? caster : target;
        int way = how switch
        {
            toCell => Towards(target.Cell, cell),
            1 => 5,                                      // the four ways, in an order of their own
            2 => 7,
            3 => 1,
            4 => 3,
            theSame => caster.Direction,
            against => (caster.Direction + 4) % 8,
            casterToTarget => Towards(caster.Cell, target.Cell),
            targetToCaster => Towards(target.Cell, caster.Cell),
            aside => caster.Direction switch { 1 => 3, 3 => 1, 5 => 7, _ => 5 },
            round => (target.Direction + 4) % 8,
            _ => who.Direction,
        };
        if (way == who.Direction || who.Has(FightProperty.CannotBeTurned))
            return;
        who.Direction = way;
        Show(caster, who, effect, way);
    }

    /// <summary>Goes the other way from a cell, as far as it can.</summary>
    internal bool GoAway(Fighter who, Cell cell, int cells, SpellEffect effect)
    {
        if (who.Cell == cell)
            return false;
        Cell before = who.Cell;
        Slide(who, who, effect, cells, Towards(cell, who.Cell));
        return who.Cell != before;
    }

    /// <param name="through">Whether it is told to move even who is held on its place.</param>
    private static bool ResistsMovement(Fighter who, bool through = false) => !who.Alive || who.Gone || (!through && who.Has(FightProperty.Stabilized))
        || who.Has(FightProperty.Rooted) || who.Has(FightProperty.CannotBeMoved);

    internal bool CanShove(Fighter who, int way, bool through)
    {
        if (who.CarriedBy is not null || ResistsMovement(who, through))
            return false;
        (int x, int y) = EffectArea.Step(way);
        return Arena.At(who.Cell.X + x, who.Cell.Y + y) is { } next && Arena.Around(who.Cell).Contains(next) && HasRoom(who, next);
    }

    /// <summary>Pushes somebody away from another, or pulls it closer with a number below zero, until something is in the way.</summary>
    internal bool Shove(Fighter from, Fighter who, int cells, SpellEffect effect)
    {
        if (cells == 0 || from.Cell == who.Cell)
            return false;
        Cell before = who.Cell;
        Shove(from, who, cells > 0 ? Towards(from.Cell, who.Cell) : Towards(who.Cell, from.Cell), Math.Abs(cells), effect);
        return who.Cell != before;
    }

    /// <summary>Moves somebody one way, up to a cell if there is one; true when something stops it before the end, and who it is if it is somebody.</summary>
    internal bool Shove(Fighter from, Fighter who, int way, int cells, SpellEffect effect, Cell? stop, bool through, out Fighter? inTheWay)
    {
        inTheWay = null;
        if (cells <= 0 || who.CarriedBy is not null || ResistsMovement(who, through) || Slide(from, who, effect, cells, way, stop, through) == 0)
            return false;
        (int x, int y) = EffectArea.Step(way);
        inTheWay = who.Body(who.Cell).Select(cell => Arena.At(cell.X + x, cell.Y + y)).OfType<Cell>().Select(StandingAt).FirstOrDefault(each => each is not null && each != who);
        return true;
    }

    private void Shove(Fighter from, Fighter who, int way, int cells, SpellEffect effect) => Shove(from, who, way, cells, effect, null, false, out _);

    /// <summary>
    /// Brings somebody near a cell: so many cells, always the same way, no farther than the cell and never past who is in the way. Who is held
    /// on its place stays there, and who cannot come nearer to anything (fbF.fRW of the client).
    /// </summary>
    internal bool Approach(Fighter who, Cell cell, int? cells, SpellEffect effect)
    {
        Cell before = who.Cell;
        if (who.Cell == cell)
            return false;
        if (!who.Has(FightProperty.Rooted) && !who.Has(FightProperty.CannotComeNearer) && (!who.Has(FightProperty.Stabilized) || effect.Has(EffectMark.MovesAnybody)))
            Slide(who, who, effect, cells ?? Arena.Distance(who.Cell, cell), Towards(who.Cell, cell), cell);
        if (who.Cell != before)
            return true;
        // The script of a charge walks it up to the target before this, whoever is on that cell: it has to be told that it is where it was.
        if (who.Present && !Over)
            Tell(Of(who, who, effect, 0) with { Path = [before] });
        return false;
    }

    /// <summary>Moves somebody cell by cell; it gives back how many were left when something was in the way.</summary>
    private int Slide(Fighter caster, Fighter who, SpellEffect effect, int most, int way, Cell? stop = null, bool through = false)
    {
        (int x, int y) = EffectArea.Step(way);
        // A slide can cross a trap before its destination. Rebuild the remaining
        // path after each transition in case the field or the traveller changed.
        while (most > 0 && who.Alive && !who.Gone && !Over)
        {
            List<Cell> path = [];
            Cell before = who.Cell, at = before;
            bool crossing = false;
            Cell? Following(Cell origin)
            {
                return origin != stop && Arena.At(origin.X + x, origin.Y + y) is { } found && Arena.Around(origin).Contains(found) && HasRoom(who, found) ? found : null;
            }
            while (path.Count < most && Following(at) is { } step)
            {
                path.Add(step);
                if (path.Count < most && CrossesGround(who, at, step) && Following(step) is not null)
                {
                    crossing = true;
                    break;
                }
                at = step;
            }
            if (path.Count == 0)
                return at == stop ? 0 : most;
            // A carried fighter can move itself off its carrier. Only detach
            // once the first step is known to be possible.
            PutDown(who.CarriedBy);
            most -= path.Count;
            who.Cell = path[^1];
            Tell(Of(caster, who, effect, path.Count) with { Path = path });
            Moved(who, before, stops: !crossing);
            if (!who.Present || who.Cell != path[^1] || who.CarriedBy is not null || Over)
                return 0;
            if (!crossing)
                return who.Cell == stop ? 0 : most;
            if ((caster != who && ResistsMovement(who, through)) || Following(who.Cell) is null)
            {
                StoppedAtCrossing(who, before);
                return who.Cell == stop || ResistsMovement(who, through) ? 0 : most;
            }
        }
        return 0;
    }

    /// <param name="taken">Whether it goes there though somebody is on it: two of them change places like that.</param>
    internal bool Teleport(Fighter caster, Fighter who, Cell cell, SpellEffect effect, bool taken = false, bool through = false)
    {
        if ((!taken && !HasRoom(who, cell)) || caster != who && ResistsMovement(who, through))
            return false;
        PutDown(who.CarriedBy);
        Cell before = who.Cell;
        who.Cell = cell;
        Tell(Of(caster, who, effect, 0) with { Lands = cell });
        Moved(who, before);
        return true;
    }

    internal bool Swap(Fighter caster, Fighter other, SpellEffect effect, bool through = false)
    {
        if (caster == other || caster.CarriedBy is not null || other.CarriedBy is not null
            || ResistsMovement(caster, through) || ResistsMovement(other, through)
            || caster.Radius != other.Radius && !(HasRoom(caster, other.Cell, other) && HasRoom(other, caster.Cell, caster)))
            return false;
        (caster.Cell, other.Cell) = (other.Cell, caster.Cell);
        Tell(Of(caster, other, effect, 0) with { Lands = caster.Cell, OtherLands = other.Cell });
        (Cell first, Cell second) = (other.Cell, caster.Cell);
        Moved(caster, first);
        Moved(other, second);
        return true;
    }

    /// <summary>Puts on somebody a characteristic that is not its own; without turns to last, or a state behind, it is for good.</summary>
    internal int PutOn(Fighter caster, Fighter target, SpellEffect effect, int value, int turns, Lasting? state, Zone? from, bool shown)
    {
        int most = target.MostHealth;
        bool changesLimit = effect.Action is EffectAction.MostGain or EffectAction.MostLoss;
        int action = changesLimit ? target.MostActionPoints : 0;
        int movement = changesLimit ? target.MostMovementPoints : 0;
        Stay(new Lasting(NextNumber(), effect, caster, target, turns == 0 && !effect.EndsWithTurn ? -1 : turns)
        {
            Detail = effect.Action switch
            {
                EffectAction.HealthShare => [(35, Says(effect, 1) || effect.Values.Count < 3 ? 1 : 0)],
                EffectAction.MostGain or EffectAction.MostLoss => [(12, effect.Values[0].Rounded(1))],
                _ => Naming(effect, value),
            },
            Value = value, Source = state, From = from, EndsWithTurn = effect.EndsWithTurn, Shown = shown && target.Who.Kind != ActorKind.Ground,
        });
        if (EffectAction.Boosts(effect.Action) is { } more && Says(effect, 1))
            target.Give(more, value);
        else if (effect.Action == EffectAction.HealthShare && (Says(effect, 1) || effect.Values.Count < 3))
            target.Give(FighterStat.Health, target.MostHealth - most);
        else if (effect.Values.Count > 3 && !Says(effect, 3))
            target.Fit(target.MostActionPoints, target.MostMovementPoints);     // only the room for it gets less
        else if (effect.Action == EffectAction.ActionPointsLower)
            target.ActionPoints = Math.Max(0, target.ActionPoints - value);
        else if (effect.Action == EffectAction.MovementPointsLower)
            target.MovementPoints = Math.Max(0, target.MovementPoints - value);
        else if (effect.Action == EffectAction.WakfuPointsLower)
            target.WakfuPoints = Math.Min(target.WakfuPoints, target.MostWakfuPoints);
        if (changesLimit)
            target.Fit(action, movement);
        else if (target.MostHealth < most)
            target.FitHealth();
        return value;
    }

    /// <summary>What a spell costs to somebody whom something else has made cast it.</summary>
    internal void Pay(Fighter who, FightSpell spell)
    {
        who.Pay(spell);
        TellCost(who, spell);
        RaisePaid(who, spell.Cost, spell.MovementCost, spell.WakfuCost, spell);
    }

    private void TellCost(Fighter who, FightSpell spell)
    {
        Tell(EffectExecution.Spend(Id, NextNumber(), who.Id, spell.Cost, spell.MovementCost, spell.WakfuCost));
        if (spell.StasisCost > 0)
            Tell(EffectExecution.SpendStasis(Id, NextNumber(), who.Id, spell.StasisCost));
        if (spell.Breeze != 0)
            Tell(EffectExecution.SpendBreeze(Id, NextNumber(), who.Id, who.BreezeOf(spell)));
    }

    private static bool Says(SpellEffect effect, int index) => effect.Values.Count > index && effect.Values[index].Rounded(1) != 0;

    // Applying a state may cast a different spell, with its own SpellRun, in the same call chain.
    internal HashSet<(Fighter Target, int State, int Level)> ApplyingStates { get; } = [];

    // The states of what lies on the ground are told too: the client looks for them before it lets some spells go,
    // such as the Avalanche of the Feca on an ally, which wants one of its glyphs near.
    internal Lasting PutOn(Fighter caster, Fighter target, SpellEffect effect, SpellState state, int level, Zone? from) => Stay(
        new Lasting(NextNumber(), effect, caster, target, state.Turns.Whole(level) is > 0 and var turns ? turns : -1)
        {
            State = state, Level = level, From = from, EndsWithTurn = state.EndsWithTurn, Clock = state.CountsCasterTurns ? caster : target,
        });

    internal Lasting Stay(Lasting what)
    {
        what.Until = DateOf(what);
        if (what is { State: null, Source: null, From: null })
            what.Bonus = _takenBonus;
        what.Holder.Lasting.Add(what);
        if (!what.Shown)
            return what;
        Tell(new EffectApplication(Of(what)));
        if (!what.Waits)                                 // it is there, but it has not happened yet
            Tell(Of(what));
        return what;
    }

    /// <summary>
    /// The client lists the states of somebody by what is active of each (bke.w and bmL.dww): one that only waits for something,
    /// such as the shields of the Feca, has nothing there for its icon. One of those that wait is told then, without carrying it out; and
    /// when none waits, whatever else there is of it, as the property of those that only give one. It lists them only by the rows that say so: without one of
    /// those among what it has been told, such as in Putrefaction, it is told of that one too.
    /// </summary>
    internal void Reveal(Lasting state)
    {
        if (state is not { State.IsSeen: true, Shown: true } || state.Holder is not { Who.Kind: not ActorKind.Ground } holder)
            return;
        RevealOne([.. holder.Lasting.Where(each => each.Source == state)]);
    }

    /// <summary>Tells one of what came together, when none of it has been told.</summary>
    private void RevealOne(List<Lasting> its)
    {
        // What its row gives no turns, such as a change of a characteristic for good, happens for the client and is over.
        static bool IsKept(Lasting each) => each.Effect.Turns is not { Base: 0, Step: 0 } || each.Effect.EndsWithTurn;
        its.RemoveAll(each => !IsKept(each));
        if (its.Exists(each => each.Effect.ListsState))
            its.RemoveAll(each => !each.Effect.ListsState);
        if (its.Exists(each => each.Shown) || its.OrderByDescending(each => each.Waits).ThenByDescending(each => each.Times < 0).FirstOrDefault() is not { } waiting)
            return;
        waiting.Shown = true;
        Tell(new EffectApplication(Of(waiting)));
        if (waiting is { Waits: false, Effect.Action: EffectAction.Property }) // it has it from now on, and only so is it listed: Living-Dead
            Tell(Of(waiting));
    }

    /// <summary>Takes away something that lasted, and with a state all that came with it.</summary>
    internal void TakeAway(Lasting what)
    {
        Fighter holder = what.Holder;
        int index = holder.Lasting.IndexOf(what);
        if (index < 0)
            return;
        int most = holder.MostHealth, action = holder.MostActionPoints, movement = holder.MostMovementPoints;
        holder.Lasting.RemoveAt(index);
        if (what.Effect.Action == EffectAction.ChangeSide)
        {
            if (holder.Lasting.FindIndex(index, each => each.Effect.Action == EffectAction.ChangeSide) is >= 0 and var next)
                holder.Lasting[next].Before = what.Before;
            else
                holder.Team = what.Before;
        }
        // The health that a mimic comes out with is its own, and does not go with whoever had it inside.
        foreach (Lasting child in Holders.SelectMany(each => each.Lasting).Where(each => each.Source == what && (what.State?.Id != HasMimic || each.Holder == holder)).ToList())
            TakeAway(child);
        if (holder.Alive && EffectAction.Boosts(what.Effect.Action) is { } less && Says(what.Effect, 2))
            holder.Give(less, -what.Value);
        else if (holder.Alive && EffectAction.Lowers(what.Effect.Action) is { } back && (what.Effect.Values.Count < 3 || Says(what.Effect, 2)))
            holder.Give(back, what.Value);
        else if (holder.Alive && what.Effect.Action == EffectAction.HealthShare && Says(what.Effect, 2))
            holder.Give(FighterStat.Health, holder.MostHealth - most);
        holder.Fit(action, movement);
        if (what.Shown)
            Tell(new EffectRemoval(Of(what)));
        if (what.Zone is { } zone)
            Clear(zone, told: true);
        if (what is { Shown: true, Source: { } state } && holder.Lasting.Contains(state))
            Reveal(state);                               // it may have been all that the client had of it
    }

    /// <summary>
    /// What a fight has put on the players ends with it. The client forgets most of it by itself, but not the states that are also for the world, such as the
    /// bonus to the loot of a rift, which stayed for good. Of those that they brought from the world it has two then, its own and the one of the fight: this one ends as
    /// well, and what the first brings is told again once the fight is closed (<see cref="World.WorldStates.AgainAsync"/>).
    /// </summary>
    private void LeaveBehind()
    {
        bool any = false;
        foreach (Fighter fighter in _fighters.Where(each => !each.Gone && (each.Who.Kind == ActorKind.Player || each.Who.Hero is not null)))
            foreach (Lasting state in fighter.Lasting.Where(each => each is { Shown: true, State.OutlivesFights: true }).ToList())
                foreach (Lasting each in Holders.SelectMany(holder => holder.Lasting).Where(each => each.Source == state && each.Shown).Append(state).ToList())
                {
                    Tell(new EffectRemoval(Of(each)));
                    any = true;
                }

        if (any)
            Tell(new FightActionsEnd(Id));
    }

    /// <summary>
    /// The round in which something goes, by the timeline of the client (SZ.a and TH.a). What goes as a turn starts has a whole turn before
    /// it: for somebody in its own turn that is the one it is in; for anybody else, and between two turns, the next one it plays.
    /// </summary>
    private int? DateOf(Lasting what)
    {
        if (what.Turns < 0)
            return null;
        bool playing = what.Clock == _playing;
        int place = what.Clock.Present ? _order.IndexOf(what.Clock) : -1, round = Math.Max(Round, 1);
        int first = !playing && place >= 0 && (place < _turn || place == _turn && what.Clock == _last) ? round + 1 : round;
        if (what.Turns == 0 && !what.EndsWithTurn)
            return playing ? first + 1 : first;          // it is there until its next turn, whichever that is
        int more = playing && what.State is null && what.Effect.NotThisTurn ? 1 : 0;
        return Math.Max(first, first + what.Turns - (what.EndsWithTurn ? 1 : 0) + more);
    }

    /// <summary>A turn of somebody starts or ends: what was to last until then goes.</summary>
    internal void Age(Fighter fighter, bool starting) => Expire(each => each.Clock == fighter && each.EndsWithTurn != starting && each.Until <= Math.Max(Round, 1));

    /// <summary>Who is in the middle of its turn, from what goes as it starts until what goes as it ends; and who has begun the last one there has been.</summary>
    private Fighter? _playing, _last;

    private void Expire(Func<Lasting, bool> goes)
    {
        foreach (Lasting what in Holders.SelectMany(each => each.Lasting).Where(goes).ToList())
            if (what.Holder.Lasting.Contains(what))
                TakeAway(what);
    }

    /// <summary>
    /// As a round begins the client takes away what was to go in it with a turn of the fallen, and what is left of the one before
    /// (TH.b and TH.c): that of who has no turns, such as a doll or a bag, would stay for ever otherwise.
    /// </summary>
    private void AgeOfTheFallen()
    {
        Expire(each => !each.Clock.Present && each.Until <= Round);
        Expire(each => each.Until < Round);
        // The client counts these rounds too, and shows them over the body.
        foreach (Fighter body in _fighters.Where(each => !each.Alive && CanBeRaised(each) && each.RoundsDown is > 0).ToList())
            if (--body.RoundsDown == 0)
            {
                _outOfPlay.Add(body);
                Tell(new FighterDeath(Id, NextNumber(), body.Id));
                Raise(FightEvent.OutOfPlay, body, body);
            }
    }

    /// <summary>When something goes, as the client is told; what a state brings goes with it, unless it goes before (fdz.c).</summary>
    private static (long Clock, int Round, bool AtEnd)? EndOf(Lasting what) =>
        what.Until is { } round ? (what.Clock.Id, round, what.EndsWithTurn) : what.Source is { } state ? EndOf(state) : null;

    private EffectExecution Of(Lasting what) =>
        new(Id, NextNumber(), what.State is null ? what.Effect.Action : EffectAction.State, what.State is null ? what.Effect.Id : EffectExecution.NoRow, what.Caster.Id, what.Holder.Id, what.Value)
        {
            Stays = what.State is null && what.Zone is null, Ends = EndOf(what),
            Origin = what.Source is { State: { } state } source ? (EffectOrigin.State, EffectExecution.StateOf(state.Id, source.Level)) : what.From is { } left ? (EffectOrigin.Area, left.Uid)
                : what.Bonus != 0 ? (EffectOrigin.SpeedBonus, what.Bonus) : null,
            Boost = EffectAction.Boosts(what.Effect.Action) is null ? null : (Says(what.Effect, 1) ? what.Value : 0, Says(what.Effect, 2)),
            Detail = what.Detail, Uid = what.Uid, Ground = what.Zone is { } zone ? GroundOf(zone) : null, At = what.Zone?.Cell, State = what.State is { } own ? EffectExecution.StateOf(own.Id, what.Level) : null,
        };

    private EffectExecution Of(Fighter caster, Fighter target, SpellEffect effect, int value) =>
        new(Id, NextNumber(), effect.Action, effect.Id, caster.Id, target.Id, value) { SetOff = effect.Waits, Detail = Naming(effect, value) };

    /// <summary>A row of the client with no conditions, marks or anything to show, that stays for good: one without a row, or that does not stay, is not put on anybody (feg.Ty).</summary>
    private const int NothingThatLasts = 394705;

    /// <summary>
    /// Has the client draw the gauge of a breed again. It does so only as something that lasts is put on somebody or goes (bet and bmL.a), which for a Sram is before it is told how
    /// many weak points are left: the bar went on with the 105 of before beside a state of 5. Something that does nothing comes and goes at once; how to go about it is ours.
    /// </summary>
    internal void DrawAgain(Fighter target)
    {
        if (target.Who.Kind != ActorKind.Player)
            return;
        var nothing = new EffectExecution(Id, NextNumber(), EffectAction.Nothing, NothingThatLasts, target.Id, target.Id, 0) { Uid = NextNumber(), Stays = true };
        Tell(nothing);                                   // what waits for nothing is put on as it is carried out, not when it is announced (aUf and aVD)
        Tell(new EffectRemoval(nothing with { Number = NextNumber() }));
    }

    /// <summary>For the gain or the loss of any characteristic, which one and how much: without it the client changes nothing (fbl.f).</summary>
    private static IReadOnlyList<(int Field, long Value)> Naming(SpellEffect effect, int value) =>
        effect.Action is EffectAction.AnyGain or EffectAction.AnyLoss && StatChange.Of(effect) is { } change ? [(12, (int)change.Stat), (25, value)] : [];
}
