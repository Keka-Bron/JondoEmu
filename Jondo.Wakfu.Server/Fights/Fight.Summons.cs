using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Server.Data;

namespace Jondo.Wakfu.Server.Fights;

/// <summary>Those who come to a fight because somebody in it calls them.</summary>
public sealed partial class Fight
{
    /// <summary>Below zero, as all that the server plays, and far from the numbers of the monsters of the world.</summary>
    private const long SummonIds = 1L << 41;
    private readonly HashSet<int> _entering = [];

    /// <summary>It plays after who called it, unless the effect says otherwise.</summary>
    internal Fighter? Summon(Fighter caster, SpellEffect effect, Challenger who, Cell cell, int team, int? facing, int after = 1, SummonedAfter from = SummonedAfter.Caster, (int Place, float Main, float Other)? captive = null, Happening? arrival = null, DoubleSheet? copy = null)
    {
        if ((!HasRoom(new Fighter(who, team, cell), cell) && StandingAt(cell) != caster) || _entering.Contains(who.Breed))
            return null;
        int slot = _fighters.Count;
        var summon = new Fighter(who with { Id = -(SummonIds | (uint)NextNumber()), Place = who.Place with { X = cell.X, Y = cell.Y, Altitude = cell.Altitude } }, team, cell)
        {
            Summoner = caster, Direction = facing ?? caster.Direction, Captive = captive?.Place,
        };
        _fighters.Add(summon);
        if (!summon.Has(FightProperty.HasNoTurns))
        {
            // Its place is told, and each client works it out like this: among those there are, going round.
            List<Fighter> all = [.. _order.Where(each => each.Present)];
            int start = from switch { SummonedAfter.Current when Current is { } now => all.IndexOf(now), SummonedAfter.Caster => all.IndexOf(caster), _ => 0 };
            int place = ((start + after) % (all.Count + 1) + all.Count + 1) % (all.Count + 1);
            int at = place == 0 ? 0 : _order.IndexOf(all[place - 1]) + 1;
            _order.Insert(at, summon);
            if (at <= _turn)
                _turn++;
        }

        summon.Called = new SummonSheet(summon.Id, who.Breed, who.Level, summon.MostHealth, summon.Direction, slot, NumberOf(team), caster.Id, who.Properties)
        {
            Name = who.Name, TurnsAfter = after, From = from, Captive = captive, Copy = copy,
        };
        Tell(Of(caster, summon, effect, who.Breed) with { At = cell, Summon = summon.Called });
        // A newly called creature has the same passive deck as one placed
        // before combat. Avoid a recursive chain of entry summons.
        _entering.Add(who.Breed);
        try
        {
            foreach (FightSpell passive in who.Passives)
                if (summon.Present)
                    new SpellRun(this, passive).Stand(summon);
            if (summon.Present)
                Moved(summon, null);
            // Summoning acts on a cell, so there is no OnTarget to notify listeners.
            if (summon.Present)
            {
                arrival ??= new Happening(FightEvent.Of(effect, false, false), caster, summon)
                    { Effect = effect, Spell = Casting, Critical = effect.Critical };
                arrival.Target = summon;
                arrival.Value = who.Breed;
                Raise(arrival, Moment.AfterDoing);
                Raise(arrival, Moment.AfterAll);
            }
        }
        finally
        {
            _entering.Remove(who.Breed);
        }
        return summon;
    }
}
