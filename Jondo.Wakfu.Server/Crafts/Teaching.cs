using System.Text.RegularExpressions;
using Jondo.Wakfu.Server.Data;

namespace Jondo.Wakfu.Server.Crafts;

/// <summary>What the masters teach. The client offers their replies only to who has not the craft, which says which it is.</summary>
public static partial class Teaching
{
    private const int Learns = 2;

    [GeneratedRegex(@"(?:not |!)\s*HasCraft\((\d+)\)")]
    private static partial Regex Missing();

    /// <summary>The crafts somebody asks for with a reply; most replies are for something else.</summary>
    public static IReadOnlyList<int> CraftsOf(DialogReply reply) =>
        reply.Kind == Learns ? [.. Missing().Matches(reply.Criterion).Select(each => int.Parse(each.Groups[1].Value))] : [];

    /// <summary>What a master of several crafts says next, to offer them one by one; 0 when the client has nothing for it.</summary>
    /// <param name="after">What it has said, of which there are older and newer ones: the nearest goes with it.</param>
    public static int Offer(IEnumerable<Dialog> dialogs, int after, IReadOnlyList<int> crafts) =>
        dialogs.Where(dialog => dialog.Replies.Select(CraftsOf).Where(each => each.Count > 0).ToList() is { } offered
                && offered.TrueForAll(each => each.Count == 1) && offered.Select(each => each[0]).ToHashSet().SetEquals(crafts))
            .Select(dialog => dialog.Id).DefaultIfEmpty().MinBy(id => Math.Abs(id - after));
}
