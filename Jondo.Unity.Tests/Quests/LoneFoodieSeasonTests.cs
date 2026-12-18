using System;
using System.IO;
using System.Threading.Tasks;
using Jondo.Unity.Launcher;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.Tests.Economy;
using Jondo.Unity.World.Quests;
using Microsoft.Data.Sqlite;
using Xunit;
using QuestEngine = Jondo.Unity.Server.Managers.Quests;

namespace Jondo.Unity.Tests.Quests
{
    /// <summary>
    /// «The Lone Foodie» (2528) keeps the recipe of the season it was taken in. The season's world
    /// event its start condition asks for (WE=228, 229 or 230) is judged on the server's clock
    /// (Almanax.Clock), so the recipe is read on that clock too: read on the machine's own clock, a
    /// server whose clock was moved handed one season's quest over with another season's recipe.
    /// </summary>
    [Collection(AlmanaxTests.AlmanaxClock)]
    public sealed class LoneFoodieSeasonTests
    {
        private const long Character = 8_900_252_801;
        private const int LoneFoodie = 2528;

        private static void Clean()
        {
            foreach (int quest in FollowedQuests.Of(Character)) FollowedQuests.Unfollow(Character, quest);
            using var connection = new SqliteConnection(DatabaseManager.WorldConnectionString);
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = "DELETE FROM CharacterQuests WHERE CharacterId = $c;";
            command.Parameters.AddWithValue("$c", Character);
            try { command.ExecuteNonQuery(); } catch (SqliteException) { }
        }

        [Fact]
        public async Task The_recipe_is_the_season_of_the_server_clock()
        {
            if (!File.Exists(Paths.QuestsJson) || !File.Exists(Paths.WorldDb)) return;
            QuestEngine.Load();
            DatabaseManager.EnsureProgressionTables();
            Clean();
            // Thursdays, three days from either Monday change: a Repos week on the server's clock,
            // a Naissance week on the machine's own.
            var naissance = new DateTimeOffset(OsavoraSeasons.Anchor, TimeSpan.FromHours(2)).AddDays(3);
            var repos = naissance.AddDays(14);
            var serverClock = Almanax.Clock;
            var machineClock = QuestLog.Clock;
            EventSettings.UseForTests(new EventSettings());
            try
            {
                Almanax.Clock = () => repos.LocalDateTime;
                QuestLog.Clock = () => naissance.LocalDateTime;
                Assert.Equal(OsavoraSeasons.Season.Repos, OsavoraSeasons.At(new DateTimeOffset(Almanax.Clock())));
                Assert.Equal(OsavoraSeasons.Season.Naissance, OsavoraSeasons.At(new DateTimeOffset(QuestLog.Clock())));

                await using var pipe = await ClientPipe.OpenAsync(Character, Character, 1, "LoneFoodie");
                using var scope = SessionContext.Push(pipe.Session);
                pipe.Session.State.CharacterLevel = 200;
                QuestEngine.LoadFrom(Character);
                Assert.True(await QuestEngine.StartAsync(pipe.Session, LoneFoodie, ignoreCriteria: true));

                var log = QuestEngine.Log!;
                Assert.Equal(1 + (int)OsavoraSeasons.Season.Repos, log.Run(LoneFoodie)!.Seed);
                // The Repos dish (19451) is asked for, not the Naissance one (19449).
                Assert.True(QuestEngine.AppliesTo(log, 19451));
                Assert.False(QuestEngine.AppliesTo(log, 19449));
            }
            finally
            {
                Almanax.Clock = serverClock;
                QuestLog.Clock = machineClock;
                EventSettings.UseForTests(null);
                Clean();
            }
        }
    }
}
