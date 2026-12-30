using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Jondo.Unity.World.Content;
using Xunit;

namespace Jondo.Unity.Tests.Content
{
    /// <summary>
    /// The authored layer for passages between maps.
    /// </summary>
    /// <remarks>
    /// The numbers pinned here are measured, and two of them corrected something this project had
    /// been repeating: a new passage declares skill <b>184</b> and type <b>-1</b>, not the 114 and
    /// 0 that every extracted row carries.
    /// </remarks>
    public class TeleportContentTests : IDisposable
    {
        private readonly string _path = Path.Combine(Path.GetTempPath(),
                                                     "jondo-teleports-" + Guid.NewGuid().ToString("N") + ".json");

        public void Dispose()
        {
            try { File.Delete(_path); } catch (IOException) { }
        }

        private static Passage A(long map = 100, long element = 5, long toMap = 200, int toCell = 300)
            => new Passage
            {
                SourceMapId = map,
                ElementId = element,
                SourceCell = 42,
                GfxId = 1234,
                InteractiveType = TeleportContent.DefaultType,
                SkillId = TeleportContent.DefaultSkill,
                DestinationMapId = toMap,
                DestinationCell = toCell,
            };

        [Fact]
        public void An_actor_owned_passage_keeps_its_owner_when_saved()
        {
            TeleportContent.Save(_path, new[] { new Passage
            {
                SourceMapId = 153880835, ElementId = 806080, NpcId = 4398,
                SourceCell = 430, DestinationMapId = 192416776, DestinationCell = 483,
            } }, Array.Empty<PassageKey>());

            Assert.True(TeleportContent.Load(_path).TryGet(new PassageKey(153880835, 806080), out var row));
            Assert.Equal(4398, row.Value.NpcId);
            Assert.Equal(483, row.Value.DestinationCell);
        }

        [Fact]
        public void A_passage_survives_a_round_trip()
        {
            TeleportContent.Save(_path, new[] { A() with { MarkerSkills = new[] { 361, 339 }, AllowBorderLanding = true } }, Array.Empty<PassageKey>());

            var store = TeleportContent.Load(_path);
            Assert.Equal(1, store.Count);

            Assert.True(store.TryGet(new PassageKey(100, 5), out var row));
            var passage = row.Value;

            Assert.Equal(42, passage.SourceCell);
            Assert.Equal(1234, passage.GfxId);
            Assert.Equal(200, passage.DestinationMapId);
            Assert.Equal(300, passage.DestinationCell);
            Assert.Equal(TeleportContent.DefaultSkill, passage.SkillId);
            Assert.Equal(new[] { 361, 339 }, passage.MarkerSkills);
            Assert.True(passage.AllowBorderLanding);
            Assert.Equal(ContentLayer.Authored, row.From.Layer);
        }

        /// <summary>
        /// The two legs of a passage are two rows, and they have to be: the server keys every route
        /// by (map, element) and has no idea a pair exists.
        /// </summary>
        [Fact]
        public void The_two_legs_are_two_rows()
        {
            var there = A(100, 5, 200, 300);
            var back = A(200, 9, 100, 42);

            TeleportContent.Save(_path, new[] { there, back }, Array.Empty<PassageKey>());

            var store = TeleportContent.Load(_path);
            Assert.Equal(2, store.Count);
            Assert.True(store.Contains(new PassageKey(100, 5)));
            Assert.True(store.Contains(new PassageKey(200, 9)));
        }

        [Fact]
        public void A_tombstone_takes_an_extracted_passage_away()
        {
            TeleportContent.Save(_path, Array.Empty<Passage>(), new[] { new PassageKey(100, 5) });

            var store = TeleportContent.Load(_path);
            Assert.Equal(0, store.Count);
            Assert.Equal(1, store.ErasedCount);
            Assert.Contains(new PassageKey(100, 5), store.ErasedKeys);
        }

        /// <summary>
        /// Skill 184, not 114.
        /// </summary>
        /// <remarks>
        /// Measured three ways that agree: Ankama's world graph uses 184 on 5,629 of 5,719
        /// interactive transitions and 114 on none; across 401 captures 184 shows up on 420
        /// elements and 114 on 23, every one of them a zaap; and in our own traffic, skill 184 is
        /// followed by a map change while 114 is followed by the zaap window. Our emitter was
        /// sending the pair (0, 114), which occurs zero times anywhere real.
        /// </remarks>
        [Theory]
        [InlineData(121637892L, 521353L, 121637890L, 282)]
        [InlineData(121637890L, 521354L, 121634818L, 288)] // by the client's own world graph; it was paired back by guess
        [InlineData(198181888L, 517271L, 199230724L, 246)]
        [InlineData(199230724L, 540750L, 198181888L, 160)]
        public void Obscure_portals_and_Dragoeuf_ladder_are_authored_and_have_walkable_destinations(
            long sourceMap, long element, long expectedMap, int expectedCell)
        {
            var store = TeleportContent.Load(Jondo.Unity.Launcher.Paths.ContentFile(TeleportContent.AuthoredFile));
            Assert.True(store.TryGet(new PassageKey(sourceMap, element), out var row));
            Assert.Equal(expectedMap, row.Value.DestinationMapId);
            Assert.Equal(expectedCell, row.Value.DestinationCell);
            Assert.Equal(TeleportContent.DefaultSkill, row.Value.SkillId);
            Assert.Equal(TeleportContent.DefaultType, row.Value.InteractiveType);

            // Both target maps and their walkable arrival cells are present
            // in the actual client-linked world data, not made-up coordinates.
            if (Jondo.Unity.Server.MapManager.GetMapInfo(expectedMap) == null)
                Jondo.Unity.Server.MapManager.Initialize();
            Assert.NotNull(Jondo.Unity.Server.MapManager.GetMapInfo(expectedMap));
            Assert.True(Jondo.Unity.Server.MapManager.IsCellWalkable(expectedMap, expectedCell));
        }

        [Fact]
        public void A_new_passage_declares_the_skill_that_was_measured()
        {
            Assert.Equal(184, TeleportContent.DefaultSkill);
            Assert.Equal(114, TeleportContent.ExtractedSkill);
            Assert.NotEqual(TeleportContent.DefaultSkill, TeleportContent.ExtractedSkill);

            // Type 0 appears zero times in the 154 types observed. -1 is the common one.
            Assert.Equal(-1, TeleportContent.DefaultType);
        }

        // ─── What it refuses, and what it does not ───────────────────────────────

        [Fact]
        public void A_passage_that_leads_nowhere_is_a_complaint()
        {
            var wrong = A(toMap: 0);
            Assert.Contains(TeleportContent.Complaints(new[] { wrong }),
                            said => said.Contains("nowhere"));
        }

        [Fact]
        public void A_landing_cell_off_the_map_is_a_complaint()
        {
            Assert.NotEmpty(TeleportContent.Complaints(new[] { A(toCell: 9000) }));
            Assert.NotEmpty(TeleportContent.Complaints(new[] { A(toCell: -1) }));
        }

        /// <summary>
        /// Both ends on the same map is legitimate, and there are 12 of them in the extracted set.
        /// An editor that complained about it would be refusing real content for looking odd.
        /// </summary>
        [Fact]
        public void A_passage_within_one_map_is_not_a_complaint()
            => Assert.Empty(TeleportContent.Complaints(new[] { A(100, 5, 100, 300) }));

        [Fact]
        public void A_good_passage_draws_no_complaint()
            => Assert.Empty(TeleportContent.Complaints(new[] { A() }));

        // ─── Not being there ─────────────────────────────────────────────────────

        [Fact]
        public void A_missing_file_loads_as_nothing()
            => Assert.Equal(0, TeleportContent.Load(Path.Combine(Path.GetTempPath(), "no-such.json")).Count);

        [Fact]
        public void A_file_that_is_not_json_is_reported_and_not_thrown()
        {
            File.WriteAllText(_path, "{ this is not json");

            string complaint = "";
            var store = TeleportContent.Load(_path, said => complaint = said);

            Assert.Equal(0, store.Count);
            Assert.NotEqual("", complaint);
        }

        [Fact]
        public void A_file_without_a_passages_array_is_reported()
        {
            File.WriteAllText(_path, """{"other":[]}""");
            string complaint = "";
            TeleportContent.Load(_path, said => complaint = said);
            Assert.Contains("passages", complaint);
        }

        [Fact]
        public void Rows_on_one_element_with_their_criteria_are_kept_as_alternatives_and_saved_back()
        {
            TeleportContent.Save(_path, new[]
            {
                A(toMap: 201) with { Criterion = "Qa=1&Qo<2" },
                A(toMap: 202) with { Criterion = "Qa=1&Qo>2" },
            }, Array.Empty<PassageKey>());

            Assert.True(TeleportContent.Load(_path).TryGet(new PassageKey(100, 5), out var row));
            Assert.Equal(201, row.Value.DestinationMapId);
            Assert.Equal(new long[] { 202 }, row.Value.Alternatives!.Select(p => p.DestinationMapId));

            // The editor saves what it loaded: both rows come back.
            TeleportContent.Save(_path, new[] { row.Value }, Array.Empty<PassageKey>());
            Assert.True(TeleportContent.Load(_path).TryGet(new PassageKey(100, 5), out var again));
            Assert.Equal(new long[] { 201, 202 },
                new[] { again.Value.DestinationMapId }.Concat(again.Value.Alternatives!.Select(p => p.DestinationMapId)).OrderBy(m => m));
        }

        /// <summary>
        /// A row without a criterion is lost when another follows it on the same element: the stairs of
        /// Pandala's receptacle, which two quests send elsewhere, led nobody else anywhere.
        /// </summary>
        [Fact]
        public void Rows_that_share_an_element_all_have_a_criterion()
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(Jondo.Unity.Launcher.Paths.ContentFile(TeleportContent.AuthoredFile)));
            var shared = doc.RootElement.GetProperty("passages").EnumerateArray()
                .GroupBy(row => (Map: row.GetProperty("map").GetInt64(), Element: row.GetProperty("element").GetInt64()))
                .Where(rows => rows.Count() > 1);
            Assert.Empty(shared.Where(rows => rows.Any(row => !row.TryGetProperty("criterion", out _))).Select(rows => rows.Key));
        }

        [Fact]
        public void Saving_preserves_comments_unknown_fields_and_alternative_order()
        {
            File.WriteAllText(_path, """
                {
                  "_comment": ["keep this"],
                  "futureRoot": {"version": 2},
                  "passages": [
                    {"map":100,"element":5,"cell":42,"type":-1,"skill":184,"toMap":201,"toCell":300,"criterion":"Qa=1","why":"first","future":{"a":1}},
                    {"map":100,"element":5,"cell":42,"type":-1,"skill":184,"toMap":202,"toCell":300,"criterion":"Qa=2","why":"second"}
                  ]
                }
                """);

            var store = TeleportContent.Load(_path);
            Assert.True(store.TryGet(new PassageKey(100, 5), out var row));
            TeleportContent.Save(_path, new[] { row.Value with { DestinationMapId = 203 } }, Array.Empty<PassageKey>());

            using var document = JsonDocument.Parse(File.ReadAllText(_path));
            var root = document.RootElement;
            Assert.Equal("keep this", root.GetProperty("_comment")[0].GetString());
            Assert.Equal(2, root.GetProperty("futureRoot").GetProperty("version").GetInt32());
            var passages = root.GetProperty("passages");
            Assert.Equal(203, passages[0].GetProperty("toMap").GetInt32());
            Assert.Equal("first", passages[0].GetProperty("why").GetString());
            Assert.Equal(1, passages[0].GetProperty("future").GetProperty("a").GetInt32());
            Assert.Equal(202, passages[1].GetProperty("toMap").GetInt32());
            Assert.Equal("second", passages[1].GetProperty("why").GetString());
        }

        [Fact]
        public void Saving_does_not_replace_an_unreadable_or_ambiguous_file()
        {
            const string invalid = "{ not json";
            File.WriteAllText(_path, invalid);
            Assert.ThrowsAny<JsonException>(() => TeleportContent.Save(_path, new[] { A() }, Array.Empty<PassageKey>()));
            Assert.Equal(invalid, File.ReadAllText(_path));

            const string duplicate = """{"passages":[{"map":100,"element":5},{"map":100,"element":5}]}""";
            File.WriteAllText(_path, duplicate);
            Assert.Throws<InvalidDataException>(() => TeleportContent.Save(_path, new[] { A() }, Array.Empty<PassageKey>()));
            Assert.Equal(duplicate, File.ReadAllText(_path));

            const string invalidField = """{"passages":[{"map":100,"element":5,"toCell":"not a cell"}]}""";
            File.WriteAllText(_path, invalidField);
            Assert.Throws<InvalidDataException>(() => TeleportContent.Save(_path, new[] { A() }, Array.Empty<PassageKey>()));
            Assert.Equal(invalidField, File.ReadAllText(_path));
        }

        [Fact]
        public void A_conflict_detected_before_replacement_does_not_overwrite_the_file()
        {
            TeleportContent.Save(_path, new[] { A() }, Array.Empty<PassageKey>());
            string before = File.ReadAllText(_path);

            Assert.Throws<IOException>(() => TeleportContent.Save(_path, new[] { A(toMap: 300) },
                Array.Empty<PassageKey>(), beforeReplace: () => throw new IOException("changed")));

            Assert.Equal(before, File.ReadAllText(_path));
        }

        [Fact]
        public void The_file_it_writes_can_be_read_by_a_person()
        {
            TeleportContent.Save(_path, new[] { A() }, new[] { new PassageKey(7, 8) });

            string written = File.ReadAllText(_path);
            Assert.Contains("_comment", written);
            Assert.Contains("\"toMap\": 200", written);
            Assert.Contains("\"remove\": true", written);
        }
    }
}
