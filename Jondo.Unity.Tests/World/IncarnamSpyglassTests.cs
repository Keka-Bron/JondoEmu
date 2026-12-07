using System.Linq;
using System.Threading.Tasks;
using Jondo.Unity.Protocol;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.Tests.Economy;
using Jondo.Unity.World.Quests;
using Microsoft.Data.Sqlite;
using Xunit;
using Xunit.Abstractions;
using QuestEngine = Jondo.Unity.Server.Managers.Quests;

namespace Jondo.Unity.Tests.World
{
    /// <summary>
    /// Incarnam's two telescopes (content/world/readables.json «views»): Dr Seezme's at the north
    /// edge offers Astrub, Sufokia, Nolifis Island and Moon Island, Galilea's over the lake Sidimote,
    /// Frigost and Ohwymi, each by its «Look Towards ...» skill (SkillsDataRoot 310-316), and each
    /// opens the client's fullscreen picture of the place (DocumentsDataRoot 438-444). Before, the
    /// elements were declared with no skill and a use fell into «Unknown use».
    /// </summary>
    [Collection("MapManager")]
    public sealed class IncarnamSpyglassTests
    {
        private const long Seezme = 154010374, Galilea = 154010113;
        private const int SeezmeScope = 489417, GalileaScope = 489418;
        private const long Account = 8_193_211, Character = 8_193_011;

        private readonly ITestOutputHelper _out;
        public IncarnamSpyglassTests(ITestOutputHelper output) => _out = output;

        [Theory]
        [InlineData(Seezme, SeezmeScope, new[] { 311, 312, 314, 316 }, new[] { 442, 441, 443, 438 })]
        [InlineData(Galilea, GalileaScope, new[] { 310, 313, 315 }, new[] { 439, 440, 444 })]
        public void Each_sight_is_its_skill_and_its_picture(long map, int element, int[] skills, int[] documents)
        {
            Readables.Forget();
            var reading = Readables.Of(map, element);
            Assert.NotNull(reading);
            Assert.Equal(skills, reading!.Views.Select(v => v.Skill).ToArray());
            Assert.Equal(documents, reading.Views.Select(v => v.Document).ToArray());
            for (int i = 0; i < skills.Length; i++)
                Assert.Equal(documents[i], reading.ViewFor(element, Readables.ViewInstance(element, i))?.Document);
            Assert.Null(reading.ViewFor(element, Readables.ViewInstance(element, skills.Length)));
        }

        [Theory]
        [InlineData(Seezme, SeezmeScope, new[] { 311, 312, 314, 316 })]
        [InlineData(Galilea, GalileaScope, new[] { 310, 313, 315 })]
        public void The_telescope_is_declared_with_its_sights(long map, int element, int[] skills)
        {
            if (MapManager.GetMapInfo(map) == null) MapManager.Initialize();
            if (MapManager.GetMapInfo(map) == null) { _out.WriteLine("no world data"); return; }
            QuestEngine.Load();
            var session = GameSession.SinSocket();
            session.State.CharacterLevel = 200;
            session.State.Quests = new QuestLog(QuestEngine.Book!, () => 200, () => map);
            using var context = SessionContext.Push(session);

            Interactives.Initialize();
            if (Interactives.ByElementId(map, element).Id == 0) { _out.WriteLine("no element data"); return; }
            TeleportManager.Initialize();
            Resources.Initialize();
            InteractiveWays.Forget();
            Readables.Forget();
            InteractiveRegistry.Initialize();
            var (elements, states) = MapInteractiveMessages.Snapshot(map, 0);
            foreach (var e in elements.Where(e => e.ElementId == element))
                _out.WriteLine($"declared type {e.ElementTypeId} enabled "
                               + string.Join(", ", e.EnabledSkills.Select(s => $"{s.SkillId}/{s.SkillInstanceUid}")));

            var scope = Assert.Single(elements, e => e.ElementId == element);
            Assert.Equal(skills, scope.EnabledSkills.Select(s => s.SkillId).ToArray());
            Assert.Equal(skills.Length, scope.EnabledSkills.Select(s => s.SkillInstanceUid).Distinct().Count());
            Assert.Single(states, s => s.ElementId == element);
        }

        [Theory]
        [InlineData(Seezme, SeezmeScope, 3, 316, 438)]   // «Look Towards Moon Island»
        [InlineData(Galilea, GalileaScope, 1, 313, 440)] // «Look Towards Frigost»
        public async Task Looking_through_opens_the_place(long map, int element, int index, int skill, int document)
        {
            Readables.Forget();
            Clean();
            try
            {
                await using var pipe = await ClientPipe.OpenAsync(Account, Character, map, "Spyglass-looker");
                using var context = SessionContext.Push(pipe.Session);

                await InteractiveActionHandler.UseAsync(pipe.Session, ConnectionProtocol.Push(Op.Iwo,
                    Pb.New().Var(1, Readables.ViewInstance(element, index)).Var(2, element).Build()));

                Assert.Equal(ConnectionProtocol.BuildElementInUse(element, skill, Character), await pipe.Next(Op.Iwn));
                Assert.Equal(Pb.New().Var(2, document).Build(), await pipe.Next(Op.Kkt));
                Assert.True(pipe.Session.State.DocumentOpen);
            }
            finally { Clean(); }
        }

        private static void Clean()
        {
            if (!System.IO.File.Exists(Jondo.Unity.Launcher.Paths.WorldDb)) return;
            DatabaseManager.EnsureProgressionTables();
            using var connection = new SqliteConnection(DatabaseManager.WorldConnectionString);
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = "DELETE FROM CharacterElements WHERE CharacterId = $id;";
            command.Parameters.AddWithValue("$id", Character);
            try { command.ExecuteNonQuery(); } catch (SqliteException) { }
        }
    }
}
