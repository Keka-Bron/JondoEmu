using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Protocol.Game.Wire;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Xunit;

namespace Jondo.Unity.Tests.Sessions;

[Collection(Jondo.Unity.Tests.Quests.AlmanaxTests.AlmanaxClock)]
public class SlotLookFlowTests
{
    // A map no other test stands on: what is told to a whole map would cross between classes run in parallel.
    private const long Map = 191102984;

    private static GameSession Session(long accountId, long characterId, List<GamePayload> events)
    {
        var codec = new GameCodec();
        var session = new GameSession(codec, packet => { events.Add(codec.Decode(packet).Content); return Task.CompletedTask; });
        session.BindAccount(accountId, 1);
        session.State.CharacterId = characterId;
        session.State.MapId = Map;
        session.EnterWorld();
        return session;
    }

    private static int Place(GameSession owner, int template, int slot, params Equipment.ItemEffect[] effects)
    {
        using var scope = SessionContext.Push(owner);
        var item = Assert.IsType<Equipment.Item>(Equipment.Create(owner, template, 1, effects));
        Assert.True(DatabaseManager.SaveItemPosition(item.Uid, slot, owner.CharacterId));
        Assert.True(Equipment.Move(owner, item.Uid, slot));
        return checked((int)item.Uid);
    }

    [Fact]
    public async Task Movement_and_fight_removals_reach_only_the_owner_at_their_respective_times()
    {
        const long account = 8_900_000_043;
        long character = DatabaseManager.CreateCharacter(account, 1, "Slot-Look", 8, 0, 1,
            [-1, -1, -1, -1, -1], Map, 200, 0, 0, []);
        Assert.True(character > 0);

        List<GamePayload> own = [], seen = [];
        var owner = Session(account, character, own);
        var peer = Session(account + 1, 8_900_100_044, seen);
        try
        {
            Assert.True(SessionRegistry.Register(owner));
            Assert.True(SessionRegistry.Register(peer));
            int step = Place(owner, 732, SlotLooks.Follower, new Equipment.ItemEffect(SlotLooks.DisappearsOnMoving, 1, 0, 0));
            int fight = Place(owner, 732, SlotLooks.RoleplayBuffer);
            using var ambient = SessionContext.Push(peer);
            // Same UID in the ambient cache makes a wrong-owner removal observable.
            Equipment.Add(peer, step, 732, 1, Equipment.Bag, null);
            await SlotLookHandler.OnMovingAsync(owner);
            // The weight between the two: the client redraws its row of icons on it, not on the deletion.
            Assert.Collection(own, e => Assert.Equal(new ObjectDeletedEvent(step), e),
                e => Assert.IsType<InventoryWeightEvent>(e),
                e => Assert.IsType<GameRolePlayShowActorsEvent>(e));
            Assert.IsType<GameRolePlayShowActorsEvent>(Assert.Single(seen));
            Assert.False(owner.State.EquipmentItems.ContainsKey(step));
            Assert.NotNull(Equipment.ByUid(peer, step));

            own.Clear();
            seen.Clear();
            SlotLookHandler.TakeOffForFight(owner);
            Assert.False(owner.State.EquipmentItems.ContainsKey(fight));
            await SlotLookHandler.TellTakenOffAsync(peer);
            Assert.Empty(own);
            Assert.Empty(seen);
            await SlotLookHandler.TellTakenOffAsync(owner);
            await SlotLookHandler.TellTakenOffAsync(owner);
            Assert.Equal(new ObjectDeletedEvent(fight), Assert.Single(own));
            Assert.Empty(seen);
            Assert.Same(peer, SessionContext.Actual);
        }
        finally
        {
            SessionRegistry.Unregister(peer);
            SessionRegistry.Unregister(owner);
            DatabaseManager.DeleteCharacter(character, account);
        }
    }

    [Fact]
    public async Task Fight_countdown_updates_the_blessing_and_restores_the_expired_mutation_in_capture_order()
    {
        const long account = 8_900_000_045;
        long character = DatabaseManager.CreateCharacter(account, 1, "Slot-Fight", 8, 0, 1,
            [-1, -1, -1, -1, -1], Map, 200, 0, 0, []);
        Assert.True(character > 0);
        List<GamePayload> own = [], seen = [];
        var owner = Session(account, character, own);
        var peer = Session(account + 1, 8_900_100_046, seen);
        try
        {
            Assert.True(SessionRegistry.Register(owner));
            Assert.True(SessionRegistry.Register(peer));
            int blessing = Place(owner, 17545, 22, new Equipment.ItemEffect(AlterationCatalogue.FightsLeft, 665, 666, 666));
            int mutation = Place(owner, 15019, Mutations.Slot, new(Mutations.TransformsInto, 0, 3577, 1),
                new(AlterationCatalogue.FightsLeft, 1, 1, 1));

            using var ambient = SessionContext.Push(peer);
            await AlterationHandler.AfterFightAsync(owner, won: false);

            Assert.Collection(own,
                e => Assert.IsType<AlterationsEvent>(e),
                e =>
                {
                    var changed = Assert.IsType<ObjectModifiedEvent>(e).Object!;
                    Assert.Equal((22, blessing), (changed.Position, changed.Item.Uid));
                    Assert.Equal(new ObjectEffect(811, new ObjectEffectCaseValueDice(new(664, 666, 666))), Assert.Single(changed.Item.Effects));
                },
                e => Assert.Equal(new AlignmentRankUpdateEvent(17), e),
                e => Assert.Empty(Assert.IsType<SpellsEvent>(e).MutantSpells),
                e => Assert.IsType<ShortcutBarContentEvent>(e),
                e => Assert.Equal(new ObjectDeletedEvent(mutation), e),
                e => Assert.Equal(character, Assert.IsType<ContextRefreshEntityLookEvent>(e).EntityId),
                e => Assert.IsType<CharacterCharacteristicsEvent>(e),
                e => Assert.IsType<InventoryWeightEvent>(e),
                e =>
                {
                    var loss = Assert.IsType<TextInformationEvent>(e);
                    Assert.Equal((TextInformationType.TextInformationMessage, InfoMessages.ItemLost), (loss.MessageType, loss.MessageId));
                    Assert.Equal(new[] { "1", "15019" }, loss.Parameters);
                });
            Assert.Equal(character, Assert.IsType<ContextRefreshEntityLookEvent>(Assert.Single(seen)).EntityId);
            Assert.False(owner.State.EquipmentItems.ContainsKey(mutation));
            Assert.Same(peer, SessionContext.Actual);
        }
        finally
        {
            SessionRegistry.Unregister(peer);
            SessionRegistry.Unregister(owner);
            DatabaseManager.DeleteCharacter(character, account);
        }
    }
}
