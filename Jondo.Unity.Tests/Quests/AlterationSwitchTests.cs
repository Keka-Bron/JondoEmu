using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Jondo.Unity.Launcher;
using Jondo.Unity.Protocol;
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
    /// The flux switch of Dofzzbz's laboratory (31559) validates an objective (effect 30) and sets the
    /// alteration the thermoprobe's entry asks for (782). Its objective already ticked, a use must
    /// still set the alteration and leave the switch in the bag.
    /// </summary>
    [Collection(AlmanaxTests.AlmanaxClock)]
    public sealed class AlterationSwitchTests
    {
        private const long Character = 8_900_102_517;
        private const int Quest = 2516, Switch = 31559, Alteration = 782, Before = 19302, Own = 19303;
        private const long Nest = 235799811;

        [Fact]
        public async Task The_flux_switch_sets_its_alteration_with_its_objective_already_done()
        {
            if (!File.Exists(Paths.QuestsJson) || !File.Exists(Paths.WorldDb)) return;
            QuestEngine.Load();
            QuestEngine.ReloadContent();
            DatabaseManager.EnsureProgressionTables();
            var step = QuestEngine.Book?.Of(Quest)?.Steps.FirstOrDefault(s => s.Objectives.Any(o => o.Id == Own));
            Assert.NotNull(step);
            Clean();

            await using var pipe = await ClientPipe.OpenAsync(Character, Character, 54_791_184);
            try
            {
                using (SessionContext.Push(pipe.Session))
                {
                    pipe.Session.State.CharacterLevel = 200;
                    pipe.Session.State.MapId = Nest;
                    QuestEngine.LoadFrom(Character);
                    QuestEngine.Log!.Restore(Quest, step!.Id, packed: null, finished: false);
                    QuestEngine.Log!.Run(Quest)!.Done.Add(Before);
                    QuestEngine.Log!.Run(Quest)!.Done.Add(Own);

                    long uid = DatabaseManager.NextItemUid();
                    Assert.True(DatabaseManager.InsertCharacterItem(uid, Character, Switch, 1, Equipment.Bag, ""));
                    Equipment.Add(uid, Switch, 1, Equipment.Bag, "");

                    await ItemUseHandler.UseAsync(pipe.Session, ConnectionProtocol.Push(Op.Iuu, Pb.New().Var(3, uid).Build()));

                    Assert.True(Alterations.Has(Character, Alteration));
                    Assert.NotNull(Equipment.ByUid(uid));
                }
            }
            finally
            {
                Alterations.Lose(Character, Alteration);
                Clean();
            }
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
