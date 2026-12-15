using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Xunit;

namespace Jondo.Unity.Tests.Economy;

[Collection("forgemagic")]
public sealed class TradeOfferEventsTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Quantity_changes_modify_the_existing_stack_on_both_sides(bool offerFromTarget)
    {
        var sourceCodec = new RecordingCodec();
        var targetCodec = new RecordingCodec();
        var source = Player(9_000_000_081, sourceCodec);
        var target = Player(9_000_000_082, targetCodec);
        var trade = new Trade { SourceId = source.CharacterId, TargetId = target.CharacterId, Accepted = true };
        source.State.Trade = target.State.Trade = trade;
        var owner = offerFromTarget ? target : source;
        var local = offerFromTarget ? targetCodec : sourceCodec;
        var remote = offerFromTarget ? sourceCodec : targetCodec;
        const long uid = 41;
        owner.State.EquipmentItems[uid] = new Equipment.Item
        {
            Uid = uid, Template = 6902, Quantity = 10, Position = Equipment.Bag
        };
        try
        {
            Assert.True(await TradeHandler.MoveAsync(owner, 2, uid));
            AssertAdded(local, false, 2);
            AssertAdded(remote, true, 2);
            Clear();

            Assert.True(await TradeHandler.MoveAsync(owner, 3, uid));
            AssertModified(local, false, 5);
            AssertModified(remote, true, 5);
            Assert.Equal((uid, 5), Assert.Single(trade.OfferOf(owner.CharacterId)));
            Clear();

            Assert.True(await TradeHandler.MoveAsync(owner, -1, uid));
            AssertModified(local, false, 4);
            AssertModified(remote, true, 4);
            Clear();

            Assert.True(await TradeHandler.MoveAsync(owner, 100, uid));
            AssertModified(local, false, 10);
            AssertModified(remote, true, 10);
            Clear();

            // Clamping to the already offered quantity must not emit another event.
            Assert.True(await TradeHandler.MoveAsync(owner, 1, uid));
            Assert.Empty(local.Frames);
            Assert.Empty(remote.Frames);

            Assert.True(await TradeHandler.MoveAsync(owner, -10, uid));
            Assert.Equal(new ExchangeObjectRemovedEvent((int)uid, false), Assert.Single(local.Frames).Content);
            Assert.Equal(new ExchangeObjectRemovedEvent((int)uid, true), Assert.Single(remote.Frames).Content);
            Assert.Empty(trade.OfferOf(owner.CharacterId));
            Assert.Equal(10, owner.State.EquipmentItems[uid].Quantity);
            Clear();

            Assert.True(await TradeHandler.MoveAsync(owner, 1, uid));
            AssertAdded(local, false, 1);
            AssertAdded(remote, true, 1);
        }
        finally
        {
            source.State.Trade = target.State.Trade = null;
            SessionRegistry.Unregister(source);
            SessionRegistry.Unregister(target);
            trade.Gate.Dispose();
        }

        void Clear() { local.Frames.Clear(); remote.Frames.Clear(); }
        void AssertAdded(RecordingCodec codec, bool isRemote, int quantity)
        {
            var message = Assert.IsType<ExchangeObjectsAddedEvent>(Assert.Single(codec.Frames).Content);
            Assert.Equal(isRemote, message.Remote);
            AssertStack(Assert.Single(message.Objects), quantity);
        }
        void AssertModified(RecordingCodec codec, bool isRemote, int quantity)
        {
            var message = Assert.IsType<ExchangeObjectsModifiedEvent>(Assert.Single(codec.Frames).Content);
            Assert.Equal(isRemote, message.Remote);
            AssertStack(Assert.Single(message.Objects), quantity);
        }
        void AssertStack(ObjectItemInventory stack, int quantity)
        {
            Assert.Equal((int)uid, stack.Item.Uid);
            Assert.Equal(6902, stack.Item.Gid);
            Assert.Equal(quantity, stack.Item.Quantity);
        }
    }

    private static GameSession Player(long id, RecordingCodec codec)
    {
        var session = new GameSession(codec, _ => Task.CompletedTask);
        session.BindAccount(id, 1);
        session.State.CharacterId = id;
        Assert.True(SessionRegistry.Register(session));
        return session;
    }

    private sealed class RecordingCodec : IGameCodec
    {
        internal readonly List<GameFrame> Frames = [];
        public byte[] Encode(GameFrame frame) { Frames.Add(frame); return []; }
        public GameFrame Decode(ReadOnlySpan<byte> packet) => throw new NotSupportedException();
    }
}
