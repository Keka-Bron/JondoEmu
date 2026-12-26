using Jondo.Wakfu.Protocol.Messages;

namespace Jondo.Wakfu.Server.Fights;

/// <summary>The fights of the rifts: as soon as all the monsters are beaten, others come.</summary>
public sealed partial class Fight
{
    /// <summary>How long the players have to stand, by the rules on the walls of the rifts.</summary>
    public const int RiftRounds = 40;

    /// <summary>Ours: how near the players the new ones come, and how far at the most.</summary>
    private const int Nearest = 3, Farthest = 8;

    /// <summary>Who comes in each wave, the first one being 1; null in every other fight.</summary>
    public Func<int, IReadOnlyList<Challenger>>? NextWave { get; init; }

    public int Wave { get; private set; } = 1;

    private bool ComesAnotherWave()
    {
        if (NextWave is null || _phase != FightPhase.Going)
            return false;
        List<Fighter> players = [.. _fighters.Where(fighter => fighter is { Alive: true, Team: 0 })], come = [];
        foreach (Challenger who in NextWave(Wave + 1))
        {
            int Away(Cell cell) => players.Min(player => Arena.Distance(player.Cell, cell));
            List<Cell> free = [.. Arena.Nearest(players[0].Cell).Where(IsFree)];
            if (free.Count == 0)
                break;
            Cell[] good = [.. free.Where(cell => Away(cell) is >= Nearest and <= Farthest)];
            Cell cell = good.Length > 0 ? good[Random.Shared.Next(good.Length)] : free.MaxBy(Away);
            var fighter = new Fighter(who, 1, cell) { Direction = Towards(cell, players.MinBy(player => Arena.Distance(player.Cell, cell))!.Cell) };
            _fighters.Add(fighter);
            come.Add(fighter);
            Tell(new ActorSpawn([fighter.Arrival(Arena.World)!]), outside: true);
            Tell(new FightJoin(Id, fighter.Id, fighter.Team, fighter.Sheet(Id, Arena.World).Pack(_fighters.Count - 1)), outside: true);
        }

        if (come.Count == 0)
            return false;
        Wave++;
        Mix(come);
        Tell(new MonsterWave(Id, NextNumber(), Wave));
        Tell(new FightActionsEnd(Id));
        foreach (Fighter fighter in come)
            foreach (FightSpell passive in fighter.Who.Passives)
                new SpellRun(this, passive).Stand(fighter);
        Tell(new FightTimelineNow(Id, Timeline(_order.Where(fighter => fighter.Alive).ToList().IndexOf(_order[_turn]))));
        Log($"fight {Id}: wave {Wave} comes with {string.Join(", ", come.Select(fighter => $"{fighter.Who.Breed} level {fighter.Who.Level}"))}");
        return true;
    }

    /// <summary>The new ones play in between those who were there, from whoever has the turn on.</summary>
    private void Mix(IReadOnlyList<Fighter> come)
    {
        Fighter now = _order[_turn];
        List<Fighter> before = [.. _order.Take(_turn).Where(fighter => fighter.Alive)], after = [.. _order.Skip(_turn + 1).Where(fighter => fighter.Alive)];
        List<Fighter> mixed = [.. before, now];
        var left = new Queue<Fighter>(come);
        mixed.Add(left.Dequeue());
        foreach (Fighter each in after)
        {
            mixed.Add(each);
            if (left.Count > 0)
                mixed.Add(left.Dequeue());
        }

        mixed.AddRange(left);
        (_order, _turn) = (mixed, before.Count);
    }
}
