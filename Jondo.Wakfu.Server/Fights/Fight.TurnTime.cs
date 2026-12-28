using Jondo.Wakfu.Protocol.Messages;

namespace Jondo.Wakfu.Server.Fights;

/// <summary>
/// How long a turn is: the numbers are the client's own, by the names it has for them (fight.duration.turn…), and so is the
/// way they add up. The client counts down what it is told at the start of each turn, and says by itself what is kept.
/// </summary>
public sealed partial class Fight
{
    private static readonly TimeSpan FirstTurnMore = TimeSpan.FromSeconds(30), SpeedBonusMore = TimeSpan.FromSeconds(30),
        MorePerPoint = TimeSpan.FromSeconds(0.5), MostForPoints = TimeSpan.FromSeconds(30), MostBase = TimeSpan.FromSeconds(120);

    /// <summary>What each one did not use of its last turn.</summary>
    private readonly Dictionary<long, TimeSpan> _kept = [];

    /// <summary>What the current turn lasts for somebody who plays it.</summary>
    private TimeSpan _wholeTurn = TurnTime;

    /// <summary>
    /// The turn of somebody: what everybody has, what it kept of the one before and more in the first round, all of it up to
    /// a limit; and besides, half a second for each of its points and more time when it has a bonus to choose.
    /// </summary>
    private TimeSpan TimeOf(Fighter fighter)
    {
        if (IsGame)
            return GameTime;
        TimeSpan time = TurnTime;
        if (_kept.Remove(fighter.Id, out TimeSpan kept))
            time += kept;
        if (_round == 1)
            time += FirstTurnMore;
        if (time > MostBase)
            time = MostBase;
        if (_speed.GetValueOrDefault(fighter.Id).Chooses)
            time += SpeedBonusMore;
        if (fighter.Who.Kind is ActorKind.Player or ActorKind.Companion && fighter.Summoner is null)
        {
            TimeSpan points = MorePerPoint * Math.Max(0, fighter.ActionPoints + fighter.MovementPoints);
            time += points < MostForPoints ? points : MostForPoints;
        }
        return time;
    }

    /// <summary>What is left of a turn that its player ends goes to its next one.</summary>
    private void KeepTime(Fighter fighter)
    {
        if (!IsGame && PlayerOf(fighter) is not null && !Unattended(fighter) && TurnLeft() is { Ticks: > 0 } left)
            _kept[fighter.Id] = left;
    }
}
