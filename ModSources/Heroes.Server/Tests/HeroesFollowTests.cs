using Heroes.Server;
using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Protocol.Game.Wire;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.Tests.Economy;
using Jondo.Unity.World.Fights;
using Jondo.Unity.World.Maps;
using Xunit;

namespace Jondo.Unity.Tests.World;

/// <summary>The heroes of a player who asks them not to follow: they stay where they are, and come back when asked to.</summary>
[Collection("Heroes gameplay")]
public sealed class HeroesFollowTests : IAsyncLifetime
{
    /// <summary>A street and the next one, and a dungeon of two rooms, all of our own.</summary>
    private const long Street = 9_552_000_001, Next = Street + 1, Room = Street + 2, SecondRoom = Street + 3;
    private const long RealMap = 191105026;
    private const int Dungeon = int.MaxValue - 14, Key = 999998;
    private static long _nextAccount = 9_970_000_000_000L + Random.Shared.NextInt64(1_000_000_000L) * 4;

    private readonly long _account = Interlocked.Add(ref _nextAccount, 4);
    private readonly Recorder _seen = new();
    private readonly CancellationTokenSource _reading = new();
    private readonly List<(long Id, long Account)> _characters = [];
    private HeroesTestPackage _package = new();
    private ClientPipe _pipe = null!;
    private Task _drain = Task.CompletedTask;
    private long _master, _near, _far;

    private GameSession Master => _pipe.Session;
    private HeroGroups Groups => _package.Groups;

    public async Task InitializeAsync()
    {
        if (!MapManager.Maps.ContainsKey(RealMap)) MapManager.Initialize();
        foreach (long map in new[] { Street, Next, Room, SecondRoom })
        {
            MapManager.Maps[map] = MapManager.Maps[RealMap];
            MapManager.WalkableCells[map] = Enumerable.Range(0, MapGeometry.MaxCells).ToHashSet();
        }
        var dungeon = new DungeonManager.Dungeon { Id = Dungeon, EntranceMapId = Street };
        dungeon.Rooms.AddRange([Room, SecondRoom]);
        dungeon.Required.Add((Key, 1));
        ((Dictionary<int, DungeonManager.Dungeon>)DungeonManager.All).Add(Dungeon, dungeon);
        ByRoom.Add(Room, [dungeon]);
        ByRoom.Add(SecondRoom, [dungeon]);

        (_master, _near, _far) = (Create("Guide"), Create("Near"), Create("Far"));
        _pipe = await ClientPipe.OpenAsync(_account, _master, Street, "Guide", _seen);
        using (SessionContext.Push(Master)) DatabaseManager.LoadCharacter(_master);
        Master.State.CellId = 60;
        _drain = Task.Run(async () =>
        {
            var buffer = new byte[65536];
            try { while (await _pipe.FromServer.ReadAsync(buffer, _reading.Token) > 0) { } }
            catch { }
        });
        Assert.Equal("ok", Groups.Connect(Master, _near));
        Assert.Equal("ok", Groups.Connect(Master, _far));
    }

    public async Task DisposeAsync()
    {
        using (SessionContext.Push(Master))
            if (FightHandler.FightById(Master.State.FightId) is { } fight)
                await FightHandler.AbandonFromOutsideAsync(fight, Master.CharacterId);
        _package.Dispose();
        _reading.Cancel();
        await _drain;
        SessionRegistry.Unregister(Master);
        await _pipe.DisposeAsync();
        ((Dictionary<int, DungeonManager.Dungeon>)DungeonManager.All).Remove(Dungeon);
        foreach (long room in new[] { Room, SecondRoom }) ByRoom.Remove(room);
        foreach (long map in new[] { Street, Next, Room, SecondRoom })
        {
            MapManager.Maps.Remove(map);
            MapManager.WalkableCells.Remove(map);
        }
        foreach (var (id, account) in _characters) DatabaseManager.DeleteCharacter(id, account);
    }

    [Fact]
    public async Task They_follow_unless_told_to_stay_and_come_back_when_told_to_follow()
    {
        Assert.True(Groups.Follows(_account));
        await WalkTo(200);
        Assert.InRange(MapGeometry.Distance(200, At(_near).Cell), 1, 3);

        Assert.Equal("ok", await Groups.SetFollowAsync(Master, false));
        var (near, far) = (At(_near), At(_far));
        await WalkTo(500);
        await GoTo(Next);
        Assert.Equal((near, far), (At(_near), At(_far)));
        // Whoever comes to that map sees them there, and nobody sees them on his.
        Assert.Equal([_near, _far], CompanionPresence.On(Street).Select(shown => shown.Character.Id).Order());
        Assert.Empty(CompanionPresence.On(Next));
        await GoTo(Street);
        Assert.Equal((near, far), (At(_near), At(_far)));
        Assert.Equal(2, CompanionPresence.On(Street).Count());

        await GoTo(Next);
        _seen.Clear();
        Assert.Equal("ok", await Groups.SetFollowAsync(Master, true));
        Assert.All(new[] { _near, _far }, hero => Assert.Equal(Next, At(hero).Map));
        Assert.NotEqual(At(_near).Cell, At(_far).Cell);
        Assert.InRange(MapGeometry.Distance(Master.State.CellId, At(_near).Cell), 1, 3);
        Assert.Empty(CompanionPresence.On(Street));
        await GoTo(Street);
        Assert.All(new[] { _near, _far }, hero => Assert.Equal(Street, At(hero).Map));
    }

    [Fact]
    public async Task On_his_own_map_they_walk_back_to_him()
    {
        await Groups.SetFollowAsync(Master, false);
        await WalkTo(500);
        _seen.Clear();
        await Groups.SetFollowAsync(Master, true);
        Assert.All(new[] { _near, _far }, hero => Assert.InRange(MapGeometry.Distance(500, At(hero).Cell), 1, 3));
        Assert.Equal(2, _seen.Of<GameMapMovementEvent>().Count());
    }

    [Fact]
    public async Task The_choice_is_kept_over_a_restart_and_is_the_accounts_alone()
    {
        await Groups.SetFollowAsync(Master, false);
        Restart();
        Assert.False(Groups.Follows(_account));
        Assert.True(Groups.Follows(_account + 1));

        // One connected now comes beside him, as ever, and stays there.
        Master.State.MapId = Next;
        Assert.Equal("ok", Groups.Connect(Master, _near));
        Assert.Equal(Next, At(_near).Map);
        await GoTo(Street);
        Assert.Equal(Next, At(_near).Map);

        await Groups.SetFollowAsync(Master, true);
        Restart();
        Assert.True(Groups.Follows(_account));
    }

    [Fact]
    public async Task Only_those_on_his_map_go_into_his_fight_and_are_back_where_they_stood()
    {
        await LeaveFarBehindAsync();
        await WalkTo(500);
        var near = At(_near);
        var fight = await OpenFightAsync(Next);
        Assert.NotNull(fight.Buscar(_near));
        Assert.Null(fight.Buscar(_far));

        await WinAsync(fight);
        Assert.False(CompanionSessions.SessionOf(_near)!.State.IsInFight);
        Assert.Equal(near, At(_near));
        Assert.Equal(Street, At(_far).Map);
        await GoTo(Street);
        Assert.Equal(near, At(_near));
    }

    [Fact]
    public async Task Told_to_follow_during_a_fight_they_come_when_it_is_over()
    {
        await LeaveFarBehindAsync();
        var fight = await OpenFightAsync(Next);
        Assert.Equal("ok", await Groups.SetFollowAsync(Master, true));
        Assert.Equal(Street, At(_far).Map);
        await WinAsync(fight);
        Assert.All(new[] { _near, _far }, hero => Assert.Equal(Next, At(hero).Map));
    }

    [Fact]
    public async Task One_who_leaves_a_fight_that_goes_on_finds_them_where_they_stood()
    {
        await LeaveFarBehindAsync();
        await WalkTo(500);
        var near = At(_near);
        long other = Create("Other", _account + 1);
        await using var pipe = await ClientPipe.OpenAsync(_account + 1, other, Next, "Other");
        try
        {
            var fight = await OpenFightAsync(Next, pipe);
            Assert.True(await FightHandler.JoinFightAsync(Master, fight, FightInstance.Azules, autoJoining: true));
            Assert.NotNull(fight.Buscar(_near));
            Assert.Null(fight.Buscar(_far));
            _seen.Clear();
            await FightHandler.LeavePlacementAsync(Master, fight);
            Assert.False(Master.State.IsInFight);
            Assert.Equal(Next, Master.MapId);
            Assert.Equal(near, At(_near));
            Assert.Equal(Street, At(_far).Map);
            // Free to come into his next one.
            await OpenFightAsync(Next);
            Assert.True(CompanionSessions.SessionOf(_near)!.State.IsInFight);
        }
        finally
        {
            using (SessionContext.Push(pipe.Session))
                if (FightHandler.FightById(pipe.Session.State.FightId) is { } fight)
                    await FightHandler.AbandonFromOutsideAsync(fight, other);
            SessionRegistry.Unregister(pipe.Session);
        }
    }

    [Fact]
    public async Task Beaten_those_who_fought_go_to_his_save_point_with_him()
    {
        await LeaveFarBehindAsync();
        var fight = await OpenFightAsync(Next);
        await FightHandler.LeavePlacementAsync(Master, fight);
        Assert.False(Master.State.IsInFight);
        Assert.NotEqual(Next, Master.MapId);
        Assert.Equal(Master.MapId, At(_near).Map);
        Assert.Equal(Street, At(_far).Map);
    }

    [Fact]
    public async Task A_hero_on_another_map_is_taken_in_hand_there_and_the_other_stays()
    {
        await LeaveFarBehindAsync();
        Master.State.CellId = 90;
        var far = At(_far);
        var near = At(_near);
        _seen.Clear();
        Assert.Equal("ok", await Groups.SwitchAsync(Master, _far));
        Assert.Equal(_far, Master.CharacterId);
        Assert.Equal(far, (Master.State.MapId, Master.State.CellId));
        Assert.Equal((Next, 90), At(_master));
        Assert.Equal(near, At(_near));
        // The client is sent to the other map.
        Assert.Contains(_seen.Of<MapCurrentEvent>(), sent => sent.MapId == Street);

        // And back, each still in his place; on the same map no map is loaded again.
        Assert.Equal("ok", await Groups.SwitchAsync(Master, _master));
        Assert.Equal((Next, 90), (Master.State.MapId, Master.State.CellId));
        _seen.Clear();
        Assert.Equal("ok", await Groups.SwitchAsync(Master, _near));
        Assert.Equal(near, (Master.State.MapId, Master.State.CellId));
        Assert.Equal((Next, 90), At(_master));
        Assert.Equal(far, At(_far));
        Assert.Empty(_seen.Of<MapCurrentEvent>());
    }

    [Fact]
    public async Task After_a_disconnect_they_are_where_he_had_left_them()
    {
        await LeaveFarBehindAsync();
        var (near, far) = (At(_near), At(_far));
        await WalkTo(500);
        Groups.MasterLeft(Master);
        Assert.Null(CompanionSessions.SessionOf(_far));
        Groups.Regroup(Master);
        Assert.Equal((near, far), (At(_near), At(_far)));
    }

    [Fact]
    public async Task Those_beside_him_pass_the_dungeons_doors_with_him_and_the_others_pay_no_key()
    {
        await Groups.SetFollowAsync(Master, false);
        CompanionSessions.SessionOf(_far)!.State.MapId = Next;
        foreach (long owner in new[] { _master, _near, _far })
            Assert.True(DatabaseManager.InsertCharacterItem(DatabaseManager.NextItemUid(), owner, Key, 1, Equipment.Bag, null));
        using (await Master.EnterTurnAsync())
        using (SessionContext.Push(Master))
        {
            foreach (var session in new[] { Master, CompanionSessions.SessionOf(_near)!, CompanionSessions.SessionOf(_far)! })
                Equipment.LoadFrom(session);
            Assert.True(await DungeonHandler.AtTheDoorAsync(Master, Street));
        }
        Assert.Equal((Room, Room, Next), (Master.MapId, At(_near).Map, At(_far).Map));
        Assert.DoesNotContain(DatabaseManager.LoadInventory(_near), item => item.ItemId == Key);
        Assert.Contains(DatabaseManager.LoadInventory(_far), item => item.ItemId == Key);

        // Walking about the room leaves them; the next room and the way out do not.
        var near = At(_near);
        await WalkTo(500);
        Assert.Equal(near, At(_near));
        await GoTo(SecondRoom);
        Assert.Equal((SecondRoom, Next), (At(_near).Map, At(_far).Map));
        await GoTo(Street);
        Assert.Equal((Street, Next), (At(_near).Map, At(_far).Map));
        await GoTo(Next);
        Assert.Equal(Street, At(_near).Map);
    }

    [Fact]
    public async Task In_a_room_the_party_leaves_in_halves_he_goes_on_alone_and_those_left_there_still_count()
    {
        await Groups.SetFollowAsync(Master, false);
        await GoTo(Room);
        DungeonManager.Get(Dungeon)!.ApartRooms.UnionWith([Room, SecondRoom]);
        Assert.Equal((Room, Room), (At(_near).Map, At(_far).Map));

        await GoTo(SecondRoom);
        Assert.Equal((SecondRoom, Room, Room), (Master.MapId, At(_near).Map, At(_far).Map));
        Assert.Equal(new[] { _near, _far }.Order(), CompanionPresence.On(Room).Select(hero => hero.Character.Id).Order());

        // Taken in hand where he was left, the one played before stays in the other room.
        Assert.Equal("ok", await Groups.SwitchAsync(Master, _near));
        Assert.Equal((Room, SecondRoom), (Master.MapId, At(_master).Map));
        Assert.Contains(_master, CompanionPresence.On(SecondRoom).Select(hero => hero.Character.Id));

        // Following, they all go on together as everywhere.
        await Groups.SetFollowAsync(Master, true);
        await GoTo(SecondRoom);
        Assert.Equal((SecondRoom, SecondRoom), (At(_master).Map, At(_far).Map));
    }

    [Fact]
    public async Task A_dungeons_fight_that_moves_him_on_moves_those_beside_him()
    {
        await Groups.SetFollowAsync(Master, false);
        CompanionSessions.SessionOf(_far)!.State.MapId = Next;
        await GoTo(Room);
        Assert.Equal(Room, At(_near).Map);
        // One place only: he does not fight, and goes on with him all the same.
        var hooks = (Jondo.Unity.ServerMods.IFightParticipantPolicy)Groups;
        Assert.Empty(hooks.SelectOpeningParticipants(_master, 0));
        Master.State.MapId = SecondRoom;
        await hooks.RestoreFollowerPresenceAsync(Master);
        Assert.Equal((SecondRoom, Next), (At(_near).Map, At(_far).Map));
    }

    [Fact]
    public async Task Nobody_goes_into_his_haven_bag_nor_is_left_in_it()
    {
        Merkasako.Initialize();
        HavenBagStore.Initialize();
        long bag = Merkasako.MapOfTheme(Merkasako.Themes.First());
        await Groups.SetFollowAsync(Master, false);
        HavenBagStore.SetEntry(_master, Street, 60);
        await GoTo(bag);
        Assert.Equal((Street, Street), (At(_near).Map, At(_far).Map));

        // Taking in hand one who is outside: the owner is found at the door of his bag, not in it.
        Assert.Equal("ok", await Groups.SwitchAsync(Master, _near));
        Assert.Equal(Street, Master.MapId);
        Assert.Equal((Street, 60), At(_master));

        // One who was in it before comes out with him.
        await Groups.SetFollowAsync(Master, true);
        await GoTo(bag);
        Assert.Equal(bag, At(_far).Map);
        await Groups.SetFollowAsync(Master, false);
        await GoTo(Next);
        Assert.Equal(Next, At(_far).Map);
    }

    [Theory]
    [InlineData("es")]
    [InlineData("en")]
    [InlineData("fr")]
    [InlineData("pt")]
    [InlineData("ru")]
    public async Task Any_player_can_ask_for_it_in_the_chat(string language)
    {
        Master.State.Language = language;
        async Task<string> Say(string line)
        {
            _seen.Clear();
            using var context = SessionContext.Push(Master);
            Assert.True(await CommandHandler.TryHandleAsync(Master, line));
            return Assert.Single(_seen.Of<TextInformationEvent>().SelectMany(text => text.Parameters));
        }

        Assert.Equal(HeroQuestTexts.Get(language, "hero.follow.ison"), await Say(".hfollow"));
        Assert.Equal(HeroQuestTexts.Get(language, "hero.follow.off"), await Say(".hfollow off"));
        Assert.False(Groups.Follows(_account));
        await GoTo(Next);
        Assert.Equal(HeroQuestTexts.Get(language, "hero.follow.isoff"), await Say(".hfollow"));
        Assert.Equal(HeroQuestTexts.Get(language, "hero.follow.on"), await Say(".HFOLLOW ON"));
        Assert.Equal((Next, Next), (At(_near).Map, At(_far).Map));
    }

    /// <summary>The master and one hero on the next map, the other left on the street.</summary>
    private async Task LeaveFarBehindAsync()
    {
        await GoTo(Next);
        await Groups.SetFollowAsync(Master, false);
        CompanionSessions.SessionOf(_far)!.State.MapId = Street;
    }

    private void Restart()
    {
        _package.Dispose();
        _package = new();
    }

    private async Task<FightInstance> OpenFightAsync(long map, ClientPipe? by = null)
    {
        var pipe = by ?? _pipe;
        var group = new MobSpawnManager.MobGroup
        {
            MobId = -pipe.Session.CharacterId,
            Members = [new() { Monster = new() { Id = 0, Look = "{1}" }, Level = 10 }],
        };
        await FightHandler.InitiateFightFromMobCollision(pipe.Session, group, map, arenaMapId: RealMap);
        return Assert.IsType<FightInstance>(FightHandler.FightById(pipe.Session.State.FightId));
    }

    private async Task WinAsync(FightInstance fight)
    {
        fight.CancelPlacementTimer();
        fight.StartFight();
        Assert.Single(fight.Rojo).CurrentHP = 0;
        using var context = SessionContext.Push(Master);
        Assert.True(await FightHandler.CheckFightOverAsync(_pipe.ToClient, fight));
        await FightHandler.HandleCombatConfirmationAsync(Master, new FightTurnReadyRequest(false));
        Assert.Null(FightHandler.FightById(fight.FightId));
    }

    private async Task WalkTo(int cell)
    {
        using var turn = await Master.EnterTurnAsync();
        int from = Master.State.CellId;
        Master.State.CellId = cell;
        await CompanionPresence.MasterWalkedAsync(Master, [from, cell]);
    }

    private async Task GoTo(long map)
    {
        var before = Master.Map;
        Master.State.MapId = map;
        await SessionRegistry.AnunciarMudanzaAsync(Master, before);
    }

    private static (long Map, int Cell) At(long hero)
    {
        var state = CompanionSessions.SessionOf(hero)!.State;
        return (state.MapId, state.CellId);
    }

    private static Dictionary<long, List<DungeonManager.Dungeon>> ByRoom
        => (Dictionary<long, List<DungeonManager.Dungeon>>)typeof(DungeonManager)
            .GetProperty("_byRoom", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!.GetValue(null)!;

    private long Create(string name, long account = 0)
    {
        account = account == 0 ? _account : account;
        long id = DatabaseManager.CreateCharacter(account, 1, name + "-" + Guid.NewGuid().ToString("N")[..6], 8, 0, 1,
            [-1, -1, -1, -1, -1], Street, 50, 0, 0, []);
        _characters.Add((id, account));
        return id;
    }

    private sealed class Recorder : IGameCodec
    {
        private readonly GameCodec _real = new();
        private readonly System.Collections.Concurrent.ConcurrentQueue<GamePayload> _sent = new();

        public IEnumerable<T> Of<T>() => _sent.OfType<T>();
        public void Clear() => _sent.Clear();
        public GameFrame Decode(ReadOnlySpan<byte> payload) => _real.Decode(payload);
        public byte[] Encode(GameFrame message)
        {
            _sent.Enqueue(message.Content);
            return _real.Encode(message);
        }
    }
}
