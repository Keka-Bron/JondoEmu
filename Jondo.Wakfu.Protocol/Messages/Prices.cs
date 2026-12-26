using System.IO.Compression;
using Jondo.Wakfu.Protocol.Wire;

namespace Jondo.Wakfu.Protocol.Messages;

/// <summary>What things go for in the markets, each by how many sockets it has.</summary>
public sealed record AveragePrices(IReadOnlyDictionary<int, IReadOnlyDictionary<int, long>> Items) : IToClient
{
    public const int MostSockets = 4;

    public void Write(WireWriter writer)
    {
        var plain = new WireWriter();
        foreach (var (item, prices) in Items)
        {
            plain.Int(item).Byte(Enumerable.Range(0, MostSockets + 1).Where(prices.ContainsKey).Sum(sockets => 1 << sockets));
            foreach (int sockets in Enumerable.Range(0, MostSockets + 1).Where(prices.ContainsKey))
                plain.Long(prices[sockets]);
        }

        using var packed = new MemoryStream();
        using (var zip = new ZLibStream(packed, CompressionLevel.Fastest, leaveOpen: true))
            zip.Write(plain.ToArray());
        writer.Raw(packed.ToArray());
    }
}
