using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Xunit;

namespace Jondo.Unity.Tests.Combat;

public sealed partial class MapFightPresenceTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Opening_finishes_automatic_entries_and_dungeon_regrowth_before_a_followers_board(bool information)
    {
        using var fixture = new FightFixture();
        var fight = fixture.Fight;
        fight.BluePlacementCells.AddRange([312, 313, 314]);
        fight.RedPlacementCells.AddRange([270, 271, 272, 273]);
        using var opener = new Recipient(Person, Arena, Id);
        opener.Session.State.IsInFight = true;
        using var first = new Recipient(Person + 1, Map);
        using var last = new LoadingRecipient(Person + 2);
        var group = new MobSpawnManager.MobGroup
        {
            CellId = 270,
            Modular = true,
            Members = Enumerable.Range(0, 4).Select(_ => new MobSpawnManager.MobMember
            {
                Monster = new() { Id = 492, Look = "{101}" }, GradeIndex = 0, Level = 1,
            }).ToList(),
        };
        var party = Parties.Create(Person);
        Task? opening = null;
        Task<GameEntryResult>? ready = null;
        try
        {
            foreach (var follower in new[] { first.Session, last.Session })
            {
                Parties.Invite(party, follower.CharacterId, Person);
                Parties.Accept(party, follower.CharacterId);
                FightHandler.SetAutoOptions(follower.CharacterId, join: true, ready: false);
            }

            opening = OpenAsync();
            // A real asynchronous transport barrier: the first follower is completely in;
            // the second has received its arena but has not yet rebuilt the monster side.
            await Task.WhenAny(opening, last.AtArena.Task).WaitAsync(TimeSpan.FromSeconds(5));
            if (opening.IsCompleted) await opening; // Surface a failed native entry immediately.
            await last.AtArena.Task.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.False(opening.IsCompleted);
            Assert.Equal(new[] { Person, Person + 1, Person + 2 }, fight.Azul.Select(f => f.Id));
            var previousMonsters = fight.Rojo.Select(f => f.Id).ToArray();
            Assert.Equal(4, previousMonsters.Length);
            first.Codec.Frames.Clear();

            // This is the native packet path, with its own session turn and GameEntryBackend.
            // It must wait on the opening, rather than show a board made from that old roster.
            ready = DispatchPlacement(first.Session, information
                ? new MapInformationRequest((int)Arena)
                : new ContextReadyRequest(Arena));
            Assert.False(ready.IsCompleted);
            Assert.False(fight.HasPrepared(first.Session.CharacterId));
            Assert.Empty(first.Codec.Frames);

            last.Continue.TrySetResult();
            await opening.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Equal(GameEntryResult.Handled, await ready.WaitAsync(TimeSpan.FromSeconds(5)));
            Assert.True(first.Session.IsInWorld);
            Assert.True(fight.HasPrepared(first.Session.CharacterId));
            Assert.DoesNotContain(fight.Rojo, f => previousMonsters.Contains(f.Id));
            var board = first.Codec.Frames.Select(f => f.Content)
                .SkipWhile(e => e is not FightStartingEvent).ToArray();
            Assert.Single(board.OfType<FightStartingEvent>());
            Assert.Equal(fight.Todos.Select(f => f.Id),
                board.OfType<FightFighterShowEvent>().Select(e => e.Information.ActorId));
            Assert.Single(board.OfType<FightPlacementPossiblePositionsEvent>());
            Assert.IsType<AreaFightModifierUpdateEvent>(board[^1]);
            Assert.Equal(1, fight.Turno.CurrentCount);
        }
        finally
        {
            last.Continue.TrySetResult();
            // Drain both flows before removing their sessions or the fight, including on failure.
            if (opening != null) try { await opening.WaitAsync(TimeSpan.FromSeconds(5)); } catch { }
            if (ready != null) try { await ready.WaitAsync(TimeSpan.FromSeconds(5)); } catch { }
            FightHandler.SetAutoOptions(first.Session.CharacterId, false, false);
            FightHandler.SetAutoOptions(last.Session.CharacterId, false, false);
            Parties.Dissolve(party);
        }

        async Task OpenAsync()
        {
            using var context = SessionContext.Push(opener.Session);
            using var turn = await opener.Session.EnterTurnAsync();
            await FightHandler.OpenFightOnMapAsync(fight, group, 312);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Failed_opening_releases_the_fight_turn(bool transport)
    {
        using var fixture = new FightFixture();
        using var own = new Recipient(Person, Arena, Id, failTransport: transport);
        own.Codec.Fail = !transport;
        using var context = SessionContext.Push(own.Session);
        using var turn = await own.Session.EnterTurnAsync();
        await Assert.ThrowsAsync<IOException>(() => FightHandler.OpenFightOnMapAsync(fixture.Fight, null, 312));
        Assert.Equal(1, fixture.Fight.Turno.CurrentCount);
        await FightHandler.InTurnAsync(fixture.Fight, () => Task.CompletedTask).WaitAsync(TimeSpan.FromSeconds(5));
    }

    private sealed class LoadingRecipient : IDisposable
    {
        internal TaskCompletionSource AtArena { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal TaskCompletionSource Continue { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal GameSession Session { get; }

        internal LoadingRecipient(long character)
        {
            var codec = new RecordingCodec();
            Session = new(codec, async packet =>
            {
                Assert.Equal(new byte[] { 0x71 }, packet);
                if (codec.Frames[^1].Content is not MapCurrentEvent) return;
                AtArena.TrySetResult();
                await Continue.Task.WaitAsync(TimeSpan.FromSeconds(5));
            });
            Session.BindAccount(character + 1_000_000_000, 1);
            Session.State.CharacterId = character;
            Session.State.MapId = Map;
            Session.EnterWorld();
            Assert.True(SessionRegistry.Register(Session));
        }

        public void Dispose()
        {
            Continue.TrySetResult();
            SessionRegistry.Unregister(Session);
        }
    }
}
