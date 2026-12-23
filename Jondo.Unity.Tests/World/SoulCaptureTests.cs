using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Protocol.Game.Wire;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.Tests.Economy;
using Jondo.Unity.World.Fights;
using Xunit;

namespace Jondo.Unity.Tests.World
{
    /// <summary>Soul capture: the stone's 705, the level of the strongest soul, and the full stones.</summary>
    [Collection("MapManager")]
    public class SoulCaptureTests
    {
        [Fact]
        public void Hordemons_need_the_spell_an_adequate_stone_and_an_unclaimed_quest_soul()
        {
            SoulCapture.Soul[] group = [
                new(3841, 1, 162, false, false), new(3841, 1, 162, false, false),
                new(3840, 1, 165, false, false), new(3843, 1, 160, false, false)
            ];
            int Pick(int power, bool seeking, bool eligible = true) =>
                SoulCaptureHandler.HordemonSoul(group, power, seeking,
                    m => [(34228 - (m - 3840), "Qa=328")],
                    (monster, criterion) => eligible && monster != 3841 && criterion == "Qa=328");
            Assert.Equal(0, Pick(150, true));
            Assert.Equal(0, Pick(190, false));
            Assert.Equal(0, Pick(190, true, false));
            int item = Pick(190, true);
            Assert.Equal(34228, item);
            Assert.Empty(SoulCapture.Capture(group, 190, 100, new Random(1)));
            Assert.Empty(SoulCapture.Capture(group, 190, 0, new Random(1), item));
            Assert.Empty(SoulCapture.Capture(group.Append(new(123, 1, 191, false, false)).ToList(),
                190, 100, new Random(1), item));
            var captured = Assert.Single(SoulCapture.Capture(group, 190, 100, new Random(1), item));
            Assert.Equal(item, captured.Item);
            Assert.Empty(captured.Effects);
        }

        [Fact]
        public void A_bandit_stone_binds_only_one_missing_soul_during_the_ritual()
        {
            SoulCapture.Soul[] group = [
                new(118, 1, 44, false, false), new(119, 1, 44, false, false),
                new(153, 1, 44, false, false), new(153, 1, 44, false, false),
            ];
            int Pick(bool seeking, int missing) => SoulCaptureHandler.BanditSoul(group, seeking,
                m => new[] { (m switch { 118 => 34236, 119 => 34235, _ => 34234 }, "Qs=903") },
                (m, criterion) => criterion == "Qs=903" && (missing == -1 || m == missing), new Random(2));
            Assert.Equal(0, Pick(false, -1));
            Assert.Equal(0, Pick(true, 0));
            Assert.Equal(34236, Pick(true, 118));
            Assert.Equal(34235, Pick(true, 119));
            Assert.Equal(34234, Pick(true, 153));
            int item = Pick(true, -1);
            Assert.InRange(item, 34234, 34236);
            Assert.Empty(SoulCapture.Capture(group, 40, 100, new Random(1), item));
            var captured = Assert.Single(SoulCapture.Capture(group, 50, 100, new Random(1), item));
            Assert.Equal(item, captured.Item);
            Assert.Empty(captured.Effects);
        }

        [Fact]
        public void A_common_monster_yields_the_quest_soul_its_own_row_names()
        {
            SoulCapture.Soul[] group = [new(970, 1, 100, false, false), new(2917, 1, 100, false, false)];
            int Pick(bool seeking, bool holds) => SoulCaptureHandler.QuestSoul(group, seeking,
                m => m == 2917 ? [(34132, "Qo=3829&PO!34132")] : [(9718, "")],
                (monster, item, criterion) => holds);
            Assert.Equal(0, Pick(false, true));
            Assert.Equal(0, Pick(true, false));
            Assert.Equal(34132, Pick(true, true));
            Assert.Empty(SoulCapture.Capture(group, 90, 100, new Random(1), 34132));
            Assert.Equal(34132, Assert.Single(SoulCapture.Capture(group, 1000, 100, new Random(1), 34132)).Item);
        }

        private static readonly Equipment.ItemEffect[] Small =
        {
            new(SoulCapture.PowerEffect, 50, 100, 0),
            new(1175, 0, 21714, 1),
        };

        [Fact]
        public void A_stone_says_its_power()
        {
            Assert.Equal((50, 100), SoulCapture.PowerOf(Small));
            Assert.Equal((0, 0), SoulCapture.PowerOf(new[] { new Equipment.ItemEffect(1175, 0, 21714, 1) }));
        }

        /// <summary>«une pierre ne peut capturer un groupe que si son niveau dépasse celui du monstre le plus fort».</summary>
        [Fact]
        public void A_stone_holds_souls_up_to_its_level()
        {
            var group = new[]
            {
                new SoulCapture.Soul(100, 1, 50, false, false),
                new SoulCapture.Soul(101, 3, 40, false, true),
                new SoulCapture.Soul(102, 5, 50, false, false),
                new SoulCapture.Soul(103, 2, 45, false, true),
            };
            var stones = SoulCapture.Capture(group, 50, 100, new Random(1));
            var full = Assert.Single(stones);
            Assert.Equal(SoulCapture.GuardianStone, full.Item);
            Assert.Equal(new[] { (623, 101L, 3L, 0L), (623, 103L, 2L, 0L) },
                full.Effects.Select(e => (e.Effect, e.Value, e.DiceNum, e.DiceSide)));

            Assert.Empty(SoulCapture.Capture(group, 44, 100, new Random(1)));
            Assert.Empty(SoulCapture.Capture(group.Append(new(104, 1, 51, false, false)).ToArray(), 50, 100, new Random(1)));
            Assert.Empty(SoulCapture.Capture(group, 50, 0, new Random(1)));
            Assert.Empty(SoulCapture.Capture(Array.Empty<SoulCapture.Soul>(), 50, 100, new Random(1)));
        }

        [Fact]
        public void Archmonsters_and_guardians_share_one_stone_without_ordinary_monsters()
        {
            var group = new[]
            {
                new SoulCapture.Soul(201, 1, 100, true, false),
                new SoulCapture.Soul(202, 2, 120, false, true),
                new SoulCapture.Soul(203, 3, 90, false, false),
                new SoulCapture.Soul(204, 4, 95, false, false),
                new SoulCapture.Soul(205, 2, 100, true, false),
            };
            var stones = SoulCapture.Capture(group, 150, 100, new Random(2));
            var stone = Assert.Single(stones);
            Assert.Equal(SoulCapture.GuardianStone, stone.Item);
            Assert.Equal(new[] { 201, 202, 205 }, stone.Souls.Select(s => s.Monster));
        }

        [Fact]
        public void Ordinary_monsters_cannot_be_captured()
        {
            var group = new[] { new SoulCapture.Soul(101, 3, 40, false, false) };
            Assert.Empty(SoulCapture.Capture(group, 50, 100, new Random(1)));
        }

        [Fact]
        public void Soul_effects_use_native_fields_and_old_soul_stones_remain_recognized()
        {
            var current = new Equipment.ItemEffect(623, 101, 3, 0);
            var previous = new Equipment.ItemEffect(623, 101, 0, 3);
            var reversed = new Equipment.ItemEffect(623, 0, 3, 101);

            Assert.Equal(101, SoulCapture.MonsterOf(current));
            Assert.Equal(101, SoulCapture.MonsterOf(previous));
            Assert.Equal(3, SoulCapture.GradeOf(current));
            Assert.Equal(3, SoulCapture.GradeOf(previous));
            Assert.True(SoulCapture.IsSoulEffect(current));
            Assert.True(SoulCapture.IsSoulEffect(previous));
            Assert.Equal(101, SoulCapture.MonsterOf(reversed));
            Assert.Equal(3, SoulCapture.GradeOf(reversed));
        }

        [Theory]
        [InlineData(0)]
        [InlineData(1)]
        [InlineData(3)]
        [InlineData(97)]
        [InlineData(0, 2)]
        [InlineData(0, 98)]
        [InlineData(97, 1, true)]
        public async Task Sunflower_capture_lists_one_stone_and_equips_an_identical_spare_when_available(
            int spareCount, int equippedCount = 1, bool duplicateSlot = false)
        {
            const long bossRoom = 190318592, account = 8_923_000_623;
            if (!File.Exists(Jondo.Unity.Launcher.Paths.WorldDb)) return;
            DungeonManager.Initialize();
            if (MapManager.GetMapInfo(bossRoom) == null) MapManager.Initialize();
            long character = DatabaseManager.CreateCharacter(account, 1, "Soul-Capture-Test", 5, 0, 1,
                new long[] { -1, -1, -1, -1, -1 }, bossRoom, 300, 0, 0, Array.Empty<(int, int)>());
            Assert.True(character > 0);
            try
            {
                await using var pipe = await ClientPipe.OpenAsync(account, character, bossRoom);
                using var context = SessionContext.Push(pipe.Session);
                pipe.Session.State.CharacterLevel = 20;
                Assert.True(LearnedSpells.Learn(character, SoulCapture.Spell));
                var effects = new[] { new Equipment.ItemEffect(SoulCapture.PowerEffect, 50, 100, 0) };
                var empty = Equipment.Create(pipe.Session, 9686, equippedCount, effects);
                Assert.NotNull(empty);
                Assert.True(Equipment.Move(pipe.Session, empty!.Uid, SoulCapture.Slot));
                DatabaseManager.SaveItemPosition(empty.Uid, SoulCapture.Slot, character);
                if (spareCount > 0) Assert.NotNull(Equipment.Create(pipe.Session, 9686, spareCount, effects));
                var different = Equipment.Create(pipe.Session, 9687, 1, effects);
                Assert.NotNull(different);
                if (duplicateSlot)
                {
                    Assert.True(Equipment.Move(pipe.Session, different.Uid, SoulCapture.Slot));
                    DatabaseManager.SaveItemPosition(different.Uid, SoulCapture.Slot, character);
                }
                var fight = new FightInstance(character, bossRoom);
                var player = new Fighter { Id = character, TeamId = 0, CellId = 300,
                    Level = 20, MaxHP = 100, CurrentHP = 100 };
                player.Buffs.PonerEstado(SoulCapture.SeekerState);
                fight.AddPlayer(player);
                fight.AddMonster(new Fighter { Id = -1, TeamId = 1, CellId = 314,
                    MonsterId = 799, GradeIndex = 0, IsMonster = true, Level = 20, MaxHP = 100, CurrentHP = 0 });
                pipe.Session.State.IsInFight = true;
                pipe.Session.State.RoleplayMapId = bossRoom;
                pipe.Session.State.RoleplayCellId = 300;
                var finish = typeof(FightHandler).GetMethod("TerminarParaUnoAsync", BindingFlags.Static | BindingFlags.NonPublic)!;
                await (Task)finish.Invoke(null, new object[] { pipe.Session, fight, true, true })!;

                var stone = Assert.Single(Equipment.All(pipe.Session), i => i.Effects.Any(SoulCapture.IsSoulEffect));
                Assert.Equal(33681, stone.Template);
                Assert.Equal(1, stone.Quantity);
                if (equippedCount == 1) Assert.Null(Equipment.ByUid(pipe.Session, empty.Uid));
                int remainingEmpty = spareCount + equippedCount - 1;
                var replacement = Equipment.InSlot(pipe.Session, SoulCapture.Slot);
                if (remainingEmpty == 0) Assert.Null(replacement);
                else
                {
                    Assert.NotNull(replacement);
                    Assert.Equal(9686, replacement.Template);
                    Assert.Equal(1, replacement.Quantity);
                    Assert.Equal(SoulCapture.Slot, Assert.Single(DatabaseManager.LoadInventory(character),
                        i => i.Uid == replacement.Uid).Position);
                }
                Assert.Equal(Math.Max(0, remainingEmpty - 1),
                    Equipment.All(pipe.Session).Where(i => i.Template == 9686 && i.Position == Equipment.Bag).Sum(i => i.Quantity));
                Assert.Equal(Equipment.Bag, different!.Position);
                var stored = DatabaseManager.LoadInventory(character);
                Assert.Equal(remainingEmpty, stored.Where(i => i.ItemId == 9686).Sum(i => i.Quantity));
                Assert.Equal(Equipment.Bag, Assert.Single(stored, i => i.Uid == different.Uid).Position);
                Assert.Equal(remainingEmpty > 0 ? 1 : 0, stored.Count(i => i.Position == SoulCapture.Slot));
                var soul = Assert.Single(stone.Effects, SoulCapture.IsSoulEffect);
                Assert.Equal((4058, 799L, 1L, 0L), (soul.Effect, soul.Value, soul.DiceNum, soul.DiceSide));
                Assert.Null(await SoulCaptureHandler.FightEndedAsync(pipe.Session, fight, true));

                var codec = new GameCodec();
                FightEndEvent? result = null;
                ObjectMovementEvent? move = null;
                for (int n = 0; n < 100 && result == null; n++)
                {
                    var frame = await Jondo.Protocol.NetworkMessage.ReadFrameAsync(pipe.FromServer).WaitAsync(TimeSpan.FromSeconds(10));
                    var message = codec.Decode(frame).Content;
                    result = message as FightEndEvent;
                    if (message is ObjectMovementEvent movement && movement.Position == SoulCapture.Slot) move = movement;
                }
                if (remainingEmpty == 0) Assert.Null(move);
                else Assert.Equal(replacement!.Uid, Assert.IsType<ObjectMovementEvent>(move).ObjectUid);
                Assert.NotNull(result);
                var row = Assert.Single(result!.Results, r => r.Fighter.FighterId == character);
                var drop = Assert.Single(row.Rewards.LootGroups.SelectMany(g => g.Objects), i => i.Id == 33681);
                Assert.Equal(1, drop.Quantity);
                Assert.DoesNotContain(row.Rewards.LootGroups.SelectMany(g => g.Objects), i => i.Id == SoulCapture.GuardianStone);
            }
            finally
            {
                DatabaseManager.DeleteCharacter(character, account);
            }
        }
    }
}
