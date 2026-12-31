using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Server.Data;

namespace Jondo.Wakfu.Server.Fights;

/// <summary>What stays on the ground of a fight and acts on whoever starts or ends a turn there, comes in or goes out.</summary>
public sealed partial class Fight
{
    /// <summary>
    /// What makes areas act, by the client's numbers. It never raises 10007, which only two rows ask for: that it is to begin a turn there is ours, for one of
    /// them is the Quicksand of the Tofus, which also acts so as players of the game tell, and does not ask for 10000 as all the others that do.
    /// </summary>
    private static class GroundEvent
    {
        public const int TurnStart = 10000, ComesIn = 10001, GoesOut = 10002, IsPutUnder = 10006, BeginsIn = 10007, StopsIn = 10008, IsCleared = 10011, IsBroken = 10014, TurnEnd = 10016;
    }

    private readonly List<Zone> _zones = [];
    private readonly HashSet<(Zone, Fighter)> _activating = [];

    internal IReadOnlyList<Zone> Zones => _zones;

    // Objects can carry states and listen to events without being timeline participants.
    private IEnumerable<Fighter> Holders => _fighters.Concat(_zones.Concat(_leaving).Select(zone => zone.Body));

    /// <summary>What has just gone from the ground, while those that wait for it hear of it.</summary>
    private readonly List<Zone> _leaving = [];

    internal Zone? ZoneOf(Fighter body) => _zones.Find(zone => zone.Body == body) ?? _leaving.Find(zone => zone.Body == body);

    /// <summary>Leaves something on the ground for as long as the effect says; with no turns, until it is taken away.</summary>
    internal Zone Leave(SpellRun run, SpellEffect effect, GroundArea row, Fighter caster, Cell cell, int level, int turns, int? facing, Lasting? state,
        Fighter? carrier = null, Fighter? owner = null)
    {
        const int gone = 0;
        owner ??= caster;
        // What somebody else gets on the ground from a death outlives the states of the dead, which go at once: the globes of the rifts.
        if (state is { Holder: var dead } && dead != caster && IsFalling(dead))
            state = null;
        var zone = new Zone(ZoneIds | (uint)NextNumber(), row, cell, owner, level, facing ?? owner.Direction, run) { Carrier = carrier, Faces = facing };
        _zones.Add(zone);
        if (turns != gone)
            Stay(new Lasting(NextNumber(), effect, caster, carrier ?? caster, turns)
            {
                Value = row.Id, Zone = zone, Source = state, EndsWithTurn = effect.EndsWithTurn, Level = level,
            });
        else
            Tell(Of(caster, carrier ?? caster, effect, row.Id) with { Ground = GroundOf(zone), At = cell });
        Raise(FightEvent.PutDown, owner, zone.Body);
        foreach (Fighter fighter in _fighters.Where(each => each.Alive && zone.Touches(each)).ToList())
            Act(zone, fighter, GroundEvent.IsPutUnder);
        if (zone.IsMicrobot && _zones.Contains(zone))
            LayRails(zone);
        return zone;
    }

    /// <summary>Far from the numbers of anybody else in the fight.</summary>
    private const long ZoneIds = 1L << 40;

    /// <summary>What the edge of the fight does to whoever comes to it, stops in it or begins its turn there; null when it does nothing.</summary>
    internal FightSpell? Border { get; init; }

    private int BorderArea => Border?.Id is { } area ? (int)area : FightCreation.NoBorder;

    /// <summary>The client makes it out of the number that comes with the fight, so nobody is told of it.</summary>
    internal void DrawEdge()
    {
        if (Border?.AreaOf(BorderArea) is not { } row)
            return;
        const int nobody = -1;
        long uid = FightCreation.BorderOf(Id);
        Cell corner = Arena.Corner;
        var itself = new Fighter(new Challenger(uid, ActorKind.Ground, 0, 0, new World.Place(Arena.World, corner.X, corner.Y, corner.Altitude)) { Health = 1 }, nobody, corner);
        _zones.Add(new Zone(uid, row, corner, itself, 0, 0, new SpellRun(this, Border), Arena.EdgeCells));
    }

    /// <summary>The cells of what grows where it is fought in the open, and is in the way; it can be cut or sown from outside in the middle of the fight.</summary>
    internal Func<IReadOnlySet<(int X, int Y)>>? Growing
    {
        get;
        init
        {
            field = value;
            if (value is not null && Arena.Outdoor)
                Arena.KnowTrees(value());
        }
    }

    /// <summary>Has the ground as what grows has left it.</summary>
    private void LookAtTrees()
    {
        if (Growing is not null && Arena.Outdoor)
            Arena.Regrow(Growing(), cell => _fighters.Exists(each => each.Alive && !each.Gone && each.Covers(cell)));
    }

    /// <summary>What lies on the ground before anybody does anything, and where; the monsters' own.</summary>
    internal IReadOnlyList<(FightSpell Area, int X, int Y)> Laid { get; init; } = [];

    internal void LayWhatWasThere()
    {
        foreach (var (spell, x, y) in Laid)
            if (spell.AreaOf((int)spell.Id) is { } row && _fighters.Find(each => NumberOf(each.Team) == 0) is { } owner
                && Arena.All.Where(each => (each.X, each.Y) == (x, y)).ToList() is [var cell, ..])
                Leave(new SpellRun(this, spell), Puzzle.Marking, row, owner, cell, 1, 0, null, null);
    }

    private static GroundLeft GroundOf(Zone zone) => new(zone.Uid, zone.Level) { Facing = zone.Faces ?? GroundLeft.AsItsCaster };

    /// <summary>Takes something away from the ground, and from those it was acting on.</summary>
    internal void Clear(Zone zone, bool told = false)
    {
        if (zone.IsEdge || !_zones.Remove(zone))
            return;
        if (!Over)
        {
            _leaving.Add(zone);
            Raise(FightEvent.Cleared, zone.Caster, zone.Body);
            _leaving.Remove(zone);
        }
        zone.Body.Gone = true;
        foreach (var attached in zone.Body.Lasting.ToList())
            TakeAway(attached);
        // What it has given stays when it goes, unless its row says otherwise (Qx.a and Qv.a of the client); an aura is only itself.
        if (zone.Carrier is not null || zone.Row.Kind == "AURA" || zone.Row.UndoneBy.Contains(GroundEvent.IsCleared))
            foreach (Fighter fighter in Holders.ToList())
                Undo(zone, fighter);
        if (Holders.SelectMany(each => each.Lasting).FirstOrDefault(each => each.Zone == zone) is { } holds)
            TakeAway(holds);
        else if (!told)
            Tell(new GroundCleared(Id, NextNumber(), zone.Uid));
        if (zone.IsMicrobot)
            LayRails(zone);
    }

    /// <summary>
    /// A wall or a thing with a body has no health left: it does what its row has for that, around itself and on who has broken it, and goes. The cask of the Bworks says
    /// "destroy to force the Bwork to drink", and waits for 10011; the barricades and the fragile graves wait for 10014, and what ends by either names both.
    /// </summary>
    private void Break(Zone zone, Fighter by)
    {
        if (!_zones.Contains(zone))
            return;
        zone.Body.SetHealth(1, false);                   // it is there until it has done it
        if ((zone.Row.SetOffBy.Contains(GroundEvent.IsCleared) || zone.Row.SetOffBy.Contains(GroundEvent.IsBroken)) && MaySetOff && _activating.Add((zone, by)))
            try
            {
                _setOff++;
                zone.Run.Act(zone, by, zone.Cell);
            }
            finally
            {
                _activating.Remove((zone, by));
            }

        if (!_zones.Contains(zone))
            return;
        Raise(FightEvent.Broken, by, zone.Body);
        Clear(zone);
    }

    /// <summary>
    /// An effect done to something on the ground sets it off as whoever walks on it would, when its row names one of the events of
    /// that effect; it acts on whoever does the effect (Qv.a of the client). A bomb goes off so, and so does the light of the
    /// current hour give its Xelor anew what depends on its Punctuality.
    /// </summary>
    internal void Reaches(Happening what)
    {
        if (what is { Target.Who.Kind: ActorKind.Ground, Caster: { } caster } && _zones.Find(zone => zone.Body == what.Target) is { } zone && zone.Row.SetOffBy.Any(what.Ids.Contains))
            Act(zone, caster, [.. what.Ids]);
    }

    private void Act(Zone zone, Fighter fighter, params ReadOnlySpan<int> events) =>
        ResolveGround(zone, fighter, events, alreadyTriggered: false);

    private void ResolveGround(Zone zone, Fighter fighter, ReadOnlySpan<int> events, bool alreadyTriggered)
    {
        if (Over || !fighter.Alive || fighter.Gone || zone.Body.Gone || !_zones.Contains(zone) || (zone.SparesAllies && fighter.Team == zone.Caster.Team))
            return;
        if (_citron != null && zone.Row.Id is Pacgelax.Point or Pacgelax.Bonus)
        {
            if (fighter == _fighters[0] && events.Contains(GroundEvent.ComesIn))
                TakeOrb(fighter, zone);
            return;
        }
        if (_puzzle is { Kitchen: > 0 } && fighter.Team == 0 && zone.Row.Id is 768 or 772)
            return;
        bool due = false, undo = false, end = false;
        foreach (int id in events)
        {
            due |= !alreadyTriggered && zone.Row.SetOffBy.Contains(id);
            undo |= zone.Row.UndoneBy.Contains(id);
            end |= zone.Row.EndedBy.Contains(id);
        }
        if (!due && !undo && !end || !_activating.Add((zone, fighter)))
            return;
        try
        {
            if (undo || due && !IsStillMarked(zone, fighter))
                Undo(zone, fighter);
            if (due && !zone.Body.Gone && (zone.Row.Times <= 0 || zone.Times > 0) && MaySetOff)
            {
                _setOff++;
                // Reserve the charge before a move or swap can activate the same trap again.
                if (zone.Times > 0 && --zone.Times == 0)
                    end = true;
                zone.Run.Act(zone, fighter);
            }
            if (end)
                Clear(zone);
        }
        finally
        {
            _activating.Remove((zone, fighter));
        }
    }

    /// <summary>
    /// Whether somebody still has the mark that an area leaves for it not to be set off again, which its own effects ask about: twice in a turn it does
    /// nothing. To act does not take away what it did before (Qv.a of the client); only to go out of it does.
    /// </summary>
    private static bool IsStillMarked(Zone zone, Fighter fighter) =>
        fighter.Lasting.Exists(each => each.From == zone && zone.Run.IsAskedAbout(zone, each.Effect.Id));

    private void Undo(Zone zone, Fighter fighter)
    {
        foreach (Lasting each in fighter.Lasting.Where(each => each.From == zone).ToList())
            TakeAway(each);
    }

    /// <summary>Somebody is no longer where it was.</summary>
    private void Moved(Fighter fighter, Cell? before, bool stops = true)
    {
        TellLetGo();
        if (fighter.Cell == before)
            return;
        FollowBall(fighter);
        if (fighter.Carries is { } load)
        {
            Cell from = load.Cell;
            load.Cell = fighter.Cell;
            Moved(load, from, stops);
        }

        var arrived = fighter.Cell;
        foreach (Zone zone in _zones.Where(each => each.Carrier == fighter).ToList())
        {
            zone.Body.Cell = fighter.Cell;
            foreach (Fighter other in _fighters.Where(each => each.Alive && each != fighter).ToList())
            {
                if (fighter.Cell != arrived || !fighter.Alive || zone.Body.Gone)
                    break;
                Reach(zone, other, before is { } left && zone.TouchesFrom(left, other), stays: true);
            }
        }

        foreach (Zone zone in _zones.ToList())
        {
            if (fighter.Cell != arrived || !fighter.Alive || fighter.Gone)
                break;
            if (zone.Carrier != fighter)
                Reach(zone, fighter, before is { } left && zone.Touches(fighter, left), stays: false, stops);
        }
    }

    private bool CrossesGround(Fighter moving, Cell from, Cell to) => _zones.Exists(zone =>
    {
        if (_offers.ContainsKey(zone))
            return moving.Team == 0 && moving.Summoner == null && zone.Cell == to;
        bool Listens(int id) => zone.Row.SetOffBy.Contains(id) || zone.Row.UndoneBy.Contains(id) || zone.Row.EndedBy.Contains(id);
        if (zone.Carrier == moving || zone.Carrier is not null && zone.Carrier == moving.Carries)
            return _fighters.Any(other => other != moving && other.Alive && !other.Gone
                && zone.TouchesFrom(from, other) != zone.TouchesFrom(to, other));
        // Even an exit-only trap must see the traveller entering its footprint.
        return zone.Touches(moving, to) ? (Listens(GroundEvent.ComesIn) || Listens(GroundEvent.GoesOut)) && !zone.Touches(moving, from)
                              : Listens(GroundEvent.GoesOut) && zone.Touches(moving, from);
    });

    /// <summary>One of the two has moved, and what was in is out, or the other way round.</summary>
    /// <param name="stays">Whether it is the ground that moves, and not who is on it.</param>
    private void Reach(Zone zone, Fighter fighter, bool wasIn, bool stays, bool stops = true)
    {
        if (_offers.ContainsKey(zone))
        {
            if (!wasIn && fighter.Team == 0 && fighter.Summoner == null && zone.Cell == fighter.Cell)
                PickArtifact(zone);
            return;
        }
        if (!zone.Touches(fighter))
        {
            if (wasIn)
                Act(zone, fighter, GroundEvent.GoesOut);
        }
        else if (!wasIn && !stops)
            Act(zone, fighter, GroundEvent.ComesIn);
        else if (!wasIn)
            Act(zone, fighter, GroundEvent.ComesIn, GroundEvent.StopsIn);
        else if (!stays && stops)
            Act(zone, fighter, GroundEvent.StopsIn);
    }

    // Entry effects have already fired. Only the stop remains if they
    // prevented the traveller from continuing on the requested path.
    private void StoppedAtCrossing(Fighter fighter, Cell before)
    {
        Cell at = fighter.Cell;
        foreach (Zone zone in _zones.Where(each => each.Carrier != fighter && each.Touches(fighter, at)).ToList())
        {
            if (fighter.Cell != at || !fighter.Present)
                break;
            bool entered = !zone.Touches(fighter, before) && zone.Row.SetOffBy.Contains(GroundEvent.ComesIn);
            ResolveGround(zone, fighter, [GroundEvent.StopsIn], entered);
        }
    }

    internal void OnTurnGround(Fighter fighter, bool starting)
    {
        foreach (Zone zone in _zones.Where(each => each.Touches(fighter)).ToList())
            if (zone.Touches(fighter))
                Act(zone, fighter, starting ? [GroundEvent.TurnStart, GroundEvent.BeginsIn] : [GroundEvent.TurnEnd]);
    }
}
