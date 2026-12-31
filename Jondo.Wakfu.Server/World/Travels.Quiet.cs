using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Server.Data;

namespace Jondo.Wakfu.Server.World;

/// <summary>
/// The doors that the client keeps quiet about. An exit may be marked to be left out of the menu while its condition does not hold (fpU.gih and
/// cYz.bxo): with all of them out, a right click on something that the cursor lights up opens nothing, and asks nothing of the server. So the server
/// says what is missing to whoever comes up to one.
/// </summary>
public sealed partial class Travels
{
    /// <summary>What something is called in a language: the doors, the quests and the items.</summary>
    internal Func<int, string, string> DoorName { get; set; } = (_, _) => "";
    internal Func<int, string, string> QuestName { get; set; } = (_, _) => "";
    internal Func<int, string, string> ItemName { get; set; } = (_, _) => "";

    private readonly ConcurrentDictionary<long, (WorldElement Door, Teleporter Where)[]> _quiet = new();

    /// <summary>Those that each one is beside now, and has been told of.</summary>
    private readonly ConditionalWeakTable<WakfuConnection, HashSet<long>> _beside = [];

    private (WorldElement Door, Teleporter Where)[] Quiet(long world) => _quiet.GetOrAdd(world, _ => [.. Doors(world)
        .Where(each => Scenery.IsShown(each.Door)).GroupBy(each => each.Door)
        .Where(door => door.All(each => each.Exit is { IsLeftOut: true, Criterion.Length: > 0 }))
        .Select(door => (door.Key, _teleporters[int.Parse(door.Key.Parameter)]))]);

    /// <summary>Somebody has come somewhere: it is told of each quiet door it was not beside before.</summary>
    internal async Task TellOfDoorsAsync(WakfuConnection client)
    {
        if (client is not { IsSimulated: false, Character.Place: var place } || _teleporters.Count == 0 || scenery.Elements is null)
            return;
        (WorldElement Door, Teleporter Where)[] near = [.. Quiet(place.World)
            .Where(each => Math.Max(Math.Abs(each.Door.X - place.X), Math.Abs(each.Door.Y - place.Y)) <= Reach)];
        HashSet<long> before = _beside.GetOrCreateValue(client);
        List<(WorldElement Door, Teleporter Where)> news = [.. near.Where(each => !before.Contains(each.Door.Id))];
        before.IntersectWith(near.Select(each => each.Door.Id));
        foreach (var (door, where) in news)
        {
            before.Add(door.Id);
            if (WhyNot(client, where.Exits) is { } why)
                await RefuseAsync(client, where.Id, why);
        }
    }

    private Task RefuseAsync(WakfuConnection client, int teleporter, string? why) =>
        StaffCommands.SayAsync(client, Texts.QuietDoor(client.Language, DoorName(teleporter, client.Language), why ?? Texts.DoorNotYet(client.Language)));

    /// <summary>What somebody lacks to go through by one of some exits, in its language; null when it can, or when there is nothing to name.</summary>
    internal string? WhyNot(WakfuConnection client, IReadOnlyList<TeleporterExit> exits) => exits.Any(exit => Meets(client, exit.Criterion)) ? null
        : exits.Select(exit => Lacks(client, exit.Criterion)).Where(each => each.Count > 0).MinBy(each => each.Count) is { } least ? string.Join(' ', least) : null;

    /// <summary>The quests and the items that a condition asks for and somebody has not got.</summary>
    private List<string> Lacks(WakfuConnection client, string condition)
    {
        List<string> all = [];
        foreach (Match one in Asked().Matches(condition))
        {
            string word = one.Groups["what"].Value, language = client.Language;
            if (one.Groups["not"].Success || Meets(client, one.Value) || !int.TryParse(one.Groups["id"].Value, out int id))
                continue;
            bool item = word.StartsWith("GetItem", StringComparison.OrdinalIgnoreCase);
            string name = item ? ItemName(id, language) : QuestName(id, language);
            string text = name.Length == 0 ? "" : item ? Texts.DoorAsksForItem(language, name)
                : Texts.DoorAsksForQuest(language, name, done: word.EndsWith("Complete", StringComparison.OrdinalIgnoreCase));
            if (text.Length > 0 && !all.Contains(text))
                all.Add(text);
        }

        return all;
    }

    [GeneratedRegex(@"(?<not>(?:\bnot\s+|!\s*))?(?<what>IsAchievement(?:Complete|Running|Active)|GetItemQuantity)\s*\(\s*(?<id>\d+)\s*\)(?:\s*(?:>=|>|==)\s*\d+)?", RegexOptions.IgnoreCase)]
    private static partial Regex Asked();
}
