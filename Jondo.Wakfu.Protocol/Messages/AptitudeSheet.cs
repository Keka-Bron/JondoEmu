using Jondo.Wakfu.Protocol.Wire;

namespace Jondo.Wakfu.Protocol.Messages;

/// <summary>
/// The points a build has put in each characteristic. It has to be there even without any, one for each build, or the
/// client cannot open the window with the spells.
/// </summary>
/// <param name="Level">The level it is played at, for who wants a lower one than its own.</param>
public sealed record AptitudeSheet(int Build, int Level)
{
    public IReadOnlyDictionary<int, int> Points { get; init; } = new Dictionary<int, int>();

    internal ProtoWriter PackPoints()
    {
        ProtoWriter sheet = new ProtoWriter().Number(3, Level);
        foreach (var (characteristic, points) in Points)
            sheet.Message(4, new ProtoWriter().Number(1, characteristic).Number(2, points));
        return sheet;
    }

    public static byte[] PackAll(IEnumerable<AptitudeSheet> sheets)
    {
        var all = new ProtoWriter();
        foreach (AptitudeSheet sheet in sheets)
            all.Message(2, new ProtoWriter().Number(1, sheet.Build).Message(2, sheet.PackPoints()));
        return all.ToArray();
    }

    internal static IReadOnlyDictionary<int, int> PointsIn(ProtoReader sheet)
    {
        Dictionary<int, int> points = [];
        foreach (ProtoReader each in sheet.Messages(4))
            points[(int)(each.Number(1) ?? 0)] = (int)(each.Number(2) ?? 0);
        return points;
    }
}
