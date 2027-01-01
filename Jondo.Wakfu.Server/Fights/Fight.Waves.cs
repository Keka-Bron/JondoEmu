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

    internal Data.Rift? RiftBattle { get; init; }

    /// <summary>What a wave adds to what the players get, as something they are in: the client shows it among what they have on.</summary>
    internal Func<int, FightSpell>? LootOfWave { get; init; }

    internal static int RiftGain(int wave, bool ultimate) => wave <= 1 ? 100 : 100 + (ultimate ? 18 : 8) * wave;
    internal int RewardPercent => RiftBattle is { } rift ? RiftGain(Wave, rift.Ultimate) : 100;

    public int Wave { get; private set; } = 1;

    /// <summary>How many of them have been beaten to the last.</summary>
    internal int WavesBeaten => Wave - (_fighters.Any(each => each is { Team: 1, Alive: true, Gone: false, Summoner: null }) ? 1 : 0);

    private bool ComesAnotherWave()
    {
        if (_phase != FightPhase.Going || NextWave is null && !DefendingMilo)
            return false;
        if (NextWave is not null)
            FinishArtifacts();
        List<Fighter> players = [.. _fighters.Where(fighter => fighter is { Alive: true, Team: 0, Summoner: null, Gone: false })], come = [];
        if (players.Count == 0)
            return false;
        IReadOnlyList<Challenger> attackers = NextWave is not null ? NextWave(Wave + 1)
            : [.. _fighters.Where(f => f.Team == 1 && f.Summoner is null && !f.Who.FromWave)
                .Select(f => f.Who with { Id = -(SummonIds | (uint)NextNumber()) })];
        foreach (Challenger who in attackers)
        {
            var arriving = new Fighter(who, 1, players[0].Cell);
            int Away(Cell cell) => players.Min(player => Arena.Distance(player.Cell, cell, who.Radius));
            List<Cell> free = [.. Arena.Nearest(players[0].Cell).Where(cell => !Arena.IsApart(cell) && HasRoom(arriving, cell))];
            if (free.Count == 0)
                break;
            Cell[] good = [.. free.Where(cell => Arena.SideOf(cell) == 1)];
            if (good.Length == 0)
                good = [.. free.Where(cell => Away(cell) is >= Nearest and <= Farthest)];
            Cell cell = good.Length > 0 ? good[Next(good.Length)] : free.MaxBy(Away);
            var fighter = new Fighter(who with { FromWave = true }, 1, cell) { Direction = Towards(cell, players.MinBy(player => Arena.Distance(player.Cell, cell))!.Cell) };
            _fighters.Add(fighter);
            come.Add(fighter);
            Tell(new ActorSpawn([fighter.Arrival(Arena.World)!]), outside: true);
            Tell(new FightJoin(Id, fighter.Id, NumberOf(fighter.Team), fighter.Sheet(Id, Arena.World).Pack(_fighters.Count - 1)), outside: true);
        }

        if (come.Count == 0)
            return false;
        Wave++;
        var active = come.Where(each => !each.Has(FightProperty.HasNoTurns)).ToList();
        if (active.Count > 0)
            Mix(active);
        if (NextWave is not null)
            Tell(new MonsterWave(Id, NextNumber(), Wave));
        Tell(new FightActionsEnd(Id));
        foreach (Fighter fighter in come)
            foreach (FightSpell passive in fighter.Who.Passives)
                if (fighter.Present)
                    new SpellRun(this, passive).Stand(fighter);
        if (NextWave is not null)
            foreach (var enemy in come.Where(f => f.Present))
                InheritArtifacts(enemy);
        Broadcast(FightEvent.Reinforcements);
        if (LootOfWave is { } loot)
            foreach (var player in _fighters.Where(f => f is { Team: 0, Summoner: null, Present: true }).ToArray())
                new SpellRun(this, loot(Wave)).Go(player, player.Cell);
        if (NextWave is not null)
            OfferArtifacts(Wave - 1);
        Tell(new FightActionsEnd(Id));                   // the client throws away what is still open when the turns are told anew
        Tell(new FightTimelineNow(Id, Now()));
        Log($"fight {Id}: wave {Wave} comes with {string.Join(", ", come.Select(fighter => $"{fighter.Who.Breed} level {fighter.Who.Level}"))}");
        return true;
    }

    /// <summary>The new ones play in between those who were there, from whoever has the turn on.</summary>
    private void Mix(IReadOnlyList<Fighter> come)
    {
        // The visible timeline omits knocked-out players, but a revival still needs their slot.
        bool Keep(Fighter fighter) => fighter.Present || (!fighter.Alive && CanBeRaised(fighter));
        if (_turn < 0 || _turn >= _order.Count)
        {
            _order = TurnOrder.Of(this, [.. _fighters.Where(Keep)]);
            _turn = -1;
            return;
        }
        Fighter now = _order[_turn];
        List<Fighter> before = [.. _order.Take(_turn).Where(Keep)], after = [.. _order.Skip(_turn + 1).Where(Keep)];
        List<Fighter> mixed = [.. before, now];
        var left = new Queue<Fighter>(come);
        mixed.Add(left.Dequeue());
        foreach (Fighter each in after)
        {
            mixed.Add(each);
            if (each.Present && left.Count > 0)
                mixed.Add(left.Dequeue());
        }

        mixed.AddRange(left);
        (_order, _turn) = (mixed, before.Count);
    }
}
