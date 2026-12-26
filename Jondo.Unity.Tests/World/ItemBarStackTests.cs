using System;
using System.Threading.Tasks;
using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.Tests.Economy;
using Microsoft.Data.Sqlite;
using Xunit;

namespace Jondo.Unity.Tests.World
{
    /// <summary>
    /// The item bar follows the item, not only its stack: the client fills a slot with the stack's uid
    /// alone, so the server stores the item id beside it, moves the slot to another stack of the item
    /// when its own is gone, and lights it up again when a new stack arrives. Without the item id a
    /// slot whose stack was used up came back as an unknown item (666) or vanished.
    /// </summary>
    public sealed class ItemBarStackTests
    {
        private const long Character = 8_900_100_211;
        private const int Bread = 468, Potion = 283;
        // New items take the highest uid plus one, and other tests run meanwhile: the first put here is the highest.
        private const int Arrived = 2_091_000_001, Other = 2_091_000_002, Live = 2_091_000_003, Gone = 2_090_000_009;

        [Fact]
        public async Task A_slot_filled_with_a_bare_uid_is_stored_and_echoed_with_its_item()
        {
            Reset();
            try
            {
                AddStack(Live, Bread);
                await using var pipe = await ClientPipe.OpenAsync(8_900_000_211, Character, 990_100_211, "Barra-Uno");
                using (SessionContext.Push(pipe.Session))
                {
                    var bare = new Shortcut(2, new ShortcutCaseShortcutObjectItem(new(0, Live)));
                    await ItemBarHandler.SetAsync(pipe.Session, new(bare, ShortcutBar.General));

                    var expected = new Shortcut(2, new ShortcutCaseShortcutObjectItem(new(Bread, Live)));
                    Assert.Equal(new ShortcutBarRefreshEvent(expected, ShortcutBar.General), await pipe.NextEvent<ShortcutBarRefreshEvent>());
                    Assert.Equal(expected, ItemShortcuts.Of(Character)[2]);
                }
            }
            finally { Reset(); }
        }

        [Fact]
        public void Loading_the_bar_repairs_every_item_slot_against_the_stacks()
        {
            Reset();
            try
            {
                AddStack(Live, Bread);
                AddStack(Other, Potion);
                ItemShortcuts.Put(Character, Item(5, 0, Gone));        // no stack, no item: lost
                ItemShortcuts.Put(Character, Item(6, Potion, Gone));   // stack gone, another of the item
                ItemShortcuts.Put(Character, Item(7, 0, Live));        // live stack, item id missing
                ItemShortcuts.Put(Character, Item(8, Bread, Gone + 1)); // stack gone... and Live is bread too
                ItemShortcuts.Put(Character, Item(9, 289, Gone + 2));  // nothing of the item left: kept greyed

                ItemShortcuts.Reconcile(Character);
                var bar = ItemShortcuts.Of(Character);

                Assert.False(bar.ContainsKey(5));
                Assert.Equal(Item(6, Potion, Other), bar[6]);
                Assert.Equal(Item(7, Bread, Live), bar[7]);
                Assert.Equal(Item(8, Bread, Live), bar[8]);
                Assert.Equal(Item(9, 289, Gone + 2), bar[9]);
            }
            finally { Reset(); }
        }

        [Fact]
        public async Task A_new_stack_of_the_item_relights_a_slot_whose_stack_was_used_up()
        {
            Reset();
            try
            {
                AddStack(Live, Bread);
                ItemShortcuts.Put(Character, Item(3, Potion, Gone));   // used up
                ItemShortcuts.Put(Character, Item(4, Bread, Live));    // still there: untouched
                await using var pipe = await ClientPipe.OpenAsync(8_900_000_212, Character, 990_100_212, "Barra-Dos");
                using (SessionContext.Push(pipe.Session))
                {
                    AddStack(Arrived, Potion);
                    var stack = new ObjectItemInventory(Equipment.Bag, false, new ObjectItem(Potion, [], 1, Arrived, []));
                    await pipe.Session.SendAsync(new ObjectAddedEvent(ObjectOrigin.OriginUndefined, stack));

                    await pipe.NextEvent<ObjectAddedEvent>();
                    Assert.Equal(new ShortcutBarRefreshEvent(Item(3, Potion, Arrived), ShortcutBar.General),
                                 await pipe.NextEvent<ShortcutBarRefreshEvent>());
                    Assert.Equal(Item(3, Potion, Arrived), ItemShortcuts.Of(Character)[3]);
                    Assert.Equal(Item(4, Bread, Live), ItemShortcuts.Of(Character)[4]);
                }
            }
            finally { Reset(); }
        }

        private static Shortcut Item(int slot, int gid, int uid) => new(slot, new ShortcutCaseShortcutObjectItem(new(gid, uid)));

        private static void AddStack(int uid, int gid)
        {
            using var db = new SqliteConnection(DatabaseManager.WorldConnectionString);
            db.Open();
            using var cmd = db.CreateCommand();
            cmd.CommandText = "INSERT INTO CharacterItems (CharacterId, Uid, Gid, Quantity, Position, Effects) VALUES ($c, $u, $g, 1, $p, '[]');";
            cmd.Parameters.AddWithValue("$c", Character);
            cmd.Parameters.AddWithValue("$u", uid);
            cmd.Parameters.AddWithValue("$g", gid);
            cmd.Parameters.AddWithValue("$p", Equipment.Bag);
            cmd.ExecuteNonQuery();
        }

        private static void Reset()
        {
            ItemShortcuts.Forget(Character);
            using var db = new SqliteConnection(DatabaseManager.WorldConnectionString);
            db.Open();
            using var cmd = db.CreateCommand();
            cmd.CommandText = "DELETE FROM CharacterItems WHERE CharacterId = $c;";
            cmd.Parameters.AddWithValue("$c", Character);
            cmd.ExecuteNonQuery();
        }
    }
}
