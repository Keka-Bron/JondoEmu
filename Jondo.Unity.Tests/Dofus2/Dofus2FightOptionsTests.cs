using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Jondo.Dofus2.Protocol;
using Jondo.Unity.Launcher;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Dofus2;
using Jondo.Unity.Server.Managers;
using Xunit;
using Xunit.Abstractions;

namespace Jondo.Unity.Tests.Dofus2;

/// <summary>
/// Swords, fight options, spectators, challenges, souls and the small windows around a fight, with the messages the
/// 2.07 client is sent. Needs that client's files; without them only the rules that need none are checked.
/// </summary>
public sealed partial class Dofus2FightOptionsTests(ITestOutputHelper output)
{
    private const int Eniripsa = 7, Iop = 8;

    /// <summary>A character in the world over a real socket. What it is sent is read up to the answer to a ping.</summary>
    private sealed class Seat : IDisposable
    {
        private readonly TcpClient _client = new();
        private readonly List<byte> _pending = [];
        private readonly DbCharacter _character;

        public Dofus2Connection Connection { get; }
        public Dofus2Player Player => Connection.Player!;
        public int Id => (int)Player.ActorId;

        private Seat(int number, int breed, int sex, int level)
        {
            var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            _client.Connect(IPAddress.Loopback, ((IPEndPoint)listener.LocalEndpoint).Port);
            Connection = new Dofus2Connection(listener.AcceptTcpClient(), "test");
            listener.Stop();
            _character = new DbCharacter
                { Id = 990_000_000L + number, AccountId = 990_000_000L + number, Name = $"Tester-{number}", Breed = breed, Sex = sex, Level = level };
        }

        public static async Task<Seat> OnAsync(long map, int number, int breed = Iop, int sex = 0, int level = 100)
        {
            var seat = new Seat(number, breed, sex, level);
            seat.Connection.Player = Dofus2World.Load(seat.Connection, seat._character);
            Dofus2Souls.Set(seat.Player, Dofus2Souls.Most);
            seat.Player.MapId = map;
            seat.Player.CellId = Dofus2Maps.NearestWalkable(map, 280);
            await seat.DoAsync(new GameContextCreateRequestMessage());
            await seat.DoAsync(new MapInformationsRequestMessage { MapId = (uint)map });
            return seat;
        }

        /// <summary>The same character on a new connection, as after its game closed; not in the world yet.</summary>
        public Seat Again()
        {
            var seat = new Seat((int)(_character.Id - 990_000_000L), _character.Breed, _character.Sex, _character.Level);
            seat.Connection.Player = Dofus2World.Load(seat.Connection, seat._character);
            return seat;
        }

        public async Task<List<NetworkMessage>> DoAsync(NetworkMessage message)
        {
            await Dofus2World.HandleAsync(Connection, message);
            return await HeardAsync();
        }

        public async Task<List<NetworkMessage>> HeardAsync()
        {
            await Dofus2World.HandleAsync(Connection, new BasicPingMessage { Quiet = true });
            using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(20));
            var heard = new List<NetworkMessage>();
            var buffer = new byte[65536];
            while (true)
            {
                int read = await _client.GetStream().ReadAsync(buffer, limit.Token);
                Assert.True(read > 0, "the server closed the connection");
                _pending.AddRange(buffer.AsSpan(0, read).ToArray());
                var frames = new List<(ushort Id, byte[] Body)>();
                _pending.RemoveRange(0, MessageFraming.Unpack(_pending.ToArray(), frames));
                heard.AddRange(frames.Select(f => MessageFraming.Read(f.Id, f.Body)).OfType<NetworkMessage>());
                if (heard.OfType<BasicPongMessage>().Any()) return heard;
            }
        }

        public void Dispose()
        {
            if (Dofus2World.Online.Contains(Player)) Dofus2World.Leave(Connection);
            Connection.Close();
            _client.Dispose();
        }
    }

    private static T One<T>(IEnumerable<NetworkMessage> heard) => Assert.Single(heard.OfType<T>());
    private static bool Says(IEnumerable<NetworkMessage> heard, uint type, uint id) =>
        heard.OfType<TextInformationMessage>().Any(t => t.MsgType == type && t.MsgId == id);

    private static long _map;

    private async Task<bool> ReadyAsync()
    {
        if (!await Dofus2FrontendTests.StartAsync())
        {
            output.WriteLine("No 2.07 client found; nothing checked.");
            return false;
        }
        DatabaseManager.EnsureAuthDatabase();
        _map = Dofus2Phoenixes.Nearest(Dofus2Maps.Start.MapId)!.Value.Map;
        return true;
    }

    /// <summary>A fight against two weak monsters, attacked by this character and still being prepared.</summary>
    private static async Task<Dofus2Fight> AttackAsync(Seat seat, int kind = 0)
    {
        var weak = kind != 0 ? Dofus2Monsters.Kind(kind)!
            : Enumerable.Range(1, 3000).Select(Dofus2Monsters.Kind).First(k => k is { CanPlay: true, Grades.Count: > 0 } && k.Grades[0].Level < 10)!;
        var group = new Dofus2MonsterGroup { Id = -900 - seat.Id, MapId = seat.Player.MapId, CellId = seat.Player.CellId, Monsters = [(weak, 1), (weak, 1)] };
        var groups = Dofus2Monsters.On(seat.Player.MapId);
        lock (groups) groups.Add(group);
        await Dofus2Fight.StartAsync(seat.Player, group);
        return Assert.IsType<Dofus2Fight>(seat.Player.Fight);
    }

    private static GameFightJoinRequestMessage Join(Dofus2Fight fight, int leader) => new() { FighterId = leader, FightId = fight.Id };

    [Fact]
    public async Task Swords_show_the_fight_and_let_others_in_until_it_begins()
    {
        if (!await ReadyAsync()) return;
        using var leader = await Seat.OnAsync(_map, 1);
        using var friend = await Seat.OnAsync(_map, 2);
        using var other = await Seat.OnAsync(_map, 3);
        await friend.HeardAsync();
        var fight = await AttackAsync(leader);

        var heard = await friend.HeardAsync();
        var swords = One<GameRolePlayShowChallengeMessage>(heard).CommonsInfos;
        Assert.Equal(fight.Id, swords.FightId);
        Assert.Equal(leader.Id, swords.FightTeams[0].LeaderId);
        Assert.Equal(2, swords.FightTeams[1].TeamMembers.Count);
        Assert.Equal(1u, One<MapFightCountMessage>(heard).FightCount);
        // Whoever comes onto the map later finds them there.
        using (var late = await Seat.OnAsync(_map, 4))
            Assert.Contains(Dofus2Fight.SwordsOn(_map), s => s.FightId == fight.Id);

        await leader.DoAsync(new GameContextReadyMessage());
        heard = await friend.DoAsync(Join(fight, leader.Id));
        Assert.Equal((uint)GameContextEnum.FIGHT, (uint)One<GameContextCreateMessage>(heard).Context);
        Assert.Single(heard.OfType<GameFightStartingMessage>());
        heard = await friend.DoAsync(new GameContextReadyMessage());
        Assert.False(One<GameFightJoinMessage>(heard).IsFightStarted);
        Assert.Equal(4, heard.OfType<GameFightShowFighterMessage>().Count());
        heard = await leader.HeardAsync();
        Assert.Contains(heard.OfType<GameFightShowFighterMessage>(), f => f.Informations.ContextualId == friend.Id);
        Assert.Equal(2, One<GameFightUpdateTeamMessage>(heard).Team.TeamMembers.Count);

        // Nobody fights for the monsters.
        heard = await other.DoAsync(Join(fight, swords.FightTeams[1].LeaderId));
        Assert.Equal(FighterRefusedReasonEnum.INSUFFICIENT_RIGHTS, One<ChallengeFightJoinRefusedMessage>(heard).Reason);

        // Sent away by the leader, the friend is back on the map; only the leader can do it.
        await friend.DoAsync(new GameContextKickMessage { TargetId = leader.Id });
        Assert.Same(fight, leader.Player.Fight);
        await leader.DoAsync(new GameContextKickMessage { TargetId = friend.Id });
        heard = await friend.HeardAsync();
        Assert.Equal(friend.Id, One<GameFightLeaveMessage>(heard).CharId);
        Assert.Equal((uint)GameContextEnum.ROLE_PLAY, (uint)One<GameContextCreateMessage>(heard).Context);
        Assert.Null(friend.Player.Fight);

        await leader.DoAsync(new GameFightReadyMessage { IsReady = true });
        Assert.Contains((await other.HeardAsync()).OfType<GameRolePlayRemoveChallengeMessage>(), r => r.FightId == fight.Id);
        heard = await other.DoAsync(Join(fight, leader.Id));
        Assert.Equal(FighterRefusedReasonEnum.TOO_LATE, One<ChallengeFightJoinRefusedMessage>(heard).Reason);
        await EndAsync(fight, leader);
        Assert.DoesNotContain(Dofus2Fight.On(_map), f => f == fight);
    }

    /// <summary>Wins the fight for this character and waits for its results.</summary>
    private static async Task<List<NetworkMessage>> EndAsync(Dofus2Fight fight, Seat seat)
    {
        await fight.WinAsync(seat.Player);
        var heard = new List<NetworkMessage>();
        for (int i = 0; i < 100 && !heard.OfType<GameFightEndMessage>().Any(); i++)
        {
            await Task.Delay(100);
            heard.AddRange(await seat.HeardAsync());
        }
        Assert.Single(heard.OfType<GameFightEndMessage>());
        return heard;
    }

    [Fact]
    public async Task Whoever_leaves_the_preparation_can_come_back_to_it()
    {
        if (!await ReadyAsync()) return;
        using var leader = await Seat.OnAsync(_map, 41);
        using var friend = await Seat.OnAsync(_map, 42);
        using var other = await Seat.OnAsync(_map, 43);
        var fight = await AttackAsync(leader);
        await leader.DoAsync(new GameContextReadyMessage());
        await friend.DoAsync(Join(fight, leader.Id));
        await friend.DoAsync(new GameContextReadyMessage());
        Assert.Single((await friend.DoAsync(new GameContextQuitMessage())).OfType<GameFightEndMessage>());
        Assert.Null(friend.Player.Fight);
        await friend.DoAsync(new GameContextCreateRequestMessage());
        await friend.DoAsync(new MapInformationsRequestMessage { MapId = (uint)_map });

        // Who comes in meanwhile is not shown the one that left.
        await other.DoAsync(Join(fight, leader.Id));
        var heard = await other.DoAsync(new GameContextReadyMessage());
        Assert.DoesNotContain(heard.OfType<GameFightShowFighterMessage>(), f => f.Informations.ContextualId == friend.Id);

        Dofus2Souls.Set(friend.Player, Dofus2Souls.Most);
        await friend.DoAsync(Join(fight, leader.Id));
        Assert.Same(fight, friend.Player.Fight);
        heard = await friend.DoAsync(new GameContextReadyMessage());
        Assert.Single(heard.OfType<GameFightJoinMessage>());
        var shown = heard.OfType<GameFightShowFighterMessage>().Select(f => f.Informations).ToList();
        Assert.Equal(shown.Count, shown.Select(f => f.ContextualId).Distinct().Count());
        Assert.Equal(shown.Count, shown.Select(f => f.Disposition.CellId).Distinct().Count());
        Assert.True(Assert.IsType<GameFightCharacterInformations>(shown.Single(f => f.ContextualId == friend.Id)).Alive);
        await EndAsync(fight, leader);
    }

    [Fact]
    public async Task Closing_the_game_while_the_last_blow_is_shown_does_not_turn_a_won_fight()
    {
        if (!await ReadyAsync()) return;
        using var loser = await Seat.OnAsync(_map, 44);
        var winner = await Seat.OnAsync(_map, 45);
        await Dofus2Fight.StartDuelAsync(loser.Player, winner.Player);
        var fight = loser.Player.Fight!;
        foreach (var seat in new[] { loser, winner }) await seat.DoAsync(new GameContextReadyMessage());
        foreach (var seat in new[] { loser, winner }) await seat.DoAsync(new GameFightReadyMessage { IsReady = true });
        await loser.HeardAsync();
        int id = winner.Id;
        await fight.WinAsync(winner.Player);
        // The death is told inside a sequence: the client takes none outside.
        var heard = await loser.HeardAsync();
        int death = heard.FindIndex(m => m is GameActionFightDeathMessage);
        Assert.True(death > 0);
        Assert.Contains(heard.Take(death), m => m is SequenceStartMessage);
        Assert.Contains(heard.Skip(death), m => m is SequenceEndMessage);

        winner.Dispose();
        for (int i = 0; i < 100 && !heard.OfType<GameFightEndMessage>().Any(); i++)
        {
            await Task.Delay(100);
            heard.AddRange(await loser.HeardAsync());
        }
        var results = One<GameFightEndMessage>(heard).Results.OfType<FightResultPlayerListEntry>().ToList();
        Assert.True(results.Single(r => r.Id == id).Outcome > results.Single(r => r.Id == loser.Id).Outcome);
        Assert.Null(loser.Player.Fight);
    }

    [Fact]
    public async Task A_walk_cannot_cut_corners()
    {
        if (!await ReadyAsync()) return;
        using var walker = await Seat.OnAsync(_map, 46);
        var fight = await AttackAsync(walker);
        await walker.DoAsync(new GameContextReadyMessage());
        var heard = await walker.DoAsync(new GameFightReadyMessage { IsReady = true });
        for (int i = 0; i < 100 && !heard.OfType<GameFightTurnStartMessage>().Any(t => t.Id == walker.Id); i++)
        {
            foreach (var _ in heard.OfType<GameFightTurnReadyRequestMessage>().ToList()) heard.AddRange(await walker.DoAsync(new GameFightTurnReadyMessage { IsReady = true }));
            await Task.Delay(50);
            heard.AddRange(await walker.HeardAsync());
        }
        var stand = heard.OfType<GameFightSynchronizeMessage>().Last().Fighters.ToDictionary(f => f.ContextualId, f => f.Disposition.CellId);
        // Whoever played before may have walked.
        foreach (var move in heard.OfType<GameMapMovementMessage>()) stand[move.ActorId] = (int)(move.KeyMovements[^1] & 0xFFF);
        int from = stand[walker.Id];
        var (x, y) = Dofus2Maps.Point(from);
        bool Clear(int cell) => cell is >= 0 and < 560 && Dofus2Maps.IsWalkableInFight(_map, cell) && !stand.ContainsValue(cell);
        var (dx, dy) = new[] { (1, 1), (1, -1), (-1, 1), (-1, -1) }.First(d =>
            Clear(Dofus2Maps.CellAt(x + d.Item1, y + d.Item2)) && Clear(Dofus2Maps.CellAt(x + d.Item1, y)));
        uint corner = (uint)Dofus2Maps.CellAt(x + dx, y), end = (uint)Dofus2Maps.CellAt(x + dx, y + dy);
        heard = await walker.DoAsync(new GameMapMovementRequestMessage { KeyMovements = [(uint)from, end], MapId = (uint)_map });
        Assert.Empty(heard.OfType<GameMapMovementMessage>());
        Assert.Single(heard.OfType<GameMapNoMovementMessage>());
        heard = await walker.DoAsync(new GameMapMovementRequestMessage { KeyMovements = [(uint)from, corner, end], MapId = (uint)_map });
        Assert.NotEmpty(heard.OfType<GameMapMovementMessage>());
        await EndAsync(fight, walker);
    }

    [Fact]
    public async Task Fight_options_are_the_leaders_and_keep_people_out()
    {
        if (!await ReadyAsync()) return;
        using var leader = await Seat.OnAsync(_map, 5);
        using var other = await Seat.OnAsync(_map, 6);
        var fight = await AttackAsync(leader);
        await leader.DoAsync(new GameContextReadyMessage());
        await other.HeardAsync();

        async Task Toggle(uint option, bool on, uint line)
        {
            var mine = await leader.DoAsync(new GameFightOptionToggleMessage { Option = option });
            var state = One<GameFightOptionStateUpdateMessage>(mine);
            Assert.Equal((option, on), (state.Option, state.State));
            Assert.True(Says(mine, 0, line));
            Assert.Equal(on, One<GameFightOptionStateUpdateMessage>(await other.HeardAsync()).State);
        }

        await Toggle(3, true, 103);
        await Toggle(3, false, 104);
        await Toggle(2, true, 95);
        var heard = await other.DoAsync(Join(fight, leader.Id));
        Assert.Equal(FighterRefusedReasonEnum.TEAM_LIMITED_BY_MAINCHARACTER, One<ChallengeFightJoinRefusedMessage>(heard).Reason);
        await Toggle(2, false, 96);
        await Toggle(1, true, 93);
        await other.DoAsync(Join(fight, leader.Id));
        Assert.Null(other.Player.Fight);

        // In the leader's party it gets in.
        await leader.DoAsync(new PartyInvitationRequestMessage { Name = other.Player.Character.Name });
        uint party = One<PartyInvitationMessage>(await other.HeardAsync()).PartyId;
        await other.DoAsync(new PartyAcceptInvitationMessage { PartyId = party });
        await other.DoAsync(Join(fight, leader.Id));
        Assert.Same(fight, other.Player.Fight);
        await other.DoAsync(new GameContextReadyMessage());
        // The options are not everybody's to set.
        heard = await other.DoAsync(new GameFightOptionToggleMessage { Option = 0 });
        Assert.Empty(heard.OfType<GameFightOptionStateUpdateMessage>());
        // A cell shown is seen by the whole side.
        await other.DoAsync(new ShowCellRequestMessage { CellId = 300 });
        Assert.Equal((other.Id, 300u), One<ShowCellMessage>(await leader.HeardAsync()) is var shown ? (shown.SourceId, shown.CellId) : default);
        await EndAsync(fight, leader);
    }

    [Fact]
    public async Task Spectators_come_in_late_and_leave_when_the_fight_turns_secret()
    {
        if (!await ReadyAsync()) return;
        using var leader = await Seat.OnAsync(_map, 7);
        using var watcher = await Seat.OnAsync(_map, 8);
        var fight = await AttackAsync(leader);
        await leader.DoAsync(new GameContextReadyMessage());

        // Nothing to watch before it begins.
        Assert.True(Says(await watcher.DoAsync(Join(fight, 0)), 1, 57));
        await leader.DoAsync(new GameFightReadyMessage { IsReady = true });

        var line = Assert.Single(One<MapRunningFightListMessage>(await watcher.DoAsync(new MapRunningFightListRequestMessage())).Fights, f => f.FightId == fight.Id);
        Assert.True(line.FightStart > 0);
        Assert.False(line.FightSpectatorLocked);
        Assert.Equal([1u, 2u], line.FightTeams.Select(t => t.TeamMembersCount));
        var details = One<MapRunningFightDetailsMessage>(await watcher.DoAsync(new MapRunningFightDetailsRequestMessage { FightId = (uint)fight.Id }));
        Assert.Equal((3, 1u), (details.Names.Count, details.TeamSwap));
        Assert.Equal(leader.Player.Character.Name, details.Names[0]);

        var heard = await watcher.DoAsync(Join(fight, 0));
        Assert.Single(heard.OfType<GameFightStartingMessage>());
        heard = await watcher.DoAsync(new GameContextReadyMessage());
        var join = One<GameFightJoinMessage>(heard);
        Assert.True(join.IsSpectator && join.IsFightStarted);
        Assert.Equal(3, heard.OfType<GameFightShowFighterMessage>().Count());
        // The first round: the client shows one less than it is told.
        Assert.Equal(2u, Assert.Single(heard.OfType<GameFightSpectateMessage>()).GameTurn);
        Assert.Single(heard.OfType<GameFightTurnListMessage>());
        Assert.True(Says(await leader.HeardAsync(), 0, 36));

        heard = await watcher.DoAsync(new GameContextQuitMessage());
        Assert.Single(heard.OfType<GameFightLeaveMessage>());
        Assert.Null(watcher.Player.Fight);

        await watcher.DoAsync(new MapInformationsRequestMessage { MapId = (uint)_map });
        await watcher.DoAsync(Join(fight, 0));
        await watcher.DoAsync(new GameContextReadyMessage());
        await leader.DoAsync(new GameFightOptionToggleMessage { Option = 0 });
        Assert.Single((await watcher.HeardAsync()).OfType<GameFightLeaveMessage>());
        await watcher.DoAsync(new MapInformationsRequestMessage { MapId = (uint)_map });
        Assert.True(Says(await watcher.DoAsync(Join(fight, 0)), 1, 57));

        // Open again, the watcher sees the results too.
        await leader.DoAsync(new GameFightOptionToggleMessage { Option = 0 });
        await watcher.DoAsync(Join(fight, 0));
        await watcher.DoAsync(new GameContextReadyMessage());
        await EndAsync(fight, leader);
        heard = await watcher.HeardAsync();
        Assert.Single(heard.OfType<GameFightEndMessage>());
        Assert.Null(watcher.Player.Fight);
    }

    [Fact]
    public async Task A_player_whose_game_closed_comes_back_to_its_fight()
    {
        if (!await ReadyAsync()) return;
        using var leader = await Seat.OnAsync(_map, 9);
        using var friend = await Seat.OnAsync(_map, 10);
        var fight = await AttackAsync(leader);
        await leader.DoAsync(new GameContextReadyMessage());
        await friend.DoAsync(Join(fight, leader.Id));
        await friend.DoAsync(new GameContextReadyMessage());
        await leader.DoAsync(new GameFightReadyMessage { IsReady = true });
        await friend.DoAsync(new GameFightReadyMessage { IsReady = true });
        await leader.HeardAsync();

        long character = friend.Player.Character.Id;
        friend.Dispose();
        Assert.True(Dofus2Fight.Awaits(character));
        Assert.True(Says(await leader.HeardAsync(), 1, 182));

        using var back = friend.Again();
        var heard = await back.DoAsync(new GameContextCreateRequestMessage());
        Assert.Equal((uint)GameContextEnum.FIGHT, (uint)One<GameContextCreateMessage>(heard).Context);
        Assert.Single(heard.OfType<GameFightStartingMessage>());
        Assert.Same(fight, back.Player.Fight);
        Assert.False(Dofus2Fight.Awaits(character));
        heard = await back.DoAsync(new GameContextReadyMessage());
        Assert.False(One<GameFightJoinMessage>(heard).IsSpectator);
        Assert.Single(heard.OfType<GameFightResumeMessage>());
        Assert.Equal(4, heard.OfType<GameFightShowFighterMessage>().Count());
        await EndAsync(fight, leader);
        Assert.Single((await back.HeardAsync()).OfType<GameFightEndMessage>());
    }

    [Fact]
    public async Task A_fight_against_monsters_gives_a_challenge_and_says_how_it_went()
    {
        if (!await ReadyAsync()) return;
        using var leader = await Seat.OnAsync(_map, 11);
        var fight = await AttackAsync(leader);
        await leader.DoAsync(new GameContextReadyMessage());
        var heard = await leader.DoAsync(new GameFightReadyMessage { IsReady = true });
        var given = One<ChallengeInfoMessage>(heard);
        Assert.True(given.BaseXpBonus > 0);
        Assert.True(Says(heard, 0, 165));
        // The client draws the challenge into the fight's banner, which the start of the fight puts up.
        Assert.True(heard.FindIndex(m => m is GameFightStartMessage) < heard.IndexOf(given));
        var targets = One<ChallengeTargetsListMessage>(await leader.DoAsync(new ChallengeTargetsListRequestMessage { ChallengeId = given.ChallengeId }));
        Assert.Equal(targets.TargetIds.Count, targets.TargetCells.Count);
        heard.AddRange(await EndAsync(fight, leader));
        Assert.Equal(given.ChallengeId, One<ChallengeResultMessage>(heard).ChallengeId);
    }

    private static Dofus2Fighter Stand(int id, int team, int cell, Dofus2Player? player = null, int level = 100) => new()
        { Id = id, Team = team, Look = new EntityLook(), Level = level, Cell = cell, Life = 5000, MaxLife = 5000, Ap = 100, Mp = 6, Player = player };

    [Fact]
    public async Task Challenges_fail_by_what_the_characters_do()
    {
        if (!await ReadyAsync()) return;
        using var seat = await Seat.OnAsync(_map, 12);
        int cell = seat.Player.CellId;
        var (x, y) = Dofus2Maps.Point(cell);
        int beside = new[] { (1, 0), (0, 1), (-1, 0), (0, -1) }.Select(d => Dofus2Maps.CellAt(x + d.Item1, y + d.Item2))
            .First(c => c is >= 0 and < 560 && Dofus2Maps.IsWalkableInFight(_map, c));
        var me = Stand(seat.Id, 0, cell, seat.Player);
        var low = Stand(-1, 1, beside, level: 10);
        var high = Stand(-2, 1, 0, level: 20);
        var fight = Dofus2Fight.Of(_map, me, low, high);
        fight.Give([Dofus2Challenges.Barbarian, Dofus2Challenges.Mystic, Dofus2Challenges.Thrifty, Dofus2Challenges.Versatile,
            Dofus2Challenges.Limited, Dofus2Challenges.Untouchable, Dofus2Challenges.Cruel, Dofus2Challenges.Orderly, Dofus2Challenges.Females,
            Dofus2Challenges.Males]);
        Assert.Null(fight.ChallengeState(Dofus2Challenges.Barbarian));

        var punch = Dofus2Spells.Level(Dofus2Spells.Punch, 1)! with { CriticalFailure = 0 };
        await fight.CastAsync(me, punch, beside);
        Assert.True(low.Life < 5000);
        Assert.False(fight.ChallengeState(Dofus2Challenges.Mystic));
        Assert.Null(fight.ChallengeState(Dofus2Challenges.Barbarian));
        Assert.Null(fight.ChallengeState(Dofus2Challenges.Thrifty));

        low.Life = 1;
        await fight.CastAsync(me, punch, beside);
        Assert.False(low.Alive);
        Assert.False(fight.ChallengeState(Dofus2Challenges.Thrifty));
        Assert.False(fight.ChallengeState(Dofus2Challenges.Versatile));
        Assert.Null(fight.ChallengeState(Dofus2Challenges.Limited));
        Assert.Null(fight.ChallengeState(Dofus2Challenges.Untouchable));
        // The weakest fell first: right for «Cruel», wrong for «Orderly»; and by a man's hand.
        Assert.Null(fight.ChallengeState(Dofus2Challenges.Cruel));
        Assert.False(fight.ChallengeState(Dofus2Challenges.Orderly));
        Assert.False(fight.ChallengeState(Dofus2Challenges.Females));
        Assert.Null(fight.ChallengeState(Dofus2Challenges.Males));
        Assert.Equal(0, fight.ChallengeBonus);
    }

    [Fact]
    public async Task Challenges_are_drawn_only_where_they_make_sense()
    {
        if (!await ReadyAsync()) return;
        var alone = new[] { new Dofus2Challenges.Member(100, Iop, false, [1]) };
        var random = new Random(1);
        for (int i = 0; i < 300; i++)
        {
            int id = Assert.Single(Dofus2Challenges.Draw(1, alone, [10], random));
            Assert.True(Dofus2Challenges.Suits(id, alone, [10]));
            var two = Dofus2Challenges.Draw(2, alone, [10, 12], random);
            Assert.Equal(2, two.Count);
            Assert.False(Dofus2Challenges.Clash(two[0], two[1]));
        }
        // Too young a side is not given any.
        Assert.Empty(Dofus2Challenges.Draw(1, [new Dofus2Challenges.Member(2, Iop, false, [])], [1], random));
        Assert.True(Dofus2Challenges.Clash(Dofus2Challenges.Females, Dofus2Challenges.Males));
        Assert.False(Dofus2Challenges.Suits(Dofus2Challenges.Survivor, alone, [10]));
        Assert.False(Dofus2Challenges.Suits(Dofus2Challenges.Gardener, alone, [10]));
        Assert.True(Dofus2Challenges.Suits(Dofus2Challenges.Gardener, [alone[0] with { Spells = [367] }], [10]));
    }

    [Fact]
    public async Task Without_energy_a_character_is_a_tomb_then_a_soul_until_a_phoenix()
    {
        if (!await ReadyAsync()) return;
        using var seat = await Seat.OnAsync(_map, 13);
        using var witness = await Seat.OnAsync(_map, 14);
        Dofus2Souls.Set(seat.Player, 1500);
        await Dofus2Souls.DefeatedAsync(seat.Player, there: true);
        var heard = await seat.HeardAsync();
        Assert.Equal(500, Dofus2Souls.EnergyOf(seat.Player));
        Assert.Equal(500u, One<CharacterStatsListMessage>(heard).Stats.EnergyPoints);
        Assert.True(Says(heard, 0, 34) && Says(heard, 4, 11));
        await Dofus2Souls.GainAsync(seat.Player, 20);
        Assert.Equal(520, Dofus2Souls.EnergyOf(seat.Player));

        await Dofus2Souls.DefeatedAsync(seat.Player, there: true);
        Assert.Equal(1u, One<GameRolePlayPlayerLifeStatusMessage>(await seat.HeardAsync()).State);
        Assert.True(Dofus2Souls.IsTomb(seat.Player));
        Assert.Equal(24u, Dofus2World.LookOf(seat.Player).BonesId); // The cross on a grave.
        heard = await seat.DoAsync(new GameMapMovementRequestMessage { MapId = (uint)_map, KeyMovements = [(uint)seat.Player.CellId] });
        Assert.Single(heard.OfType<GameMapNoMovementMessage>());

        heard = await seat.DoAsync(new GameRolePlayFreeSoulRequestMessage());
        Assert.Equal(2u, One<GameRolePlayPlayerLifeStatusMessage>(heard).State);
        Assert.Equal(_map, seat.Player.MapId);
        await seat.DoAsync(new MapInformationsRequestMessage { MapId = (uint)_map });

        // The statue there has the skill, and gives life back.
        var statue = Dofus2Interactives.On(_map).First(e => e.Skills.Any(s => s.Skill == Dofus2Souls.RiseSkill));
        int skill = statue.Skills.Select((s, i) => (s.Skill, i)).First(s => s.Skill == Dofus2Souls.RiseSkill).i;
        await witness.HeardAsync();
        heard = await seat.DoAsync(new InteractiveUseRequestMessage { ElemId = (uint)statue.Id, SkillInstanceUid = (uint)(statue.Id * 8 + skill + 1) });
        Assert.Equal(0u, One<GameRolePlayPlayerLifeStatusMessage>(heard).State);
        Assert.Equal(1000, Dofus2Souls.EnergyOf(seat.Player));
        Assert.False(Dofus2Souls.IsDead(seat.Player));
        Assert.Contains((await witness.HeardAsync()).OfType<GameRolePlayShowActorMessage>(), a => a.Informations.ContextualId == seat.Id);
    }

    [Fact]
    public async Task Every_phoenix_of_the_content_stands_where_it_says()
    {
        if (!await ReadyAsync()) return;
        using var content = System.Text.Json.JsonDocument.Parse(System.IO.File.ReadAllText(Paths.ContentFile("dofus2/phoenixes.json")));
        foreach (var phoenix in content.RootElement.GetProperty("phoenixes").EnumerateArray())
        {
            long map = phoenix.GetProperty("map").GetInt64();
            Assert.Equal(map, Dofus2Phoenixes.Nearest(map)!.Value.Map);
            Assert.Contains(Dofus2Interactives.On(map), e => e.Skills.Any(s => s.Skill == Dofus2Souls.RiseSkill));
        }
    }

    [Fact]
    public async Task A_forgotten_spell_gives_its_points_back()
    {
        Assert.Equal([0, 1, 3, 6, 10, 15], Enumerable.Range(1, 6).Select(Dofus2SpellForget.CostOf));
        if (!await ReadyAsync()) return;
        // The masters who sell it: the Enutrof one, and those of the other temples (some of them).
        foreach (var (map, npc) in new[] { (17048578L, 440), (17043458L, 433), (17047554L, 434), (17049602L, 672), (17050626L, 443) })
            Assert.Contains(Dofus2Npcs.On(map), n => n.NpcId == npc);
        using var seat = await Seat.OnAsync(_map, 15);
        int spell = Dofus2Spells.Known(Iop, 100)[0];
        seat.Player.Progress.SpellLevels[spell] = 5;
        int before = seat.Player.Progress.SpellsPoints;
        var forget = new ValidateSpellForgetMessage { SpellId = (uint)spell };
        await seat.DoAsync(forget);
        Assert.Equal(5, seat.Player.Progress.SpellLevel(spell)); // Not without the window.
        await Dofus2SpellForget.OpenAsync(seat.Player);
        Assert.True(One<SpellForgetUIMessage>(await seat.HeardAsync()).Open);
        var heard = await seat.DoAsync(forget);
        var forgotten = One<SpellForgottenMessage>(heard);
        Assert.Equal(((uint)spell, 10u), (forgotten.SpellsId.Single(), forgotten.BoostPoint));
        Assert.Single(heard.OfType<LeaveDialogMessage>());
        Assert.Equal((1, before + 10), (seat.Player.Progress.SpellLevel(spell), seat.Player.Progress.SpellsPoints));
        seat.Player.Progress.SpellsPoints = before;
        seat.Player.Progress.Save();
    }

    [Fact]
    public async Task Gifts_wait_for_a_character_and_every_answer_is_answered()
    {
        if (!await ReadyAsync()) return;
        using var seat = await Seat.OnAsync(_map, 16);
        var connection = seat.Connection;
        connection.AccountId = seat.Player.Character.AccountId;
        foreach (var old in Dofus2Gifts.Of(connection.AccountId)) await Dofus2Gifts.AttributeAsync(connection, old.Id, 1, mine: true);
        await seat.HeardAsync();
        int item = Enumerable.Range(39, 5000).First(Dofus2Items.Exists);
        int gift = Dofus2Gifts.Offer(connection.AccountId, "A gift", "For the test", (item, 3));
        Assert.Equal((uint)gift, Assert.Single(Dofus2Gifts.List(connection.AccountId).Actions).Uid);

        // «Later» keeps it, and the client is still told it is done with.
        await Dofus2Gifts.AttributeAsync(connection, gift, 0, mine: false);
        Assert.False(One<StartupActionFinishedMessage>(await seat.HeardAsync()).Success);
        Assert.Single(Dofus2Gifts.Of(connection.AccountId));
        await Dofus2Gifts.AttributeAsync(connection, gift, seat.Player.Character.Id, mine: true);
        Assert.True(One<StartupActionFinishedMessage>(await seat.HeardAsync()).Success);
        Assert.Empty(Dofus2Gifts.Of(connection.AccountId));
        Assert.Contains(Dofus2Items.Load(seat.Player.Character.Id), i => i.Gid == item);
    }

    [Fact]
    public async Task Notices_stay_closed_and_reports_and_pings_are_taken()
    {
        if (!await ReadyAsync()) return;
        using var seat = await Seat.OnAsync(_map, 17);
        await seat.DoAsync(new NotificationResetMessage());
        await seat.DoAsync(new NotificationUpdateFlagMessage { Index = 33 });
        Assert.Equal([0, 2], Dofus2Notices.Of(seat.Player.Character.Id));
        // Coming into the game tells the client which are closed, and asks how the line is.
        var heard = await seat.DoAsync(new GameContextCreateRequestMessage());
        Assert.Equal([0, 2], One<NotificationListMessage>(heard).Flags);
        Assert.Single(heard.OfType<BasicLatencyStatsRequestMessage>());
        await seat.DoAsync(new NotificationResetMessage());
        Assert.Empty(Dofus2Notices.Of(seat.Player.Character.Id));

        await seat.DoAsync(new BasicLatencyStatsMessage { Latency = 20, SampleCount = 5, Max = 50 });
        await seat.DoAsync(new CharacterReportMessage { ReportedId = (uint)seat.Id, Reason = 1 });
        await seat.DoAsync(new ChatMessageReportMessage { SenderName = "Somebody", Content = "A line", Fingerprint = "", Reason = 2 });
        // A quest nobody here offers does not start.
        Assert.Empty((await seat.DoAsync(new QuestStartRequestMessage { QuestId = 1 })).OfType<QuestStartedMessage>());
    }

    [Fact]
    public async Task Party_members_follow_each_other_and_pledge_loyalty()
    {
        if (!await ReadyAsync()) return;
        using var leader = await Seat.OnAsync(_map, 18);
        using var member = await Seat.OnAsync(_map, 19);
        using var third = await Seat.OnAsync(_map, 20);
        await leader.DoAsync(new PartyInvitationRequestMessage { Name = member.Player.Character.Name });
        uint party = One<PartyInvitationMessage>(await member.HeardAsync()).PartyId;
        var details = One<PartyInvitationDetailsMessage>(await member.DoAsync(new PartyInvitationDetailsRequestMessage { PartyId = party }));
        Assert.Equal(((uint)leader.Id, 1, 1), (details.LeaderId, details.Members.Count, details.Guests.Count));
        await member.DoAsync(new PartyAcceptInvitationMessage { PartyId = party });

        var heard = await member.DoAsync(new PartyFollowMemberRequestMessage { PartyId = party, PlayerId = (uint)leader.Id });
        var status = One<PartyFollowStatusUpdateMessage>(heard);
        Assert.True(status.Success);
        Assert.Equal((uint)leader.Id, status.FollowedId);
        Assert.Equal((uint)leader.Id, One<CompassUpdatePartyMemberMessage>(heard).MemberId);
        status = One<PartyFollowStatusUpdateMessage>(await member.DoAsync(new PartyStopFollowRequestMessage { PartyId = party }));
        Assert.Equal((true, 0u), (status.Success, status.FollowedId));
        await member.HeardAsync();
        await leader.DoAsync(new PartyFollowThisMemberRequestMessage { PartyId = party, PlayerId = (uint)leader.Id, Enabled = true });
        Assert.Equal((uint)leader.Id, One<PartyFollowStatusUpdateMessage>(await member.HeardAsync()).FollowedId);

        Assert.True(One<PartyLoyaltyStatusMessage>(await member.DoAsync(new PartyPledgeLoyaltyRequestMessage { PartyId = party, Loyal = true })).Loyal);
        // Nobody else can invite it now, not even to an arena team.
        heard = await third.DoAsync(new PartyInvitationArenaRequestMessage { Name = member.Player.Character.Name });
        Assert.Single(heard.OfType<PartyCannotJoinErrorMessage>());
        Assert.Empty((await member.HeardAsync()).OfType<PartyInvitationMessage>());
        await member.DoAsync(new PartyPledgeLoyaltyRequestMessage { PartyId = party, Loyal = false });
        await third.DoAsync(new PartyInvitationArenaRequestMessage { Name = member.Player.Character.Name });
        uint arena = One<PartyInvitationMessage>(await member.HeardAsync()).PartyId;
        await member.DoAsync(new PartyAcceptInvitationMessage { PartyId = arena });
        Assert.Equal([third.Player, member.Player], Dofus2Parties.ArenaTeamOf(member.Player));

        int dungeon = Dofus2Dungeons.All.First().Id;
        await leader.DoAsync(new PartyInvitationDungeonRequestMessage { Name = third.Player.Character.Name, DungeonId = (uint)dungeon });
        Assert.Equal((uint)dungeon, One<PartyInvitationDungeonMessage>(await third.HeardAsync()).DungeonId);
        var ready = One<PartyInvitationDungeonDetailsMessage>(await third.DoAsync(new PartyInvitationDetailsRequestMessage { PartyId = party }));
        Assert.Equal(3, ready.PlayersDungeonReady.Count);

        // Gone into a dungeon, the leader may call the others; without the key they cannot follow.
        await leader.HeardAsync();
        await Dofus2Parties.OfferDungeonAsync(leader.Player, dungeon);
        Assert.Equal((uint)dungeon, One<TeleportBuddiesMessage>(await leader.HeardAsync()).DungeonId);
        await member.HeardAsync();
        await leader.DoAsync(new TeleportBuddiesAnswerMessage { Accept = true });
        heard = await member.HeardAsync();
        bool able = !One<TeleportBuddiesRequestedMessage>(heard).InvalidBuddiesIds.Contains((uint)member.Id);
        Assert.Equal(Dofus2Dungeons.HasKeys(member.Player, dungeon), able);
        Assert.Equal(able ? 1 : 0, heard.OfType<TeleportToBuddyOfferMessage>().Count());
    }

    [Fact]
    public async Task The_dungeon_finder_lists_who_looks_for_company()
    {
        if (!await ReadyAsync()) return;
        using var reader = await Seat.OnAsync(_map, 21);
        using var seeker = await Seat.OnAsync(_map, 22, Eniripsa, sex: 1);
        var dungeons = One<DungeonPartyFinderAvailableDungeonsMessage>(await reader.DoAsync(new DungeonPartyFinderAvailableDungeonsRequestMessage())).DungeonIds;
        Assert.NotEmpty(dungeons);
        var room = One<DungeonPartyFinderRoomContentMessage>(await reader.DoAsync(new DungeonPartyFinderListenRequestMessage { DungeonId = dungeons[0] }));
        Assert.Equal((dungeons[0], 0), (room.DungeonId, room.Players.Count));

        var heard = await seeker.DoAsync(new DungeonPartyFinderRegisterRequestMessage { DungeonIds = [dungeons[0]] });
        Assert.Equal([dungeons[0]], One<DungeonPartyFinderRegisterSuccessMessage>(heard).DungeonIds);
        var added = Assert.Single(One<DungeonPartyFinderRoomContentUpdateMessage>(await reader.HeardAsync()).AddedPlayers);
        Assert.Equal(((uint)seeker.Id, Eniripsa, true, 100u), (added.PlayerId, (int)added.Breed, added.Sex, added.Level));

        // Gone from the game, it is off the list.
        int id = seeker.Id;
        seeker.Dispose();
        Assert.Equal([(uint)id], One<DungeonPartyFinderRoomContentUpdateMessage>(await reader.HeardAsync()).RemovedPlayersIds);
        heard = await reader.DoAsync(new DungeonPartyFinderListenRequestMessage { DungeonId = 999999 });
        Assert.Single(heard.OfType<DungeonPartyFinderListenErrorMessage>());
    }

    [Fact]
    public void Arena_teams_are_dealt_whole_and_even()
    {
        var (first, second) = Dofus2Arena.Deal([(3, 100), (1, 100), (2, 100)]);
        Assert.Equal(["0", "1,2"], new[] { first, second }.Select(side => string.Join(',', side)).Order());
        // Two and two: the closest averages face each other, and nobody's team is split.
        (first, second) = Dofus2Arena.Deal([(2, 100), (2, 300)]);
        Assert.Equal((1, 1), (first.Count, second.Count));
        // A third pair has no room and waits.
        (first, second) = Dofus2Arena.Deal([(2, 100), (2, 100), (2, 100)]);
        Assert.Equal(2, first.Count + second.Count);
    }

    [Fact]
    public void Someone_back_in_a_fight_is_told_which_map_is_under_it()
    {
        // The client keeps its loading screen up until this message arrives.
        var map = Dofus2Fight.MapUnder(147768);
        Assert.Equal(147768u, map.MapId);
        Assert.Equal((uint)Dofus2Maps.SubAreaOf(147768), map.SubAreaId);
    }

    [Fact]
    public async Task What_a_monster_began_with_reaches_a_spectator_and_is_not_cast_again_for_who_comes_back()
    {
        if (!await ReadyAsync()) return;
        const int kind = 2918;
        int spell = Dofus2StartSpells.Of(kind)!.SpellId;
        using var leader = await Seat.OnAsync(_map, 21);
        using var friend = await Seat.OnAsync(_map, 22);
        using var watcher = await Seat.OnAsync(_map, 23);
        var fight = await AttackAsync(leader, kind);
        await leader.DoAsync(new GameContextReadyMessage());
        await friend.DoAsync(Join(fight, leader.Id));
        await friend.DoAsync(new GameContextReadyMessage());
        await leader.DoAsync(new GameFightReadyMessage { IsReady = true });
        var begun = await friend.DoAsync(new GameFightReadyMessage { IsReady = true });
        List<uint> Uids(IEnumerable<AbstractFightDispellableEffect> effects) => [.. effects.Where(e => e.SpellId == spell).Select(e => e.Uid).Order()];
        var cast = Uids(begun.OfType<GameActionFightDispellableEffectMessage>().Select(m => m.Effect));
        Assert.NotEmpty(cast);

        await watcher.DoAsync(Join(fight, 0));
        var heard = await watcher.DoAsync(new GameContextReadyMessage());
        Assert.Equal(cast, Uids(One<GameFightSpectateMessage>(heard).Effects.Select(e => e.Effect)));

        await leader.HeardAsync();
        friend.Dispose();
        using var back = friend.Again();
        await back.DoAsync(new GameContextCreateRequestMessage());
        heard = await back.DoAsync(new GameContextReadyMessage());
        Assert.Equal(cast, Uids(One<GameFightResumeMessage>(heard).Effects.Select(e => e.Effect)));
        Assert.Empty(Uids(heard.Concat(await leader.HeardAsync()).OfType<GameActionFightDispellableEffectMessage>().Select(m => m.Effect)));
        await EndAsync(fight, leader);
    }

    private static async Task BeginAsync(params Seat[] seats)
    {
        foreach (var seat in seats) await seat.DoAsync(new GameFightReadyMessage { IsReady = true });
    }

    private static void Swear(Seat seat, int side)
    {
        long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        Dofus2Alignment.Oaths.Set(seat.Player.Character.Id, side + Alignments.Neutral, now);
        Dofus2Alignment.Oaths.SetPvp(seat.Player.Character.Id, true);
        Dofus2Alignment.Oaths.AddHonour(seat.Player.Character.Id, 5000);
    }

    private static int HonourOf(Seat seat) => Dofus2Alignment.Oaths.Of(seat.Player.Character.Id).Honour;

    [Fact]
    public async Task Whoever_gives_an_assault_up_settles_nothing_for_who_stays_and_shares_no_victory()
    {
        if (!await ReadyAsync()) return;
        using var angel = await Seat.OnAsync(_map, 31);
        using var friend = await Seat.OnAsync(_map, 32);
        using var demon = await Seat.OnAsync(_map, 33);
        foreach (var seat in new[] { angel, friend }) Swear(seat, Dofus2Alignment.Bonta);
        Swear(demon, Dofus2Alignment.Brakmar);
        await Dofus2Fight.StartAggressionAsync(angel.Player, demon.Player);
        var fight = angel.Player.Fight!;
        foreach (var seat in new[] { angel, demon }) await seat.DoAsync(new GameContextReadyMessage());
        await friend.DoAsync(Join(fight, angel.Id));
        await friend.DoAsync(new GameContextReadyMessage());
        Assert.Same(fight, friend.Player.Fight);
        await BeginAsync(angel, friend, demon);
        var (before, left, foe) = (HonourOf(angel), HonourOf(friend), HonourOf(demon));

        await friend.DoAsync(new GameContextQuitMessage());
        Assert.Null(friend.Player.Fight);
        Assert.Equal((before, left, foe), (HonourOf(angel), HonourOf(friend), HonourOf(demon)));

        await angel.HeardAsync();
        await EndAsync(fight, angel);
        Assert.True(HonourOf(angel) > before, $"{before} then {HonourOf(angel)}, {foe} then {HonourOf(demon)}, {angel.Player.Level} against {demon.Player.Level}");
        Assert.True(HonourOf(demon) < foe);
        Assert.Equal(left, HonourOf(friend));
    }

    [Fact]
    public async Task A_prize_that_fails_keeps_nobody_else_in_the_fight()
    {
        if (!await ReadyAsync()) return;
        using var broken = await Seat.OnAsync(_map, 34);
        using var friend = await Seat.OnAsync(_map, 35);
        var fight = await AttackAsync(broken);
        await broken.DoAsync(new GameContextReadyMessage());
        await friend.DoAsync(Join(fight, broken.Id));
        await friend.DoAsync(new GameContextReadyMessage());
        await BeginAsync(broken, friend);
        await friend.HeardAsync();

        // Its prize cannot be worked out: there is nothing to write the experience on.
        var progress = typeof(Dofus2Player).GetField("<Progress>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic)!;
        var kept = progress.GetValue(broken.Player);
        progress.SetValue(broken.Player, null);
        try { await EndAsync(fight, friend); }
        finally { progress.SetValue(broken.Player, kept); }
        Assert.Null(friend.Player.Fight);
        Assert.DoesNotContain(fight, Dofus2Fight.On(_map));
    }

    [Fact]
    public async Task A_fight_nobody_is_in_any_more_is_called_off()
    {
        if (!await ReadyAsync()) return;
        var gone = await Seat.OnAsync(_map, 36);
        var fight = await AttackAsync(gone);
        await gone.DoAsync(new GameContextReadyMessage());
        await BeginAsync(gone);
        // A life neither side gets through, and as many rounds as are played without anybody.
        var fighters = (List<Dofus2Fighter>)typeof(Dofus2Fight).GetField("_fighters", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(fight)!;
        foreach (var fighter in fighters) fighter.Life = fighter.Kind is null ? 900_000 : 1_000_000;
        typeof(Dofus2Fight).GetField("_round", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(fight, 100);
        gone.Dispose();
        for (int i = 0; i < 300 && Dofus2Fight.On(_map).Contains(fight); i++) await Task.Delay(100);
        Assert.DoesNotContain(fight, Dofus2Fight.On(_map));
    }

    [Fact]
    public async Task Whoever_comes_back_as_its_fight_ends_enters_with_what_came_of_it()
    {
        if (!await ReadyAsync()) return;
        var lost = await Seat.OnAsync(_map, 37);
        using var friend = await Seat.OnAsync(_map, 38);
        var fight = await AttackAsync(friend);
        await friend.DoAsync(new GameContextReadyMessage());
        await lost.DoAsync(Join(fight, friend.Id));
        await lost.DoAsync(new GameContextReadyMessage());
        await BeginAsync(friend, lost);
        lost.Dispose();
        for (int i = 0; i < 50 && !Dofus2Fight.Awaits(lost.Player.Character.Id); i++) await Task.Delay(100);

        using var back = lost.Again();
        var chosen = back.Player;
        Assert.True(chosen.Awaited);
        await friend.HeardAsync();
        await EndAsync(fight, friend);

        var told = await back.DoAsync(new GameContextCreateRequestMessage());
        Assert.NotSame(chosen, back.Player);
        Assert.Null(back.Player.Fight);
        Assert.True(back.Player.Entered);
        Assert.Equal(GameContextEnum.ROLE_PLAY, told.OfType<GameContextCreateMessage>().Last().Context);
    }
}
