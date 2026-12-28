using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Database.Migrations;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Microsoft.Data.Sqlite;
using Xunit;
using JobProgress = Jondo.Unity.Server.Managers.JobExperience;

namespace Jondo.Unity.Tests.Economy;

public sealed class AccountJobsPerServerTests
{
    [Fact]
    public void Migration_merges_highest_experience_per_account_and_server_and_runs_once()
    {
        using var connection = new SqliteConnection("Data Source=:memory:");
        connection.Open();
        using (var setup = connection.CreateCommand())
        {
            setup.CommandText = """
                CREATE TABLE Characters (Id INTEGER PRIMARY KEY, AccountId INTEGER NOT NULL, ServerId INTEGER);
                CREATE TABLE CharacterJobs (
                    CharacterId INTEGER NOT NULL,
                    JobId INTEGER NOT NULL,
                    Experience INTEGER NOT NULL DEFAULT 0,
                    PRIMARY KEY (CharacterId, JobId)
                );
                INSERT INTO Characters VALUES (1, 100, 1), (2, 100, 1), (3, 100, 2), (4, 200, 1), (5, 300, NULL);
                INSERT INTO CharacterJobs VALUES
                    (1, 26, 1200),
                    (2, 26, 4800),
                    (2, 24, 500),
                    (3, 26, 300),
                    (4, 26, 999),
                    (5, 28, 700);
                """;
            setup.ExecuteNonQuery();
        }

        Assert.True(AccountJobsPerServerMigration.Apply(connection, defaultServerId: 290));
        Assert.False(AccountJobsPerServerMigration.Apply(connection, defaultServerId: 290));

        long? Read(long accountId, int serverId, int jobId)
        {
            using var cmd = connection.CreateCommand();
            cmd.CommandText = "SELECT Experience FROM AccountJobs WHERE AccountId = $a AND ServerId = $s AND JobId = $j;";
            cmd.Parameters.AddWithValue("$a", accountId);
            cmd.Parameters.AddWithValue("$s", serverId);
            cmd.Parameters.AddWithValue("$j", jobId);
            return cmd.ExecuteScalar() as long?;
        }

        Assert.Equal(4800L, Read(100, 1, 26));
        Assert.Equal(500L, Read(100, 1, 24));
        Assert.Equal(300L, Read(100, 2, 26));
        Assert.Equal(999L, Read(200, 1, 26));
        Assert.Equal(700L, Read(300, 290, 28));

        // Legacy rows remain intact for rollback safety.
        using (var count = connection.CreateCommand())
        {
            count.CommandText = "SELECT COUNT(*) FROM CharacterJobs;";
            Assert.Equal(6L, count.ExecuteScalar());
        }
    }

    [Fact]
    public void Save_and_load_share_per_account_and_server_and_prevent_regression()
    {
        const long accountA = 8_995_100_001, accountB = 8_995_100_002;
        const int serverA = 901, serverB = 902, job = 26;
        CleanAccountJobs(accountA, accountB);
        try
        {
            Assert.Equal(200L, DatabaseManager.SaveJobExperience(accountA, serverA, job, 200));
            Assert.Equal(500L, DatabaseManager.SaveJobExperience(accountA, serverA, job, 500));
            // Concurrent stale write must not decrease XP when allowDecrease is false.
            Assert.Equal(500L, DatabaseManager.SaveJobExperience(accountA, serverA, job, 300, allowDecrease: false));
            Assert.Equal(500L, DatabaseManager.LoadJobExperience(accountA, serverA)[job]);

            // Other server and other account remain isolated.
            Assert.Empty(DatabaseManager.LoadJobExperience(accountA, serverB));
            Assert.Empty(DatabaseManager.LoadJobExperience(accountB, serverA));

            // Admin override can still lower XP.
            Assert.Equal(100L, DatabaseManager.SaveJobExperience(accountA, serverA, job, 100, allowDecrease: true));
            Assert.Equal(100L, DatabaseManager.LoadJobExperience(accountA, serverA)[job]);
        }
        finally
        {
            CleanAccountJobs(accountA, accountB);
        }
    }

    [Fact]
    public async Task Job_xp_syncs_live_sessions_on_same_account_and_server_only()
    {
        const long account = 8_995_100_010, otherAccount = 8_995_100_011;
        const long map = 990_100_810;
        const int server = 911, otherServer = 912, job = 28;
        CleanAccountJobs(account, otherAccount);
        try
        {
            await using var earner = await ClientPipe.OpenAsync(account, account + 1, map, "Job-Earner", serverId: server);
            await using var sibling = await ClientPipe.OpenAsync(account, account + 2, map, "Job-Sibling", serverId: server);
            await using var otherServerChar = await ClientPipe.OpenAsync(account, account + 3, map, "Job-OtherSrv", serverId: otherServer);
            await using var otherPlayer = await ClientPipe.OpenAsync(otherAccount, otherAccount + 1, map, "Job-OtherAcc", serverId: server);

            long gain = JobProgress.Floor(5);
            await WorkshopHandler.GiveJobExperienceAsync(earner.Session, job, gain, bonus: false);

            Assert.Equal(gain, earner.Session.State.JobExperienceOf(job));
            Assert.Equal(gain, sibling.Session.State.JobExperienceOf(job));
            Assert.Equal(0L, otherServerChar.Session.State.JobExperienceOf(job));
            Assert.Equal(0L, otherPlayer.Session.State.JobExperienceOf(job));
            Assert.Equal(gain, DatabaseManager.LoadJobExperience(account, server)[job]);
            Assert.Empty(DatabaseManager.LoadJobExperience(account, otherServer));
            Assert.Empty(DatabaseManager.LoadJobExperience(otherAccount, server));

            Assert.Equal(5, (await sibling.NextEvent<JobLevelUpEvent>()).NewLevel);
            var synced = Assert.Single((await sibling.NextEvent<JobExperiencesUpdateEvent>()).Experiences);
            Assert.Equal((job, 5, gain), (synced.JobId, synced.JobLevel, synced.JobXp));
            await sibling.NextEvent<InventoryWeightEvent>();
            Assert.False(otherServerChar.FromServer.DataAvailable);
            Assert.False(otherPlayer.FromServer.DataAvailable);
        }
        finally
        {
            CleanAccountJobs(account, otherAccount);
        }
    }

    [Fact]
    public async Task What_two_characters_of_an_account_earn_at_once_is_added_up()
    {
        const long account = 8_995_100_020, map = 990_100_811;
        const int server = 913, job = 28, times = 25;
        CleanAccountJobs(account);
        try
        {
            await using var one = await ClientPipe.OpenAsync(account, account + 1, map, "Job-One", serverId: server);
            await using var other = await ClientPipe.OpenAsync(account, account + 2, map, "Job-Other", serverId: server);
            await Task.WhenAll(new[] { one, other }.Select(who => Task.Run(() =>
            {
                for (int i = 0; i < times; i++) WorkshopHandler.EarnJobExperience(who.Session, job, 10, out _, out _);
            })));
            Assert.Equal(2 * times * 10, DatabaseManager.LoadJobExperience(account, server)[job]);
        }
        finally
        {
            CleanAccountJobs(account);
        }
    }

    private static void CleanAccountJobs(params long[] accounts)
    {
        DatabaseManager.EnsureProgressionTables();
        using var connection = new SqliteConnection(DatabaseManager.WorldConnectionString);
        connection.Open();
        using var command = connection.CreateCommand();
        foreach (long account in accounts)
        {
            command.Parameters.Clear();
            command.CommandText = "DELETE FROM AccountJobs WHERE AccountId = $a;";
            command.Parameters.AddWithValue("$a", account);
            command.ExecuteNonQuery();
        }
    }
}
