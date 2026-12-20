using Jondo.Unity.Server;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.Tests.Economy;
using Microsoft.Data.Sqlite;
using Xunit;
using Game = Jondo.Unity.Protocol.Game;
using QuestEngine = Jondo.Unity.Server.Managers.Quests;

namespace Jondo.Unity.Tests.Quests;

[Collection(AlmanaxTests.AlmanaxClock)]
public sealed class FrigostBountyPresentationTests
{
    private const int Quest = 679, Jailor = 1378, Reply = 8453, Objective = 4258, Captive = 11304;
    private const long Map = 54171978;

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task The_shared_reply_records_the_presentation_without_bypassing_the_delivery_map(bool hasCapture)
    {
        QuestEngine.Load();
        QuestEngine.ReloadContent();
        DatabaseManager.EnsureProgressionTables();
        MapManager.Initialize();
        Npcs.Initialize();
        WantedPosters.Load();
        var criminal = Assert.Single(WantedPosters.HandedTo(Jailor), candidate => candidate.To(Jailor)!.Deliver == Reply);
        Assert.Equal(Captive, criminal.Follower);
        long character = 8_906_020_679 + (hasCapture ? 1 : 0);
        Clean(character);
        try
        {
            await using var pipe = await ClientPipe.OpenAsync(character, character, Map);
            using var context = SessionContext.Push(pipe.Session);
            pipe.Session.State.CharacterLevel = 200;
            QuestEngine.LoadFrom(character);
            var log = QuestEngine.Log!;
            log.Restore(Quest, 1268, null, false);
            if (hasCapture)
            {
                var step = QuestEngine.Book!.Of(criminal.Quest)!.Steps.Single(s => s.Objectives.Any(o => o.Id == criminal.Deliver));
                log.Restore(criminal.Quest, step.Id, criminal.Catch.ToString(), false);
            }
            var item = DatabaseManager.NextItemUid();
            Assert.True(DatabaseManager.InsertCharacterItem(item, character, Captive, 1, Equipment.Bag, ""));
            Equipment.Add(pipe.Session, item, Captive, 1, Equipment.Bag, "");

            var jailor = Assert.Single(Npcs.OnMap(Map), actor => actor.NpcId == Jailor);
            await NpcHandler.InteractAsync(pipe.Session, new Game.NpcGenericActionRequest(Npcs.Talk, Map, (int)jailor.ContextualId));
            Assert.Contains((long)Reply, pipe.Session.State.LastNpcReplies);
            await NpcHandler.ReplyAsync(pipe.Session, new(Reply));

            Assert.True(log.ObjectiveDone(Objective));
            bool deliveryAllowed = hasCapture && (criminal.Map == 0 || criminal.Map == Map);
            Assert.Equal(deliveryAllowed, log.ObjectiveDone(criminal.Deliver));
            Assert.Equal(deliveryAllowed ? 0 : 1, Equipment.HowMany(pipe.Session, Captive));
        }
        finally
        {
            Clean(character);
        }
    }

    private static void Clean(long character)
    {
        using var db = new SqliteConnection(DatabaseManager.WorldConnectionString);
        db.Open();
        using var cmd = db.CreateCommand();
        cmd.CommandText = "DELETE FROM CharacterQuests WHERE CharacterId=$character; " +
                          "DELETE FROM CharacterItems WHERE CharacterId=$character; " +
                          "DELETE FROM CharacterAchievementCounters WHERE CharacterId=$character;";
        cmd.Parameters.AddWithValue("$character", character);
        cmd.ExecuteNonQuery();
    }
}
