using System.Collections.Concurrent;
using Jondo.Wakfu.Protocol;
using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Server.Characters;
using Jondo.Wakfu.Server.Crafts;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.Items;
using Jondo.Wakfu.Server.Quests;

namespace Jondo.Wakfu.Server.World;

/// <summary>
/// Territory events rotate independently of visits. Materialize their creatures and
/// resources on the first visit and retain the same population and scores until expiry.
/// </summary>
public sealed partial class ChallengeHandler(Population population, QuestHandler quests, ItemHandler items, TimeProvider clock, Action<string> log, Nations.IWakfuLands lands) : IAsyncDisposable
{
    private static readonly TimeSpan First = TimeSpan.FromSeconds(5), Between = TimeSpan.FromMinutes(1);

    // Natural spawns in client 1.94.3, cross-checked against the timer column
    // at https://methodwakfu.com/pvm/les-archimonstres/ (see docs/qa/wakfu-environment-fr.md).
    internal static TimeSpan RareDelay(int breed) => breed switch
    {
        1631 or 1633 or 1638 or 1639 or 1749 or 2384 or 2489 or 2992 or
            3701 or 4235 or 4255 or 4267 or 4269 or 4280 or 4370 or 4371 or
            4372 or 4381 or 4388 or 4390 or 4391 or 4393 or 4480 or 4481 or
            4737 or 4752 or 4765 or 4998 or 5010 or 5019 or 5109 or 5127 => TimeSpan.FromMinutes(150),
        1632 or 4086 or 4097 or 4098 or 4100 or 4101 or 4368 or 5005 => TimeSpan.FromMinutes(60),
        3098 or 3175 or 4220 or 4261 or 4304 or 4329 or 4330 or 4357 or
            4358 or 4782 or 4853 or 5012 or 5015 or 5017 or 5039 or 5045 or
            5051 or 5058 or 5133 or 5139 => TimeSpan.FromMinutes(240),
        _ => TimeSpan.FromMinutes(20),
    };

    internal static bool Ready(IReadOnlyDictionary<int, DateTimeOffset> timers, int breed, DateTimeOffset now) =>
        !timers.TryGetValue(breed, out var next) || now >= next;

    internal static bool NaturalSpawn(string when, int breed, int present) =>
        breed > 0 && present < 4 && when.Trim() == $"GetMonsterCountInZone({breed}) < 4 and GetNbMonstersInZone({breed}) < 4";

    private static readonly TimeSpan Look = TimeSpan.FromSeconds(1), Touching = TimeSpan.FromMilliseconds(900);

    /// <summary>How near one has to be of a creature to do something to it.</summary>
    private const int Reach = 4;

    /// <summary>Ours: how many go in a group.</summary>
    private const int BiggestGroup = 3;

    /// <summary>
    /// Told by a player of the game: together they have to do 80 in 100 of what there is, monsters or resources. The client leaves the number to
    /// the server (nbMobMin, nbGroupMin and nbResourceMin have no value in its rows).
    /// </summary>
    private const int ShareTogether = 80;

    /// <summary>Ours: how many times less it is for those who play alone, where the server says so.</summary>
    private const int EasierBy = 5;

    /// <summary>What all have to do together, of what there is: never less than what each has to do, nor more than there is.</summary>
    internal static int Together(int there, int each, bool easier) =>
        Math.Clamp((there * ShareTogether + 100 * (easier ? EasierBy : 1) - 1) / (100 * (easier ? EasierBy : 1)), Math.Max(1, Math.Min(each, there)), Math.Max(1, there));

    /// <summary>The client's own scene where somebody of the clan tells of an invasion, with the name of the territory and the minutes left.</summary>
    private const int Crier = 2184, CrierComes = 17788;

    /// <summary>How often it is told, when the client does not say.</summary>
    private const int UsualCall = 600;

    internal sealed class Score
    {
        public int Monsters, Groups, Resources, Bosses, Points;
        public bool Won;

        /// <summary>What it is measured by: its points, in what gives some.</summary>
        public int Most => Points > 0 ? Points : Math.Max(Monsters, Math.Max(Groups, Resources));
    }

    private sealed class Zone(Protector protector)
    {
        public Protector Protector { get; } = protector;
        public HashSet<WakfuConnection> Inside { get; } = [];
        public Dictionary<long, Score> Scores { get; } = [];
        public Score All { get; set; } = new();
        public Challenge? Now { get; set; }
        public int Last { get; set; }
        public int Wanted { get; set; }
        public DateTimeOffset Began { get; set; }
        public DateTimeOffset Until { get; set; }

        /// <summary>When its invasion is told of next.</summary>
        public DateTimeOffset Called { get; set; }

        /// <summary>Who has been told of it since: whoever comes into the world meanwhile has not.</summary>
        public HashSet<WakfuConnection> Heard { get; } = [];
        public IReadOnlyList<MonsterGroup> Groups { get; set; } = [];
        public HashSet<MonsterGroup> Left { get; } = [];
        public HashSet<GrowingResource> Resources { get; } = [];
        public int SpawnedResources { get; set; }

        /// <summary>What there is of an event with time rifts, while it is one.</summary>
        public RiftEvent? Event { get; set; }
        public IReadOnlyList<Place>? Ground { get; set; }

        /// <summary>Whether its creatures and resources are there: they are not until somebody comes to see them.</summary>
        public bool Spawned { get; set; }

        /// <summary>The characters for whose quests this one has counted already.</summary>
        public HashSet<long> Counted { get; } = [];

        /// <summary>When each archmonster may come again. It is kept, and so are they, for a server that begins anew.</summary>
        public Dictionary<int, DateTimeOffset> Timers { get; init; } = [];
    }

    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly CancellationTokenSource _stop = new();
    private readonly Dictionary<int, Zone> _zones = [];
    private readonly ConcurrentDictionary<WakfuConnection, Zone> _where = [];
    private readonly Random _dice = new();
    private Task _looking = Task.CompletedTask;
    private Territories? _territories;
    private ResourceFields? _fields;
    private IReadOnlyDictionary<int, Challenge> _all = new Dictionary<int, Challenge>();
    private IReadOnlyDictionary<int, IReadOnlyList<(int Challenge, string When)>> _lists = new Dictionary<int, IReadOnlyList<(int, string)>>();
    private IReadOnlyDictionary<int, IReadOnlyList<int>> _groups = new Dictionary<int, IReadOnlyList<int>>();

    /// <summary>Whether somebody has a fight before its eyes, and is told of an invasion once it is out of it.</summary>
    internal Func<WakfuConnection, bool> IsShowingFight { get; set; } = _ => false;

    /// <summary>Told of whoever does one.</summary>
    public Func<WakfuConnection, Task> Done { get; set; } = _ => Task.CompletedTask;

    /// <summary>The one that leads has learnt so much from it: its companions do too.</summary>
    internal Func<WakfuConnection, long, Task> CompanionsLearn { get; set; } = (_, _) => Task.CompletedTask;

    /// <summary>Somebody has done something good for a territory of a nation.</summary>
    public Func<WakfuConnection, WakfuCharacter, int, int, Task> Served { get; set; } = (_, _, _, _) => Task.CompletedTask;

    /// <summary>What a territory has bought besides its own, and has come up.</summary>
    public Func<int, IReadOnlyList<int>> Bought { get; set; } = _ => [];

    /// <summary>Those that no territory has of its own.</summary>
    public IReadOnlyList<Challenge> Unlisted
    {
        get
        {
            HashSet<int> listed = [.. _lists.Values.SelectMany(list => list).Select(each => each.Challenge)];
            return [.. _all.Values.Where(each => !listed.Contains(each.Id) && CanBe(each))];
        }
    }

    public void AddTo(Dictionary<string, WakfuHandler> handlers) =>
        handlers["ChallengeRequest"] = async (client, _) =>
        {
            await _gate.WaitAsync(_stop.Token);
            try
            {
                if (_where.TryGetValue(client, out Zone? zone))
                    await TellAsync(zone, client);
            }
            finally
            {
                _gate.Release();
            }
        };

    public void UseClient(string clientFolder, string contentFolder, Territories territories, ResourceFields fields)
    {
        (_territories, _fields) = (territories, fields);
        _names = new ItemNames(clientFolder, ItemNames.Challenges, ItemNames.TranslationsBy(contentFolder));
        (_all, _lists, _groups) = (Challenge.All(clientFolder), Challenge.Lists(clientFolder), Challenge.GroupsIn(contentFolder));
        ReadOfferings(clientFolder);
        // A territory owns the event, even when its last visitor enters a dungeon.
        foreach (var (_, protector) in territories.All)
            if (_lists.ContainsKey(protector.Challenges))
                ZoneOf(protector);
        _looking = LookAsync();
    }

    private async Task LookAsync()
    {
        using var timer = new PeriodicTimer(Look, clock);
        try
        {
            await timer.EachAsync(StepAsync, _stop.Token);
        }
        catch (OperationCanceledException)
        {
        }
    }

    /// <summary>Sees where everybody is, and begins and ends what has to.</summary>
    public async Task StepAsync()
    {
        await _gate.WaitAsync(_stop.Token);
        try
        {
            IReadOnlyList<WakfuConnection> everybody = population.Everybody();
            foreach (WakfuConnection gone in _where.Keys.Except(everybody).ToList())
                if (_where.TryRemove(gone, out Zone? left) && left.Inside.Remove(gone))
                    await CountAsync(left);
            foreach (WakfuConnection client in everybody)
                await FollowAsync(client);
            foreach (Zone zone in _zones.Values)
                await MindAsync(zone);
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task FollowAsync(WakfuConnection client)
    {
        // The simulated players take part in none: they would begin them with nobody there, and be counted among those who play.
        if (client.IsSimulated || client.Character is not { Place: var place } || _territories is not { } territories)
            return;
        Zone? before = _where.GetValueOrDefault(client), now = territories.At(place) is { } protector && _lists.ContainsKey(protector.Challenges) ? ZoneOf(protector) : null;
        if (before == now)
            return;
        if (before?.Inside.Remove(client) == true)
            await CountAsync(before);
        if (now is null)
        {
            _where.TryRemove(client, out _);
            await SendAsync(client, new TerritoryChallenge(ChallengeState.NoneHere, TerritoryChallenge.None, TimeSpan.Zero, clock.GetUtcNow(), 0));
            return;
        }

        now.Inside.Add(client);
        _where[client] = now;
        if (now.Now is { } active && now.Until > clock.GetUtcNow() && !now.Spawned)
            await SpawnAsync(now, active);
        else if (now.Until > clock.GetUtcNow())
            await TellAsync(now, client);
        if (now is { Now: { } held, Event: { } going } && Suits(held, client) && ScenesOf(held) is { } script)
            await SendAsync(client, Marks(held, script, going));
        await CountAsync(now, client);
    }

    /// <summary>Tells those who are at a challenge how many they are, when somebody comes or goes.</summary>
    private static async Task CountAsync(Zone zone, WakfuConnection? but = null)
    {
        if (zone.Now is null)
            return;
        foreach (WakfuConnection client in zone.Inside)
            if (client != but)
                await SendAsync(client, new ChallengePlayers(zone.Inside.Count));
    }

    /// <summary>When the archmonsters that have come to a territory may come again.</summary>
    internal IReadOnlyDictionary<int, DateTimeOffset> RareTimersOf(int protector) => _zones.TryGetValue(protector, out Zone? zone) ? zone.Timers : new Dictionary<int, DateTimeOffset>();

    /// <summary>Whether that protector's land has an event going on now.</summary>
    internal bool IsRunning(int protector) => _zones.TryGetValue(protector, out Zone? zone) && zone.Now is not null;

    /// <summary>The one that is going on in a territory, and the groups it has brought that are still about.</summary>
    internal int? RunningIn(int protector) => _zones.GetValueOrDefault(protector)?.Now?.Id;
    internal IReadOnlyCollection<MonsterGroup> GroupsOf(int protector) => _zones.TryGetValue(protector, out Zone? zone) ? [.. zone.Left] : [];

    private Zone ZoneOf(Protector protector)
    {
        if (!_zones.TryGetValue(protector.Id, out Zone? zone))
            _zones[protector.Id] = zone = new Zone(protector) { Timers = lands.RareTimers(protector.Id), Until = clock.GetUtcNow() + First };
        return zone;
    }

    private async Task MindAsync(Zone zone)
    {
        DateTimeOffset now = clock.GetUtcNow();
        if (zone.Now is not null && now >= zone.Until)        // it goes on while nobody is there, for whoever comes back
            await EndAsync(zone);
        else if (zone.Now is null && now >= zone.Until)
            await BeginAsync(zone);
        if (zone is { Now: { } held, Event: { } going } && now < zone.Until)
        {
            await MindRiftsAsync(zone, held, going);
            return;
        }
        if (zone.Now is not { Kind: ChallengeKind.Invasion } invasion || now >= zone.Until)
            return;
        if (now >= zone.Called)
        {
            zone.Called = now + TimeSpan.FromSeconds(invasion.Of("notificationIntervalDuration") is > 0 and var often ? often : UsualCall);
            zone.Heard.Clear();
        }
        await CallAsync(zone, invasion, now);
    }

    /// <summary>
    /// Everybody in the world of a territory hears of its invasion, and not only those who are in it already. Whoever is still loading hears nothing
    /// that is said, so each is told when he is there; that who comes later is told too is ours.
    /// </summary>
    private Task CallAsync(Zone zone, Challenge invasion, DateTimeOffset now)
    {
        long world = _territories!.LandOf(zone.Protector).World;
        var call = new SceneMoment(Crier, CrierComes, zone.Protector.Zone, zone.Began.ToUnixTimeMilliseconds(), zone.Until.ToUnixTimeMilliseconds(), now.ToUnixTimeMilliseconds()) { DatesFrom = 1 };
        List<WakfuConnection> fresh = [.. population.Everybody().Where(client => !client.IsSimulated && !client.AwaitingWorldLoad && !IsShowingFight(client)
            && client.Character is { Place: { Copy: 0 } place } && place.World == world && Suits(invasion, client) && zone.Heard.Add(client))];
        return Population.TellAsync(fresh.Select(client => (client, (IToClient)call)));
    }

    private static bool Suits(Challenge challenge, WakfuConnection client) =>
        client.Character is { } character && Suits(challenge, character);

    private static bool Suits(Challenge challenge, WakfuCharacter character) =>
        Experience.LevelAt(character.Experience) is var level && level >= challenge.MinLevel && level <= challenge.MaxLevel;

    /// <summary>What can come up in a territory: a rare one when it is its time, and otherwise one for the levels of those who are there.</summary>
    internal Func<Protector, Satisfaction> Mood { get; set; } = _ => Satisfaction.WantsNothing;

    /// <param name="calm">Whether Ogrest is: his tears are only there to be gathered meanwhile.</param>
    internal static bool MayOffer(Challenge challenge, string when, Func<Satisfaction> mood, Func<bool>? calm = null) =>
        challenge.Kind == ChallengeKind.Hordes
            ? (when.Length == 0 || when == "GetSatisfactionLevel() >= 3") && mood() == Satisfaction.All
            : when.Length == 0 || (when == OgrestIsCalm && calm?.Invoke() == true);

    private const string OgrestIsCalm = "GetGlobalVariable(2, \"ogrest_is_down\") == 1";

    /// <summary>Which are to come up, for the tests; the others do not.</summary>
    internal Func<Challenge, bool>? Prefer { get; set; }

    /// <summary>What is going on in a protector's land, how much of it they have to do together and how much there is.</summary>
    internal (Challenge Now, int Wanted, int There)? GoalOf(int protector) => _zones.TryGetValue(protector, out Zone? zone) && zone.Now is { } now
        ? (now, zone.Wanted, zone.SpawnedResources > 0 ? zone.SpawnedResources : zone.Groups.Sum(group => group.Monsters.Count)) : null;

    private Challenge? Choose(Zone zone)
    {
        Satisfaction? snapshot = null;
        Satisfaction Current() => snapshot ??= Mood(zone.Protector);
        bool ReadyForRare((int Challenge, string When) entry)
        {
            if (_all.GetValueOrDefault(entry.Challenge) is not { Kind: ChallengeKind.Archmonster } rare
                || KindsOf(rare) is not [int breed] || _territories == null || population.Monsters == null)
                return false;
            return Ready(zone.Timers, breed, clock.GetUtcNow()) && NaturalSpawn(entry.When, breed, population.Monsters.CountIn(_territories.LandOf(zone.Protector), breed));
        }
        Challenge? One(Challenge[] some) => some.Length == 0 ? null : some[_dice.Next(some.Length)];
        if (zone.Inside.Count > 0 && _lists.TryGetValue(zone.Protector.Rares, out var rares)
            && One([.. rares.Where(ReadyForRare).Select(entry => _all[entry.Challenge])]) is { } rare)
            return rare;
        Challenge[] bought = [.. Bought(zone.Protector.Id).Select(id => _all.GetValueOrDefault(id)).OfType<Challenge>().Where(each => CanBe(each) && MayOffer(each, "", Current) && zone.Inside.Any(client => Suits(each, client)))];
        if (bought.Length > 0 && _dice.Next(2) == 0)         // ours: every other time, for they have been paid for
            return One(bought);
        Challenge[] usual = [.. from entry in _lists.GetValueOrDefault(zone.Protector.Challenges) ?? []
                               let challenge = _all.GetValueOrDefault(entry.Challenge)
                               where challenge is not null && challenge.Kind != ChallengeKind.Archmonster
                                   && MayOffer(challenge, entry.When.Trim(), Current, () => quests.Calm(clock.GetUtcNow())) && CanBe(challenge)
                               select challenge];
        // Whoever runs the server may not want them to come by themselves: then only what a quest of somebody there waits for does, and what has been bought.
        if (!quests.Rules().EnvironmentalQuests)
            usual = [.. usual.Where(each => zone.Inside.Any(client => quests.WantsChallenge(client, each.Id)))];
        if (Prefer is { } preferred)
            usual = [.. usual.Where(preferred)];
        Challenge[] suited = zone.Inside.Count == 0 ? usual : [.. usual.Where(each => zone.Inside.Any(client => Suits(each, client)))];
        return One([.. suited.Where(each => each.Id != zone.Last)]) ?? One(suited) ?? One(bought);
    }

    private bool CanBe(Challenge challenge) => challenge.HasRifts || challenge.Of("ressourceRefId") > 0 || KindsOf(challenge).Count > 0;

    private IReadOnlyList<int> KindsOf(Challenge challenge) =>
        challenge.Of("specialBreedId") is > 0 and var special ? [special, .. _territories?.With(special) ?? []]
        : challenge.Breeds is { Count: > 0 } breeds ? breeds : _groups.GetValueOrDefault(challenge.Of("userGroupTemplateId")) ?? [];

    internal static MonsterArea Pack(long world, Protector protector, IReadOnlyList<Place> ground, Challenge challenge, IReadOnlyList<int> kinds)
    {
        bool alone = challenge.Kind == ChallengeKind.Touch;
        bool horde = challenge.Kind is ChallengeKind.Hordes or ChallengeKind.Archmonster;       // an archmonster has some of its own around it
        int leader = horde ? kinds[0] : 0;
        int[] followers = [.. kinds.Where(kind => kind != leader)];
        // Gather already places the leader in the first position.
        bool single = alone || followers.Length == 0;
        return new MonsterArea(world, protector.X, protector.Y, 0, challenge.Of("userGroupQuantityToSpawn"),
            followers.Length == 0 ? kinds : followers)
        {
            Name = $"Challenge {challenge.Id}", Ground = ground, Passing = true, Leader = leader,
            Smallest = single ? 1 : horde ? MonsterArea.Horde : 1, Biggest = single ? 1 : horde ? MonsterArea.Horde : BiggestGroup,
        };
    }

    private async Task BeginAsync(Zone zone, Challenge? chosen = null)
    {
        if ((chosen ?? Choose(zone)) is not { } challenge)
        {
            zone.Until = clock.GetUtcNow() + Between;
            foreach (var client in zone.Inside)
                await TellAsync(zone, client);
            return;
        }

        (zone.Now, zone.Last, zone.Began, zone.Until, zone.All) = (challenge, challenge.Id, clock.GetUtcNow(), clock.GetUtcNow() + challenge.Lasts, new Score());
        zone.Called = zone.Began;
        zone.Scores.Clear();
        zone.Counted.Clear();
        zone.Spawned = false;
        // The schedule runs worldwide. Only load map cells when a player can see the event.
        if (zone.Inside.Count == 0)
            return;
        await SpawnAsync(zone, challenge);
        // Only for whom it has been shown to: the client looks for the challenge it has. An archmonster is none by now.
        if (zone.Now == challenge)
            foreach (WakfuConnection client in zone.Inside)
                if (Suits(challenge, client))
                    await SendAsync(client, new ChallengeBegins(challenge.Id, zone.Until - clock.GetUtcNow(), zone.Began));
    }

    private async Task SpawnAsync(Zone zone, Challenge challenge)
    {
        if (_territories is not { } territories || population.Monsters is not { } monsters || _fields is not { } fields)
            return;
        zone.Spawned = true;
        long world = territories.LandOf(zone.Protector).World;
        IReadOnlyList<Place> ground = territories.Of(world).FirstOrDefault(each => each.Protector.Id == zone.Protector.Id).Ground ?? [];
        zone.Resources.Clear();
        zone.Left.Clear();
        zone.Groups = [];
        zone.Event = null;
        if (challenge.HasRifts)
        {
            BeginRifts(zone, challenge);
            log($"territory {zone.Protector.Id}: challenge {challenge.Id} begins, with time rifts");
            foreach (WakfuConnection client in zone.Inside)
                await TellAsync(zone, client);
            await RiftsChanged(zone.Protector.Id);
            return;
        }
        if (challenge.Of("ressourceRefId") is > 0 and var resource)
            zone.Resources.UnionWith(await fields.ScatterAsync(resource, challenge.Of("ressourceStep"), ground, challenge.Of("ressourceQuantityToSpawn"), _dice));
        else
        {
            bool rare = challenge.Kind == ChallengeKind.Archmonster;
            IReadOnlyList<int> kinds = KindsOf(challenge);
            zone.Groups = await monsters.BringAsync(Pack(world, zone.Protector, ground, challenge, rare ? [kinds[0], .. territories.With(kinds[0])] : kinds), rare: rare);
            zone.Left.UnionWith(zone.Groups);
        }

        zone.SpawnedResources = zone.Resources.Count;
        int each = Math.Max(1, Math.Max(challenge.Of("nbMobForReward"), Math.Max(challenge.Of("nbGroupForReward"), challenge.Of("nbResourceForReward"))));
        int there = zone.SpawnedResources > 0 ? zone.SpawnedResources : challenge.Of("nbMobForReward") == 0 && challenge.Of("nbGroupForReward") > 0 ? zone.Groups.Count : zone.Groups.Sum(group => group.Monsters.Count);
        zone.Wanted = challenge.Kind == ChallengeKind.Hordes ? zone.Groups.Count : Together(there, each, quests.Rules().EasierCollaboration);
        if (challenge.Kind == ChallengeKind.Archmonster)
        {
            // An archmonster stays on the map independently of subsequent quests.
            // Neither killing it nor leaving the zone changes its spawn clock.
            if (zone.Groups.FirstOrDefault() is { } come)
            {
                int breed = come.Monsters[0].Kind.Id;
                lands.RecordRare(zone.Protector.Id, breed, zone.Timers[breed] = zone.Began + RareDelay(breed));
            }
            zone.Now = null;
            zone.Left.Clear();
            zone.Groups = [];
            zone.Until = zone.Began + Between;
            foreach (var member in zone.Inside)
                await TellAsync(zone, member);
            return;
        }
        log($"territory {zone.Protector.Id}: challenge {challenge.Id} begins, {zone.Groups.Count} groups and {zone.SpawnedResources} resources, the first at {zone.Groups.FirstOrDefault()?.Monsters[0].Place ?? zone.Resources.FirstOrDefault()?.Place}");
        foreach (WakfuConnection client in zone.Inside)
            await TellAsync(zone, client);
    }

    /// <summary>Its time is over, or somebody has done all that there was to do.</summary>
    private async Task EndAsync(Zone zone)
    {
        Challenge challenge = zone.Now!;
        if (!zone.Spawned)
        {
            zone.Now = null;
            zone.Until = clock.GetUtcNow() + Between;
            return;
        }
        var some = Players(zone.Inside, quests.TeamOf).Where(p => zone.Scores.ContainsKey(p.Character.Id))
            .Select(p => (p.Client, p.Character, Score: zone.Scores[p.Character.Id])).ToArray();
        WakfuCharacter[] before = [.. some.Select(each => each.Character)];
        if (challenge.Rivalry == Rivalry.Competitive)
        {
            var order = some.Where(each => Reaches(challenge, each.Score)).OrderByDescending(each => each.Score.Most)
                .ThenByDescending(each => Leads(each.Client, each.Character)).ThenBy(each => each.Character.Id).ToArray();
            // Those who go together take one place among all: the heroes of one player do not push the others down.
            var bests = order.GroupBy(each => each.Client).Select(each => (Client: each.Key, Most: each.Max(one => one.Score.Most))).ToArray();
            foreach (var (client, character, score) in order)
                if (IsWith(client, character))
                    await WinAsync(zone, client, character, score, bests.Where(each => each.Client != client && each.Most > score.Most).Select(each => each.Most).Distinct().Count(), order[0].Character.Name, before);
        }
        else if (challenge.Rivalry == Rivalry.Collaborative && IsDoneByAll(zone))
            foreach (var (client, character, score) in some.Where(each => Reaches(challenge, each.Score)))
                if (IsWith(client, character))
                    await WinAsync(zone, client, character, score, challenge.HasRifts ? PlaceOf(client, score) : 0, "", before);

        // Of those with rifts the first ones have more, and as in the competitive ones the heroes of a player push nobody down.
        int PlaceOf(WakfuConnection client, Score score) => some.GroupBy(each => each.Client).Where(each => each.Key != client)
            .Select(each => each.Max(one => one.Score.Most)).Where(most => most > score.Most).Distinct().Count();
        foreach (var (client, character, score) in some)
            if (!score.Won && Leads(client, character))
                await SendAsync(client, new ChallengeLost(challenge.Id, 0));
        log($"territory {zone.Protector.Id}: challenge {challenge.Id} is over, {some.Count(each => each.Score.Won)} of {some.Length} won");
        zone.Now = null;
        zone.Until = clock.GetUtcNow() + Between;
        if (population.Monsters is { } monsters)
            await monsters.SendAwayAsync(zone.Left.ToList());
        if (_fields is { } fields)
            await fields.ClearAsync(zone.Resources.ToList());
        zone.Left.Clear();
        zone.Resources.Clear();
        bool rifts = zone.Event is not null;
        zone.Event = null;
        foreach (WakfuConnection client in zone.Inside)
            await TellAsync(zone, client);
        if (rifts)
            await RiftsChanged(zone.Protector.Id);
    }

    private static bool IsDoneByAll(Zone zone) => zone.Event is { } going ? going is { BossesHere: true, BossesLeft: 0 } : (zone.Now!.Kind == ChallengeKind.Hordes ? zone.All.Groups : zone.All.Most) >= zone.Wanted;

    // ChallengeWon uses zero-based places. Equal scores share a place.
    internal static Dictionary<int, int> Ranks(IEnumerable<int> scores)
    {
        Dictionary<int, int> result = [];
        int place = 0;
        foreach (int score in scores.OrderDescending())
            result.TryAdd(score, place++);
        return result;
    }

    internal static void Credit(Score total, IEnumerable<Score> players, Score more)
    {
        foreach (var each in players.Distinct().Append(total))
            (each.Monsters, each.Groups, each.Resources, each.Bosses, each.Points) =
                (each.Monsters + more.Monsters, each.Groups + more.Groups, each.Resources + more.Resources, each.Bosses + more.Bosses, each.Points + more.Points);
    }

    private static bool Reaches(Challenge challenge, Score score) => challenge.HasRifts ? score.Points >= challenge.Of("scoreMinForReward") : Reaches(challenge, score.Monsters, score.Groups, score.Resources);

    internal static bool Reaches(Challenge challenge, int monsters, int groups, int resources) =>
        (monsters > 0 || groups > 0 || resources > 0) && monsters >= challenge.Of("nbMobForReward")
            && groups >= challenge.Of("nbGroupForReward") && resources >= challenge.Of("nbResourceForReward");

    // Use the position in the rank-sorted client list for
    // ChallengeWon, selecting the highest threshold the player has reached.
    internal static int RewardIndex(IReadOnlyList<ChallengeReward> rewards, int rank)
    {
        int chosen = -1;
        for (int i = 0; i < rewards.Count; i++)
            if (rewards[i].Rank <= rank && (chosen < 0 || rewards[i].Rank > rewards[chosen].Rank))
                chosen = i;
        return chosen;
    }

    private static bool Leads(WakfuConnection client, WakfuCharacter character) => client.Character?.Id == character.Id;

    /// <summary>Whether a character is still with its player, leading or not.</summary>
    private bool IsWith(WakfuConnection client, WakfuCharacter character) => quests.TeamOf(client).Any(each => each.Id == character.Id);

    /// <summary>One of the characters of a player wins, and is given what is its own. Its client only shows how the one that leads has done.</summary>
    /// <param name="before">Those that may win with it, as they were before any was given anything.</param>
    private async Task WinAsync(Zone zone, WakfuConnection client, WakfuCharacter character, Score score, int rank, string winner, IReadOnlyList<WakfuCharacter> before)
    {
        bool leads = Leads(client, character);
        Challenge challenge = zone.Now!;
        score.Won = true;
        int index = RewardIndex(challenge.Rewards, rank);
        if (leads)
            await SendAsync(client, new ChallengeWon(challenge.Id, winner, score.Most, rank, index));
        log($"character {character.Id} wins challenge {challenge.Id}, rank {rank}");
        if (index >= 0)
        {
            ChallengeReward reward = challenge.Rewards[index];
            if (reward is { Item: > 0, Quantity: > 0 })
                await items.GiveToAsync(client, character.Id, reward.Item, reward.Quantity);
            if (reward.Kamas > 0)
                await items.PayAsync(client, WakfuRules.More(reward.Kamas, quests.Rules().KamasBonusPercent));
            await Served(client, character, zone.Protector.Nation, reward.Citizenship);
            long knew = client.Character?.Experience ?? 0;
            await quests.RewardAsync(client, character.Id, reward.Experience, before);
            if (leads && client.Character is { } wiser)
                await CompanionsLearn(client, wiser.Experience - knew);
        }

        // What the leader wins counts for the quests of all that are with it, and what a hero wins for its own, once for each.
        await quests.ChallengedAsync(client, challenge.Id, who => (leads || who == character.Id) && zone.Counted.Add(who));
        if (leads)
            await Done(client);
    }

    /// <summary>Somebody has won a fight.</summary>
    public Task BeatenAsync(WakfuConnection[] team, IReadOnlyList<int> kinds, MonsterGroup group) => ScoreAsync(team, (zone, challenge) =>
    {
        bool own = zone.Left.Remove(group);
        if (challenge?.HasRifts == true)
            return RiftScore(zone, challenge, kinds, group);
        if (challenge is null || challenge.Kind is not (ChallengeKind.Beat or ChallengeKind.Hordes or ChallengeKind.Invasion))
            return null;
        IReadOnlyList<int> wanted = KindsOf(challenge);
        int monsters = challenge.Kind == ChallengeKind.Hordes ? own ? kinds.Count : 0 : kinds.Count(wanted.Contains);
        return monsters == 0 ? null : new Score { Monsters = monsters, Groups = own ? 1 : 0 };
    });

    public Task CollectedAsync(WakfuConnection client, GrowingResource resource) =>
        ScoreAsync([client], (zone, challenge) => zone.Event is { } going
            ? going.Pieces.Remove(resource) && zone.Resources.Remove(resource) ? new Score { Resources = 1, Points = PointsOf(challenge!, "Frag") } : null
            : challenge is not null && zone.Resources.Remove(resource) ? new Score { Resources = 1 } : null);

    /// <summary>Somebody does something to a creature; false when it is none of a challenge, or is too far.</summary>
    public async Task<bool> TouchedAsync(WakfuConnection client, long creature, long action)
    {
        if (client.Character is not { Place: var place } character || population.Monsters is not { } monsters || monsters.OfActor(creature) is not { } group
            || _where.GetValueOrDefault(client) is not { Now.Kind: ChallengeKind.Touch } zone || !zone.Left.Contains(group)
            || group.Monsters[0].Place is var at && Math.Max(Math.Abs(at.X - place.X), Math.Abs(at.Y - place.Y)) > Reach || !monsters.Take(group))
            return false;
        await Population.TellAsync(population.Around(client).Select(each => (each, (IToClient)new CreatureTouched(creature, character.Id, action))));
        await ScoreAsync([client], (now, challenge) => challenge is not null && now.Left.Remove(group) ? new Score { Monsters = 1, Groups = 1 } : null);
        _ = GoAwayAsync(monsters, group);
        return true;
    }

    /// <summary>It goes once all have seen what was done to it.</summary>
    private async Task GoAwayAsync(MonsterGroups monsters, MonsterGroup group)
    {
        try
        {
            await Task.Delay(Touching, clock, _stop.Token);
            await monsters.BeatenAsync(group);
        }
        catch (OperationCanceledException)
        {
        }
    }

    // A session can leave or switch characters between two network writes.
    // A company contributes one action to the territory, while each character
    // present for that action keeps an individual score across changes of leader.
    internal static IEnumerable<(WakfuConnection Client, WakfuCharacter Character)> Players(IEnumerable<WakfuConnection> clients, Func<WakfuConnection, IReadOnlyList<WakfuCharacter>>? teamOf = null)
    {
        HashSet<long> seen = [];
        foreach (var client in clients)
            foreach (var character in teamOf?.Invoke(client) ?? (client.Character is { } one ? [one] : []))
                if (seen.Add(character.Id))
                    yield return (client, character);
    }

    private async Task ScoreAsync(WakfuConnection[] participants, Func<Zone, Challenge?, Score?> what)
    {
        await _gate.WaitAsync(_stop.Token);
        try
        {
            var zone = participants.Select(c => _where.GetValueOrDefault(c)).FirstOrDefault(z => z != null);
            if (zone == null || zone.Until <= clock.GetUtcNow() || what(zone, zone.Now) is not { } more || zone.Now is not { } challenge)
                return;
            List<(WakfuConnection Player, WakfuCharacter Character, Score Personal)> credited = [];
            foreach (var (member, character) in Players(participants.Where(zone.Inside.Contains), quests.TeamOf))
            {
                if (!Suits(challenge, character))
                    continue;
                long id = character.Id;
                if (!zone.Scores.TryGetValue(id, out Score? personal))
                    zone.Scores[id] = personal = new Score();
                if (!personal.Won)
                    credited.Add((member, character, personal));
            }
            // One defeated pack counts once for the territory, even if the
            // last pack makes several teammates eligible at the same time.
            if (credited.Count == 0)
                return;
            Credit(zone.All, credited.Select(pair => pair.Personal), more);
            var ranks = challenge.Rivalry == Rivalry.Competitive
                ? Ranks(zone.Inside.Select(c => ScoreOf(zone, c).Most)) : null;
            foreach (WakfuConnection other in zone.Inside)
            {
                if (!Suits(challenge, other) || ScoreOf(zone, other).Won)
                    continue;
                await SendAsync(other, CountsOf(zone, other));
                if (ranks != null && ScoreOf(zone, other).Most is > 0 and var most && ranks.TryGetValue(most, out int rank))
                    await SendAsync(other, new ChallengeRank(1 + rank));
            }

            bool over = zone.Event is null && zone.Left.Count + zone.Resources.Count == 0;
            if (challenge.Rivalry is Rivalry.Solo or Rivalry.Race)
            {
                WakfuCharacter[] before = [.. credited.Select(pair => pair.Character)];
                foreach (var (member, character, score) in credited.Where(pair => Reaches(challenge, pair.Personal)))
                {
                    if (!IsWith(member, character))
                        continue;
                    bool race = challenge.Rivalry == Rivalry.Race;
                    await WinAsync(zone, member, character, score, 0, race ? character.Name : "", before);
                    if (race)
                    {
                        over = true;
                        break;
                    }
                    if (!over && Leads(member, character))
                        await TellAsync(zone, member);
                }
            }
            else if (challenge.Rivalry == Rivalry.Collaborative && IsDoneByAll(zone))
                over = true;

            if (over)
                await EndAsync(zone);
        }
        finally
        {
            _gate.Release();
        }
    }

    private Score ScoreOf(Zone zone, WakfuConnection client) => zone.Scores.GetValueOrDefault(client.Character?.Id ?? 0) ?? new Score();

    private ChallengeCounts CountsOf(Zone zone, WakfuConnection client)
    {
        Challenge challenge = zone.Now!;
        Score own = ScoreOf(zone, client);
        long Value(string name) => zone.Event is { } going && CountOfRifts(zone, going, own, name) is { } count ? count : name switch
        {
            "nbMobPlayer" => own.Monsters,
            "nbGroupPlayer" => own.Groups,
            "nbResourcePlayer" => own.Resources,
            "nbMobGlobal" => zone.All.Monsters,
            "nbGroupGlobal" => zone.All.Groups,
            "nbResourceGlobal" => zone.All.Resources,
            "nbMobLeft" => zone.Left.Sum(group => group.Monsters.Count),
            "nbGroupLeft" => zone.Left.Count,
            "nbResourceLeft" => zone.Resources.Count,
            "nbMobSpawned" => zone.Groups.Sum(group => group.Monsters.Count),
            "nbGroupSpawned" => zone.Groups.Count,
            "nbResourceSpawned" => zone.SpawnedResources,
            "nbMobMin" or "nbGroupMin" or "nbResourceMin" => zone.Wanted,
            "nbMobMax" or "nbGroupMax" or "nbResourceMax" => zone.Scores.Values.Select(score => score.Most).DefaultIfEmpty().Max(),
            _ => challenge.Of(name),
        };
        return new ChallengeCounts(challenge.Id, challenge.Steps, [.. challenge.Variables.Select((name, index) => (index, Value(name)))]);
    }

    /// <summary>Tells somebody what its territory is at.</summary>
    private async Task TellAsync(Zone zone, WakfuConnection client)
    {
        DateTimeOffset now = clock.GetUtcNow();
        if (zone.Now is { } challenge && zone.Until > now && Suits(challenge, client) && !ScoreOf(zone, client).Won)
        {
            await SendAsync(client, new TerritoryChallenge(ChallengeState.Running, challenge.Id, zone.Until - now, zone.Began, zone.Protector.Id)
            {
                Players = zone.Inside.Count, Steps = challenge.Steps,
            });
            await SendAsync(client, CountsOf(zone, client));
            return;
        }

        TimeSpan left = zone.Until - now + (zone.Now is null ? TimeSpan.Zero : Between);
        await SendAsync(client, new TerritoryChallenge(ChallengeState.WaitingForNext, TerritoryChallenge.None, left > TimeSpan.Zero ? left : TimeSpan.Zero, now, zone.Protector.Id)
        {
            Players = zone.Inside.Count,
        });
    }

    private static Task SendAsync(WakfuConnection client, IToClient what) => Population.TellAsync([(client, what)]);

    public async ValueTask DisposeAsync()
    {
        await _stop.CancelAsync();
        await _looking;
        _stop.Dispose();
    }
}
