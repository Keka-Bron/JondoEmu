#if JONDO_PROTOCOL_DECEMBER
using System.Collections.Concurrent;
using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.Tests.Economy;
using Jondo.Unity.World.Quests;
using Xunit;
using QuestEngine = Jondo.Unity.Server.Managers.Quests;

namespace Jondo.Unity.Tests.World;

[Collection("MapManager")]
public sealed class SourceFrescoTests
{
    [Theory]
    [InlineData(243140611L, 542157, 759)]
    [InlineData(243141122L, 542433, 760)]
    [InlineData(242353155L, 542552, 761)]
    [InlineData(243140867L, 542475, 762)]
    [InlineData(243007746L, 542671, 763)]
    [InlineData(243008258L, 542672, 764)]
    public Task Each_fresco_opens_its_native_picture_without_starting_or_advancing_a_quest(long map, int element, int document)
        => WithCharacter(map, async (session, frames) =>
        {
            await Click(session, element);
            Assert.Equal(document, Assert.Single(frames.OfType<DocumentReadingBeginEvent>()).DocumentId);
            Assert.True(session.State.DocumentOpen);
            Assert.False(session.State.Quests!.Active(2551));
            Assert.Equal(0, Equipment.HowMany(session, 34809));
            Assert.Equal(0, Equipment.HowMany(session, 34810));
            Assert.True(await ReadingItemHandler.CloseAsync(session));
            Assert.Equal(DialogType.DialogBook, Assert.Single(frames.OfType<DialogLeaveEvent>()).DialogType);
        });

    [Theory]
    [InlineData(243140611L, 542157, 759, 34809)]
    [InlineData(243141122L, 542433, 760, 34810)]
    public Task Opening_the_picture_keeps_the_quest_marker_and_repeated_reads_do_not_duplicate_it(long map, int element, int document, int marker)
        => WithCharacter(map, async (session, frames) =>
        {
            session.State.Quests!.Restore(2551, 3234, "", false);
            await Click(session, element);
            Assert.Equal(document, Assert.Single(frames.OfType<DocumentReadingBeginEvent>()).DocumentId);
            Assert.Equal(1, Equipment.HowMany(session, marker));
            await ReadingItemHandler.CloseAsync(session);
            await Click(session, element);
            Assert.Equal(2, frames.OfType<DocumentReadingBeginEvent>().Count());
            Assert.Equal(1, Equipment.HowMany(session, marker));
        });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task Reading_all_four_frescoes_validates_the_objective_only_after_the_prior_dialogue(bool ready)
        => WithCharacter(242353155, async (session, frames) =>
        {
            var journal = session.State.Quests!;
            journal.Restore(2551, 3234, ready ? "19560,19561,19562" : "19560,19561", false);
            var rows = new[] { (242353155L, 542552), (243140867L, 542475), (243007746L, 542671), (243008258L, 542672) };
            for (int i = 0; i < rows.Length; i++)
            {
                session.State.MapId = rows[i].Item1;
                await Click(session, rows[i].Item2);
                Assert.Equal(ready && i == rows.Length - 1, journal.ObjectiveDone(19563));
                await ReadingItemHandler.CloseAsync(session);
            }
            Assert.Equal(4, frames.OfType<DocumentReadingBeginEvent>().Count());
            Assert.Equal(ready ? 1 : 0, frames.OfType<QuestObjectiveValidatedEvent>().Count(e => e.ObjectiveId == 19563));
        });

    private static Task Click(GameSession session, int element)
        => InteractiveActionHandler.UseAsync(session, new(Interactives.SkillInstanceOf(element), element, null));

    internal static async Task WithCharacter(long map, Func<GameSession, ConcurrentQueue<GameEvent>, Task> test)
    {
        MapManager.Initialize();
        Assert.NotNull(MapManager.GetMapInfo(map));
        QuestEngine.Load();
        QuestEngine.ReloadContent();
        Interactives.Initialize();
        Readables.Forget();
        InteractiveMessages.Forget();
        InteractiveRegistry.Initialize();
        long account = 8_970_100_000 + Random.Shared.Next(1_000_000);
        long character = DatabaseManager.CreateCharacter(account, 1, "Fresco-QA", 8, 0, 1,
            [-1, -1, -1, -1, -1], map, 300, 0, 0, []);
        Assert.True(character > 0);
        var codec = new Recording();
        await using var pipe = await ClientPipe.OpenAsync(account, character, map, "Fresco-QA", codec);
        using var reading = new CancellationTokenSource();
        var drain = Task.Run(async () =>
        {
            var buffer = new byte[65536];
            try { while (await pipe.FromServer.ReadAsync(buffer, reading.Token) > 0) { } }
            catch (OperationCanceledException) { }
        });
        try
        {
            using var context = SessionContext.Push(pipe.Session);
            DatabaseManager.LoadCharacter(character);
            pipe.Session.State.Quests = new QuestLog(QuestEngine.Book!, () => 200, () => pipe.Session.MapId);
            await test(pipe.Session, codec.Events);
        }
        finally
        {
            reading.Cancel();
            await drain;
            DatabaseManager.DeleteCharacter(character, account);
        }
    }

    private sealed class Recording : IGameCodec
    {
        private readonly Jondo.Unity.Protocol.Game.Wire.GameCodec _codec = new();
        public readonly ConcurrentQueue<GameEvent> Events = new();
        public GameFrame Decode(ReadOnlySpan<byte> payload) => _codec.Decode(payload);
        public byte[] Encode(GameFrame message)
        {
            if (message.Content is GameEvent e) Events.Enqueue(e);
            return _codec.Encode(message);
        }
    }
}
#endif
