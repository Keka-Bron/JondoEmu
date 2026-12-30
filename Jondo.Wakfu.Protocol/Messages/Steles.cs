using Jondo.Wakfu.Protocol.Wire;

namespace Jondo.Wakfu.Protocol.Messages;

/// <summary>Something a stele gives; <paramref name="Enabled"/> when it will.</summary>
public readonly record struct SteleRewardSheet(int Id, int Item, int Quantity, bool Enabled);

/// <param name="Always">Those of the column of the fixed ones.</param>
/// <param name="Choose">Those of the other column, the only ones that its client lets one click.</param>
public sealed record SteleTierSheet(int Id, int Weight, IReadOnlyList<SteleRewardSheet> Always, IReadOnlyList<SteleRewardSheet> Choose);

/// <summary>What a stele can do, for the window about it.</summary>
/// <param name="Trials">Those that are on.</param>
public sealed record SteleSheet(int Id, IReadOnlyList<SteleTierSheet> Tiers, IReadOnlyList<int> Trials, bool Active) : IToClient
{
    public void Write(WireWriter writer)
    {
        ProtoWriter all = new ProtoWriter().Number(1, Id);
        foreach (SteleTierSheet tier in Tiers)
        {
            ProtoWriter one = new ProtoWriter().Number(1, tier.Id);
            foreach (SteleRewardSheet reward in tier.Always)
                one.Message(2, Reward(reward));
            foreach (SteleRewardSheet reward in tier.Choose)
                one.Message(3, Reward(reward));
            all.Message(2, one.Number(4, tier.Weight));
        }

        foreach (int trial in Trials)
            all.Number(3, trial);
        writer.Raw(all.Flag(4, Active).ToArray());
    }

    private static ProtoWriter Reward(SteleRewardSheet reward) =>
        new ProtoWriter().Number(1, reward.Id).Number(2, reward.Item).Number(3, reward.Quantity).Flag(4, reward.Enabled);
}

/// <summary>The player wakes a stele with some of its trials, and picks some of its winnings.</summary>
public sealed record SteleRequest(long SteleId, IReadOnlyList<int> Trials, IReadOnlyList<int> Rewards)
{
    public static SteleRequest Read(WireReader body) => new(body.Long(), Ids(body), Ids(body));

    private static int[] Ids(WireReader body)
    {
        var ids = new int[body.Short()];
        for (int at = 0; at < ids.Length; at++)
            ids[at] = body.Int();
        return ids;
    }
}
