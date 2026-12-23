using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.Tests.Economy;
using Jondo.Unity.World.Quests;
using Microsoft.Data.Sqlite;
using Xunit;
using QuestEngine = Jondo.Unity.Server.Managers.Quests;

namespace Jondo.Unity.Tests.Quests;

[Collection(AlmanaxTests.AlmanaxClock)]
public sealed class QuestCraftProgressTests
{
    const long Character = 8_900_211_801;

    [Theory]
    [InlineData(1, 1, 1)]
    [InlineData(1, 2, 0)]
    [InlineData(3, 0, 0)]
    public async Task Mending_counts_only_new_cloth_after_the_request(int first, int second, int third)
    {
        DatabaseManager.EnsureProgressionTables();
        QuestEngine.Load();
        QuestEngine.ReloadContent();
        try
        {
            await using var p = await ClientPipe.OpenAsync(Character, Character, 201851907, codec: new RecordingCodec());
            using var scope = SessionContext.Push(p.Session);
            var log = Init(p.Session);
            var run = log.Restore(2118, 2773, null, false);
            run.Done.UnionWith([15871, 15872, 15873, 15874, 15875, 15876, 15877, 15881]);
            Task Make(int count) => QuestEngine.OnCraftedAsync(p.Session, new Dictionary<int, int> { [22113] = count });
            await Make(3);
            Assert.False(log.ObjectiveDone(15888));
            Assert.False(run.Counted.ContainsKey(15888));
            run.Done.Add(15882);
            int total = 0;
            foreach (int count in new[] { first, second, third })
            {
                await Make(count);
                total += count;
                Assert.Equal(total >= 3, log.ObjectiveDone(15888));
                Assert.Equal(total < 3 ? total : 0, run.Counted.GetValueOrDefault(15888));
            }
            await Make(1);
            Assert.False(run.Counted.ContainsKey(15888));
        }
        finally { Clean(); }
    }

    private static QuestLog Init(GameSession session)
    {
        session.State.CharacterLevel=200;
        var log = new QuestLog(QuestEngine.Book!,()=>session.State.CharacterLevel,()=>session.MapId);
        session.State.Quests=log;
        return log;
    }

    private static void Clean()
    {
        using var db=new SqliteConnection(DatabaseManager.WorldConnectionString); db.Open();
        using var cmd=db.CreateCommand();
        cmd.CommandText="DELETE FROM CharacterQuests WHERE CharacterId=$c; DELETE FROM CharacterAchievementCounters WHERE CharacterId=$c; DELETE FROM CharacterItems WHERE CharacterId=$c; DELETE FROM CharacterElements WHERE CharacterId=$c;";
        cmd.Parameters.AddWithValue("$c",Character);cmd.ExecuteNonQuery();
    }

    private sealed class RecordingCodec : IGameCodec
    {
        internal List<GameFrame> Frames = [];
        public byte[] Encode(GameFrame f) { Frames.Add(f); return [0x71,1]; }
        public GameFrame Decode(ReadOnlySpan<byte> payload) => throw new InvalidOperationException();
    }
}
