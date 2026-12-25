using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Jondo.Dofus2.Protocol;
using Jondo.Unity.Launcher;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Dofus2;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.World.Quests;

namespace Jondo.Unity.Tests.Dofus2;

/// <summary>
/// Plays a quest of content/dofus2/quests through the server's own code: it walks up to the NPCs, tries their replies,
/// wins the fights, uses the elements. It only takes an item or a victory for granted when the 2.07 server has a way to it.
/// </summary>
internal sealed partial class Dofus2QuestPlayer(MsgsSeat seat)
{
    /// <summary>What a dialog file says a reply does, and which quests its conditions and actions speak of.</summary>
    private sealed record Line(int Npc, int Message, int Reply, IReadOnlyList<string> Do, string Criterion, IReadOnlySet<int> Quests, int Next, bool Offer);

    private static List<Line> _lines = [];
    private static ILookup<int, Line> _linesOf = _lines.ToLookup(l => l.Npc);
    private static ILookup<int, long> _places = Array.Empty<long>().ToLookup(_ => 0);
    private static HashSet<int> _given = [];
    private static Dictionary<int, HashSet<int>> _droppedBy = [];
    private static readonly Dictionary<int, bool> _obtainable = [];
    /// <summary>A wild map of each area.</summary>
    private static Dictionary<int, long> _streets = [];

    /// <summary>The map whose shops sell every item there is, to try them: it proves nothing.</summary>
    private const long TestShop = 88212234;

    private static readonly Regex Term = new(@"([A-Za-z]{2})([=!<>E])(-?\d+)(?:,(-?\d+))?");

    private Dofus2Player Player => seat.Player;

    /// <summary>The replies given so far.</summary>
    private readonly List<string> _trail = [];

    /// <summary>The last of them, for a quest that gets stuck.</summary>
    public string Trail => string.Join(' ', _trail.TakeLast(24));

    /// <summary>The objectives whose souls the player has already caught.</summary>
    private readonly HashSet<int> _caught = [];

    /// <summary>What kept the last quest from going on.</summary>
    public string Trouble { get; private set; } = "";

    // ----- getting ready --------------------------------------------------------------------------------------

    /// <summary>A character that meets what the quest asks before it starts, each earlier quest being one that can be done too.</summary>
    /// <summary>The quests asked for as done that nothing in the content begins.</summary>
    public HashSet<int> Unready { get; } = [];

    /// <summary>What only the shop that sells everything has.</summary>
    public HashSet<int> Shopped { get; } = [];

    // ----- playing --------------------------------------------------------------------------------------------

    /// <summary>From the NPC that offers it to its end. False with the reason in Trouble.</summary>
    public async Task<bool> PlayAsync(int quest)
    {
        if (!await PrepareAsync(quest)) return false;
        bool began = await BeganAsync(quest);
        for (int waits = 0; !began && Hours(quest) && waits < 8; waits++)
        {
            Hour = (Hour + 3) % 24;
            began = await BeganAsync(quest);
        }
        if (!began) return false;
        var clock = System.Diagnostics.Stopwatch.StartNew();
        int waited = 0, since = 0;
        string before = "";
        for (int turn = 0; turn < 900 && clock.Elapsed.TotalSeconds < 120; turn++)
        {
            if (Dofus2Quests.IsFinished(Player, quest)) return true;
            if (Progress(quest) is var now && now != before) (before, since) = (now, turn);
            else if (turn - since > 0 && (turn - since) % 12 == 0 && Hours(quest)) Hour = (Hour + 3) % 24;
            if (await CloseAsync(quest) || await TalkAsync(quest) || await FetchAsync(quest) || await OthersAsync(quest)) { waited = 0; continue; }
            // Some people are only there at their hours, so the day goes by before giving up.
            if (Hours(quest) && waited++ < 8) { Hour = (Hour + 3) % 24; continue; }
            var left = Dofus2Quests.ObjectivesOf(Player, quest);
            Trouble = $"stuck at step {Dofus2Quests.StepOf(Player, quest)} with objectives {string.Join(',', left)}. {Trouble}";
            return false;
        }
        Trouble = $"it goes on and on at step {Dofus2Quests.StepOf(Player, quest)} with {string.Join(',', Dofus2Quests.ObjectivesOf(Player, quest))}: {string.Join(' ', _trail.TakeLast(6))}. {Trouble}";
        return false;
    }

    private async Task<bool> BeganAsync(int quest)
    {
        string trouble = "nobody offers it";
        foreach (var sign in Dofus2QuestContent.Closers.Where(c => c.Starts == quest && (c.Objective == 0 || c.Quest != quest)))
        {
            if (sign.Objective > 0) await WaitForAsync(sign.Objective);
            await MeetAsync(sign.Criterion);
            foreach (var (item, count) in sign.Need) await Dofus2Inventory.GiveAsync(Player, item, count);
            Player.MapId = sign.Elements.Count > 0 ? sign.Elements[0].Map : sign.Maps.FirstOrDefault(Player.MapId);
            if (sign.Kind == "click") await new Dofus2QuestWatch().UseAsync(Player, sign.Elements[0].Element, (uint)(sign.Elements[0].Element * 8 + 8));
            else if (sign.Kind == "use") await Dofus2QuestWatch.ItemUsedAsync(Player, sign.Item);
            else if (sign.Kind == "talk")
            {
                Player.MapId = _places[sign.Npc].FirstOrDefault();
                if (Dofus2Npcs.OnScreen(Player).FirstOrDefault(n => n.NpcId == sign.Npc) is { } host) await Dofus2Npcs.ActAsync(Player, host.ActorId, 3);
                await LeaveAsync();
            }
            else await Dofus2QuestWatch.MovedAsync(Player);
            await seat.HeardAsync();
            if (Dofus2Quests.IsActive(Player, quest)) return true;
            trouble = $"its {sign.Kind} on {Player.MapId} does not start it";
        }
        long only = Player.MapId;
        bool here = Dofus2QuestContent.StartOf(quest).Contains("Pm=");
        foreach (var begin in _lines.Where(l => Begins(l, quest)))
        {
            int npc = begin.Npc;
            var path = PathTo(begin);
            if (_linesOf[npc].FirstOrDefault(l => l.Reply == 0 && l.Message == path[0].Message && l.Criterion.StartsWith($"Xc={quest}&")) is { } opening)
                await MeetAsync(opening.Criterion);
            foreach (var line in path) await MeetAsync(line.Criterion);
            if (!Dofus2Quests.CanStart(Player, quest)) await PrepareAsync(quest);
            if (!_places[npc].Any()) trouble = $"NPC {npc} that offers it stands nowhere";
            foreach (long map in _places[npc].Where(m => !here || m == only))
            {
                Player.MapId = map;
                if (Dofus2Npcs.OnScreen(Player).FirstOrDefault(n => n.NpcId == npc) is not { } giver) continue;
                await DoneFirstAsync(giver, quest);
                if (Dofus2Quests.IsActive(Player, quest) || Dofus2Quests.IsFinished(Player, quest)) return true;
                // One offered in the talk that closes another's objective has no mark of its own.
                if (!Dofus2Npcs.QuestsOf(Player, giver).Start.Contains(quest) && !(Dofus2Quests.CanStart(Player, quest) && path.Any(l => l.Do.Count > 0 && l != begin)))
                {
                    trouble = $"NPC {npc} on {map} does not offer it (may start: {Dofus2Quests.CanStart(Player, quest)}, finished: {Dofus2Quests.IsFinished(Player, quest)}, condition: {Dofus2QuestContent.StartOf(quest)}, active: {Dofus2Quests.IsActive(Player, quest)}, level {Player.Level}, says {await GreetedAsync(giver)})";
                    continue;
                }
                await ExploreAsync(giver, quest, () => Dofus2Quests.IsActive(Player, quest) || Dofus2Quests.IsFinished(Player, quest));
                if (Dofus2Quests.IsActive(Player, quest) || Dofus2Quests.IsFinished(Player, quest)) return true;
                trouble = $"no reply of NPC {npc} on {map} starts it";
            }
        }
        Trouble = trouble;
        return false;
    }

    /// <summary>An NPC with several quests offers them one after the other: those before this one are done.</summary>
    private async Task DoneFirstAsync(Dofus2Npcs.Npc giver, int quest)
    {
        for (int round = 0; round < 60; round++)
        {
            var offered = Dofus2Npcs.QuestsOf(Player, giver).Start;
            if (offered.Contains(quest) || offered.Find(q => !Dofus2Quests.IsFinished(Player, q) && !Follows(q, quest)) is not (> 0 and var other)) return;
            await DoneAsync(other);
        }
    }

    /// <summary>Whether a quest needs that one done first.</summary>
    private static bool Follows(int quest, int before, int depth = 0) => depth < 12 && Term.Matches(Dofus2QuestContent.StartOf(quest))
        .Where(t => t.Groups[1].Value + t.Groups[2].Value == "Qf=").Select(t => int.Parse(t.Groups[3].Value))
        .Any(q => q == before || Follows(q, before, depth + 1));

    /// <summary>What tells whether anything has moved for the quest.</summary>
    private string State(int quest) => string.Join('/', Progress(quest), Dofus2QuestMemory.CountOf(Player),
        string.Join(',', Player.Inventory.Select(i => i.Gid).Distinct().Order()));

    /// <summary>The hour of the server's clock, which some conditions ask for.</summary>
    private static int Hour
    {
        get => QuestCriterion.ServerHour(QuestCriterion.Clock());
        set => QuestCriterion.Clock = () => new DateTime(2025, 6, 18, value, 30, 0, DateTimeKind.Unspecified);
    }

    /// <summary>Whether anybody the quest speaks of keeps hours.</summary>
    private bool Hours(int quest) => _lines.Where(l => l.Quests.Contains(quest)).Any(l => l.Criterion.Contains("SH") || Dofus2Npcs.KeepsHours(l.Npc));

    private string Progress(int quest) => string.Join('/', Dofus2Quests.IsFinished(Player, quest), Dofus2Quests.StepOf(Player, quest),
        string.Join(',', Dofus2Quests.ObjectivesOf(Player, quest)));

    /// <summary>One of the objectives that something other than a reply closes.</summary>
    private async Task<bool> CloseAsync(int quest)
    {
        foreach (var closer in Dofus2QuestContent.Closers.Where(c => c.Quest == quest && Dofus2Quests.Awaits(Player, quest, c.Objective)).ToList())
        {
            if (closer.Soul is { } soul)
            {
                if (!Meets(soul.Monster, new HashSet<long>()) && !Lurks(soul.Monster, new HashSet<long>()) && !Fought(soul.Monster, quest)) { Trouble = $"monster {soul.Monster} lives nowhere"; continue; }
                if (!Dofus2QuestWatch.Ready(Player, closer)) Capture(soul.Monster, soul.Count);
            }
            if (closer.Criterion.StartsWith("Xf>")) await MeetAsync(closer.Criterion); // A friend is made without any quest.
            if (!Dofus2QuestWatch.Ready(Player, closer)) continue;
            string before = State(quest);
            switch (closer.Kind)
            {
                case "talk":
                    if (!_places[closer.Npc].Any()) Trouble = $"NPC {closer.Npc} stands nowhere";
                    foreach (long map in _places[closer.Npc])
                    {
                        Player.MapId = map;
                        if (Dofus2Npcs.OnScreen(Player).FirstOrDefault(n => n.NpcId == closer.Npc) is not { } npc) { Trouble = $"NPC {closer.Npc} is not there now"; continue; }
                        await Dofus2Npcs.ActAsync(Player, npc.ActorId, 3);
                        await LeaveAsync();
                        break;
                    }
                    break;
                case "kill":
                    if (closer.Monsters.FirstOrDefault(m => Meets(m, closer.Maps) || Lurks(m, closer.Maps)) is not (> 0 and var monster))
                    {
                        Trouble = $"monsters {string.Join(',', closer.Monsters)} are not to be met";
                        break;
                    }
                    if (closer.Together && closer.Count > 8) { Trouble = $"{closer.Count} of {monster} never come together"; break; }
                    var beaten = closer.Every ? closer.Monsters.Distinct().Select(m => (m, 1)).ToList() : Enumerable.Repeat((monster, 1), closer.Count).ToList();
                    if (closer.Every && closer.Monsters.FirstOrDefault(m => !Meets(m, closer.Maps) && !Lurks(m, closer.Maps)) is > 0 and var missing)
                    {
                        Trouble = $"monster {missing} is not to be met";
                        break;
                    }
                    await WinAsync(closer.Maps.FirstOrDefault(Player.MapId), beaten);
                    break;
                case "enter":
                    Player.MapId = closer.Maps.First();
                    if (!Dofus2Maps.Exists(Player.MapId)) Trouble = $"map {Player.MapId} does not exist";
                    await Dofus2QuestWatch.MovedAsync(Player);
                    break;
                case "area":
                    Player.MapId = _streets.GetValueOrDefault(closer.Area);
                    await Dofus2QuestWatch.MovedAsync(Player);
                    break;
                case "click":
                    foreach (var (map, element) in closer.All ? closer.Elements : closer.Elements.Take(1))
                    {
                        Player.MapId = map;
                        await new Dofus2QuestWatch().UseAsync(Player, element, (uint)(element * 8 + 8));
                        if (Player.Fight is not { } ambush) continue;
                        await ambush.HandleAsync(Player, new GameContextQuitMessage());
                        (Player.Fight, Player.MapId) = (null, map);
                        await WinAsync(map, closer.Fight.ToList(), ambush);
                    }
                    break;
                case "gather" or "craft":
                    if (!Obtainable(closer.Item)) { Trouble = $"item {closer.Item} cannot be made"; break; }
                    if (closer.Kind == "gather") await Dofus2QuestWatch.GatheredAsync(Player, closer.Item, closer.Count);
                    else await Dofus2QuestWatch.CraftedAsync(Player, closer.Item, closer.Count);
                    break;
                case "auto":
                    await Dofus2QuestWatch.MovedAsync(Player);
                    break;
                case "use":
                    Player.MapId = closer.Maps.FirstOrDefault(Player.MapId);
                    if (Dofus2QuestWatch.Held(Player, closer.Item) > 0) await Dofus2QuestWatch.ItemUsedAsync(Player, closer.Item);
                    else Trouble = $"item {closer.Item} is not in the bag to be used";
                    break;
                case "finish":
                    if (closer.Quests.Where(Dofus2QuestContent.Quests.Contains).FirstOrDefault() is not (> 0 and var any)) { Trouble = "none of its quests has a way"; break; }
                    await DoneAsync(any);
                    await Dofus2QuestWatch.FinishedAsync(Player, any);
                    break;
                case "quests":
                    foreach (int other in closer.Quests)
                        if (Dofus2QuestContent.Quests.Contains(other)) await DoneAsync(other);
                        else Trouble = $"quest {other} has no way";
                    await Dofus2QuestWatch.MovedAsync(Player);
                    break;
            }
            await seat.HeardAsync();
            if (closer.Only ? State(quest) != before : !Dofus2Quests.Awaits(Player, quest, closer.Objective)) return true;
        }
        return false;
    }

    private const int FollowerType = 32;
    private readonly Dictionary<int, int> _followed = [];

    /// <summary>A soul stone the game fills.</summary>
    private const int FullStone = 7010;

    /// <summary>Whether a reply of the quest starts a fight with it.</summary>
    private static bool Fought(int monster, int quest) => _lines.Any(l => l.Quests.Contains(quest)
        && l.Do.Any(a => a.StartsWith("quest.fight:") && Dofus2QuestContent.Fights[a.Split(':')[1]].Monsters.Any(m => m.Monster == monster)));

    private void Capture(int monster, int count) => Player.Inventory.Add(
        Dofus2Items.Insert(Player.Character.Id, FullStone, count, Dofus2Items.Bag, [(Dofus2Captures.SoulEffect, monster * 16 + 1)]));

    private async Task WinAsync(long map, List<(int, int)> beaten, Dofus2Fight? fight = null)
    {
        fight ??= Dofus2Fight.Of(map, new Dofus2Fighter { Id = (int)Player.ActorId, Team = 0, Look = new EntityLook(), Level = Player.Level, Player = Player });
        var loot = new Dictionary<int, int>();
        for (int again = 0; again < 40 && loot.Count == 0; again++) Dofus2QuestWatch.Drop(Player, beaten, loot);
        foreach (var (item, count) in loot) await Dofus2Inventory.GiveAsync(Player, item, count);
        await Dofus2QuestWatch.FightOverAsync(Player, fight, true, map, beaten);
        Player.Fight = null;
        await Dofus2QuestWatch.MovedAsync(Player);
    }

    /// <summary>The fight a reply has started, won: it is left as it stands and counted as over.</summary>
    private async Task FightAsync(string key)
    {
        if (Player.Fight is not { } fight)
        {
            if (Dofus2QuestFights.May(Player, key)) Trouble = $"the fight {key} does not start on {Player.MapId}";
            return;
        }
        long map = Player.MapId;
        await fight.HandleAsync(Player, new GameContextQuitMessage());
        Player.Fight = null;
        Player.MapId = map;
        await WinAsync(map, Dofus2QuestContent.Fights[key].Monsters.ToList(), fight);
    }

    private async Task LeaveAsync()
    {
        if (Player.Dialog != 0) await Dofus2Npcs.CloseAsync(Player);
        // A reply that takes one elsewhere waits for the client to ask for the map.
        Player.InWorld = true;
        await seat.HeardAsync();
    }

    // ----- what it asks for -----------------------------------------------------------------------------------

    /// <summary>Gets what the quest's lines and closers ask for and the bag lacks, if the world has it.</summary>
    private async Task<bool> FetchAsync(int quest)
    {
        var wanted = new Dictionary<int, int>();
        void Want(int item, int count) => wanted[item] = Math.Max(wanted.GetValueOrDefault(item), count);
        foreach (int objective in Dofus2Quests.ObjectivesOf(Player, quest))
        {
            if ((Dofus2Quests.BroughtFor(objective) ?? Dofus2Quests.ShownFor(objective)) is { } asked) Want(asked.Item, asked.Count);
            foreach (var need in Dofus2QuestContent.Closers.Where(c => c.Quest == quest && c.Objective == objective).SelectMany(c => c.Kind == "use" ? c.Need.Append((Item: c.Item, Count: 1)) : c.Need)) Want(need.Item, need.Count);
        }
        // What a line takes for an objective already behind is not asked for again.
        bool Over(Line line) => Term.Matches(line.Criterion).Where(t => t.Groups[1].Value + t.Groups[2].Value == "Qo=").Select(t => int.Parse(t.Groups[3].Value))
            .Where(o => Dofus2Quests.QuestOfObjective(o) == quest).ToList() is { Count: > 0 } own && own.All(o => Dofus2Quests.Behind(Player, o));
        foreach (var line in _lines.Where(l => l.Quests.Contains(quest) && !Over(l)))
            foreach (Match term in Term.Matches(line.Criterion).Where(t => t.Groups[1].Value == "PO" && t.Groups[2].Value is "=" or ">"))
                Want(int.Parse(term.Groups[3].Value), term.Groups[2].Value == ">" ? int.Parse(term.Groups[4].Value) + 1 : 1);
        bool got = false;
        // Only one follower walks behind a character: those asked for come one after the other.
        var followers = wanted.Keys.Where(i => Dofus2Items.Template(i)?.TypeId == FollowerType && Dofus2QuestWatch.Held(Player, i) == 0).ToList();
        foreach (int later in followers.OrderBy(i => _followed.GetValueOrDefault(i)).Skip(1)) wanted.Remove(later);
        if (followers.Count > 0) { int next = followers.MinBy(i => _followed.GetValueOrDefault(i)); _followed[next] = _followed.GetValueOrDefault(next) + 1; }
        foreach (int objective in Dofus2Quests.ObjectivesOf(Player, quest))
            if (Dofus2Quests.SoulsFor(objective) is { } souls && !Dofus2QuestContent.Closers.Any(c => c.Objective == objective))
                if (!Meets(souls.Monster, new HashSet<long>()) && !Lurks(souls.Monster, new HashSet<long>()) && !Fought(souls.Monster, quest)) Trouble = $"monster {souls.Monster} lives nowhere";
                else if (_caught.Add(objective))
                {
                    Capture(souls.Monster, souls.Count);
                    got = true;
                }
        foreach (var (item, count) in wanted)
        {
            int lacks = count - Dofus2QuestWatch.Held(Player, item);
            if (lacks <= 0) continue;
            if (!ObtainableNow(item) && !Sourced(item, [])) Shopped.Add(item);
            if (!ObtainableNow(item) && !Dofus2Shops.SellsAnywhere(item, 0)) { Trouble = $"item {item} cannot be got (dropped by {string.Join(',', _droppedBy.GetValueOrDefault(item, []).Select(m => $"{m}{(Meets(m, new HashSet<long>()) ? "+" : "-")}"))})"; continue; }
            got |= await Dofus2Inventory.GiveAsync(Player, item, lacks);
            _trail.Add($"+{item}x{lacks}");
        }
        return got;
    }
}
