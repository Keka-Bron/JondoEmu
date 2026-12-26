using Jondo.Wakfu.Protocol.Wire;

namespace Jondo.Wakfu.Protocol.Messages;

/// <summary>How many monsters of each family and how many resources of each sort there are in the territory a player is in.</summary>
/// <param name="Territory">Its number.</param>
public sealed record Ecosystem(int Territory, IReadOnlyDictionary<int, int> Monsters, IReadOnlyDictionary<int, int> Resources) : IToClient
{
    public void Write(WireWriter writer)
    {
        writer.Int(Territory);
        foreach (byte[] list in new[] { Pack(Monsters), Pack(Resources) })
            writer.Int(list.Length).Raw(list);
    }

    private static byte[] Pack(IReadOnlyDictionary<int, int> counts)
    {
        WireWriter list = new WireWriter().Int(counts.Count);
        foreach (var (kind, count) in counts.OrderBy(each => each.Key))
            list.Int(kind).Int(count);
        return list.ToArray();
    }
}
