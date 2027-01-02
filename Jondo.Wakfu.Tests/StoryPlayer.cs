using System.Collections.Concurrent;
using System.Diagnostics;
using Jondo.Wakfu.Protocol;
using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Protocol.Wire;
using Jondo.Wakfu.Server;
using Jondo.Wakfu.Server.Characters;
using Jondo.Wakfu.Server.Crafts;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.Fights;
using Jondo.Wakfu.Server.Quests;
using Jondo.Wakfu.Server.World;

namespace Jondo.Wakfu.Tests;

internal enum Outcome { Ok, Skipped, Failed }

/// <summary>How a quest has gone.</summary>
/// <param name="Skipped">The goals the player did not do itself, and why.</param>
/// <param name="Notes">What it was given so as to go on, and what was taken for so.</param>
internal sealed record Played(int Quest, Outcome How, IReadOnlyList<string> Skipped, IReadOnlyList<string> Notes, string Failure)
{
    public int PlayedQuest { get; init; }
    public IReadOnlyList<SceneReceipt> Scenes { get; init; } = [];
    public IReadOnlyList<int> Dialogs { get; init; } = [];
    public IReadOnlyList<int> Completions { get; init; } = [];
    public IReadOnlyDictionary<string, int> Commands { get; init; } = new Dictionary<string, int>();
    public TimeSpan Took { get; init; }
}

internal sealed record SceneReceipt(int Scene, int Moment, int? Acknowledged, bool KnownContinuation);

/// <summary>A server for the player, whose accounts are all of the staff and which keeps what it says.</summary>
internal sealed class StoryServer : IAsyncDisposable
{
    private sealed class Anybody : IWakfuAccounts
    {
        public LoginAnswer ByPassword(string login, string password, string remoteIp) =>
            new(LoginCode.Accepted, new WakfuAccount(long.Parse(login), login, login) { Staff = true });
        public LoginAnswer ByLauncherToken(string token, string remoteIp) => ByPassword(token, "", remoteIp);
    }

    public StoryServer(string client)
    {
        Server = new WakfuServer(new WakfuSettings { Port = 0 }, new Anybody(), Store.Storage, Said.Enqueue, Clock);
        Server.UseClient(client);
        Server.Start();
    }

    public CharacterStore Store { get; } = new();
    public HandClock Clock { get; } = new();
    public ConcurrentQueue<string> Said { get; } = new();
    public WakfuServer Server { get; }
    public int LastAccount { get; set; }

    public async ValueTask DisposeAsync()
    {
        await Server.DisposeAsync();
        Store.Dispose();
    }
}

/// <summary>Plays quests from the first word to the reward, saying to the server what a client would.</summary>
internal sealed partial class StoryPlayer : IDisposable
{
    private const byte Channel = 2, WorldChannel = 3;
    private const int Archer = 9, Strong = 10_000, LeastLevel = 30, Unbeaten = 45;
    private static readonly TimeSpan MostTime = TimeSpan.FromMinutes(4);
    private static readonly ProtocolProfile Profile = ProtocolProfile.For("1.94.3");
    private static readonly IReadOnlyDictionary<int, string> Names = Profile.ToClient.GroupBy(each => (int)each.Value).ToDictionary(same => same.Key, same => same.First().Key);

    private readonly StoryBook _book;
    private readonly StoryServer _server;
    private readonly FakeClient _wire;
    private readonly WakfuConnection _me;
    private Quest _quest;
    private readonly Stopwatch _time = Stopwatch.StartNew();
    private readonly List<string> _notes = [], _skipped = [], _tried = [];
    private readonly HashSet<int> _forced = [], _trying = [];
    private int _pings;
    private readonly List<SceneReceipt> _scenes = [];
    private readonly List<int> _dialogs = [], _completions = [];
    private readonly Dictionary<string, int> _commands = [];

    /// <summary>The dialog that is open; 0 is none.</summary>
    private int _open;
    private (long Table, int Recipe)? _making;

    private StoryPlayer(StoryBook book, StoryServer server, FakeClient wire, WakfuConnection me, Quest quest) =>
        (_book, _server, _wire, _me, _quest) = (book, server, wire, me, quest);

    private QuestHandler Quests => _server.Server.Parts.Quests;
    private QuestLog Log => _me.Quests!;
    private Place Here => _me.Character!.Place;
    private bool Finished => Log.Finished.ContainsKey(_quest.Id);
    private bool Started => Quests.QuestionsOf(_me)!.Has(_quest.Id);
    private bool Holds(string when) => Quests.QuestionsOf(_me)!.Holds(when);

    public void Dispose() => _wire.Dispose();

    /// <summary>A quest that is only there on some days is played on them: some days after they begin.</summary>
    private static async Task TurnToItsDaysAsync(StoryServer server, string when)
    {
        if (System.Text.RegularExpressions.Regex.Match(when, @"IsAfter\([^)]*\)\s*and\s*IsBefore\([^)]*\)") is not { Success: true, Value: var days })
            return;
        DateTimeOffset now = server.Clock.GetUtcNow();
        bool IsOn(int ahead) => PlayerQuestions.IsTime(days, Server.World.YearOfEvents.At(now.AddDays(ahead).UtcDateTime, default));
        if (IsOn(0) || Enumerable.Range(1, 366).FirstOrDefault(IsOn) is not (> 0 and var first))
            return;
        server.Clock.Ahead += TimeSpan.FromDays(first + (IsOn(first + 2) ? 2 : 0));
        if (server.Server.Parts.Population.Monsters is { } monsters)
            await monsters.TurnFeastsAsync();
    }

    /// <summary>What says the days of a quest: its own condition, or that of the one of the same feast which it comes after.</summary>
    private static string DatesOf(StoryBook book, Quest quest, int depth = 3) => quest.When.Contains("IsAfter") || depth == 0 ? quest.When
        : System.Text.RegularExpressions.Regex.Matches(quest.When, """IsAchievementComplete\((\d+)\)""").Select(each => book.Quests.Quests.GetValueOrDefault(int.Parse(each.Groups[1].Value)))
            .OfType<Quest>().Where(before => before.Category == quest.Category && before.Id != quest.Id).Select(before => DatesOf(book, before, depth - 1)).FirstOrDefault(when => when.Contains("IsAfter")) ?? quest.When;

    /// <summary>Plays one quest with a character of its own.</summary>
    public static async Task<Played> PlayAsync(StoryBook book, StoryServer server, int quest)
    {
        server.Said.Clear();
        var before = server.Clock.Ahead;
        try
        {
            // One that goes after another has the days of that one, though it only says the other.
            int dated = quest;
            while (!book.Quests.Quests[dated].When.Contains("IsAfter", StringComparison.Ordinal) && QuestBook.Follows.TryGetValue(dated, out int earlier))
                dated = earlier;
            await TurnToItsDaysAsync(server, DatesOf(book, book.Quests.Quests[dated]));
            using StoryPlayer player = await EnterAsync(book, server, book.Quests.Quests[quest]);
            string failure = await player.PlayAsync();
            await player.LeaveAsync();
            if (Environment.GetEnvironmentVariable("JONDO_PLAY_TRACE") is { Length: > 0 })
                player._notes.AddRange(server.Said);
            if (server.Said.FirstOrDefault(line => line.Contains("failed:") || line.Contains("dropped:")) is { } fault)
                failure = $"the server broke: {fault[..Math.Min(fault.Length, 700)]} {failure}";
            return new Played(quest, failure.Length > 0 ? Outcome.Failed : player._skipped.Count > 0 ? Outcome.Skipped : Outcome.Ok, player._skipped, [.. player._notes.Distinct()], failure) {
                Took = player._time.Elapsed, PlayedQuest = player._quest.Id, Scenes = player._scenes, Dialogs = player._dialogs,
                Completions = player._completions, Commands = player._commands
            };
        }
        catch (Exception e)
        {
            string[] said = [.. server.Said.Where(line => line.Contains("failed:") || line.Contains("dropped:")).Take(1)];
            return new Played(quest, Outcome.Failed, [], [], $"the player broke: {e.GetType().Name} {e.Message} {string.Join(' ', (e.StackTrace ?? "").Split('\n').Where(line => line.Contains("Story")).Take(3).Select(line => string.Concat(line.Split("StoryPlayer.").Last().TakeLast(90)).Trim()))} {string.Concat(said)}");
        }
        finally
        {
            server.Clock.Ahead = before;
        }
    }

    private static async Task<StoryPlayer> EnterAsync(StoryBook book, StoryServer server, Quest quest)
    {
        int account = ++server.LastAccount;
        long id = server.Store.Add(new WakfuCharacter(0, account, $"Belnador{account}", Archer, [1, 2], book.Quiet) { IsNew = false, Nation = 30, Experience = Experience.Of(Math.Max(LeastLevel, quest.Level)) })!.Id;
        (FakeClient wire, _) = await FakeClient.ArriveAsync(server.Server.Port, account.ToString());
        await wire.SayAsync("CharacterSelectionRequest", Channel, new WireWriter().Long(id).LongText($"Belnador{account}").ToArray());
        await wire.WaitForAsync("EnterWorld");
        await wire.SayAsync("PlayerLanguage", WorldChannel, "en"u8.ToArray());
        await wire.WaitForAsync("ActorSpawnPhase");
        await wire.WaitForAsync("ActorSpawnPhase");
        WakfuConnection me = server.Server.Parts.Population.Everybody().First(each => each.Character?.Id == id);
        var player = new StoryPlayer(book, server, wire, me, quest);
        // Level reminders can finish during login, before the first survey ping.
        foreach (var frame in wire.Heard.Where(frame => frame.Name == "QuestDone"))
            player.RecordCompletion(new WireReader(frame.Body));
        await player.SettleAsync();
        if (quest.Id is not (5146 or 5161))
            await player.CommandAsync($".strength {Strong}");
        return player;
    }

    private void RecordCompletion(WireReader body)
    {
        if (body.Long() == _me.Character?.Id) _completions.Add(body.Int());
    }

    private async Task LeaveAsync()
    {
        await _wire.SayAsync("LeaveWorldRequest", Channel, []);
        await PingAsync();
    }

    private async Task<string> PlayAsync()
    {
        if (!await StartAsync())
        {
            string why = $"cannot be begun: {Tried()}";
            (Quest own, bool begun) = (_quest, false);
            foreach (Quest twin in Twin() is { } came ? [came] : _book.Quests.Quests.Values.Where(IsTwin).ToArray())
                if (!begun)
                {
                    _quest = twin;
                    begun = Log.Started.ContainsKey(twin.Id) && !_arranged.Contains(twin.Id) || await StartAsync();
                }

            if (!begun)
            {
                _quest = own;
                return why;
            }

            _skipped.Add($"played as {_quest.Id}, the same quest: only one of them can be had");
        }

        await SettleAsync();
        foreach (int other in Log.Started.Keys.Where(each => each != _quest.Id && !Log.Finished.ContainsKey(each) && _arranged.Contains(each)).ToList())
            Finish(other);                               // it was only there for this one to begin
        for (int left = 3 * _quest.Goals.Count + 12; left > 0 && !Finished; left--)  // the temple of Astrub has eleven things to do for its one goal
        {
            bool moved = false;
            foreach (QuestGoal goal in _quest.Goals.OrderBy(EndsOthers))
            {
                if (Finished || Log.Goals.Contains(goal.Id) || moved && EndsOthers(goal))
                    continue;
                if (_time.Elapsed > MostTime)
                    return $"goal {goal.Id}: takes too long: {Tried()}";
                _tried.Clear();
                moved |= await ReachAsync(goal, 0) || Finished;
            }

            if (!moved && !Finished && !await LookAroundAsync())
                break;
        }

        if (!Finished)
        {
            QuestGoal[] missing = [.. _quest.Goals.Where(goal => !Log.Goals.Contains(goal.Id))];
            if (missing.Length == 0)
                return "all its goals are done but it is not finished";
            _tried.Clear();
            await ReachAsync(missing.FirstOrDefault(goal => Holds(goal.Before)) ?? missing[0], 0);
            if (!Finished) return $"goal {string.Join(',', missing.Select(goal => goal.Id))}: {Tried()}";
        }

        if (_quest.Id == 2149 && (_arcadePoints < ArcadeTarget || !_completions.Contains(2149)
            || !_scenes.Any(s => s is { Scene: 1844, Moment: 15522, Acknowledged: 15522 })))
            return $"missing kitchen evidence: {_arcadePoints} points, expected a completion and the exit scene";

        await CollectOverflowAsync();
        foreach (QuestReward reward in _quest.Rewards.Where(reward => reward is { Kind: QuestReward.Item, Values.Count: > 0 }))
            if (_me.Belongings!.Count(reward.Values[0]) == 0)
                return $"the reward {reward.Values[0]} did not arrive: {string.Join("; ", Heard().TakeLast(2))}";
        return "";
    }

    // A long scenario can fill the test character's pockets with random drops.
    // Use the ordinary client messages to collect pending quest items and keep
    // the final assertion on the actual inventory, not on the pending list.
    private async Task CollectOverflowAsync()
    {
        var rewards = _quest.Rewards.Where(r => r is { Kind: QuestReward.Item, Values.Count: > 0 })
            .Select(r => r.Values[0]).ToHashSet();
        var pending = _me.Waiting.Where(item => rewards.Contains(item.Kind)).ToArray();
        if (pending.Length == 0)
            return;
        var bags = _me.Belongings!;
        var discard = bags.Bags.SelectMany(bag => bags.In(bag.Uid)).Where(item => !item.Locked && !rewards.Contains(item.Kind))
            .Take(Math.Max(0, pending.Length - bags.FreePlaces)).ToArray();
        foreach (var item in discard)
            await SayAsync("DeleteItemRequest", new WireWriter().Long(item.Uid));
        long character = _me.Character!.Id;
        var body = new WireWriter().Long(character).Long(character).Short((short)pending.Length);
        foreach (var item in pending)
            body.Long(item.Uid);
        await SayAsync("WaitingTakeAllRequest", body);
        await SettleAsync();
    }

    /// <summary>The same quest under another number, which came instead: the client has some of them twice, and each asks for the other not to be there.</summary>
    private Quest? Twin() => Log.Started.Keys.Concat(Log.Finished.Keys).Where(each => !_arranged.Contains(each)).Select(each => _book.Quests.Quests.GetValueOrDefault(each)).OfType<Quest>()
        .FirstOrDefault(IsTwin);

    private bool IsTwin(Quest each) => _quest.When.Contains($"({each.Id})") && each.When.Contains($"({_quest.Id})") && each.Category == _quest.Category && each.Level == _quest.Level
        && Math.Abs(each.Goals.Count - _quest.Goals.Count) <= 1;

    /// <summary>Whether there are goals still to do that cannot be done after this one.</summary>
    private bool EndsOthers(QuestGoal goal) => _quest.Goals.Any(other => other != goal && !Log.Goals.Contains(other.Id)
        && System.Text.RegularExpressions.Regex.IsMatch(other.When, $@"(!|not)\s*\(?\s*IsAchievementObjectiveComplete\({goal.Id}\)", System.Text.RegularExpressions.RegexOptions.IgnoreCase));

    private string Tried() => string.Join(" | ", _tried.Distinct().TakeLast(6)) + (Heard().TakeLast(3).ToArray() is { Length: > 0 } heard ? $" << {string.Join("; ", heard)}" : "");

    /// <summary>What the server has said that may explain something.</summary>
    private IEnumerable<string> Heard() => _server.Said.Where(line => !line.Contains("staff:") && !line.Contains("goes into world") && !line.Contains("has loaded") && !line.Contains("travels to")
        && !line.Contains(" starts quest ") && !line.Contains(" does ") && !line.Contains("finishes quest") && !line.Contains("nobody answers") && !(line.Contains(" attacks ") && line.Contains(" level "))).Select(line => line[..Math.Min(line.Length, 200)]);

    private void Try(string what) => _tried.Add(what);

    // ---- the wire

    private Task SayAsync(string name, WireWriter body) => _wire.SayAsync(name, WorldChannel, body.ToArray());

    /// <summary>Hears all until the server has done everything it was asked for.</summary>
    /// <returns>Whether something came that asks for an answer.</returns>
    private async Task<bool> PingAsync()
    {
        await SayAsync("ServerPingRequest", new WireWriter().Byte(1).Int(++_pings).Long(0));
        using var patience = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        bool asks = false, shown = false;
        while (await Frames.ReadFromServerAsync(_wire.Stream, patience.Token) is { } heard)
        {
            var body = new WireReader(heard.Body);
            switch (Names.GetValueOrDefault(heard.Opcode))
            {
                case "MakingBegins":
                    _making = (body.Long(), body.Int());
                    break;
                case "PingResult":
                    body.Byte();
                    if (body.Int() == _pings)
                        return shown ? await PingAsync() || asks : asks;
                    break;
                case "FighterTurnEnd":                   // the fight goes on once it has been seen
                    await _wire.SayShownAsync();
                    shown = true;
                    break;
                case "EnterWorld":
                    _open = 0;
                    await SayAsync("PlayerLanguage", new WireWriter().Raw("en"u8));
                    asks = true;
                    break;
                case "SceneMoment":
                    body.Bool();
                    int moment = body.Int();
                    int scene = body.Int();
                    if (_inFight && Fight.IsNotice(scene, moment))
                        break;
                    Assert.False(_inFight, "a scene begins before the client has closed its fight, and will never end");
                    bool mapped = _book.SceneEnds.TryGetValue((scene, moment), out int? end);
                    if (!mapped) end = moment;
                    if (end is { } signal)
                        await SayAsync("SceneMomentRequest", new WireWriter().Int(signal));
                    _scenes.Add(new SceneReceipt(scene, moment, end, mapped));
                    asks = true;
                    break;
                case "DialogOpen" or "DialogStep":
                    _open = body.Int();
                    if (_open > 0) _dialogs.Add(_open);
                    break;
                case "QuestDone":
                    RecordCompletion(body);
                    break;
            }
        }

        throw new EndOfStreamException("the server hung up");
    }

    /// <summary>Goes on with whatever has come, scenes and fights and other worlds, until nothing asks for anything.</summary>
    private async Task SettleAsync()
    {
        for (int left = 40; left > 0; left--)
        {
            bool asks = await PingAsync();
            if (_server.Server.Parts.Fights.Of(_me) is { } fight)
                await FightAsync(fight);
            else if (!asks && !await WatchAsync())
                return;
        }
    }

    /// <summary>Sits through a scene that ends by the clock of the server, for its client says nothing of its end.</summary>
    /// <returns>Whether there was one, after which something may have come.</returns>
    private async Task<bool> WatchAsync()
    {
        bool played = false;
        for (int left = 20; left > 0 && _server.Server.Parts.Residents.IsPlaying(_me); left--)
        {
            _server.Clock.Advance(LongestScene);
            await Task.Delay(10);
            played = true;
        }

        return played && !_server.Server.Parts.Residents.IsPlaying(_me);
    }

    private static readonly TimeSpan LongestScene = TimeSpan.FromMinutes(2);

    private async Task CommandAsync(string text)
    {
        string command = text.Split(' ', 2)[0];
        _commands[command] = _commands.GetValueOrDefault(command) + 1;
        await SayAsync("VicinityChatRequest", new WireWriter().Text(text));
        await SettleAsync();
    }

    // ---- moving about

    private async Task GoAsync(long world, int x, int y)
    {
        if (Here.World == world && (Here.X, Here.Y) == (x, y))
            return;
        await CommandAsync($".goto {world} {x} {y}");
        if (Here.World == world)
            return;
        bool past = false;
        foreach (Welcome welcome in _book.People.Welcomes.Where(each => each.World == world && each.Deed.Travel.Count > 0)) // its beginning, which takes one away until it is over
            foreach (System.Text.RegularExpressions.Match first in System.Text.RegularExpressions.Regex.Matches(welcome.Deed.When, @"not IsAchievementComplete\((\d+)\)"))
            {
                Finish(int.Parse(first.Groups[1].Value));
                past = true;
            }

        if (past)
            await CommandAsync($".goto {world} {x} {y}");
    }

    /// <summary>Goes to a cell, and back to it if what happened on arriving, such as a fight, has left it elsewhere.</summary>
    private async Task GoBesideAsync(long world, int x, int y)
    {
        const int near = 4;
        for (int left = 3; left > 0; left--)
        {
            await GoAsync(world, x, y);
            if (Here.World != world || Math.Abs(Here.X - x) <= near && Math.Abs(Here.Y - y) <= near)
                return;
        }
    }

    /// <summary>Goes to a world, wherever in it.</summary>
    private async Task GoAsync(long world)
    {
        if (Here.World == world)
            await GoAsync(_book.Quiet.World, _book.Quiet.X, _book.Quiet.Y);
        await CommandAsync($".goto {world}");
        if (Here.World == _book.Quiet.World && _book.Elements.Of(world).Values.FirstOrDefault() is { } thing)
            await GoAsync(world, thing.X, thing.Y);      // there is nothing in the middle of some
    }

    /// <summary>Goes beside a place and walks the last step to it.</summary>
    private async Task StepAsync(long world, int x, int y, int reach)
    {
        int around = Math.Min(reach, 30);
        Place? wanted = Enumerable.Range(-around, 2 * around + 1).SelectMany(dx => Enumerable.Range(-around, 2 * around + 1).Select(dy => (dx, dy)))
            .OrderBy(each => Math.Abs(each.dx) + Math.Abs(each.dy)).Select(each => _book.Maps.Nearest(world, x + each.dx, y + each.dy, 0)).FirstOrDefault(each => each is { } cell && StepFrom(cell) is not null)
            ?? _book.Maps.Nearest(world, x, y, Math.Max(reach, 1));
        if (wanted is not { } place)
        {
            Try($"no ground at {world} {x} {y}");
            return;
        }

        await GoAsync(world, place.X, place.Y);
        if (Here.World != world)
            return;                                      // something has happened on arriving
        if (StepFrom(Here) is not { } step)
        {
            Try($"no step to take at {Here}");
            return;
        }

        Place back = Here;
        await WalkAsync(back, step);
        if (Here.World != world || Holding || (Here.X, Here.Y) == (back.X, back.Y))
            return;
        await WalkAsync(Here, new Step((byte)((step.Direction + 4) % 8), (sbyte)-step.Rise));
    }

    /// <summary>Whether something is going on that walking would spoil.</summary>
    private bool Holding => _open != 0;

    private async Task WalkAsync(Place from, Step step)
    {
        var body = new WireWriter().Int(1);
        new WalkPath(from.X, from.Y, from.Altitude, [step]).Write(body);
        await SayAsync("WalkRequest", body);
        await SettleAsync();
    }

    private Step? StepFrom(Place from)
    {
        for (byte way = 1; way < 8; way += 2)
        {
            (int dx, int dy) = new Step(way, 0).Way;
            foreach (Ground ground in _book.Maps.At(from.World, from.X + dx, from.Y + dy))
                if (ground.Walkable && Math.Abs(ground.Altitude - from.Altitude) <= 2)
                    return new Step(way, (sbyte)(ground.Altitude - from.Altitude));
        }

        return null;
    }

    // ---- talking

    private int IndexOf(Npc npc) => _book.People.Npcs.Index().First(each => ReferenceEquals(each.Item, npc)).Index;

    private async Task<bool> AskAsync(Npc npc, long action)
    {
        await GoBesideAsync(npc.World, npc.X, npc.Y);
        if (Here.World != npc.World)
        {
            Try($"cannot stay with {npc.Kind} in {npc.World}: is in {Here.World}");
            return false;
        }

        MonsterAction? offer = _book.Monsters.GetValueOrDefault(npc.Kind)?.Actions.Where(each => each.Id == action).Select(each => (MonsterAction?)each).FirstOrDefault();
        if (offer is null)
            _notes.Add($"the client offers no talk with {npc.Kind}");
        else if (!Holds(offer.Value.When, npc) && !await ArrangeAsync(offer.Value.When, false, 2, npc))
        {
            Try($"the client offers {action} of {npc.Kind} at {npc.World} only when {offer.Value.When}");
            return false;
        }

        _open = 0;
        await SayAsync("NpcActionRequest", new WireWriter().Long(-1_000_001 - IndexOf(npc)).Long(action));
        await SettleAsync();
        Try($"{npc.Kind} at {npc.World} says {_open}");
        return true;
    }

    /// <summary>Goes on with the conversation that is open until a reply is said.</summary>
    private async Task<bool> SayAsync(int reply)
    {
        for (int left = 40; left > 0 && _open != 0; left--)
        {
            int at = _open;
            if (WayTo(at, reply) is not { } next)
            {
                Try($"dialog {at} does not come to reply {reply}{WhyNot(at, reply)}");
                return false;
            }

            _open = 0;
            if (next == reply && _justBefore is { } ready)
                ready();
            await SayAsync("DialogReplyRequest", new WireWriter().Int(at).Int(next));
            await SettleAsync();
            if (next == reply)
                return true;
        }

        return false;
    }

    /// <summary>What is seen to just before the reply that matters is said.</summary>
    private Action? _justBefore;

    /// <summary>The reply that goes from a dialog towards another reply by what can be said now.</summary>
    private int? WayTo(int dialog, int reply)
    {
        Dictionary<int, int> first = new() { [dialog] = 0 };
        Queue<int> left = new([dialog]);
        while (left.TryDequeue(out int at))
            foreach (DialogReply each in _book.Dialogs.GetValueOrDefault(at)?.Replies ?? [])
            {
                if (!Holds(each.Criterion))
                    continue;
                int begins = first[at] == 0 ? each.Id : first[at];
                if (each.Id == reply)
                    return begins;
                if (_book.People.Replies.TryGetValue(each.Id, out int next) && next != 0 && first.TryAdd(next, begins))
                    left.Enqueue(next);
            }

        return null;
    }

    /// <summary>Whether something holds for whoever talks to somebody.</summary>
    private bool Holds(string when, Npc? to)
    {
        PlayerQuestions now = Quests.QuestionsOf(_me)!;
        return Criterion.Holds(when, (name, given) => Answer(now, to, name, given));
    }

    private static double Answer(PlayerQuestions now, Npc? to, string name, IReadOnlyList<CriterionValue> given) => to is null ? now.Answer(name, given) : (name, given) switch
    {
        ("getinstanceid", _) => to.World,
        ("getx", [{ Text: "target" }]) => to.X,
        ("gety", [{ Text: "target" }]) => to.Y,
        ("hasstate", [var state, var level, { Text: "target" }]) => to.States.TryGetValue((int)state.Number, out int has) && has == (int)level.Number ? 1 : 0,
        _ => now.Answer(name, given),
    };

    /// <summary>What has to hold to come from a dialog to a reply, by the way with the fewest things that do not hold.</summary>
    private IReadOnlyList<string> ConditionsTo(int dialog, int reply, Npc? npc)
    {
        Dictionary<int, (int From, DialogReply By)?> before = new() { [dialog] = null };
        PriorityQueue<int, int> left = new([(dialog, 0)]);
        int Cost(DialogReply each) => Holds(each.Criterion, npc) ? 0 : Solve(each.Criterion, true, npc) is null ? 100_000 : 1000;
        while (left.TryDequeue(out int at, out int closed))
            foreach (var (each, cost) in (_book.Dialogs.GetValueOrDefault(at)?.Replies ?? []).Select(each => (each, Cost(each))).OrderBy(each => each.Item2))
            {
                if (each.Id == reply)
                {
                    List<string> all = [each.Criterion];
                    for (int back = at; before[back] is { } way; back = way.From)
                        all.Add(way.By.Criterion);
                    return [.. all.Where(condition => condition.Length > 0).Reverse()];
                }

                if (_book.People.Replies.TryGetValue(each.Id, out int next) && next != 0 && !before.ContainsKey(next))
                {
                    before[next] = (at, each);
                    left.Enqueue(next, closed + 1 + cost);
                }
            }

        return [];
    }

    /// <summary>What is in the way of a reply: a condition somewhere, or that nothing leads to the dialogs that have it.</summary>
    private string WhyNot(int dialog, int reply)
    {
        Dictionary<int, (int From, DialogReply By)?> before = new() { [dialog] = null };
        Queue<int> left = new([dialog]);
        while (left.TryDequeue(out int at))
            foreach (DialogReply each in _book.Dialogs.GetValueOrDefault(at)?.Replies ?? [])
            {
                if (each.Id == reply)
                {
                    string closed = Holds(each.Criterion) ? "" : each.Criterion;
                    for (int back = at; before[back] is { } way; back = way.From)
                        if (!Holds(way.By.Criterion))
                            closed = $"{way.By.Id}: {way.By.Criterion}";
                    return $" (closed by {closed})";
                }

                if (_book.People.Replies.TryGetValue(each.Id, out int next) && next != 0 && before.TryAdd(next, (at, each)))
                    left.Enqueue(next);
            }

        return $" (only in {string.Join(',', _book.Holders[reply])})";
    }

    /// <summary>Finds somebody who comes to a reply and says it.</summary>
    /// <param name="starting">Whether what others have done before may be arranged for it.</param>
    private async Task<bool> ReplyAsync(int reply, bool starting, int depth, Func<bool> done)
    {
        int[] holders = [.. _book.Holders[reply]];
        if (holders.Length == 0)
        {
            Try($"no dialog has reply {reply}");
            return false;
        }

        var ways = _book.People.Npcs.SelectMany(npc => _book.OpeningsOf(npc).Where(each => holders.Any(_book.From(each.Dialog).Contains))
            .Select(each => (Npc: npc, each.Action, each.Dialog, When: StoryBook.Both(each.When, string.Join(" and ", ConditionsTo(each.Dialog, reply, npc).Distinct().Select(condition => $"({condition})")))))).ToList();
        foreach (var way in ways.OrderByDescending(way => Holds(way.When, way.Npc)).ThenByDescending(way => way.Npc.World == Here.World).Take(6))
        {
            string when = way.When;
            if (!Holds(when, way.Npc))
            {
                await GoAsync(way.Npc.World, way.Npc.X, way.Npc.Y);
                if (!await ArrangeAsync(when, starting, depth, way.Npc))
                    Try($"{way.Npc.Kind} says {way.Dialog} only when {when}");
            }

            if (!await AskAsync(way.Npc, way.Action))
                continue;
            if (done())
                return true;
            if (_open == 0)
                Try($"{way.Npc.Kind} at {way.Npc.World} says nothing");
            else if (await SayAsync(reply) && done())
                return true;
        }

        foreach (Route route in _book.Routes.Where(route => route.Leaf.Dialog != 0 && holders.Any(_book.From(route.Leaf.Dialog).Contains)))
        {
            string own = string.Join(" and ", ConditionsTo(route.Leaf.Dialog, reply, null).Distinct().Select(condition => $"({condition})"));
            if (depth < 4 && !Holds(own))
                await ArrangeAsync(own, starting, depth + 1);
            if (depth < 4 && await SetOffAsync(route, starting, depth + 1, () => _open != 0 && holders.Any(_book.From(_open).Contains)) && await SayAsync(reply) && done())
                return true;
        }

        if (ways.Count == 0)
            Try($"nobody says what reply {reply} answers: {string.Join(',', holders)}");
        return done();
    }

    // ---- things

    /// <param name="goal">What is wanted of it: when it offers several things to do, the one that has to do with this.</param>
    /// <param name="asked">Which of the things to do with it, by the number the client says; null for whichever can be done.</param>
    private async Task UseAsync(long element, int goal = 0, int? asked = null, (int X, int Y)? from = null)
    {
        if (!_book.Where.TryGetValue(element, out var where))
        {
            Try($"there is no element {element}");
            return;
        }

        foreach (Reveal reveal in _book.People.Reveals.Where(each => each.Element == element && !Holds(each.When)).Take(1).ToList())
            if (_book.People.Reveals.Count(each => each.Element == element) == 1 && !await ArrangeAsync(reveal.When, false, 1))
                Try($"element {element} is only there when {reveal.When}");
        if (_book.People.Touches.FirstOrDefault(each => each.Element == element && goal != 0 && each.Deed.Goals.Contains(goal)) is { } way)
            await ComeToAsync(way);
        if (_book.People.Touches.FirstOrDefault(each => each.Element == element && Holds(each.When)) is { Deed.Speaker: not 0 and var guard })
            await PastTheGuardAsync(guard);
        await GoBesideAsync(where.World, from?.X ?? where.Element.X, from?.Y ?? where.Element.Y);
        if (Here.World != where.World)
        {
            Try($"cannot stay beside {element} in {where.World}: is in {Here.World}");
            return;
        }

        int number = StoryBook.NumberOf(where.Element);
        if (where.Element.Kind == ElementKind.Teleporter && _book.Teleporters.GetValueOrDefault(number) is { } door)
        {
            if (!door.Exits.Any(each => Holds(each.Criterion)) && door.Exits.Count > 0)
                await ArrangeAsync(door.Exits[0].Criterion, false, 1);
            TeleporterExit? exit = door.Exits.FirstOrDefault(each => Holds(each.Criterion));
            if (exit is null)
                Try($"no way through {element}: {door.Exits.FirstOrDefault()?.Criterion}");
            else
            {
                if (exit.Item > 0)
                    await ObtainAsync(exit.Item, Math.Max(1, (int)exit.Quantity), 3);
                // What leads on in a dungeon opens when its rooms are done: it beats them one after another.
                for (int left = 5; left > 0 && !_server.Server.Doors.Lets(_me, where.Element) && await HuntAsync(null, where.World, $"the way through {element}"); left--)
                    await GoAsync(where.World, where.Element.X, where.Element.Y);
                await SayAsync("TeleporterUseRequest", new WireWriter().Long(element).Int(exit.Id).Bool(false).Int(0));
            }

            await SettleAsync();
            return;
        }

        ActivableAction? action = where.Element.Kind == ElementKind.Activable && _book.Activables.GetValueOrDefault(number) is { } thing
            ? thing.Actions.FirstOrDefault(each => goal != 0 && each.Groups.Any(group => Holds(group.When) && group.Steps.Any(step => step.When.Contains($"({goal})") && Holds(step.When)))) ?? thing.Actions.FirstOrDefault(each => each.Groups.Any(group => Holds(group.When) && (group.Steps.Count == 0 || group.Steps.Any(step => Holds(step.When))))) ?? thing.Actions.FirstOrDefault(each => each.Groups.Count == 0) : null;
        if (asked is null && action is { Item: not 0 })
            await ObtainAsync(action.Item, Math.Max(1, action.Quantity), 3);
        if (action is { Kamas: > 0 })
            await CommandAsync($".kamas {action.Kamas}");
        await SayAsync("ElementActionRequest", new WireWriter().Long(element).Short((short)(asked ?? action?.Id ?? where.Element.Kind switch
        {
            ElementKind.Stool => 6, ElementKind.RiftEntrance => 11, ElementKind.LootChest => 22, _ => 0,
        })));
        if (where.Element.Kind == ElementKind.LootChest)
        {
            await PingAsync();                           // it has begun to open it
            _server.Clock.Ahead += TimeSpan.FromSeconds(20);
            await SayAsync("OccupationEndRequest", new WireWriter().Byte(OccupationEndRequest.Done).Short(Occupation.Drawing));
        }

        await SettleAsync();
        if (action?.Groups.SelectMany(group => group.Steps).Select(step => step.Delay).DefaultIfEmpty().Max() is { } delay && delay > TimeSpan.Zero)
        {
            await PingAsync();                           // it has begun to wait
            _server.Clock.Advance(delay + TimeSpan.FromSeconds(1));
            await Task.Delay(30);                        // and what comes of it is done by another hand
            await SettleAsync();
        }
    }

    /// <summary>A door that asks for having come by another one: that one is used first.</summary>
    private async Task ComeToAsync(Touch door)
    {
        foreach (System.Text.RegularExpressions.Match asks in System.Text.RegularExpressions.Regex.Matches(door.When, """GetAchievementVariable\("(\w+)"\) == (\d+)"""))
            if (long.Parse(asks.Groups[2].Value) is var number && Log.Variables.GetValueOrDefault(asks.Groups[1].Value) != number
                && _book.People.Touches.FirstOrDefault(each => each != door && each.Deed.Notes.TryGetValue(asks.Groups[1].Value, out long noted) && noted == number) is { } before)
            {
                await ComeToAsync(before);
                await UseAsync(before.Element, asked: before.Action);
            }
    }

    /// <summary>A guard of the airlocks is dealt with by his weakness: what he takes, who has to be paid for him, or what he is told.</summary>
    private async Task PastTheGuardAsync(int kind)
    {
        const int charm = 2, eliminate = 3, slipPast = 4, savhanna = 4043, skrapur = 4042;
        if (_book.People.Npcs.FirstOrDefault(each => each.Kind == kind && each.World == Here.World && Holds(each.When)) is not { } guard)
            return;
        int weakness = guard.States.Values.Single();
        await CommandAsync(".kamas 110000");
        if (weakness is charm or eliminate)
        {
            (int who, long talk, int reply) = weakness == charm ? (savhanna, 766L, 9003) : (skrapur, 765L, 9001);
            if (!await AskAsync(_book.People.Npcs.First(each => each.Kind == who && each.World == guard.World), talk) || !await SayAsync(reply))
                Try($"{who} does not sell it");
        }

        if (weakness is charm or eliminate or slipPast)
            await AskAsync(guard, weakness switch { charm => 775, eliminate => 773, _ => 785 });
        else if (await AskAsync(guard, weakness == 1 ? 786 : 787))
            await SayAsync(weakness == 1 ? guard.States.Keys.Single() switch { 4344 => 8800, 4345 => 8801, _ => 8803 } : 8796);
        await PingAsync();
        _server.Clock.Advance(TimeSpan.FromSeconds(21));                                       // the longest of the scenes
        await Task.Delay(30);
        await SettleAsync();
        if (Holds(guard.When))
            Try($"the guard with weakness {weakness} is still there");
    }

    /// <summary>Plant only seeds still present in the bags. Failed rolls can also consume a seed.</summary>
    private async Task<bool> SowNearbyAsync(int resource, Func<bool> done)
    {
        if (_server.Server.Fields is not { } fields || _me.Belongings is not { } bags)
            return false;
        var soil = from dx in Enumerable.Range(-4, 9)
                   from dy in Enumerable.Range(-4, 9)
                   where dx != 0 || dy != 0
                   let cell = Here with { X = Here.X + dx, Y = Here.Y + dy }
                   where fields.FloorAt(cell) is { } floor && fields.WouldGrow(resource, floor)
                   orderby Math.Abs(dx) + Math.Abs(dy)
                   select cell;
        foreach (Place cell in soil.Take(12))
        {
            var seeds = from item in bags.Bags.SelectMany(bag => bags.In(bag.Uid))
                        from action in _book.Items.GetValueOrDefault(item.Kind)?.Actions ?? []
                        where action.Kind == Jondo.Wakfu.Server.Items.ItemUses.Use.Seed
                            && action.Values is [_, _, _, var kind] && int.TryParse(kind, out int id) && id == resource
                        select (action.Id, item.Uid);
            if (seeds.FirstOrDefault() is not { Uid: not 0 } seed)
                break;
            await SayAsync("ItemUseRequest", new WireWriter().Int(seed.Id).Long(seed.Uid).Int(cell.X).Int(cell.Y));
            await PingAsync();
            _server.Clock.Ahead += TimeSpan.FromMilliseconds(CraftHandler.SeedTime(0, 0));
            await SayAsync("OccupationEndRequest", new WireWriter().Byte(OccupationEndRequest.Done).Short(Occupation.Planting));
            await SettleAsync();
            if (done())
                return true;
        }
        return false;
    }

    private async Task<bool> TrapNearbyAsync(IReadOnlyCollection<int> actions, Func<bool> done)
    {
        if (_server.Server.Parts.Population.Monsters is not { } groups)
            return false;
        var candidates = from pack in groups.With(Here)
                         where !pack.Fighting
                         from monster in pack.Monsters
                         from trap in monster.Kind.Collects
                         where !trap.Dead && actions.Contains(trap.Id) && !groups.IsSpent(monster, trap.Id)
                         orderby Math.Abs(monster.Place.X - Here.X) + Math.Abs(monster.Place.Y - Here.Y)
                         select (monster, trap);
        foreach (var (monster, trap) in candidates.Take(12).ToArray())
        {
            await GoAsync(monster.Place.World, monster.Place.X, monster.Place.Y);
            await SayAsync("MonsterCollectRequest", new WireWriter().Raw(new ProtoWriter().Number(1, trap.Id).Number(2, monster.Id).ToArray()));
            await PingAsync();
            _server.Clock.Ahead += TimeSpan.FromMilliseconds(trap.Milliseconds);
            await SayAsync("OccupationEndRequest", new WireWriter().Byte(OccupationEndRequest.Done).Short(Occupation.Trapping));
            await SettleAsync();
            if (done())
                return true;
        }
        return false;
    }

    /// <summary>Clears, digs out or cuts something as its client does, and waits for as long as it takes.</summary>
    private async Task<bool> HarvestAsync(long world, int collect, Func<bool> done)
    {
        if (_server.Server.Fields is not { } fields)
            return false;
        for (int left = 6; left > 0; left--)
        {
            if (await HarvestOnceAsync(fields, world, collect, done))
                return true;
            if (!fields.In(world).Any(each => each.Always > 0 && each.Step == Resource.Taken))
                return false;
            _server.Clock.Ahead += TimeSpan.FromMinutes(5);  // chance decides what comes out, and what the quests have in the ground is there again after a while
            _server.Clock.Advance(TimeSpan.FromSeconds(5));
            await Task.Delay(30);
        }

        return false;
    }

    /// <summary>The same with each of those that are there now, once.</summary>
    private async Task<bool> HarvestOnceAsync(ResourceFields fields, long world, int collect, Func<bool> done)
    {
        bool Gives(GrowingResource each) => each.Kind.Steps.GetValueOrDefault(each.Step)?.Any(one => one.Id == collect) == true;
        GrowingResource[] some = [.. fields.In(world).Where(Gives)];
        if (some.Length == 0)
            Try($"nothing in {world} is there for action {collect}");
        foreach (GrowingResource one in some)
        {
            Collect how = one.Kind.Steps[one.Step].First(each => each.Id == collect);
            if (how.Craft != 0 && how.Level > 1)
                continue;
            if (GalleryOf(one.Place) is > 0 and var beaten && Log.Variables.GetValueOrDefault("BontaGallery") < beaten && !await ArrangeAsync($"GetAchievementVariable(\"BontaGallery\") == {beaten}", false, 1)
                || !Holds(how.When) && !await ArrangeAsync(how.When, false, 1))
                continue;
            Place? beside = new[] { (1, 0), (-1, 0), (0, 1), (0, -1) }.Select(each => _book.Maps.Nearest(world, one.Place.X + each.Item1, one.Place.Y + each.Item2, 0)).FirstOrDefault(each => each is not null);
            if (beside is not { } cell)
                continue;
            await GoAsync(world, cell.X, cell.Y);
            if ((Here.X, Here.Y) != (cell.X, cell.Y))
                await GoAsync(world, cell.X, cell.Y);
            await SayAsync("CollectRequest", new WireWriter().Raw(new ProtoWriter().Number(1, collect).Number(2, one.Place.X).Number(3, one.Place.Y).ToArray()));
            await PingAsync();
            _server.Clock.Ahead += TimeSpan.FromMilliseconds(how.Craft == 0 ? how.Milliseconds : Math.Max(how.Milliseconds, CraftHandler.SeedTime(0, 0)));
            await SayAsync("OccupationEndRequest", new WireWriter().Byte(OccupationEndRequest.Done).Short(Occupation.Collecting));
            await SettleAsync();
            if (done())
                return true;
        }

        return done();
    }

    /// <summary>How many of the fights of the gallery of Bonta come before each of its heaps of rubble.</summary>
    private static int GalleryOf(Place heap) => (heap.World, heap.X) switch { (713, 11) => 1, (713, 18) => 2, (713, 29) => 3, _ => 0 };

    /// <summary>Prays at the altar of the Almanax: once, and once more on the day that the last of so many is for.</summary>
    private async Task<bool> PrayAsync(QuestGoal goal, Func<bool> done)
    {
        const long prays = 230;
        Npc altar = _book.People.Npcs.First(npc => npc.Kind == Residents.AlmanaxAltar);
        await AskAsync(altar, prays);
        if (done() || goal.Wanted <= 1 || Log.Progress.GetValueOrDefault(goal.Id) == 0)
            return done();
        _notes.Add($"goal {goal.Id}: it prayed once and once more, the other days of the {goal.Wanted} counted");
        Log.Progress[goal.Id] = goal.Wanted - 1;
        (Log.Started[QuestHandler.Almanax], Log.Finished[QuestHandler.Almanax]) = (1, 1);
        await AskAsync(altar, prays);
        return done();
    }

    // ---- what our stories do

    /// <summary>Sets a deed off, having made ready what it asks for.</summary>
    private async Task<bool> SetOffAsync(Route route, bool starting, int depth, Func<bool> done)
    {
        if (!Holds(route.When) && !await ArrangeAsync(route.When, starting, depth))
            Try($"{route} asks for {route.When}");
        foreach (var (item, quantity) in route.Takes)
            await ObtainAsync(item, quantity, depth);
        if (route.Pays > 0)
            await CommandAsync($".kamas {route.Pays}");
        _loses = route.Loses;
        try
        {
            switch (route.What)
            {
                case int reply:
                    return await ReplyAsync(reply, starting, depth, done);
                case Welcome welcome:
                    await GoAsync(welcome.World);
                    break;
                case Snare { Emote: 0 } snare:
                    await StepAsync(snare.World, snare.X, snare.Y, snare.Reach);
                    break;
                case Snare snare:
                    await GoAsync(snare.World, snare.X, snare.Y);
                    await EmoteAsync(snare.Emote);
                    break;
                case Touch touch:
                    await UseAsync(touch.Element, asked: touch.Action);
                    break;
                case ItemTouch use:
                    await ObtainAsync(use.Item, 1, depth);
                    if (_book.Items[use.Item].Actions is [var first, ..] && _me.Belongings!.Bags.SelectMany(bag => _me.Belongings.In(bag.Uid)).FirstOrDefault(each => each.Kind == use.Item) is { } held)
                        await SayAsync("ItemUseRequest", new WireWriter().Int(first.Id).Long(held.Uid));
                    await SettleAsync();
                    break;
                case (Npc npc, long action):
                    await AskAsync(npc, action != StoryBook.OfTalk ? action : _book.OffersOf(npc).OrderByDescending(offer => Holds(offer.When, npc)).First().Action);
                    break;
                case Feat { What: "fight" } feat:
                    if (_book.Rifts.Contains(feat.World))
                    {
                        await CommandAsync($".goto {feat.World}");
                        await UseAsync(_book.ActivableElements.First(each => each.World == feat.World).Element.Id);
                        break;
                    }

                    await HuntAsync(feat.Monsters.Count > 0 ? feat.Monsters : null, feat.World != 0 ? feat.World : _book.Areas[0].World, "a feat");
                    break;
                case Feat feat:
                    if (feat.World != 0)
                        await CommandAsync($".goto {feat.World}");
                    _skipped.Add($"generic: a challenge in {feat.World}");
                    await _server.Server.Parts.Residents.DoneAsync(_me, feat.What);
                    await SettleAsync();
                    break;
            }
        }
        finally
        {
            _loses = false;
        }

        if (!done())
            Try($"{route} did not do it");
        return done();
    }

    /// <summary>What it goes looking for one by one.</summary>
    private const int MostPiles = 12;

    private async Task EmoteAsync(int emote)
    {
        if (!Holds($"HasEmote({emote})"))
        {
            await Quests.LearnEmoteAsync(_me, emote);
            _notes.Add($"emote {emote} was learnt");
        }

        await SayAsync("EmoteRequest", new WireWriter().Int(emote).Long(0));
        await SettleAsync();
    }

    /// <summary>Gets something on it: by what a story gives, or else from the staff.</summary>
    private async Task ObtainAsync(int item, int quantity, int depth)
    {
        if (_me.Belongings!.Count(item) >= quantity)
            return;
        if (depth < 3)
        {
            foreach (Route route in _book.Routes.Where(route => route.Leaf.Gives.ContainsKey(item)).Where(route => route.When.Length > 0 && Holds(route.When)).Take(4).ToList())
                if (await SetOffAsync(route, false, depth + 1, () => _me.Belongings!.Count(item) >= quantity))
                    return;
            foreach (var (element, _) in _book.ItemThings[item].Where(each => each.When.Contains("Achievement") && Holds(each.When)).Take(3).ToList())
            {
                await UseAsync(element.Id);
                if (_me.Belongings!.Count(item) >= quantity)
                    return;
            }

            if (_book.Piles[item].Any() && quantity <= MostPiles)
                foreach (WorldElement pile in _book.Piles[item].ToList())
                {
                    await UseAsync(pile.Id);
                    if (_me.Belongings!.Count(item) >= quantity)
                        return;
                }

            if (_book.People.Finds.FirstOrDefault(find => find.Item == item && Holds(find.When)) is { } found)
                for (int left = 4; left > 0; left--)
                {
                    if (!await HuntAsync(found.Monsters, 0, $"item {item}"))
                        break;
                    if (_me.Belongings!.Count(item) >= quantity)
                        return;
                }
        }

        _notes.Add(_book.Sources.Contains(item) ? $"item {item} from the staff" : $"item {item} HAS NO SOURCE");
        await CommandAsync($".item {item} {quantity - _me.Belongings.Count(item)}");
        if (_me.Belongings.Count(item) < quantity)
            Try($"cannot have {quantity} of item {item}");
    }

    // ---- beginning

    private async Task<bool> StartAsync()
    {
        if (Started)
            return true;
        QuestHandler quests = Quests;
        ILookup<int, int> after = _book.Quests.After;
        int before = after.Where(each => each.Contains(_quest.Id)).Select(each => each.Key).FirstOrDefault(each => !System.Text.RegularExpressions.Regex.IsMatch(_quest.When, $@"(not|!)\s*IsAchievementComplete\({each}\)"));
        if (!Holds(_quest.When) && !await ArrangeAsync(_quest.When, true, 0))
            Try($"it asks for {_quest.When}");
        if (_book.Quests.Before(_quest.Id) is > 0 and var follows)
            Finish(follows);
        if (QuestBook.Waits.TryGetValue(_quest.Id, out int waits))
            Finish(waits);
        foreach (int lower in _book.Quests.LowerRanks(_quest.Id))
            Finish(lower);
        await SettleAsync();
        if (Started)
            return true;

        foreach (Route route in _book.ToQuest[_quest.Id].OrderByDescending(route => Holds(route.When)).Take(6))
            if (await SetOffAsync(route, true, 0, () => Started))
                return true;
        foreach (int reply in _book.Quests.Content.Starts.Where(each => each.Value == _quest.Id).Select(each => each.Key).Take(6))
            if (await ReplyAsync(reply, true, 0, () => Started))
                return true;
        foreach (Route route in _book.Routes.Where(route => route.Leaf.OneOf == _quest.Category && _quest.Category != 0).Take(6))
        {
            if (route.Leaf.ShareHunt)
            {
                // Starting the other hunts would close the category in the client's dialog.
                // Replay this one on its own day, on the test clock only.
                var pool = _book.Quests.Quests.Values.Where(q => q.Category == _quest.Category).ToArray();
                var now = _server.Clock.GetUtcNow();
                int day = Enumerable.Range(0, pool.Length).FirstOrDefault(
                    offset => QuestHandler.DailyHunt(pool, now.AddDays(offset)) == _quest.Id, -1);
                if (day < 0) continue;
                _server.Clock.Ahead += TimeSpan.FromDays(day);
                _notes.Add($"daily hunt {_quest.Id} on test day +{day}");
                if (await SetOffAsync(route, true, 0, () => Started))
                    return true;
                continue;
            }
            _justBefore = () =>
            {
                foreach (Quest other in _book.Quests.Quests.Values.Where(each => each.Category == _quest.Category && each != _quest))
                    (Log.Started[other.Id], Log.Finished[other.Id]) = (1, 1); // so that chance leaves only this one
            };
            bool given = await SetOffAsync(route, true, 0, () => Started);
            _justBefore = null;
            if (given)
                return true;
        }

        foreach (var (element, when) in _book.QuestThings[_quest.Id].Take(4))
        {
            if (!Holds(when))
                await ArrangeAsync(when, true, 0);
            await UseAsync(element.Id);
            if (Started)
                return true;
        }

        foreach (var (element, when) in _book.Boards[_quest.Category].Take(3))
        {
            if (!Holds(when))
                await ArrangeAsync(when, true, 0);
            await GoAsync(_book.Where[element.Id].World, element.X, element.Y);
            await SayAsync("QuestTakeRequest", new WireWriter().Int(_quest.Id).Long(_me.Character!.Id).Bool(true));
            await SettleAsync();
            if (Started)
                return true;
        }

        const int givesQuest = 18;
        foreach (Item item in _book.Items.Values.Where(each => each.Actions.Any(action => action.Kind == givesQuest && string.Join(' ', action.Values).Split('[', ']', '"', ' ', ',').Contains(_quest.Id.ToString()))).Take(2))
        {
            await ObtainAsync(item.Id, 1, 0);
            if (_me.Belongings!.Bags.SelectMany(bag => _me.Belongings.In(bag.Uid)).FirstOrDefault(each => each.Kind == item.Id) is { } own)
                await SayAsync("ItemUseRequest", new WireWriter().Int(item.Actions.First(action => action.Kind == givesQuest).Id).Long(own.Uid));
            await SettleAsync();
            if (Started)
                return true;
            Try($"item {item.Id} does not give it");
        }

        if (before != 0 && !_book.Quests.Quests.ContainsKey(before))
            Try($"it comes after {before}, which the client no longer has");
        else if (before != 0)
        {
            int[] had = [.. Log.Started.Keys];
            Log.Finished.Remove(before);
            Log.Started.TryAdd(before, 1);
            await quests.FinishAsync(_me, _book.Quests.Quests[before]);
            await SettleAsync();
            if (Started)
                return true;
            Try($"it does not come after {before}{(Log.Started.Keys.Except(had).Where(each => _quest.When.Contains($"({each})")).ToArray() is { Length: > 0 } twins ? $": {string.Join(',', twins)} comes instead, only one of them can be had" : "")}");
        }

        // What another quest opens comes by itself, wherever one is, once what it asks for is done.
        if (_book.Quests.Owed.Any(each => each.Quest == _quest) && _me.Character is { } here)
        {
            if (!Holds(_quest.When))
                await ArrangeAsync(_quest.When, true, 0);
            await quests.ArrivedAsync(_me);
            await SettleAsync();
            if (Started)
                return true;
            Try($"it does not come by itself at {here.Place.World} once {_quest.When} holds");
        }

        if (_book.Quests.Around.SelectMany(each => each).Where(each => each.Quest == _quest).Select(each => each.Place).ToArray() is [var place, ..])
        {
            await StepAsync(place.World, place.X, place.Y, 10);
            if (Started)
                return true;
            Try($"it does not begin at {place.World} {place.X} {place.Y}");
        }

        if (_tried.Count == 0)
            Try("nobody gives it");
        return false;
    }

    // ---- goals

    private async Task<bool> ReachAsync(QuestGoal goal, int depth)
    {
        bool Done() => Log.Goals.Contains(goal.Id) || Finished;
        if (Done())
            return true;
        if (depth > 3 || !_trying.Add(goal.Id))
            return false;
        try
        {
            if (!Holds(goal.Before) && !await ArrangeAsync(goal.Before, false, depth + 1))
            {
                Try($"goal {goal.Id} waits for {goal.When}");
                return false;
            }

            return Done() || await ReachNowAsync(goal, depth, Done);
        }
        finally
        {
            _trying.Remove(goal.Id);
        }
    }

    private async Task<bool> ReachNowAsync(QuestGoal goal, int depth, Func<bool> done)
    {
        GoalContent? how = _book.Quests.Content.Goals.GetValueOrDefault(goal.Id);
        foreach (var (item, quantity) in how?.Items ?? new Dictionary<int, int>())
            await ObtainAsync(item, quantity, depth);
        if (done())
            return true;
        if (goal.Id is QuestHandler.Prayer or QuestHandler.Prayers && await PrayAsync(goal, done))
            return true;
        if (StoryBook.Digs.TryGetValue(goal.Id.ToString(), out var dig) && await HarvestAsync(dig.World, dig.Collect, done))
            return true;
        if (StoryBook.Devices.TryGetValue(goal.Id, out var device))
        {
            await UseAsync(device.Element, from: (device.X, device.Y));
            if (done())
                return true;
            Try($"using {device.Element} did not do it");
        }

        foreach (Route route in _book.ToGoal[goal.Id].OrderByDescending(route => Holds(route.When)).Take(8))
            if (await SetOffAsync(route, false, depth, done))
                return true;
        foreach (int reply in _book.Quests.Content.Ends.Where(each => each.Value == goal.Id).Select(each => each.Key).Take(8))
            if (await ReplyAsync(reply, false, depth, done))
                return true;
        foreach (var (element, when) in _book.ByScript[goal.Id].OrderByDescending(each => Holds(each.When)).Take(5))
        {
            if (!Holds(when) && !await ArrangeAsync(when, false, depth))
                Try($"element {element.Id} asks for {when}");
            await UseAsync(element.Id, goal.Id);
            if (done())
                return true;
            Try($"using {element.Id} did not do it");
        }

        if (how is not null && await FulfilAsync(goal, how, depth, done))
            return true;
        if (how is null && await HuntCountersAsync(goal, done))
            return true;
        foreach (int chest in goal.Names.Select(name => _book.Quests.Content.Counters.GetValueOrDefault(name)).OfType<CounterContent>().SelectMany(each => each.Chest))
            foreach (WorldElement element in _book.Chests[chest])
            {
                if (_book.ChestKinds.GetValueOrDefault(chest) is { Item: > 0 } asks)
                    await ObtainAsync(asks.Item, asks.Quantity, depth);
                await UseAsync(element.Id);
                await SettleAsync();
                if (done())
                    return true;
            }

        if (goal.Names.Select(name => _book.Quests.Content.Counters.GetValueOrDefault(name)).OfType<CounterContent>().Any())
            return await SkipAsync(goal, "counted");
        if (how is null && !_book.ToGoal[goal.Id].Any() && !_book.ByScript[goal.Id].Any() && !_book.Quests.Content.Ends.Values.Contains(goal.Id))
            Try($"nothing does goal {goal.Id}");
        return done();
    }

    private async Task<bool> FulfilAsync(QuestGoal goal, GoalContent how, int depth, Func<bool> done)
    {
        foreach (int kind in how.Talk)
        {
            (int X, int Y, int Altitude, long World)[] places = [.. goal.Places];
            Npc[] people = [.. _book.People.Npcs.Where(npc => npc.Kind == kind)];
            if (people.Length == 0)
                Try($"there is nobody of kind {kind}");
            foreach (Npc npc in people.OrderBy(npc => places.Where(place => place.World == npc.World).Select(place => Math.Abs(place.X - npc.X) + Math.Abs(place.Y - npc.Y)).DefaultIfEmpty(100_000).Min()).Take(3))
            {
                (long action, string when) = _book.OffersOf(npc).OrderByDescending(offer => Holds(offer.When, npc)).First();
                if (!Holds(when, npc))
                {
                    await GoAsync(npc.World, npc.X, npc.Y);
                    if (!await ArrangeAsync(when, false, depth, npc))
                    {
                        Try($"the client offers nothing to do with {kind} at {npc.World} but when {when}");
                        continue;
                    }
                }

                await AskAsync(npc, action);
                if (done())
                    return true;
                Try($"talking to {kind} at {npc.World} did not do it");
            }
        }

        foreach (long element in how.Use.Take(5))
        {
            await UseAsync(element);
            if (done())
                return true;
            int times = goal.Wanted is > 0 and var many ? many : how.Times;
            if (times > 1 && Log.Progress.GetValueOrDefault(goal.Id) > 0)
            {
                _notes.Add($"goal {goal.Id}: {element} was used once and once more, the others of the {times} counted");
                Log.Progress[goal.Id] = times - 1;
                // On another day, for what only counts once in each.
                foreach (int daily in Log.Finished.Keys.Where(each => _book.Quests.Quests.GetValueOrDefault(each)?.Period > TimeSpan.Zero).ToList())
                    (Log.Started[daily], Log.Finished[daily]) = (1, 1);
                await UseAsync(element);
                if (done())
                    return true;
            }

            Try($"using {element} did not do it");
        }

        if (how.Reach > 0)
            foreach (var place in goal.Places.Take(5))
            {
                await StepAsync(place.World, place.X, place.Y, how.Reach);
                if (done())
                    return true;
                Try($"being at {place.World} {place.X} {place.Y} did not do it");
            }

        if (how.World != 0)
        {
            await GoAsync(how.World);
            if (done())
                return true;
            Try($"coming to {how.World} did not do it");
        }

        if (how.Leave)
        {
            await GoAsync(_book.Quiet.World, _book.Quiet.X, _book.Quiet.Y);
            if (done())
                return true;
            Try("leaving did not do it");
        }

        foreach (int emote in how.Emote.Take(1))
        {
            await EmoteAsync(emote);
            if (done())
                return true;
            Try($"emote {emote} did not do it");
        }

        bool plain = how is { Stasis: 0, Competitive: false, Steles: 0 };
        _atItsLevel = how.AtLevel > 0;
        if (how.Kill.Count > 0 && plain || how.Dungeon != 0 && plain)
        {
            int wanted = goal.Wanted is > 0 and var said ? said : how.Times;
            for (int left = 4; left > 0 && !done(); left--)
            {
                int had = Log.Progress.GetValueOrDefault(goal.Id);
                if (!await HuntAsync(how.Kill.Count > 0 ? how.Kill : null, goal.Places.FirstOrDefault().World, $"goal {goal.Id}", how.Kill.Count > 0 ? 0 : how.Dungeon, how.KillTerritories, how.AtLevel, how.Guest) || done())
                    break;
                if (Log.Progress.GetValueOrDefault(goal.Id) <= had)
                {
                    Try(how.Kill.Count == 0 ? $"dungeon {how.Dungeon} did not credit goal {goal.Id}" : $"beating {string.Join(',', how.Kill.Take(4))} does not count");
                    break;
                }

                if (wanted > 6 && Log.Progress[goal.Id] < wanted - 1)
                {
                    _notes.Add($"goal {goal.Id}: some of the {wanted} beaten, the others counted");
                    Log.Progress[goal.Id] = wanted - 1;
                }
            }

            if (done())
                return true;
        }

        foreach (int ended in how.Quest != 0 ? [how.Quest] : how.AllQuests.Count > 0 ? how.AllQuests : how.AnyQuest.Take(1).ToArray())
            if (_book.Quests.Quests.GetValueOrDefault(ended) is { } other)
            {
                _notes.Add($"quest {other.Id} was taken for done");
                await EndAsync(other);
                if (done())
                    return true;
                Try($"ending quest {other.Id} did not do it");
            }

        if (how.Make.Count > 0 && await CraftAsync(how, depth, done))
            return true;

        if (plain && how.Level is > 0 and <= Experience.MaxLevel)
        {
            // Supply the level as a prerequisite. Only the server can credit the walk or victory.
            if (Experience.LevelAt(_me.Character!.Experience) < how.Level)
            {
                _me.Character = _me.Character with { Experience = Experience.Of(how.Level) };
                _server.Store.Save(_me.Character);
                _notes.Add($"level {how.Level} supplied for goal {goal.Id}");
            }

            if (!how.Win)
                await StepAsync(Here.World, Here.X, Here.Y, 1);
            else if (_book.Areas.FirstOrDefault(area => area.Groups > 0 && area.Monsters.Count > 0) is { } area)
                await HuntAsync(null, area.World, $"level goal {goal.Id}");
            if (done())
                return true;
        }

        foreach (int act in how.Act)
        {
            var found = _book.ActivableElements.FirstOrDefault(each => _book.Activables[StoryBook.NumberOf(each.Element)].Actions.Any(action => action.Id == act));
            if (found.Element.Id == 0)
                continue;
            if (_book.Activables[StoryBook.NumberOf(found.Element)].Actions.First(action => action.Id == act) is { Item: not 0 } asks)
                await ObtainAsync(asks.Item, Math.Max(1, asks.Quantity), depth);
            await UseAsync(found.Element.Id, asked: act);
            await SettleAsync();
            if (done())
                return true;
            Try($"doing {act} with {found.Element.Id} did not do it");
        }

        foreach (int thing in how.Item.Take(2))
        {
            await ObtainAsync(thing, 1, depth);
            if (_me.Belongings!.Bags.SelectMany(bag => _me.Belongings.In(bag.Uid)).FirstOrDefault(each => each.Kind == thing) is { } own)
                await (_book.Items[thing].Actions is [var first, ..]
                    ? SayAsync("ItemUseRequest", new WireWriter().Int(first.Id).Long(own.Uid))
                    : SayAsync("ItemEffectsRequest", new WireWriter().Long(own.Uid).Bool(false)));   // what is eaten or drunk
            await SettleAsync();
            if (done())
                return true;
            Try($"using {thing} did not do it");
        }

        foreach (var (thing, many) in how.Hold)
        {
            await ObtainAsync(thing, many, depth);
            await SettleAsync();
            if (done())
                return true;
            Try($"having {many} of {thing} did not do it");
        }

        foreach (int thing in how.Get.Take(2))
        {
            await ObtainAsync(thing, _me.Belongings!.Count(thing) + 1, depth);
            await SettleAsync();
            if (done())
                return true;
            Try($"getting {thing} did not do it");
        }

        foreach (int part in how.Merge.Take(3))
        {
            if (_book.Items.GetValueOrDefault(part)?.Actions.FirstOrDefault(each => each.Kind == StoryBook.JoinsInto) is not { Values: [var many, ..] } join || !int.TryParse(many, out int needed))
                continue;
            await ObtainAsync(part, needed, depth);
            if (goal.Places.FirstOrDefault().World is not 0 and var there && Here.World != there)
                await GoAsync(there, goal.Places.First().X, goal.Places.First().Y);
            if (_me.Belongings!.Bags.SelectMany(bag => _me.Belongings.In(bag.Uid)).FirstOrDefault(each => each.Kind == part) is { } own)
                await SayAsync("ItemUseRequest", new WireWriter().Int(join.Id).Long(own.Uid));
            await SettleAsync();
            if (done())
                return true;
            Try($"joining {needed} of {part} did not do it");
        }

        foreach (int resource in how.Plant)
            if (await SowNearbyAsync(resource, done))
                return true;

        if (how.Gather.Count > 0)
        {
            if (await TrapNearbyAsync(how.Gather, done))
                return true;
            // Some tutorial goals have no waypoint. Use the current field in that case.
            foreach (long world in goal.Places.Select(place => place.World).DefaultIfEmpty(Here.World).Distinct().Take(2))
                foreach (int action in how.Gather.Distinct())
                    for (int left = Math.Max(1, how.Times); left > 0; left--)
                        if (await HarvestAsync(world, action, done))
                            return true;
            _notes.Add($"goal {goal.Id}: harvest {string.Join(',', how.Gather)} incomplete in {Here.World}");
        }

        if (how.Collect.Count + how.Make.Count + how.Gather.Count + how.Plant.Count + how.Challenge.Count + how.Merge.Count > 0 || how.Level > 0 || !plain)
            return await SkipAsync(goal, how.Level > 0 ? "level" : !plain ? "dungeon rules" : how.Challenge.Count > 0 ? "challenge" : how.Gather.Count > 0 ? "harvest" : how.Plant.Count > 0 ? "plant" : "craft");
        return false;
    }

    /// <summary>Try a known recipe at a matching workstation and let the server award the goal.</summary>
    private async Task<bool> CraftAsync(GoalContent how, int depth, Func<bool> done)
    {
        foreach (Recipe recipe in how.Make.SelectMany(item => _book.Recipes[item]).DistinctBy(recipe => recipe.Id)
            .Where(recipe => recipe.Level <= Quests.CraftLevelOf(_me, recipe.Craft) && Holds(recipe.When)).OrderByDescending(recipe => recipe.Luck).Take(3))
        {
            bool Fits(WorldElement element) => element.Kind == ElementKind.CraftTable
                && _book.Tables.GetValueOrDefault(StoryBook.NumberOf(element)) is { } table && table.Craft == recipe.Craft
                && (table.Recipes.Count == 0 || table.Recipes.Contains(recipe.Id));
            foreach (var (world, element) in _book.Where.Values.Where(each => Fits(each.Element)).Take(2))
            {
                foreach (var (item, quantity) in recipe.Ingredients)
                    await ObtainAsync(item, quantity, depth);
                if (done())
                    return true;
                await GoAsync(world, element.X, element.Y);
                if (Here.World != world)
                    continue;
                _making = null;
                await SayAsync("MakeRequest", new WireWriter().Long(element.Id).Int(recipe.Id).Int(1));
                await PingAsync();
                if (_making != (element.Id, recipe.Id))
                    continue;
                _server.Clock.Ahead += TimeSpan.FromMilliseconds(recipe.Milliseconds);
                await SayAsync("OccupationEndRequest", new WireWriter().Byte(OccupationEndRequest.Done).Short(Occupation.Making));
                await SettleAsync();
                if (done())
                    return true;
            }
        }
        return false;
    }

    /// <summary>Another quest is taken for done.</summary>
    private async Task EndAsync(Quest other)
    {
        Log.Started.TryAdd(other.Id, 1);
        Log.Goals.UnionWith(other.Goals.Select(goal => goal.Id));
        await Quests.FinishAsync(_me, other);
        await SettleAsync();
    }

    /// <summary>Has the server count a goal of those that every quest has, which other tests are for.</summary>
    private async Task<bool> SkipAsync(QuestGoal goal, string why)
    {
        if (!_forced.Add(goal.Id))
            return false;
        for (int left = Math.Max(goal.Wanted, _book.Quests.Content.Goals.GetValueOrDefault(goal.Id)?.Times ?? 1); left > 0 && !Log.Goals.Contains(goal.Id); left--)
            await Quests.DoneAsync(_me, [goal.Id]);
        await SettleAsync();
        if (Log.Goals.Contains(goal.Id) || Finished)
        {
            _skipped.Add($"generic: {goal.Id} {why}");
            return true;
        }

        Try($"goal {goal.Id} ({why}) cannot be counted");
        return false;
    }

    /// <summary>Does whatever the stories have ready for the quest as it is now, once each.</summary>
    private async Task<bool> LookAroundAsync()
    {
        string[] names = [$"({_quest.Id})", .. _quest.Goals.Select(goal => $"({goal.Id})")];
        foreach (Route route in _book.Routes.Where(route => route.What is not int && route.When.Length > 0 && names.Any(route.When.Contains)).DistinctBy(route => route.What).ToList())
        {
            if (!Holds(route.When) || !_looked.Add(route.What))
                continue;
            string before = State();
            await SetOffAsync(route, false, 1, () => State() != before);
            if (State() != before)
            {
                _notes.Add($"found by looking around: {route}");
                return true;
            }
        }

        return false;
    }

    private readonly HashSet<object> _looked = [];

    private string State() => $"{Log.Goals.Count} {Log.Finished.Count} {string.Join(',', Log.Variables.Select(each => $"{each.Key}={each.Value}"))}";
}
