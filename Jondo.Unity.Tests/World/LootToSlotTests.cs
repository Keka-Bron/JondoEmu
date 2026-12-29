using System;
using System.Linq;
using System.Threading.Tasks;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.Tests.Economy;
using Xunit;

namespace Jondo.Unity.Tests.World
{
    /// <summary>
    /// A curse a fight drops goes to its slot once the character is back on a map, not to the bag:
    /// Halouine's Zombie and the Malédiction du Ballotin stayed in the bag as items, doing nothing.
    /// </summary>
    [Collection("forgemagic")]
    public sealed class LootToSlotTests
    {
        private const long Account = 8_900_000_094;
        private const int BallotinCurse = 9491;

        [Fact]
        public async Task A_dropped_curse_goes_to_a_curse_slot_once_out_of_the_fight()
        {
            if (DatabaseManager.GetItemTemplateType(BallotinCurse) != BonusSlots.CurseType) return;   // no item data

            long character = DatabaseManager.CreateCharacter(Account, 1, "Maldito-Uno", 9, 0, 1,
                new long[] { -1, -1, -1, -1, -1 }, 191105026, 50, 0, 0, Array.Empty<(int, int)>());
            Assert.True(character > 0);
            try
            {
                await using var pipe = await ClientPipe.OpenAsync(Account, character, 191105026, "Maldito-Uno");
                using (SessionContext.Push(pipe.Session))
                {
                    var state = pipe.Session.State;
                    state.PendingSlotItems.Add(BallotinCurse);

                    // Still fighting: it waits.
                    state.IsInFight = true;
                    await BonusItemHandler.PlacePendingAsync(pipe.ToClient);
                    Assert.Single(state.PendingSlotItems);
                    Assert.DoesNotContain(Equipment.All(pipe.Session), i => i.Template == BallotinCurse);

                    // Back on the map: in a curse slot, not the bag.
                    state.IsInFight = false;
                    await BonusItemHandler.PlacePendingAsync(pipe.ToClient);
                    Assert.Empty(state.PendingSlotItems);
                    var curse = Assert.Single(Equipment.All(pipe.Session), i => i.Template == BallotinCurse);
                    Assert.Contains(curse.Position, BonusSlots.SlotsFor(BonusSlots.CurseType));
                }
            }
            finally
            {
                DatabaseManager.DeleteCharacter(character, Account);
            }
        }

        /// <summary>
        /// Al Howin's «Zombie»: 2 MP and 500 initiative fewer for five fights, won or lost, and the
        /// character as he was after them. It is what leaves a character with 1 MP.
        /// </summary>
        [Fact]
        public async Task Al_Howins_curse_takes_two_movement_points_for_five_fights()
        {
            const int Zombie = 18420;
            if (DatabaseManager.GetItemTemplateType(Zombie) != BonusSlots.CurseType) return;   // no item data

            long character = DatabaseManager.CreateCharacter(Account, 1, "Maldito-Dos", 9, 0, 1,
                new long[] { -1, -1, -1, -1, -1 }, 191105026, 50, 0, 0, Array.Empty<(int, int)>());
            Assert.True(character > 0);
            try
            {
                await using var pipe = await ClientPipe.OpenAsync(Account, character, 191105026, "Maldito-Dos");
                using (SessionContext.Push(pipe.Session))
                {
                    int Mp() => new CombatCharacteristics(pipe.Session).GetPlayerMaxMp();
                    Assert.Equal(3, Mp());

                    // The pumpkin mask those monsters drop keeps the curse away, worn and not carried.
                    bool Caught() => Jondo.Unity.World.Content.Criterion.Met("(POX8162&PO!18420)", PlayerCriteria.ResolverFor(191105026, null, 0));
                    Assert.True(Caught());
                    var mask = Equipment.Create(pipe.Session, 8162, 1, new System.Collections.Generic.List<Equipment.ItemEffect>());
                    Assert.True(Caught());
                    Equipment.Move(pipe.Session, mask.Uid, 6);
                    Assert.False(Caught());

                    pipe.Session.State.PendingSlotItems.Add(Zombie);
                    await BonusItemHandler.PlacePendingAsync(pipe.ToClient);
                    for (int fight = 1; fight <= 5; fight++)
                    {
                        Assert.Equal(1, Mp());
                        await AlterationHandler.AfterFightAsync(pipe.Session, won: fight % 2 == 0);
                        // As a login reads it: the count is in the base, not only in memory.
                        Equipment.LoadFrom(pipe.Session);
                    }
                    Assert.DoesNotContain(Equipment.All(pipe.Session), i => i.Template == Zombie);
                    Assert.Equal(3, Mp());
                }
            }
            finally
            {
                DatabaseManager.DeleteCharacter(character, Account);
            }
        }
    }
}
