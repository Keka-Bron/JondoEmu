using System.Collections.Concurrent;
using Jondo.Wakfu.Protocol;
using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Server.Characters;
using Jondo.Wakfu.Server.Crafts;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.Items;
using Jondo.Wakfu.Server.Quests;
using Jondo.Wakfu.Server.Nations;

namespace Jondo.Wakfu.Server.World;

/// <summary>
/// Territory events rotate independently of visits. Materialize their creatures and
/// resources on the first visit and retain the same population and scores until expiry.
/// </summary>
public sealed class ChallengeHandler(Population population, QuestHandler quests, ItemHandler items, TimeProvider clock, Action<string> log, IWakfuLands lands) : IAsyncDisposable
{
    private static readonly TimeSpan First = TimeSpan.FromSeconds(30), Between = TimeSpan.FromMinutes(1);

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

    /// <summary>Ours: how many go in a group, and in a horde.</summary>
    private const int BiggestGroup = 3, SmallestHorde = 4, BiggestHorde = 6;

    /// <summary>As many as the client says that a challenge for all is made for.</summary>
    private const int FewestTogether = 3;

    internal sealed class Score
    {
        public int Monsters, Groups, Resources;
        public bool Won;
        public int Most => Math.Max(Monsters, Math.Max(Groups, Resources));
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
        public IReadOnlyList<MonsterGroup> Groups { get; set; } = [];
        public HashSet<MonsterGroup> Left { get; } = [];
        public HashSet<GrowingResource> Resources { get; } = [];
        public int SpawnedResources { get; set; }
        public bool Spawned { get; set; }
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

    /// <summary>Told of whoever does one.</summary>
    public Func<WakfuConnection, Task> Done { get; set; } = _ => Task.CompletedTask;

    /// <summary>Somebody has done something good for a territory of a nation.</summary>
    public Func<WakfuConnection, int, int, Task> Served { get; set; } = (_, _, _) => Task.CompletedTask;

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
        (_all, _lists, _groups) = (Challenge.All(clientFolder), Challenge.Lists(clientFolder), Challenge.GroupsIn(contentFolder));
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
            while (await timer.WaitForNextTickAsync(_stop.Token))
                await StepAsync();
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
                if (_where.TryRemove(gone, out Zone? left))
                    left.Inside.Remove(gone);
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
        before?.Inside.Remove(client);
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
    }

    private Zone ZoneOf(Protector protector)
    {
        if (!_zones.TryGetValue(protector.Id, out Zone? zone))
            _zones[protector.Id] = zone = new Zone(protector) { Timers = lands.RareTimers(protector.Id), Until = clock.GetUtcNow() + First };
        return zone;
    }

    private async Task MindAsync(Zone zone)
    {
        DateTimeOffset now = clock.GetUtcNow();
        if (zone.Now is not null && now >= zone.Until)
            await EndAsync(zone);
        else if (zone.Now is null && now >= zone.Until)
            await BeginAsync(zone);
    }

    private static bool Suits(Challenge challenge, WakfuConnection client) =>
        client.Character is { } character && Suits(challenge, character);

    private static bool Suits(Challenge challenge, WakfuCharacter character) =>
        Experience.LevelAt(character.Experience) is var level && level >= challenge.MinLevel && level <= challenge.MaxLevel;

    /// <summary>What can come up in a territory: a rare one when it is its time, and otherwise one for the levels of those who are there.</summary>
    internal Func<Protector, Satisfaction> Mood { get; set; } = _ => Satisfaction.WantsNothing;

    internal static bool MayOffer(Challenge challenge, string when, Func<Satisfaction> mood) =>
        challenge.Kind == ChallengeKind.Hordes
            ? (when.Length == 0 || when == "GetSatisfactionLevel() >= 3") && mood() == Satisfaction.All
            : when.Length == 0;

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
                                   && MayOffer(challenge, entry.When.Trim(), Current) && CanBe(challenge)
                               select challenge];
        Challenge[] suited = zone.Inside.Count == 0 ? usual : [.. usual.Where(each => zone.Inside.Any(client => Suits(each, client)))];
        return One([.. suited.Where(each => each.Id != zone.Last)]) ?? One(suited) ?? One(bought);
    }

    private bool CanBe(Challenge challenge) => challenge.Of("ressourceRefId") > 0 || KindsOf(challenge).Count > 0;

    private IReadOnlyList<int> KindsOf(Challenge challenge) =>
        challenge.Of("specialBreedId") is > 0 and var special ? [special, .. _territories?.With(special) ?? []]
        : challenge.Breeds is { Count: > 0 } breeds ? breeds : _groups.GetValueOrDefault(challenge.Of("userGroupTemplateId")) ?? [];

    internal static MonsterArea Pack(long world, Protector protector, IReadOnlyList<Place> ground, Challenge challenge, IReadOnlyList<int> kinds)
    {
        bool alone = challenge.Kind is ChallengeKind.Touch or ChallengeKind.Archmonster;
        bool horde = challenge.Kind == ChallengeKind.Hordes;
        int leader = horde ? kinds[0] : 0;
        int[] followers = [.. kinds.Where(kind => kind != leader)];
        // Gather already places the leader in the first position.
        bool single = alone || followers.Length == 0;
        return new MonsterArea(world, protector.X, protector.Y, 0, challenge.Of("userGroupQuantityToSpawn"),
            followers.Length == 0 ? kinds : followers)
        {
            Name = $"Challenge {challenge.Id}", Ground = ground, Passing = true, Leader = leader,
            Smallest = single ? 1 : horde ? SmallestHorde : 1, Biggest = single ? 1 : horde ? BiggestHorde : BiggestGroup,
        };
    }

    private async Task BeginAsync(Zone zone)
    {
        if (Choose(zone) is not { } challenge)
        {
            zone.Until = clock.GetUtcNow() + Between;
            foreach (var client in zone.Inside)
                await TellAsync(zone, client);
            return;
        }

        (zone.Now, zone.Last, zone.Began, zone.Until, zone.All) = (challenge, challenge.Id, clock.GetUtcNow(), clock.GetUtcNow() + challenge.Lasts, new Score());
        zone.Scores.Clear();
        zone.Spawned = false;
        // The schedule runs worldwide. Only load map cells when a player can see the event.
        if (zone.Inside.Count != 0)
            await SpawnAsync(zone, challenge);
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
        if (challenge.Of("ressourceRefId") is > 0 and var resource)
            zone.Resources.UnionWith(await fields.ScatterAsync(resource, challenge.Of("ressourceStep"), ground, challenge.Of("ressourceQuantityToSpawn"), _dice));
        else
        {
            zone.Groups = await monsters.BringAsync(Pack(world, zone.Protector, ground, challenge, KindsOf(challenge)), rare: challenge.Kind == ChallengeKind.Archmonster);
            zone.Left.UnionWith(zone.Groups);
        }

        zone.SpawnedResources = zone.Resources.Count;
        int each = Math.Max(1, Math.Max(challenge.Of("nbMobForReward"), Math.Max(challenge.Of("nbGroupForReward"), challenge.Of("nbResourceForReward"))));
        zone.Wanted = challenge.Kind == ChallengeKind.Hordes ? zone.Groups.Count : each * Math.Max(FewestTogether, zone.Inside.Count);
        if (challenge.Kind == ChallengeKind.Archmonster)
        {
            // An archmonster stays on the map independently of subsequent quests.
            // Neither killing it nor leaving the zone changes its spawn clock.
            if (zone.Groups.FirstOrDefault() is { } rare)
            {
                int breed = rare.Monsters[0].Kind.Id;
                var next = zone.Began + RareDelay(breed);
                zone.Timers[breed] = next;
                lands.RecordRare(zone.Protector.Id, breed, next);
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
        var some = Participants(zone.Inside).Where(p => zone.Scores.ContainsKey(p.Character.Id))
            .Select(p => (p.Client, p.Character, Score: zone.Scores[p.Character.Id])).ToArray();
        if (challenge.Rivalry == Rivalry.Competitive)
        {
            var order = some.Where(each => Reaches(challenge, each.Score)).OrderByDescending(each => each.Score.Most)
                .ThenBy(each => each.Character.Id).ToArray();
            var ranks = Ranks(order.Select(each => each.Score.Most));
            foreach (var (client, character, score) in order)
                if (client.Character?.Id == character.Id)
                    await WinAsync(zone, client, score, ranks[score.Most], order[0].Character.Name);
        }
        else if (challenge.Rivalry == Rivalry.Collaborative && IsDoneByAll(zone))
            foreach (var (client, character, score) in some.Where(each => Reaches(challenge, each.Score)))
                if (client.Character?.Id == character.Id)
                    await WinAsync(zone, client, score, 0, "");

        foreach (var (client, character, score) in some)
            if (!score.Won && client.Character?.Id == character.Id)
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
        foreach (WakfuConnection client in zone.Inside)
            await TellAsync(zone, client);
    }

    private static bool IsDoneByAll(Zone zone) => (zone.Now!.Kind == ChallengeKind.Hordes ? zone.All.Groups : zone.All.Most) >= zone.Wanted;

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
            (each.Monsters, each.Groups, each.Resources) = (each.Monsters + more.Monsters, each.Groups + more.Groups, each.Resources + more.Resources);
    }

    private static bool Reaches(Challenge challenge, Score score) =>
        Reaches(challenge, score.Monsters, score.Groups, score.Resources);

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

    private async Task WinAsync(Zone zone, WakfuConnection client, Score score, int rank, string winner)
    {
        Challenge challenge = zone.Now!;
        score.Won = true;
        int index = RewardIndex(challenge.Rewards, rank);
        await SendAsync(client, new ChallengeWon(challenge.Id, winner, score.Most, rank, index));
        log($"character {client.Character?.Id} wins challenge {challenge.Id}, rank {rank}");
        if (index >= 0)
        {
            ChallengeReward reward = challenge.Rewards[index];
            if (reward is { Item: > 0, Quantity: > 0 })
                await items.GiveAsync(client, reward.Item, reward.Quantity);
            if (reward.Kamas > 0)
                await items.PayAsync(client, WakfuRules.More(reward.Kamas, quests.Rules().KamasBonusPercent));
            await Served(client, zone.Protector.Nation, reward.Citizenship);
            await quests.RewardAsync(client, reward.Experience);
        }

        await quests.ChallengedAsync(client, challenge.Id);
        if (!client.IsFollower)
            await Done(client);
    }

    /// <summary>Somebody has won a fight.</summary>
    public Task BeatenAsync(WakfuConnection[] team, IReadOnlyList<int> kinds, MonsterGroup group) => ScoreAsync(team, (zone, challenge) =>
    {
        bool own = zone.Left.Remove(group);
        if (challenge is null || challenge.Kind is not (ChallengeKind.Beat or ChallengeKind.Hordes or ChallengeKind.Invasion))
            return null;
        IReadOnlyList<int> wanted = KindsOf(challenge);
        int monsters = challenge.Kind == ChallengeKind.Hordes ? own ? kinds.Count : 0 : kinds.Count(wanted.Contains);
        return monsters == 0 ? null : new Score { Monsters = monsters, Groups = own ? 1 : 0 };
    });

    public Task CollectedAsync(WakfuConnection client, GrowingResource resource) =>
        ScoreAsync([client], (zone, challenge) => challenge is not null && zone.Resources.Remove(resource) ? new Score { Resources = 1 } : null);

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
    internal static IEnumerable<(WakfuConnection Client, WakfuCharacter Character)> Players(IEnumerable<WakfuConnection> clients)
    {
        HashSet<long> seen = [];
        foreach (var client in clients)
            if (client.Character is { } character && seen.Add(character.Id))
                yield return (client, character);
    }

    // A company contributes one action to the territory, while each character
    // present for that action keeps an individual score across changes of leader.
    private IEnumerable<(WakfuConnection Client, WakfuCharacter Character)> Participants(IEnumerable<WakfuConnection> clients) =>
        Players(clients.SelectMany(leader => quests.Followers(leader).Prepend(leader)));

    private async Task ScoreAsync(WakfuConnection[] participants, Func<Zone, Challenge?, Score?> what)
    {
        await _gate.WaitAsync(_stop.Token);
        try
        {
            var zone = participants.Select(c => _where.GetValueOrDefault(c)).FirstOrDefault(z => z != null);
            if (zone == null || zone.Until <= clock.GetUtcNow() || what(zone, zone.Now) is not { } more || zone.Now is not { } challenge)
                return;
            List<(WakfuConnection Player, WakfuCharacter Character, Score Personal)> credited = [];
            foreach (var (member, character) in Participants(participants.Where(zone.Inside.Contains)))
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

            bool over = zone.Left.Count + zone.Resources.Count == 0;
            if (challenge.Rivalry is Rivalry.Solo or Rivalry.Race)
            {
                foreach (var (member, character, score) in credited.Where(pair => Reaches(challenge, pair.Personal)))
                {
                    if (member.Character?.Id != character.Id)
                        continue;
                    bool race = challenge.Rivalry == Rivalry.Race;
                    await WinAsync(zone, member, score, 0, race ? character.Name : "");
                    if (race)
                    {
                        over = true;
                        break;
                    }
                    if (!over && !member.IsFollower)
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
        long Value(string name) => name switch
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
