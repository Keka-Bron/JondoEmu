using System;
using System.Collections.Generic;
using System.Reflection;
using System.Threading.Tasks;
using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Xunit;

namespace Jondo.Unity.Tests.World
{
    [CollectionDefinition("Dungeon refusal fixture", DisableParallelization = true)]
    public sealed class DungeonRefusalFixtureCollection { }

    [Collection("Dungeon refusal fixture")]
    public class DungeonRefusalTests
    {
        private static void AssertNotice(MatchmakingClient client, string text)
        {
            var notice = client.Next<TextInformationEvent>();
            Assert.Equal(TextInformationType.TextInformationMessage, notice.MessageType);
            Assert.Equal(InfoMessages.FreeText, notice.MessageId);
            Assert.Equal($"<color=#FF0000><b>{text}</b></color>", Assert.Single(notice.Parameters));
        }

        // The real door index is an immutable-by-convention snapshot. Do not edit the
        // published dictionary in place. This non-parallel test collection replaces
        // the complete snapshot with a private copy and restores it on disposal.
        internal static IDisposable InstallGuardian(int npcId, DungeonDoor.Options options)
        {
            var field = typeof(DungeonDoor).GetField("_snapshot", BindingFlags.NonPublic | BindingFlags.Static)!;
            var original = field.GetValue(null)!;
            var type = original.GetType();
            var guardians = new Dictionary<int, DungeonDoor.Options>(
                (Dictionary<int, DungeonDoor.Options>)type.GetProperty("ByNpc")!.GetValue(original)!);
            guardians.Add(npcId, options);
            var snapshot = Activator.CreateInstance(type, guardians,
                type.GetProperty("ResumesByNpc")!.GetValue(original),
                type.GetProperty("DoorWordsByNpc")!.GetValue(original))!;
            field.SetValue(null, snapshot);
            return new SnapshotRestore(() => field.SetValue(null, original));
        }

        private sealed class SnapshotRestore(Action restore) : IDisposable
        {
            public void Dispose() => restore();
        }

        [Theory]
        [InlineData(false, false, false)]
        [InlineData(false, true, false)]
        [InlineData(false, true, true)]
        [InlineData(true, false, true)]
        [InlineData(true, false, false)]
        public async Task An_unavailable_selected_item_sends_a_red_bold_notice_and_keeps_the_connection(
            bool useKeyring, bool hasKeyring, bool hasKey)
        {
            const int dungeonId = int.MaxValue, npcId = int.MaxValue;
            const long entrance = -990000001, keyReply = 24970;
            var dungeons = (Dictionary<int, DungeonManager.Dungeon>)DungeonManager.All;
            var dungeon = new DungeonManager.Dungeon
            {
                Id = 0, Name = "Cripta de Chadalid", EntranceMapId = entrance,
                OnKeyring = true,
            };
            dungeon.Rooms.Add(entrance - 1);
            dungeon.Required.Add((999999, 1));
            dungeons.Add(dungeonId, dungeon);
            using var guardian = InstallGuardian(npcId, new DungeonDoor.Options { Key = keyReply, Keyring = keyReply + 1 });

            try
            {
                // Dungeon 0 avoids database access. The other entry item, if present, must never
                // be substituted for the one selected by the player.
                using var player = new MatchmakingClient(31);
                var session = player.Session;
                session.State.MapId = entrance;
                session.State.Language = "fr";
                session.State.OpenDialogueNpcId = npcId;
                using (SessionContext.Push(session))
                {
                    if (hasKeyring) Equipment.Add(session, 1, DungeonHandler.Keyring, 1, Equipment.Bag, null);
                    if (hasKey) Equipment.Add(session, 2, 999999, 3, Equipment.Bag, null);
                }
                long selectedReply = useKeyring ? keyReply + 1 : keyReply;
                Assert.Contains(keyReply, DungeonHandler.DoorReplies(npcId, entrance));
                using var other = new MatchmakingClient(32);
                using var context = SessionContext.Push(other.Session);
                using var turn = await session.EnterTurnAsync();
                for (int attempt = 0; attempt < 2; attempt++)
                {
                    Assert.False(await DungeonHandler.AtTheDoorAsync(session, entrance, selectedReply));
                    AssertNotice(player, "Vous ne possédez pas l'objet nécessaire.");
                    Assert.Equal(entrance, session.MapId);
                    Assert.Equal(hasKeyring ? 1 : 0, session.State.EquipmentItems.GetValueOrDefault(1)?.Quantity ?? 0);
                    Assert.Equal(hasKey ? 3 : 0, session.State.EquipmentItems.GetValueOrDefault(2)?.Quantity ?? 0);
                }
                other.Quiet();
                player.Quiet();
            }
            finally
            {
                dungeons.Remove(dungeonId);
            }
        }

        [Theory]
        [InlineData(true, true, true, true, true)]
        [InlineData(true, true, true, false, false)]
        [InlineData(true, false, true, true, false)]
        [InlineData(true, true, false, true, true)]
        [InlineData(false, true, false, true, false)]
        [InlineData(false, true, true, true, true)]
        [InlineData(false, false, true, false, true)]
        [InlineData(false, false, false, false, false)]
        public void The_selected_method_never_falls_back_to_the_other_item(
            bool useKeyring, bool hasKeyring, bool hasKey, bool freeEntry, bool accepted)
        {
            var session = GameSession.SinSocket();
            using (SessionContext.Push(session))
            {
                var dungeon = new DungeonManager.Dungeon { OnKeyring = true };
                dungeon.Required.Add((999999, 1));
                if (hasKeyring) Equipment.Add(session, 1, DungeonHandler.Keyring, 1, Equipment.Bag, null);
                if (hasKey) Equipment.Add(session, 2, 999999, 3, Equipment.Bag, null);
                var method = useKeyring ? DungeonHandler.EntryMethod.Keyring : DungeonHandler.EntryMethod.Key;

                Assert.Equal(accepted, DungeonHandler.TryTakeTheKey(session, dungeon, method, freeEntry,
                    out long uid, out int item));
                Assert.Equal(accepted && !useKeyring ? 2 : 0, uid);
                Assert.Equal(accepted ? (useKeyring ? DungeonHandler.Keyring : 999999) : 0, item);
                Assert.Equal(hasKeyring ? 1 : 0, Equipment.ByUid(session, 1)?.Quantity ?? 0);
                Assert.Equal(hasKey ? 3 : 0, Equipment.ByUid(session, 2)?.Quantity ?? 0);

                dungeon.OnKeyring = false;
                Assert.False(DungeonHandler.TryTakeTheKey(session, dungeon, DungeonHandler.EntryMethod.Keyring,
                    true, out _, out _));
            }
        }

        /// <summary>
        /// The keyring reply is only offered while the keyring can open the door: not without one in
        /// the bag, nor at a dungeon it does not take. The key's reply has its own test below.
        /// </summary>
        [Fact]
        public void The_keyring_is_not_offered_when_it_cannot_open()
        {
            const int dungeonId = int.MaxValue - 1, npcId = int.MaxValue - 1;
            const long entrance = -990000011, keyReply = 24970, keyringReply = 24973;
            var dungeons = (Dictionary<int, DungeonManager.Dungeon>)DungeonManager.All;
            // Dungeon 0: its free entry is always left, with no database to ask.
            var dungeon = new DungeonManager.Dungeon { Id = 0, Name = "Cripta de Chadalid", EntranceMapId = entrance, OnKeyring = true };
            dungeon.Rooms.Add(entrance - 1);
            dungeons.Add(dungeonId, dungeon);
            using var guardian = InstallGuardian(npcId, new DungeonDoor.Options { Key = keyReply, Keyring = keyringReply });

            try
            {
                var session = GameSession.SinSocket();
                Assert.True(DungeonHandler.KeyringOfferedForNothing(session, npcId, entrance, keyringReply));
                Assert.False(DungeonHandler.KeyringOfferedForNothing(session, npcId, entrance, keyReply));
                using (SessionContext.Push(session))
                    Equipment.Add(session, 1, DungeonHandler.Keyring, 1, Equipment.Bag, null);
                Assert.False(DungeonHandler.KeyringOfferedForNothing(session, npcId, entrance, keyringReply));

                dungeon.OnKeyring = false;
                Assert.True(DungeonHandler.KeyringOfferedForNothing(session, npcId, entrance, keyringReply));
                Assert.False(DungeonHandler.KeyringOfferedForNothing(session, npcId, entrance, keyReply));
            }
            finally
            {
                dungeons.Remove(dungeonId);
            }
        }

        /// <summary>
        /// The key reply is only offered to whoever carries the key: Rotabla the shepherd offered
        /// «Donner la clef des bouftous» to anybody and then refused it in the chat.
        /// </summary>
        [Fact]
        public void The_key_is_not_offered_without_the_key()
        {
            const int dungeonId = int.MaxValue - 2, npcId = int.MaxValue - 2, key = 999998;
            const long entrance = -990000031, keyReply = 24970, keyringReply = 24973;
            var dungeons = (Dictionary<int, DungeonManager.Dungeon>)DungeonManager.All;
            var dungeon = new DungeonManager.Dungeon { Id = 0, Name = "Corte del Jalató Real", EntranceMapId = entrance };
            dungeon.Rooms.Add(entrance - 1);
            dungeon.Required.Add((key, 1));
            dungeons.Add(dungeonId, dungeon);
            using var guardian = InstallGuardian(npcId, new DungeonDoor.Options { Key = keyReply, Keyring = keyringReply });

            try
            {
                var session = GameSession.SinSocket();
                Assert.True(DungeonHandler.KeyOfferedForNothing(session, npcId, entrance, keyReply));
                Assert.False(DungeonHandler.KeyOfferedForNothing(session, npcId, entrance, keyringReply));
                long[] replies = [keyReply, keyringReply, 11176L];
                Assert.Equal(new[] { 11176L }, DungeonHandler.WithoutShutDoors(session, npcId, entrance, replies));
                using (SessionContext.Push(session))
                    Equipment.Add(session, 1, key, 1, Equipment.Bag, null);
                Assert.False(DungeonHandler.KeyOfferedForNothing(session, npcId, entrance, keyReply));
                Assert.Equal(new[] { keyReply, 11176L }, DungeonHandler.WithoutShutDoors(session, npcId, entrance, replies));
            }
            finally
            {
                dungeons.Remove(dungeonId);
            }
        }

        /// <summary>
        /// A guardian that declares neither reply lets the player in on any answer: with the keyring
        /// while this week's entry is left, else with the key. One that asks opens only on its own.
        /// </summary>
        [Fact]
        public void A_guardian_that_asks_nothing_opens_on_any_reply()
        {
            const long other = 12345, keyReply = 24970;
            var session = GameSession.SinSocket();
            using (SessionContext.Push(session))
            {
                var dungeon = new DungeonManager.Dungeon { OnKeyring = true };
                dungeon.Required.Add((999999, 1));
                var silent = new DungeonDoor.Options();
                var asking = new DungeonDoor.Options { Key = keyReply, Keyring = keyReply + 1 };
                var key = DungeonHandler.EntryMethod.Key;
                var keyring = DungeonHandler.EntryMethod.Keyring;

                Assert.Equal(key, DungeonHandler.Chosen(session, dungeon, silent, other, true));
                Assert.Equal(key, DungeonHandler.Chosen(session, dungeon, silent, 0, true));
                Assert.Null(DungeonHandler.Chosen(session, dungeon, asking, other, true));

                Equipment.Add(session, 1, DungeonHandler.Keyring, 1, Equipment.Bag, null);
                Assert.Equal(keyring, DungeonHandler.Chosen(session, dungeon, silent, other, true));
                Assert.Equal(key, DungeonHandler.Chosen(session, dungeon, silent, other, false));
                Assert.Equal(key, DungeonHandler.Chosen(session, dungeon, asking, keyReply, true));
                Assert.Equal(keyring, DungeonHandler.Chosen(session, dungeon, asking, keyReply + 1, false));

                // A door that asks for nothing takes neither, and one that refuses the keyring never
                // gets it.
                dungeon.Required.Clear();
                Assert.Equal(key, DungeonHandler.Chosen(session, dungeon, silent, other, true));
                dungeon.Required.Add((999999, 1));
                dungeon.OnKeyring = false;
                Assert.Equal(key, DungeonHandler.Chosen(session, dungeon, silent, other, true));
            }
        }

        /// <summary>
        /// At a guardian that asks nothing, the answer reaches the door: without the key it is
        /// refused out loud, where before nothing at all happened.
        /// </summary>
        [Fact]
        public async Task A_guardian_that_asks_nothing_refuses_out_loud()
        {
            const int dungeonId = int.MaxValue - 1, npcId = int.MaxValue - 1;
            const long entrance = -990000002;
            var dungeons = (Dictionary<int, DungeonManager.Dungeon>)DungeonManager.All;
            var dungeon = new DungeonManager.Dungeon
            {
                Id = 0, Name = "Mazmorra de las Larvas", EntranceMapId = entrance, OnKeyring = true,
            };
            dungeon.Rooms.Add(entrance - 1);
            dungeon.Required.Add((999999, 1));
            dungeons.Add(dungeonId, dungeon);

            try
            {
                using var player = new MatchmakingClient(33);
                var session = player.Session;
                session.State.MapId = entrance;
                session.State.Language = "en";
                session.State.OpenDialogueNpcId = npcId;
                Assert.Empty(DungeonHandler.DoorReplies(npcId, entrance));
                using var turn = await session.EnterTurnAsync();
                Assert.False(await DungeonHandler.AtTheDoorAsync(session, entrance, 12345));
                AssertNotice(player, "You do not possess the required item.");
                Assert.Equal(entrance, session.MapId);
            }
            finally { dungeons.Remove(dungeonId); }
        }

        /// <summary>
        /// With the keyring in the bag but this week's entry used, the player is told so and when
        /// it comes back, not that the item is missing. Picking the key says the key is missing.
        /// </summary>
        [Fact]
        public void A_used_up_keyring_says_when_it_comes_back()
        {
            var session = GameSession.SinSocket();
            using (SessionContext.Push(session))
            {
                session.State.Language = "es";
                var thursday = new System.DateTime(2026, 10, 15);
                var dungeon = new DungeonManager.Dungeon { Name = "Cripta de Chadalid", OnKeyring = true };
                dungeon.Required.Add((999999, 1));
                var key = DungeonHandler.EntryMethod.Key;
                var keyring = DungeonHandler.EntryMethod.Keyring;
                string missing = CommandTexts.Get("dungeon.missing_item");

                Assert.Equal(missing, DungeonHandler.Refusal(session, dungeon, keyring, true, false, thursday));

                Equipment.Add(session, 1, DungeonHandler.Keyring, 1, Equipment.Bag, null);
                string usedUp = DungeonHandler.Refusal(session, dungeon, keyring, true, false, thursday);
                Assert.Contains("Cripta de Chadalid", usedUp);
                Assert.Contains("martes 20/10", usedUp);
                Assert.Equal(usedUp, DungeonHandler.Refusal(session, dungeon, key, false, false, thursday));
                Assert.Equal(missing, DungeonHandler.Refusal(session, dungeon, key, true, false, thursday));

                dungeon.OnKeyring = false;
                Assert.Equal(missing, DungeonHandler.Refusal(session, dungeon, key, false, false, thursday));
            }
        }

        [Theory]
        [InlineData(1)]
        [InlineData(3)]
        public async Task A_key_entry_spends_one_key_and_announces_the_remaining_stack(int quantity)
        {
            const int dungeonId = int.MaxValue - 7, npcId = int.MaxValue - 7;
            const long entrance = 990000006, room = 990000007, reply = 24970;
            using var player = new MatchmakingClient(34);
            using var other = new MatchmakingClient(35);
            var session = player.Session;
            session.State.MapId = entrance;
            session.State.OpenDialogueNpcId = npcId;
            var dungeon = new DungeonManager.Dungeon { Id = dungeonId, EntranceMapId = entrance, OnKeyring = true };
            dungeon.Rooms.Add(room);
            dungeon.Required.Add((999999, 1));
            using var guardian = InstallGuardian(npcId, new DungeonDoor.Options { Key = reply });
            var dungeons = (Dictionary<int, DungeonManager.Dungeon>)DungeonManager.All;
            long uid = DatabaseManager.NextItemUid();
            dungeons.Add(dungeonId, dungeon);
            MapManager.Maps.Add(room, new() { MapId = room });
            try
            {
                Assert.True(DatabaseManager.InsertCharacterItem(uid, player.Id, 999999, quantity, Equipment.Bag, null));
                using (SessionContext.Push(session))
                {
                    Equipment.Add(session, uid, 999999, quantity, Equipment.Bag, null);
                    Equipment.Add(session, 1, DungeonHandler.Keyring, 1, Equipment.Bag, null);
                }
                using var context = SessionContext.Push(other.Session);
                Assert.False(DungeonHandler.CanEnterByMatch(other.Session, dungeon));
                Assert.True(DungeonHandler.CanEnterByMatch(session, dungeon));
                Equipment.Add(other.Session, uid, 999999, quantity + 10, Equipment.Bag, null);
                using var turn = await session.EnterTurnAsync();
                Assert.True(await DungeonHandler.AtTheDoorAsync(session, entrance, reply));
                Assert.Same(other.Session, SessionContext.Actual);
                Assert.Equal(quantity + 10, Equipment.ByUid(other.Session, uid)!.Quantity);
                other.Quiet();
                Assert.Equal(quantity - 1, session.State.EquipmentItems.GetValueOrDefault(uid)?.Quantity ?? 0);
                Assert.Equal(1, session.State.EquipmentItems[1].Quantity);
                if (quantity > 1)
                    Assert.Equal(new ObjectUidWithQuantity((int)uid, quantity - 1), player.Next<ObjectQuantityEvent>().Object);
                else Assert.Equal(uid, player.Next<ObjectDeletedEvent>().ObjectUid);
                player.Next<DialogLeaveEvent>();
                player.Next<MapChangeOrientationEvent>();
                Assert.Equal(room, player.Next<MapCurrentEvent>().MapId);
                Assert.Equal(room, session.MapId);
                Assert.Equal(room, DungeonProgress.SavedRoom(player.Id, dungeon));
                Assert.Equal(0, DungeonProgress.SavedRoom(other.Id, dungeon));
                Assert.Equal(quantity - 1, DatabaseManager.LoadInventory(player.Id).Find(i => i.Uid == uid)?.Quantity ?? 0);
            }
            finally
            {
                DatabaseManager.DestroyCharacterItem(player.Id, uid, 0);
                DungeonProgress.SetRoom(player.Id, dungeon, 0);
                MapManager.Maps.Remove(room);
                dungeons.Remove(dungeonId);
            }
        }
    }
}
