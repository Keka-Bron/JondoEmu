using System.Diagnostics;
using System.Text.Json;
using Heroes.Server;
using Jondo.Unity.Launcher;
using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Protocol.Game.Wire;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.Tests.Economy;
using Jondo.Unity.World.Maps;
using Xunit;
using Jobs = Jondo.Unity.Server.Managers.JobExperience;

namespace Jondo.Unity.Tests.World;

/// <summary>
/// HeroesSimultaneousHarvesting: the heroes gather in parallel what their master queued, each by his own job and
/// into his own bag, and let go of it as soon as something else happens.
/// </summary>
[Collection("Heroes gameplay")]
public sealed class HeroesHarvestTests : IAsyncLifetime
{
    private const string On = """{"ServerMods":["heroes"],"heroes":{"HeroesSimultaneousHarvesting":true}}""";
    /// <summary>Five trees of the lumberjack's, from level 1 to 160, all to be got to on foot.</summary>
    private const long Map = 16777731, OtherMap = 134915;
    private static long _nextAccount = 9_970_000_000_000L + Random.Shared.NextInt64(1_000_000_000L) * 4;

    private readonly long _account = Interlocked.Add(ref _nextAccount, 4);
    private readonly List<long> _characters = [];
    private readonly List<HeroesTestPackage> _packages = [];
    private readonly Random _dice = ResourceProtectors.Dice;
    private readonly CancellationTokenSource _reading = new();
    private readonly Recording _seen = new();
    private ClientPipe _pipe = null!;
    private Task _drain = Task.CompletedTask;
    private long _master;

    public async Task InitializeAsync()
    {
        MapManager.Initialize();
        SkillManager.Initialize();
        Interactives.Initialize();
        Resources.Initialize();
        InteractiveRegistry.Initialize();
        ResourceProtectors.Dice = new Never();
        _master = Create("Maestro");
        _pipe = await ClientPipe.OpenAsync(_account, _master, Map, "Maestro", _seen);
        _pipe.Session.State.CellId = Reachable()[0];
        _drain = Task.Run(async () =>
        {
            var buffer = new byte[65536];
            try { while (await _pipe.FromServer.ReadAsync(buffer, _reading.Token) > 0) { } }
            catch { }
        });
    }

    public async Task DisposeAsync()
    {
        foreach (var package in _packages) package.Dispose();
        ResourceProtectors.Dice = _dice;
        _reading.Cancel();
        await _drain;
        await _pipe.DisposeAsync();
        Resources.Initialize();
        foreach (long id in _characters) DatabaseManager.DeleteCharacter(id, _account);
    }

    private Dictionary<int, long> AccountJobs()
    {
        var (account, server) = WorkshopHandler.JobOwnerOf(_pipe.Session);
        return DatabaseManager.LoadJobExperience(account, server);
    }

    [Fact]
    public async Task Off_by_default_nobody_gathers_and_the_heroes_follow_as_ever()
    {
        var package = Package(null);
        var hero = Hero(package, "Heroe");
        Assert.False(package.Groups.HarvestsTogether);
        Assert.Equal(("off", 0), await Offer(package, Resource(0)));
        Assert.Equal((409, """{"error":"off"}"""), Ask(package, "harvest", new { elements = new[] { Resource(0) } }));
        Assert.False(List(package).GetProperty("simultaneousHarvesting").GetBoolean());

        int end = Reachable()[^1];
        await Walk(end);
        Assert.True(MapGeometry.Distance(end, hero.State.CellId) <= 3);
        Assert.Equal(ResourceState.Full, Resources.StateOf(Map, Resource(0)));
        Assert.DoesNotContain(_seen.Events, e => e is InteractiveUsedEvent);
    }

    [Fact]
    public async Task Free_heroes_gather_at_the_same_time_each_for_himself()
    {
        var package = Package(On);
        var first = Hero(package, "Uno");
        var second = Hero(package, "Dos");
        Assert.True(List(package).GetProperty("simultaneousHarvesting").GetBoolean());
        int[] queue = [Resource(0), Resource(1), Resource(2)];

        var clock = Stopwatch.StartNew();
        var (code, body) = Ask(package, "harvest", new { elements = queue });
        Assert.Equal(200, code);
        // Two heroes, two resources: the third waits in the client's queue.
        var accepted = JsonDocument.Parse(body).RootElement.GetProperty("accepted").EnumerateArray().Select(e => e.GetInt32()).ToArray();
        Assert.Equal(queue[..2], accepted);
        // Offered again before the client heard: still theirs, and nobody new.
        Assert.Equal(("ok", 2), await Offer(package, queue));

        await Until(() => Resources.StateOf(Map, queue[0]) == ResourceState.Busy && Resources.StateOf(Map, queue[1]) == ResourceState.Busy);
        await Until(() => Resources.StateOf(Map, queue[0]) == ResourceState.Depleted && Resources.StateOf(Map, queue[1]) == ResourceState.Depleted);
        Assert.True(clock.Elapsed > TimeSpan.FromSeconds(2.8));
        await Until(() => !package.Groups.IsHarvesting(first.CharacterId) && !package.Groups.IsHarvesting(second.CharacterId));
        Assert.Equal(ResourceState.Full, Resources.StateOf(Map, queue[2]));

        foreach (var hero in new[] { first, second })
        {
            Assert.Single(DatabaseManager.LoadInventory(hero.CharacterId));
        }
        Assert.Empty(DatabaseManager.LoadInventory(_master));
        // The professions are the account's: what either earns, all of them have.
        Assert.NotEmpty(AccountJobs());

        // His client sees both gestures, by their makers, and none of the items they earned nor an end it would take for
        // his own. The experience it does see: the profession is his too.
        Assert.Equal(new[] { first.CharacterId, second.CharacterId }.Order(),
            _seen.Events.OfType<InteractiveUsedEvent>().Select(e => e.EntityId).Order());
        foreach (int element in accepted)
        {
            Assert.DoesNotContain(InteractiveUseMessages.Ended(element), _seen.Events);
            Assert.Contains(new StatedElementUpdatedEvent(new(element, Of(element).Cell, (int)ResourceState.Depleted, false)), _seen.Events);
        }
        Assert.DoesNotContain(_seen.Events, e => e is ObjectAddedEvent or ObjectQuantityEvent or ObtainedItemEvent);
        Assert.Contains(_seen.Events, e => e is JobExperiencesUpdateEvent);

        // And, with nothing more to gather, back beside him.
        await Until(() => new[] { first, second }.All(hero => MapGeometry.Distance(_pipe.Session.State.CellId, hero.State.CellId) <= 4));
    }

    [Fact]
    public async Task Only_what_a_hero_can_gather_is_taken()
    {
        var package = Package(On);
        var hero = Hero(package, "Novato");
        Assert.Equal(("ok", 0), await Offer(package, 1));

        var held = Resources.TryHold(Of(Resource(0)), 1)!;
        Assert.Equal(("ok", 0), await Offer(package, Resource(0)));
        Resources.Release(held);

        // His own job's level, not his master's: a beginner gets the ash and leaves the rest.
        hero.State.Jobs.Clear();
        int easy = Resources.On(Map).Single(r => r.LevelMin == 1).ElementId;
        Assert.Equal(("ok", 0), await Offer(package, Resources.On(Map).Where(r => r.LevelMin > 1).Select(r => r.ElementId).ToArray()));
        Assert.Equal(("ok", 1), await Offer(package, easy));
        package.Groups.CancelHarvests(_master);

        Assert.Equal(400, Ask(package, "harvest", new { elements = "all" }).Code);
        Assert.Equal(400, Ask(package, "harvest", new { elements = Enumerable.Range(1, 65) }).Code);
        Assert.Equal(401, ControlApi.Responder("/api/heroes/harvest", "POST", "{}", "", null!, package.Routes)!.Value.Codigo);
    }

    [Fact]
    public async Task Whoever_is_gathering_does_not_follow_until_he_is_done()
    {
        var package = Package(On);
        var hero = Hero(package, "Ocupado");
        Assert.Equal(("ok", 1), await Offer(package, Resource(0)));
        await Until(() => hero.State.Harvest != null);
        int at = hero.State.CellId;

        int end = Reachable()[^1];
        await Walk(end);
        Assert.Equal(at, hero.State.CellId);
        await Until(() => Resources.StateOf(Map, Resource(0)) == ResourceState.Depleted);
        await Until(() => MapGeometry.Distance(end, hero.State.CellId) <= 3);
    }

    [Theory]
    [InlineData("cancel")]
    [InlineData("map")]
    [InlineData("disconnect")]
    [InlineData("leave")]
    [InlineData("switch")]
    [InlineData("fight")]
    [InlineData("stop")]
    public async Task An_interruption_leaves_the_resource_whole_and_the_hero_with_nothing(string interruption)
    {
        var package = Package(On);
        var hero = Hero(package, "Cortado");
        long heroId = hero.CharacterId;
        int element = Resource(0);
        Assert.Equal(("ok", 1), await Offer(package, element));
        await Until(() => Resources.StateOf(Map, element) == ResourceState.Busy);

        switch (interruption)
        {
            case "cancel":
                Assert.Equal((200, """{"cancelled":0}"""), Ask(package, "harvest/cancel", new { elements = new[] { element + 1 } }));
                Assert.Equal((200, """{"cancelled":1}"""), Ask(package, "harvest/cancel", new { }));
                break;
            case "map":
                using (await _pipe.Session.EnterTurnAsync())
                {
                    _pipe.Session.State.MapId = OtherMap;
                    await CompanionPresence.MasterMovedAsync(_pipe.Session, Map);
                }
                Assert.Equal(OtherMap, hero.State.MapId);
                break;
            case "disconnect":
                Assert.Equal(200, Ask(package, "disconnect", new { id = heroId }).Code);
                break;
            case "leave":
                await SessionTeardown.LeaveAsync(_pipe.Session, "Heroes test");
                break;
            case "switch":
                Assert.Equal((200, """{"switched":true}"""), Ask(package, "switch", new { id = heroId }));
                Assert.Equal(heroId, _pipe.Session.CharacterId);
                break;
            case "fight":
                using (await _pipe.Session.EnterTurnAsync())
                using (SessionContext.Push(_pipe.Session))
                {
                    var group = new MobSpawnManager.MobGroup
                    {
                        MobId = -_master, Members = [new() { Monster = new() { Id = 0, Look = "{1}" }, Level = 10 }],
                    };
                    await FightHandler.InitiateFightFromMobCollision(_pipe.ToClient, group, Map);
                }
                Assert.True(hero.State.IsInFight);
                break;
            case "stop":
                package.Dispose();
                break;
        }

        await Until(() => Resources.StateOf(Map, element) == ResourceState.Full);
        // Past when it would have been over.
        await Task.Delay(TimeSpan.FromSeconds(3.2));
        Assert.Equal(ResourceState.Full, Resources.StateOf(Map, element));
        // Not an empty bag: one taken in hand is given what every character starts with.
        Assert.DoesNotContain(DatabaseManager.LoadInventory(heroId), item => item.ItemId == Of(element).ItemId);
        // A switch saves the job he came with, and no more.
        Assert.All(AccountJobs(), job => Assert.Equal(Jobs.Floor(200), job.Value));
        Assert.Null(hero.State.Harvest);
        if (interruption == "fight") await EndFight();
    }

    /// <summary>
    /// The client waits for the end of a use it started, and neither walks nor gathers until it has it: the
    /// master changed for a hero in the middle of a harvest has to be told, and to see the resource whole.
    /// </summary>
    [Theory]
    [InlineData(null)]
    [InlineData(On)]
    public async Task Switching_in_the_middle_of_the_masters_own_harvest_frees_his_client(string? settings)
    {
        var package = Package(settings);
        var hero = Hero(package, "Relevo");
        var resource = Of(Resource(0));
        var session = _pipe.Session;
        session.State.Jobs[resource.JobId] = new() { JobId = resource.JobId, Experience = Jobs.Floor(200) };
        session.State.CellId = Reachable().First(cell => GatheringHandler.InReach(cell, resource));
        await Gather();
        Assert.Contains(_seen.Events, e => e is InteractiveUsedEvent used && used.EntityId == _master);

        Assert.Equal((200, """{"switched":true}"""), Ask(package, "switch", new { id = hero.CharacterId }));
        var events = _seen.Events;
        int ended = events.IndexOf(InteractiveUseMessages.Ended(resource.ElementId));
        Assert.True(ended >= 0, "The client was not told its use is over.");
        Assert.Contains(new StatedElementUpdatedEvent(new(resource.ElementId, resource.Cell, (int)ResourceState.Full, false)), events.Skip(ended));
        Assert.Equal(ResourceState.Full, Resources.StateOf(Map, resource.ElementId));

        // And the one now played gathers it.
        session.State.Jobs[resource.JobId] = new() { JobId = resource.JobId, Experience = Jobs.Floor(200) };
        await Gather();
        await Until(() => Resources.StateOf(Map, resource.ElementId) == ResourceState.Depleted);

        async Task Gather()
        {
            using var turn = await session.EnterTurnAsync();
            await GatheringHandler.GatherAsync(session, resource.ElementId, resource.SkillId, Interactives.SkillInstanceOf(resource.ElementId));
        }
    }

    /// <summary>A resource somebody took first is refused aloud: silence would leave the client waiting on it.</summary>
    [Fact]
    public async Task The_masters_click_on_what_a_hero_took_is_refused()
    {
        var package = Package(On);
        Hero(package, "Primero");
        var resource = Of(Resource(0));
        Assert.Equal(("ok", 1), await Offer(package, resource.ElementId));
        await Until(() => Resources.StateOf(Map, resource.ElementId) == ResourceState.Busy);
        var session = _pipe.Session;
        session.State.Jobs[resource.JobId] = new() { JobId = resource.JobId, Experience = Jobs.Floor(200) };
        session.State.CellId = Reachable().First(cell => GatheringHandler.InReach(cell, resource));
        using (await session.EnterTurnAsync())
            await GatheringHandler.GatherAsync(session, resource.ElementId, resource.SkillId, Interactives.SkillInstanceOf(resource.ElementId));
        Assert.Contains(new InteractiveUseErrorEvent(resource.ElementId), _seen.Events);
    }

    [Fact]
    public async Task A_heros_protector_attacks_his_master_and_both_fight_it()
    {
        var package = Package(On);
        var hero = Hero(package, "Imprudente");
        var other = Hero(package, "Vecino");
        var guarded = Resources.On(Map).First(r => ResourceProtectors.ProtectorOf(r.ItemId) != 0 && Reachable().Any(cell => GatheringHandler.InReach(cell, r)));
        if (MobSpawnManager.GetMonsterData(ResourceProtectors.ProtectorOf(guarded.ItemId)) == null) MobSpawnManager.InitializeAndSpawnAll();
        ResourceProtectors.Dice = new Always();
        try
        {
            Assert.Equal(("ok", 1), await Offer(package, guarded.ElementId));
            await Until(() => _pipe.Session.State.IsInFight);
            using (await _pipe.Session.EnterTurnAsync())
            {
                var fight = Assert.IsType<Jondo.Unity.World.Fights.FightInstance>(FightHandler.FightById(_pipe.Session.State.FightId));
                Assert.Equal(_master, fight.OpenerId);
                foreach (long id in new[] { _master, hero.CharacterId, other.CharacterId }) Assert.True(fight.EquipoDe(id) >= 0);
            }
            Assert.Equal(ResourceState.Depleted, Resources.StateOf(Map, guarded.ElementId));
            Assert.Equal(("fight", 0), await Offer(package, Resource(1)));
        }
        finally { await EndFight(); }
    }

    // ─── The scene ───────────────────────────────────────────────────────────────────

    private HeroesTestPackage Package(string? settings)
    {
        var package = settings == null ? new HeroesTestPackage() : new HeroesTestPackage(settings);
        _packages.Add(package);
        return package;
    }

    private long Create(string name)
    {
        long id = DatabaseManager.CreateCharacter(_account, 1, name + "-" + Guid.NewGuid().ToString("N")[..6], 8, 0, 1,
            [-1, -1, -1, -1, -1], Map, 50, 0, 0, []);
        _characters.Add(id);
        return id;
    }

    /// <summary>A hero of the master's who can gather anything there.</summary>
    private GameSession Hero(HeroesTestPackage package, string name)
    {
        long id = Create(name);
        Assert.Equal("ok", package.Groups.Connect(_pipe.Session, id));
        var session = CompanionSessions.SessionOf(id)!;
        foreach (int job in Resources.On(Map).Select(r => r.JobId).Distinct())
            session.State.Jobs[job] = new() { JobId = job, Experience = Jobs.Floor(200) };
        return session;
    }

    private static Resources.Resource Of(int element)
    {
        Assert.True(Resources.TryGet(Map, element, out var resource));
        return resource;
    }

    /// <summary>The map's resources that can be got to.</summary>
    private static int Resource(int index) => Resources.On(Map).Where(r => Reachable().Any(cell => GatheringHandler.InReach(cell, r)))
        .Select(r => r.ElementId).Distinct().ElementAt(index);

    private static List<int>? _reachable;
    private static List<int> Reachable()
    {
        if (_reachable != null) return _reachable;
        var left = MapManager.WalkableCells[Map].ToHashSet();
        List<int> best = [];
        while (left.Count > best.Count)
        {
            var ground = new List<int> { left.First() };
            left.Remove(ground[0]);
            for (int i = 0; i < ground.Count; i++)
                foreach (int next in MapGeometry.GetNeighbors(ground[i]))
                    if (left.Remove(next)) ground.Add(next);
            if (ground.Count > best.Count) best = ground;
        }
        return _reachable = best;
    }

    private async Task<(string Result, int Accepted)> Offer(HeroesTestPackage package, params int[] elements)
    {
        using var turn = await _pipe.Session.EnterTurnAsync();
        var (result, accepted) = await package.Groups.HarvestAsync(_pipe.Session, elements);
        return (result, accepted.Count);
    }

    private (int Code, string Body) Ask(HeroesTestPackage package, string route, object payload)
    {
        string token = Guid.NewGuid().ToString("N");
        ClientLaunchRegistry.RegisterToken(_account, token);
        var body = JsonSerializer.SerializeToNode(payload)!.AsObject();
        body["token"] = token;
        var reply = ControlApi.Responder("/api/heroes/" + route, "POST", body.ToJsonString(), "", null!, package.Routes)!.Value;
        return (reply.Codigo, reply.Json);
    }

    private JsonElement List(HeroesTestPackage package) => JsonDocument.Parse(Ask(package, "list", new { }).Body).RootElement;

    private async Task Walk(int cell)
    {
        using var turn = await _pipe.Session.EnterTurnAsync();
        int from = _pipe.Session.State.CellId;
        _pipe.Session.State.CellId = cell;
        await CompanionPresence.MasterWalkedAsync(_pipe.Session, [from, cell]);
    }

    private async Task EndFight()
    {
        using var turn = await _pipe.Session.EnterTurnAsync();
        using var context = SessionContext.Push(_pipe.Session);
        if (FightHandler.FightById(_pipe.Session.State.FightId) is { } fight)
            await FightHandler.AbandonFromOutsideAsync(fight, _pipe.Session.CharacterId);
    }

    private static async Task Until(Func<bool> happened)
    {
        var clock = Stopwatch.StartNew();
        while (!happened())
        {
            Assert.True(clock.Elapsed < TimeSpan.FromSeconds(12), "It did not happen in time.");
            await Task.Delay(20);
        }
    }

    private sealed class Never : Random { public override int Next(int maxValue) => maxValue - 1; }
    private sealed class Always : Random { public override int Next(int maxValue) => 0; }

    private sealed class Recording : IGameCodec
    {
        private readonly GameCodec _real = new();
        private readonly System.Collections.Concurrent.ConcurrentQueue<GameFrame> _frames = new();
        public List<GamePayload> Events => _frames.Select(frame => frame.Content).ToList();
        public GameFrame Decode(ReadOnlySpan<byte> payload) => _real.Decode(payload);
        public byte[] Encode(GameFrame message) { _frames.Enqueue(message); return _real.Encode(message); }
    }
}