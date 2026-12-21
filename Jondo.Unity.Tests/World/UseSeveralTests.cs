using System;
using System.Threading.Tasks;
using Jondo.Unity.Protocol;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.Tests.Economy;
using Xunit;

namespace Jondo.Unity.Tests.World
{
    /// <summary>
    /// «Utiliser plusieurs», ivs { f1 uid, f2 how many }: nothing answered it, and the 44 purses
    /// asked to open at once stayed shut. Each one is used as a double click uses it.
    /// </summary>
    [Collection("forgemagic")]
    public sealed class UseSeveralTests
    {
        private const long Account = 8_900_000_091;
        private const int Purse1000 = 8815;

        [Fact]
        public async Task A_book_used_several_times_opens_only_once()
        {
            await using var pipe = await ClientPipe.OpenAsync(Account, 8900100513, 1);
            using var context = SessionContext.Push(pipe.Session);
            const int uid = 123, book = 12360;
            Equipment.Add(pipe.Session, uid, book, 1, Equipment.Bag, null);
            await ItemUseHandler.UseSeveralAsync(pipe.Session, new(uid, 3));
            Assert.Equal(217, (await pipe.NextEvent<Jondo.Unity.Protocol.Game.DocumentReadingBeginEvent>()).DocumentId);
            Assert.Equal(1, Equipment.ByUid(pipe.Session, uid)!.Quantity);
            Assert.True(await ReadingItemHandler.CloseAsync(pipe.Session));
            await pipe.NextEvent<Jondo.Unity.Protocol.Game.DialogLeaveEvent>();
        }

        [Fact]
        public async Task Several_purses_open_at_once_and_no_more_than_the_stack()
        {
            if (DatabaseManager.GetItemEffectsData(DatabaseManager.GetItemTemplatePossibleEffects(Purse1000)).Count == 0)
                return;   // no item data

            long character = DatabaseManager.CreateCharacter(Account, 1, "Varias-Bolsas", 9, 0, 1,
                new long[] { -1, -1, -1, -1, -1 }, 191105026, 50, 0, 0, Array.Empty<(int, int)>());
            Assert.True(character > 0);
            try
            {
                await using var pipe = await ClientPipe.OpenAsync(Account, character, 990_100_091, "Varias-Bolsas");
                using (SessionContext.Push(pipe.Session))
                {
                    long uid = DatabaseManager.NextItemUid();
                    Assert.True(DatabaseManager.InsertCharacterItem(uid, character, Purse1000, 5, Equipment.Bag, ""));
                    Equipment.Add(pipe.Session, uid, Purse1000, 5, Equipment.Bag, "");
                    long kamas = pipe.Session.State.Kamas;

                    // Three of five: two left, three thousand kamas.
                    await ItemUseHandler.UseSeveralAsync(pipe.Session, new(checked((int)uid), 3));
                    Assert.Equal(2, Equipment.ByUid(pipe.Session, uid)!.Quantity);
                    Assert.Equal(kamas + 3000, pipe.Session.State.Kamas);

                    // Ten asked of the two left: both, and the stack is gone.
                    await ItemUseHandler.UseSeveralAsync(pipe.Session, new(checked((int)uid), 10));
                    Assert.Null(Equipment.ByUid(pipe.Session, uid));
                    Assert.Equal(kamas + 5000, pipe.Session.State.Kamas);
                }
            }
            finally
            {
                DatabaseManager.DeleteCharacter(character, Account);
            }
        }
    }
}
