using Jondo.Wakfu.Protocol.Wire;

namespace Jondo.Wakfu.Protocol.Messages;

/// <summary>What the fighters have gathered by playing fast, and the bonuses each side can choose from.</summary>
public sealed record SpeedGauge
{
    /// <summary>The points that fill the gauge once.</summary>
    public const int Full = 3;

    /// <summary>The points of each fighter, and whether it has a bonus to choose.</summary>
    public IReadOnlyList<(long FighterId, int Points, bool Chooses)> Points { get; init; } = [];

    /// <summary>By side, all the bonuses there are, and those not chosen yet.</summary>
    public IReadOnlyList<(int Team, IReadOnlyList<int> Bonuses)> All { get; init; } = [];
    public IReadOnlyList<(int Team, IReadOnlyList<int> Bonuses)> Left { get; init; } = [];

    public byte[] Pack()
    {
        var writer = new WireWriter().Int(Full).Byte(Points.Count);
        foreach (var (id, points, chooses) in Points)
            writer.Long(id).Int(points).Bool(chooses);
        foreach (var sides in new[] { All, Left })
        {
            writer.Byte(sides.Count);
            foreach (var (team, bonuses) in sides)
            {
                writer.Int(team).Byte(bonuses.Count);
                foreach (int bonus in bonuses)
                    writer.Int(bonus);
            }
        }

        return writer.ToArray();
    }
}

/// <summary>A fighter has filled its gauge: its player chooses a bonus while there is time.</summary>
public sealed record SpeedBonusOffer(int FightId, long FighterId, long Milliseconds) : FightNotice(FightId)
{
    public override void Write(WireWriter writer)
    {
        base.Write(writer);
        writer.Long(FighterId).Long(Milliseconds);
    }
}

/// <summary>The bonus a fighter has taken.</summary>
public sealed record SpeedBonusTaken(int FightId, int Bonus, long FighterId) : FightNotice(FightId)
{
    public const int None = -1;

    public override void Write(WireWriter writer)
    {
        base.Write(writer);
        writer.Int(Bonus).Long(FighterId);
    }
}
