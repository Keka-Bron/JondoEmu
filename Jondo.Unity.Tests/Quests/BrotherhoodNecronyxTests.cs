using Jondo.Unity.Server;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.Tests.Economy;
using Microsoft.Data.Sqlite;
using Xunit;
using QuestEngine = Jondo.Unity.Server.Managers.Quests;

namespace Jondo.Unity.Tests.Quests;

[Collection(AlmanaxTests.AlmanaxClock)]
public sealed class BrotherhoodNecronyxTests
{
    private const long Character = 8_900_193_901, Forge = 188220416;
    private const int Quest = 1939, Step = 2579;
    private static readonly (int Item, int Count)[] Ingredients =
        [(17995,5),(17992,5),(17994,5),(17991,5),(17993,5),(17988,3),(15691,3),(15414,2)];

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Ritual_consumes_every_remaining_ingredient_in_order_and_gives_one_doll(bool resume)
    {
        DatabaseManager.EnsureProgressionTables(); Clean();
        QuestEngine.Load(); QuestEngine.ReloadContent(); Npcs.Initialize();
        try
        {
            await using var p = await ClientPipe.OpenAsync(Character, Character, Forge);
            using var scope = SessionContext.Push(p.Session);
            p.Session.State.CharacterLevel = 200;
            QuestEngine.LoadFrom(Character);
            var log = QuestEngine.Log!;
            log.Restore(Quest, Step, resume ? "13473,13474,13475,13476" : "13473,13474,13475", false);
            foreach (var ingredient in Ingredients.Skip(resume ? 1 : 0).SkipLast(1))
                Add(ingredient.Item, ingredient.Count);
            var npc = Assert.Single(Npcs.OnMap(Forge), n => n.NpcId == 4208);
            async Task Open() => await NpcHandler.InteractAsync(p.Session,
                new Jondo.Unity.Protocol.Game.NpcGenericActionRequest(Npcs.Talk, Forge, (int)npc.ContextualId));
            await Open();
            Assert.DoesNotContain(36252L, p.Session.State.LastNpcReplies);
            Add(15414,2);
            await Open();
            Assert.Contains(36252L, p.Session.State.LastNpcReplies);
            foreach (int reply in new[] {36252,36258,36256,36257,36255,36254,36253})
            {
                Assert.Contains((long)reply, p.Session.State.LastNpcReplies);
                await NpcHandler.ReplyAsync(p.Session,new(reply));
            }
            Assert.All(Enumerable.Range(13476,9), o=>Assert.True(log.ObjectiveDone(o), $"Missing {o}"));
            Assert.All(Ingredients, i=>Assert.Equal(0,Equipment.HowMany(p.Session, i.Item)));
            Assert.Equal(1,Equipment.HowMany(p.Session, 19397));
            await Open();
            Assert.DoesNotContain(36252L,p.Session.State.LastNpcReplies);
            Assert.Equal(1,Equipment.HowMany(p.Session, 19397));
        }
        finally { Clean(); }
    }

    private static void Add(int template, int count)
    {
        long uid=DatabaseManager.NextItemUid();
        Assert.True(DatabaseManager.InsertCharacterItem(uid,Character,template,count,Equipment.Bag,""));
        Equipment.Add(SessionContext.Current, uid,template,count,Equipment.Bag,"");
    }
    private static void Clean()
    {
        using var db=new SqliteConnection(DatabaseManager.WorldConnectionString); db.Open();
        using var cmd=db.CreateCommand();
        cmd.CommandText="DELETE FROM CharacterQuests WHERE CharacterId=$c; DELETE FROM CharacterItems WHERE CharacterId=$c; DELETE FROM CharacterAchievementCounters WHERE CharacterId=$c; DELETE FROM CharacterElements WHERE CharacterId=$c;";
        cmd.Parameters.AddWithValue("$c",Character); cmd.ExecuteNonQuery();
    }
}
