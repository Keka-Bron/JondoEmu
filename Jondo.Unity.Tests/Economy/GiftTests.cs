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
    /// <summary>
    /// The shop's gifts: listed as jtg, handed to the character playing with the capture's jwj,
    /// iua and weight, and to one who is not straight into his bag.
    /// </summary>
    [Collection("forgemagic")]
    public sealed class GiftTests
    {
        private const long Account = 8_900_000_001;
        private const int Rune = 1523;

        [Fact]
        public async Task The_haven_bag_lottery_grants_one_gift_per_account_and_day()
        {
            const long lotteryAccount = Account + 700;
            var day = new DateOnly(2026, 12, 12);
            try
            {
                var grants = await Task.WhenAll(Enumerable.Range(0, 6)
                    .Select(_ => Task.Run(() => Gifts.GrantHavenBagLottery(lotteryAccount, Rune, day))));
                int first = Assert.Single(grants, id => id > 0);
                Assert.Equal(first, Assert.Single(Gifts.Of(lotteryAccount)).Id);
                Assert.NotNull(Gifts.Take(lotteryAccount, first));
                Assert.Equal(0, Gifts.GrantHavenBagLottery(lotteryAccount, Rune, day));
                Assert.Equal(0, Gifts.GrantHavenBagLottery(lotteryAccount, Rune, day.AddDays(-1)));
                int next = Gifts.GrantHavenBagLottery(lotteryAccount, Rune, day.AddDays(1));
                Assert.True(next > first);
                Assert.Equal(next, Assert.Single(Gifts.Of(lotteryAccount)).Id);
            }
            finally
            {
                foreach (var gift in Gifts.Of(lotteryAccount)) Gifts.Take(lotteryAccount, gift.Id);
                using var connection = new SqliteConnection(DatabaseManager.WorldConnectionString);
                connection.Open();
                using var cleanup = connection.CreateCommand();
                cleanup.CommandText = "DELETE FROM AccountHavenBagLottery WHERE AccountId = $account;";
                cleanup.Parameters.AddWithValue("$account", lotteryAccount);
                cleanup.ExecuteNonQuery();
            }
        }

        private static long Create(string name)
            => DatabaseManager.CreateCharacter(Account, 1, name, 8, 0, 1, new long[] { -1, -1, -1, -1, -1 },
                                               191105026, 1, 0, 0, Array.Empty<(int, int)>());

        private static int ItemsOf(long character)
        {
            using var connection = new SqliteConnection(DatabaseManager.WorldConnectionString);
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = "SELECT IFNULL(SUM(Quantity), 0) FROM CharacterItems WHERE CharacterId = $c AND Gid = $g;";
            command.Parameters.AddWithValue("$c", character);
            command.Parameters.AddWithValue("$g", Rune);
            return Convert.ToInt32(command.ExecuteScalar());
        }

        [Fact]
        public async Task A_gift_is_listed_and_handed_to_whoever_takes_it()
        {
            foreach (var old in Gifts.Of(Account)) Gifts.Take(Account, old.Id);
            long playing = Create("Regalado-Uno"), resting = Create("Regalado-Dos");
            Assert.True(playing > 0 && resting > 0);
            try
            {
                int first = Gifts.Grant(Account, Rune, 3, "Un regalo", "Para probar");
                int second = Gifts.Grant(Account, Rune, 2, "Otro regalo", "");

                var list = GiftService.Live.Snapshot(Account);
                Assert.Equal(new long[] { first, second }, list.Actions.Select(action => Assert.Single(action.ItemUids)));
                var item = Assert.Single(list.Actions[0].Content!.Items);
                Assert.Equal(Rune, item.ObjectGid);
                Assert.Equal(3, item.Quantity);
                Assert.Equal("Para probar", Gifts.Of(Account)[0].Description);

                await using var pipe = await ClientPipe.OpenAsync(Account, playing, 191105026, "Regalado-Uno");
                using (SessionContext.Push(pipe.Session))
                {
                    // Entry now uses this account's live list after its numeric HAAPI identity.
                    await GameEntryContinuationMessages.Live.SendAsync(pipe.Session);
                    var identity = await pipe.NextEvent<HaapiSessionEvent>();
                    Assert.Equal(pipe.Session.HaapiSessionUid.ToString(System.Globalization.CultureInfo.InvariantCulture), identity.SessionUid);
                    var atEntry = await pipe.NextEvent<GameActionItemListEvent>();
                    Assert.Equal(new long[] { first, second }, atEntry.Actions.Select(action => Assert.Single(action.ItemUids)));

                    // A gift granted while playing shows at once: the list again.
                    await GiftHandler.TellAsync(Account);
                    var refreshed = await pipe.NextEvent<GameActionItemListEvent>();
                    Assert.Equal(new long[] { first, second }, refreshed.Actions.Select(action => Assert.Single(action.ItemUids)));
                    Assert.Equal(new[] { "Un regalo", "Otro regalo" }, refreshed.Actions.Select(action => action.Content!.Title));

                    // To the one playing: jwj, the item and the weight, as the shop capture has it.
                    var entry = new GameEntryService(pipe.Session, new GameEntryBackend());
                    await pipe.DispatchAsync(new GameActionItemConsumeRequest(first, playing), entry);
                    Assert.Equal(first, (await pipe.NextEvent<GameActionItemConsumedEvent>()).ActionId);
                    await pipe.NextEvent<ObjectAddedEvent>();
                    await pipe.NextEvent<InventoryWeightEvent>();
                    Assert.Equal(3, ItemsOf(playing));

                    // Taken already: refused, nothing given.
                    await pipe.DispatchAsync(new GameActionItemConsumeRequest(first, playing), entry);
                    Assert.Equal(first, (await pipe.NextEvent<GameActionItemConsumedEvent>()).ActionId);
                    Assert.Equal(3, ItemsOf(playing));

                    // All of them to the other character, who is not playing: into his bag.
                    int third = Gifts.Grant(Account, Rune, 4, "Otro más", "");
                    await pipe.DispatchAsync(new GameActionItemConsumeAllRequest(resting), entry);
                    Assert.Equal(second, (await pipe.NextEvent<GameActionItemConsumedEvent>()).ActionId);
                    Assert.Equal(third, (await pipe.NextEvent<GameActionItemConsumedEvent>()).ActionId);
                    Assert.Equal(6, ItemsOf(resting));
                    Assert.Empty(Gifts.Of(Account));
                    await GiftHandler.TellAsync(Account);
                    Assert.Empty((await pipe.NextEvent<GameActionItemListEvent>()).Actions);
                }
            }
            finally
            {
                foreach (var gift in Gifts.Of(Account)) Gifts.Take(Account, gift.Id);
                DatabaseManager.DeleteCharacter(playing, Account);
                DatabaseManager.DeleteCharacter(resting, Account);
            }
        }
    }
}
