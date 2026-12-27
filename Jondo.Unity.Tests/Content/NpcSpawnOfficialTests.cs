using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Jondo.Unity.World.Content;
using Xunit;

namespace Jondo.Unity.Tests.Content
{
    /// <summary>
    /// The official layer, <c>content/npcs/official.json</c>: the NPCs the official server listed
    /// on a map's contents (packet captures of walks through the world), with their cell and facing.
    /// On a listed map it is the whole truth: guessed, derived and hand-placed rows that it does not
    /// hold are taken out, and the listed ones are put exactly as given.
    /// </summary>
    public class NpcSpawnOfficialTests : IDisposable
    {
        private readonly string _folder;

        public NpcSpawnOfficialTests()
        {
            _folder = Path.Combine(Path.GetTempPath(), "jondo-tests-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_folder);
        }

        public void Dispose()
        {
            try { Directory.Delete(_folder, recursive: true); } catch (IOException) { }
        }

        private string Write(string name, string json)
        {
            string path = Path.Combine(_folder, name);
            File.WriteAllText(path, json);
            return path;
        }

        [Fact]
        public void A_listed_map_holds_exactly_the_official_rows()
        {
            string derived = Write("derived.json", "{\"spawns\":[{\"map\":1,\"npc\":7,\"cell\":100},{\"map\":2,\"npc\":8,\"cell\":50}]}");
            string authored = Write("authored.json", "{\"spawns\":[{\"map\":1,\"npc\":9,\"cell\":218,\"orientation\":1}]}");
            string official = Write("official.json",
                "{\"maps\":[{\"map\":1,\"spawns\":[{\"npc\":9,\"cell\":330,\"orientation\":1},{\"npc\":10,\"cell\":343,\"orientation\":3,\"criterion\":\"Qa=1918\"}]}]}");

            var store = NpcSpawnContent.Load(null, authored, null, derived, official);

            var onMap1 = store.Rows.Where(r => r.Key.MapId == 1).Select(r => r.Key).ToList();
            Assert.Equal(2, onMap1.Count);
            Assert.True(store.TryGet(new NpcSpawnKey(1, 9, 330), out var moved));
            Assert.Equal(ContentLayer.Authored, moved.From.Layer);
            Assert.True(store.TryGet(new NpcSpawnKey(1, 10, 343), out var gated));
            Assert.Equal(3, gated.Value.Orientation);
            Assert.Equal("Qa=1918", gated.Value.Criterion);
            Assert.False(store.Contains(new NpcSpawnKey(1, 7, 100)));   // derived guess, not shown
            Assert.False(store.Contains(new NpcSpawnKey(1, 9, 218)));   // hand-placed cell, superseded

            Assert.True(store.Contains(new NpcSpawnKey(2, 8, 50)));     // an unlisted map is untouched
        }

        [Fact]
        public void An_npc_with_a_newer_id_takes_the_place_of_the_old_one_where_the_world_has_him()
        {
            string authored = Write("authored.json", "{\"spawns\":[{\"map\":2,\"npc\":9,\"replacedBy\":90,\"cell\":50}]}");
            string official = Write("official.json",
                "{\"maps\":[{\"map\":1,\"spawns\":[{\"npc\":9,\"replacedBy\":90,\"cell\":330},{\"npc\":10,\"cell\":343}]}]}");

            var store = NpcSpawnContent.Load(null, authored, null, null, official);

            foreach (var key in new[] { new NpcSpawnKey(1, 9, 330), new NpcSpawnKey(2, 9, 50) })
            {
                Assert.True(store.TryGet(key, out var row));
                Assert.Equal(90, row.Value.NpcIn(new HashSet<long> { 9, 10, 90 }));
                Assert.Equal(9, row.Value.NpcIn(new HashSet<long> { 9, 10 }));
            }
            Assert.True(store.TryGet(new NpcSpawnKey(1, 10, 343), out var other));
            Assert.Equal(10, other.Value.NpcIn(new HashSet<long> { 9, 10, 90 }));
        }

        [Fact]
        public void Repeated_map_sees_new_quest_rows_and_removes_superseded_cells()
        {
            string official = Write("official.json", """
                {"maps":[
                  {"map":4,"spawns":[{"npc":11,"cell":100,"criterion":"Qa=7"},{"npc":12,"cell":200}]},
                  {"map":5,"spawns":[{"npc":12,"cell":200}]},
                  {"map":4,"spawns":[{"npc":11,"cell":101,"kept":"authored"},{"npc":12,"cell":201}]}
                ]}
                """);

            var store = NpcSpawnContent.Load(null, null, officialPath: official);

            Assert.Equal(3, store.Count);
            Assert.True(store.TryGet(new NpcSpawnKey(4, 11, 100), out var quest));
            Assert.Equal("Qa=7", quest.Value.Criterion);
            Assert.True(store.Contains(new NpcSpawnKey(4, 12, 201)));
            Assert.True(store.Contains(new NpcSpawnKey(5, 12, 200)));
            Assert.Equal(new NpcSpawnKey(4, 12, 200), Assert.Single(store.ErasedKeys));
        }

        [Fact]
        public void A_listed_map_with_no_npcs_is_emptied()
        {
            string derived = Write("derived.json", "{\"spawns\":[{\"map\":3,\"npc\":7,\"cell\":100}]}");
            string official = Write("official.json", "{\"maps\":[{\"map\":3,\"spawns\":[]}]}");

            var store = NpcSpawnContent.Load(null, null, null, derived, official);

            Assert.DoesNotContain(store.Rows, r => r.Key.MapId == 3);
        }

        [Fact]
        public void A_hand_placed_npc_behind_an_event_stays_on_a_listed_map()
        {
            // The captures were walked outside the yearly events: the event's NPC was not there to see.
            string authored = Write("authored.json",
                "{\"spawns\":[{\"map\":4,\"npc\":11,\"cell\":275,\"criterion\":\"Sc=90001\"},{\"map\":4,\"npc\":12,\"cell\":200}]}");
            string official = Write("official.json", "{\"maps\":[{\"map\":4,\"spawns\":[]}]}");

            var store = NpcSpawnContent.Load(null, authored, null, null, official);

            Assert.True(store.TryGet(new NpcSpawnKey(4, 11, 275), out var boatman));
            Assert.Equal("Sc=90001", boatman.Value.Criterion);
            Assert.False(store.Contains(new NpcSpawnKey(4, 12, 200)));
        }

        [Fact]
        public void A_hand_placed_npc_for_one_quest_step_stays_on_a_listed_map()
        {
            // The walking character was not on that step of the quest, so the NPC was not listed.
            string authored = Write("authored.json",
                "{\"spawns\":[{\"map\":4,\"npc\":11,\"cell\":289,\"criterion\":\"Qa=7&Qo>3&Qo<6\"}," +
                "{\"map\":4,\"npc\":12,\"cell\":200,\"criterion\":\"PL>50\"}," +
                "{\"map\":4,\"npc\":13,\"cell\":300,\"criterion\":\"Qa!9\"}]}");
            string official = Write("official.json",
                "{\"maps\":[{\"map\":4,\"spawns\":[{\"npc\":13,\"cell\":350}]}]}");

            var store = NpcSpawnContent.Load(null, authored, null, null, official);

            Assert.True(store.TryGet(new NpcSpawnKey(4, 11, 289), out var helper));
            Assert.Equal("Qa=7&Qo>3&Qo<6", helper.Value.Criterion);
            Assert.False(store.Contains(new NpcSpawnKey(4, 12, 200)));
            // The official map lists npc 13 elsewhere: its cell wins, no second copy.
            Assert.False(store.Contains(new NpcSpawnKey(4, 13, 300)));
            Assert.True(store.Contains(new NpcSpawnKey(4, 13, 350)));
        }

        [Fact]
        public void A_copied_row_gives_way_to_the_quest_step_written_by_hand()
        {
            // "kept" is what was known when the list was made, not something the capture saw.
            string authored = Write("authored.json",
                "{\"spawns\":[{\"map\":4,\"npc\":11,\"cell\":354,\"orientation\":3,\"criterion\":\"Qa=7&Ue=-9\"}," +
                "{\"map\":4,\"npc\":12,\"cell\":200}]}");
            string official = Write("official.json",
                "{\"maps\":[{\"map\":4,\"spawns\":[{\"npc\":11,\"cell\":287,\"criterion\":\"Qa=7\",\"kept\":\"authored\"}," +
                "{\"npc\":12,\"cell\":250,\"criterion\":\"Qa=8\",\"kept\":\"authored\"}]}]}");

            var store = NpcSpawnContent.Load(null, authored, null, null, official);

            Assert.True(store.TryGet(new NpcSpawnKey(4, 11, 354), out var called));
            Assert.Equal("Qa=7&Ue=-9", called.Value.Criterion);
            Assert.False(store.Contains(new NpcSpawnKey(4, 11, 287)));
            // A placement that names no step of a quest says nothing the copy does not.
            Assert.True(store.Contains(new NpcSpawnKey(4, 12, 250)));
            Assert.False(store.Contains(new NpcSpawnKey(4, 12, 200)));
        }

        /// <summary>The shipped Mistigris on the Sramvil cliff, on a map the official layer lists.</summary>
        [Fact]
        public void Mistigris_on_the_cliff_survives_the_official_layer()
        {
            var store = NpcSpawnContent.Load(null, Jondo.Unity.Launcher.Paths.ContentFile(NpcSpawnContent.AuthoredFile), null, null,
                Jondo.Unity.Launcher.Paths.ContentFile(NpcSpawnContent.OfficialFile));

            Assert.True(store.Contains(new NpcSpawnKey(87818757, 2769, 289)));
        }

        /// <summary>The shipped Kwismas boatman in Madrestam's port, on a map the official layer lists.</summary>
        [Fact]
        public void The_kwismas_boatman_survives_the_official_layer()
        {
            var store = NpcSpawnContent.Load(null, Jondo.Unity.Launcher.Paths.ContentFile(NpcSpawnContent.AuthoredFile), null, null,
                Jondo.Unity.Launcher.Paths.ContentFile(NpcSpawnContent.OfficialFile));

            Assert.True(store.TryGet(new NpcSpawnKey(68420097, 795, 275), out var boatman));
            Assert.Equal("Sc=90001", boatman.Value.Criterion);
        }

        [Fact]
        public void Only_the_authored_layer_overrides()
        {
            var store = new ContentStore<NpcSpawnKey, NpcSpawn>();
            Assert.Throws<InvalidOperationException>(() =>
                store.Override(new NpcSpawnKey(1, 1, 1), new NpcSpawn(), Origin.Base("x")));
        }

        /// <summary>
        /// The shipped file: the two tower concierges stand on the cells the official server showed
        /// (Bonta 330, Brâkmar 283), not on the cells inferred from a guide (218, 297).
        /// </summary>
        [Theory]
        [InlineData(213910026L, 4056, 330)]
        [InlineData(215744780L, 4055, 283)]
        public void The_shipped_file_places_the_measured_cells(long map, int npc, int cell)
        {
            string root = Jondo.Unity.Launcher.Paths.ContentFile(NpcSpawnContent.OfficialFile);
            Assert.True(File.Exists(root));

            var store = NpcSpawnContent.Load(null, null, null, null, root);

            Assert.True(store.Contains(new NpcSpawnKey(map, npc, cell)));
        }

        /// <summary>
        /// «C'est pour ta pomme» (1971) at [7,-10]: three apple thieves around their cart, as the
        /// official game shows them (421 left of it, 437 against its crate, 478 in front), all the
        /// client's one «Ladrón de manzanas» template, and no longer one alone behind the trees (287).
        /// </summary>
        [Fact]
        public void The_three_apple_thieves_stand_around_their_cart()
        {
            var store = NpcSpawnContent.Load(null, Jondo.Unity.Launcher.Paths.ContentFile(NpcSpawnContent.AuthoredFile), null, null,
                Jondo.Unity.Launcher.Paths.ContentFile(NpcSpawnContent.OfficialFile));

            var thieves = store.Rows.Where(r => r.Key.MapId == 190580740 && r.Key.NpcId == 4472)
                                    .Select(r => r.Key.Cell).OrderBy(c => c).ToArray();
            Assert.Equal(new[] { 421, 437, 478 }, thieves);
            Assert.True(store.TryGet(new NpcSpawnKey(190580740, 4472, 437), out var second));
            Assert.Equal("Qa=1971&Qo<14171", second.Value.Criterion);
        }
    }
}
