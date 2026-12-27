using System.Collections.Concurrent;
using Jondo.Wakfu.Protocol;
using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Server.Crafts;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.Items;
using Jondo.Wakfu.Server.Quests;

namespace Jondo.Wakfu.Server.World;

/// <summary>
/// The challenges of the territories: while there is somebody in one, a challenge of its own list comes up every few
/// minutes, for each on its own, for the first, for the best or for all together.
/// </summary>
public sealed class ChallengeHandler(Population population, QuestHandler quests, ItemHandler items, TimeProvider clock, Action<string> log) : IAsyncDisposable
{
    /// <summary>Ours: how long it is until the first challenge, between one and the next, and until another archmonster.</summary>
    private static readonly TimeSpan First = TimeSpan.FromSeconds(30), Between = TimeSpan.FromMinutes(2), RareAgain = TimeSpan.FromMinutes(20);

    private static readonly TimeSpan Look = TimeSpan.FromSeconds(1), Touching = TimeSpan.FromMilliseconds(900);

    /// <summary>How near one has to be of a creature to do something to it.</summary>
    private const int Reach = 4;

    /// <summary>Ours: how many go in a group, and in a horde.</summary>
    private const int BiggestGroup = 3, SmallestHorde = 4, BiggestHorde = 6;

    /// <summary>As many as the client says that a challenge for all is made for.</summary>
    private const int FewestTogether = 3;

    private sealed class Score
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
        public DateTimeOffset NextRare { get; set; }
        public MonsterGroup? Rare { get; set; }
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
        handlers["ChallengeRequest"] = (client, _) => _where.GetValueOrDefault(client) is { } zone ? TellAsync(zone, client) : Task.CompletedTask;

    public void UseClient(string clientFolder, string contentFolder, Territories territories, ResourceFields fields)
    {
        (_territories, _fields) = (territories, fields);
        (_all, _lists, _groups) = (Challenge.All(clientFolder), Challenge.Lists(clientFolder), Challenge.GroupsIn(contentFolder));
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

        if (now.Inside.Count == 0 && now.Now is null && now.Until < clock.GetUtcNow() + First)
            now.Until = clock.GetUtcNow() + First;
        now.Inside.Add(client);
        _where[client] = now;
        await TellAsync(now, client);
    }

    private Zone ZoneOf(Protector protector)
    {
        if (!_zones.TryGetValue(protector.Id, out Zone? zone))
            _zones[protector.Id] = zone = new Zone(protector) { NextRare = clock.GetUtcNow() + First };
        return zone;
    }

    private async Task MindAsync(Zone zone)
    {
        DateTimeOffset now = clock.GetUtcNow();
        if (zone.Now is not null && (now >= zone.Until || zone.Inside.Count == 0))
            await EndAsync(zone);
        else if (zone.Now is null && now >= zone.Until && zone.Inside.Count > 0)
            await BeginAsync(zone);
    }

    private static bool Suits(Challenge challenge, WakfuConnection client) =>
        client.Character is { } character && Experience.LevelAt(character.Experience) is var level && level >= challenge.MinLevel && level <= challenge.MaxLevel;

    /// <summary>What can come up in a territory: a rare one when it is its time, and otherwise one for the levels of those who are there.</summary>
    private Challenge? Choose(Zone zone)
    {
        IEnumerable<Challenge> Of(int list, Func<string, bool> when) => (_lists.GetValueOrDefault(list) ?? []).Where(each => when(each.When.Trim()))
            .Select(each => _all.GetValueOrDefault(each.Challenge)).OfType<Challenge>().Where(CanBe);
        Challenge? One(Challenge[] some) => some.Length == 0 ? null : some[_dice.Next(some.Length)];
        if (clock.GetUtcNow() >= zone.NextRare && zone.Rare is null
            && One([.. Of(zone.Protector.Rares, when => when.Contains("InZone(", StringComparison.Ordinal)).Where(each => each.Kind == ChallengeKind.Archmonster)]) is { } rare)
            return rare;
        Challenge[] bought = [.. Bought(zone.Protector.Id).Select(id => _all.GetValueOrDefault(id)).OfType<Challenge>().Where(each => CanBe(each) && zone.Inside.Any(client => Suits(each, client)))];
        if (bought.Length > 0 && _dice.Next(2) == 0)         // ours: every other time, for they have been paid for
            return One(bought);
        Challenge[] usual = [.. Of(zone.Protector.Challenges, when => when.Length == 0).Where(each => each.Kind != ChallengeKind.Archmonster)];
        Challenge[] suited = [.. usual.Where(each => zone.Inside.Any(client => Suits(each, client)))];
        return One([.. suited.Where(each => each.Id != zone.Last)]) ?? One(suited) ?? One(bought);
    }

    private bool CanBe(Challenge challenge) => challenge.Of("ressourceRefId") > 0 || KindsOf(challenge).Count > 0;

    private IReadOnlyList<int> KindsOf(Challenge challenge) =>
        challenge.Of("specialBreedId") is > 0 and var special ? [special, .. _territories?.With(special) ?? []]
        : challenge.Breeds is { Count: > 0 } breeds ? breeds : _groups.GetValueOrDefault(challenge.Of("userGroupTemplateId")) ?? [];

    private async Task BeginAsync(Zone zone)
    {
        if (Choose(zone) is not { } challenge || _territories is not { } territories || population.Monsters is not { } monsters || _fields is not { } fields)
        {
            zone.Until = clock.GetUtcNow() + Between;
            return;
        }

        (zone.Now, zone.Last, zone.Began, zone.Until, zone.All) = (challenge, challenge.Id, clock.GetUtcNow(), clock.GetUtcNow() + challenge.Lasts, new Score());
        zone.Scores.Clear();
        long world = zone.Inside.First().Character!.Place.World;
        IReadOnlyList<Place> ground = territories.Of(world).FirstOrDefault(each => each.Protector.Id == zone.Protector.Id).Ground ?? [];
        zone.Resources.Clear();
        zone.Left.Clear();
        zone.Groups = [];
        if (challenge.Of("ressourceRefId") is > 0 and var resource)
            zone.Resources.UnionWith(await fields.ScatterAsync(resource, challenge.Of("ressourceStep"), ground, challenge.Of("ressourceQuantityToSpawn"), _dice));
        else
        {
            bool alone = challenge.Kind is ChallengeKind.Touch or ChallengeKind.Archmonster, hordes = challenge.Kind == ChallengeKind.Hordes;
            IReadOnlyList<int> kinds = KindsOf(challenge);
            zone.Groups = await monsters.BringAsync(new MonsterArea(world, zone.Protector.X, zone.Protector.Y, 0, challenge.Of("userGroupQuantityToSpawn"), kinds)
            {
                Name = $"Challenge {challenge.Id}", Ground = ground, Passing = true, Leader = hordes ? kinds[0] : 0,
                Smallest = alone ? 1 : hordes ? SmallestHorde : 1, Biggest = alone ? 1 : hordes ? BiggestHorde : BiggestGroup,
            });
            zone.Left.UnionWith(zone.Groups);
        }

        zone.SpawnedResources = zone.Resources.Count;
        int each = Math.Max(1, Math.Max(challenge.Of("nbMobForReward"), Math.Max(challenge.Of("nbGroupForReward"), challenge.Of("nbResourceForReward"))));
        zone.Wanted = challenge.Kind == ChallengeKind.Hordes ? zone.Groups.Count : each * Math.Max(FewestTogether, zone.Inside.Count);
        if (challenge.Kind == ChallengeKind.Archmonster)
            zone.Rare = zone.Groups.FirstOrDefault();
        log($"territory {zone.Protector.Id}: challenge {challenge.Id} begins, {zone.Groups.Count} groups and {zone.SpawnedResources} resources, the first at {zone.Groups.FirstOrDefault()?.Monsters[0].Place ?? zone.Resources.FirstOrDefault()?.Place}");
        foreach (WakfuConnection client in zone.Inside)
            await TellAsync(zone, client);
    }

    /// <summary>Its time is over, or somebody has done all that there was to do.</summary>
    private async Task EndAsync(Zone zone)
    {
        Challenge challenge = zone.Now!;
        List<(WakfuConnection Client, Score Score)> some =
            [.. zone.Inside.Where(client => client.Character is not null && zone.Scores.ContainsKey(client.Character.Id)).Select(client => (client, zone.Scores[client.Character!.Id]))];
        if (challenge.Rivalry == Rivalry.Competitive)
        {
            var order = some.Where(each => each.Score.Most > 0).OrderByDescending(each => each.Score.Most).ToList();
            for (int rank = 0; rank < order.Count; rank++)
                await WinAsync(zone, order[rank].Client, order[rank].Score, rank, order[0].Client.Character!.Name);
        }
        else if (challenge.Rivalry == Rivalry.Collaborative && IsDoneByAll(zone))
            foreach (var (client, score) in some.Where(each => Reaches(challenge, each.Score)))
                await WinAsync(zone, client, score, 0, "");

        foreach (var (client, score) in some)
            if (!score.Won)
                await SendAsync(client, new ChallengeLost(challenge.Id, 0));
        log($"territory {zone.Protector.Id}: challenge {challenge.Id} is over, {some.Count(each => each.Score.Won)} of {some.Count} won");
        zone.Now = null;
        zone.Until = clock.GetUtcNow() + Between;
        if (challenge.Kind == ChallengeKind.Archmonster)
            zone.NextRare = clock.GetUtcNow() + RareAgain;   // it stays until somebody beats it
        else if (population.Monsters is { } monsters)
            await monsters.SendAwayAsync(zone.Left.ToList());
        if (_fields is { } fields)
            await fields.ClearAsync(zone.Resources.ToList());
        zone.Left.Clear();
        zone.Resources.Clear();
        foreach (WakfuConnection client in zone.Inside)
            await TellAsync(zone, client);
    }

    private static bool IsDoneByAll(Zone zone) => (zone.Now!.Kind == ChallengeKind.Hordes ? zone.All.Groups : zone.All.Most) >= zone.Wanted;

    private static bool Reaches(Challenge challenge, Score score) =>
        score.Most > 0 && score.Monsters >= challenge.Of("nbMobForReward") && score.Groups >= challenge.Of("nbGroupForReward") && score.Resources >= challenge.Of("nbResourceForReward");

    private async Task WinAsync(Zone zone, WakfuConnection client, Score score, int rank, string winner)
    {
        Challenge challenge = zone.Now!;
        score.Won = true;
        int index = challenge.Rewards.Index().Where(each => each.Item.Rank <= rank).Select(each => each.Index).DefaultIfEmpty(-1).Last();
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
        await Done(client);
    }

    /// <summary>Somebody has won a fight.</summary>
    public Task BeatenAsync(WakfuConnection client, IReadOnlyList<int> kinds, MonsterGroup? group) => ScoreAsync(client, (zone, challenge) =>
    {
        bool own = group is not null && zone.Left.Remove(group);
        if (group is not null && group == zone.Rare)
            zone.Rare = null;
        if (challenge is null || challenge.Kind is not (ChallengeKind.Beat or ChallengeKind.Hordes or ChallengeKind.Invasion))
            return null;
        IReadOnlyList<int> wanted = KindsOf(challenge);
        int monsters = challenge.Kind == ChallengeKind.Hordes ? own ? kinds.Count : 0 : kinds.Count(wanted.Contains);
        return monsters == 0 ? null : new Score { Monsters = monsters, Groups = own ? 1 : 0 };
    });

    public Task CollectedAsync(WakfuConnection client, GrowingResource resource) =>
        ScoreAsync(client, (zone, challenge) => challenge is not null && zone.Resources.Remove(resource) ? new Score { Resources = 1 } : null);

    /// <summary>Somebody does something to a creature; false when it is none of a challenge, or is too far.</summary>
    public async Task<bool> TouchedAsync(WakfuConnection client, long creature, long action)
    {
        if (client.Character is not { Place: var place } character || population.Monsters is not { } monsters || monsters.OfActor(creature) is not { } group
            || _where.GetValueOrDefault(client) is not { Now.Kind: ChallengeKind.Touch } zone || !zone.Left.Contains(group)
            || group.Monsters[0].Place is var at && Math.Max(Math.Abs(at.X - place.X), Math.Abs(at.Y - place.Y)) > Reach || !monsters.Take(group))
            return false;
        await Population.TellAsync(population.Around(client).Select(each => (each, (IToClient)new CreatureTouched(creature, character.Id, action))));
        await ScoreAsync(client, (now, challenge) => challenge is not null && now.Left.Remove(group) ? new Score { Monsters = 1, Groups = 1 } : null);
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

    private async Task ScoreAsync(WakfuConnection client, Func<Zone, Challenge?, Score?> what)
    {
        await _gate.WaitAsync(_stop.Token);
        try
        {
            if (client.Character is not { } character || _where.GetValueOrDefault(client) is not { } zone || what(zone, zone.Now) is not { } more || zone.Now is not { } challenge
                || !Suits(challenge, client))
                return;
            if (!zone.Scores.TryGetValue(character.Id, out Score? score))
                zone.Scores[character.Id] = score = new Score();
            if (score.Won)
                return;
            foreach (Score each in new[] { score, zone.All })
                (each.Monsters, each.Groups, each.Resources) = (each.Monsters + more.Monsters, each.Groups + more.Groups, each.Resources + more.Resources);
            foreach (WakfuConnection other in zone.Inside)
            {
                await SendAsync(other, CountsOf(zone, other));
                if (challenge.Rivalry == Rivalry.Competitive && ScoreOf(zone, other).Most is > 0 and var most)
                    await SendAsync(other, new ChallengeRank(1 + zone.Scores.Values.Count(each => each.Most > most)));
            }

            bool over = zone.Left.Count + zone.Resources.Count == 0;
            switch (challenge.Rivalry)
            {
                case Rivalry.Solo or Rivalry.Race when Reaches(challenge, score):
                    await WinAsync(zone, client, score, 0, challenge.Rivalry == Rivalry.Race ? character.Name : "");
                    over |= challenge.Rivalry == Rivalry.Race;
                    if (!over)
                        await TellAsync(zone, client);
                    break;
                case Rivalry.Collaborative when IsDoneByAll(zone):
                    over = true;
                    break;
            }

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
        if (zone.Now is { } challenge && !ScoreOf(zone, client).Won)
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
