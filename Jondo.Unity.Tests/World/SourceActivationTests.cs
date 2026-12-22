using System;
using System.Collections.Concurrent;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.Tests.Economy;
using Xunit;
using QuestEngine = Jondo.Unity.Server.Managers.Quests;

namespace Jondo.Unity.Tests.World;

/// <summary>Explicit 3.8 data-root smoke test: missing Source assets must fail, not pass by skipping.</summary>
[Collection("MapManager")]
public sealed class SourceActivationTests
{
    [Fact]
    public async Task Joris_starts_Open_Source_and_the_portal_then_reaches_the_lake_and_its_zaap()
    {
        if (!string.Equals(Jondo.Unity.Protocol.Game.Wire.GameCodec.JondoVersion, "3.8.2.5", StringComparison.Ordinal)) return;
        const long portal = 88213273, lake = 243140612;
        const int joris = 8027, element = 542136, quest = 2551;
        MapManager.Initialize();
        QuestEngine.Load();
        QuestEngine.ReloadContent();
        Interactives.Initialize();
        TeleportManager.Initialize();
        Npcs.Initialize();
        Assert.NotNull(MapManager.GetMapInfo(lake));
        Assert.NotNull(Npcs.EnsureTemplate(joris));
        Assert.NotNull(QuestEngine.Book.Of(quest));
        Assert.Contains(Interactives.ElementsOf(portal), e => e.Id == element);
        Assert.True(TeleportManager.TryGet(portal, element, out var route));
        Assert.Equal(lake, route.DestinationMapId);
        Assert.NotNull(Interactives.ZaapOf(lake));
        var npc = Assert.Single(Npcs.OnMap(portal), n => n.NpcId == joris);
        long account = 8_970_000_000 + Random.Shared.Next(1_000_000);
        long character = DatabaseManager.CreateCharacter(account, 1, "Source-QA", 8, 0, 1,
            [-1, -1, -1, -1, -1], portal, 301, 0, 0, []);
        Assert.True(character > 0);
        var codec = new Recording();
        await using var pipe = await ClientPipe.OpenAsync(account, character, portal, "Source-QA", codec);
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
            QuestEngine.LoadFrom(character);
            Assert.False(QuestEngine.Log.Active(quest));
            MapStagings.Forget();
            Assert.DoesNotContain(107, MapStagings.OnArrival(portal));
            await TeleportHandler.UseAsync(pipe.Session, element, route.SkillId);
            Assert.Equal(portal, pipe.Session.State.MapId);
            await NpcHandler.InteractAsync(pipe.Session, new(Npcs.Talk, portal, checked((int)npc.ContextualId)));
            var question = codec.Frames.Select(f => f.Content).OfType<NpcDialogQuestionEvent>().Last();
            Assert.Contains(question.VisibleReplies, r => r.ReplyId == 83653);
            await NpcHandler.ReplyAsync(pipe.Session, new(83653));
            Assert.True(QuestEngine.Log.Active(quest));
            Assert.Contains(codec.Frames.Select(f => f.Content).OfType<StagingEvent>(), e => e.StagingId == 107);
            Assert.Contains(107, MapStagings.OnArrival(portal));
            await NpcHandler.ReplyAsync(pipe.Session, new(83652));
            await TeleportHandler.UseAsync(pipe.Session, element, route.SkillId);
            Assert.Equal(lake, pipe.Session.State.MapId);
            Assert.Contains(Npcs.OnMap(lake), n => n.NpcId == joris);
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
        public readonly ConcurrentQueue<GameFrame> Frames = new();
        public GameFrame Decode(ReadOnlySpan<byte> payload) => _codec.Decode(payload);
        public byte[] Encode(GameFrame message)
        {
            Frames.Enqueue(message);
            return _codec.Encode(message);
        }
    }
}
