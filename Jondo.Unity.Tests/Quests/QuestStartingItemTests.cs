using System.IO;
using System.Threading.Tasks;
using Jondo.Unity.Launcher;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.Tests.Economy;
using Microsoft.Data.Sqlite;
using Xunit;
using QuestEngine = Jondo.Unity.Server.Managers.Quests;

namespace Jondo.Unity.Tests.Quests
{
    /// <summary>
    /// The Frigost items a double click starts a quest with (effect 34): the larva egg stays, for its
    /// first objective to spend, and so does the petrified vegetable key.
    /// </summary>
    [Collection(AlmanaxTests.AlmanaxClock)]
    public sealed class QuestStartingItemTests
    {
        private const long Character = 8_900_102_606;

        [Theory]
        [InlineData(11275, 606)]
        [InlineData(11272, 603)]
        public async Task Using_the_item_starts_its_quest(int item, int quest)
        {
            if (!File.Exists(Paths.QuestsJson) || !File.Exists(Paths.WorldDb)) return;
            QuestEngine.Load();
            QuestEngine.ReloadContent();
            DatabaseManager.EnsureProgressionTables();
            Clean();

            await using var pipe = await ClientPipe.OpenAsync(Character, Character, 54_791_184);
            try
            {
                using (SessionContext.Push(pipe.Session))
                {
                    pipe.Session.State.CharacterLevel = 200;
                    QuestEngine.LoadFrom(Character);
                    long uid = DatabaseManager.NextItemUid();
                    Assert.True(DatabaseManager.InsertCharacterItem(uid, Character, item, 1, Equipment.Bag, ""));
                    Equipment.Add(pipe.Session, uid, item, 1, Equipment.Bag, "");

                    await ItemUseHandler.UseAsync(pipe.Session, new(checked((int)uid)));

                    Assert.True(QuestEngine.Log!.Active(quest));
                    Assert.NotNull(Equipment.ByUid(pipe.Session, uid));
                }
            }
            finally { Clean(); }
        }

        private static void Clean()
        {
            using var db = new SqliteConnection(DatabaseManager.WorldConnectionString);
            db.Open();
            using var command = db.CreateCommand();
            command.CommandText = "DELETE FROM CharacterQuests WHERE CharacterId = $character; " +
                                  "DELETE FROM CharacterItems WHERE CharacterId = $character;";
            command.Parameters.AddWithValue("$character", Character);
            command.ExecuteNonQuery();
        }
    }
}
