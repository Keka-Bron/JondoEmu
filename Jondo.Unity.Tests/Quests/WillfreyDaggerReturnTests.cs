using Jondo.Unity.Server;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.Tests.Economy;
using Jondo.Unity.World.Quests;
using Microsoft.Data.Sqlite;
using Xunit;
using QuestEngine = Jondo.Unity.Server.Managers.Quests;

namespace Jondo.Unity.Tests.Quests;

/// <summary>
/// Native11900 is a show-item objective, followed by the explicit native reply
/// "thank him and return the used daggers". One binding owns the check and return;
/// an eager dialogue take must not remove the item before the objective checks it.
/// </summary>
[Collection(AlmanaxTests.AlmanaxClock)]
public sealed class WillfreyDaggerReturnTests
{
    private const long Character = 8_906_181_601;
    private const long Map = 173938178;
    private const int Quest = 1816, Step = 2455, Objective = 11900, Dagger = 18414;

    [Fact]
    public async Task Native_return_requires_the_dagger_then_completes_and_spends_exactly_once()
    {
        DatabaseManager.EnsureProgressionTables();
        QuestEngine.Load();
        QuestEngine.ReloadContent();
        Npcs.Initialize();
        MapManager.Initialize();
        Clean();
        try
        {
            await using var pipe = await ClientPipe.OpenAsync(Character, Character, Map, "WillfreyReturn");
            using var context = SessionContext.Push(pipe.Session);
            pipe.Session.State.CharacterLevel = 200;
            QuestEngine.LoadFrom(Character);
            var log = QuestEngine.Log!;
            log.Restore(Quest, Step, string.Join(",", Enumerable.Range(11889, 11)), finished: false);
            var native = QuestEngine.Book!.Of(Quest)!.Steps.Single().Objectives.Single(value => value.Id == Objective);
            Assert.Equal(QuestCatalogue.ShowItems, native.TypeId);
            Assert.False(native.ConsumesItems);
            var binding = QuestEngine.Bindings.Of(Objective);
            Assert.NotNull(binding);
            Assert.Equal(QuestBindingKind.Reply, binding!.Kind);
            Assert.Equal(3592, binding.NpcId);
            Assert.Equal(Map, binding.MapId);
            Assert.Equal(new[] { 30671 }, binding.Replies);
            Assert.Equal(new[] { (Dagger, 1) }, binding.Requires);
            Assert.True(binding.SpendsRequired);
            var choice = NpcDialogues.For(3592, Map)!.Line(25555)!.Choices.Single(value => value.Reply == 30671);
            Assert.Equal(0, choice.Takes);
            Assert.Equal(0, choice.Completes);

            Assert.Empty(await QuestEngine.OnReplyChosenAsync(pipe.Session, 30671));
            Assert.False(log.ObjectiveDone(Objective));
            Assert.Equal(0, Equipment.HowMany(pipe.Session, Dagger));

            // Keep a second copy in the fixture to detect a duplicate take on retry.
            long uid = DatabaseManager.NextItemUid();
            Assert.True(DatabaseManager.InsertCharacterItem(uid, Character, Dagger, 2, Equipment.Bag, ""));
            Equipment.Add(pipe.Session, uid, Dagger, 2, Equipment.Bag, "");
            await QuestEngine.OnTalkingToAsync(pipe.Session, 3592);
            Assert.False(log.ObjectiveDone(Objective));
            Assert.Equal(2, Equipment.HowMany(pipe.Session, Dagger));

            Assert.Equal(new[] { Objective }, await QuestEngine.OnReplyChosenAsync(pipe.Session, 30671));
            Assert.True(log.ObjectiveDone(Objective));
            Assert.Equal(1, Equipment.HowMany(pipe.Session, Dagger));
            Assert.False(log.Finished(Quest));
            Assert.Empty(await QuestEngine.OnReplyChosenAsync(pipe.Session, 30671));
            Assert.Equal(1, Equipment.HowMany(pipe.Session, Dagger));

            using var db = new SqliteConnection(DatabaseManager.WorldConnectionString);
            db.Open();
            using var command = db.CreateCommand();
            command.CommandText = "SELECT COALESCE(SUM(Quantity),0) FROM CharacterItems WHERE CharacterId=$c AND Gid=$g";
            command.Parameters.AddWithValue("$c", Character);
            command.Parameters.AddWithValue("$g", Dagger);
            Assert.Equal(1L, Convert.ToInt64(command.ExecuteScalar()));
        }
        finally { Clean(); }
    }

    private static void Clean()
    {
        foreach (int quest in FollowedQuests.Of(Character)) FollowedQuests.Unfollow(Character, quest);
        using var db = new SqliteConnection(DatabaseManager.WorldConnectionString);
        db.Open();
        using var command = db.CreateCommand();
        command.CommandText = "DELETE FROM CharacterQuests WHERE CharacterId=$c; " +
            "DELETE FROM CharacterItems WHERE CharacterId=$c; " +
            "DELETE FROM CharacterAchievementCounters WHERE CharacterId=$c; " +
            "DELETE FROM CharacterElements WHERE CharacterId=$c;";
        command.Parameters.AddWithValue("$c", Character);
        command.ExecuteNonQuery();
    }
}
