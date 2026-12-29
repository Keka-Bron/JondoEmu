using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Jondo.Unity.Protocol;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Microsoft.Data.Sqlite;
using Xunit;
using Game = Jondo.Unity.Protocol.Game;

namespace Jondo.Unity.Tests.Economy
{
    /// <summary>
    /// The bank: its frames against "Interactivos varios/entrar en banco bonta-abrir cofre
    /// gremio-usarlo-abrir cofre personal del banco.pcapng" (and the bin in front of it), and its
    /// storage against world.db -- per account, shared, never below zero, safe from anywhere.
    /// </summary>
    [Collection("forgemagic")]
    public class BankTests
    {
        private static byte[] Hex(string hex) => Convert.FromHexString(hex);

        private static HavenBagStore.StoredItem Stack(int gid, int quantity, long uid)
            => new HavenBagStore.StoredItem { Gid = gid, Quantity = quantity, Uid = uid, Effects = "" };

        // ─── The frames ─────────────────────────────────────────────────────────

        [Fact]
        public async Task The_banker_s_greeting_is_frame_74()
        {
            var capture = new EventCapture();
            var effects = new Dictionary<long, IReadOnlyList<long>> { [63535] = BankHandler.ConsultReplyEffects };
            long[] replies = [63535, 63536];
            await NpcHandler.SendQuestionAsync(capture.Session, 47810, replies, effects, lineParameters: ["1397"]);
            var question = capture.Single<Game.NpcDialogQuestionEvent>();
            Assert.Equal(47810, question.MessageId);
            Assert.Equal("1397", Assert.Single(question.DialogParams));
            Assert.Equal(new[] { 63535, 63536 }, question.VisibleReplies.Select(r => r.ReplyId));
            Assert.Equal(196, Assert.Single(question.VisibleReplies[0].Actions).Id);
            Assert.Empty(question.VisibleReplies[1].Actions);
            Assert.Equal(47810, capture.Session.State.LastNpcQuestion);
            Assert.Equal(replies, capture.Session.State.LastNpcReplies);
        }

        [Fact]
        public void Opening_is_frames_81_to_83()
        {
            Assert.Equal(Hex("1014220431333937"), BankProtocol.BuildFeePaid(1397));
            Assert.Equal(Hex("08a6e1c41f"), ConnectionProtocol.BuildKamas(66138278));
            Assert.Equal(Hex("08ffffffff071810"), BankProtocol.BuildOpened());
        }

        [Theory]
        [InlineData(0)]
        [InlineData(5000)]
        public void Bank_content_keeps_the_stack_and_balance(long kamas)
        {
            var content = InventoryMessages.FromCatalogue.Storage([Stack(2675, 2, 530090615)], kamas);
            Assert.Equal(kamas, content.Kamas);
            var stack = Assert.Single(content.Objects);
            Assert.Equal(Equipment.Bag, stack.Position);
            Assert.Equal((2675, 2, 530090615), (stack.Item.Gid, stack.Item.Quantity, stack.Item.Uid));
            Assert.Empty(stack.Item.Effects);
        }

        [Fact]
        public async Task Closing_the_bank_ends_the_exchange_and_clears_the_open_map()
        {
            var capture = new EventCapture();
            capture.Session.State.BankMapId = 217059328;
            await BankHandler.CloseAsync(capture.Session);
            Assert.Equal(0, capture.Session.State.BankMapId);
            Assert.Equal(new Game.ExchangeLeaveEvent(false, Game.DialogType.DialogExchange),
                capture.Single<Game.ExchangeLeaveEvent>());
        }

        [Fact]
        public void Items_in_and_out_are_the_captures()
        {
            // In, frames 49-50 of the bank capture: itd with the new uid, ium with the old one.
            Assert.Equal(Hex("0a10083f2a0c08da890118012088c3988002"),
                         ConnectionProtocol.BuildItemArrived(1, Stack(17626, 1, 537272712)));
            Assert.Equal(Hex("0883acecfe01"), ConnectionProtocol.BuildItemGone(534451715));

            // Out, frames 62-63: iua with another new uid, itc with the bank's.
            Assert.Equal(Hex("1a10083f2a0c08da8901180120f698998002"),
                         ConnectionProtocol.BuildItemArrived(3, Stack(17626, 1, 537283702)));
            Assert.Equal(Hex("0888c3988002"), ConnectionProtocol.BuildItemGone(537272712));

            // An arrival on a stack already in the bag, frame 36 of the bin capture: ivj 2.
            Assert.Equal(Hex("1a0810aacaa080021802"), ConnectionProtocol.BuildItemQuantity(537404714, 2));
            // And what is left of the storage's stack, frame 37: itd with 2.
            Assert.Equal(Hex("0a0f083f2a0b088803180220d1cd938002"),
                         ConnectionProtocol.BuildItemArrived(1, Stack(392, 2, 537192145)));
        }

        // ─── The bankers ────────────────────────────────────────────────────────

        [Fact]
        public void The_bank_reply_is_the_last_one_with_its_wording()
        {
            // The Banquero bontariano, 6394, as his template declares them.
            var consult = new HashSet<long> { 913010, 913011 };
            var banker = Bankers.Pick(6394, new long[] { 63534, 63535, 63536 },
                                      new long[] { 913010, 913011, 913013 }, consult);

            Assert.NotNull(banker);
            Assert.Equal(63535, banker!.Consult);
            Assert.Equal(2, banker.Candidates);

            // With no written conversation he offers his last reply; with the bank in front, frame 74.
            Assert.Equal(new long[] { 63535, 63536 }, BankHandler.WithTheBankReply(banker, new long[] { 63536 }));
            Assert.Equal(new long[] { 63535, 63536 }, BankHandler.WithTheBankReply(banker, new long[] { 63535, 63536 }));

            Assert.Null(Bankers.Pick(1, new long[] { 5, 6 }, new long[] { 7, 8 }, consult));
        }

        [Fact]
        public void The_wording_is_in_the_client_s_texts()
        {
            var keys = Bankers.TextKeysSaying(Bankers.ConsultWording);
            Assert.Contains(913010L, keys);
            Assert.Contains(913011L, keys);
            Assert.Contains(909688L, keys);   // the Brakmarian banker's
        }

        /// <summary>
        /// «nivel 10 como mínimo»: under it the Bontarian says his 47811, «no tienes el estatus
        /// necesario para acceder a un cofre fuerte del banco», found by its wording.
        /// </summary>
        [Fact]
        public void Under_level_ten_the_banker_refuses_in_his_own_words()
        {
            Assert.False(Bankers.MayOpen(9));
            Assert.True(Bankers.MayOpen(10));

            var refusals = Bankers.TextKeysSaying(Bankers.RefusalWording);
            Assert.Contains(913009L, refusals);
            Assert.Equal(47811, Bankers.RefusalOf(new long[] { 47810, 47811, 47812 },
                                                  new long[] { 913008, 913009, 913012 }, refusals));
            Assert.Equal(0, Bankers.RefusalOf(new long[] { 47810 }, new long[] { 913008 }, refusals));
        }

        // ─── Storage ────────────────────────────────────────────────────────────

        private static void Forget(long[] accounts, long[] characters)
        {
            // The tables are the bank's to create; a base fresh out of datos/world.zip has none.
            Bank.Initialize();

            using var connection = new SqliteConnection(DatabaseManager.WorldConnectionString);
            connection.Open();
            foreach (long account in accounts)
            {
                using var items = connection.CreateCommand();
                items.CommandText = "DELETE FROM BankItems WHERE AccountId = $a; DELETE FROM BankAccounts WHERE AccountId = $a;";
                items.Parameters.AddWithValue("$a", account);
                items.ExecuteNonQuery();
            }
            foreach (long character in characters)
            {
                using var items = connection.CreateCommand();
                items.CommandText = "DELETE FROM CharacterItems WHERE CharacterId = $c;";
                items.Parameters.AddWithValue("$c", character);
                items.ExecuteNonQuery();
            }
        }

        private static long Give(long character, int gid, int quantity, int position = Equipment.Bag)
        {
            long uid = DatabaseManager.NextItemUid();
            Assert.True(DatabaseManager.InsertCharacterItem(uid, character, gid, quantity, position, null));
            return uid;
        }

        private static int InBag(long character, long uid)
            => HavenBagStore.FromInventory(character, uid)?.Quantity ?? 0;

        [Fact]
        public async Task Bank_deposit_drops_only_the_moved_items_smithmagic_pool_before_stacking()
        {
            const long account = 8_800_000_081, character = 8_800_100_081;
            const string clean = "[[125,42,0,0]]";
            const string forged = "[[125,42,0,0],[-1,125,0,0]]";
            Bank.Initialize();
            Forget(new[] { account }, new[] { character });
            try
            {
                long first = DatabaseManager.NextItemUid(), pair = DatabaseManager.NextItemUid();
                Assert.True(DatabaseManager.InsertCharacterItem(first, character, 17626, 1, Equipment.Bag, clean));
                Assert.True(DatabaseManager.InsertCharacterItem(pair, character, 17626, 2, Equipment.Bag, forged));
                var original = await Bank.DepositAsync(new(account, 1), character, first, 1);
                var part = await Bank.DepositAsync(new(account, 1), character, pair, 1);
                Assert.Equal(original!.InBank.Uid, part!.InBank.Uid);
                Assert.Equal(2, part.InBank.Quantity);
                Assert.Equal(clean, part.InBank.Effects);
                Assert.Equal(forged, HavenBagStore.FromInventory(character, pair)!.Effects);
                var back = await Bank.WithdrawAsync(new(account, 1), character, part.InBank.Uid, 1);
                Assert.Equal(clean, back!.InBag.Effects);
            }
            finally
            {
                Forget(new[] { account }, new[] { character });
            }
        }

        [Fact]
        public async Task Stacks_go_in_and_out_whole_or_in_part()
        {
            const long account = 8_800_000_001, character = 8_800_100_001;
            Bank.Initialize();
            Forget(new[] { account }, new[] { character });
            try
            {
                long single = Give(character, 17626, 1);
                long pile = Give(character, 392, 10);

                // The whole stack: gone from the bag, in the bank under a new uid.
                var whole = await Bank.DepositAsync(new(account, 1), character, single, 1);
                Assert.NotNull(whole);
                Assert.True(whole!.NewStack);
                Assert.Equal(0, whole.LeftInBag);
                Assert.NotEqual(single, whole.InBank.Uid);
                Assert.Equal(0, InBag(character, single));

                // Four of ten: six stay behind.
                var four = await Bank.DepositAsync(new(account, 1), character, pile, 4);
                Assert.Equal(6, four!.LeftInBag);
                Assert.Equal(4, four.InBank.Quantity);
                Assert.Equal(6, InBag(character, pile));

                // Three more land on the same bank stack.
                var three = await Bank.DepositAsync(new(account, 1), character, pile, 3);
                Assert.False(three!.NewStack);
                Assert.Equal(four.InBank.Uid, three.InBank.Uid);
                Assert.Equal(7, three.InBank.Quantity);
                Assert.Equal(2, Bank.ItemsOf(new(account, 1)).Count);
                Assert.Equal(2, Bank.FeeOf(new(account, 1)));

                // Two out: they join what is left in the bag, and five stay in the bank.
                var two = await Bank.WithdrawAsync(new(account, 1), character, three.InBank.Uid, 2);
                Assert.True(two!.Merged);
                Assert.Equal(pile, two.InBag.Uid);
                Assert.Equal(5, two.InBag.Quantity);
                Assert.Equal(5, two.LeftInBank!.Quantity);

                // Asking for more than there is takes what there is.
                var rest = await Bank.WithdrawAsync(new(account, 1), character, three.InBank.Uid, 99);
                Assert.Equal(5, rest!.Moved);
                Assert.Null(rest.LeftInBank);
                Assert.Equal(10, InBag(character, pile));

                // The single one comes back under a uid of its own.
                var back = await Bank.WithdrawAsync(new(account, 1), character, whole.InBank.Uid, 1);
                Assert.False(back!.Merged);
                Assert.NotEqual(whole.InBank.Uid, back.InBag.Uid);
                Assert.Equal(1, InBag(character, back.InBag.Uid));
                Assert.Empty(Bank.ItemsOf(new(account, 1)));

                // Nothing that is not there moves.
                Assert.Null(await Bank.WithdrawAsync(new(account, 1), character, whole.InBank.Uid, 1));
                Assert.Null(await Bank.DepositAsync(new(account, 1), character, single, 1));
            }
            finally
            {
                Forget(new[] { account }, new[] { character });
            }
        }

        [Fact]
        public async Task A_worn_item_does_not_go_in()
        {
            const long account = 8_800_000_002, character = 8_800_100_002;
            Forget(new[] { account }, new[] { character });
            try
            {
                long ring = Give(character, 2469, 1, position: 2);
                Assert.Null(await Bank.DepositAsync(new(account, 1), character, ring, 1));
                Assert.Equal(1, InBag(character, ring));
                Assert.Empty(Bank.ItemsOf(new(account, 1)));
            }
            finally
            {
                Forget(new[] { account }, new[] { character });
            }
        }

        [Fact]
        public async Task Every_character_of_the_account_sees_the_same_bank()
        {
            const long account = 8_800_000_003, other = 8_800_000_004;
            const long first = 8_800_100_003, second = 8_800_100_004, stranger = 8_800_100_005;
            Forget(new[] { account, other }, new[] { first, second, stranger });
            try
            {
                long uid = Give(first, 6902, 3);
                var gone = await Bank.DepositAsync(new(account, 1), first, uid, 3);

                // The second character of the account takes out what the first put in...
                var taken = await Bank.WithdrawAsync(new(account, 1), second, gone!.InBank.Uid, 3);
                Assert.NotNull(taken);
                Assert.Equal(3, InBag(second, taken!.InBag.Uid));
                Assert.Equal(0, InBag(first, taken.InBag.Uid));

                // ...and another account's bank knows nothing of it.
                long mine = Give(stranger, 6902, 1);
                var theirs = await Bank.DepositAsync(new(other, 1), stranger, mine, 1);
                Assert.Null(await Bank.WithdrawAsync(new(account, 1), first, theirs!.InBank.Uid, 1));
                Assert.Single(Bank.ItemsOf(new(other, 1)));
                Assert.Empty(Bank.ItemsOf(new(account, 1)));

                // Kamas are the account's too.
                Assert.NotNull(await Bank.MoveKamasAsync(new(account, 1), first, 1_000, 400));
                var out1 = await Bank.MoveKamasAsync(new(account, 1), second, 0, -400);
                Assert.Equal(400, out1!.Value.Character);
                Assert.Equal(0, Bank.KamasOf(new(account, 1)));
            }
            finally
            {
                Forget(new[] { account, other }, new[] { first, second, stranger });
            }
        }

        [Fact]
        public async Task An_account_has_a_bank_on_each_server()
        {
            const long account = 8_800_000_061, character = 8_800_100_061;
            AccountOnServer here = new(account, 1), elsewhere = new(account, 2);
            Forget(new[] { account }, new[] { character });
            try
            {
                Assert.True(await Bank.AddKamasAsync(here, 500));
                Assert.True(await Bank.AddKamasAsync(elsewhere, 30));
                Assert.Equal((500L, 30L), (Bank.KamasOf(here), Bank.KamasOf(elsewhere)));

                long uid = Give(character, 2469, 1);
                Assert.NotNull(await Bank.DepositAsync(here, character, uid, 1));
                Assert.Empty(Bank.ItemsOf(elsewhere));
                long banked = Assert.Single(Bank.ItemsOf(here)).Uid;
                Assert.Null(await Bank.WithdrawAsync(elsewhere, character, banked, 1));
                Assert.Single(Bank.ItemsOf(here));
            }
            finally
            {
                Forget(new[] { account }, new[] { character });
            }
        }

        [Fact]
        public void The_bank_of_before_goes_to_the_server_with_the_most_characters()
        {
            using var connection = new SqliteConnection("Data Source=:memory:");
            connection.Open();
            object Run(string sql)
            {
                using var command = connection.CreateCommand();
                command.CommandText = sql;
                return command.ExecuteScalar();
            }

            int other = DatabaseManager.DefaultServerId + 1;
            Run($@"CREATE TABLE Characters (Id INTEGER PRIMARY KEY, AccountId INTEGER, ServerId INTEGER);
                   INSERT INTO Characters (AccountId, ServerId) VALUES (1, {other}), (1, {other}), (1, {DatabaseManager.DefaultServerId});
                   CREATE TABLE BankAccounts (AccountId INTEGER PRIMARY KEY, Kamas INTEGER NOT NULL DEFAULT 0);
                   INSERT INTO BankAccounts VALUES (1, 700), (2, 80);
                   CREATE TABLE BankItems (Uid INTEGER PRIMARY KEY, AccountId INTEGER NOT NULL, Gid INTEGER NOT NULL,
                                           Quantity INTEGER NOT NULL DEFAULT 1, Effects TEXT);
                   INSERT INTO BankItems VALUES (10, 1, 2469, 3, NULL), (11, 2, 2469, 4, NULL);");

            // The second start finds nothing left to move.
            for (int start = 0; start < 2; start++)
            {
                Bank.SplitByServer(connection);
                Assert.Equal(700L, Run($"SELECT Kamas FROM BankAccounts WHERE AccountId = 1 AND ServerId = {other};"));
                Assert.Equal(80L, Run($"SELECT Kamas FROM BankAccounts WHERE AccountId = 2 AND ServerId = {DatabaseManager.DefaultServerId};"));
                Assert.Equal(2L, Run("SELECT COUNT(*) FROM BankAccounts;"));
                Assert.Equal(3L, Run($"SELECT Quantity FROM BankItems WHERE Uid = 10 AND ServerId = {other};"));
                Assert.Equal(4L, Run($"SELECT Quantity FROM BankItems WHERE Uid = 11 AND ServerId = {DatabaseManager.DefaultServerId};"));
            }
        }

        [Fact]
        public async Task Kamas_go_in_and_out_and_never_below_zero()
        {
            const long account = 8_800_000_005, character = 8_800_100_006;
            Forget(new[] { account }, Array.Empty<long>());
            try
            {
                var put = await Bank.MoveKamasAsync(new(account, 1), character, 1_500, 1_000);
                Assert.Equal(new Bank.KamasMove(500, 1_000, 1_000), put);

                // More than the purse holds puts the purse in, no more.
                var all = await Bank.MoveKamasAsync(new(account, 1), character, 500, 9_999);
                Assert.Equal(new Bank.KamasMove(0, 1_500, 500), all);

                var some = await Bank.MoveKamasAsync(new(account, 1), character, 0, -200);
                Assert.Equal(new Bank.KamasMove(200, 1_300, -200), some);

                // More than the bank holds takes the bank out, no more; then nothing moves.
                var rest = await Bank.MoveKamasAsync(new(account, 1), character, 200, -99_999);
                Assert.Equal(new Bank.KamasMove(1_500, 0, -1_300), rest);
                Assert.Null(await Bank.MoveKamasAsync(new(account, 1), character, 1_500, -1));
                Assert.Null(await Bank.MoveKamasAsync(new(account, 1), character, 0, 1));
                Assert.Equal(0, Bank.KamasOf(new(account, 1)));
            }
            finally
            {
                Forget(new[] { account }, Array.Empty<long>());
            }
        }

        [Fact]
        public async Task Kamas_come_from_outside_with_nobody_online()
        {
            const long account = 8_800_000_006;
            Forget(new[] { account }, Array.Empty<long>());
            try
            {
                Assert.Null(SessionRegistry.InWorld().FirstOrDefault(s => s.AccountId == account));

                Assert.True(await Bank.AddKamasAsync(new(account, 1), 5_000));
                Assert.Equal(5_000, Bank.KamasOf(new(account, 1)));

                // A take larger than the bank is refused whole.
                Assert.False(await Bank.AddKamasAsync(new(account, 1), -6_000));
                Assert.Equal(5_000, Bank.KamasOf(new(account, 1)));

                Assert.True(await Bank.AddKamasAsync(new(account, 1), -5_000));
                Assert.Equal(0, Bank.KamasOf(new(account, 1)));

                Assert.True(await Bank.AddKamasAsync(new(account, 1), 0));
                Assert.False(await Bank.AddKamasAsync(new(0, 1), 10));

                // No overflow either.
                Assert.True(await Bank.AddKamasAsync(new(account, 1), long.MaxValue));
                Assert.False(await Bank.AddKamasAsync(new(account, 1), 1));
                Assert.Equal(long.MaxValue, Bank.KamasOf(new(account, 1)));
            }
            finally
            {
                Forget(new[] { account }, Array.Empty<long>());
            }
        }

        [Fact]
        public async Task Kamas_from_many_threads_at_once_all_arrive()
        {
            const long account = 8_800_000_007;
            Forget(new[] { account }, Array.Empty<long>());
            try
            {
                var credits = Enumerable.Range(0, 50).Select(_ => Task.Run(() => Bank.AddKamasAsync(new(account, 1), 100)));
                var debits = Enumerable.Range(0, 20).Select(_ => Task.Run(async () =>
                {
                    // A debit may come before there is anything to take; it is then refused and retried.
                    while (!await Bank.AddKamasAsync(new(account, 1), -10)) await Task.Yield();
                    return true;
                }));

                var results = await Task.WhenAll(credits.Concat(debits));
                Assert.All(results, Assert.True);
                Assert.Equal(50 * 100 - 20 * 10, Bank.KamasOf(new(account, 1)));
            }
            finally
            {
                Forget(new[] { account }, Array.Empty<long>());
            }
        }

        [Fact]
        public async Task Kamas_from_outside_reach_a_seller_standing_at_the_counter()
        {
            const long account = 8_800_000_008, character = 8_800_100_008;
            Forget(new[] { account }, Array.Empty<long>());
            var seller = GameSession.SinSocket();
            seller.BindAccount(account, 1);
            seller.State.CharacterId = character;
            seller.State.MapId = 217059328;
            seller.State.BankMapId = 217059328;
            seller.EnterWorld();
            Assert.True(SessionRegistry.Register(seller));
            try
            {
                // From another thread and no session at all, as a buyer's would be for this one.
                Assert.True(await Task.Run(() => Bank.AddKamasAsync(new(account, 1), 12_345)));
                Assert.Equal(12_345, Bank.KamasOf(new(account, 1)));
                using (SessionContext.Push(seller)) Assert.True(BankHandler.IsOpen);
            }
            finally
            {
                SessionRegistry.Unregister(seller);
                Forget(new[] { account }, Array.Empty<long>());
            }
        }

        [Fact]
        public async Task Opening_costs_a_kama_a_stack()
        {
            const long account = 8_800_000_009, character = 8_800_100_009;
            Forget(new[] { account }, new[] { character });
            try
            {
                // An empty bank is free.
                var free = await Bank.OpenAsync(new(account, 1), character, 0);
                Assert.True(free!.Paid);
                Assert.Equal(0, free.Fee);

                foreach (int gid in new[] { 6902, 6903, 392 })
                    await Bank.DepositAsync(new(account, 1), character, Give(character, gid, 5), 5);

                var paid = await Bank.OpenAsync(new(account, 1), character, 10);
                Assert.True(paid!.Paid);
                Assert.Equal(3, paid.Fee);
                Assert.Equal(7, paid.CharacterKamas);
                Assert.Equal(3, paid.Items.Count);

                var shortOf = await Bank.OpenAsync(new(account, 1), character, 2);
                Assert.False(shortOf!.Paid);
                Assert.Equal(2, shortOf.CharacterKamas);
            }
            finally
            {
                Forget(new[] { account }, new[] { character });
            }
        }

        // ─── At the counter ─────────────────────────────────────────────────────

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public async Task Kamas_move_sends_purse_then_storage_to_the_requester(bool registered)
        {
            const long account = 8_800_000_045, character = 8_800_100_045, map = 217059328;
            Forget([account], [character]);
            await using var player = await ClientPipe.OpenAsync(account, character, map);
            await using var viewer = await ClientPipe.OpenAsync(account, character + 1, map);
            try
            {
                player.Session.State.BankMapId = viewer.Session.State.BankMapId = map;
                player.Session.State.Kamas = 500;
                if (!registered) SessionRegistry.Unregister(player.Session);
                await player.DispatchAsync(new Game.ExchangeMoveKamaRequest(70), new(player.Session, new GameEntryBackend()));
                Assert.Equal(new Game.KamasUpdateEvent(430), await player.NextEvent<Game.KamasUpdateEvent>());
                Assert.Equal(70, (await player.NextEvent<Game.StorageInventoryContentEvent>()).Kamas);
                if (registered) Assert.Equal(70, (await viewer.NextEvent<Game.StorageInventoryContentEvent>()).Kamas);
                else await viewer.Quiet();
            }
            finally { Forget([account], [character]); }
        }

        [Fact]
        public async Task At_the_counter_a_player_pays_moves_things_and_closes()
        {
            const long account = 8_800_000_010, character = 8_800_100_010;
            Forget(new[] { account }, new[] { character });
            var player = GameSession.SinSocket();
            player.BindAccount(account, 1);
            player.State.CharacterId = character;
            player.State.MapId = 217059328;
            player.State.Kamas = 1_000;
            player.State.CharacterLevel = Bankers.MinimumLevel;
            player.EnterWorld();
            Assert.True(SessionRegistry.Register(player));
            try
            {
                using (SessionContext.Push(player))
                {
                    long uid = Give(character, 17626, 1);
                    Equipment.Add(player, uid, 17626, 1, Equipment.Bag, null);

                    Assert.False(BankHandler.IsOpen);
                    Assert.False(await BankHandler.MoveAsync(player, 1, uid));

                    // Under level 10 there is no chest.
                    player.State.CharacterLevel = Bankers.MinimumLevel - 1;
                    await BankHandler.OpenAsync(player);
                    Assert.False(BankHandler.IsOpen);
                    player.State.CharacterLevel = Bankers.MinimumLevel;

                    await BankHandler.OpenAsync(player);
                    Assert.True(BankHandler.IsOpen);
                    Assert.Equal(1_000, player.State.Kamas);   // nothing inside yet, nothing to pay

                    // In: gone from the bag and from the session's inventory.
                    Assert.True(await BankHandler.MoveAsync(player, 1, uid));
                    Assert.Null(Equipment.ByUid(player, uid));
                    var stored = Assert.Single(Bank.ItemsOf(new(account, 1)));

                    // Out, with the -1 of frame 61: back under a new uid.
                    Assert.True(await BankHandler.MoveAsync(player, -1, stored.Uid));
                    Assert.Empty(Bank.ItemsOf(new(account, 1)));
                    var back = Assert.Single(Equipment.All(player), i => i.Template == 17626);
                    Assert.NotEqual(stored.Uid, back.Uid);
                    Assert.Equal(1, InBag(character, back.Uid));

                    // Kamas in and out.
                    Assert.True(await BankHandler.KamasAsync(player, 300));
                    Assert.Equal(700, player.State.Kamas);
                    Assert.Equal(300, Bank.KamasOf(new(account, 1)));
                    Assert.True(await BankHandler.KamasAsync(player, -100));
                    Assert.Equal(800, player.State.Kamas);
                    Assert.Equal(200, Bank.KamasOf(new(account, 1)));

                    await BankHandler.CloseAsync(player);
                    Assert.False(BankHandler.IsOpen);
                    Assert.False(await BankHandler.KamasAsync(player, 1));

                    // Put something in, and the next opening costs one kama.
                    await BankHandler.OpenAsync(player);
                    Assert.True(await BankHandler.MoveAsync(player, 1, back.Uid));
                    await BankHandler.CloseAsync(player);
                    await BankHandler.OpenAsync(player);
                    Assert.Equal(799, player.State.Kamas);

                    // A window left open does not follow its owner to another map.
                    player.State.MapId = 191104002;
                    Assert.False(BankHandler.IsOpen);
                }
            }
            finally
            {
                SessionRegistry.Unregister(player);
                Forget(new[] { account }, new[] { character });
            }
        }

        /// <summary>The transfer buttons: everything in, everything out, a selection, what is already there.</summary>
        [Fact]
        public async Task The_transfer_buttons_move_whole_bags()
        {
            const long account = 8_800_000_011, character = 8_800_100_011;
            Forget(new[] { account }, new[] { character });
            var player = GameSession.SinSocket();
            player.BindAccount(account, 1);
            player.State.CharacterId = character;
            player.State.MapId = 217059328;
            player.State.Kamas = 1_000;
            player.State.CharacterLevel = Bankers.MinimumLevel;
            player.EnterWorld();
            Assert.True(SessionRegistry.Register(player));
            try
            {
                using (SessionContext.Push(player))
                {
                    long first = Give(character, 17626, 1), second = Give(character, 289, 5);
                    Equipment.Add(player, first, 17626, 1, Equipment.Bag, null);
                    Equipment.Add(player, second, 289, 5, Equipment.Bag, null);
                    await BankHandler.OpenAsync(player);

                    // A selection: only the first.
                    Assert.True(await BankHandler.TransferAsync(player, new Game.ExchangeObjectTransferListFromInventoryRequest([checked((int)first)])));
                    Assert.Single(Bank.ItemsOf(new(account, 1)));

                    // Everything else in, then everything out.
                    Assert.True(await BankHandler.TransferAsync(player, new Game.ExchangeObjectTransferAllFromInventoryRequest()));
                    Assert.Equal(2, Bank.ItemsOf(new(account, 1)).Count);
                    Assert.DoesNotContain(Equipment.All(player), i => i.Position == Equipment.Bag && (i.Template == 17626 || i.Template == 289));

                    Assert.True(await BankHandler.TransferAsync(player, new Game.ExchangeObjectTransferAllToInventoryRequest()));
                    Assert.Empty(Bank.ItemsOf(new(account, 1)));
                    Assert.Contains(Equipment.All(player), i => i.Template == 289 && i.Quantity == 5);

                    // What the bank already has: a second stack of 289 joins it, 17626 stays.
                    Assert.True(await BankHandler.MoveAsync(player, 2, Equipment.All(player).First(i => i.Template == 289).Uid));
                    Assert.True(await BankHandler.TransferAsync(player, new Game.ExchangeObjectTransferExistingFromInventoryRequest()));
                    Assert.Equal(5, Bank.ItemsOf(new(account, 1)).Where(i => i.Gid == 289).Sum(i => i.Quantity));
                    Assert.Contains(Equipment.All(player), i => i.Template == 17626 && i.Position == Equipment.Bag);

                    await BankHandler.CloseAsync(player);
                    Assert.False(await BankHandler.TransferAsync(player, new Game.ExchangeObjectTransferAllFromInventoryRequest()));
                }
            }
            finally
            {
                SessionRegistry.Unregister(player);
                Forget(new[] { account }, new[] { character });
            }
        }

        [Fact]
        public async Task Bulk_storage_bank_refreshes_only_the_accounts_open_windows_and_expires_on_leaving()
        {
            const long account = 8_800_000_039, character = 8_800_100_039, map = 217059328;
            Forget([account], [character]);
            await using var actor = await ClientPipe.OpenAsync(account, character, map);
            await using var viewer = await ClientPipe.OpenAsync(account, character + 1, map);
            await using var stranger = await ClientPipe.OpenAsync(account + 1, character + 2, map);
            try
            {
                actor.Session.State.CharacterLevel = Bankers.MinimumLevel;
                viewer.Session.State.BankMapId = stranger.Session.State.BankMapId = map;
                using var wrong = SessionContext.Push(stranger.Session);
                await BankHandler.OpenAsync(actor.Session);
                Assert.Equal(new Game.DialogLeaveEvent(Game.DialogType.DialogDialog), await actor.NextEvent<Game.DialogLeaveEvent>());
                Assert.Equal(Game.ExchangeType.Bank, (await actor.NextEvent<Game.ExchangeStartedWithStorageEvent>()).ExchangeType);
                await actor.NextEvent<Game.StorageInventoryContentEvent>();
                long uid = Give(character, 17626, 4);
                actor.Session.State.EquipmentItems[uid] = new() { Uid = uid, Template = 17626, Position = Equipment.Bag, Quantity = 4 };
                var entry = new GameEntryService(actor.Session, new GameEntryBackend());
                await actor.DispatchAsync(new Game.ExchangeObjectTransferAllFromInventoryRequest(), entry);
                var arrived = (await actor.NextEvent<Game.StorageObjectUpdateEvent>()).Object!.Item;
                Assert.Equal(4, arrived.Quantity);
                Assert.Equal(uid, (await actor.NextEvent<Game.ObjectDeletedEvent>()).ObjectUid);
                await actor.NextEvent<Game.InventoryWeightEvent>();
                var refresh = await viewer.NextEvent<Game.StorageInventoryContentEvent>();
                Assert.Equal(arrived.Uid, Assert.Single(refresh.Objects).Item.Uid);

                actor.Session.State.MapId = map + 1;
                actor.Session.State.MapId = map;
                await actor.DispatchAsync(new Game.ExchangeObjectTransferAllToInventoryRequest(), entry);
                Assert.Equal(arrived.Uid, Assert.Single(Bank.ItemsOf(new(account, 1))).Uid);
                Assert.Empty(actor.Session.State.EquipmentItems);
                await actor.Quiet();
                await stranger.Quiet();
            }
            finally { Forget([account], [character]); }
        }

    }

    /// <summary>
    /// The whole visit to the Bontarian banker, through the real handlers and a real socket, against
    /// the capture's frames 72 to 89: what the client said goes in as it was captured, and what the
    /// server answers has to come out as it was captured.
    /// </summary>
    /// <remarks>
    /// In the MapManager collection because it loads the world's NPCs, which other tests of that
    /// collection load too; two loads at once would read each other's half-filled tables.
    /// </remarks>
    [Collection("MapManager")]
    public class BankVisitTests
    {
        private static byte[] Hex(string hex) => Convert.FromHexString(hex);

        [Fact]
        public async Task A_visit_to_the_Bontarian_banker_is_the_capture_s_traffic()
        {
            const long bankMap = 217059328, account = 8_800_000_020, character = 8_800_100_020;

            Npcs.Initialize();
            Bankers.Initialize();
            Bank.Initialize();

            // The banker stands where the capture's jss has him: -20000, template 6394, cell 289.
            var banker = Npcs.Find(bankMap, -20000);
            Assert.NotNull(banker);
            Assert.Equal(6394, banker!.NpcId);
            Assert.Equal(289, banker.Cell);
            Assert.Equal(63535, Bankers.Of(6394)!.Consult);

            // 1,397 stacks, the capture's, so the fee is its 1,397; and the purse that is left with
            // 66,138,278 once that is paid, frame 82.
            Forget(account);
            using (var connection = new SqliteConnection(DatabaseManager.WorldConnectionString))
            {
                connection.Open();
                using var transaction = connection.BeginTransaction();
                for (int i = 0; i < 1397; i++)
                {
                    using var insert = connection.CreateCommand();
                    insert.Transaction = transaction;
                    insert.CommandText = "INSERT INTO BankItems (Uid, AccountId, ServerId, Gid, Quantity, Effects) VALUES ($u, $a, 1, 2675, 2, '');";
                    insert.Parameters.AddWithValue("$u", DatabaseManager.NextItemUid());
                    insert.Parameters.AddWithValue("$a", account);
                    insert.ExecuteNonQuery();
                }
                transaction.Commit();
            }

            var listener = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
            listener.Start();
            GameSession? player = null;
            try
            {
                using var client = new System.Net.Sockets.TcpClient();
                await client.ConnectAsync(System.Net.IPAddress.Loopback, ((System.Net.IPEndPoint)listener.LocalEndpoint).Port);
                using var server = await listener.AcceptTcpClientAsync();
                var toClient = server.GetStream();
                var fromServer = client.GetStream();

                player = new GameSession(toClient);
                player.BindAccount(account, 1);
                player.State.CharacterId = character;
                player.State.MapId = bankMap;
                player.State.Kamas = 66_138_278 + 1_397;
                player.State.CharacterLevel = 200;   // the capture's character; under 10 the banker refuses
                player.EnterWorld();
                Assert.True(SessionRegistry.Register(player));

                using (SessionContext.Push(player))
                {
                    // Frame 72, the click on the banker.
                    await NpcHandler.InteractAsync(player, new(3, bankMap, -20000));

                    Assert.Equal(Hex("2080a0c06728e0e3feffffffffffff01"), await Next(fromServer, Op.Ioc));                // 73
                    Assert.Equal(Hex("08c2f502120908aff0031a0308c401120408b0f0031a0431333937"), await Next(fromServer, Op.Ios)); // 74

                    // Frame 79, "Quiero consultar mi cofre."
                    await NpcHandler.ReplyAsync(player, new(63535));

                    Assert.Equal(Hex("0801"), await Next(fromServer, Op.Kld));                  // 80
                    Assert.Equal(Hex("1014220431333937"), await Next(fromServer, Op.Lqn));      // 81
                    Assert.Equal(Hex("08a6e1c41f"), await Next(fromServer, Op.Ivf));            // 82
                    Assert.Equal(Hex("08ffffffff071810"), await Next(fromServer, Op.Kci));      // 83

                    // 84: the 1,397 stacks, every one in the bag's position, and no f2 -- no kamas.
                    var content = ProtoMessage.Parse(await Next(fromServer, Op.Iwb)).Fields;
                    Assert.Equal(1397, content.Count(f => f.FieldNumber == 1));
                    Assert.DoesNotContain(content, f => f.FieldNumber == 2);

                    Assert.Equal(66_138_278, player.State.Kamas);
                    Assert.True(BankHandler.IsOpen);

                    // An item in, the way the guild chest of the same capture answers, frames 48-51:
                    // itd with a new uid, ium with the old one, the pods.
                    long uid = DatabaseManager.NextItemUid();
                    Assert.True(DatabaseManager.InsertCharacterItem(uid, character, 17626, 1, Equipment.Bag, null));
                    Equipment.Add(player, uid, 17626, 1, Equipment.Bag, null);

                    await BankHandler.MoveAsync(player, 1, uid);
                    var inBank = ProtoMessage.Parse(await Next(fromServer, Op.Itd)).Fields.Single();
                    long bankUid = ProtoMessage.Parse(ProtoMessage.Parse(inBank.BytesValue).Fields.Single(f => f.FieldNumber == 5).BytesValue)
                                               .Fields.Single(f => f.FieldNumber == 4).VarIntValue;
                    Assert.NotEqual(uid, bankUid);
                    Assert.Equal(ConnectionProtocol.BuildItemGone(uid), await Next(fromServer, Op.Ium));
                    await Next(fromServer, Op.Iun);

                    // And out again with the -1 of frame 61: iua, itc, the pods.
                    await BankHandler.MoveAsync(player, -1, bankUid);
                    await Next(fromServer, Op.Iua);
                    Assert.Equal(ConnectionProtocol.BuildItemGone(bankUid), await Next(fromServer, Op.Itc));
                    await Next(fromServer, Op.Iun);

                    // Kamas in: the purse, and the bank again with its total in f2.
                    await BankHandler.KamasAsync(player, 278);
                    Assert.Equal(ConnectionProtocol.BuildKamas(66_138_000), await Next(fromServer, Op.Ivf));
                    var again = ProtoMessage.Parse(await Next(fromServer, Op.Iwb)).Fields;
                    Assert.Equal(1397, again.Count(f => f.FieldNumber == 1));
                    Assert.Equal(278, again.Single(f => f.FieldNumber == 2).VarIntValue);

                    // Frames 88-89: the cross.
                    await BankHandler.CloseAsync(player);
                    Assert.Equal(Hex("180b"), await Next(fromServer, Op.Khd));
                    Assert.False(BankHandler.IsOpen);

                    foreach (var item in Equipment.All(player).ToList())
                        DatabaseManager.DestroyCharacterItem(character, item.Uid, 0);
                }
            }
            finally
            {
                listener.Stop();
                if (player != null) SessionRegistry.Unregister(player);
                Forget(account);
            }
        }

        /// <summary>The next frame from the server, which has to be that opcode; its payload.</summary>
        private static async Task<byte[]> Next(System.IO.Stream stream, string opcode)
        {
            var read = Jondo.Protocol.NetworkMessage.ReadFrameAsync(stream);
            var first = await Task.WhenAny(read, Task.Delay(TimeSpan.FromSeconds(10)));
            Assert.True(first == read, $"nothing arrived where {opcode} was expected");

            byte[] frame = await read;
            Assert.NotNull(frame);
            byte[]? payload = ConnectionProtocol.ReadPayload(frame, opcode);
            Assert.True(payload != null, $"{opcode} was expected and {NetworkEnvelope.GetMessageTypeUrl(frame)} came");
            return payload!;
        }

        private static void Forget(long account)
        {
            using var connection = new SqliteConnection(DatabaseManager.WorldConnectionString);
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = "DELETE FROM BankItems WHERE AccountId = $a; DELETE FROM BankAccounts WHERE AccountId = $a;";
            command.Parameters.AddWithValue("$a", account);
            command.ExecuteNonQuery();
        }
    }
}
