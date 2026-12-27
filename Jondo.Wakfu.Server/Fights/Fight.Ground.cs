using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Server.Data;

namespace Jondo.Wakfu.Server.Fights;

/// <summary>What stays on the ground of a fight and acts on whoever starts a turn there, comes in or goes out.</summary>
public sealed partial class Fight
{
    /// <summary>What makes areas act, by the client's numbers.</summary>
    private static class GroundEvent
    {
        public const int TurnStart = 10000, ComesIn = 10001, GoesOut = 10002, IsPutUnder = 10006, StopsIn = 10008;
    }

    private readonly List<Zone> _zones = [];

    internal IReadOnlyList<Zone> Zones => _zones;

    // Objects can carry states and listen to events without being timeline participants.
    private IEnumerable<Fighter> Holders => _fighters.Concat(_zones.Select(zone => zone.Body));

    /// <summary>Leaves something on the ground for as long as the effect says; with no turns, until it is taken away.</summary>
    internal Zone Leave(SpellRun run, SpellEffect effect, GroundArea row, Fighter caster, Cell cell, int level, int turns, int? facing, Lasting? state,
        Fighter? carrier = null)
    {
        const int gone = 0;
        var zone = new Zone(ZoneIds | (uint)NextNumber(), row, cell, caster, level, facing ?? caster.Direction, run) { Carrier = carrier };
        _zones.Add(zone);
        if (turns != gone)
            Stay(new Lasting(NextNumber(), effect, caster, carrier ?? caster, turns)
            {
                Value = row.Id, Zone = zone, Source = state, EndsWithTurn = effect.EndsWithTurn, Level = level,
            });
        else
            Tell(Of(caster, carrier ?? caster, effect, row.Id) with { Ground = GroundOf(zone), At = cell });
        foreach (Fighter fighter in _fighters.Where(each => each.Alive && zone.Covers(each.Cell)).ToList())
            Act(zone, fighter, GroundEvent.IsPutUnder);
        return zone;
    }

    /// <summary>Far from the numbers of anybody else in the fight.</summary>
    private const long ZoneIds = 1L << 40;

    private static GroundLeft GroundOf(Zone zone) => new(zone.Uid, zone.Level);

    /// <summary>Takes something away from the ground, and from those it was acting on.</summary>
    internal void Clear(Zone zone, bool told = false)
    {
        if (!_zones.Remove(zone))
            return;
        zone.Body.Gone = true;
        foreach (var attached in zone.Body.Lasting.ToList())
            TakeAway(attached);
        foreach (Fighter fighter in Holders.ToList())
            Undo(zone, fighter);
        if (Holders.SelectMany(each => each.Lasting).FirstOrDefault(each => each.Zone == zone) is { } holds)
            TakeAway(holds);
        else if (!told)
            Tell(new GroundCleared(Id, NextNumber(), zone.Uid));
    }

    private void Act(Zone zone, Fighter fighter, params ReadOnlySpan<int> events)
    {
        bool due = false;
        foreach (int id in events)
            due |= zone.Row.SetOffBy.Contains(id);
        if (!due || Over || !fighter.Alive || !_zones.Contains(zone) || _setOff++ >= MostSetOff)
            return;
        Undo(zone, fighter);                             // it does not pile up on the same one
        zone.Run.Act(zone, fighter);
        if (zone.Times > 0 && --zone.Times == 0)
            Clear(zone);
    }

    private void Undo(Zone zone, Fighter fighter)
    {
        foreach (Lasting each in fighter.Lasting.Where(each => each.From == zone).ToList())
            TakeAway(each);
    }

    /// <summary>Somebody is no longer where it was.</summary>
    private void Moved(Fighter fighter, Cell? before, bool stops = true)
    {
        if (fighter.Cell == before)
            return;
        if (fighter.Carries is { } load)
        {
            Cell from = load.Cell;
            load.Cell = fighter.Cell;
            Moved(load, from, stops);
        }

        foreach (Zone zone in _zones.Where(each => each.Carrier == fighter).ToList())
        {
            zone.Body.Cell = fighter.Cell;
            foreach (Fighter other in _fighters.Where(each => each.Alive && each != fighter).ToList())
                Reach(zone, other, before is { } left && zone.CoversFrom(left, other.Cell), stays: true);
        }

        foreach (Zone zone in _zones.ToList())
            if (zone.Carrier != fighter)
                Reach(zone, fighter, before is { } left && zone.Covers(left), stays: false, stops);
    }

    private bool CrossesGround(Cell from, Cell to) => _zones.Exists(zone =>
        zone.Covers(to) ? zone.Row.SetOffBy.Contains(GroundEvent.ComesIn) && !zone.Covers(from)
                        : zone.Row.UndoneBy.Contains(GroundEvent.GoesOut) && zone.Covers(from));

    /// <summary>One of the two has moved, and what was in is out, or the other way round.</summary>
    /// <param name="stays">Whether it is the ground that moves, and not who is on it.</param>
    private void Reach(Zone zone, Fighter fighter, bool wasIn, bool stays, bool stops = true)
    {
        if (!zone.Covers(fighter.Cell))
        {
            if (wasIn && zone.Row.UndoneBy.Contains(GroundEvent.GoesOut))
                Undo(zone, fighter);
        }
        else if (!wasIn && !stops)
            Act(zone, fighter, GroundEvent.ComesIn);
        else if (!wasIn)
            Act(zone, fighter, GroundEvent.ComesIn, GroundEvent.StopsIn);
        else if (!stays && stops)
            Act(zone, fighter, GroundEvent.StopsIn);
    }

    private void StandsAtTurnStart(Fighter fighter)
    {
        foreach (Zone zone in _zones.Where(each => each.Covers(fighter.Cell)).ToList())
            Act(zone, fighter, GroundEvent.TurnStart);
    }
}
