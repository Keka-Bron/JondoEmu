using Microsoft.Data.Sqlite;
using System.Collections.Concurrent;
using Jondo.Unity.Protocol.Game;
using Heroes.Server;
using Jondo.Unity.Launcher;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Mods;
using Jondo.Unity.Server.Network;
using Jondo.Unity.Tests.Economy;
using Jondo.Unity.World.Fights;
using Xunit;

namespace Jondo.Unity.Tests.World;

/// <summary>
/// Real Heroes members on disposable account IDs, backed only by the test process's data root.
/// No ServerProgram, fixed ports, production accounts or external game client are used.
/// </summary>
internal sealed class HeroesAiTestWorld : IAsyncDisposable
{
    private static long _nextAccount = 8_900_000_420;
    internal const long Map = 990_420_001;
    internal const long RealMap = 191105026;
    private readonly List<(long Id, long Account)> _characters = [];
    private readonly CancellationTokenSource _reading = new();
    private readonly Task _drain;
    private ServerModLoader _loader;
    private HeroesMod _module;
    internal long Account { get; }
    internal long OriginalMaster { get; }
    internal ClientPipe Pipe { get; }
    internal List<long> Heroes { get; } = [];
    internal HeroGroups Groups => _module.Groups!;
    internal ServerModControlRoutes Routes => _loader.ControlRoutes;
    internal ClientModCatalog Catalog { get; }
    internal ConcurrentQueue<GameEvent> Events { get; } = new();
    internal int OpeningCasts { get; set; }
    private bool _administratorAccountFixture;
    internal string Token { get; } = Guid.NewGuid().ToString("N");

    private HeroesAiTestWorld(long account, long master, ClientPipe pipe)
    {
        Account = account;
        OriginalMaster = master;
        Pipe = pipe;
        _module = new();
        _loader = Load(_module);
        Catalog = new ClientModCatalog(HeroesTestPackage.Directory, []);
        ClientLaunchRegistry.RegisterToken(account, Token);
        _characters.Add((master, account));
        _drain = Task.Run(async () =>
        {
            var codec = new Jondo.Unity.Protocol.Game.Wire.GameCodec();
            try
            {
                while (!_reading.IsCancellationRequested)
                {
                    byte[]? frame;
                    try
                    {
                        frame = await Jondo.Protocol.NetworkMessage.ReadFrameAsync(Pipe.FromServer);
                    }
                    catch (InvalidOperationException) when (_reading.IsCancellationRequested && !Pipe.FromServer.CanRead)
                    {
                        // DisposeAsync closed the stream between the cancellation check and ReadAsync.
                        break;
                    }
                    if (frame == null) break;
                    // Entry-world legacy payloads are outside the combat observations of this fixture.
                    // Decode every observed combat frame strictly; a malformed cast/end/move must fail.
                    string? alias = ConnectionProtocol.ReadOpcode(frame);
                    if (Jondo.Unity.Protocol.Game.Wire.GameBindings.StableName(alias ?? "") is
                        nameof(GameActionFightEvent) or nameof(FightTurnEndEvent) or
                        nameof(GameMapMovementEvent) or nameof(FightTurnEvent))
                        if (codec.Decode(frame).Content is GameEvent packet) Events.Enqueue(packet);
                }
            }
            catch (OperationCanceledException) { }
            catch (IOException) { }
            catch (ObjectDisposedException) { }
        });
    }

    private static ServerModLoader Load(HeroesMod module)
        => ServerModLoader.LoadConfigured(HeroesTestPackage.Directory,
            new ServerSettings { ServerMods = ["heroes"] }, _ => { }, _ => module);

    internal static async Task<HeroesAiTestWorld> Open(params int[] breeds)
    {
        Assert.True(File.Exists(Paths.WorldDb), "Extract the committed datos/world.zip into the isolated test root first.");
        Assert.True(SpellTable.IsLoaded, "The native spell catalog must load; an empty catalog is not a passing test.");
        foreach (int breed in new[] { 2, 7, 8, 12 })
        {
            Assert.NotEmpty(SpellTable.PairsOf(breed));
            var known = SpellTable.KnownFor(breed, 200, learned: []);
            Assert.NotEmpty(known);
            Assert.All(known, spell =>
            {
                Assert.True(spell.Grade > 0);
                Assert.NotNull(DatabaseManager.GetSpellCombatData(spell.SpellId, spell.Grade));
                Assert.NotEmpty(SpellEffects.De(spell.SpellId, spell.Grade));
            });
        }
        if (!MapManager.Maps.ContainsKey(RealMap)) MapManager.Initialize();
        Assert.True(MapManager.Maps.ContainsKey(RealMap), "Native map data must be present.");
        Assert.True(MapManager.WalkableCells.TryGetValue(RealMap, out var cells) && cells.Count > 10);
        MapManager.Maps[Map] = MapManager.Maps[RealMap];
        MapManager.WalkableCells[Map] = MapManager.WalkableCells[RealMap];

        // The committed reference archive starts at the same sequence as a new server.
        // Reserve fixture IDs in the copied test database, independent of any deployed IDs.
        using (var db = new SqliteConnection(DatabaseManager.WorldConnectionString))
        {
            db.Open();
            using var reserve = db.CreateCommand();
            reserve.CommandText = "CREATE TABLE IF NOT EXISTS RetiredCharacterIds (Id INTEGER PRIMARY KEY); " +
                "INSERT OR IGNORE INTO RetiredCharacterIds (Id) VALUES (90000000);";
            reserve.ExecuteNonQuery();
        }
        long account = Interlocked.Increment(ref _nextAccount);
        long master = Create(account, 8);
        var pipe = await ClientPipe.OpenAsync(account, master, Map, "QaAi-Main");
        using (SessionContext.Push(pipe.Session)) DatabaseManager.LoadCharacter(master);
        pipe.Session.State.CharacterLevel = 200;
        pipe.Session.State.CellId = MapManager.WalkableCells[RealMap].First();
        var world = new HeroesAiTestWorld(account, master, pipe);
        try
        {
            // Previous interrupted test runs cannot make the default-off assertions vacuous.
            Assert.Equal("ok", world.Groups.SetAiPlay(pipe.Session, false));
            foreach (int breed in breeds)
            {
                long id = Create(account, breed);
                world._characters.Add((id, account));
                Assert.Equal("ok", world.Groups.Connect(pipe.Session, id));
                var session = Assert.IsType<GameSession>(world.Groups.Find(id)!.Session);
                session.State.CharacterLevel = 200;
                world.Heroes.Add(id);
            }
            return world;
        }
        catch
        {
            await world.DisposeAsync();
            throw;
        }
    }

    private static long Create(long account, int breed)
    {
        Assert.InRange(account, 8_900_000_421L, long.MaxValue);
        long id = DatabaseManager.CreateCharacter(account, 1, "QaAi-" + Guid.NewGuid().ToString("N")[..10],
            breed, 0, 1, [-1, -1, -1, -1, -1], Map, 200, 0, 0, []);
        Assert.True(id > 90_000_000, "The fixture must allocate from its reserved character ID range.");
        return id;
    }

    internal void AddAdministratorAccountFixture()
    {
        Assert.InRange(Account, 8_900_000_421L, long.MaxValue);
        Assert.False(_administratorAccountFixture);
        using var db = new SqliteConnection(Paths.AuthConnectionString);
        db.Open();
        using var command = db.CreateCommand();
        command.CommandText = """
            CREATE TABLE IF NOT EXISTS Accounts (Id INTEGER PRIMARY KEY, Login TEXT NOT NULL UNIQUE,
                Password TEXT NOT NULL, Nickname TEXT NOT NULL, Role INTEGER NOT NULL DEFAULT 1);
            INSERT INTO Accounts (Id, Login, Password, Nickname, Role)
                VALUES ($id, $login, 'not-a-login-secret', 'QaAiAdminFixture', 5);
            """;
        command.Parameters.AddWithValue("$id", Account);
        command.Parameters.AddWithValue("$login", "qa-ai-admin-fixture-" + Account);
        command.ExecuteNonQuery();
        _administratorAccountFixture = true;
        Assert.True(AdminSpells.Para(Account));
    }

    internal long OwnerOf(long id) => _characters.Single(c => c.Id == id).Account;

    internal long AddForeign()
    {
        long account = Interlocked.Increment(ref _nextAccount);
        long id = Create(account, 9);
        _characters.Add((id, account));
        return id;
    }

    internal int Casts(long actor, int? spell = null) => Events.OfType<GameActionFightEvent>().Count(e =>
        e.SourceId == actor && e.Payload is FightActionCaseTargetedAbility
        { Value.FightCase: FightActionTargetedAbilityCaseSpellCast cast } &&
        (spell == null || cast.Value.SpellId == spell));

    internal int Moves(long actor) => Events.OfType<GameMapMovementEvent>().Count(e => e.CharacterId == actor);

    internal async Task AwaitTurnStart(long actor)
    {
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        while (!Events.OfType<FightTurnEvent>().Any(e => e.CharacterId == actor))
            await Task.Delay(5, limit.Token);
    }

    internal async Task AwaitTurnEnd(long actor)
    {
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        while (!Events.OfType<FightTurnEndEvent>().Any(e => e.CharacterId == actor))
            await Task.Delay(5, limit.Token);
    }

    internal void ReloadPackage()
    {
        _loader.Dispose();
        _module = new();
        _loader = Load(_module);
    }

    internal async Task<FightInstance> OpenFight()
    {
        using var context = SessionContext.Push(Pipe.Session);
        var group = new MobSpawnManager.MobGroup
        {
            MobId = -OriginalMaster,
            Members = [new() { Monster = new() { Id = 0, Look = "{1}" }, Level = 200 }],
        };
        await FightHandler.InitiateFightFromMobCollision(Pipe.ToClient, group, Map, arenaMapId: RealMap);
        var fight = Assert.IsType<FightInstance>(FightHandler.FightById(Pipe.Session.State.FightId));
        fight.CancelPlacementTimer();
        Assert.Equal(Heroes.Count + 1, fight.PeopleIn(FightInstance.Azules));
        Assert.All(Heroes, id =>
        {
            var hero = Assert.IsType<Fighter>(fight.Buscar(id));
            Assert.True(hero.IsPlayedAlly);
            Assert.False(hero.IsBot);
            Assert.Equal(Pipe.Session.CharacterId, hero.DrivenBy);
        });
        return fight;
    }

    public async ValueTask DisposeAsync()
    {
        try
        {
            Groups.SetAiPlay(Pipe.Session, false);
            if (FightHandler.FightById(Pipe.Session.State.FightId) is { } fight)
            {
                fight.CancelPlacementTimer();
                fight.CancelTurnTimer();
                using var context = SessionContext.Push(Pipe.Session);
                await FightHandler.AbandonFromOutsideAsync(fight, Pipe.Session.CharacterId);
            }
            Groups.DisconnectAll(Pipe.Session.CharacterId);
            _loader.Dispose();
        }
        finally
        {
            _reading.Cancel();
            await Pipe.DisposeAsync();
            await _drain.WaitAsync(TimeSpan.FromSeconds(5));
            _reading.Dispose();
            foreach (var (id, account) in _characters)
                DatabaseManager.DeleteCharacter(id, account);
            if (_administratorAccountFixture)
            {
                using var db = new SqliteConnection(Paths.AuthConnectionString);
                db.Open();
                using var command = db.CreateCommand();
                command.CommandText = "DELETE FROM Accounts WHERE Id=$id AND Login=$login;";
                command.Parameters.AddWithValue("$id", Account);
                command.Parameters.AddWithValue("$login", "qa-ai-admin-fixture-" + Account);
                Assert.Equal(1, command.ExecuteNonQuery());
            }
        }
    }
}
