using Jondo.Wakfu.Protocol.Wire;

namespace Jondo.Wakfu.Protocol.Messages;

/// <summary>How a fight stands, for a player who comes back to it once it has been told who is in it.</summary>
/// <param name="SecondsLeft">What was left of the turn at <paramref name="At"/>.</param>
public sealed record FightReturn(int FightId, FightStage Stage, int SecondsLeft, DateTimeOffset At, SpeedGauge Speed) : FightNotice(FightId)
{
    /// <summary>Who has taken up whom, and the row of the effect that did it.</summary>
    public IReadOnlyList<(long Carrier, long Carried, int Effect)> Carried { get; init; } = [];

    public override void Write(WireWriter writer)
    {
        base.Write(writer);
        writer.Byte((int)Stage).Int(SecondsLeft).Long(At.ToUnixTimeMilliseconds()).Block(Speed.Pack()).Byte(Carried.Count);
        foreach (var (carrier, carried, effect) in Carried)
            writer.Long(carrier).Long(carried).Int(effect);
        writer.Block(new WireWriter().Short(0).Int(0).Int(0).ToArray()); // nothing waits for a turn; whose it is came with who is in it
        writer.Block(new WireWriter().Short(0).ToArray()); // nobody has changed sides or gone out of play
    }
}
