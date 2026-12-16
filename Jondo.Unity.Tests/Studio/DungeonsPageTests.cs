using System.Text.Json.Nodes;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.Input;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using Jondo.Unity.Launcher;
using Jondo.Unity.Studio.Data;
using Jondo.Unity.Studio.Pages;
using Jondo.Unity.Studio.Ui;
using Jondo.Unity.World.Client;
using Microsoft.Data.Sqlite;
using Xunit;

namespace Jondo.Unity.Tests.Studio;

public sealed class DungeonsPageTests
{
    [AvaloniaFact]
    public void List_displays_and_searches_translations_before_selection_and_after_language_changes()
    {
        if (!File.Exists(Paths.WorldDb)) return;

        const string original = "Corte del Jalató Real";
        using var connection = new SqliteConnection(Paths.WorldConnectionString + ";Mode=ReadOnly");
        connection.Open();
        using var query = connection.CreateCommand();
        query.CommandText = "SELECT Key FROM Translations WHERE Text = $name";
        query.Parameters.AddWithValue("$name", original);
        using var reader = query.ExecuteReader();
        var keys = new List<int>();
        while (reader.Read())
            if (int.TryParse(reader.GetString(0), out int key)) keys.Add(key);
        Assert.NotEmpty(keys);

        using var files = new Files();
        files.SetBase("""{"3":{"name":"Corte del Jalató Real","rooms":[10]},"4":{"name":"Four","rooms":[40],"why":"special"}}""");
        string french = Path.GetTempFileName();
        string english = Path.GetTempFileName();
        try
        {
            WriteText(french, keys, "Donjon traduit");
            WriteText(english, keys, "Translated dungeon");
            var world = new WorldData(language => language == GameLanguage.French ? french : english);
            world.UseLanguage(GameLanguage.French);
            var page = new DungeonsPage(world, files.Open());
            var root = page.Build();
            var list = Find<ListBox>(root, "DungeonList");
            var search = Find<TextBox>(root, "DungeonSearch");
            Assert.Contains(original, list.Items[0]!.ToString());
            Assert.Contains("Donjon traduit", list.Items[0]!.ToString());
            Assert.DoesNotContain("traduit", list.Items[1]!.ToString());

            search.Text = "TRADUIT";
            Pump();
            Assert.Single(list.Items.Cast<object>());
            list.SelectedIndex = 0;
            Pump();
            Assert.Equal("Donjon traduit", Find<TextBlock>(root, "DungeonTranslatedName").Text);
            search.Text = "special";
            Pump();
            Assert.Single(list.Items.Cast<object>());
            Assert.Contains("Four", list.Items[0]!.ToString());
            search.Text = "";
            Pump();

            world.UseLanguage(GameLanguage.English);
            root = page.Build();
            list = Find<ListBox>(root, "DungeonList");
            search = Find<TextBox>(root, "DungeonSearch");
            Assert.Contains("Translated dungeon", list.Items[0]!.ToString());
            Assert.Equal("Translated dungeon", Find<TextBlock>(root, "DungeonTranslatedName").Text);
            search.Text = "translated";
            Pump();
            Assert.Single(list.Items.Cast<object>());
            search.Text = original;
            Pump();
            Assert.Single(list.Items.Cast<object>());
            search.Text = "4";
            Pump();
            Assert.Single(list.Items.Cast<object>());
        }
        finally
        {
            File.Delete(french);
            File.Delete(english);
        }
    }

    [AvaloniaFact]
    public void Dungeon_fields_and_matching_exit_are_edited_independently_on_the_same_page()
    {
        using var files = new Files();
        var editor = files.Open();
        var root = new DungeonsPage(new WorldData(), editor).Build();
        Find<ListBox>(root, "DungeonList").SelectedIndex = 0;
        Pump();

        Assert.Equal("Three", Field(root, "DungeonField_name").Text);
        var rooms = Find<MapTagsEditor>(root, "DungeonField_rooms");
        Assert.Contains(rooms.GetLogicalDescendants().OfType<MapChip>(), b => b.Name == "MapChip_159125512");
        Assert.True(Find<CheckBox>(root, "DungeonField_keyring").IsChecked);
        Assert.True(Field(root, "DungeonField_achievements").IsReadOnly);
        Assert.DoesNotContain(root.GetLogicalDescendants().OfType<TextBox>(),
            box => box.Name == "DungeonExitField_dungeonId");
        Assert.DoesNotContain(root.GetLogicalDescendants().OfType<ComboBox>(),
            box => box.Name == "DungeonExits");
        Assert.False(Find<Button>(root, "DungeonExitAdd").IsVisible);
        Assert.Equal("159125512", Find<MapIdEditor>(root, "DungeonExitField_bossRoom").Value);
        Assert.Equal("159124488", Find<MapIdEditor>(root, "DungeonExitField_exitRoom").Value);
        Assert.Single(Find<MapIdEditor>(root, "DungeonExitField_exitRoom").GetLogicalDescendants().OfType<MapField>());
        Assert.Equal("315", Field(root, "DungeonExitField_cell").Text);
        Assert.True(double.IsNaN(root.GetLogicalDescendants().OfType<DungeonExitForm>().Single().Height));
        Assert.Equal("774", Field(root, "DungeonExitField_npc").Text);
        Assert.Equal("78019", Field(root, "DungeonExitField_replies").Text);
        Assert.Equal("source", Field(root, "DungeonExitField_why").Text);

        Field(root, "DungeonField_name").Text = "Changed";
        Find<CheckBox>(root, "DungeonField_keyring").IsChecked = false;
        Field(root, "DungeonExitField_cell").Text = "45";
        Pump();
        Click(root, "DungeonSave");
        Assert.Equal("Changed", editor.Dungeon(3)["name"]!.GetValue<string>());
        Assert.Equal(0, editor.Dungeon(3)["keyring"]!.GetValue<int>());
        Assert.Equal("45", Field(root, "DungeonExitField_cell").Text);
        Assert.Equal(315, editor.ExitsFor(3)[0].Exit["cell"]!.GetValue<int>());

        Click(root, "DungeonExitSave");
        Assert.Equal(45, editor.ExitsFor(3)[0].Exit["cell"]!.GetValue<int>());
        Assert.Equal("keep", editor.ExitsFor(3)[0].Exit["extra"]!.GetValue<string>());
        Assert.Equal(80, editor.ExitsFor(4)[0].Exit["cell"]!.GetValue<int>());
    }

    [AvaloniaFact]
    public void A_dungeon_without_an_exit_can_add_and_remove_one()
    {
        using var files = new Files();
        var editor = files.Open();
        var root = new DungeonsPage(new WorldData(), editor).Build();
        var list = Find<ListBox>(root, "DungeonList");
        list.SelectedIndex = 2;
        Pump();
        Assert.True(Find<Button>(root, "DungeonExitAdd").IsVisible);
        Click(root, "DungeonExitAdd");
        SetMap(root, "DungeonExitField_bossRoom", "50");
        SetMap(root, "DungeonExitField_exitRoom", "51");
        Field(root, "DungeonExitField_cell").Text = "42";
        Pump();
        Click(root, "DungeonExitSave");
        var saved = Assert.Single(editor.ExitsFor(5));
        Assert.Equal(5, saved.Exit["dungeon"]!.GetValue<int>());
        Assert.Equal(42, saved.Exit["cell"]!.GetValue<int>());
        Assert.False(Find<Button>(root, "DungeonExitAdd").IsVisible);
        Click(root, "DungeonExitRemove");
        Click(root, "DungeonExitRemove");
        Assert.Empty(editor.ExitsFor(5));
        Assert.True(Find<Button>(root, "DungeonExitAdd").IsVisible);
    }

    [AvaloniaFact]
    public void Unsaved_exit_changes_block_navigation_and_discard_restores_values()
    {
        using var files = new Files();
        var root = new DungeonsPage(new WorldData(), files.Open()).Build();
        var list = Find<ListBox>(root, "DungeonList");
        list.SelectedIndex = 0;
        Pump();
        Field(root, "DungeonExitField_cell").Text = "20";
        Pump();
        list.SelectedIndex = 1;
        Pump();
        Assert.Equal(0, list.SelectedIndex);
        Assert.Equal("20", Field(root, "DungeonExitField_cell").Text);

        Click(root, "DungeonExitDiscard");
        Assert.Equal("315", Field(root, "DungeonExitField_cell").Text);
        list.SelectedIndex = 1;
        Pump();
        Assert.Equal("40", Find<MapIdEditor>(root, "DungeonExitField_bossRoom").Value);
    }

    [AvaloniaFact]
    public void Multiple_existing_exits_are_reported_without_changing_them()
    {
        using var files = new Files();
        files.AddDuplicate();
        var editor = files.Open();
        string before = files.ExitContent;
        var root = new DungeonsPage(new WorldData(), editor).Build();
        Find<ListBox>(root, "DungeonList").SelectedIndex = 0;
        Pump();
        Assert.Contains("3", Find<TextBlock>(root, "DungeonMultipleExits").Text);
        Assert.False(Find<Button>(root, "DungeonExitAdd").IsVisible);
        Assert.False(Find<Button>(root, "DungeonExitRemove").IsEnabled);
        Assert.DoesNotContain(root.GetLogicalDescendants().OfType<TextBox>(),
            box => box.Name == "DungeonExitField_cell");
        Assert.Equal(before, files.ExitContent);
    }

    [AvaloniaFact]
    public void Roster_choices_follow_the_rooms_draft_and_save_with_it()
    {
        using var files = new Files();
        var editor = files.Open();
        var root = new DungeonsPage(new WorldData(), editor).Build();
        Find<ListBox>(root, "DungeonList").SelectedIndex = 0;
        Pump();
        var rooms = Find<MapTagsEditor>(root, "DungeonField_rooms");
        var roster = Find<DungeonRosterEditor>(root, "DungeonField_roster");
        Assert.Equal(3, Find<ComboBox>(roster, "RosterRoomChoice").Items.Count);
        Click(Find<MapChip>(rooms, "MapChip_10"), "MapChipRemove");
        Pump();
        var choices = Find<ComboBox>(roster, "RosterRoomChoice");
        Assert.Equal(2, choices.Items.Count);
        choices.SelectedIndex = 0;
        Pump();
        Click(root, "DungeonSave");
        var saved = editor.Dungeon(3);
        Assert.Equal(new long[] { 159125512, 13 }, saved["rooms"]!.AsArray().Select(node => node!.GetValue<long>()));
        Assert.Empty(saved["roster"]!["159125512"]!.AsArray());
    }

    [AvaloniaFact]
    public void Dungeon_room_dependent_editors_follow_the_room_list_and_json_fields_remain_plain()
    {
        using var files = new Files();
        files.SetAuthored("""
            {"3":{"name":"Three","rooms":[10,159125512,13],"bosses":[7],
            "empty":[13],"roster":{"13":[8]},"quarry":{"10":[7]},"alone":{"10":[7,7]},
            "next":{"10":13},"hub":{"room":10},"colours":{"all":13},"lingering":{"rooms":[10]}}}
            """);
        var root = new DungeonsPage(new WorldData(), files.Open()).Build();
        Find<ListBox>(root, "DungeonList").SelectedIndex = 0;
        Pump();
        Assert.IsType<MonsterTagsEditor>(Find<MonsterTagsEditor>(root, "DungeonField_bosses"));
        foreach (string field in new[] { "roster", "quarry", "alone" })
            Assert.IsType<DungeonRosterEditor>(Find<DungeonRosterEditor>(root, "DungeonField_" + field));
        foreach (string field in new[] { "hub", "colours", "lingering" })
            Assert.True(Field(root, "DungeonField_" + field).AcceptsReturn);
        var empty = Find<DungeonEmptyRoomsEditor>(root, "DungeonField_empty");
        var next = Find<DungeonNextEditor>(root, "DungeonField_next");
        var rooms = Find<MapTagsEditor>(root, "DungeonField_rooms");
        Click(Find<MapChip>(rooms, "MapChip_10"), "MapChipRemove");
        Pump();
        Assert.Single(Find<ComboBox>(empty, "EmptyRoomChoice").Items.Cast<object>());
        Assert.Equal(2, Find<ComboBox>(next, "NextSource").Items.Count);
        Assert.Contains(Find<DungeonRosterEditor>(root, "DungeonField_alone").GetLogicalDescendants().OfType<TextBlock>(),
            text => text.Text == Words.T("dungeon.rosterNotRoom"));
    }

    [AvaloniaFact]
    public void Next_link_add_change_and_remove_are_persisted()
    {
        using var files = new Files();
        files.SetAuthored("""{"3":{"name":"Three","rooms":[10,159125512,13],"next":{"10":13}}}""");
        var editor = files.Open();
        var root = new DungeonsPage(new WorldData(), editor).Build();
        Find<ListBox>(root, "DungeonList").SelectedIndex = 0;
        Pump();
        var next = Find<DungeonNextEditor>(root, "DungeonField_next");
        Find<ComboBox>(next, "NextSource").SelectedIndex = 0;
        Pump();
        Click(root, "DungeonSave");
        Assert.False(editor.Dungeon(3)["next"]!.AsObject().ContainsKey("159125512"));
        var newRow = Find<Grid>(next, "NextRoom_159125512");
        Find<ComboBox>(newRow, "NextTarget").SelectedIndex = 0;
        Pump();
        Click(root, "DungeonSave");
        Assert.Equal(10, editor.Dungeon(3)["next"]!["159125512"]!.GetValue<int>());

        next = Find<DungeonNextEditor>(root, "DungeonField_next");
        var oldRow = Find<Grid>(next, "NextRoom_10");
        Click(oldRow, "NextRemove");
        Click(root, "DungeonSave");
        var saved = files.Open().Dungeon(3)["next"]!.AsObject();
        Assert.False(saved.ContainsKey("10"));
        Assert.Equal(10, saved["159125512"]!.GetValue<int>());
    }

    [AvaloniaFact]
    public void Required_items_validate_and_preserve_a_draft_across_language_changes()
    {
        using var files = new Files();
        files.SetAuthored("""{"3":{"name":"Three","rooms":[10],"required":[[999],[42,2]]}}""");
        var data = files.Open();
        var world = new WorldData();
        var page = new DungeonsPage(world, data);
        var root = page.Build();
        Find<ListBox>(root, "DungeonList").SelectedIndex = 0;
        Pump();
        var required = Find<DungeonRequiredItemsEditor>(root, "DungeonField_required");
        var quantity = required.GetLogicalDescendants().OfType<TextBox>().Where(box => box.Name == "RequiredItemCount").Last();
        quantity.Text = "";
        Pump();
        Click(root, "DungeonSave");
        Assert.Equal(2, data.Dungeon(3)["required"]![1]![1]!.GetValue<int>());
        Assert.Contains(root.GetLogicalDescendants().OfType<TextBlock>(), block => block.Text == Words.T("dungeon.requiredPairs"));

        world.UseLanguage(GameLanguage.French);
        root = page.Build();
        required = Find<DungeonRequiredItemsEditor>(root, "DungeonField_required");
        quantity = required.GetLogicalDescendants().OfType<TextBox>().Where(box => box.Name == "RequiredItemCount").Last();
        Assert.Equal("", quantity.Text);
        quantity.Text = "5";
        Pump();
        Click(root, "DungeonSave");
        var saved = files.Open().Dungeon(3)["required"]!.AsArray();
        Assert.Single(saved[0]!.AsArray());
        Assert.Equal(5, saved[1]![1]!.GetValue<int>());
    }

    [AvaloniaFact]
    public void Invalid_required_field_can_be_repaired_and_saved_as_an_array()
    {
        using var files = new Files();
        files.SetAuthored("""{"3":{"name":"Three","rooms":[10],"required":"broken"}}""");
        var data = files.Open();
        var root = new DungeonsPage(new WorldData(), data).Build();
        Find<ListBox>(root, "DungeonList").SelectedIndex = 0;
        Pump();
        var required = Find<DungeonRequiredItemsEditor>(root, "DungeonField_required");
        required.GetLogicalDescendants().OfType<TextBox>().Single().Text = "[[42]]";
        required.GetLogicalDescendants().OfType<Button>().Single().RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Click(root, "DungeonSave");
        Assert.Equal(42, files.Open().Dungeon(3)["required"]![0]![0]!.GetValue<int>());
    }

    [AvaloniaFact]
    public void Multiline_sections_have_separators_on_both_sides()
    {
        using var files = new Files();
        files.SetAuthored("""{"3":{"name":"Three","rooms":[10],"alone":{"10":[7]},"next":{"10":10},"hub":{},"colours":{},"lingering":{},"why":"test"}}""");
        var root = new DungeonsPage(new WorldData(), files.Open()).Build();
        Find<ListBox>(root, "DungeonList").SelectedIndex = 0;
        Pump();
        foreach (string field in new[] { "rooms", "bosses", "required", "quarry", "roster", "empty", "next", "hub", "alone", "lingering", "colours", "why" })
        {
            var input = Find<Control>(root, "DungeonField_" + field);
            var grid = Assert.IsType<Grid>(input.Parent);
            int row = Grid.GetRow(input);
            Assert.Contains(grid.Children.OfType<Border>(), divider => divider.Name == "DungeonSectionSeparator" && Grid.GetRow(divider) == row - 1);
            Assert.Contains(grid.Children.OfType<Border>(), divider => divider.Name == "DungeonSectionSeparator" && Grid.GetRow(divider) == row + 1);
        }
    }

    private sealed class Files : IDisposable
    {
        private readonly string _directory = Path.Combine(Environment.CurrentDirectory, "dungeon-page-test-" + Guid.NewGuid().ToString("N"));
        private string Base => Path.Combine(_directory, "base.json");
        private string Authored => Path.Combine(_directory, "authored.json");
        private string Exits => Path.Combine(_directory, "exits.json");

        public Files()
        {
            Directory.CreateDirectory(_directory);
            File.WriteAllText(Base, """{"3":{"name":"Three","rooms":[10,159125512,13],"keyring":1,"achievements":[99]},"4":{"name":"Four","rooms":[40,42]},"5":{"name":"Five","rooms":[50]}}""");
            File.WriteAllText(Authored, "{}");
            File.WriteAllText(Exits, """
                {"exits":[
                  {"dungeon":3,"bossRoom":159125512,"room":159124488,"cell":315,"npc":774,"replies":[78019],"why":"source","extra":"keep"},
                  {"dungeon":4,"bossRoom":40,"room":41,"cell":80,"npc":0,"replies":[]}
                ]}
                """);
        }

        public string ExitContent => File.ReadAllText(Exits);
        public void SetBase(string json) => File.WriteAllText(Base, json);
        public void SetAuthored(string json) => File.WriteAllText(Authored, json);
        public void AddDuplicate()
        {
            var root = JsonNode.Parse(ExitContent)!.AsObject();
            root["exits"]!.AsArray().Add(JsonNode.Parse("""{"dungeon":3,"bossRoom":13,"room":14,"cell":25}"""));
            File.WriteAllText(Exits, root.ToJsonString());
        }
        public DungeonEditorData Open() => new(Base, Authored, Exits);
        public void Dispose() => Directory.Delete(_directory, true);
    }

    private static T Find<T>(Control root, string name) where T : Control
        => root.GetLogicalDescendants().OfType<T>().Single(control => control.Name == name);
    private static TextBox Field(Control root, string name) => Find<TextBox>(root, name);
    private static void Pump() => Dispatcher.UIThread.RunJobs();
    private static void WriteText(string path, IReadOnlyList<int> keys, string text)
    {
        using var writer = new BinaryWriter(File.Create(path));
        writer.Write((byte)2);
        writer.Write((byte)'f');
        writer.Write((byte)'r');
        writer.Write(keys.Count);
        foreach (int key in keys.OrderBy(key => key))
        {
            writer.Write(key);
            writer.Write(7 + keys.Count * 8);
        }
        writer.Write(text);
    }
    private static void SetMap(Control root, string name, string value)
    {
        var editor = Find<MapIdEditor>(root, name);
        var search = editor.GetLogicalDescendants().OfType<MapField>().Single().SearchInput;
        search.Text = value;
        search.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Enter });
        Pump();
    }
    private static void Click(Control root, string name)
    {
        Find<Button>(root, name).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Pump();
    }
}
