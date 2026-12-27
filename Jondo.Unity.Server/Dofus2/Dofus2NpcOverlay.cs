using System.Runtime.CompilerServices;
using System.Text.Json;
using Jondo.Unity.Launcher;

namespace Jondo.Unity.Server.Dofus2;

/// <summary>
/// The lines the quests add to the NPCs' dialogs (content/dofus2/quests/dialogs) and the NPCs they bring
/// (content/dofus2/quests/npcs.json). They never take anything away: when a quest's line opens the dialog instead of
/// the NPC's greeting, the greeting's replies come after its own, so its shop or its dungeon stay within reach.
/// </summary>
internal static partial class Dofus2Npcs
{
    /// <summary>A line that opens the dialog. An offer only does while one of its replies leads to something for a quest.</summary>
    private sealed record Opening(bool Offer, string Criterion, int Message);

    private sealed record Overlay(IReadOnlyList<Opening> Start, Dictionary<int, List<Reply>> Messages);

    private static Dictionary<int, Overlay> _overlays = [];

    private static readonly Dialog NoDialog = new([], []);

    /// <summary>The conditional NPCs each character has on its screen.</summary>
    private static readonly ConditionalWeakTable<Dofus2Player, Screen> _screens = new();

    private sealed class Screen
    {
        public long Map { get; set; }
        public HashSet<int> Actors { get; set; } = [];
    }

    private static Dictionary<int, Overlay> LoadOverlays()
    {
        var overlays = new Dictionary<int, Overlay>();
        string folder = Paths.ContentFile("dofus2/quests/dialogs");
        if (!Directory.Exists(folder)) return overlays;
        foreach (var file in Directory.GetFiles(folder, "*.json").Order())
        {
            try
            {
                var root = JsonDocument.Parse(File.ReadAllText(file)).RootElement;
                overlays[root.GetProperty("npc").GetInt32()] = new Overlay(
                    root.GetProperty("start").EnumerateArray().Select(s => new Opening(
                        s.TryGetProperty("offer", out var offer) && offer.GetBoolean(), Dofus2QuestContent.Text(s, "criterion"),
                        s.GetProperty("message").GetInt32())).ToList(),
                    root.GetProperty("messages").EnumerateObject().ToDictionary(m => int.Parse(m.Name), m => m.Value.EnumerateArray().Select(r =>
                        new Reply(r.GetProperty("reply").GetInt32(), null,
                            r.TryGetProperty("do", out var actions) ? actions.EnumerateArray().Select(a => a.GetString() ?? "").ToList() : [],
                            r.TryGetProperty("next", out var next) ? next.GetInt32() : 0, null, Dofus2QuestContent.Text(r, "criterion"))).ToList()));
            }
            catch (Exception ex)
            {
                Dofus2Log.Warn(Tag, $"the quest dialog {Path.GetFileName(file)} could not be read: {ex.Message}");
            }
        }
        return overlays;
    }

    /// <summary>The quests' NPCs, after everybody else: where another one already stands they take the nearest free cell.</summary>
    private static List<(long Map, int Npc, int Cell, int Direction, string Criterion)> QuestSpawns()
    {
        try
        {
            return Dofus2QuestContent.Read("npcs.json").GetProperty("spawns").EnumerateArray().Select(s => (s.GetProperty("map").GetInt64(),
                s.GetProperty("npc").GetInt32(), s.GetProperty("cell").GetInt32(), s.GetProperty("direction").GetInt32(),
                Dofus2QuestContent.Text(s, "criterion"))).ToList();
        }
        catch (Exception ex)
        {
            Dofus2Log.Warn(Tag, $"the quests' NPCs could not be read: {ex.Message}");
            return [];
        }
    }

    private static int FreeCell(long map, int cell, List<Npc> there) => there.All(n => n.Cell != cell) ? cell
        : Enumerable.Range(0, 560).Where(c => Dofus2Maps.IsWalkable(map, c) && !Dofus2Maps.IsMapChange(map, c) && there.All(n => n.Cell != c))
            .OrderBy(c => Dofus2Maps.Distance(c, cell)).ThenBy(c => c).FirstOrDefault(-1);

    /// <summary>Every map with somebody on it, whoever sees them.</summary>
    internal static IEnumerable<long> Peopled => _byMap.Keys;

    // ----- who stands on the map ------------------------------------------------------------------------------

    private static bool Shows(Dofus2Player player, Npc npc) => Dofus2QuestContent.Holds(player, npc.Criterion);

    /// <summary>
    /// Those that show themselves to the character on its map. Two quests may bring the same NPC there, each to its own
    /// place: it stands once, where the character already sees it or else at the first of them.
    /// </summary>
    private static IEnumerable<Npc> Standing(Dofus2Player player)
    {
        var screen = _screens.TryGetValue(player, out var known) && known.Map == player.MapId ? known.Actors : null;
        var shown = On(player.MapId).Where(n => Shows(player, n)).ToList();
        return shown.Where(n => n.Criterion.Length == 0
            || shown.Where(o => o.NpcId == n.NpcId).OrderByDescending(o => screen?.Contains(o.ActorId) == true).First() == n);
    }

    /// <summary>The NPCs the character sees on its map, remembered as the ones on its screen.</summary>
    public static List<Npc> ShownTo(Dofus2Player player)
    {
        var seen = Standing(player).ToList();
        var screen = _screens.GetOrCreateValue(player);
        (screen.Map, screen.Actors) = (player.MapId, seen.Select(n => n.ActorId).ToHashSet());
        return seen;
    }

    /// <summary>The NPCs that stand on the character's map for it now.</summary>
    internal static List<Npc> OnScreen(Dofus2Player player) => Standing(player).ToList();

    /// <summary>The conditional NPCs that have come or gone since the character was last shown its map.</summary>
    internal static (List<Npc> Come, List<Npc> Gone) Turnover(Dofus2Player player)
    {
        var some = On(player.MapId).Where(n => n.Criterion.Length > 0).ToList();
        if (some.Count == 0 || !_screens.TryGetValue(player, out var screen) || screen.Map != player.MapId) return ([], []);
        var standing = Standing(player).Select(n => n.ActorId).ToHashSet();
        var come = some.Where(n => !screen.Actors.Contains(n.ActorId) && standing.Contains(n.ActorId)).ToList();
        var gone = some.Where(n => screen.Actors.Contains(n.ActorId) && !standing.Contains(n.ActorId)).ToList();
        foreach (var npc in come) screen.Actors.Add(npc.ActorId);
        foreach (var npc in gone) screen.Actors.Remove(npc.ActorId);
        return (come, gone);
    }

    // ----- what they say --------------------------------------------------------------------------------------

    /// <summary>The line an alignment quest under way, or the next one of the city, has for the character here; 0 without one.</summary>
    private static int AlignGreeting(Dofus2Player player, int npc) => _dialogs.TryGetValue(npc, out var dialog)
        && dialog.Start.FirstOrDefault(s => Holds(player, s.If)) is { If: { } holds } own
        && (holds.Contains("align.awaits") || holds.Contains("align.next")) ? own.Message : 0;

    /// <summary>The message the NPC greets the character with, or 0: an alignment quest's line, another quest's, else its own.</summary>
    /// <param name="said">What the NPC says about the objective that coming to it has just closed. It gives way to a line
    /// that leads to something for a quest: that one would not be reached otherwise.</param>
    private static int GreetingOf(Dofus2Player player, Npc npc, int said = 0)
    {
        if (AlignGreeting(player, npc.NpcId) is > 0 and var align) return align;
        int message = QuestGreeting(player, npc) is > 0 and var quest ? quest : PlainGreeting(player, npc.NpcId, npc.FirstMessage);
        if (said == 0) return message;
        // The NPC's own greeting loses nothing: its replies go along with the line, unless that one has its own.
        bool carried = message == PlainGreeting(player, npc.NpcId, npc.FirstMessage) && Leads(player, npc.NpcId, said);
        return carried || !Leads(player, npc.NpcId, message) ? said : message;
    }

    private static int QuestGreeting(Dofus2Player player, Npc npc)
    {
        int plain = PlainGreeting(player, npc.NpcId, npc.FirstMessage);
        if (!_overlays.TryGetValue(npc.NpcId, out var overlay)) return plain;
        int first = OpeningOf(player, npc.NpcId, overlay) is > 0 and var opening ? opening : plain;
        // An opening does not hide the one where something of a quest can be closed now, nor, if it leads nowhere, an offer.
        var held = overlay.Start.Where(o => Dofus2QuestContent.Holds(player, o.Criterion)).ToList();
        var others = held.Where(o => !o.Offer).Select(o => o.Message).Append(plain).Prepend(first)
            .Concat(held.Where(o => o.Offer).Select(o => o.Message)).Distinct().Select(m => (Message: m, Does: Explore(player, npc.NpcId, m, others: false))).ToList();
        if (others.Find(o => o.Does.Validate.Count > 0) is { Message: > 0 } closes) return closes.Message;
        // A fight or a gift of a quest under way comes before what could begin.
        bool offers = held.Any(o => o.Offer && o.Message == first);
        if (!offers && others[0].Does is { More: true, Start.Count: 0 }) return first;
        return others.Find(o => o.Does.Start.Count > 0) is { Message: > 0 } begins ? begins.Message : first;
    }

    private static int OpeningOf(Dofus2Player player, int npc, Overlay overlay)
    {
        // A quest that is offered again waits behind the ones never done; of several, each has its day.
        var again = new List<int>();
        foreach (var opening in overlay.Start)
        {
            if (!Dofus2QuestContent.Holds(player, opening.Criterion) || (opening.Offer && !Leads(player, npc, opening.Message))) continue;
            var quests = opening.Criterion.Split('(', ')', '|').Where(t => t.Length > 0).Select(t => t.StartsWith("Xc=") && int.TryParse(t[3..], out int q) ? q : 0).ToList();
            if (quests.Count == 0 || quests.Any(q => !Dofus2Quests.IsFinished(player, q))) return opening.Message;
            again.Add(opening.Message);
        }
        return again.Count > 0 ? again[DateTime.Now.DayOfYear % again.Count] : 0;
    }

    private static int PlainGreeting(Dofus2Player player, int npc, int first) => _dialogs.TryGetValue(npc, out var dialog)
        ? dialog.Start.FirstOrDefault(s => Holds(player, s.If)).Message : first;

    /// <summary>For the tests: which replies somebody would see.</summary>
    internal static List<int> RepliesFor(Dofus2Player player, int npc, int message) => [.. Visible(player, npc, message).Select(r => r.Id)];

    /// <summary>The replies a message shows: the quests' first, then the NPC's own. One that is both does what either does.</summary>
    /// <param name="others">Whether an alignment greeting also carries what the other quests' greeting offers. That greeting
    /// is chosen by looking where its own replies lead, so that look goes without them or the two would ask for each other forever.</param>
    private static List<Reply> Visible(Dofus2Player player, int npc, int message, bool others = true)
    {
        var dialog = _dialogs.GetValueOrDefault(npc) ?? NoDialog;
        if (!_overlays.TryGetValue(npc, out var overlay))
            return Visible(player, dialog, !dialog.Messages.ContainsKey(message) && Says(npc, message) ? PlainGreeting(player, npc, 0) : message);
        var shown = overlay.Messages.TryGetValue(message, out var added)
            ? added.Where(r => Dofus2QuestContent.Holds(player, r.Criterion) && MayBegin(player, r)).ToList() : [];
        shown = shown.DistinctBy(r => r.Id).ToList();
        var own = Visible(player, dialog, message);
        if (!dialog.Messages.ContainsKey(message) && (overlay.Start.Any(s => s.Message == message) || Says(npc, message)))
            own.AddRange(Visible(player, dialog, PlainGreeting(player, npc, 0)));
        // An alignment quest speaks first, and what the other quests have to say stays within reach.
        if (others && message == AlignGreeting(player, npc) && On(player.MapId).FirstOrDefault(n => n.NpcId == npc) is { } here
            && QuestGreeting(player, here) is > 0 and var also && also != message && overlay.Messages.TryGetValue(also, out var theirs))
            own.AddRange(theirs.Where(r => Dofus2QuestContent.Holds(player, r.Criterion) && MayBegin(player, r)));
        foreach (var reply in own.DistinctBy(r => r.Id))
        {
            int at = shown.FindIndex(r => r.Id == reply.Id);
            if (at < 0) shown.Add(reply);
            else shown[at] = shown[at] with { Do = [.. shown[at].Do, .. reply.Do], Next = shown[at].Next > 0 ? shown[at].Next : reply.Next };
        }
        return shown;
    }

    /// <summary>Whether it is what the NPC says when coming to it closes an objective.</summary>
    private static bool Says(int npc, int message) => Dofus2QuestContent.Closers.Any(c => c.Says == message && c.Npc == npc);

    /// <summary>A reply that begins a quest is there while one of its quests may begin, and one that sails to an event while it is on.</summary>
    private static bool MayBegin(Dofus2Player player, Reply reply) =>
        Dofus2Events.MaySail(player, reply.Do)
        && (reply.Do.FirstOrDefault(a => a.StartsWith(BeginsQuest)) is not { } begins || Startable(player, begins) > 0);

    /// <summary>The quest of quest.begin:Q1,Q2... that starts now, or 0: the first one never done, else the one of the day.</summary>
    private static int Startable(Dofus2Player player, string action)
    {
        var may = action[BeginsQuest.Length..].Split(',').Select(int.Parse).Where(q => Dofus2Quests.CanStart(player, q)).ToList();
        return may.Count == 0 ? 0 : may.Find(q => !Dofus2Quests.IsFinished(player, q)) is > 0 and var quest ? quest : may[DateTime.Now.DayOfYear % may.Count];
    }

    /// <summary>Whether a message leads, reply after reply, to something for a quest.</summary>
    private static bool Leads(Dofus2Player player, int npc, int message)
    {
        var (start, validate, more) = Explore(player, npc, message, others: false);
        return start.Count + validate.Count > 0 || more;
    }

    // ----- what the replies do --------------------------------------------------------------------------------

    /// <summary>
    /// The quests' own actions: quest.begin:Q1,Q2 (the first of them that may start), quest.hand:Q:O (the hand-over,
    /// when the bag holds what is asked), quest.drop:Q[:G,G..] (the quest is lost with whatever is left of those items, and may be taken up again), quest.fight:KEY (one of fights.json, once the dialog is over),
    /// mark:K (left for later conditions).
    /// </summary>
    private static async Task<bool> DoForQuestAsync(Dofus2Player player, string[] parts)
    {
        int Arg(int i) => parts.Length > i && int.TryParse(parts[i], out int v) ? v : 0;
        switch (parts[0])
        {
            case "quest.begin":
                if (Startable(player, string.Join(':', parts)) is > 0 and var quest) await Dofus2Quests.StartAsync(player, quest);
                return true;
            case "quest.drop":
                foreach (int lent in parts.Skip(2).SelectMany(p => p.Split(',')).Select(int.Parse))
                    if (Dofus2QuestWatch.Held(player, lent) is > 0 and var held) await Dofus2Jobs.TakeAsync(player, lent, held);
                await Dofus2Quests.DropAsync(player, Arg(1));
                return true;
            case "quest.hand":
                await Dofus2QuestWatch.HandAsync(player, Arg(1), Arg(2));
                return true;
            case "quest.fight":
                await Dofus2QuestFights.StartAsync(player, parts[1]);
                return true;
            case "mark":
                Dofus2QuestMemory.Remember(player, Arg(1));
                return true;
            default:
                return false;
        }
    }
}
