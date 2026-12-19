using System.Text.Json.Nodes;
using Jondo.Unity.Studio.Data;
using Jondo.Unity.Server.Managers;
using Xunit;

namespace Jondo.Unity.Tests.Studio;

public sealed class DungeonEditorDataTests
{
    private sealed class Files : IDisposable
    {
        private readonly string _directory = Path.Combine(Environment.CurrentDirectory, "dungeon-test-" + Guid.NewGuid().ToString("N"));
        public string Base => Path.Combine(_directory, "base.json");
        public string Authored => Path.Combine(_directory, "authored.json");
        public string Exits => Path.Combine(_directory, "exits.json");

        public Files()
        {
            Directory.CreateDirectory(_directory);
            File.WriteAllText(Base, """{"1":{"name":"One","rooms":[10,11],"entrance":8,"exit":9,"unknown":{"kept":true}},"2":{"name":"Two","rooms":[20]}}""");
            File.WriteAllText(Authored, """{"_comment":"keep","2":{"name":"Authored","rooms":[21],"custom":42,"other":{"nullValue":null}}}""");
            File.WriteAllText(Exits, """{"_comment":"keep","exits":[{"dungeon":1,"bossRoom":11,"room":12,"cell":10,"npc":5,"replies":[8],"extra":{"kept":true,"nullValue":null}},{"dungeon":2,"bossRoom":21,"room":22,"cell":20}]}""");
        }

        public DungeonEditorData Open() => new(Base, Authored, Exits);
        public void Dispose() => Directory.Delete(_directory, true);
    }

    private static JsonObject Object(string json) => (JsonObject)JsonNode.Parse(json)!;

    [Fact]
    public void Catalogue_edits_write_only_changed_fields_not_derived_defaults()
    {
        using var files = new Files();
        string baseBefore = File.ReadAllText(files.Base), exitsBefore = File.ReadAllText(files.Exits);
        var editor = files.Open();
        Assert.Equal("Authored", editor.Dungeon(2)["name"]!.GetValue<string>());
        editor.SaveDungeon(1, Object("""{"name":"Changed"}"""));
        var root = Object(File.ReadAllText(files.Authored));
        Assert.Equal("keep", root["_comment"]!.GetValue<string>());
        Assert.Equal(42, root["2"]!["custom"]!.GetValue<int>());
        Assert.Null(root["1"]);
        var patch = root["_overrides"]!["1"]!.AsObject();
        Assert.Single(patch);
        Assert.Equal("Changed", patch["name"]!.GetValue<string>());
        Assert.Null(patch["rooms"]);
        Assert.Null(patch["door"]);
        var runtime = DungeonManager.ReadSnapshot(files.Base, files.Authored)[1];
        Assert.False(runtime.Authored);
        Assert.Equal("Changed", runtime.Name);
        Assert.Equal(new long[] { 10, 11 }, runtime.Rooms);
        Assert.Equal(baseBefore, File.ReadAllText(files.Base));
        Assert.Equal(exitsBefore, File.ReadAllText(files.Exits));
    }

    [Fact]
    public void Sparse_null_removes_an_optional_base_field_for_the_server()
    {
        using var files = new Files();
        var editor = files.Open();
        editor.SaveDungeon(1, Object("""{"entrance":null}"""));
        var patch = Object(File.ReadAllText(files.Authored))["_overrides"]!["1"]!.AsObject();
        Assert.True(patch.ContainsKey("entrance"));
        Assert.Null(patch["entrance"]);
        var runtime = DungeonManager.ReadSnapshot(files.Base, files.Authored)[1];
        Assert.Equal(0, runtime.EntranceMapId);
        Assert.Equal(9, runtime.ExitMapId);
    }

    [Fact]
    public void Sparse_override_tracks_new_base_defaults_and_preserves_existing_metadata()
    {
        using var files = new Files();
        File.WriteAllText(files.Authored, """{"_comment":"keep","_overrides":{"_note":"keep","1":{"exit":10,"metadata":{"unknown":null}}},"2":{"name":"Authored","rooms":[21]}}""");
        var editor = files.Open();
        editor.SaveDungeon(1, Object("""{"name":"Changed"}"""));
        var patch = Object(File.ReadAllText(files.Authored))["_overrides"]!["1"]!.AsObject();
        Assert.Equal(10, patch["exit"]!.GetValue<int>());
        Assert.True(patch["metadata"]!.AsObject().ContainsKey("unknown"));
        Assert.False(patch.ContainsKey("rooms"));
        File.WriteAllText(files.Base, """{"1":{"name":"One","rooms":[10,11,12],"entrance":8,"exit":9,"keyring":1},"2":{"name":"Two","rooms":[20]}}""");
        var reloaded = files.Open();
        Assert.Equal(3, reloaded.Dungeon(1)["rooms"]!.AsArray().Count);
        Assert.Equal(1, reloaded.Dungeon(1)["keyring"]!.GetValue<int>());
        Assert.Equal("Changed", reloaded.Dungeon(1)["name"]!.GetValue<string>());
        reloaded.SaveDungeon(1, Object("""{"exit":9}"""));
        patch = Object(File.ReadAllText(files.Authored))["_overrides"]!["1"]!.AsObject();
        Assert.False(patch.ContainsKey("exit"));
        Assert.True(patch.ContainsKey("metadata"));
    }

    [Fact]
    public void Sparse_editor_rejects_fields_the_server_only_reads_from_whole_records()
    {
        using var files = new Files();
        string before = File.ReadAllText(files.Authored);
        var editor = files.Open();
        Assert.Throws<InvalidDataException>(() => editor.SaveDungeon(1, Object("""{"door":1}""")));
        Assert.Equal(before, File.ReadAllText(files.Authored));
    }

    [Fact]
    public void Studio_keeps_sparse_ids_of_another_catalogue_without_rewriting_content()
    {
        // One content tree for every client: La Source's patches are there for a 3.8 catalogue.
        using var files = new Files();
        string content = """{"_overrides":{"999":{"name":"Missing"}},"2":{"name":"Authored","rooms":[21]}}""";
        File.WriteAllText(files.Authored, content);
        var editor = files.Open();
        Assert.DoesNotContain(999, editor.DungeonIds);
        Assert.Equal(content, File.ReadAllText(files.Authored));
        editor.SaveDungeon(1, Object("""{"name":"Changed"}"""));
        var root = Object(File.ReadAllText(files.Authored));
        Assert.Equal("Missing", root["_overrides"]!["999"]!["name"]!.GetValue<string>());

        File.WriteAllText(files.Authored, """{"_overrides":{"999":{"door":1}}}""");
        Assert.Throws<InvalidDataException>(() => files.Open());
    }

    [Fact]
    public void Authored_and_new_dungeons_can_be_saved_without_touching_base()
    {
        using var files = new Files();
        string before = File.ReadAllText(files.Base);
        var editor = files.Open();
        editor.SaveDungeon(2, Object("""{"name":"Edited"}"""));
        editor.SaveDungeon(2, editor.Dungeon(2));
        editor.SaveDungeon(3, Object("""{"name":"New","rooms":[30],"door":1}"""));
        var rows = Object(File.ReadAllText(files.Authored));
        Assert.Equal(42, rows["2"]!["custom"]!.GetValue<int>());
        Assert.Equal(21, rows["2"]!["rooms"]![0]!.GetValue<int>());
        Assert.True(rows["2"]!["other"]!.AsObject().ContainsKey("nullValue"));
        Assert.Equal("New", rows["3"]!["name"]!.GetValue<string>());
        Assert.Equal(before, File.ReadAllText(files.Base));
    }

    [Fact]
    public void Structured_field_edits_can_remove_nested_values()
    {
        using var files = new Files();
        File.WriteAllText(files.Authored, """{"2":{"name":"Authored","rooms":[21],"roster":{"21":[10],"22":[11]}}}""");
        var editor = files.Open();
        var draft = new DungeonRecordDraft(editor.Dungeon(2), true);
        draft.Set("roster", """{"21":[12]}""");
        editor.SaveDungeon(2, draft.Build());
        var roster = Object(File.ReadAllText(files.Authored))["2"]!["roster"]!.AsObject();
        Assert.False(roster.ContainsKey("22"));
        Assert.Equal(12, roster["21"]![0]!.GetValue<int>());
    }

    [Fact]
    public void Roster_edits_to_catalogue_rooms_survive_save_and_reload()
    {
        using var files = new Files();
        File.WriteAllText(files.Base, """{"1":{"name":"One","rooms":[10,11],"roster":{"10":[7],"11":[8]}},"2":{"name":"Two","rooms":[20]}}""");
        var editor = files.Open();
        var draft = new DungeonRecordDraft(editor.Dungeon(1), false);
        draft.Set("roster", """{"10":[7,9]}""");
        editor.SaveDungeon(1, draft.Build());
        var roster = files.Open().Dungeon(1)["roster"]!.AsObject();
        Assert.False(roster.ContainsKey("11"));
        Assert.Equal(new[] { 7, 9 }, roster["10"]!.AsArray().Select(node => node!.GetValue<int>()));
    }

    [Fact]
    public void Next_link_without_destination_cannot_be_saved()
    {
        using var files = new Files();
        var editor = files.Open();
        string before = File.ReadAllText(files.Authored);
        var draft = new DungeonRecordDraft(editor.Dungeon(2), true);
        draft.Set("next", """{"21":0}""");
        Assert.Throws<InvalidDataException>(() => editor.SaveDungeon(2, draft.Build()));
        Assert.Equal(before, File.ReadAllText(files.Authored));
    }

    [Fact]
    public void Exit_edit_keeps_other_rows_and_metadata_without_creating_placements()
    {
        using var files = new Files();
        string authoredBefore = File.ReadAllText(files.Authored);
        var editor = files.Open();
        editor.SaveExit(0, Object("""{"cell":50,"extra":{"new":1}}"""));
        var root = Object(File.ReadAllText(files.Exits));
        Assert.Equal("keep", root["_comment"]!.GetValue<string>());
        Assert.True(root["exits"]![0]!["extra"]!["kept"]!.GetValue<bool>());
        Assert.Equal(1, root["exits"]![0]!["extra"]!["new"]!.GetValue<int>());
        Assert.Equal(2, root["exits"]!.AsArray().Count);
        Assert.Equal(authoredBefore, File.ReadAllText(files.Authored));
        Assert.Equal(3, Directory.GetFiles(Path.GetDirectoryName(files.Base)!).Length);
    }

    [Fact]
    public void Typed_exit_save_preserves_null_metadata()
    {
        using var files = new Files();
        var editor = files.Open();
        var draft = new DungeonExitDraft(editor.Exits[0]) { Cell = "50" };
        editor.SaveExit(0, draft.Build());
        var extra = Object(File.ReadAllText(files.Exits))["exits"]![0]!["extra"]!.AsObject();
        Assert.True(extra.ContainsKey("nullValue"));
        Assert.Null(extra["nullValue"]);
    }

    [Fact]
    public void A_second_exit_for_the_same_dungeon_is_rejected_without_writing()
    {
        using var files = new Files();
        var editor = files.Open();
        string before = File.ReadAllText(files.Exits);
        var extra = Object("""{"dungeon":1,"bossRoom":10,"room":13,"cell":50}""");
        Assert.Throws<InvalidDataException>(() => editor.SaveExit(null, extra));
        Assert.Equal(before, File.ReadAllText(files.Exits));
    }

    [Fact]
    public void Malformed_exit_file_is_not_replaced_with_an_empty_list()
    {
        using var files = new Files();
        File.WriteAllText(files.Exits, """{"exits":null,"metadata":"keep"}""");
        Assert.Throws<InvalidDataException>(() => files.Open());
        Assert.Equal("""{"exits":null,"metadata":"keep"}""", File.ReadAllText(files.Exits));
    }

    [Fact]
    public void Conflicts_and_invalid_routes_do_not_write()
    {
        using var files = new Files();
        var editor = files.Open();
        string before = File.ReadAllText(files.Exits);
        Assert.Throws<InvalidDataException>(() => editor.SaveExit(0, Object("""{"room":22}""")));
        Assert.Throws<InvalidDataException>(() => editor.SaveExit(0, Object("""{"cell":560}""")));
        Assert.Throws<InvalidDataException>(() => editor.SaveDungeon(2, Object("""{"rooms":[0]}""")));
        Assert.Equal(before, File.ReadAllText(files.Exits));
        File.AppendAllText(files.Exits, " ");
        Assert.Throws<IOException>(() => editor.SaveExit(0, Object("""{"cell":50}""")));
    }

    [Fact]
    public void External_override_changes_prevent_stale_replacements()
    {
        using var files = new Files();
        var editor = files.Open();
        File.AppendAllText(files.Authored, " ");
        Assert.Throws<IOException>(() => editor.SaveDungeon(2, Object("""{"name":"Changed"}""")));
    }

    [Fact]
    public void Exit_validation_rejects_stale_dungeon_catalogue()
    {
        using var files = new Files();
        var editor = files.Open();
        string before = File.ReadAllText(files.Exits);
        File.AppendAllText(files.Base, " ");
        Assert.Throws<IOException>(() => editor.SaveExit(0, Object("""{"cell":50}""")));
        Assert.Equal(before, File.ReadAllText(files.Exits));
    }

    [Fact]
    public void Removing_an_exit_preserves_others_and_checks_external_changes()
    {
        using var files = new Files();
        var editor = files.Open();
        editor.RemoveExit(0);
        var root = Object(File.ReadAllText(files.Exits));
        Assert.Equal(2, root["exits"]![0]!["dungeon"]!.GetValue<int>());
        File.AppendAllText(files.Exits, " ");
        Assert.Throws<IOException>(() => editor.RemoveExit(0));
    }
}
