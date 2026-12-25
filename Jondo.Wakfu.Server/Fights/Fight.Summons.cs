using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Server.Data;

namespace Jondo.Wakfu.Server.Fights;

/// <summary>Those who come to a fight because somebody in it calls them.</summary>
public sealed partial class Fight
{
    /// <summary>Below zero, as all that the server plays, and far from the numbers of the monsters of the world.</summary>
    private const long SummonIds = 1L << 41;

    /// <summary>It plays after who called it, unless the effect says otherwise.</summary>
    internal Fighter? Summon(Fighter caster, SpellEffect effect, Challenger who, Cell cell, int team, int? facing)
    {
        if (StandingAt(cell) is not null)
            return null;
        int slot = _fighters.Count;
        var summon = new Fighter(who with { Id = -(SummonIds | (uint)NextNumber()), Place = who.Place with { X = cell.X, Y = cell.Y, Altitude = cell.Altitude } }, team, cell)
        {
            Summoner = caster, Direction = facing ?? caster.Direction,
        };
        _fighters.Add(summon);
        if (!summon.Has(FightProperty.HasNoTurns))
        {
            int after = _order.IndexOf(caster);
            _order.Insert(after + 1, summon);
            if (after < _turn)
                _turn++;
        }

        Tell(Of(caster, summon, effect, who.Breed) with
        {
            At = cell,
            Summon = new SummonSheet(summon.Id, who.Breed, who.Level, summon.MostHealth, summon.Direction, slot, team, caster.Id, who.Properties),
        });
        Moved(summon, null);
        return summon;
    }
}
