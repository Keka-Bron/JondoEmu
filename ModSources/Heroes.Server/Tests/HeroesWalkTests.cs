using System.Collections.Concurrent;
using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Protocol.Game.Wire;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.Tests.Economy;
using Jondo.Unity.World.Maps;
using Xunit;

namespace Jondo.Unity.Tests.World;

/// <summary>
/// The heroes behind a master who changes his mind on the way: a client puts whoever it is told to move on the first cell of
/// the path, so each new walk has to start where that client has the hero, at that very moment.
/// </summary>
[Collection("Heroes gameplay")]
public sealed class HeroesWalkTests : IAsyncLifetime
{
    /// <summary>An open field of our own.</summary>
    private const long Map = 9_551_000_001;
    private const int Lag = 8;
    private static long _nextAccount = 9_980_000_000_000L + Random.Shared.NextInt64(1_000_000_000L) * 4;

    private readonly long _account = Interlocked.Add(ref _nextAccount, 4);
    private readonly HandClock _clock = new();
    private readonly HeroesTestPackage _package = new();
    private readonly List<long> _characters = [];
    private readonly CancellationTokenSource _reading = new();
    private Timed _seen = null!;
    private ClientPipe _pipe = null!;
    private Task _drain = Task.CompletedTask;

    public async Task InitializeAsync()
    {
        FollowerWalks.UseForTests(_clock);
        MapManager.WalkableCells[Map] = Enumerable.Range(0, MapGeometry.MaxCells).ToHashSet();
        _seen = new Timed(_clock);
        _pipe = await ClientPipe.OpenAsync(_account, Create("Guide"), Map, "Guide", _seen);
        _pipe.Session.State.CellId = 60;
        _drain = Task.Run(async () =>
        {
            var buffer = new byte[65536];
            try { while (await _pipe.FromServer.ReadAsync(buffer, _reading.Token) > 0) { } }
            catch { }
        });
    }

    public async Task DisposeAsync()
    {
        _package.Dispose();
        FollowerWalks.UseForTests(null);
        _reading.Cancel();
        await _drain;
        await _pipe.DisposeAsync();
        MapManager.WalkableCells.Remove(Map);
        foreach (long id in _characters) DatabaseManager.DeleteCharacter(id, _account);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(4)]
    public async Task They_go_on_from_the_cell_they_have_got_to_however_often_he_clicks(int many)
    {
        var heroes = Enumerable.Range(0, many).Select(i => Create("Hero" + i)).ToArray();
        foreach (long hero in heroes) Assert.Equal("ok", _package.Groups.Connect(_pipe.Session, hero));

        await Click(500);
        await Pass(700);
        await Click(80);
        // Again before they have stepped on the cell where they turn.
        await Pass(30);
        await Click(300);
        await Pass(410);
        await Click(520);
        await Pass(20_000);

        foreach (long hero in heroes)
        {
            var walks = _seen.Walks(hero);
            Assert.True(walks.Count >= 3, $"only {walks.Count} walks");
            for (int i = 1; i < walks.Count; i++) AssertNoJump(walks[i - 1], walks[i]);
            Assert.Equal(CompanionSessions.SessionOf(hero)!.State.CellId, walks[^1].Cells[^1]);
        }
        // Each on a cell of its own at the end, beside him.
        Assert.Equal(many, heroes.Select(hero => CompanionSessions.SessionOf(hero)!.State.CellId).Distinct().Count());
        Assert.All(heroes, hero => Assert.InRange(MapGeometry.Distance(520, CompanionSessions.SessionOf(hero)!.State.CellId), 1, 3));
    }

    [Fact]
    public async Task One_who_is_on_his_way_when_the_master_leaves_the_map_is_not_told_to_go_on()
    {
        long hero = Create("Late");
        Assert.Equal("ok", _package.Groups.Connect(_pipe.Session, hero));
        await Click(500);
        await Pass(700);
        await Click(80);
        int told = _seen.Walks(hero).Count;
        MapManager.WalkableCells[Map + 1] = MapManager.WalkableCells[Map];
        try
        {
            _pipe.Session.State.MapId = Map + 1;
            await CompanionPresence.MasterMovedAsync(_pipe.Session, Map);
            await Pass(5_000);
            Assert.Equal(told, _seen.Walks(hero).Count);
        }
        finally { MapManager.WalkableCells.Remove(Map + 1); }
    }

    /// <summary>Where the client has him when the next walk comes, by the time it takes over each cell.</summary>
    private static void AssertNoJump(Seen before, Seen next)
    {
        var gait = Gait.Of(before.Cells.Count, mounted: false);
        double at = 0, since = (next.At - before.At).TotalMilliseconds;
        int cell = 0;
        while (cell < before.Cells.Count - 1 && at + gait.Step(before.Cells[cell], before.Cells[cell + 1]) + Lag <= since + 2)
            at += gait.Step(before.Cells[cell], before.Cells[++cell]) + Lag;
        Assert.Equal(before.Cells[cell], next.Cells[0]);
        if (cell < before.Cells.Count - 1) Assert.InRange(since - at, -2, 2);
    }

    private async Task Click(int cell)
    {
        using var turn = await _pipe.Session.EnterTurnAsync();
        int from = _pipe.Session.State.CellId;
        _pipe.Session.State.CellId = cell;
        await CompanionPresence.MasterWalkedAsync(_pipe.Session, [from, cell]);
    }

    // Off the test's own context, so that what waits on the clock goes on at its time and not after.
    private Task Pass(int milliseconds) => Task.Run(() =>
    {
        for (int i = 0; i < milliseconds; i++) _clock.Advance(TimeSpan.FromMilliseconds(1));
    });

    private long Create(string name)
    {
        long id = DatabaseManager.CreateCharacter(_account, 1, name + "-" + Guid.NewGuid().ToString("N")[..6], 8, 0, 1,
            [-1, -1, -1, -1, -1], Map, 50, 0, 0, []);
        _characters.Add(id);
        return id;
    }

    private sealed record Seen(TimeSpan At, IReadOnlyList<int> Cells);

    private sealed class Timed(TimeProvider clock) : IGameCodec
    {
        private readonly GameCodec _real = new();
        private readonly ConcurrentQueue<(TimeSpan At, GamePayload Content)> _frames = new();

        public List<Seen> Walks(long who) => _frames.Where(frame => frame.Content is GameMapMovementEvent move && move.CharacterId == who)
            .Select(frame => new Seen(frame.At, ((GameMapMovementEvent)frame.Content).Cells)).ToList();

        public GameFrame Decode(ReadOnlySpan<byte> payload) => _real.Decode(payload);
        public byte[] Encode(GameFrame message)
        {
            _frames.Enqueue((clock.GetElapsedTime(0), message.Content));
            return _real.Encode(message);
        }
    }
}
