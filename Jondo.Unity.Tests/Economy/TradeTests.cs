using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Jondo.Unity.Protocol;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Network;
using Xunit;
using Game = Jondo.Unity.Protocol.Game;
using Effect = Jondo.Unity.Server.Managers.Equipment.ItemEffect;

namespace Jondo.Unity.Tests.Economy
{
    /// <summary>
    /// A trade between two players, against the two captures of Intercambio/: the one asking
    /// (300000000001) and the one asked (290000000003).
    /// </summary>
    [Collection("forgemagic")]
    public class TradeTests
    {
        private static byte[] Hex(string hex) => Convert.FromHexString(hex);
        private const long Asker = 300000000001, Asked = 290000000003;

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task Trade_invitation_reaches_both_players_before_the_window(bool companion)
        {
            // Isolate both sockets from movement broadcasts by parallel world tests.
            const long tradeMap = 9_970_000_001;
            await using var a = await ClientPipe.OpenAsync(Asker, Asker, tradeMap);
            await using var b = await ClientPipe.OpenAsync(Asked, Asked, tradeMap);
            var unregister = companion ? Server.Mods.ServerModHooks.Register<ServerMods.ITradeRoutingPolicy>(new AutoAccept(b.Session)) : null;
            try
            {
                await a.DispatchAsync(new Game.ExchangePlayerRequest(Asked), new(a.Session, new GameEntryBackend()), -7);
                var notice = new Game.ExchangePlayerRequestedEvent(Asker, Asked, Game.ExchangeType.PlayerTrade);
                Assert.Equal(notice, await a.NextEvent<Game.ExchangePlayerRequestedEvent>());
                Assert.Equal(notice, await b.NextEvent<Game.ExchangePlayerRequestedEvent>());
                Assert.Equal(companion, a.Session.State.Trade!.Accepted);
                if (!companion) await b.DispatchAsync(new Game.ExchangeAcceptRequest(), new(b.Session, new GameEntryBackend()));
                var window = await a.NextEvent<Game.ExchangeStartedWithPodsEvent>();
                Assert.Equal((Asker, Asked, Game.ExchangeType.PlayerTrade), (window.SourceId, window.TargetId, window.ExchangeType));
                if (companion) await b.Quiet();
                else Assert.Equal(window, await b.NextEvent<Game.ExchangeStartedWithPodsEvent>());
            }
            finally { unregister?.Invoke(); }
        }

        private sealed class AutoAccept(GameSession partner) : ServerMods.ITradeRoutingPolicy
        {
            public (long Target, ServerMods.ICharacterSession? AutoAcceptingSession) ResolveTradeTarget(long requester, long target)
                => (target, requester == Asker && target == partner.CharacterId ? partner : null);
        }

        [Fact]
        public void Laying_down_and_kamas_are_the_captures()
        {
            // The other one's stack of 6902, one of it: the f2 says it is not ours.
            Assert.Equal(Hex("0a0f083f2a0b08f635180120b5cac8fd011001"),
                         TradeProtocol.BuildLaid(6902, new List<Effect>(), 1, 531768629, remote: true));
            Assert.Equal(Hex("0a0f083f2a0b08f735180120b4cac8fd01"),
                         TradeProtocol.BuildLaid(6903, new List<Effect>(), 1, 531768628, remote: false));
            Assert.Equal(Hex("088827"), TradeProtocol.BuildKamas(5000, remote: false));
            Assert.Equal(Hex("0888271801"), TradeProtocol.BuildKamas(5000, remote: true));
            Assert.Equal(Hex("18012083a8e3aab808"), WorkshopProtocol.BuildReady(true, Asked));
        }

        [Fact]
        public void The_end_is_the_captures()
        {
            Assert.Equal(Hex("1a0810ef94e2fc011803"), TradeProtocol.BuildQuantity(530090607, 3));
            Assert.Equal(Hex("2081f092cbdd08"), WorkshopProtocol.BuildReady(false, Asker));
            Assert.Equal(Hex("088ac90118a48201"), TradeProtocol.BuildWeight(25738, 16676, remote: false));
            Assert.Equal(Hex("08a7af01100118d65e"), TradeProtocol.BuildWeight(22439, 12118, remote: true));
            Assert.Equal(Hex("0801180b"), TradeProtocol.BuildClosed(done: true));
            Assert.Equal(Hex("180b"), TradeProtocol.BuildClosed(done: false));
        }

        private static GameSession Player(long id, long kamas)
        {
            // The kamas are saved when they change hands, and a world.db fresh out of
            // datos/world.zip -- the CI's -- lacks the scroll columns the server adds at start.
            using (var connection = new Microsoft.Data.Sqlite.SqliteConnection(Jondo.Unity.Server.DatabaseManager.WorldConnectionString))
            {
                connection.Open();
                Jondo.Unity.Server.DatabaseManager.MoveScrollsOutOfTheBase(connection);
            }

            var session = GameSession.SinSocket();
            session.BindAccount(id, 1);
            session.State.CharacterId = id;
            session.State.MapId = 191105026;
            session.State.Kamas = kamas;
            session.EnterWorld();
            Assert.True(SessionRegistry.Register(session));
            return session;
        }

        private static async Task As(GameSession session, Func<Task> action)
        {
            using (SessionContext.Push(session)) await action();
        }

        /// <summary>Asked, accepted, kamas on both sides, ready, and the kamas change hands.</summary>
        [Fact]
        public async Task A_trade_of_kamas_goes_through_when_both_are_ready()
        {
            var asker = Player(9_000_000_011, 10_000);
            var asked = Player(9_000_000_012, 3_000);
            try
            {
                await TradeHandler.RequestAsync(asker, asked.CharacterId);
                var trade = asker.State.Trade;
                Assert.NotNull(trade);
                Assert.Same(trade, asked.State.Trade);
                Assert.False(trade!.Accepted);

                // The asker cannot accept his own request; the asked can.
                await As(asker, TradeHandler.AcceptAsync);
                Assert.False(trade.Accepted);
                await As(asked, TradeHandler.AcceptAsync);
                Assert.True(trade.Accepted);

                await TradeHandler.KamasAsync(asker, 4_000);
                await TradeHandler.KamasAsync(asked, 99_999);
                Assert.Equal(4_000, trade.KamasOf(asker.CharacterId));
                Assert.Equal(3_000, trade.KamasOf(asked.CharacterId));   // no more than one has

                await TradeHandler.ReadyAsync(asker, true);
                Assert.Contains(asker.CharacterId, trade.Ready);

                // A change on the table takes the "ready" back.
                await TradeHandler.KamasAsync(asked, 2_000);
                Assert.Empty(trade.Ready);

                await TradeHandler.ReadyAsync(asker, true);
                await TradeHandler.ReadyAsync(asked, true);

                Assert.True(trade.Ended);
                Assert.Null(asker.State.Trade);
                Assert.Null(asked.State.Trade);
                Assert.Equal(10_000 - 4_000 + 2_000, asker.State.Kamas);
                Assert.Equal(3_000 - 2_000 + 4_000, asked.State.Kamas);
            }
            finally
            {
                SessionRegistry.Unregister(asker);
                SessionRegistry.Unregister(asked);
            }
        }

        /// <summary>Refusing ends it for both, and nothing moves.</summary>
        [Fact]
        public async Task Refusing_ends_it_for_both()
        {
            var asker = Player(9_000_000_013, 500);
            var asked = Player(9_000_000_014, 500);
            try
            {
                await TradeHandler.RequestAsync(asker, asked.CharacterId);
                var trade = asker.State.Trade!;
                Assert.True(await CloseAs(asked));
                Assert.True(trade.Ended);
                Assert.Null(asker.State.Trade);
                Assert.Null(asked.State.Trade);
                Assert.Equal(500, asker.State.Kamas);

                // Someone busy in a trade cannot be asked again.
                await TradeHandler.RequestAsync(asker, asked.CharacterId);
                var again = asker.State.Trade!;
                var third = Player(9_000_000_015, 0);
                try
                {
                    await TradeHandler.RequestAsync(third, asked.CharacterId);
                    Assert.Null(third.State.Trade);
                    Assert.Same(again, asked.State.Trade);
                }
                finally { SessionRegistry.Unregister(third); }
            }
            finally
            {
                SessionRegistry.Unregister(asker);
                SessionRegistry.Unregister(asked);
            }
        }

        /// <summary>
        /// A stack changes hands: gone from the giver's bag, into the receiver's under a new uid,
        /// and part of a stack leaves the rest behind.
        /// </summary>
        [Fact]
        public async Task Items_change_hands_under_a_new_uid()
        {
            var asker = Player(9_000_000_016, 0);
            var asked = Player(9_000_000_017, 0);
            const string forged = "[[118,7,0,0],[-1,950,0,0],[988,0,0,0,\"Test\"]]";
            long whole = Jondo.Unity.Server.DatabaseManager.NextItemUid();
            long stack = Jondo.Unity.Server.DatabaseManager.NextItemUid();
            try
            {
                using (SessionContext.Push(asker))
                {
                    Assert.True(Jondo.Unity.Server.DatabaseManager.InsertCharacterItem(whole, asker.CharacterId, 6902, 1, Jondo.Unity.Server.Managers.Equipment.Bag, forged));
                    Assert.True(Jondo.Unity.Server.DatabaseManager.InsertCharacterItem(stack, asker.CharacterId, 6903, 10, Jondo.Unity.Server.Managers.Equipment.Bag, null));
                    Jondo.Unity.Server.Managers.Equipment.Add(asker, whole, 6902, 1, Jondo.Unity.Server.Managers.Equipment.Bag, forged);
                    Jondo.Unity.Server.Managers.Equipment.Add(asker, stack, 6903, 10, Jondo.Unity.Server.Managers.Equipment.Bag, null);
                }

                await TradeHandler.RequestAsync(asker, asked.CharacterId);
                await As(asked, TradeHandler.AcceptAsync);
                await TradeHandler.MoveAsync(asker, 1, whole);
                await TradeHandler.MoveAsync(asker, 4, stack);

                await TradeHandler.ReadyAsync(asker, true);
                await TradeHandler.ReadyAsync(asked, true);

                using (SessionContext.Push(asker))
                {
                    Assert.Null(Jondo.Unity.Server.Managers.Equipment.ByUid(asker, whole));
                    Assert.Equal(6, Jondo.Unity.Server.Managers.Equipment.ByUid(asker, stack)!.Quantity);
                }
                using (SessionContext.Push(asked))
                {
                    var got = new List<Jondo.Unity.Server.Managers.Equipment.Item>(Jondo.Unity.Server.Managers.Equipment.All(asked));
                    Assert.Equal(2, got.Count);
                    var exchanged = Assert.Single(got, i => i.Template == 6902);
                    Assert.Equal(0d, Jondo.Unity.Server.Managers.Forgemagic.PoolOf(exchanged.Effects));
                    Assert.Equal("[[118,7,0,0],[988,0,0,0,\"Test\"]]",
                        Jondo.Unity.Server.Managers.HavenBagStore.FromInventory(asked.CharacterId, exchanged.Uid)!.Effects);
                    Assert.Contains(got, i => i.Template == 6902 && i.Quantity == 1 && i.Uid != whole);
                    Assert.Contains(got, i => i.Template == 6903 && i.Quantity == 4 && i.Uid != stack);
                    Assert.All(got, i => Assert.NotNull(Jondo.Unity.Server.Managers.HavenBagStore.FromInventory(asked.CharacterId, i.Uid)));
                }
                Assert.Null(Jondo.Unity.Server.Managers.HavenBagStore.FromInventory(asker.CharacterId, whole));
            }
            finally
            {
                foreach (var session in new[] { asker, asked })
                {
                    using (SessionContext.Push(session))
                        foreach (var item in new List<Jondo.Unity.Server.Managers.Equipment.Item>(Jondo.Unity.Server.Managers.Equipment.All(session)))
                            Jondo.Unity.Server.DatabaseManager.DestroyCharacterItem(session.CharacterId, item.Uid, 0);
                    SessionRegistry.Unregister(session);
                }
            }
        }

        /// <summary>
        /// The window's pods bars: the kbg carries what each side carries, as the captures' 16,677
        /// and 12,117 did, and so does the keq at the end. Both sent zero, and the bars stayed empty.
        /// </summary>
        [Fact]
        public async Task The_window_opens_and_closes_with_what_each_carries()
        {
            const int Purse = 8815;
            long weight = Jondo.Unity.Server.DatabaseManager.GetItemRealWeight(Purse);
            if (weight == 0) return;   // no item data

            var codec = new Jondo.Unity.Protocol.Game.Wire.GameCodec();
            GameSession Watched(long id, List<Game.GamePayload> seen)
            {
                var session = new GameSession(codec, bytes => { seen.Add(codec.Decode(bytes).Content); return Task.CompletedTask; });
                session.BindAccount(id, 1);
                session.State.CharacterId = id;
                session.State.MapId = 191105026;
                session.EnterWorld();
                Assert.True(SessionRegistry.Register(session));
                return session;
            }
            List<Game.GamePayload> source = [], target = [];
            var asker = Watched(9_000_000_018, source);
            var asked = Watched(9_000_000_019, target);
            asker.State.EquipmentItems[1] = new Jondo.Unity.Server.Managers.Equipment.Item { Uid = 1, Template = Purse, Quantity = 3 };
            try
            {
                await TradeHandler.RequestAsync(asker, asked.CharacterId);
                await As(asked, TradeHandler.AcceptAsync);

                var opened = Assert.Single(source.OfType<Game.ExchangeStartedWithPodsEvent>());
                Assert.Equal(3 * weight, opened.SourceCarried);
                Assert.Equal(0, opened.TargetCarried);
                asker.State.Kamas = 150;
                await TradeHandler.KamasAsync(asker, 100);
                Assert.Equal(new Game.ExchangeKamaModifiedEvent(100, false), source[^1]);
                Assert.Equal(new Game.ExchangeKamaModifiedEvent(100, true), target[^1]);

                await TradeHandler.ReadyAsync(asker, true);
                await TradeHandler.ReadyAsync(asked, true);

                foreach (var (seen, remote, balance) in new[] { (source, false, 50L), (target, true, 100L) })
                {
                    int purse = seen.FindIndex(e => e is Game.KamasUpdateEvent);
                    Assert.True(purse >= 0 && purse < seen.FindIndex(e => e is Game.ExchangePodsModifiedEvent));
                    Assert.Equal(new Game.KamasUpdateEvent(balance), seen[purse]);
                    Assert.Equal(new[] { new Game.ExchangePodsModifiedEvent(opened.SourceCarried, opened.SourceCapacity, remote),
                        new Game.ExchangePodsModifiedEvent(0, opened.TargetCapacity, !remote) }, seen.OfType<Game.ExchangePodsModifiedEvent>());
                    Assert.Equal(new Game.ExchangeLeaveEvent(true, Game.DialogType.DialogExchange), seen[^1]);
                }
            }
            finally
            {
                SessionRegistry.Unregister(asker);
                SessionRegistry.Unregister(asked);
            }
        }

        /// <summary>
        /// The inventory's transfer buttons lay on the table too: a selection (kdd), the stacks of a
        /// kind already laid (kgx), everything (kez), and everything back (kcg). They went to the
        /// bank alone, which was not open, and nothing moved.
        /// </summary>
        [Fact]
        public async Task The_transfer_buttons_lay_on_the_table()
        {
            var asker = Player(9_000_000_020, 0);
            var asked = Player(9_000_000_021, 0);
            var bag = Jondo.Unity.Server.Managers.Equipment.Bag;
            asker.State.EquipmentItems[11] = new Jondo.Unity.Server.Managers.Equipment.Item { Uid = 11, Template = 6902, Quantity = 4, Position = bag };
            asker.State.EquipmentItems[12] = new Jondo.Unity.Server.Managers.Equipment.Item { Uid = 12, Template = 6902, Quantity = 2, Position = bag };
            asker.State.EquipmentItems[13] = new Jondo.Unity.Server.Managers.Equipment.Item { Uid = 13, Template = 6903, Quantity = 7, Position = bag };
            try
            {
                // No trade open: not the trade's.
                Assert.False(await TradeHandler.TransferAsync(asker, new Game.ExchangeObjectTransferAllFromInventoryRequest()));

                await TradeHandler.RequestAsync(asker, asked.CharacterId);
                await As(asked, TradeHandler.AcceptAsync);
                var trade = asker.State.Trade!;
                var table = trade.OfferOf(asker.CharacterId);

                Assert.True(await TradeHandler.TransferAsync(asker, new Game.ExchangeObjectTransferListFromInventoryRequest([11, 13])));
                Assert.Equal(new[] { (11L, 4), (13L, 7) }, table);

                // Those of a kind already laid: the other 6902 joins, whole.
                Assert.True(await TradeHandler.TransferAsync(asker, new Game.ExchangeObjectTransferExistingFromInventoryRequest()));
                Assert.Contains((12L, 2), table);
                Assert.Equal(3, table.Count);

                // Everything: the 6903 goes whole.
                Assert.True(await TradeHandler.TransferAsync(asker, new Game.ExchangeObjectTransferAllFromInventoryRequest()));
                Assert.Contains((13L, 7), table);

                // Everything back.
                Assert.True(await TradeHandler.TransferAsync(asker, new Game.ExchangeObjectTransferAllToInventoryRequest()));
                Assert.Empty(table);
            }
            finally
            {
                SessionRegistry.Unregister(asker);
                SessionRegistry.Unregister(asked);
            }
        }

        private static async Task<bool> CloseAs(GameSession session)
        {
            using (SessionContext.Push(session)) return await TradeHandler.CloseAsync();
        }
    }
}
