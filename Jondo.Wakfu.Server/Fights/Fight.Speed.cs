using Jondo.Wakfu.Protocol.Messages;

namespace Jondo.Wakfu.Server.Fights;

/// <summary>The gauge that fills turn by turn, faster for who plays fast, and gives a bonus to choose each time it is full.</summary>
public sealed partial class Fight
{
    /// <summary>The game says that a turn shorter than this fills it faster.</summary>
    private static readonly TimeSpan FastTurn = TimeSpan.FromSeconds(10);

    /// <summary>Ours: how much faster.</summary>
    private const int PointsOfTurn = 1, PointsOfFastTurn = 2;

    private readonly Dictionary<long, (int Points, bool Chooses)> _speed = [];
    private readonly Dictionary<int, List<int>> _bonusesLeft = [];
    private long _turnBegan;

    /// <summary>The bonus that is being carried out, while it is: the client lists by it what the bonus puts on, with its picture (type 21 of feg.G).</summary>
    private int _takenBonus;

    /// <summary>The bonuses the players choose from, and each one as something that is cast at a level.</summary>
    public IReadOnlyList<int> Bonuses { get; init; } = [];
    public Func<int, int, FightSpell?> BonusOf { get; init; } = (_, _) => null;

    /// <summary>Those a side has not chosen; once all have been, there are all of them again.</summary>
    private List<int> BonusesLeft(int team)
    {
        if (!_bonusesLeft.TryGetValue(team, out List<int>? left) || left.Count == 0)
            _bonusesLeft[team] = left = [.. Bonuses];
        return left;
    }

    /// <summary>The end of a turn, with what it does to the gauge; a bonus that was not chosen in it is lost.</summary>
    private FighterTurnEnd TurnEndOf(Fighter fighter)
    {
        var end = new FighterTurnEnd(Id, NextNumber(), fighter.Id);
        if (_skippingTurn || IsGame || Bonuses.Count == 0 || fighter.Who is not { Kind: ActorKind.Player, Client: { } player } || _absent.ContainsKey(player))
            return end;
        TimeSpan taken = _clock.GetElapsedTime(_turnBegan);
        int before = _speed.GetValueOrDefault(fighter.Id).Points, points = taken < FastTurn ? PointsOfFastTurn : PointsOfTurn;
        _speed[fighter.Id] = (before + points, (before + points) / SpeedGauge.Full > before / SpeedGauge.Full);
        return end with { Points = points, Seconds = (int)taken.TotalSeconds };
    }

    /// <summary>
    /// The client opens the same window for a fighter that is not its own, with nothing to press and no sound (dfU.a), and once the choice is
    /// told lights up the one taken and slides the window away, for which it holds the fight a second and a half (aVv.cbc). So all are told.
    /// </summary>
    private void OfferBonus(Fighter fighter)
    {
        if (_speed.GetValueOrDefault(fighter.Id).Chooses)
            Tell(new SpeedBonusOffer(Id, fighter.Id, (long)_turnTime.TotalMilliseconds));
    }

    /// <param name="bonus">The one it takes, or <see cref="SpeedBonusTaken.None"/>.</param>
    public Task TakeBonusAsync(WakfuConnection client, long who, int bonus) => DoAsync(() =>
    {
        if (Mine(client) is not { } fighter || fighter.Id != who || !_speed.TryGetValue(who, out var gauge) || !gauge.Chooses)
            return;
        FightSpell? taken = bonus != SpeedBonusTaken.None && BonusesLeft(fighter.Team).Contains(bonus) ? BonusOf(bonus, fighter.Who.Level) : null;
        if (taken is null && bonus != SpeedBonusTaken.None)
            return;
        _speed[who] = gauge with { Chooses = false };
        Tell(new SpeedBonusTaken(Id, bonus, who));
        if (taken is null)
            return;
        BonusesLeft(fighter.Team).Remove(bonus);
        _setOff = 0;
        CarryOut(fighter, bonus, taken);
        Tell(new FightActionsEnd(Id));
        if (!Finish() && Current is { Alive: false })
            EndTurn();
    });

    /// <summary>Somebody gets what a bonus gives.</summary>
    internal void CarryOut(Fighter fighter, int bonus, FightSpell gives)
    {
        _takenBonus = bonus;
        HashSet<Lasting> before = [.. fighter.Lasting];
        try
        {
            new SpellRun(this, gives).Go(fighter, fighter.Cell);
        }
        finally
        {
            _takenBonus = 0;
        }

        // One of them only waits, for the end of the turn to stabilize: the sheet lists a bonus by what is active of it.
        RevealOne([.. fighter.Lasting.Where(each => each.Bonus == bonus && !before.Contains(each))]);
    }

    private SpeedGauge Speed()
    {
        int[] teams = [.. _fighters.Where(fighter => fighter.Who.IsPlayer).Select(fighter => fighter.Team).Distinct()];
        return new SpeedGauge
        {
            Points = [.. _speed.Select(each => (each.Key, each.Value.Points, each.Value.Chooses))],
            All = [.. teams.Select(team => (NumberOf(team), Bonuses))],
            Left = [.. teams.Select(team => (NumberOf(team), (IReadOnlyList<int>)BonusesLeft(team)))],
        };
    }
}
