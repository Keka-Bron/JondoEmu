using System;
using System.Linq;
using System.Threading.Tasks;
using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Microsoft.Data.Sqlite;
using Xunit;

namespace Jondo.Unity.Tests.Economy
{
    /// <summary>The haven bag's machine gives its piece of equipment once a day to an account, however it is asked.</summary>
    [Collection("forgemagic")]
    public sealed class DailyLotteryTests
    {
        private const long Account = 8_931_000_001, First = 8_931_100_001, Second = 8_931_100_002, Map = 8_931_200_001;
        private const int Element = 516925;

        [Fact]
        public async Task Two_characters_clicking_at_once_and_again_after_logging_in_get_one_prize()
        {
            Clean();
            ServerSettings.UseForTests(new ServerSettings());
            try
            {
                await using (var one = await ClientPipe.OpenAsync(Account, First, Map, "Gambler"))
                await using (var other = await ClientPipe.OpenAsync(Account, Second, Map, "Gambled"))
                {
                    var clicks = Enumerable.Range(0, 6).Select(i => Task.Run(() => DrawAsync(i % 2 == 0 ? one : other)));
                    await Task.WhenAll(clicks).WaitAsync(TimeSpan.FromSeconds(60));
                }
                Assert.Equal(1, Prizes());

                // Back in the world, on a connection of its own: what counts is in the database.
                await using var again = await ClientPipe.OpenAsync(Account, First, Map, "Gambler");
                await DrawAsync(again);
                await again.NextEvent<InteractiveUsedEvent>();
                var refusal = await again.NextEvent<HavenBagLotteryResultEvent>();
                Assert.Equal(DailyLotteryResult.HavenBagDailyLotteryAlreadyUsed, refusal.Result);
                Assert.Null(refusal.PrizeItemUid);
                Assert.Equal(1, Prizes());

                // The next day of the server's clock there is another.
                Execute("UPDATE AccountHavenBagLottery SET DrawDay = '2026-01-01' WHERE AccountId = $a;");
                await DrawAsync(again);
                Assert.Equal(2, Prizes());
            }
            finally
            {
                ServerSettings.UseForTests(new ServerSettings());
                Clean();
            }
        }

        [Fact]
        public void The_day_is_the_game_s_and_turns_at_midnight_in_Paris()
        {
            Assert.Equal(new DateOnly(2026, 12, 30), Gifts.LotteryDay(DateTimeOffset.Parse("2026-12-30T22:59:59Z")));
            Assert.Equal(new DateOnly(2026, 12, 31), Gifts.LotteryDay(DateTimeOffset.Parse("2026-12-30T23:00:00Z")));
        }

        [Fact]
        public async Task An_owner_can_lift_the_limit()
        {
            Clean();
            ServerSettings.UseForTests(new ServerSettings { HavenBagLotteryUnlimited = true });
            try
            {
                await using var pipe = await ClientPipe.OpenAsync(Account, First, Map, "Gambler");
                await DrawAsync(pipe);
                await DrawAsync(pipe);
                Assert.Equal(2, Prizes());
            }
            finally
            {
                ServerSettings.UseForTests(new ServerSettings());
                Clean();
            }
        }

        private static async Task DrawAsync(ClientPipe pipe)
        {
            using var context = SessionContext.Push(pipe.Session);
            await LotteryHandler.DrawAsync(pipe.Session, Element, Lottery.Skill);
        }

        private static int Prizes()
            => Convert.ToInt32(Execute("SELECT COUNT(*) FROM CharacterItems WHERE CharacterId IN ($f, $s);"));

        private static void Clean()
        {
            Gifts.Of(Account); // the tables exist from here on
            Execute("DELETE FROM AccountHavenBagLottery WHERE AccountId = $a; DELETE FROM CharacterItems WHERE CharacterId IN ($f, $s);");
        }

        private static object? Execute(string sql)
        {
            using var connection = new SqliteConnection(DatabaseManager.WorldConnectionString);
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = sql;
            command.Parameters.AddWithValue("$a", Account);
            command.Parameters.AddWithValue("$f", First);
            command.Parameters.AddWithValue("$s", Second);
            return command.ExecuteScalar();
        }
    }
}
