using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Threading.Tasks;
using Jondo.Unity.Launcher;
using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Protocol.Game.Wire;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.World.Quests;
using Microsoft.Data.Sqlite;
using Xunit;

namespace Jondo.Unity.Tests.Movement
{
    /// <summary>
    /// The criterion a teleport catalogue writes on a route, kept from the json through the base to
    /// the click: the world graph's transitions carry one, and the import dropped it, so 135 routes
    /// of the 2.73 graph opened to everybody.
    /// </summary>
    [Collection("MapManager")]
    public sealed class TeleportCatalogueCriterionTests
    {
        // The 2.73 graph's door 523142 from 212860928 to 214433798, open to whoever finished quest
        // 329 («Qf=329» in datos/interactive_teleports_worldgraph_2.73.json); no authored passage
        // replaces it.
        private const long From = 212860928;
        private const long To = 214433798;
        private const int Door = 523142;
        private const int Quest = 329;

        [Fact]
        public void A_catalogue_row_keeps_its_criterion_as_written()
        {
            using var written = JsonDocument.Parse("""{"criterion":"(Qa=1938|Qf=1938)"}""");
            Assert.Equal("(Qa=1938|Qf=1938)", TeleportManager.ReadCriterion(written.RootElement));
            // The client's own graph writes them tripled -- 3.8.2.5's door 542521 on 243139844 --; the
            // criterion reader takes them as they are.
            const string Tripled =
                "(Qf=2551|(Qa=2551&Qo>19566))&(Qf=2551|(Qa=2551&Qo>19566))&(Qf=2551|(Qa=2551&Qo>19566))";
            using var tripled = JsonDocument.Parse(JsonSerializer.Serialize(new { criterion = Tripled }));
            Assert.Equal(Tripled, TeleportManager.ReadCriterion(tripled.RootElement));
        }

        [Fact]
        public void A_catalogue_row_without_a_criterion_is_open_to_anybody()
        {
            using var none = JsonDocument.Parse("{}");
            Assert.Equal("", TeleportManager.ReadCriterion(none.RootElement));
            using var empty = JsonDocument.Parse("""{"criterion":null}""");
            Assert.Equal("", TeleportManager.ReadCriterion(empty.RootElement));
        }

        [Fact]
        public void A_table_made_before_the_criterion_gains_it_and_keeps_its_rows()
        {
            using var db = new SqliteConnection("Data Source=:memory:");
            db.Open();
            using (var old = db.CreateCommand())
            {
                // The table as datos/world.zip still carries it.
                old.CommandText = @"
                    CREATE TABLE InteractiveTeleports (
                        SourceMapId INTEGER NOT NULL, ElementId INTEGER NOT NULL, SourceCellId INTEGER NOT NULL,
                        GfxId INTEGER NOT NULL, InteractiveType INTEGER NOT NULL, SkillId INTEGER NOT NULL,
                        DestinationMapId INTEGER NOT NULL, DestinationCellId INTEGER NOT NULL,
                        SourceVersion TEXT NOT NULL, Confidence TEXT NOT NULL, ValidationStatus TEXT NOT NULL,
                        Enabled INTEGER NOT NULL DEFAULT 0,
                        PRIMARY KEY (SourceMapId, ElementId, DestinationMapId, DestinationCellId));
                    INSERT INTO InteractiveTeleports VALUES
                        (212860928, 523142, 130, 67987, 0, 114, 214433798, 387, 'WorldGraph-2.73', 'x', 'ok', 1);";
                old.ExecuteNonQuery();
            }

            DatabaseManager.EnsureInteractiveTeleportSchema(db);
            DatabaseManager.EnsureInteractiveTeleportSchema(db);

            Assert.Contains("Criterion", Columns(db));
            using var read = db.CreateCommand();
            read.CommandText = "SELECT COUNT(*), MAX(Criterion) FROM InteractiveTeleports;";
            using var row = read.ExecuteReader();
            Assert.True(row.Read());
            Assert.Equal(1, row.GetInt64(0));
            Assert.Equal("", row.GetString(1));
        }

        [Fact]
        public void A_new_table_has_the_criterion_from_the_start()
        {
            using var db = new SqliteConnection("Data Source=:memory:");
            db.Open();
            DatabaseManager.EnsureInteractiveTeleportSchema(db);
            Assert.Contains("Criterion", Columns(db));
        }

        [Fact]
        public void The_graph_route_keeps_its_criterion_through_the_base()
        {
            if (!Load()) return;
            Assert.True(TeleportManager.TryGet(From, Door, out var route));
            Assert.Equal(To, route.DestinationMapId);
            Assert.Contains("Qf=329", route.Criterion);
            // Where the running client's own graph is shipped it names this door too, and goes first.
            if (File.Exists(Paths.ClientWorldGraphTeleportsJson)) return;
            Assert.Equal("WorldGraph-2.73", route.SourceVersion);
            Assert.Equal("Qf=329", route.Criterion);
        }

        [Fact]
        public void Two_catalogues_naming_one_passage_leave_one_row_the_enabled_one()
        {
            // The client's own graph repeats most of the 2.73 dump's passages under the same key;
            // two rows with one key would cancel the whole import.
            static TeleportManager.ImportRow Row(string version, bool enabled, long toMap = To, int toCell = 387)
                => new()
                {
                    Route = new InteractiveTeleport
                    {
                        SourceMapId = From, ElementId = Door, SourceCellId = 130,
                        DestinationMapId = toMap, DestinationCellId = toCell, SourceVersion = version,
                    },
                    Enabled = enabled,
                    ValidationStatus = enabled ? "ok" : "already-covered",
                };

            var offThenOn = TeleportManager.OnePerPassage(new[] { Row("client", false), Row("2.73", true) });
            Assert.Equal("2.73", Assert.Single(offThenOn).Route.SourceVersion);

            var onThenOff = TeleportManager.OnePerPassage(new[] { Row("client", true), Row("2.73", false) });
            Assert.Equal("client", Assert.Single(onThenOff).Route.SourceVersion);

            var bothOff = TeleportManager.OnePerPassage(new[] { Row("client", false), Row("2.73", false) });
            Assert.Equal("client", Assert.Single(bothOff).Route.SourceVersion);

            // Another destination is another passage: both stay.
            Assert.Equal(2, TeleportManager.OnePerPassage(new[] { Row("client", true), Row("2.73", false, toCell: 388) }).Count);
        }

        [Fact]
        public async Task A_catalogue_route_with_a_criterion_opens_only_for_whoever_meets_it()
        {
            if (!Load()) return;
            var codec = new GameCodec();
            var replies = new List<GameFrame>();
            var session = new GameSession(codec, packet => { replies.Add(codec.Decode(packet)); return Task.CompletedTask; });
            session.State.MapId = From;
            var log = new QuestLog(new QuestCatalogue(), () => 200, () => From);
            session.State.Quests = log;

            await TeleportHandler.UseAsync(session, Door, TeleportManager.UseSkill);
            Assert.Equal(From, session.State.MapId);
            var refusal = Assert.IsType<TextInformationEvent>(replies[0].Content);
            Assert.Equal(InfoMessages.RequirementsNotMet, refusal.MessageId);
            Assert.DoesNotContain(replies, frame => frame.Content is MapCurrentEvent);

            replies.Clear();
            log.Restore(Quest, 0, "", finished: true);
            await TeleportHandler.UseAsync(session, Door, TeleportManager.UseSkill);
            Assert.Equal(To, session.State.MapId);
            Assert.Contains(replies, frame => frame.Content is MapCurrentEvent);
        }

        [Fact]
        public void Without_the_clients_own_graph_the_base_holds_only_the_older_catalogues()
        {
            Assert.Equal("interactive_teleports_worldgraph_client.json",
                         Path.GetFileName(Paths.ClientWorldGraphTeleportsJson));
            if (File.Exists(Paths.ClientWorldGraphTeleportsJson) || !Load()) return;
            using var db = new SqliteConnection(Paths.WorldConnectionString);
            db.Open();
            using var versions = db.CreateCommand();
            versions.CommandText = "SELECT DISTINCT SourceVersion FROM InteractiveTeleports;";
            using var reader = versions.ExecuteReader();
            var found = new List<string>();
            while (reader.Read()) found.Add(reader.GetString(0));
            // The only graph rows are the 2.73 dump's: none of a client's own, «WorldGraph-<version>».
            Assert.Contains("WorldGraph-2.73", found);
            Assert.DoesNotContain(found, version => version.StartsWith("WorldGraph-", System.StringComparison.Ordinal) && version != "WorldGraph-2.73");
        }

        /// <summary>
        /// <c>Pm</c> is the map the player stands on, and a route only opens from its own map: a
        /// <c>Pm</c> naming another map shuts it for good. The client's graph gives a shared element
        /// one transition per map (the Keleto canal doors of subareas 827, 829 and 833), and the 2.73
        /// dump kept another map's on six of them; each row must hold its own map's.
        /// </summary>
        [Fact]
        public void A_map_bound_route_names_the_map_it_leaves_from()
        {
            if (!File.Exists(Paths.WorldGraphTeleportsJson)) return;
            using var catalogue = JsonDocument.Parse(File.ReadAllText(Paths.WorldGraphTeleportsJson));
            var shut = new List<string>();
            foreach (var route in catalogue.RootElement.GetProperty("routes").EnumerateArray())
            {
                string criterion = TeleportManager.ReadCriterion(route);
                if (!criterion.StartsWith("Pm=", System.StringComparison.Ordinal)) continue;
                long map = route.GetProperty("sourceMapId").GetInt64();
                if (criterion != $"Pm={map}") shut.Add($"{map}/{route.GetProperty("elementId").GetInt32()} {criterion}");
            }
            Assert.Empty(shut);
        }

        /// <summary>The 3.6 world and its catalogue, or false where this data root has neither.</summary>
        private static bool Load()
        {
            if (!File.Exists(Paths.WorldDb) || !File.Exists(Paths.WorldGraphTeleportsJson)) return false;
            if (MapManager.GetMapInfo(From) == null) MapManager.Initialize();
            if (MapManager.GetMapInfo(From) == null || MapManager.GetMapInfo(To) == null) return false;
            Interactives.Initialize();
            TeleportManager.Initialize();
            return true;
        }

        private static List<string> Columns(SqliteConnection db)
        {
            using var pragma = db.CreateCommand();
            pragma.CommandText = "PRAGMA table_info(InteractiveTeleports);";
            using var reader = pragma.ExecuteReader();
            var columns = new List<string>();
            while (reader.Read()) columns.Add(reader.GetString(1));
            return columns;
        }
    }
}
