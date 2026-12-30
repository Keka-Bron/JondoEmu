using System;
using System.Linq;
using System.Threading.Tasks;
using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.World.Quests;
using Xunit;

namespace Jondo.Unity.Tests.Economy
{
    /// <summary>
    /// Equipping one of a stack: a pair of Gelano in the bag, one put on a finger. The whole stack
    /// went into the slot, both rings at once.
    /// </summary>
    [Collection("forgemagic")]
    public class EquipOneOfAStackTests
    {
        // A map no other test stands on: what is told to a whole map would cross between classes run in parallel.
        private const long OwnMap = 191104008;
        private const int Gelano = 2469, OfNoSet = 732, Ring = 2, OtherRing = 4;
        private const long Character = 8_940_100_011, Account = 8_940_000_011;

        [Theory]
        [InlineData(false, 9690, 50)]
        [InlineData(true, 9690, 50)]
        [InlineData(true, 32522, 50)]
        [InlineData(true, 9690, 100)]
        [InlineData(false, OfNoSet, 50)]
        public async Task Returning_to_the_bag_joins_only_a_stackable_item_with_identical_effects(bool replacing, int template, int sparePower)
        {
            RecyclingTests.ClearBag(Character);
            try
            {
                await using var pipe = await ClientPipe.OpenAsync(Account, Character, OwnMap);
                using var context = SessionContext.Push(pipe.Session);
                pipe.Session.State.CharacterLevel = 200;
                Equipment.LoadFrom(pipe.Session);
                var previous = Equipment.Create(pipe.Session, template, 1, new[] { new Equipment.ItemEffect(111, 50, 0, 0) })!;
                var spare = Equipment.Create(pipe.Session, template, 4, new[] { new Equipment.ItemEffect(111, sparePower, 0, 0) })!;
                int slot = template == OfNoSet ? Ring : RideCapture.ConsumableSlot;
                Equipment.Move(pipe.Session, previous.Uid, slot);
                DatabaseManager.SaveItemPosition(previous.Uid, slot, Character);
                Equipment.RememberWorn(pipe.Session, previous.Uid, slot, previous.Effects);
                var next = replacing ? Equipment.Create(pipe.Session, 32521, 1, Array.Empty<Equipment.ItemEffect>())! : null;

                Assert.True(await EquipmentHandler.MoveItemAsync(pipe.Session, next?.Uid ?? previous.Uid,
                    replacing ? slot : Equipment.Bag, sheet: false));

                bool merged = template != OfNoSet && sparePower == 50;
                Assert.Equal(merged ? 5 : 4, spare.Quantity);
                Assert.Equal(5, Equipment.HowMany(pipe.Session, template));
                if (merged)
                {
                    Assert.Null(Equipment.ByUid(pipe.Session, previous.Uid));
                    Assert.Null(pipe.Session.State.GetInventoryItem(previous.Uid));
                    Assert.Equal(5, pipe.Session.State.GetInventoryItem(spare.Uid)!.Quantity);
                    Assert.Equal(new ObjectDeletedEvent(checked((int)previous.Uid)), await pipe.NextEvent<ObjectDeletedEvent>());
                    Assert.Equal(new ObjectUidWithQuantity(checked((int)spare.Uid), 5),
                        (await pipe.NextEvent<ObjectQuantityEvent>()).Object);
                }
                else
                {
                    Assert.Equal(Equipment.Bag, previous.Position);
                    Assert.Equal(new ObjectMovementEvent(checked((int)previous.Uid), Equipment.Bag),
                        await pipe.NextEvent<ObjectMovementEvent>());
                }
                if (next != null)
                    Assert.Equal(new ObjectMovementEvent(checked((int)next.Uid), slot), await pipe.NextEvent<ObjectMovementEvent>());

                var stored = DatabaseManager.LoadInventory(Character);
                Assert.Equal(merged ? 5 : 4, Assert.Single(stored, i => i.Uid == spare.Uid).Quantity);
                Assert.Equal(!merged, stored.Any(i => i.Uid == previous.Uid));
                Equipment.LoadFrom(pipe.Session);
                Assert.Equal(5, Equipment.HowMany(pipe.Session, template));
                Assert.Equal(merged ? 1 : 2, Equipment.All(pipe.Session).Count(i => i.Template == template));
                Assert.Equal(sparePower, Assert.Single(Equipment.ByUid(pipe.Session, spare.Uid)!.Effects).Value);
            }
            finally
            {
                RecyclingTests.ClearBag(Character);
            }
        }

        [Theory]
        [InlineData(0)]
        [InlineData(4)]
        public async Task Replacing_with_an_identical_consumable_does_not_merge_into_the_item_being_equipped(int spareCount)
        {
            RecyclingTests.ClearBag(Character);
            try
            {
                await using var pipe = await ClientPipe.OpenAsync(Account, Character, OwnMap);
                using var context = SessionContext.Push(pipe.Session);
                pipe.Session.State.CharacterLevel = 200;
                Equipment.LoadFrom(pipe.Session);
                var previous = Equipment.Create(pipe.Session, 32521, 1, Array.Empty<Equipment.ItemEffect>())!;
                var next = Equipment.Create(pipe.Session, 32521, 1, Array.Empty<Equipment.ItemEffect>())!;
                var spare = spareCount > 0 ? Equipment.Create(pipe.Session, 32521, spareCount, Array.Empty<Equipment.ItemEffect>()) : null;
                Equipment.Move(pipe.Session, previous.Uid, RideCapture.ConsumableSlot);
                DatabaseManager.SaveItemPosition(previous.Uid, RideCapture.ConsumableSlot, Character);

                Assert.True(await EquipmentHandler.MoveItemAsync(pipe.Session, next.Uid, RideCapture.ConsumableSlot, sheet: false));

                var worn = Assert.Single(Equipment.All(pipe.Session), i => i.Position == RideCapture.ConsumableSlot);
                Assert.Equal((next.Uid, 1), (worn.Uid, worn.Quantity));
                var bag = Assert.Single(Equipment.All(pipe.Session), i => i.Position == Equipment.Bag);
                Assert.Equal(spare?.Uid ?? previous.Uid, bag.Uid);
                Assert.Equal(spareCount + 1, bag.Quantity);
                var stored = DatabaseManager.LoadInventory(Character);
                Assert.Equal(1, Assert.Single(stored, i => i.Uid == next.Uid).Quantity);
                Assert.Equal(spareCount + 1, Assert.Single(stored, i => i.Position == Equipment.Bag).Quantity);
            }
            finally
            {
                RecyclingTests.ClearBag(Character);
            }
        }

        [Fact]
        public async Task Loading_duplicate_consumables_joins_the_existing_bag_stack()
        {
            RecyclingTests.ClearBag(Character);
            try
            {
                await using var pipe = await ClientPipe.OpenAsync(Account, Character, OwnMap);
                using var context = SessionContext.Push(pipe.Session);
                Equipment.LoadFrom(pipe.Session);
                var first = Equipment.Create(pipe.Session, 9690, 1, Array.Empty<Equipment.ItemEffect>())!;
                var second = Equipment.Create(pipe.Session, 9690, 1, Array.Empty<Equipment.ItemEffect>())!;
                var spare = Equipment.Create(pipe.Session, 9690, 4, Array.Empty<Equipment.ItemEffect>())!;
                DatabaseManager.SaveItemPosition(first.Uid, RideCapture.ConsumableSlot, Character);
                DatabaseManager.SaveItemPosition(second.Uid, RideCapture.ConsumableSlot, Character);

                Equipment.LoadFrom(pipe.Session);

                Assert.Single(Equipment.All(pipe.Session), i => i.Position == RideCapture.ConsumableSlot);
                Assert.Equal((spare.Uid, 5), (Assert.Single(Equipment.All(pipe.Session), i => i.Position == Equipment.Bag).Uid,
                    Equipment.ByUid(pipe.Session, spare.Uid)!.Quantity));
                var stored = DatabaseManager.LoadInventory(Character);
                Assert.Equal(2, stored.Count);
                Assert.Equal(5, Assert.Single(stored, i => i.Uid == spare.Uid).Quantity);
                Equipment.LoadFrom(pipe.Session);
                Assert.Equal(6, Equipment.HowMany(pipe.Session, 9690));
                Assert.Equal(2, Equipment.All(pipe.Session).Count());
            }
            finally
            {
                RecyclingTests.ClearBag(Character);
            }
        }

        [Fact]
        public async Task A_failed_merge_keeps_the_destination_stack_and_caches_unchanged()
        {
            RecyclingTests.ClearBag(Character);
            try
            {
                await using var pipe = await ClientPipe.OpenAsync(Account, Character, OwnMap);
                using var context = SessionContext.Push(pipe.Session);
                Equipment.LoadFrom(pipe.Session);
                var previous = Equipment.Create(pipe.Session, 9690, 1, Array.Empty<Equipment.ItemEffect>())!;
                var spare = Equipment.Create(pipe.Session, 9690, 4, Array.Empty<Equipment.ItemEffect>())!;
                Equipment.Move(pipe.Session, previous.Uid, RideCapture.ConsumableSlot);
                DatabaseManager.SaveItemPosition(previous.Uid, RideCapture.ConsumableSlot, Character);
                Assert.True(DatabaseManager.DestroyCharacterItem(Character, previous.Uid, 1));

                Assert.Throws<InvalidOperationException>(() => Equipment.MergeIntoBag(pipe.Session, previous));

                Assert.Equal(4, spare.Quantity);
                Assert.Equal(4, pipe.Session.State.GetInventoryItem(spare.Uid)!.Quantity);
                Assert.Same(previous, Equipment.ByUid(pipe.Session, previous.Uid));
                Assert.Equal(RideCapture.ConsumableSlot, previous.Position);
                Assert.Equal(4, Assert.Single(DatabaseManager.LoadInventory(Character)).Quantity);
            }
            finally
            {
                RecyclingTests.ClearBag(Character);
            }
        }

        [Theory]
        [InlineData(9690, 9718, 1)]
        [InlineData(9718, 9690, 1)]
        [InlineData(9690, 9718, 3)]
        [InlineData(9718, 9690, 3)]
        [InlineData(32521, 9690, 1)]
        [InlineData(9690, 32521, 1)]
        public async Task Replacing_a_consumable_returns_the_previous_item_to_the_bag(int previousTemplate, int nextTemplate, int quantity)
        {
            long character = DatabaseManager.CreateCharacter(Account, 1, "Consumable-Test", 5, 0, 1,
                new long[] { -1, -1, -1, -1, -1 }, OwnMap, 300, 0, 0, Array.Empty<(int, int)>());
            Assert.True(character > 0);
            try
            {
                await using var pipe = await ClientPipe.OpenAsync(Account, character, OwnMap);
                using (SessionContext.Push(pipe.Session))
                {
                    pipe.Session.State.CharacterLevel = 200;
                    Assert.True(LearnedSpells.Learn(character, SoulCapture.Spell));
                    var quests = new QuestLog(new QuestCatalogue(), () => 200, () => pipe.Session.MapId);
                    quests.Restore(439, 0, null, finished: false);
                    pipe.Session.State.Quests = quests;
                    Equipment.LoadFrom(pipe.Session);
                    var previous = Equipment.Create(pipe.Session, previousTemplate, 1, Array.Empty<Equipment.ItemEffect>())!;
                    var next = Equipment.Create(pipe.Session, nextTemplate, quantity, Array.Empty<Equipment.ItemEffect>())!;
                    Equipment.Move(pipe.Session, previous.Uid, RideCapture.ConsumableSlot);
                    DatabaseManager.SaveItemPosition(previous.Uid, RideCapture.ConsumableSlot, character);

                    Assert.True(await EquipmentHandler.MoveItemAsync(pipe.Session, next.Uid, RideCapture.ConsumableSlot, sheet: false));

                    var equipped = Assert.Single(Equipment.All(pipe.Session).Where(i => i.Position == RideCapture.ConsumableSlot));
                    Assert.Equal((nextTemplate, 1), (equipped.Template, equipped.Quantity));
                    Assert.Equal(Equipment.Bag, previous.Position);
                    Assert.Equal(1, Equipment.HowMany(pipe.Session, previousTemplate));
                    Assert.Equal(quantity, Equipment.HowMany(pipe.Session, nextTemplate));
                    if (quantity > 1)
                    {
                        Assert.Equal((Equipment.Bag, quantity - 1), (next.Position, next.Quantity));
                        Assert.Equal(new ObjectUidWithQuantity(checked((int)next.Uid), quantity - 1),
                            (await pipe.NextEvent<ObjectQuantityEvent>()).Object);
                        await pipe.NextEvent<ObjectAddedEvent>();
                    }
                    Assert.Equal(new ObjectMovementEvent(checked((int)previous.Uid), Equipment.Bag),
                        await pipe.NextEvent<ObjectMovementEvent>());
                    Assert.Equal(new ObjectMovementEvent(checked((int)equipped.Uid), RideCapture.ConsumableSlot),
                        await pipe.NextEvent<ObjectMovementEvent>());

                    Equipment.LoadFrom(pipe.Session);
                    Assert.Equal(Equipment.Bag, Equipment.ByUid(pipe.Session, previous.Uid)!.Position);
                    Assert.Equal(equipped.Uid, Assert.Single(Equipment.All(pipe.Session).Where(i => i.Position == RideCapture.ConsumableSlot)).Uid);
                    Assert.Equal(quantity, Equipment.HowMany(pipe.Session, nextTemplate));
                }
            }
            finally
            {
                DatabaseManager.DeleteCharacter(character, Account);
            }
        }

        [Fact]
        public async Task Loading_duplicate_consumables_recovers_the_hidden_item_in_the_bag()
        {
            RecyclingTests.ClearBag(Character);
            try
            {
                await using var pipe = await ClientPipe.OpenAsync(Account, Character, OwnMap);
                using (SessionContext.Push(pipe.Session))
                {
                    Equipment.LoadFrom(pipe.Session);
                    var first = Equipment.Create(pipe.Session, 9690, 1, Array.Empty<Equipment.ItemEffect>())!;
                    var second = Equipment.Create(pipe.Session, 9718, 1, Array.Empty<Equipment.ItemEffect>())!;
                    DatabaseManager.SaveItemPosition(first.Uid, RideCapture.ConsumableSlot, Character);
                    DatabaseManager.SaveItemPosition(second.Uid, RideCapture.ConsumableSlot, Character);

                    Equipment.LoadFrom(pipe.Session);
                    Assert.Single(Equipment.All(pipe.Session).Where(i => i.Position == RideCapture.ConsumableSlot));
                    long recovered = Assert.Single(Equipment.All(pipe.Session).Where(i => i.Position == Equipment.Bag)).Uid;
                    Equipment.LoadFrom(pipe.Session);
                    Assert.Equal(Equipment.Bag, Equipment.ByUid(pipe.Session, recovered)!.Position);
                    Assert.Equal(1, Equipment.HowMany(pipe.Session, 9690));
                    Assert.Equal(1, Equipment.HowMany(pipe.Session, 9718));
                }
            }
            finally
            {
                RecyclingTests.ClearBag(Character);
            }
        }

        [Fact]
        public async Task Refusal_uses_the_owners_inventory_and_sends_the_correction_to_the_owner()
        {
            await using var owner = await ClientPipe.OpenAsync(Account, Character, OwnMap);
            await using var other = await ClientPipe.OpenAsync(Account + 1, Character + 1, OwnMap);
            const int uid = 1234, hatSlot = 6;
            using (SessionContext.Push(owner.Session))
                Equipment.Add(owner.Session, uid, OfNoSet, 1, Equipment.Bag, null);
            using (SessionContext.Push(other.Session))
            {
                Equipment.Add(other.Session, uid, OfNoSet, 1, Ring, null);
                Assert.False(await EquipmentHandler.MoveItemAsync(owner.Session, uid, hatSlot));
                Assert.Equal(new ObjectMovementEvent(uid, Equipment.Bag), await owner.NextEvent<ObjectMovementEvent>());
                Assert.Same(other.Session, SessionContext.Current);
                Assert.Equal(Ring, Equipment.ByUid(other.Session, uid)!.Position);
                Assert.Equal(Equipment.Bag, owner.Session.State.EquipmentItems[uid].Position);
            }
        }

        [Fact]
        public async Task One_goes_on_and_the_other_stays_in_the_bag()
        {
            RecyclingTests.ClearBag(Character);
            try
            {
                await using var pipe = await ClientPipe.OpenAsync(Account, Character, OwnMap, "Bague");
                using (SessionContext.Push(pipe.Session))
                {
                    pipe.Session.State.CharacterLevel = 200;
                    Equipment.LoadFrom(pipe.Session);
                    var pair = Equipment.Create(pipe.Session, Gelano, 2, Array.Empty<Equipment.ItemEffect>())!;

                    Assert.True(await EquipmentHandler.MoveItemAsync(pipe.Session, pair.Uid, Ring, sheet: false));

                    var worn = Equipment.InSlot(pipe.Session, Ring)!;
                    Assert.NotEqual(pair.Uid, worn.Uid);
                    Assert.Equal((Gelano, 1), (worn.Template, worn.Quantity));
                    Assert.Equal((Equipment.Bag, 1), (pair.Position, pair.Quantity));
                    Assert.Equal(2, Equipment.HowMany(pipe.Session, Gelano));

                    // The stack's new count, the new ring in the bag, then the ring onto the finger.
                    Assert.Equal(new ObjectUidWithQuantity(checked((int)pair.Uid), 1), (await pipe.NextEvent<ObjectQuantityEvent>()).Object);
                    await pipe.NextEvent<ObjectAddedEvent>();
                    Assert.Equal(new ObjectMovementEvent(checked((int)worn.Uid), Ring), await pipe.NextEvent<ObjectMovementEvent>());

                    // A set's piece is worn once: the other Gelano does not go on the other finger,
                    // and the client is told it stays in the bag.
                    if (ItemSets.SetsOf(Gelano).Count == 0) return;   // no set data
                    Assert.False(await EquipmentHandler.MoveItemAsync(pipe.Session, pair.Uid, OtherRing, sheet: false));
                    Assert.Null(Equipment.InSlot(pipe.Session, OtherRing));
                    Assert.Equal(Equipment.Bag, pair.Position);

                    // But moved from one finger to the other, it is the same ring.
                    Assert.True(await EquipmentHandler.MoveItemAsync(pipe.Session, worn.Uid, OtherRing, sheet: false));
                    Assert.Equal(worn.Uid, Equipment.InSlot(pipe.Session, OtherRing)!.Uid);
                }
            }
            finally
            {
                RecyclingTests.ClearBag(Character);
            }
        }

        /// <summary>A ring of no set (732) can be worn on both fingers.</summary>
        [Fact]
        public async Task A_ring_of_no_set_goes_on_both_fingers()
        {
            RecyclingTests.ClearBag(Character);
            try
            {
                await using var pipe = await ClientPipe.OpenAsync(Account, Character, OwnMap, "Bague");
                using (SessionContext.Push(pipe.Session))
                {
                    pipe.Session.State.CharacterLevel = 200;
                    Equipment.LoadFrom(pipe.Session);
                    Assert.Empty(ItemSets.SetsOf(OfNoSet));
                    var pair = Equipment.Create(pipe.Session, OfNoSet, 2, Array.Empty<Equipment.ItemEffect>())!;

                    Assert.True(await EquipmentHandler.MoveItemAsync(pipe.Session, pair.Uid, Ring, sheet: false));
                    Assert.True(await EquipmentHandler.MoveItemAsync(pipe.Session, pair.Uid, OtherRing, sheet: false));
                    Assert.Equal(OfNoSet, Equipment.InSlot(pipe.Session, Ring)!.Template);
                    Assert.Equal(pair.Uid, Equipment.InSlot(pipe.Session, OtherRing)!.Uid);
                }
            }
            finally
            {
                RecyclingTests.ClearBag(Character);
            }
        }
    }
}
