using System;
using Jondo.Unity.Server.Managers;
using Microsoft.Data.Sqlite;
using Xunit;

namespace Jondo.Unity.Tests.Sessions
{
    /// <summary>
    /// The world moved to another server ID (docs/server-ids.md): the characters go with it, the open server is a
    /// classic one whatever its ID, and a destination that already holds data stops the move with nothing changed.
    /// </summary>
    public class ServerIdMigrationTests
    {
        private static SqliteConnection World()
        {
            var db = new SqliteConnection("Data Source=:memory:");
            db.Open();
            using var create = db.CreateCommand();
            create.CommandText = """
                CREATE TABLE Servers (Id INTEGER PRIMARY KEY, Name TEXT NOT NULL, Type INTEGER NOT NULL DEFAULT 1,
                    Status INTEGER NOT NULL DEFAULT 3, Joinable INTEGER NOT NULL DEFAULT 0, IsDefault INTEGER NOT NULL DEFAULT 0);
                CREATE TABLE Characters (Id INTEGER PRIMARY KEY, ServerId INTEGER NOT NULL, Name TEXT NOT NULL);
                INSERT INTO Servers (Id, Name, Type, Status, Joinable, IsDefault) VALUES (290, 'Tal Kasha', 1, 3, 1, 1);
                INSERT INTO Characters (Id, ServerId, Name) VALUES (1, 290, 'First'), (2, 290, 'Second');
                """;
            create.ExecuteNonQuery();
            return db;
        }

        private static long Scalar(SqliteConnection db, string sql)
        {
            using var command = db.CreateCommand();
            command.CommandText = sql;
            return Convert.ToInt64(command.ExecuteScalar());
        }

        [Fact]
        public void The_characters_follow_the_world_and_the_open_server_is_classic()
        {
            using var db = World();

            DatabaseManager.SeedServers(db, 295);

            Assert.Equal(2, Scalar(db, "SELECT COUNT(*) FROM Characters WHERE ServerId=295;"));
            Assert.Equal(0, Scalar(db, "SELECT COUNT(*) FROM Characters WHERE ServerId=290;"));
            Assert.Equal(295, Scalar(db, "SELECT Id FROM Servers WHERE Joinable=1;"));
            Assert.Equal(1, Scalar(db, "SELECT COUNT(*) FROM Servers WHERE Joinable=1;"));
            // 295 is mono-account (0) in the capture; open, it is classic, so several accounts can still play.
            Assert.Equal(1, Scalar(db, "SELECT Type FROM Servers WHERE Id=295;"));
        }

        [Fact]
        public void A_destination_that_already_holds_data_stops_the_move_with_nothing_changed()
        {
            using var db = World();
            using (var add = db.CreateCommand())
            {
                add.CommandText = "INSERT INTO Characters (Id, ServerId, Name) VALUES (3, 291, 'Third');";
                add.ExecuteNonQuery();
            }

            Assert.Throws<InvalidOperationException>(() => DatabaseManager.SeedServers(db, 291));

            Assert.Equal(2, Scalar(db, "SELECT COUNT(*) FROM Characters WHERE ServerId=290;"));
            Assert.Equal(290, Scalar(db, "SELECT Id FROM Servers WHERE Joinable=1;"));
        }
    }
}
