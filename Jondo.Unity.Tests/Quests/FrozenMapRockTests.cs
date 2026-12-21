using System.IO;
using System.Threading.Tasks;
using Jondo.Unity.Launcher;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.Tests.Economy;
using Microsoft.Data.Sqlite;
using Xunit;
using QuestEngine = Jondo.Unity.Server.Managers.Quests;

namespace Jondo.Unity.Tests.Quests
{
    /// <summary>
    /// «El último de nosotros» (2486): once Cornelia has been heard out at the Bosque Petrificado's
    /// transporter (18919), the little rock at the foot of the trunk (element 534890 of 60035079)
    /// hands over the old frozen map (28484) for «Explora el Bosque Petrificado» (18921).
    /// </summary>
    [Collection("MapManager")]
    public sealed class FrozenMapRockTests
    {
        private const long Character = 8_900_100_331;
        private const int Quest = 2486, Step = 3143, Explore = 18921, FrozenMap = 28484;
        private const long Forest = 60035079;
        private const int Rock = 534890;

        private static bool Available => File.Exists(Paths.QuestsJson) && File.Exists(Paths.WorldDb);

        private static void Clean()
        {
            using var connection = new SqliteConnection(DatabaseManager.WorldConnectionString);
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = "DELETE FROM CharacterQuests WHERE CharacterId = $c; " +
                                  "DELETE FROM CharacterItems WHERE CharacterId = $c;";
            command.Parameters.AddWithValue("$c", Character);
            try { command.ExecuteNonQuery(); } catch (SqliteException) { }
        }

        [Fact]
        public async Task The_rock_hands_over_the_frozen_map_once_cornelia_has_spoken()
        {
            if (!Available) return;
            QuestEngine.Load();
            if (QuestEngine.Bindings.Of(Explore) == null) return;
            DatabaseManager.EnsureProgressionTables();
            Clean();
            try
            {
                await using var pipe = await ClientPipe.OpenAsync(Character, Character, Forest, "Rockseeker");
                using (SessionContext.Push(pipe.Session))
                {
                    pipe.Session.State.CharacterLevel = 180;
                    QuestEngine.LoadFrom(Character);
                    var log = QuestEngine.Log!;
                    log.Restore(Quest, Step, null, finished: false);

                    // Before Cornelia's word the rock is nothing.
                    foreach (int done in new[] { 18914, 18915, 18916, 18986, 18917, 18918 }) log.Tick(Quest, done);
                    Assert.False(await QuestEngine.OnInteractiveUsedAsync(pipe.Session, Forest, Rock));
                    Assert.Equal(0, Equipment.HowMany(pipe.Session, FrozenMap));

                    log.Tick(Quest, 18919);
                    Assert.True(await QuestEngine.OnInteractiveUsedAsync(pipe.Session, Forest, Rock));
                    Assert.Equal(1, Equipment.HowMany(pipe.Session, FrozenMap));
                    // The objective is Cornelia's to close, once she has read the map.
                    Assert.DoesNotContain(Explore, log.Run(Quest)!.Done);
                }
            }
            finally { Clean(); }
        }
    }
}
