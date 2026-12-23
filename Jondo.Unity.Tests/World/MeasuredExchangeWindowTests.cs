using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Tests.Economy;
using Xunit;

namespace Jondo.Unity.Tests.World
{
    /// <summary>
    /// «Trocar» (action 2) opened the exchange window on the official server (jyp, and nothing else),
    /// packet captures 2026-11-21 to 11-24. What each one trades was not measured.
    /// </summary>
    public sealed class MeasuredExchangeWindowTests
    {
        [Theory]
        [InlineData(1080)]
        [InlineData(94)]
        [InlineData(7913)]
        [InlineData(53)]
        [InlineData(2142)]
        [InlineData(91)]
        [InlineData(90)]
        [InlineData(99)]
        [InlineData(59)]
        public void Trocar_opens_the_exchange_window(int npc)
        {
            Assert.True(NpcBarterHandler.Barters(npc));
        }

        [Fact]
        public void Trocar_is_action_2()
        {
            Assert.Equal(2, Npcs.Exchange);
        }

        [Fact]
        public async Task Barter_uses_the_requesting_players_bag_and_revalidates_it_on_ready()
        {
            const int uid = 81745;
            await using var player = await ClientPipe.OpenAsync(8_810_101_001, 8_810_101_001, 1);
            var other = GameSession.SinSocket();
            other.State.Barter = new() { NpcId = 836 };
            using var context = SessionContext.Push(other);
            var state = player.Session.State;
            state.Barter = new() { NpcId = 836 };
            state.EquipmentItems[uid] = new() { Uid = uid, Template = 8145, Position = Equipment.Bag, Quantity = 2 };

            Assert.True(await NpcBarterHandler.MoveAsync(player.Session, 2, uid));
            var laid = await player.NextEvent<ExchangeObjectsAddedEvent>();
            Assert.False(laid.Remote);
            Assert.Equal(uid, Assert.Single(laid.Objects).Item.Uid);
            var offer = await player.NextEvent<ExchangeObjectsAddedEvent>();
            Assert.True(offer.Remote);
            Assert.Equal(8525, Assert.Single(offer.Objects).Item.Gid);

            state.EquipmentItems.Remove(uid);
            Assert.True(await NpcBarterHandler.ReadyAsync(player.Session, true));
            Assert.Equal(new ExchangeLeaveEvent(false, DialogType.DialogExchange), await player.NextEvent<ExchangeLeaveEvent>());
            Assert.Null(state.Barter);
            Assert.Empty(other.State.Barter.Laid);
            Assert.Same(other, SessionContext.Actual);
        }

        [Fact]
        public async Task A_stack_already_on_the_table_changes_its_count_instead_of_being_added_again()
        {
            const int uid = 81746;
            await using var player = await ClientPipe.OpenAsync(8_810_101_002, 8_810_101_002, 1);
            var state = player.Session.State;
            state.Barter = new() { NpcId = 836 };
            state.EquipmentItems[uid] = new() { Uid = uid, Template = 1, Position = Equipment.Bag, Quantity = 3 };

            Assert.True(await NpcBarterHandler.MoveAsync(player.Session, 1, uid));
            Assert.Equal(1, Assert.Single((await player.NextEvent<ExchangeObjectsAddedEvent>()).Objects).Item.Quantity);

            Assert.True(await NpcBarterHandler.MoveAsync(player.Session, 1, uid));
            var changed = await player.NextEvent<ExchangeObjectsModifiedEvent>();
            Assert.False(changed.Remote);
            var row = Assert.Single(changed.Objects).Item;
            Assert.Equal((uid, 2), (row.Uid, row.Quantity));
        }
    }
}
