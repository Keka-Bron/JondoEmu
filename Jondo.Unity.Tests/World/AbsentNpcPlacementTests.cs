using System.Collections.Generic;
using System.Linq;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.World.Content;
using Microsoft.Data.Sqlite;
using Xunit;

namespace Jondo.Unity.Tests.World
{
    /// <summary>
    /// One content tree serves every client version: a placement may name an NPC or a map the
    /// running world does not have (the Source's NPCs, on a base older than the island). The server
    /// leaves such a row out instead of standing a blank NPC on a map nobody can reach.
    /// </summary>
    [Collection("MapManager")]
    public sealed class AbsentNpcPlacementTests
    {
        [Fact]
        public void A_placement_whose_npc_or_map_this_world_lacks_is_left_out()
        {
            var templates = new HashSet<long>();
            var maps = new HashSet<long>();
            using (var connection = new SqliteConnection(DatabaseManager.WorldConnectionString))
            {
                connection.Open();
                Read(connection, "SELECT Id FROM NpcTemplates;", templates);
                Read(connection, "SELECT MapId FROM MapPositions;", maps);
            }
            Assert.NotEmpty(templates);
            Assert.NotEmpty(maps);

            var rows = NpcSpawnContent.Load(
                Jondo.Unity.Launcher.Paths.WorldNpcsJson,
                Jondo.Unity.Launcher.Paths.ContentFile(NpcSpawnContent.AuthoredFile),
                null,
                Jondo.Unity.Launcher.Paths.WorldNpcsDerivedJson,
                Jondo.Unity.Launcher.Paths.ContentFile(NpcSpawnContent.OfficialFile)).Rows.Select(r => r.Key).ToList();
            Assert.NotEmpty(rows);
            var absent = rows.Where(k => !templates.Contains(k.NpcId) || !maps.Contains(k.MapId)).ToHashSet();

            Npcs.Initialize();
            var standing = Npcs.AllSpawns.Select(s => new NpcSpawnKey(s.MapId, s.NpcId, s.Cell)).ToHashSet();
            Assert.Empty(absent.Where(standing.Contains).Select(k => k.ToString()));
            // The rows this world has are still placed: one of them is enough to tell the guard
            // did not empty the world.
            Assert.Contains(rows.Where(k => !absent.Contains(k)), standing.Contains);
        }

        private static void Read(SqliteConnection connection, string sql, HashSet<long> into)
        {
            var command = connection.CreateCommand();
            command.CommandText = sql;
            using var reader = command.ExecuteReader();
            while (reader.Read()) into.Add(reader.GetInt64(0));
        }
    }
}
