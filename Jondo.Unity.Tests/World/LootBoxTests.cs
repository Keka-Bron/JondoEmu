using System;
using System.IO;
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
    /// The boxes items open into: effect 222's group of the client's random drops, drawn by weight
    /// or given whole.
    /// </summary>
    public class LootBoxTests
    {
        [Fact]
        public void Araknas_chest_always_gives_the_manual_and_key_recipe()
        {
            if (!File.Exists(Jondo.Unity.Launcher.Paths.WorldDb)) return;
            var box = LootBoxes.BoxOf(17857);
            Assert.NotNull(box);
            var contents = LootBoxes.Open(box.Value.Group, box.Value.Draws, new Random(11));
            Assert.Equal(new[] { (17856, 1), (17858, 1) }, contents.OrderBy(x => x.ItemId));
        }

        /// <summary>
        /// The Cofre de la sima (34353) is "222, one draw, group 534", and group 534 is the five items
        /// its window lists at 69 %, 10 %, 10 %, 10 % and 1 %.
        /// </summary>
        [Fact]
        public void The_abyss_chest_opens_into_its_group()
        {
            if (!File.Exists(Jondo.Unity.Launcher.Paths.WorldDb)) return;
            var box = LootBoxes.BoxOf(34353);
            Assert.NotNull(box);
            Assert.Equal(534, box.Value.Group.Id);
            Assert.Equal(1, box.Value.Draws);
            Assert.Equal(new[] { 34337, 34338, 34339, 34340, 34352 }, box.Value.Group.Items.Select(i => i.ItemId).OrderBy(i => i));
            Assert.Null(LootBoxes.BoxOf(34340));        // the Luz abisal itself opens into nothing
        }

        /// <summary>One draw, one item, by weight: over many boxes the Luz abisal comes out about 69 % of the time.</summary>
        [Fact]
        public void A_draw_takes_one_item_by_weight()
        {
            var group = LootBoxes.GroupOf(534);
            if (group == null) return;
            var dice = new Random(7);
            int boxes = 20000, light = 0;
            for (int i = 0; i < boxes; i++)
            {
                var given = LootBoxes.Open(group, 1, dice);
                Assert.Single(given);
                Assert.Equal(1, given[0].Quantity);
                if (given[0].ItemId == 34340) light++;
            }
            Assert.InRange(light / (double)boxes, 0.66, 0.72);
        }

        /// <summary>
        /// The Lotapes of «Reír a base de palos» name groups 16 to 21, which the client's file lacks:
        /// content/quests/loot_groups.json gives each the eight jokes of its flavour.
        /// </summary>
        [Fact]
        public void A_lotape_opens_into_a_joke_of_its_flavour()
        {
            if (!File.Exists(Jondo.Unity.Launcher.Paths.WorldDb)) return;
            LootBoxes.Forget();
            var caramel = LootBoxes.BoxOf(13521);
            Assert.NotNull(caramel);
            Assert.Equal(16, caramel.Value.Group.Id);
            Assert.Equal(new[] { 13527, 13530, 13531, 13532, 13533, 13534, 13535, 13536 },
                         caramel.Value.Group.Items.Select(i => i.ItemId).OrderBy(i => i));
            var hazelnut = LootBoxes.BoxOf(13526);
            Assert.NotNull(hazelnut);
            Assert.Equal(Enumerable.Range(13569, 8), hazelnut.Value.Group.Items.Select(i => i.ItemId).OrderBy(i => i));

            var given = LootBoxes.Open(caramel.Value.Group, caramel.Value.Draws, new Random(3));
            Assert.Single(given);
            Assert.Contains(given[0].ItemId, caramel.Value.Group.Items.Select(i => i.ItemId));
        }

        /// <summary>
        /// The fortachobz eidolonic veil (31584) names group 436, which the client's file lacks: it
        /// draws one of the three Bzzulky eidolons, roleplay buffs, so it goes to the bonus slots
        /// like a look potion (it also gets the rider off) instead of the bag.
        /// </summary>
        [Fact]
        public void The_eidolonic_veil_draws_an_eidolon_to_its_slot()
        {
            if (!File.Exists(Jondo.Unity.Launcher.Paths.WorldDb)) return;
            LootBoxes.Forget();
            var veil = LootBoxes.BoxOf(31584);
            Assert.NotNull(veil);
            Assert.Equal(436, veil.Value.Group.Id);
            Assert.Equal(new[] { 31583, 31981, 31982 }, veil.Value.Group.Items.Select(i => i.ItemId).OrderBy(i => i));

            var effects = DatabaseManager.GetItemEffectsData(DatabaseManager.GetItemTemplatePossibleEffects(31584));
            var drawn = BonusItemHandler.DrawnToSlots(effects, 31584, new Random(5));
            Assert.NotNull(drawn);
            Assert.Single(drawn);
            Assert.Contains(drawn[0].Template, new[] { 31583, 31981, 31982 });
            // A plain box, the abyss chest, still opens through the box path.
            var chest = DatabaseManager.GetItemEffectsData(DatabaseManager.GetItemTemplatePossibleEffects(34353));
            Assert.Null(BonusItemHandler.DrawnToSlots(chest, 34353));
        }

        /// <summary>
        /// Every monster beaten drops the five common Lotapes while 1198 is in hand, and only then
        /// (content/quests/fight_drops.json).
        /// </summary>
        [Fact]
        public void The_common_lotapes_drop_while_their_quest_is_in_hand()
        {
            QuestFightDrops.Forget();
            var rows = QuestFightDrops.All.Where(d => d.Item >= 13521 && d.Item <= 13525).ToList();
            Assert.Equal(new[] { 13521, 13522, 13523, 13524, 13525 }, rows.Select(d => d.Item).OrderBy(i => i));
            Assert.All(rows, d => Assert.Equal("Qa=1198", d.Criterion));
            Assert.All(rows, d => Assert.InRange(d.Percent, 0.1, 100));
            Assert.DoesNotContain(QuestFightDrops.All, d => d.Item == 13526);   // the bosses' own tables carry it
        }

        /// <summary>A group whose weights are all -1 gives every item it lists, each in its quantity.</summary>
        [Fact]
        public void A_group_of_minus_ones_gives_everything()
        {
            var group = new LootBoxes.Group(42, false, new[]
            {
                new LootBoxes.DropItem(15551, -1, 1, 1),
                new LootBoxes.DropItem(13052, -1, 1020, 1020),
            });
            Assert.True(group.GivesAll);
            var given = LootBoxes.Open(group, 1, new Random(1));
            Assert.Equal(new[] { (15551, 1), (13052, 1020) }, given);
        }

        [Fact]
        public void The_daily_treasure_chest_grants_a_kamaton_and_transformation_consumables()
        {
            if (!File.Exists(Jondo.Unity.Launcher.Paths.WorldDb)) return;
            var box = LootBoxes.BoxOf(32382);
            Assert.NotNull(box);
            Assert.Equal(463, box.Value.Group.Id);

            var given = LootBoxes.Open(box.Value.Group, box.Value.Draws, new Random(7));
            Assert.Contains((32387, 1), given);
            var consumable = Assert.Single(given.Where(item => item.ItemId != 32387));
            Assert.Contains(consumable.ItemId, new[] { 32398, 32399, 32400, 32401, 32402, 32404, 32408, 32434 });
            Assert.InRange(consumable.Quantity, 1, 2);
        }

        /// <summary>
        /// A box opens only under its own criterion, as every other item used, not only when it also
        /// validates an objective: the Dragopavo con armadura (30467, «PL&gt;59») stays shut and unspent
        /// at level 50, and at 60 is spent and gives what it holds.
        /// </summary>
        [Fact]
        public Task A_box_opens_only_under_its_own_criterion() => WithBox(30467, "PL>59", 8_900_030_467, async (pipe, uid, inside) =>
        {
            pipe.Session.State.CharacterLevel = 50;
            await ItemUseHandler.UseAsync(pipe.Session, new(checked((int)uid)));
            Assert.Equal(1, Equipment.ByUid(pipe.Session, uid)?.Quantity);
            Assert.Equal(0, Equipment.HowMany(pipe.Session, inside));

            pipe.Session.State.CharacterLevel = 60;
            await ItemUseHandler.UseAsync(pipe.Session, new(checked((int)uid)));
            Assert.Null(Equipment.ByUid(pipe.Session, uid));
            Assert.Equal(1, Equipment.HowMany(pipe.Session, inside));
        });

        /// <summary>
        /// The Corazón del gólem turquesa (34980, client 3.8) asks «Qo=19736&amp;PO=26075&amp;PO!34990»
        /// and has no effect 30: out of its step it stays shut and unspent, its shell (34990) not given.
        /// A world without the Source (3.6) has no such item.
        /// </summary>
        [Fact]
        public Task The_turquoise_heart_stays_shut_out_of_its_step()
            => WithBox(34980, "Qo=19736&PO=26075&PO!34990", 8_900_034_980, async (pipe, uid, inside) =>
        {
            Assert.Equal(34990, inside);
            await ItemUseHandler.UseAsync(pipe.Session, new(checked((int)uid)));
            Assert.Equal(1, Equipment.ByUid(pipe.Session, uid)?.Quantity);
            Assert.Equal(0, Equipment.HowMany(pipe.Session, inside));
        });

        /// <summary>
        /// A character holding one box, for <paramref name="use"/>; nothing when the running world does not
        /// have the box at all.
        /// </summary>
        private static async Task WithBox(int box, string criterion, long account,
                                          Func<ClientPipe, long, int, Task> use)
        {
            if (!File.Exists(Jondo.Unity.Launcher.Paths.WorldDb)) return;
            if (DatabaseManager.GetItemEffectsData(DatabaseManager.GetItemTemplatePossibleEffects(box)).Count == 0) return;
            Assert.Equal(criterion, DatabaseManager.GetItemTemplateCriterion(box));
            var opened = LootBoxes.BoxOf(box);
            Assert.NotNull(opened);
            int inside = opened.Value.Group.Items[0].ItemId;

            string name = "Caja-" + box;
            long character = DatabaseManager.CreateCharacter(account, 1, name, 1, 0, 1,
                new long[] { -1, -1, -1, -1, -1 }, 191105026, 50, 0, 0, Array.Empty<(int, int)>());
            Assert.True(character > 0);
            try
            {
                await using var pipe = await ClientPipe.OpenAsync(account, character, 990_000_000 + box, name);
                using (SessionContext.Push(pipe.Session))
                {
                    long uid = DatabaseManager.NextItemUid();
                    Assert.True(DatabaseManager.InsertCharacterItem(uid, character, box, 1, Equipment.Bag, ""));
                    Equipment.Add(pipe.Session, uid, box, 1, Equipment.Bag, "");
                    await use(pipe, uid, inside);
                }
            }
            finally { DatabaseManager.DeleteCharacter(character, account); }
        }
    }
}
