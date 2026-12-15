using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Jondo.Unity.Protocol;
using Jondo.Unity.Protocol.Game.Wire;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.World.Content;
using Xunit;

namespace Jondo.Unity.Tests.Content
{
    /// <summary>
    /// What a blessing quest is made of: groups only some characters see, markers a win gives and
    /// an hour takes away, and one blessing at a time.
    /// </summary>
    [Collection("MapManager")]
    public sealed class BlessingMechanicsTests : IDisposable
    {
        private const int Blessing = 23635, Marker = 23631, BlessingType = 29;
        private const long Map = 205259777;

        private readonly string _path = Path.Combine(Path.GetTempPath(),
                                                     "jondo-groups-" + Guid.NewGuid().ToString("N") + ".json");

        public void Dispose()
        {
            try { File.Delete(_path); } catch (IOException) { }
            ItemLifetimes.Forget();
            BlessingRule.Forget();
        }

        private static GameSession Session()
            => new GameSession(new GameCodec(), _ => Task.CompletedTask);

        private static void Hold(GameSession session, long uid, int template, int position = Equipment.Bag)
            => session.State.EquipmentItems[uid] = new Equipment.Item { Uid = uid, Template = template, Position = position };

        private static MobSpawnManager.MobGroup Group(string criterion)
            => new MobSpawnManager.MobGroup { MobId = -2198003, CellId = 331, Criterion = criterion };

        private static JsonElement Json(string text) => JsonDocument.Parse(text).RootElement.Clone();

        // ─── Written groups ──────────────────────────────────────────────────────

        [Fact]
        public void A_group_s_criterion_win_items_and_why_survive_being_written_and_read()
        {
            var group = new MobGroupSpawn
            {
                MapId = Map, GroupId = -2198003, Cell = 331,
                Members = new List<MobMemberSpec> { new MobMemberSpec { MonsterId = 6421, Grade = 0 } },
                Criterion = $"PO={Blessing}&PO!{Marker}", WinItems = new[] { Marker }, Why = "A test group."
            };
            MobGroupContent.Save(_path, new[] { group }, Array.Empty<MobGroupKey>());

            var store = MobGroupContent.Load(_path);

            Assert.True(store.TryGet(new MobGroupKey(Map, -2198003), out var row));
            Assert.Equal($"PO={Blessing}&PO!{Marker}", row.Value.Criterion);
            Assert.Equal(new[] { Marker }, row.Value.WinItems);
            Assert.Equal("A test group.", row.Value.Why);
        }

        [Fact]
        public void A_group_without_them_reads_back_empty()
        {
            MobGroupContent.Save(_path,
                new[] { new MobGroupSpawn { MapId = Map, GroupId = -2000001, Cell = 300,
                                            Members = new List<MobMemberSpec> { new MobMemberSpec { MonsterId = 494 } } } },
                Array.Empty<MobGroupKey>());

            Assert.True(MobGroupContent.Load(_path).TryGet(new MobGroupKey(Map, -2000001), out var row));
            Assert.True(string.IsNullOrEmpty(row.Value.Criterion));
            Assert.Empty(row.Value.WinItems ?? Array.Empty<int>());
            using var written = JsonDocument.Parse(File.ReadAllText(_path));
            var only = written.RootElement.GetProperty("groups")[0];
            Assert.False(only.TryGetProperty("criterion", out _));
            Assert.False(only.TryGetProperty("winItems", out _));
            Assert.False(only.TryGetProperty("allies", out _));
            Assert.Empty(row.Value.Allies);
        }

        /// <summary>
        /// A group's «allies» fight on the attacker's side (the robot prototypes of quest 1704):
        /// they survive a save, and the spawned group carries them to the fight.
        /// </summary>
        [Fact]
        public void A_group_s_allies_survive_being_written_and_read_and_reach_the_spawn()
        {
            var group = new MobGroupSpawn
            {
                MapId = Map, GroupId = -2198004, Cell = 262,
                Members = new List<MobMemberSpec> { new MobMemberSpec { MonsterId = 4339, Grade = 0 } },
                Allies = new List<MobMemberSpec> { new MobMemberSpec { MonsterId = 4340, Grade = 2 } }
            };
            MobGroupContent.Save(_path, new[] { group }, Array.Empty<MobGroupKey>());

            Assert.True(MobGroupContent.Load(_path).TryGet(new MobGroupKey(Map, -2198004), out var row));
            var ally = Assert.Single(row.Value.Allies);
            Assert.Equal(4340, ally.MonsterId);
            Assert.Equal(2, ally.Grade);
        }

        /// <summary>The three Boulder Biters of 1704: the first two are fought beside a prototype.</summary>
        [Theory]
        [InlineData(161219594L, -1704001L, 4340)]
        [InlineData(161350662L, -1704002L, 4341)]
        public void The_prototype_tests_of_1704_put_a_robot_on_the_player_s_side(long map, long groupId, int robot)
        {
            var groups = MobGroupContent.Load(Jondo.Unity.Launcher.Paths.ContentFile(MobGroupContent.AuthoredFile), _ => { });

            Assert.True(groups.TryGet(new MobGroupKey(map, groupId), out var row));
            Assert.Equal(robot, Assert.Single(row.Value.Allies).MonsterId);
            Assert.DoesNotContain(row.Value.Members, m => m.MonsterId == robot);
        }

        // ─── Who sees a group ───────────────────────────────────────────────────

        [Fact]
        public void A_group_without_a_criterion_is_everybody_s()
        {
            Assert.True(MobSpawnManager.SeenBy(null!, Group(""), Map));
            Assert.True(MobSpawnManager.SeenBy(Session(), Group(""), Map));
        }

        [Fact]
        public void A_group_with_a_criterion_is_nobody_s_without_a_session()
            => Assert.False(MobSpawnManager.SeenBy(null!, Group($"PO={Blessing}"), Map));

        [Fact]
        public void The_blessing_shows_the_group_and_its_marker_hides_it_again()
        {
            var session = Session();
            var group = Group($"PO={Blessing}&PO!{Marker}");

            Assert.False(MobSpawnManager.SeenBy(session, group, Map));   // no blessing

            Hold(session, 1, Blessing, 22);                                 // in its bonus slot
            Assert.True(MobSpawnManager.SeenBy(session, group, Map));

            Hold(session, 2, Marker);                                       // beaten: the marker
            Assert.False(MobSpawnManager.SeenBy(session, group, Map));

            session.State.EquipmentItems.Remove(2);                         // an hour later
            Assert.True(MobSpawnManager.SeenBy(session, group, Map));
        }

        [Fact]
        public void One_character_s_marker_does_not_hide_the_group_from_another()
        {
            var beaten = Session();
            var other = Session();
            var group = Group($"PO={Blessing}&PO!{Marker}");
            Hold(beaten, 1, Blessing); Hold(beaten, 2, Marker);
            Hold(other, 1, Blessing);

            Assert.False(MobSpawnManager.SeenBy(beaten, group, Map));
            Assert.True(MobSpawnManager.SeenBy(other, group, Map));
        }

        [Fact]
        public void A_criterion_names_the_templates_its_PO_conditions_ask_about()
        {
            Assert.True(CriterionActors.Names($"PO={Blessing}&PO!{Marker}", new[] { Marker }));
            Assert.True(CriterionActors.Names($"PO={Blessing}&PO!{Marker}", new[] { Blessing }));
            Assert.False(CriterionActors.Names($"PO={Blessing}&PO!{Marker}", new[] { 23632 }));
            Assert.False(CriterionActors.Names($"Qa=2198", new[] { Marker }));
            Assert.False(CriterionActors.Names("", new[] { Marker }));
        }

        // ─── Markers that wear off ──────────────────────────────────────────────

        [Fact]
        public void A_lifetime_is_read_per_item_and_only_positive()
        {
            var table = ItemLifetimes.Parse(Json(
                "{\"lifetimes\":[{\"item\":23631,\"minutes\":60,\"why\":\"x\"},{\"item\":23632,\"minutes\":0},{\"item\":\"no\",\"minutes\":5},7]}"));
            Assert.Equal(60, table[23631]);
            Assert.False(table.ContainsKey(23632));
            Assert.Single(table);
            Assert.Empty(ItemLifetimes.Parse(Json("{}")));
        }

        [Fact]
        public void A_marker_ends_an_hour_after_it_was_received()
        {
            ItemLifetimes.Use(new Dictionary<int, int> { [Marker] = 60 });
            const long given = 1_800_000_000;
            var marker = new Equipment.Item { Template = Marker, Position = Equipment.Bag };
            marker.Effects.Add(new Equipment.ItemEffect(Equipment.ReceivedOn, given, 0, 0));
            var kept = new Equipment.Item { Template = Blessing, Position = 22 };
            kept.Effects.Add(new Equipment.ItemEffect(Equipment.ReceivedOn, given, 0, 0));

            Assert.True(ItemLifetimes.Any);
            Assert.False(ItemLifetimes.Ended(marker, given + 59 * 60));
            Assert.True(ItemLifetimes.Ended(marker, given + 60 * 60));
            Assert.False(ItemLifetimes.Ended(kept, given + 10 * 3600));
        }

        [Fact]
        public void The_shipped_markers_last_an_hour()
        {
            if (!File.Exists(Jondo.Unity.Launcher.Paths.ContentFile(ItemLifetimes.AuthoredFile))) return;
            ItemLifetimes.Forget();
            foreach (int marker in new[] { 23631, 23632, 23633, 23634, 23636, 23637, 23638, 23639, 23640 })
                Assert.Equal(60, ItemLifetimes.MinutesOf(marker));
            Assert.Equal(0, ItemLifetimes.MinutesOf(Blessing));
        }

        // ─── One blessing at a time ─────────────────────────────────────────────

        private static readonly BlessingRule.Definition Rule =
            new(new HashSet<int> { BlessingType }, new HashSet<int> { 21 });

        [Fact]
        public void The_rule_is_read_from_its_two_lists()
        {
            var rule = BlessingRule.Parse(Json("{\"itemTypes\":[29],\"alterationCategories\":[21,0,\"x\"],\"why\":\"x\"}"));
            Assert.Equal(new[] { 29 }, rule.ItemTypes.ToArray());
            Assert.Equal(new[] { 21 }, rule.AlterationCategories.ToArray());
            Assert.Empty(BlessingRule.Parse(Json("{}")).ItemTypes);
        }

        [Fact]
        public void An_alteration_blessing_is_refused_while_a_blessing_item_is_held()
        {
            Assert.True(BlessingRule.Refuses(Rule, Array.Empty<int>(), new[] { 21 }, new[] { 12, BlessingType }));
            Assert.False(BlessingRule.Refuses(Rule, Array.Empty<int>(), new[] { 21 }, new[] { 12, 203 }));
        }

        [Fact]
        public void A_blessing_item_is_refused_while_another_is_held()
        {
            Assert.True(BlessingRule.Refuses(Rule, new[] { BlessingType }, Array.Empty<int>(), new[] { BlessingType }));
            Assert.False(BlessingRule.Refuses(Rule, new[] { BlessingType }, Array.Empty<int>(), new[] { 203 }));
        }

        [Fact]
        public void What_gives_no_blessing_is_never_refused()
        {
            Assert.False(BlessingRule.Refuses(Rule, new[] { 12 }, new[] { 5 }, new[] { BlessingType }));
            Assert.False(BlessingRule.Refuses(BlessingRule.Definition.None, new[] { BlessingType }, new[] { 21 },
                                              new[] { BlessingType }));
        }

        [Fact]
        public void A_category_under_a_blessing_category_counts()
        {
            Func<int, int, bool> under = (category, ancestor) => category == ancestor || (category, ancestor) == (40, 21);
            Assert.True(BlessingRule.Refuses(Rule, Array.Empty<int>(), new[] { 40 }, new[] { BlessingType }, under));
        }

        [Fact]
        public void The_session_rule_sees_a_blessing_in_the_bag_but_not_the_item_used()
        {
            if (Forgemagic.TemplateOf(Blessing)?.Type != BlessingType) return;   // no item data
            BlessingRule.Use(Rule);
            var session = Session();
            using (SessionContext.Push(session))
            {
                Hold(session, 1, Blessing);
                Assert.False(BlessingRule.Refuses(23598, Array.Empty<int>(), Array.Empty<int>()));
                Assert.True(BlessingRule.Refuses(23598, new[] { BlessingType }, Array.Empty<int>()));
                Assert.False(BlessingRule.Refuses(Blessing, new[] { BlessingType }, Array.Empty<int>()));
            }
        }

        // ─── Scripted fights ────────────────────────────────────────────────────

        [Fact]
        public void A_scripted_fight_reads_its_win_items()
        {
            var fight = NpcFights.Parse(Json(
                "{\"npc\":5848,\"map\":205259777,\"reply\":854321,\"monsters\":[{\"monster\":6421,\"grade\":1}],\"winItems\":[23633]}"));
            Assert.Equal(new[] { 23633 }, fight.WinItems);
            Assert.Empty(NpcFights.Parse(Json("{\"npc\":1,\"map\":2,\"reply\":3,\"monsters\":[]}")).WinItems);
        }
    }
}
