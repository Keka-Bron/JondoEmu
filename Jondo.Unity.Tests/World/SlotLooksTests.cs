using System.Collections.Generic;
using System.Linq;
using Jondo.Protocol;
using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Xunit;

namespace Jondo.Unity.Tests.World
{
    /// <summary>
    /// The bonus slots that change how the map draws a character: the disguises of the roleplay
    /// buffs and curses (149), and the followers (148).
    /// </summary>
    public class SlotLooksTests
    {
        private static SlotLooks.Worn Worn(int position, params Equipment.ItemEffect[] effects)
            => new SlotLooks.Worn(position * 1000L, position, effects);

        [Fact]
        public void The_bonus_slots_take_curses_roleplay_buffs_and_followers()
        {
            Assert.Equal(new[] { 24, 25 }, BonusSlots.SlotsFor(BonusSlots.CurseType));
            Assert.Equal(new[] { 26 }, BonusSlots.SlotsFor(BonusSlots.RoleplayBuffType));
            Assert.Equal(new[] { 27 }, BonusSlots.SlotsFor(BonusSlots.FollowerType));
        }

        private static bool Recovered()
            => System.IO.File.Exists(Jondo.Unity.Launcher.Paths.ContentFile(Cosmetics.LostAppearancesFile));

        /// <summary>
        /// A disguise's 149 is an appearance, not bones: bones 1039 are a ghost dragoturkey, appearance
        /// 1039 the bworky «Nativo del signo Bworka» promises.
        /// </summary>
        [Fact]
        public void A_disguise_is_its_appearance_and_the_roleplay_buffer_s_comes_first()
        {
            if (!Recovered()) return;

            // «Camuflaje» (2062): 149 884, the stealth bones with no graphics; «Más Bonita que
            // Ninguna» (10043), a curse: 149 875, an appearance still unknown.
            var camouflage = Worn(26, new Equipment.ItemEffect(149, 884, 0, 0));
            var curse = Worn(24, new Equipment.ItemEffect(149, 875, 0, 0), new Equipment.ItemEffect(811, 1, 1, 1));
            var bworky = Worn(26, new Equipment.ItemEffect(811, 1, 1, 1), new Equipment.ItemEffect(149, 1039, 0, 0));

            Assert.Equal("{761}", SlotLooks.DisguiseLook(new[] { curse, camouflage }));
            Assert.Equal("{264|||80}", SlotLooks.DisguiseLook(new[] { bworky }));
            Assert.Null(SlotLooks.DisguiseLook(new[] { curse }));
            Assert.Null(SlotLooks.DisguiseLook(new[] { Worn(22, new Equipment.ItemEffect(111, 1, 0, 0)) }));
        }

        /// <summary>A follower item keeps what it is: 148's first number is lost unless it travels whole.</summary>
        [Fact]
        public void A_follower_item_keeps_its_kind()
        {
            if (!System.IO.File.Exists(Jondo.Unity.Launcher.Paths.EffectFieldsJson)) return;
            using var fields = System.Text.Json.JsonDocument.Parse(System.IO.File.ReadAllText(Jondo.Unity.Launcher.Paths.EffectFieldsJson));
            Assert.Equal(EffectFields.AsDice, fields.RootElement.GetProperty("148").GetInt32());
        }

        [Fact]
        public void A_follower_is_an_npc_a_monster_or_an_appearance()
        {
            if (!Recovered()) return;

            // «Perkutador» (34223): 148 with 4 and appearance 3413, the perkutador's look; the
            // «Globo paseador mágico»'s 1036 is an appearance still unknown and walks behind no one.
            var perkutador = Worn(27, new Equipment.ItemEffect(148, 3413, 4, 0));
            var balloon = Worn(27, new Equipment.ItemEffect(148, 1036, 4, 0));
            Assert.Equal(new[] { "{1328|||100}" }, SlotLooks.FollowerLooks(new[] { perkutador }));
            Assert.Empty(SlotLooks.FollowerLooks(new[] { balloon }));

            Assert.Null(SlotLooks.LookOfFollower(3, 3413));
            Assert.Null(SlotLooks.LookOfFollower(SlotLooks.FollowerAppearance, 0));
        }

        [Fact]
        public void The_map_draws_the_disguise_and_the_followers()
        {
            if (!Recovered()) return;

            var session = GameSession.SinSocket();
            session.State.CharacterId = 9_400_200_001;
            var camouflage = new Equipment.Item { Uid = 9_400_200_101, Template = 2062, Position = 26 };
            camouflage.Effects.Add(new Equipment.ItemEffect(149, 884, 0, 0));
            var follower = new Equipment.Item { Uid = 9_400_200_102, Template = 34223, Position = 27 };
            follower.Effects.Add(new Equipment.ItemEffect(148, 3413, 4, 0));
            follower.Effects.Add(new Equipment.ItemEffect(811, 1, 1, 1));
            session.State.EquipmentItems[camouflage.Uid] = camouflage;
            session.State.EquipmentItems[follower.Uid] = follower;

            using (SessionContext.Push(session))
            {
                var character = new DbCharacter
                {
                    Id = session.State.CharacterId, Name = "Arbusto", Level = 50, Breed = 1, Sex = 0,
                };

                // The look: the camouflage's invisible bones (its f3).
                Assert.Equal(761L, Varint(ProtoMessage.Parse(CharacterLookBuilder.MapLook(character)), 3));

                var actor = MapActorMessages.Player(character, 300, 1, 1);
                Assert.Equal(761, actor.ActorInformation!.Look.Bones);
                var followers = Assert.Single(MapActorAssertions.Human(actor).Options
                    .Select(option => option.OptionCase).OfType<HumanOptionCaseFollowers>()).Value;
                var walking = Assert.Single(followers.FollowingCharactersLooks);
                Assert.Equal(1328, walking.Look.Bones);
                Assert.Equal(0, walking.Index);
            }
        }

        [Fact]
        public void A_carried_quest_item_walks_behind_as_its_content_says()
        {
            // «Rad, Bad, and Totally Mad» (1803): Rad Max (18342) is a quest item in the bag, not a
            // follower's; content/quests/followers.json draws him as monster 4675 walking behind.
            MobSpawnManager.EnsureMonsterData();
            if (MobSpawnManager.GetMonsterData(4675) == null) return;   // no world base to read
            var carried = Assert.Contains(18342, CarriedFollowers.All);
            Assert.Equal(SlotLooks.FollowerMonster, carried.Kind);
            Assert.Equal(4675, carried.Id);

            var session = GameSession.SinSocket();
            session.State.CharacterId = 9_400_200_002;
            var max = new Equipment.Item { Uid = 9_400_200_103, Template = 18342, Position = Equipment.Bag };
            var bread = new Equipment.Item { Uid = 9_400_200_104, Template = 468, Position = Equipment.Bag };
            session.State.EquipmentItems[max.Uid] = max;
            session.State.EquipmentItems[bread.Uid] = bread;

            using (SessionContext.Push(session))
            {
                var walking = Assert.Single(SlotLooks.Current());
                Assert.Equal(SlotLooks.Follower, walking.Position);
                var follows = Assert.Single(walking.Effects);
                Assert.Equal((SlotLooks.Follows, 4675L, (long)SlotLooks.FollowerMonster),
                             (follows.Effect, follows.Value, follows.DiceNum));
                Assert.NotNull(SlotLooks.LookOfFollower(SlotLooks.FollowerMonster, 4675));
                Assert.Single(SlotLooks.FollowerLooks(SlotLooks.Current()));
            }
        }

        private static long Varint(ProtoMessage message, int field)
            => message.Fields.First(f => f.FieldNumber == field && f.WireType == 0).VarIntValue;
    }
}
