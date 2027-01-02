using System.Runtime.CompilerServices;
using System.Text.Json;
using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Protocol.Wire;
using Jondo.Wakfu.Server.Crafts;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.Quests;

namespace Jondo.Wakfu.Server.World;

/// <summary>Somebody to talk to: its kind and its words are the client's, its place is ours.</summary>
/// <param name="Dialog">What it says when there is nothing better; 0 is nothing.</param>
public sealed record Npc(string Name, int Kind, long World, int X, int Y, short Altitude, byte Direction, int Dialog)
{
    public string When { get; init; } = "";

    /// <summary>What it begins with when their conditions hold, the first ones before the others.</summary>
    public IReadOnlyList<int> Dialogs { get; init; } = [];

    /// <summary>What it begins with for each of the things the client offers to do with it.</summary>
    public IReadOnlyDictionary<long, int> Actions { get; init; } = new Dictionary<long, int>();

    /// <summary>What happens with each of the things the client offers to do with it that are not talking.</summary>
    public IReadOnlyDictionary<long, Deed> Acts { get; init; } = new Dictionary<long, Deed>();

    /// <summary>A scripted encounter in place of the usual dialogue while its condition holds.</summary>
    public Deed? OnTalk { get; init; }

    /// <summary>What it says instead when something of ours holds; the first one that does.</summary>
    public IReadOnlyList<Saying> Says { get; init; } = [];

    /// <summary>The states of the client it is in, each with its level: what can be done with somebody, or answered to it, may ask for them.</summary>
    public IReadOnlyDictionary<int, int> States { get; init; } = new Dictionary<int, int>();

    internal bool IsOn(Place cell) => (World, X, Y) == (cell.World, cell.X, cell.Y);

    /// <summary>Whether it is the same one as another, about the same place.</summary>
    internal bool IsWhere(Npc other) => Kind == other.Kind && World == other.World && Math.Max(Math.Abs(X - other.X), Math.Abs(Y - other.Y)) <= 12;
}

/// <summary>What somebody says when a condition holds, in the client's own words.</summary>
public sealed record Saying(int Dialog, string When);

/// <summary>What happens when something is said, besides what follows.</summary>
public sealed record Deed
{
    /// <summary>What has to hold for it to happen, in the client's own words, and what happens otherwise.</summary>
    public string When { get; init; } = "";
    public Deed? Instead { get; init; }

    /// <summary>What the player has to have on it and loses, without which nothing of this happens; and what it gets: how many of each item.</summary>
    public IReadOnlyDictionary<int, int> Takes { get; init; } = new Dictionary<int, int>();
    public IReadOnlyDictionary<int, int> Gives { get; init; } = new Dictionary<int, int>();

    /// <summary>The kamas it costs, without which nothing of this happens either.</summary>
    public int Pays { get; init; }

    /// <summary>The goals it fulfils and the quests it gives.</summary>
    public IReadOnlyList<int> Goals { get; init; } = [];
    public IReadOnlyList<int> Quests { get; init; } = [];

    /// <summary>Whether they are hunts: each of a party is given those of its own level, and all the same one of the category below.</summary>
    public bool ShareHunt { get; init; }

    /// <summary>The category of the client's quests of which it gives one, any of those that the player may have; 0 is none.</summary>
    public int OneOf { get; init; }

    /// <summary>What it leaves noted of the player, by names of ours, for the conditions of others: they ask with <c>GetAchievementVariable("name")</c>.</summary>
    public IReadOnlyDictionary<string, long> Notes { get; init; } = new Dictionary<string, long>();

    /// <summary>What is left to chance: a note gets a number from one to this one, unless it has one already.</summary>
    public IReadOnlyDictionary<string, int> Lots { get; init; } = new Dictionary<string, int>();

    /// <summary>The states of the client that the player gets, at that level or at the next one when it has it already, and those that it loses.</summary>
    public IReadOnlyDictionary<int, int> Raises { get; init; } = new Dictionary<int, int>();
    public IReadOnlyList<int> Sheds { get; init; } = [];

    /// <summary>What begins to be said, by nobody there; 0 is nothing.</summary>
    public int Dialog { get; init; }

    /// <summary>The kind of people who say it, when the client does not know it.</summary>
    public int Speaker { get; init; }

    /// <summary>A moment of a scene of the client: the number of the scene and that of the moment.</summary>
    public IReadOnlyList<int> Scene { get; init; } = [];

    /// <summary>The kinds of people it has to know its own ones of.</summary>
    public IReadOnlyList<int> Cast { get; init; } = [];

    /// <summary>Use the living group of this leader for the cast, in the same instance as the player.</summary>
    public int CastGroup { get; init; }
    /// <summary>Some client scripts signal completion with a different event from the one that began the scene.</summary>
    public int SceneEnd { get; init; }
    /// <summary>For scenes that run on a fixed timeline without a client completion event.</summary>
    public int SceneDurationMs { get; init; }
    public bool OnlyMissing { get; init; }

    /// <summary>Each hero that could say or do the same has to hand over its own, and only then has its goals and its notes.</summary>
    public bool ShareHandIn { get; init; }
    public int AttackGroup { get; init; }
    public bool CheckArrival { get; init; }

    /// <summary>What happens when the client has played that scene.</summary>
    public Deed? Then { get; init; }

    /// <summary>Where it takes the player: world, x, y and altitude.</summary>
    public IReadOnlyList<int> Travel { get; init; } = [];

    /// <summary>Whether that world is another one of its kind although one comes from the same: its client loads it again, without what the scenes had put in it.</summary>
    public bool Anew { get; init; }

    /// <summary>Whether the player gives itself up to the nation whose prison it is in.</summary>
    public bool GivesUp { get; init; }

    /// <summary>The kind of monster the player has to fight.</summary>
    public int Fight { get; init; }

    /// <summary>Those who fight at its side, by their kinds.</summary>
    public IReadOnlyList<int> With { get; init; } = [];

    /// <summary>How much health that monster has, when it is not that of its kind.</summary>
    public int Health { get; init; }

    /// <summary>The game of crates the player has to play; what comes of it is told as that of a fight.</summary>
    public Fights.Puzzle? Puzzle { get; init; }

    /// <summary>Whether all it does is to give something, or to take it, with nothing to see.</summary>
    public bool IsOnlyKept => Gives.Count > 0 && Dialog == 0 && Scene.Count == 0 && Travel.Count == 0 && Fight == 0 && AttackGroup == 0 && Puzzle is null && !GivesUp && Instead is null;

    /// <summary>It and all that comes after it.</summary>
    public IEnumerable<Deed> All => new[] { Then, Won, Lost, Over, Instead }.OfType<Deed>().SelectMany(deed => deed.All).Prepend(this);

    /// <summary>That fight is won as well by being there still after so many rounds, or by having hurt the others so much; 0 is that it is not.</summary>
    public int Rounds { get; init; }
    public long Damage { get; init; }

    /// <summary>The states of the client the monsters and the player come in to that fight, and what the first of them says of how it is won.</summary>
    public IReadOnlyList<IReadOnlyList<int>> States { get; init; } = [];
    public IReadOnlyList<IReadOnlyList<int>> OwnStates { get; init; } = [];
    public int Says { get; init; }

    /// <summary>The spells of the client that the player is lent for that fight, when it is won with something it has been given.</summary>
    public IReadOnlyList<int> Lends { get; init; } = [];

    /// <summary>The monster kind fighting alongside the player, if any.</summary>
    public int Ally { get; init; }

    /// <summary>The cells where that fight begins, the player's first and then those of the monsters; by lot when it says nothing.</summary>
    public IReadOnlyList<IReadOnlyList<int>> Starts { get; init; } = [];

    /// <summary>The ground of that fight, when it is not all there is around: the x and y of its middle, and how far it goes each way.</summary>
    public IReadOnlyList<int> Ground { get; init; } = [];

    /// <summary>What happens when that fight is over: once it is won, or whatever comes of it.</summary>
    public Deed? Won { get; init; }
    public Deed? Lost { get; init; }
    public Deed? Over { get; init; }
}

/// <summary>What happens to whoever comes to a world.</summary>
/// <param name="Until">The goal after which it does not happen any more; 0 is that it happens only when it gives a quest, and <see cref="Always"/> every time.</param>
public sealed record Welcome(long World, int Until, Deed Deed)
{
    public const int Always = -1;
}

/// <summary>What happens to whoever walks to a place.</summary>
/// <param name="Reach">How near of it, in cells.</param>
/// <param name="When">What has to hold, in the client's own words.</param>
public sealed record Snare(long World, int X, int Y, int Reach, string When, Deed Deed)
{
    /// <summary>What has to be done there, by the number of the emote, and what happens with any other; 0 is that being there is enough.</summary>
    public int Emote { get; init; }
    public Deed? Wrong { get; init; }

    /// <summary>Whether it is there as well for whoever comes from another world right to it.</summary>
    public bool Arriving { get; init; }

    /// <summary>Walking back onto the entry cell leaves the instance without taking the quest action.</summary>
    public bool WalkBack { get; init; }
    internal bool IsWalkBack => WalkBack && !Arriving && Reach == 0 && Zone == 0 && Door == 0 && Emote == 0
        && When.Length == 0 && Deed is { When.Length: 0, Pays: 0, Takes.Count: 0, Travel: [var destination, _, _, _] }
        && destination != World;
    public long Door { get; init; }
    public bool AlongPath { get; init; }
    public long Zone { get; init; }

    internal bool Covers(Place cell, WorldElements? elements) => Zone == 0
        ? Math.Max(Math.Abs(X - cell.X), Math.Abs(Y - cell.Y)) <= Reach
        : elements?.Of(World).GetValueOrDefault(Zone) is { Kind: ElementKind.ZoneTrigger or ElementKind.Trigger } trigger
            && trigger.Cells.Contains((cell.X, cell.Y, cell.Altitude));
}

/// <summary>What somebody finds on the monsters it beats while a quest wants it.</summary>
/// <param name="Monsters">The kinds that may have it.</param>
/// <param name="Percent">How often each of them does.</param>
public sealed record Find(IReadOnlyList<int> Monsters, int Item, int Percent, string When)
{
    /// <summary>How many of them each time.</summary>
    public int Quantity { get; init; } = 1;
}

/// <summary>Something of a quest that grows where the client does not say, one of the resources of its own.</summary>
/// <param name="Resource">Its number, which says who can take it and what it gives.</param>
/// <param name="Step">How grown it is; once taken it is so again after a while.</param>
/// <param name="Cells">Where, each as x, y and altitude.</param>
public sealed record Growth(int Resource, int Step, long World, IReadOnlyList<IReadOnlyList<int>> Cells);

/// <summary>What comes of something that a player gets done, wherever it does it or in one world only.</summary>
/// <param name="What">A <c>fight</c> it wins against monsters, or a <c>challenge</c> of a territory.</param>
public sealed record Feat(string What, string When, Deed Deed)
{
    /// <summary>Where; 0 is anywhere.</summary>
    public long World { get; init; }

    /// <summary>In a fight, one of these has to be among the beaten; nobody is any of them.</summary>
    public IReadOnlyList<int> Monsters { get; init; } = [];
}

/// <summary>Something of a world that is only there for whom its condition holds.</summary>
public sealed record Reveal(long Element, string When)
{
    /// <summary>In a story instance this controls both showing and removing the element, even if visible by default.</summary>
    public long World { get; init; }
    public bool Barrier { get; init; }
    public Trapdoor? Trap { get; init; }

    /// <summary>How it looks meanwhile, by the client's own numbers; as the map has it when nothing is said. The first rule of an element that holds is the one that counts.</summary>
    public short? State { get; init; }

    /// <summary>It is only there to be seen: a lever already pulled, or a chest that is empty.</summary>
    public bool Idle { get; init; }

    /// <summary>One walks through it: a door that is open.</summary>
    public bool Open { get; init; }
}

/// <summary>What happens to whoever uses something of a world.</summary>
/// <param name="Element">Its number, among the elements of the client.</param>
/// <param name="When">What has to hold, in the client's own words; the first one that does is the one that happens.</param>
public sealed record Touch(long Element, string When, Deed Deed)
{
    public int? Action { get; init; }
    public long World { get; init; }
}

/// <summary>What happens to whoever uses something of its bags, besides what the client has for it: some of them "launch a quest", by their own words.</summary>
/// <param name="Item">Its number.</param>
/// <param name="When">What has to hold once it is used, in the client's own words; the first one that does is the one that happens.</param>
public sealed record ItemTouch(int Item, string When, Deed Deed);

/// <summary>What is said next by the number that a note has, the first one for one; without a note, any of them.</summary>
public sealed record Pages(string Note, IReadOnlyList<int> Dialogs);

/// <summary>What our own content file says of them: where each one stands and what is said after each reply.</summary>
public sealed record NpcContent(IReadOnlyList<Npc> Npcs, IReadOnlyDictionary<int, int> Replies, IReadOnlyList<int> Endings)
{
    /// <summary>What happens with each reply, besides what is said next.</summary>
    public IReadOnlyDictionary<int, Deed> Deeds { get; init; } = new Dictionary<int, Deed>();

    /// <summary>The replies to which what is said next goes by a note of the player.</summary>
    public IReadOnlyDictionary<int, Pages> Pages { get; init; } = new Dictionary<int, Pages>();
    public IReadOnlyList<Welcome> Welcomes { get; init; } = [];
    public IReadOnlyList<Snare> Snares { get; init; } = [];
    public IReadOnlyList<Touch> Touches { get; init; } = [];
    public IReadOnlyList<ItemTouch> Uses { get; init; } = [];
    public IReadOnlyList<Find> Finds { get; init; } = [];

    public IReadOnlyList<Feat> Feats { get; init; } = [];

    public IReadOnlyList<Growth> Growths { get; init; } = [];

    /// <summary>What the client keeps hidden, and in whose eyes it is there: nothing happens with those, see <see cref="Touches"/>.</summary>
    public IReadOnlyList<Reveal> Reveals { get; init; } = [];

    /// <summary>Every quest that any of that gives.</summary>
    public IReadOnlyCollection<int> Quests =>
        [.. Deeds.Values.Concat(Welcomes.Select(each => each.Deed)).Concat(Snares.SelectMany(each => new[] { each.Deed, each.Wrong }.OfType<Deed>())).Concat(Touches.Select(each => each.Deed)).Concat(Uses.Select(each => each.Deed)).Concat(Feats.Select(each => each.Deed)).Concat(Npcs.SelectMany(npc => npc.Acts.Values)).Concat(Npcs.Select(npc => npc.OnTalk).OfType<Deed>()).SelectMany(deed => deed.All).SelectMany(deed => deed.Quests).Distinct()];

    public static NpcContent Read(string file) =>
        JsonSerializer.Deserialize<NpcContent>(File.ReadAllText(file), JsonSerializerOptions.Web)
        ?? throw new InvalidDataException($"{file} is empty");

    /// <summary>The files of the stories: each has the people, the words and the goals of some quests.</summary>
    public static IReadOnlyList<string> Stories(string contentFolder) =>
        Path.Combine(contentFolder, "stories") is var folder && Directory.Exists(folder) ? [.. Directory.GetFiles(folder, "*.json").Order(StringComparer.Ordinal)] : [];

    /// <summary>All the files that say who is where and what follows a reply, in the order they are read: the first that says something is the one heard.</summary>
    public static IReadOnlyList<string> Files(string contentFolder) =>
        [.. ((string[])[Path.Combine(contentFolder, "npcs.json"), .. Stories(contentFolder), Path.Combine(contentFolder, "quest_npcs.json")]).Where(File.Exists)];

    /// <summary>What the emulator ships, the people of the quests with the others; without it there is simply nobody.</summary>
    public static NpcContent Load(string contentFolder)
    {
        var all = new NpcContent([], new Dictionary<int, int>(), []);
        foreach (string file in Files(contentFolder))
            if (Read(file) is var more)
                all = new NpcContent([.. all.Npcs, .. (more.Npcs ?? []).Where(npc => !all.Npcs.Any(npc.IsWhere))], all.Replies.Concat((more.Replies ?? new Dictionary<int, int>()).Where(each => !all.Replies.ContainsKey(each.Key))).ToDictionary(), [.. all.Endings, .. more.Endings ?? []])
                {
                    Deeds = all.Deeds.Concat(more.Deeds.Where(each => !all.Deeds.ContainsKey(each.Key))).ToDictionary(), Pages = all.Pages.Concat(more.Pages.Where(each => !all.Pages.ContainsKey(each.Key))).ToDictionary(), Welcomes = [.. all.Welcomes, .. more.Welcomes],
                    Snares = [.. all.Snares, .. more.Snares], Touches = [.. all.Touches, .. more.Touches], Uses = [.. all.Uses, .. more.Uses], Finds = [.. all.Finds, .. more.Finds], Feats = [.. all.Feats, .. more.Feats], Growths = [.. all.Growths, .. more.Growths], Reveals = [.. all.Reveals, .. more.Reveals],
                };
        return all;
    }
}

/// <summary>Those who live in the worlds: they are there when a player arrives, and they talk.</summary>
public sealed partial class Residents(NpcContent content, QuestHandler quests, Action<string> log)
{
    /// <summary>Theirs go down from here, away from those of the characters.</summary>
    private const long FirstId = -1_000_001;

    private const short Level = 1;

    /// <summary>How far one can be from somebody and still talk; the client walks up first, but for the actions in <see cref="FromAfar"/>.</summary>
    private const int Earshot = 6;

    /// <summary>What the client asks of a kind of person from wherever the player sees it, as the testimony of a suspect in a court.</summary>
    internal IReadOnlySet<(int Kind, long Action)> FromAfar { get; set; } = new HashSet<(int, long)>();

    /// <summary>Somebody has paid to be of no nation any more, and this is the one it was of.</summary>
    internal Func<WakfuConnection, int, Task> NationLeft { get; set; } = (_, _) => Task.CompletedTask;

    /// <summary>Somebody learns a craft from its master.</summary>
    public Func<WakfuConnection, int, Task> TeachAsync { get; set; } = (_, _) => Task.CompletedTask;

    private IReadOnlyDictionary<int, Dialog> _dialogs = new Dictionary<int, Dialog>();

    /// <summary>What each kind of people begin with, by the client's own word, when something holds.</summary>
    private ILookup<int, Dialog> _bySpeaker = Enumerable.Empty<Dialog>().ToLookup(dialog => dialog.Speaker);

    private IReadOnlyList<Npc> _npcs = content.Npcs;

    internal IReadOnlyList<Npc> Everybody => _npcs;

    /// <summary>Which of them looks after each territory.</summary>
    private ILookup<long, ProtectorSheet> _protectors = Enumerable.Empty<ProtectorSheet>().ToLookup(_ => 0L);

    public IReadOnlyList<ProtectorSheet> ProtectorsIn(long world) => [.. _protectors[world]];

    /// <summary>Another nation has a territory.</summary>
    public void Give(int protector, int nation) =>
        _protectors = _protectors.SelectMany(world => world.Select(sheet => (world.Key, Sheet: sheet.Id == protector ? sheet with { Nation = nation } : sheet))).ToLookup(each => each.Key, each => each.Sheet);

    /// <summary>Ours: who looks after the few territories whose protector has no body in the client's tables, by its nation.</summary>
    private static readonly Dictionary<int, int> _keepers = new() { [30] = 4862, [31] = 4863, [32] = 4864, [33] = 4865 };

    private const int KeeperOfNobody = 4862, Beside = 12;
    internal const byte KeepersSide = 3;
    internal static IEnumerable<int> Keepers => _keepers.Values.Append(KeeperOfNobody).Distinct();

    /// <summary>Puts in its place whoever looks after each territory, when nobody of ours is there.</summary>
    /// <param name="kinds">Who each protector is.</param>
    /// <param name="nameOf">What the client calls a kind of person: some have a body for each story they are in, as Otomai does on the Celestial Island.</param>
    public void UseTerritories(Territories territories, WorldMaps maps, IReadOnlyDictionary<int, int>? kinds = null, Func<int, string>? nameOf = null)
    {
        List<Npc> all = [.. content.Npcs];
        List<(long World, ProtectorSheet Sheet)> protectors = [];
        HashSet<int> taken = [];
        foreach (var (world, protector) in territories.Keepers)
        {
            int? own = kinds?.TryGetValue(protector.Id, out int kind) == true ? kind : null;
            int index = all.FindIndex(npc => npc.World == world && (npc.Kind == own && npc.When.Length == 0 || npc.Kind is >= 4790 and <= 4835) && Math.Abs(npc.X - protector.X) <= Beside && Math.Abs(npc.Y - protector.Y) <= Beside);
            if ((index < 0 || taken.Contains(index)) && own is { } body && nameOf?.Invoke(body) is { Length: > 0 } name)
                index = all.FindIndex(npc => npc.World == world && npc.When.Length == 0 && nameOf(npc.Kind) == name && Math.Abs(npc.X - protector.X) <= Beside && Math.Abs(npc.Y - protector.Y) <= Beside);
            if (index < 0 || taken.Contains(index))      // whoever stands right there is the one, such as Convolvula in her pool
                index = all.FindIndex(npc => npc.World == world && npc.X == protector.X && npc.Y == protector.Y && npc.When.Length == 0);
            if (index < 0 || !taken.Add(index))
            {
                if (maps.Nearest(world, protector.X, protector.Y, Beside, cell => !all.Any(npc => npc.IsOn(cell))) is not { } place)
                    continue;
                index = all.Count;
                all.Add(new Npc("", own ?? _keepers.GetValueOrDefault(protector.Nation, KeeperOfNobody), world, place.X, place.Y, place.Altitude, KeepersSide, 0));
            }

            protectors.Add((world, new ProtectorSheet(protector.Id, protector.Nation, protector.Zone, FirstId - index)));
        }

        (_npcs, _protectors) = (all, protectors.ToLookup(each => each.World, each => each.Sheet));
    }

    public void UseClient(string folder)
    {
        _dialogs = Dialog.All(folder);
        _bySpeaker = _dialogs.Values.Where(dialog => dialog.Speaker != 0 && dialog.When.Length > 0).ToLookup(dialog => dialog.Speaker);
    }

    public void AddTo(Dictionary<string, WakfuHandler> handlers)
    {
        handlers["NpcActionRequest"] = TalkAsync;
        handlers["DialogReplyRequest"] = ReplyAsync;
        handlers["SceneMomentRequest"] = PlayedAsync;
        handlers["DialogCloseRequest"] = (client, _) =>
        {
            client.ModuleOffer = null;
            client.Boarding = null;
            return Task.CompletedTask;
        };
    }

    /// <summary>Somebody does something to a creature that is none of ours; false when it cannot.</summary>
    public Func<WakfuConnection, long, long, Task<bool>> Touched { get; set; } = (_, _, _) => Task.FromResult(false);

    private bool Visible(WakfuConnection client, Npc npc) =>
        npc.When.Length == 0 || quests.QuestionsOf(client)?.Holds(npc.When) == true;

    /// <summary>Whom each client has been told of in its world.</summary>
    private readonly ConditionalWeakTable<WakfuConnection, HashSet<int>> _told = [];

    /// <summary>
    /// Those that somebody has to see where it is now. The client takes any actor beyond 54 cells for a fault and says so in its logs, one line
    /// for each (aTP.a), so it is not told of the whole of its world.
    /// </summary>
    private HashSet<int> SeenBy(WakfuConnection client, HashSet<int> already)
    {
        HashSet<int> seen = [];
        if (client.Character is not { Place: var place })
            return seen;
        for (int index = 0; index < _npcs.Count; index++)
            if (_npcs[index] is var npc && npc.World == place.World && Population.InSight(place, place with { X = npc.X, Y = npc.Y }, already.Contains(index)) && Visible(client, npc))
                seen.Add(index);
        return seen;
    }

    /// <summary>Somebody has moved: it hears of the people it now sees and no longer sees.</summary>
    internal Task LookAsync(WakfuConnection client) => RefreshResidentsAsync(client);

    // A quest can reveal or retire residents without a map change, notably on returning from combat.
    private async Task RefreshResidentsAsync(WakfuConnection client)
    {
        if (_dialogs.Count == 0 || !_told.TryGetValue(client, out var previous))
            return;

        HashSet<int> current = SeenBy(client, previous);
        if (previous.SetEquals(current))
            return;

        _told.AddOrUpdate(client, current);
        List<(int, long)> gone = [.. previous.Except(current).Select(i => (ActorKind.Npc, FirstId - i))];
        if (gone.Count > 0)
            await client.SendAsync(new ActorDespawn(gone));
        List<SpawnedActor> added = [.. current.Except(previous).Select(i => Spawn((i, _npcs[i])))];
        if (added.Count > 0)
            await client.SendAsync(new ActorSpawn(added));
        await TellStatesAsync(client, current.Except(previous));
    }

    public async Task ArriveAsync(WakfuConnection client)
    {
        HashSet<int> visible = SeenBy(client, []);
        _told.AddOrUpdate(client, visible);
        List<SpawnedActor> here = [.. visible.Select(index => Spawn((index, _npcs[index])))];
        if (_dialogs.Count > 0 && here.Count > 0)
            await client.SendAsync(new ActorSpawn(here));
        await TellStatesAsync(client, visible);
        await WelcomeAsync(client);
    }

    /// <summary>How a client is told of a state that somebody is in, with its level.</summary>
    internal Func<long, int, int, Protocol.Messages.WorldEffect>? StateOn { get; set; }

    private async Task TellStatesAsync(WakfuConnection client, IEnumerable<int> who)
    {
        foreach (int index in who.Where(_ => StateOn is not null))
            foreach (var (state, level) in _npcs[index].States)
                await client.SendAsync(StateOn!(FirstId - index, state, level));
    }

    /// <summary>What it was playing is over, wherever it was.</summary>
    public void Forget(WakfuConnection client)
    {
        client.ModuleOffer = null;
        client.Boarding = null;
        lock (_playing)
            _playing.Remove(client);
        _waiting.Remove(client);
    }

    /// <summary>What waits for somebody who has just come.</summary>
    public async Task WelcomeAsync(WakfuConnection client)
    {
        Forget(client);
        if (client.SkipsStories)
            return;
        foreach (Welcome welcome in content.Welcomes)
            if (_dialogs.Count > 0 && welcome.World == client.Character?.Place.World
                && (welcome.Deed.When.Length == 0 || quests.QuestionsOf(client)?.Holds(welcome.Deed.When) == true)
                && (welcome.Until == Welcome.Always || welcome.Until != 0 ? !quests.HasDone(client, welcome.Until) : await quests.StartAsync(client, welcome.Deed.Quests[0])))
                await DoAsync(client, welcome.Deed);
        await WalkedAsync(client, arriving: true);
    }

    /// <summary>Fights somebody, and what happens then.</summary>
    public Func<WakfuConnection, IReadOnlyList<int>, Fights.Ordeal, Func<WakfuConnection, bool, Task>, Task> MeetAsync { get; set; } = (_, _, _, _) => Task.CompletedTask;

    public Func<WakfuConnection, Fights.Puzzle, Func<WakfuConnection, bool, Task>, Task> PlayAsync { get; set; } = (_, _, _) => Task.CompletedTask;

    /// <summary>Takes a player somewhere else at once.</summary>
    public Func<WakfuConnection, Place, Task> TravelAsync { get; set; } = (_, _) => Task.CompletedTask;

    /// <summary>The copy of a world that comes after that of a place.</summary>
    internal Func<Place, long> CopyAfter { get; set; } = _ => 0;

    /// <summary>Among those of a scene, the player.</summary>
    private const int Myself = -1;

    /// <summary>What each client is playing, and what comes after it.</summary>
    private sealed record Playback(Deed Deed);
    private readonly ConditionalWeakTable<WakfuConnection, Playback> _playing = [];

    /// <summary>What each client is to be shown once it has closed the fight it is in.</summary>
    private readonly ConditionalWeakTable<WakfuConnection, List<Deed>> _waiting = [];

    /// <summary>
    /// A client has closed a fight and is in the world again. Only now is it shown what follows: a scene that begins before
    /// loses what it holds of the fight, and never says that it has ended.
    /// </summary>
    public async Task OutOfFightAsync(WakfuConnection client)
    {
        if (!_waiting.TryGetValue(client, out List<Deed>? deeds))
            return;
        _waiting.Remove(client);
        foreach (Deed deed in deeds)
            await ShowAsync(client, deed);
    }

    internal TimeProvider Clock { get; init; } = TimeProvider.System;

    public bool IsPlaying(WakfuConnection client) => _playing.TryGetValue(client, out _);

    /// <summary>A client has reached a moment of a scene, which may be the end of what it was playing.</summary>
    private async Task PlayedAsync(WakfuConnection client, WireReader body)
    {
        int moment = body.Int();
        if (!_playing.TryGetValue(client, out var playing))
            return;
        Deed deed = playing.Deed;
        if (deed.SceneDurationMs > 0 || (deed.SceneEnd == 0 ? deed.Scene[1] : deed.SceneEnd) != moment)
            return;
        await FinishAsync(client, playing);
    }

    private async Task FinishAsync(WakfuConnection client, Playback playing)
    {
        lock (_playing)
        {
            if (!_playing.TryGetValue(client, out var current) || !ReferenceEquals(current, playing))
                return;
            _playing.Remove(client);
        }
        if (playing.Deed.Then is { } then)
            await DoAsync(client, then);
    }

    private async Task EndOnTimelineAsync(WakfuConnection client, Playback playing)
    {
        if (client.Character is not { Id: var id, Place: var origin })
            return;
        await Task.Delay(TimeSpan.FromMilliseconds(playing.Deed.SceneDurationMs), Clock);
        if (client.Lost || client.Character is not { } player || player.Id != id || !origin.IsWith(player.Place))
        {
            // It is somewhere else already: the scene is over for it, and what came after it does not happen.
            lock (_playing)
                if (_playing.TryGetValue(client, out var left) && ReferenceEquals(left, playing))
                    _playing.Remove(client);
            return;
        }

        try
        {
            await FinishAsync(client, playing);
        }
        catch (Exception e) when (e is IOException or ObjectDisposedException)
        {
            // The connection closed during the transition.
        }
    }

    /// <summary>A player has walked: something may be waiting there.</summary>
    internal WorldElements? Elements { get; set; }

    public Task WalkedAsync(WakfuConnection client) => WalkedAsync(client, arriving: false);

    /// <summary>A door has taken somebody to another place of the same world: what waits there for who arrives.</summary>
    public Task JumpedAsync(WakfuConnection client) => WalkedAsync(client, arriving: true);

    private Task WalkedAsync(WakfuConnection client, bool arriving) => TrySnareAsync(client, arriving, null);

    // A map without doors needs a return on every outcome of its arrival event.
    internal static bool ReturnsFrom(Deed deed, long source) =>
        deed is { Scene.Count: 2, SceneDurationMs: > 0, Then.Travel: [var world, _, _, _] } && world != source
        || deed is { Puzzle: not null, When.Length: 0,
            Won: { When.Length: 0, Travel: [var win, _, _, _] },
            Lost: { When.Length: 0, Travel: [var loss, _, _, _] } }
            && win != source && loss != source;

    internal bool HasStoryReturn(WakfuConnection client, Place at) =>
        !client.SkipsStories && _dialogs.Count > 0 && content.Snares.Any(snare =>
            snare.World == at.World && snare.X == at.X && snare.Y == at.Y
            && (snare.IsWalkBack || snare.Arriving && snare.Emote == 0 && ReturnsFrom(snare.Deed, at.World)
                && quests.QuestionsOf(client)?.Holds(snare.When) == true));

    /// <summary>
    /// Whether some quest of a player goes on in a world: one it is at has something left to do there, by the client's own table, or
    /// waits there in our stories; or something that happens there would take it out now.
    /// </summary>
    internal bool HasStoryIn(WakfuConnection client, long world)
    {
        if (client.SkipsStories || quests.QuestionsOf(client) is not { } questions || quests.Book is not { } book || client.Quests is not { } log)
            return false;
        bool IsAt(int quest) => log.Started.ContainsKey(quest) && !log.Finished.ContainsKey(quest);
        bool Waits(string when) => Running().Matches(when).Any(match => IsAt(int.Parse(match.Groups[1].Value)));
        bool TakesOut(Deed deed) => deed.All.Any(each => each.Travel is [var to, ..] && to != world);
        return log.Started.Keys.Where(IsAt).Select(book.Quests.GetValueOrDefault).OfType<Quest>()
                .Any(quest => quest.Goals.Any(goal => !log.Goals.Contains(goal.Id) && goal.Places.Any(place => place.World == world)))
            || content.Snares.Any(snare => snare.World == world && (Waits(snare.When) || TakesOut(snare.Deed) && questions.Holds(snare.When)))
            || content.Feats.Any(feat => feat.World == world && Waits(feat.When))
            || _npcs.Any(npc => npc.World == world && (Waits(npc.When) || npc.Acts.Values.Any(TakesOut) && Visible(client, npc)));
    }

    [System.Text.RegularExpressions.GeneratedRegex(@"IsAchievementRunning\((\d+)\)")]
    private static partial System.Text.RegularExpressions.Regex Running();

    // Direct use of a nearby door need not end a walk on its exact cell.
    public Task<bool> TryExitAsync(WakfuConnection client, long door) => TrySnareAsync(client, false, door);

    private async Task<bool> TrySnareAsync(WakfuConnection client, bool arriving, long? door)
    {
        if (client.SkipsStories || client.Character is not { Place: var place } || _dialogs.Count == 0 || IsPlaying(client))
            return false;
        bool Near(Snare snare, Place cell) => snare.Covers(cell, Elements);
        foreach (Snare snare in content.Snares)
            if (snare.Emote == 0 && (snare.Arriving || !arriving) && snare.World == place.World
                && (door.HasValue ? snare.Door != 0 && snare.Door == door : Near(snare, place)
                    || (!arriving && snare.AlongPath && client.Walk.Skip(snare.Zone == 0 ? 0 : 1).Any(cell => cell.IsWith(place) && Near(snare, cell))))
                && quests.QuestionsOf(client)?.Holds(snare.When) == true)
            {
                await DoAsync(client, snare.Deed, noteCriterion: snare.When);
                return true;
            }
        return false;
    }

    /// <summary>A player does something for others to see: a rite may ask for it there.</summary>
    public async Task EmotedAsync(WakfuConnection client, int emote)
    {
        if (client.SkipsStories || client.Character is not { Place: var place } || _dialogs.Count == 0 || IsPlaying(client))
            return;
        if (content.Snares.FirstOrDefault(each => each.Emote != 0 && each.World == place.World && Math.Max(Math.Abs(each.X - place.X), Math.Abs(each.Y - place.Y)) <= each.Reach
                && quests.QuestionsOf(client)?.Holds(each.When) == true) is { } rite)
            await (rite.Emote == emote ? DoAsync(client, rite.Deed) : rite.Wrong is { } wrong ? DoAsync(client, wrong) : Task.CompletedTask);
    }

    /// <summary>Takes some things and some kamas of a player, all or none.</summary>
    public Func<WakfuConnection, IReadOnlyDictionary<int, int>, int, Task<bool>> TakeAsync { get; set; } = (_, _, _) => Task.FromResult(true);

    public Func<WakfuConnection, int, int, Task> GiveAsync { get; set; } = (_, _, _) => Task.CompletedTask;

    public bool Reveals(WakfuConnection client, long element) =>
        content.Reveals.Count > 0 && content.Reveals.Any(reveal => reveal.Element == element && quests.QuestionsOf(client)?.Holds(reveal.When) == true);

    /// <summary>Those monsters have been beaten: a quest may want something of theirs.</summary>
    public async Task FindAsync(WakfuConnection client, IReadOnlyList<int> beaten)
    {
        if (client.SkipsStories || quests.QuestionsOf(client) is not { } questions)
            return;
        foreach (Find find in content.Finds)
            if (beaten.Count(find.Monsters.Contains) is > 0 and var there && questions.Holds(find.When)
                && Enumerable.Range(0, there).Count(_ => Random.Shared.Next(100) < find.Percent) is > 0 and var found)
                await GiveAsync(client, find.Item, found * find.Quantity);
        await DoneAsync(client, "fight", beaten);
    }

    /// <summary>A player has got something done that a story may be waiting for.</summary>
    public async Task DoneAsync(WakfuConnection client, string what, IReadOnlyList<int>? beaten = null)
    {
        long world = client.Character?.Place.World ?? 0;
        if (_dialogs.Count > 0 && content.Feats.FirstOrDefault(feat => feat.What == what && (feat.World == 0 || feat.World == world)
                && (feat.Monsters.Count == 0 || beaten?.Any(feat.Monsters.Contains) == true) && quests.QuestionsOf(client)?.Holds(feat.When) == true) is { } done)
            await DoAsync(client, done.Deed, afterFight: what == "fight", noteCriterion: done.When);
    }

    /// <summary>Shows what the client has for something that is used, and nothing else.</summary>
    internal Func<WakfuConnection, long, int, Task> ShowTouchAsync { get; set; } = (_, _, _) => Task.CompletedTask;

    /// <summary>A player uses something of a world; false when that does nothing for it.</summary>
    public async Task<bool> TouchAsync(WakfuConnection client, long element, int action = 0)
    {
        if (_dialogs.Count == 0 || IsPlaying(client) || content.Touches.FirstOrDefault(touch => touch.Element == element
            && (touch.Action is null || touch.Action == action)
            && (touch.World == 0 || touch.World == client.Character?.Place.World) && quests.QuestionsOf(client)?.Holds(touch.When) == true) is not { } what)
            return false;
        // What the client shows for using the thing goes with the story, unless this has a scene, a talk or a journey of its own.
        if (what.Deed is { Scene.Count: 0, Dialog: 0, Travel.Count: 0 })
            await ShowTouchAsync(client, element, action);
        await DoAsync(client, what.Deed, noteCriterion: what.When);
        return true;
    }

    /// <summary>A player has used something of its bags.</summary>
    public async Task UsedItemAsync(WakfuConnection client, int item)
    {
        if (_dialogs.Count > 0 && content.Uses.FirstOrDefault(use => use.Item == item && quests.QuestionsOf(client)?.Holds(use.When) == true) is { } what)
            await DoAsync(client, what.Deed, noteCriterion: what.When);
    }

    /// <param name="afterFight">Whether its client has still to close a fight, and sees nothing of the world until then.</param>
    /// <param name="noteCriterion">The condition each accompanying hero must satisfy to share this story step.</param>
    internal async Task DoAsync(WakfuConnection client, Deed deed, bool afterFight = false, string noteCriterion = "")
    {
        if (deed.When.Length > 0 && quests.QuestionsOf(client)?.Holds(deed.When) != true || deed.Takes.Count + deed.Pays > 0 && !await TakeAsync(client, deed.Takes, deed.Pays))
        {
            if (deed.Instead is { } instead)
                await DoAsync(client, instead, afterFight, noteCriterion);
            return;
        }

        foreach (var (item, quantity) in deed.Gives)
        {
            int missing = quantity - (deed.OnlyMissing ? client.Belongings?.Count(item) ?? 0 : 0);
            if (missing > 0)
                await GiveAsync(client, item, missing);
        }
        await quests.GiveHeroesAsync(client, deed, deed.When.Length > 0 ? deed.When : noteCriterion);
        await quests.DoneAsync(client, deed.Goals, deed.ShareHandIn ? who => who == client.Character?.Id : null);
        if (deed.ShareHunt)
            await quests.StartHuntAsync(client, deed.Quests, deed.OneOf, noteCriterion);
        else
        {
            foreach (int quest in deed.Quests)
                await quests.StartAsync(client, quest);
            if (deed.OneOf != 0)
                await quests.StartOneAsync(client, deed.OneOf);
        }
        if (deed.ShareHandIn)
            await quests.NoteHandInAsync(client, deed, noteCriterion);
        else if (deed.Notes.Count > 0)
            quests.Note(client, deed.Notes, noteCriterion);
        if (deed.Lots.Where(lot => client.Quests?.Variables.GetValueOrDefault(lot.Key) is 0 or null).ToDictionary(lot => lot.Key, lot => 1L + Random.Shared.Next(lot.Value)) is { Count: > 0 } drawn)
            quests.Note(client, drawn, noteCriterion);
        foreach (var (state, level) in deed.Raises)
            await RaiseStateAsync(client, state, level);
        if (deed.Sheds.Count > 0)
            await TakeStatesAsync(client, [.. deed.Sheds]);
        if (deed.GivesUp)
            await GiveUpAsync(client);
        if (afterFight)
            _waiting.GetOrCreateValue(client).Add(deed);
        else
            await ShowAsync(client, deed);
    }

    internal Func<WakfuConnection, Task> GiveUpAsync { get; set; } = _ => Task.CompletedTask;

    /// <summary>Puts a player in a state of the client at a level, or at the next one when it is in it, and takes it out of some.</summary>
    internal Func<WakfuConnection, int, int, Task> RaiseStateAsync { get; set; } = (_, _, _) => Task.CompletedTask;
    internal Func<WakfuConnection, int[], Task> TakeStatesAsync { get; set; } = (_, _) => Task.CompletedTask;
    internal Func<WakfuConnection, long, Task> AttackAsync { get; set; } = (_, _) => Task.CompletedTask;
    internal Func<Place, IReadOnlyList<MonsterGroup>> MonstersHere { get; set; } = _ => [];

    /// <summary>Who plays a scene: one of each kind that there is, or of a group of monsters, and when a kind is asked for again, the next one of it.</summary>
    private long[] CastOf(WakfuConnection client, Deed deed)
    {
        if (deed.Cast.Count == 0 || client.Character is not { } character)
            return [];
        var actors = deed.CastGroup != 0
            ? MonstersHere(character.Place).Where(group => group.Monsters[0].Kind.Id == deed.CastGroup)
                .SelectMany(group => group.Monsters).ToLookup(monster => monster.Kind.Id, monster => monster.Id)
            : _npcs.Index().Where(npc => npc.Item.World == character.Place.World && Visible(client, npc.Item))
                .ToLookup(npc => npc.Item.Kind, npc => FirstId - npc.Index);
        Dictionary<int, int> used = [];
        return [.. deed.Cast.Select(kind =>
        {
            if (kind == Myself)
                return character.Id;
            int next = used.GetValueOrDefault(kind);
            used[kind] = next + 1;
            return actors[kind].Skip(next).DefaultIfEmpty(actors[kind].LastOrDefault()).First();
        })];
    }

    /// <summary>Who of those around says something, when it is the word of a kind of people: without one the client shows nothing.</summary>
    private long SpeakerOf(WakfuConnection client, int dialog, int told = 0) =>
        (told != 0 ? told : _dialogs.GetValueOrDefault(dialog)?.Voice) is not (null or 0) and { } kind && client.Character is { Place: var place }
            && _npcs.Index().Where(npc => npc.Item.Kind == kind && npc.Item.World == place.World && Visible(client, npc.Item))
                .OrderBy(npc => Math.Max(Math.Abs(npc.Item.X - place.X), Math.Abs(npc.Item.Y - place.Y))).Select(npc => (int?)npc.Index).FirstOrDefault() is { } index ? FirstId - index : 0;

    /// <summary>What a player sees of a deed, and where it takes it.</summary>
    internal Func<WakfuConnection, Task> RefreshAsync { get; set; } = _ => Task.CompletedTask;

    private async Task ShowAsync(WakfuConnection client, Deed deed)
    {
        if (deed.Notes.Count > 0 || deed.Goals.Count > 0 || deed.Gives.Count > 0)
        {
            await RefreshResidentsAsync(client);
            await RefreshAsync(client);
        }
        if (deed.Dialog != 0)
        {
            long speaker = SpeakerOf(client, deed.Dialog, deed.Speaker);
            client.TargetStates = speaker != 0 ? _npcs[(int)(FirstId - speaker)].States : new Dictionary<int, int>();
            await client.SendAsync(new DialogOpen(deed.Dialog, speaker));
        }
        if (deed.Travel is [var world, var x, var y, var altitude])
        {
            var from = client.Character?.Place;
            await TravelAsync(client, new Place(world, x, y, (short)altitude) { Copy = deed.Anew && from is { } left ? CopyAfter(left) : 0 });
            // An in-instance jump sends only a teleport, so no client arrival packet follows it.
            if (client.Character is { Place: var to } && from?.IsWith(to) == true && from != to)
            {
                // A gate may only block the approach side. Re-evaluate the view at the destination.
                await RefreshAsync(client);
                if (deed.CheckArrival)
                    await WalkedAsync(client, arriving: true);
            }
        }
        if (deed.Scene.Count == 2)
        {
            var playing = new Playback(deed);
            if (deed.Then is not null)
                lock (_playing)
                    _playing.AddOrUpdate(client, playing);
            await client.SendAsync(new SceneMoment(deed.Scene[0], deed.Scene[1], CastOf(client, deed)));
            if (deed.Then is not null && deed.SceneDurationMs > 0)
                _ = EndOnTimelineAsync(client, playing);
        }

        if (deed.AttackGroup != 0 && client.Character is { } player
            && MonstersHere(player.Place).FirstOrDefault(group => group.Monsters[0].Kind.Id == deed.AttackGroup) is { } target)
            await AttackAsync(client, target.Monsters[0].Id);
        if (deed.Fight != 0)
            await MeetAsync(client, [deed.Fight, .. deed.With], new Fights.Ordeal(deed.Health, deed.Rounds, deed.Damage) { States = deed.States, OwnStates = deed.OwnStates, Lends = deed.Lends, Says = deed.Says, Starts = deed.Starts, Ally = deed.Ally, Ground = deed.Ground }, AfterAsync);
        if (deed.Puzzle is { } puzzle)
            await PlayAsync(client, puzzle, AfterAsync);

        async Task AfterAsync(WakfuConnection fighter, bool won)
        {
            if (won && deed.Won is { } prize)
                await DoAsync(fighter, prize, afterFight: true);
            if (!won && deed.Lost is { } loss)
                await DoAsync(fighter, loss, afterFight: true);
            if (deed.Over is { } over)
                await DoAsync(fighter, over, afterFight: true);
        }
    }

    /// <summary>Somebody goes to another world: its client has to be told that nobody of this one is there.</summary>
    public async Task PartAsync(WakfuConnection client)
    {
        List<(int, long)> here = _told.TryGetValue(client, out var told) ? [.. told.Select(index => (ActorKind.Npc, FirstId - index))] : [];
        _told.Remove(client);
        if (_dialogs.Count > 0 && here.Count > 0)
            await client.SendAsync(new ActorDespawn(here));
    }

    private static SpawnedActor Spawn((int Index, Npc Npc) one)
    {
        (long id, Npc npc) = (FirstId - one.Index, one.Npc);
        return new SpawnedActor(ActorKind.Npc, id, new NpcSheet(id, npc.Kind, Level)
        {
            World = npc.World, X = npc.X, Y = npc.Y, Altitude = npc.Altitude, Direction = npc.Direction,
        }.ToBytes());
    }

    internal (long Id, Npc Person)? Find(long world, int kind)
    {
        foreach (var (index, npc) in _npcs.Index())
            if (npc.Kind == kind && npc.World == world)
                return (FirstId - index, npc);
        return null;
    }

    internal int Reply(WakfuConnection client, int dialog, HashSet<int> said)
    {
        if (!_dialogs.TryGetValue(dialog, out var words) || quests.QuestionsOf(client) is not { } questions)
            return 0;
        return words.Replies.Where(reply => !said.Contains(reply.Id) && !reply.OnlyForTheClient && questions.Holds(reply.Criterion))
            .OrderByDescending(reply => quests.Book?.Content.Ends.ContainsKey(reply.Id) == true)
            .ThenByDescending(reply => content.Deeds.ContainsKey(reply.Id))
            .ThenByDescending(reply => content.Replies.ContainsKey(reply.Id))
            .Select(reply => reply.Id).FirstOrDefault();
    }

    /// <summary>For the client the altar is one more of the people, and praying the only thing to do with it.</summary>
    internal const int AlmanaxAltar = 2028;

    /// <summary>What the clients know the first of a sort by.</summary>
    internal long IdOf(int kind) => FirstId - _npcs.Select((npc, at) => (npc, at)).First(each => each.npc.Kind == kind).at;

    private async Task TalkAsync(WakfuConnection client, WireReader body)
    {
        client.ModuleOffer = null;
        client.Boarding = null;
        (long id, long action) = NpcActionRequest.Read(body);
        long index = FirstId - id;
        if (index < 0 || index >= _npcs.Count || _npcs[(int)index] is not { } npc
            || client.Character is not { Place: var place } || place.World != npc.World || !Visible(client, npc)
            || !(FromAfar.Contains((npc.Kind, action)) ? Scenery.IsAround(place, new Place(npc.World, npc.X, npc.Y, npc.Altitude))
                : Math.Abs(place.X - npc.X) <= Earshot && Math.Abs(place.Y - npc.Y) <= Earshot))
        {
            if (!await Touched(client, id, action))
                log($"character {client.Character?.Id} cannot talk to {id}");
            return;
        }

        client.NeutralityOffer = null;
        client.TowerConversation = null;
        client.TalksTo = new Place(npc.World, npc.X, npc.Y, npc.Altitude);
        client.TargetStates = npc.States;
        if (npc.Acts.TryGetValue(action, out Deed? act))
        {
            await DoAsync(client, act);
            return;
        }

        if (npc.Kind == AlmanaxAltar)
        {
            await quests.PrayAsync(client);
            return;
        }

        if (npc.OnTalk is { } encounter && quests.QuestionsOf(client)?.Holds(encounter.When) == true)
        {
            if (!IsPlaying(client))
                await DoAsync(client, encounter);
            return;
        }

        if (npc.Kind == 1709)
            await quests.RenewAsync(client);
        int dialog = npc.Actions.TryGetValue(action, out int asked) ? asked : Beginning(client, npc);
        if (npc.Kind == 4669 && npc.World == 1201 && dialog == 4108)
            client.TowerConversation = (client.Character.Id, client.TalksTo with { Copy = place.Copy }, dialog);
        if (npc.Kind == 1709 && dialog == 2437)
            client.NeutralityOffer = (client.Character.Id, client.TalksTo with { Copy = place.Copy }, dialog);
        if (npc.Kind == 4399 && npc.World == 9)
        {
            await quests.RenewAsync(client);
            if (!client.IsSimulated && _dialogs.TryGetValue(4105, out var offer) && quests.QuestionsOf(client) is { } questions &&
                !questions.Has(3874) && questions.Holds(offer.When) && offer.Replies.Any(r => r.Id == 10270 && questions.Holds(r.Criterion)))
                dialog = offer.Id;
            client.ModuleOffer = (client.Character.Id, client.TalksTo with { Copy = place.Copy }, dialog);
        }
        if (dialog is 1729 or 3212)
            client.Boarding = (client.Character.Id, client.TalksTo with { Copy = place.Copy }, dialog);
        if (dialog != 0)
            await client.SendAsync(new DialogOpen(dialog, id));
        await quests.TalkedAsync(client, npc.Kind);
        // The three classrooms are reached without leaving the village world.
        if (npc.Kind == 2997)
            await RefreshResidentsAsync(client);
    }

    /// <summary>What somebody says first to a player: what goes with its quests, or else what it always says.</summary>
    private int Beginning(WakfuConnection client, Npc npc) =>
        quests.QuestionsOf(client) is { } questions
            ? npc.Says.FirstOrDefault(each => questions.Holds(each.When))?.Dialog ?? npc.Dialogs.Append(npc.Dialog).Select(dialog => _dialogs.GetValueOrDefault(dialog)).OfType<Dialog>().Concat(_bySpeaker[npc.Kind])
                .Where(dialog => dialog.Id == npc.Dialog || questions.Holds(dialog.When)).MinBy(dialog => FarFromQuests(dialog, questions))?.Id ?? 0
            : npc.Dialog;

    /// <summary>What is said because of a quest goes first, then where the player has something to say of one, and last what is always said.</summary>
    private static int FarFromQuests(Dialog dialog, PlayerQuestions questions) =>
        !questions.Holds(dialog.When) ? 6                // all there is, when nothing else can be said
        : questions.IsAbout(dialog.When) ? 0
        : dialog.Replies.Any(reply => questions.IsAbout(reply.Criterion) && questions.Holds(reply.Criterion)) ? 1
        : dialog.When.Contains(OfQuests, StringComparison.Ordinal) ? 2
        : dialog.Replies.Any(reply => reply.Criterion.Contains(OfQuests, StringComparison.Ordinal) && questions.Holds(reply.Criterion)) ? 3
        : dialog.When.Length > 0 ? 4 : 5;

    private const string OfQuests = "IsAchievement";

    /// <summary>A reply nobody wrote what follows ends the conversation, so that no window stays open for ever.</summary>
    private async Task ReplyAsync(WakfuConnection client, WireReader body)
    {
        DialogReplyRequest request = DialogReplyRequest.Read(body);
        DialogReply? reply = _dialogs.GetValueOrDefault(request.DialogId)?.Replies.FirstOrDefault(each => each.Id == request.ReplyId);
        bool allowed = reply is not null && quests.QuestionsOf(client)?.Holds(reply.Criterion) != false;
        var tower = client.TowerConversation;
        client.TowerConversation = null;
        if (request.DialogId is >= 4108 and <= 4114)
        {
            allowed &= tower is { } visit && visit.Page == request.DialogId
                && client.Character is { } visitor && visitor.Id == visit.Character
                && visitor.Place.World == visit.At.World && visitor.Place.Copy == visit.At.Copy
                && Math.Abs(visitor.Place.X - visit.At.X) <= Earshot && Math.Abs(visitor.Place.Y - visit.At.Y) <= Earshot;
            if (allowed && tower is { } prior && content.Replies.GetValueOrDefault(request.ReplyId) is >= 4109 and <= 4114)
                client.TowerConversation = (prior.Character, prior.At, content.Replies[request.ReplyId]);
        }
        var neutrality = client.NeutralityOffer;
        client.NeutralityOffer = null;
        var boarding = client.Boarding;
        client.Boarding = null;
        if (allowed && request.DialogId is 1729 or 3206 or 3207 or 3212)
        {
            // The final confirmation has no condition of its own. Recheck the
            // original travel option for every journal before granting passage.
            int origin = request.DialogId switch { 3206 => 7990, 3207 => 7991, _ => request.DialogId };
            if (boarding is not { } ticket || client.Character is not { } passenger
                || ticket.Character != passenger.Id || ticket.Reply != origin
                || passenger.Place.World != ticket.At.World || passenger.Place.Copy != ticket.At.Copy
                || Math.Abs(passenger.Place.X - ticket.At.X) > Earshot || Math.Abs(passenger.Place.Y - ticket.At.Y) > Earshot)
                allowed = false;
            else if (origin is 7990 or 7991)
            {
                reply = _dialogs[1729].Replies.FirstOrDefault(option => option.Id == origin);
                allowed = reply is not null && quests.QuestionsOf(client)?.Holds(reply.Criterion) == true;
            }
            else if (request.ReplyId is 7990 or 7991)
                client.Boarding = (ticket.Character, ticket.At, request.ReplyId);
        }

        var module = client.ModuleOffer;
        client.ModuleOffer = null;
        if (request.ReplyId is 10309 or 10310 or 10314 or 10312)
        {
            int page = DialogStep.End;
            if (allowed && neutrality is { } ticket && ticket.Page == request.DialogId
                && client.Character is { Nation: > 0 } citizen && citizen.Id == ticket.Character
                && citizen.Place.World == ticket.At.World && citizen.Place.Copy == ticket.At.Copy
                && Math.Abs(citizen.Place.X - ticket.At.X) <= Earshot && Math.Abs(citizen.Place.Y - ticket.At.Y) <= Earshot)
            {
                switch (request.ReplyId)
                {
                    case 10309: page = 4128; break;
                    case 10314: page = 4129; break;
                    case 10310: await quests.StartAsync(client, 1323, id => id == citizen.Id); break;
                    case 10312:
                        if (await quests.RenounceAsync(client))
                        {
                            await NationLeft(client, citizen.Nation);
                            await client.SendAsync(new DialogStep(4130));
                            return;
                        }

                        break;
                }
                if (page != DialogStep.End)
                    client.NeutralityOffer = (ticket.Character, ticket.At, page);
            }
            await client.SendAsync(new DialogStep(page));
            return;
        }
        if (request.DialogId is 3972 or 4105)
            allowed &= client.Character is { } who && module is { } pending && pending.Character == who.Id
                && pending.Page == request.DialogId && who.Place.World == pending.At.World && who.Place.Copy == pending.At.Copy
                // Mod'Ule action 884 is remote. The bag entrance is seven cells away.
                && Scenery.IsAround(who.Place, pending.At)
                && quests.QuestionsOf(client)?.Holds(_dialogs[request.DialogId].When) == true;
        if (request is { DialogId: 4105, ReplyId: 10270 })
        {
            if (allowed)
                await quests.StartAsync(client, 3874);
            await client.SendAsync(new DialogStep(DialogStep.End));
            return;
        }
        if (allowed && Teaching.CraftsOf(reply!) is { Count: > 0 } crafts)
        {
            int offer = crafts.Count == 1 ? 0 : Teaching.Offer(_dialogs.Values, request.DialogId, crafts);
            await client.SendAsync(new DialogStep(offer == 0 ? DialogStep.End : offer));
            foreach (int craft in offer == 0 ? crafts : [])
                await TeachAsync(client, craft);
            await quests.RepliedAsync(client, request.ReplyId);
            return;
        }

        if (allowed && content.Pages.GetValueOrDefault(request.ReplyId) is { } pages)
        {
            // What it costs, and what it draws, come before what is said, which goes by it.
            if (content.Deeds.GetValueOrDefault(request.ReplyId) is { } price)
                await DoAsync(client, price);
            long at = pages.Note.Length == 0 ? 1 + Random.Shared.Next(pages.Dialogs.Count) : client.Quests?.Variables.GetValueOrDefault(pages.Note) ?? 0;
            await client.SendAsync(new DialogStep(at >= 1 && at <= pages.Dialogs.Count ? pages.Dialogs[(int)at - 1] : DialogStep.End));
            await quests.RepliedAsync(client, request.ReplyId, reply!.Criterion);
            return;
        }

        int next = allowed ? content.Replies.GetValueOrDefault(request.ReplyId) : 0;
        // A repeated page evaluates its options immediately. Apply the hand-in
        // first so the client sees the updated inventory and objective flags.
        if (next != 0 && next == request.DialogId && !content.Deeds.ContainsKey(request.ReplyId))
        {
            await quests.RepliedAsync(client, request.ReplyId, reply!.Criterion);
            await client.SendAsync(new DialogStep(next));
            return;
        }
        // The client chooses what can be answered to a page when it opens it: whatever a reply gives has to be there by then.
        if (next != 0 && content.Deeds.GetValueOrDefault(request.ReplyId) is { IsOnlyKept: true } kept)
        {
            await quests.RepliedAsync(client, request.ReplyId, reply!.Criterion);
            await DoAsync(client, kept);
            await client.SendAsync(new DialogStep(next));
            return;
        }

        await client.SendAsync(new DialogStep(next != 0 ? next : DialogStep.End));
        if (allowed)
            await quests.RepliedAsync(client, request.ReplyId, reply!.Criterion);
        if (allowed && content.Deeds.GetValueOrDefault(request.ReplyId) is { } deed)
            await DoAsync(client, deed, noteCriterion: deed.ShareHunt || deed.ShareHandIn ? reply!.Criterion : "");
    }
}
