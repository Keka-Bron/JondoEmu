using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using Jondo.Unity.Studio.Pages;
using Jondo.Unity.Launcher;
using Jondo.Unity.World.Content;
using Xunit;

namespace Jondo.Unity.Tests.Content
{
    public sealed class NpcSpawnEditingTests : IDisposable
    {
        private readonly string _folder = Path.Combine(Environment.CurrentDirectory, "npc-edit-" + Guid.NewGuid().ToString("N"));
        private string Pathname => Path.Combine(_folder, "spawns.json");
        private static NpcSpawnKey Key(int cell) => new NpcSpawnKey(1, 2, cell);
        private static NpcSpawn Spawn(int cell, string criterion) => new NpcSpawn
        {
            MapId = 1, NpcId = 2, Cell = cell, Orientation = 1, Criterion = criterion,
        };
        private void Write(string json)
        {
            Directory.CreateDirectory(_folder);
            File.WriteAllText(Pathname, json);
        }
        public void Dispose()
        {
            if (Directory.Exists(_folder)) Directory.Delete(_folder, true);
        }

        [Fact]
        public void Delta_detects_criterion_only_changes_including_clearing_inherited_condition()
        {
            var floor = new Dictionary<NpcSpawnKey, NpcSpawn> { [Key(3)] = Spawn(3, "Qa=10") };
            var wanted = new Dictionary<NpcSpawnKey, NpcSpawn> { [Key(3)] = Spawn(3, "") };
            var (rows, removed) = NpcSpawnContent.Delta(floor, wanted);
            Assert.Empty(removed);
            Assert.Single(rows);
            NpcSpawnContent.Save(Pathname, rows, removed);
            using var json = JsonDocument.Parse(File.ReadAllText(Pathname));
            Assert.Equal("", json.RootElement.GetProperty("spawns")[0].GetProperty("criterion").GetString());
        }

        [Fact]
        public void Placing_on_an_existing_key_keeps_its_criterion_and_orientation()
        {
            var existing = new NpcSpawn { MapId = 1, NpcId = 2, Cell = 3, Orientation = 6, Criterion = "Qa=10" };
            var wanted = new Dictionary<NpcSpawnKey, NpcSpawn> { [Key(3)] = existing };

            Assert.False(NpcPlacementsPage.TryPut(wanted, 2, 1, 3, 1));
            Assert.Single(wanted);
            Assert.Equal("Qa=10", wanted[Key(3)].Criterion);
            Assert.Equal(6, wanted[Key(3)].Orientation);
            Assert.True(NpcPlacementsPage.TryPut(wanted, 2, 1, 4, 1));
            Assert.Equal(2, wanted.Count);
        }

        [Fact]
        public void Unrelated_edit_preserves_metadata_and_duplicate_criteria()
        {
            Write("""
                {"_comment":["keep"],"extension":{"x":1},"spawns":[
                  {"map":1,"npc":2,"cell":3,"criterion":"Qa=1","why":"first"},
                  {"map":1,"npc":2,"cell":3,"criterion":"Qf=1","why":"second"},
                  {"map":1,"npc":2,"cell":4,"criterion":"Qa=4","why":"reason","extra":42}
                ]}
                """);
            NpcSpawnContent.SaveChanges(Pathname,
                new Dictionary<NpcSpawnKey, NpcSpawn?> { [Key(4)] = Spawn(4, "Qf=4") },
                new HashSet<NpcSpawnKey>());
            using var json = JsonDocument.Parse(File.ReadAllText(Pathname));
            var root = json.RootElement;
            Assert.Equal("keep", root.GetProperty("_comment")[0].GetString());
            Assert.Equal(1, root.GetProperty("extension").GetProperty("x").GetInt32());
            var rows = root.GetProperty("spawns");
            Assert.Equal(3, rows.GetArrayLength());
            Assert.Equal("first", rows[0].GetProperty("why").GetString());
            Assert.Equal("second", rows[1].GetProperty("why").GetString());
            Assert.Equal("reason", rows[2].GetProperty("why").GetString());
            Assert.Equal(42, rows[2].GetProperty("extra").GetInt32());
            Assert.Equal("(Qa=1)|(Qf=1)", NpcSpawnContent.Load(null, Pathname).TryGet(Key(3), out var row) ? row.Value.Criterion : null);
        }

        [Fact]
        public void Moving_duplicates_preserves_each_condition_and_explanation()
        {
            Write("""
                {"spawns":[{"map":1,"npc":2,"cell":3,"criterion":"Qa=1","why":"a"},
                {"map":1,"npc":2,"cell":3,"criterion":"Qf=1","why":"b"}]}
                """);
            NpcSpawnContent.SaveChanges(Pathname,
                new Dictionary<NpcSpawnKey, NpcSpawn?> { [Key(3)] = null, [Key(4)] = Spawn(4, "(Qa=1)|(Qf=1)") },
                new HashSet<NpcSpawnKey> { Key(3) },
                new Dictionary<NpcSpawnKey, NpcSpawnKey> { [Key(3)] = Key(4) });
            using var doc = JsonDocument.Parse(File.ReadAllText(Pathname));
            var entries = doc.RootElement.GetProperty("spawns");
            Assert.Equal(3, entries.GetArrayLength());
            Assert.Equal("a", entries[1].GetProperty("why").GetString());
            Assert.Equal("b", entries[2].GetProperty("why").GetString());
            var store = NpcSpawnContent.Load(null, Pathname);
            Assert.True(store.TryGet(Key(4), out var row));
            Assert.Equal("(Qa=1)|(Qf=1)", row.Value.Criterion);
        }

        [Fact]
        public void Moving_an_authored_row_preserves_its_explanation_and_unknown_fields()
        {
            Write("""{"spawns":[{"map":1,"npc":2,"cell":3,"orientation":5,"criterion":"Qa=1","why":"reason","extra":{"note":"keep"}}]}""");
            NpcSpawnContent.SaveChanges(Pathname,
                new Dictionary<NpcSpawnKey, NpcSpawn?> { [Key(3)] = null, [Key(4)] = Spawn(4, "Qa=1") },
                new HashSet<NpcSpawnKey>(),
                new Dictionary<NpcSpawnKey, NpcSpawnKey> { [Key(3)] = Key(4) });
            using var doc = JsonDocument.Parse(File.ReadAllText(Pathname));
            var row = doc.RootElement.GetProperty("spawns")[0];
            Assert.Equal(4, row.GetProperty("cell").GetInt32());
            Assert.Equal("Qa=1", row.GetProperty("criterion").GetString());
            Assert.Equal("reason", row.GetProperty("why").GetString());
            Assert.Equal("keep", row.GetProperty("extra").GetProperty("note").GetString());
        }

        [Fact]
        public void Invalid_json_and_ambiguous_duplicate_edits_do_not_overwrite()
        {
            Write("{broken");
            Assert.ThrowsAny<JsonException>(() => NpcSpawnContent.SaveChanges(Pathname,
                new Dictionary<NpcSpawnKey, NpcSpawn?>(), new HashSet<NpcSpawnKey>()));
            Assert.Equal("{broken", File.ReadAllText(Pathname));
            const string duplicates = """{"spawns":[{"map":1,"npc":2,"cell":3,"criterion":"Qa=1"},{"map":1,"npc":2,"cell":3,"criterion":"Qf=1"}]}""";
            Write(duplicates);
            Assert.Throws<InvalidDataException>(() => NpcSpawnContent.SaveChanges(Pathname,
                new Dictionary<NpcSpawnKey, NpcSpawn?> { [Key(3)] = Spawn(3, "Qa=2") },
                new HashSet<NpcSpawnKey>()));
            Assert.Equal(duplicates, File.ReadAllText(Pathname));
        }

        [Fact]
        public void Replace_guard_can_abort_after_serialization_without_overwriting()
        {
            const string original = """{"spawns":[]}""";
            Write(original);
            Assert.Throws<IOException>(() => NpcSpawnContent.SaveChanges(Pathname,
                new Dictionary<NpcSpawnKey, NpcSpawn?> { [Key(3)] = Spawn(3, "Qa=1") },
                new HashSet<NpcSpawnKey>(), beforeReplace: () => throw new IOException("changed")));
            Assert.Equal(original, File.ReadAllText(Pathname));
            Assert.Single(Directory.GetFiles(_folder));
        }

        [Fact]
        public void Missing_authored_file_is_not_recreated_by_edits()
        {
            Directory.CreateDirectory(_folder);
            Assert.Throws<FileNotFoundException>(() => NpcSpawnContent.SaveChanges(Pathname,
                new Dictionary<NpcSpawnKey, NpcSpawn?> { [Key(3)] = Spawn(3, "Qa=1") },
                new HashSet<NpcSpawnKey>()));
            Assert.False(File.Exists(Pathname));
        }

        [Fact]
        public void Malformed_placement_rows_are_not_accepted_as_an_editable_floor()
        {
            Write("""{"spawns":[{"map":1,"npc":2}]}""");
            Assert.Throws<InvalidDataException>(() =>
                NpcPlacementsPage.ValidateRows(Pathname, "spawns", "map", "cell"));
            Write("""{"spawns":{}}""");
            Assert.Throws<InvalidOperationException>(() =>
                NpcPlacementsPage.ValidateRows(Pathname, "spawns", "map", "cell"));
        }

        [Fact]
        public void Current_placement_files_pass_the_editors_validation()
        {
            NpcPlacementsPage.ValidateRows(Paths.ContentFile(NpcSpawnContent.AuthoredFile), "spawns", "map", "cell");
            NpcPlacementsPage.ValidateRows(Paths.WorldNpcsJson, "npcs", "mapa", "casilla");
            NpcPlacementsPage.ValidateRows(Paths.WorldNpcsDerivedJson, "spawns", "map", "cell");
            Assert.NotEmpty(NpcPlacementsPage.ValidateOfficialRows(Paths.ContentFile(NpcSpawnContent.OfficialFile)));
        }

    }
}
