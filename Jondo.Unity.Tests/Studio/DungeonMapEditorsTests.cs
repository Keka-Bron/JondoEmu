using System.Text.Json.Nodes;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.Input;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Jondo.Unity.Launcher;
using Jondo.Unity.Studio.Data;
using Jondo.Unity.Studio.Pages;
using Jondo.Unity.Studio.Ui;
using Jondo.Unity.World.Client;
using Xunit;

namespace Jondo.Unity.Tests.Studio;

public sealed class DungeonMapEditorsTests
{
    private static MapCatalogue Maps() => new(new[]
    {
        new MapPlace { MapId = 10, Area = "Library", X = -15, Y = -61 },
        new MapPlace { MapId = 20, Area = "Annex", X = 4, Y = 5 },
    });

    [AvaloniaFact]
    public void Single_map_search_is_compact_aligned_and_selects_a_map()
    {
        using var maps = Maps();
        string value = "";
        var editor = new MapIdEditor(maps, "10", true, text => value = text, allowClear: true);
        var picker = editor.GetLogicalDescendants().OfType<MapField>().Single();
        var search = picker.GetLogicalDescendants().OfType<TextBox>().Single();
        Assert.False(string.IsNullOrWhiteSpace(search.Watermark));
        Assert.Single(editor.GetLogicalDescendants().OfType<TextBox>());
        Assert.Equal("", value);
        Assert.DoesNotContain(picker.GetLogicalDescendants().OfType<TextBlock>(), text => text.IsVisible);
        editor.Measure(new Size(350, 1000));
        editor.Arrange(new Rect(0, 0, 350, editor.DesiredSize.Height));
        Assert.Equal("10 Library [-15, -61]", editor.Description.Text);
        Assert.Same(picker.GetLogicalAncestors().OfType<Grid>().First(),
            editor.Description.GetLogicalAncestors().OfType<Grid>().First());
        Assert.Equal(1, Grid.GetColumn(editor.Description));
        Assert.True(editor.Description.TranslatePoint(default, editor)!.Value.X >
            search.TranslatePoint(default, editor)!.Value.X);

        SelectMap(editor, "20");
        Assert.Equal("20", editor.Value);
        Assert.Equal("20", value);
        Assert.Equal("20 Annex [4, 5]", editor.Description.Text);
        search.Text = "999";
        Assert.Equal("20", editor.Value);
        search.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Enter });
        Assert.Equal("999", value);
        Assert.Equal("999", editor.Description.Text);
        var clear = Assert.IsType<Button>(search.InnerRightContent);
        clear.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Assert.Equal("", editor.Value);
        Assert.Equal("", value);

        var standard = new MapField(maps);
        Assert.Contains(standard.GetLogicalDescendants().OfType<TextBlock>(),
            text => text.IsVisible && text.Text == Words.T("maps.title"));
    }

    [AvaloniaFact]
    public void Map_list_search_adds_chips_with_tooltips_and_removal_preserves_order()
    {
        using var maps = Maps();
        string value = "";
        var editor = new MapTagsEditor(maps, "10", true, text => value = text);
        var first = editor.GetLogicalDescendants().OfType<MapChip>().Single(b => b.Name == "MapChip_10");
        var search = editor.GetLogicalDescendants().OfType<MapField>().Single()
            .GetLogicalDescendants().OfType<TextBox>().Single();
        editor.Measure(new Size(350, 1000));
        editor.Arrange(new Rect(0, 0, 350, editor.DesiredSize.Height));
        Assert.Equal(350, search.Bounds.Width, 2);
        Assert.Equal(first.TranslatePoint(default, editor)!.Value.X,
            search.TranslatePoint(default, editor)!.Value.X, 2);
        Assert.StartsWith("Library  [-15, -61]", (string)ToolTip.GetTip(ChipButton(first, "MapChipCopy"))!);
        SelectMap(editor, "20");
        Assert.Equal("10, 20", value);
        Assert.StartsWith("Annex  [4, 5]", (string)ToolTip.GetTip(ChipButton(
            editor.GetLogicalDescendants().OfType<MapChip>().Single(b => b.Name == "MapChip_20"), "MapChipCopy"))!);
        first = editor.GetLogicalDescendants().OfType<MapChip>().Single(b => b.Name == "MapChip_10");
        ChipButton(first, "MapChipRemove").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Assert.Equal("20", value);
    }

    [AvaloniaFact]
    public void Empty_rooms_are_selected_from_the_dungeon_and_preserve_existing_unknown_rooms()
    {
        using var maps = Maps();
        string value = "";
        var editor = new DungeonEmptyRoomsEditor("10, 99", "10, 20", true, maps, text => value = text);
        var add = editor.GetLogicalDescendants().OfType<ComboBox>().Single();
        Assert.Single(add.Items.Cast<object>());
        Assert.Contains("20", add.Items[0]!.ToString());
        add.SelectedIndex = 0;
        Assert.Equal("10, 99, 20", value);
        editor.SetRooms("10");
        Assert.Contains(editor.GetLogicalDescendants().OfType<MapChip>(), b => b.Name == "MapChip_20");
        Assert.Contains(editor.GetLogicalDescendants().OfType<TextBlock>(), t => t.Text == Words.T("dungeon.rosterNotRoom"));
    }

    [AvaloniaFact]
    public async Task Map_clicks_copy_ids_and_only_the_cross_removes_a_chip()
    {
        using var maps = Maps();
        string value = "";
        var single = new MapIdEditor(maps, "10", true, _ => { });
        var multiple = new MapTagsEditor(maps, "10, 20", true, changed => value = changed);
        var empty = new DungeonEmptyRoomsEditor("20", "10, 20", true, maps, _ => { });
        var readOnly = new MapTagsEditor(maps, "20", false, _ => { });
        var standard = new MapField(maps);
        standard.Set(20);
        var window = new Window
        {
            Width = 700, Height = 800,
            Content = new StackPanel { Children = { single, multiple, empty, readOnly, standard } },
        };
        window.Show();
        try
        {
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            var clipboard = Assert.IsAssignableFrom<Avalonia.Input.Platform.IClipboard>(window.Clipboard);

            void ClickControl(Control control)
            {
                window.UpdateLayout();
                var point = control.TranslatePoint(new Point(control.Bounds.Width / 2, control.Bounds.Height / 2), window)!.Value;
                window.MouseDown(point, MouseButton.Left, RawInputModifiers.None);
                window.MouseUp(point, MouseButton.Left, RawInputModifiers.None);
                Dispatcher.UIThread.RunJobs();
            }

            // The headless clipboard writes on the thread pool, so a copy may still be on its way when the click returns.
            async Task<string?> Copied()
            {
                string? text = await clipboard.GetTextAsync();
                for (int i = 0; text == "before" && i < 500; i++)
                {
                    await Task.Delay(10);
                    text = await clipboard.GetTextAsync();
                }
                return text;
            }

            await clipboard.SetTextAsync("before");
            ClickControl(single.Description);
            Assert.Equal("10", await Copied());

            var first = multiple.GetLogicalDescendants().OfType<MapChip>().Single(chip => chip.Name == "MapChip_10");
            await clipboard.SetTextAsync("before");
            ClickControl(ChipButton(first, "MapChipCopy"));
            Assert.Equal("10", await Copied());
            Assert.Equal("", value);
            Assert.Equal(2, multiple.GetLogicalDescendants().OfType<MapChip>().Count());
            ClickControl(ChipButton(first, "MapChipRemove"));
            Assert.Equal("20", value);

            var emptyChip = empty.GetLogicalDescendants().OfType<MapChip>().Single();
            await clipboard.SetTextAsync("before");
            ClickControl(ChipButton(emptyChip, "MapChipCopy"));
            Assert.Equal("20", await Copied());
            Assert.Single(empty.GetLogicalDescendants().OfType<MapChip>());

            var readOnlyChip = readOnly.GetLogicalDescendants().OfType<MapChip>().Single();
            Assert.DoesNotContain(readOnlyChip.GetLogicalDescendants().OfType<Button>(), b => b.Name == "MapChipRemove");
            await clipboard.SetTextAsync("before");
            ClickControl(ChipButton(readOnlyChip, "MapChipCopy"));
            Assert.Equal("20", await Copied());

            var showing = standard.GetLogicalDescendants().OfType<TextBlock>()
                .Single(text => text.Text?.StartsWith("20  ·") == true);
            await clipboard.SetTextAsync("before");
            ClickControl(showing);
            Assert.Equal("20", await Copied());
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void Next_links_choose_unique_sources_and_require_a_room_destination()
    {
        using var maps = Maps();
        string value = "";
        var editor = new DungeonNextEditor("""{"99":10}""", "10, 20", true, maps, text => value = text);
        var source = editor.GetLogicalDescendants().OfType<ComboBox>().Single(box => box.Name == "NextSource");
        Assert.Equal(2, source.Items.Count);
        source.SelectedIndex = 0;
        Assert.Equal(0, JsonNode.Parse(value)!["10"]!.GetValue<int>());
        var row = editor.GetLogicalDescendants().OfType<Grid>().Single(grid => grid.Name == "NextRoom_10");
        var target = row.GetLogicalDescendants().OfType<ComboBox>().Single();
        Assert.Equal(2, target.Items.Count);
        Assert.Null(target.SelectedItem);
        Assert.Single(editor.GetLogicalDescendants().OfType<ComboBox>().Single(box => box.Name == "NextSource").Items.Cast<object>());
        target.SelectedIndex = 1;
        var saved = JsonNode.Parse(value)!.AsObject();
        Assert.Equal(20, saved["10"]!.GetValue<int>());
        Assert.Equal(10, saved["99"]!.GetValue<int>());
        editor.SetRooms("10");
        row = editor.GetLogicalDescendants().OfType<Grid>().Single(grid => grid.Name == "NextRoom_10");
        Assert.Contains("20", row.GetLogicalDescendants().OfType<ComboBox>().Single().SelectedItem!.ToString());
        row.GetLogicalDescendants().OfType<Button>().Single(button => button.Name == "NextRemove")
            .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Assert.False(JsonNode.Parse(value)!.AsObject().ContainsKey("10"));
        Assert.Equal(10, JsonNode.Parse(value)!["99"]!.GetValue<int>());
    }

    [AvaloniaFact]
    public void Monster_search_edits_bosses_and_alone_allows_duplicate_monsters()
    {
        using var maps = Maps();
        var bear = new MonsterSummary { Id = 2884, Name = "Ours" };
        string value = "";
        var bosses = new MonsterTagsEditor("999", true, new[] { bear }, text => value = text);
        var search = bosses.GetLogicalDescendants().OfType<AutoCompleteBox>().Single();
        Assert.True(search.ItemFilter!("Ours", bear));
        Assert.True(search.ItemFilter!("2884", bear));
        search.SelectedItem = bear;
        Assert.Equal("999, 2884", value);
        search = bosses.GetLogicalDescendants().OfType<AutoCompleteBox>().Single();
        search.Text = "12345";
        Dispatcher.UIThread.RunJobs();
        var add = bosses.GetLogicalDescendants().OfType<Button>().Single(button => button.Name == "MonsterAddId");
        Assert.True(add.IsEnabled);
        add.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Assert.Equal("999, 2884, 12345", value);
        var alone = new DungeonRosterEditor("""{"10":[2884]}""", "10, 20", true, maps,
            new[] { bear }, text => value = text, "alone");
        var picker = RosterRoom(alone, "10").GetLogicalDescendants().OfType<AutoCompleteBox>().Single();
        Assert.Single(picker.ItemsSource!.Cast<object>());
        picker.SelectedItem = bear;
        Assert.Equal(new[] { 2884, 2884 }, JsonNode.Parse(value)!["10"]!.AsArray().Select(node => node!.GetValue<int>()));
    }

    [AvaloniaFact]
    public void Required_items_search_add_edit_remove_and_preserve_existing_entries()
    {
        var item = new DungeonItem(42, "Clef du donjon");
        string value = "";
        var editor = new DungeonRequiredItemsEditor("[[999],[42,2],[42,3]]", true, new[] { item }, text => value = text);
        Assert.Contains(editor.GetLogicalDescendants().OfType<TextBlock>(), text => text.Text == "999");
        Assert.Contains(editor.GetLogicalDescendants().OfType<TextBlock>(), text => text.Text == "42  Clef du donjon");
        var search = editor.GetLogicalDescendants().OfType<AutoCompleteBox>().Single();
        Assert.True(search.ItemFilter!("clef", item));
        Assert.True(search.ItemFilter!("42", item));
        search.SelectedItem = item;
        var saved = JsonNode.Parse(value)!.AsArray();
        Assert.Single(saved[0]!.AsArray());
        Assert.Equal(4, saved.Count);
        Assert.Equal(1, saved[3]![1]!.GetValue<int>());

        var count = editor.GetLogicalDescendants().OfType<TextBox>().Where(box => box.Name == "RequiredItemCount").First();
        count.Text = "4";
        saved = JsonNode.Parse(value)!.AsArray();
        Assert.Equal(4, saved[0]![1]!.GetValue<int>());
        count.Text = "";
        Assert.Equal("", JsonNode.Parse(value)![0]![1]!.GetValue<string>());
        editor.GetLogicalDescendants().OfType<Button>().First(button => button.Name == "RequiredItemRemove")
            .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Assert.Equal(3, JsonNode.Parse(value)!.AsArray().Count);
        search = editor.GetLogicalDescendants().OfType<AutoCompleteBox>().Single();
        search.Text = "12345";
        Dispatcher.UIThread.RunJobs();
        var add = editor.GetLogicalDescendants().OfType<Button>().Single(button => button.Name == "RequiredItemAddId");
        Assert.True(add.IsEnabled);
        add.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Assert.Equal(12345, JsonNode.Parse(value)![3]![0]!.GetValue<int>());
    }

    [AvaloniaFact]
    public void Invalid_required_items_can_be_repaired_without_discarding_the_raw_value()
    {
        string value = "";
        var editor = new DungeonRequiredItemsEditor("""[[42,null]]""", true, Array.Empty<DungeonItem>(), text => value = text);
        var raw = editor.GetLogicalDescendants().OfType<TextBox>().Single();
        Assert.Equal("""[[42,null]]""", raw.Text);
        Assert.Contains(editor.GetLogicalDescendants().OfType<TextBlock>(), text => !string.IsNullOrEmpty(text.Text));
        Assert.Equal("", value);
        raw.Text = "[[42]]";
        editor.GetLogicalDescendants().OfType<Button>().Single().RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Assert.Equal("[[42]]", value);
        Assert.Contains(editor.GetLogicalDescendants().OfType<TextBox>(), box => box.Name == "RequiredItemCount");
    }

    [AvaloniaFact]
    public void Roster_adds_only_dungeon_rooms_and_edits_each_monster_list()
    {
        using var maps = Maps();
        var crow = new MonsterSummary { Id = 2966, Name = "Corbac" };
        var bear = new MonsterSummary { Id = 2884, Name = "Ours" };
        string value = "";
        var editor = new DungeonRosterEditor("""{"10":[2966],"99":[12345]}""", "10, 20",
            true, maps, new[] { crow, bear }, text => value = text);
        var choice = editor.GetLogicalDescendants().OfType<ComboBox>().Single();
        Assert.Single(choice.Items.Cast<object>());
        Assert.Contains("20", choice.Items[0]!.ToString());
        var oldRoom = RosterRoom(editor, "99");
        Assert.Contains(oldRoom.GetLogicalDescendants().OfType<TextBlock>(),
            text => text.Text == Words.T("dungeon.rosterNotRoom"));
        Assert.Contains(oldRoom.GetLogicalDescendants().OfType<Button>(), button => Equals(button.Content, "12345  ×"));

        choice.SelectedIndex = 0;
        Dispatcher.UIThread.RunJobs();
        var added = RosterRoom(editor, "20");
        var search = added.GetLogicalDescendants().OfType<AutoCompleteBox>().Single();
        Assert.True(search.ItemFilter!("Ours", bear));
        Assert.True(search.ItemFilter!("2884", bear));
        Assert.False(search.ItemFilter!("Corbac", bear));
        search.SelectedItem = bear;
        Dispatcher.UIThread.RunJobs();
        var saved = JsonNode.Parse(value)!.AsObject();
        Assert.Equal(2884, saved["20"]![0]!.GetValue<int>());
        Assert.Equal(2966, saved["10"]![0]!.GetValue<int>());
        Assert.Equal(12345, saved["99"]![0]!.GetValue<int>());

        added = RosterRoom(editor, "20");
        added.GetLogicalDescendants().OfType<Button>().Single(button => Equals(button.Content, "Ours · 2884  ×"))
            .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Assert.Empty(JsonNode.Parse(value)!["20"]!.AsArray());
        added = RosterRoom(editor, "20");
        added.GetLogicalDescendants().OfType<Button>().Single(button => button.Name == "RosterRemoveRoom")
            .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Assert.False(JsonNode.Parse(value)!.AsObject().ContainsKey("20"));
        Assert.Single(editor.GetLogicalDescendants().OfType<ComboBox>().Single().Items.Cast<object>());
    }

    [AvaloniaFact]
    public void Roster_room_choices_follow_unsaved_room_changes_without_deleting_old_entries()
    {
        using var maps = Maps();
        string value = "";
        var editor = new DungeonRosterEditor("""{"10":[7]}""", "10, 20", true, maps,
            Array.Empty<MonsterSummary>(), text => value = text);
        editor.SetRooms("20");
        Assert.Contains(RosterRoom(editor, "10").GetLogicalDescendants().OfType<TextBlock>(),
            text => text.Text == Words.T("dungeon.rosterNotRoom"));
        Assert.Equal("", value);
        var choice = editor.GetLogicalDescendants().OfType<ComboBox>().Single();
        Assert.Single(choice.Items.Cast<object>());
        Assert.Contains("20", choice.Items[0]!.ToString());
        editor.SetRooms("10");
        Assert.Empty(editor.GetLogicalDescendants().OfType<ComboBox>().Single().Items.Cast<object>());
    }

    [AvaloniaFact]
    public void Invalid_roster_is_reported_without_discarding_its_json()
    {
        using var maps = Maps();
        string value = """{"10":[null]}""";
        string changed = "";
        var editor = new DungeonRosterEditor(value, "10", true, maps, Array.Empty<MonsterSummary>(),
            text => changed = text);
        var raw = editor.GetLogicalDescendants().OfType<TextBox>().Single();
        Assert.Equal(value, raw.Text);
        Assert.Contains(editor.GetLogicalDescendants().OfType<TextBlock>(), text => !string.IsNullOrEmpty(text.Text));
        Assert.Equal("", changed);
    }

    [AvaloniaFact]
    public void Exit_npc_description_tracks_the_selected_id()
    {
        using var maps = Maps();
        using var npcs = new NpcCatalogue();
        var draft = new DungeonExitDraft(JsonNode.Parse("""{"dungeon":1,"bossRoom":10,"room":20,"cell":5,"npc":1}""")!.AsObject());
        var catalogue = new[] { new NpcSummary { Id = 1, Name = "Gardien" }, new NpcSummary { Id = 2, Name = "Guide" } };
        var world = new WorldData();
        ((IDictionary<long, MapCells>)world.Maps).Add(10, new MapCells());
        var form = new DungeonExitForm(draft, world, maps, npcs.Source, catalogue, "", () => { });
        var description = form.GetLogicalDescendants().OfType<TextBlock>().Single(block => block.Name == "DungeonNpcDescription");
        var id = form.GetLogicalDescendants().OfType<TextBox>().Single(box => box.Name == "DungeonExitField_npc");
        Assert.Equal("1  Gardien", description.Text);
        id.Text = "2";
        Assert.Equal("2  Guide", description.Text);
        id.Text = "999";
        Assert.Equal("999", description.Text);
        Assert.Contains(form.GetLogicalDescendants().OfType<TextBlock>(), block => block.Text == Words.T("dungeon.noCells"));
        var room = form.GetLogicalDescendants().OfType<MapIdEditor>().Single(editor => editor.Name == "DungeonExitField_exitRoom");
        SelectMap(room, "10");
        Assert.Equal("10", draft.Room);
        Assert.Contains(form.GetLogicalDescendants().OfType<TextBlock>(), block => block.Text == Words.T("dungeon.blockedCell"));
    }

    [AvaloniaFact]
    public void Exit_replies_toggle_on_click_and_follow_manual_edits_and_npc_changes()
    {
        using var maps = Maps();
        var first = new DialogueText { Id = 8, Text = "First response" };
        var second = new DialogueText { Id = 9, Text = "Second response" };
        var third = new DialogueText { Id = 10, Text = "Third response" };
        var draft = new DungeonExitDraft(JsonNode.Parse("""{"dungeon":1,"bossRoom":10,"room":20,"cell":5,"npc":1,"replies":[8,999]}""")!.AsObject());
        int changes = 0;
        var form = new DungeonExitForm(draft, new WorldData(), maps,
            id => new NpcDialogueSource { NpcId = id, Replies = id == 1 ? new[] { first, second, third } : new[] { second } },
            Array.Empty<NpcSummary>(), "", () => changes++);
        var window = new Window { Width = 1100, Height = 1400, Content = form };
        window.Show();
        try
        {
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            var list = form.GetLogicalDescendants().OfType<ListBox>().Single(box => box.Name == "DungeonExitReplyList");
            Assert.True(double.IsNaN(form.Height));
            Assert.Equal(402, list.MaxHeight);
            Assert.Equal(0, changes);
            Assert.Contains(first, list.SelectedItems!.Cast<object>());

            void ClickReply(DialogueText reply)
            {
                var row = list.GetVisualDescendants().OfType<ListBoxItem>().Single(item => ReferenceEquals(item.DataContext, reply));
                var point = row.TranslatePoint(new Point(row.Bounds.Width / 2, row.Bounds.Height / 2), window)!.Value;
                window.MouseDown(point, MouseButton.Left, RawInputModifiers.None);
                window.MouseUp(point, MouseButton.Left, RawInputModifiers.None);
                Dispatcher.UIThread.RunJobs();
            }

            ClickReply(second);
            ClickReply(third);
            Assert.Equal("8, 999, 9, 10", draft.Replies);
            Assert.Equal(new long[] { 8, 999, 9, 10 },
                draft.Build()["replies"]!.AsArray().Select(node => node!.GetValue<long>()));
            Assert.Equal(3, list.SelectedItems.Count);
            ClickReply(second);
            Assert.Equal("8, 999, 10", draft.Replies);
            Assert.Equal(new[] { first, third }, list.SelectedItems.Cast<DialogueText>().ToArray());

            var raw = form.GetLogicalDescendants().OfType<TextBox>().Single(box => box.Name == "DungeonExitField_replies");
            raw.Text = "9, 555, invalid";
            Assert.Single(list.SelectedItems.Cast<object>());
            Assert.Contains(second, list.SelectedItems.Cast<object>());
            ClickReply(first);
            Assert.Equal("9, 555, invalid, 8", draft.Replies);

            int beforeNpcChange = changes;
            form.GetLogicalDescendants().OfType<TextBox>().Single(box => box.Name == "DungeonExitField_npc").Text = "2";
            Assert.Equal("9, 555, invalid, 8", draft.Replies);
            Assert.Equal(beforeNpcChange + 1, changes);
            Assert.Single(list.SelectedItems.Cast<object>());
            Assert.Contains(second, list.SelectedItems.Cast<object>());
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void Exit_reply_list_shows_ten_rows_and_scrolls_within_the_page()
    {
        using var maps = Maps();
        var draft = new DungeonExitDraft(JsonNode.Parse("""{"dungeon":1,"bossRoom":10,"room":20,"cell":5,"npc":1}""")!.AsObject());
        var form = new DungeonExitForm(draft, new WorldData(), maps,
            _ => new NpcDialogueSource { Replies = Enumerable.Range(1, 15).Select(id =>
                new DialogueText { Id = id, Text = $"Response {id}" }).ToArray() },
            Array.Empty<NpcSummary>(), "", () => { });
        var scroll = new ScrollViewer { Content = form };
        var window = new Window { Width = 900, Height = 400, Content = scroll };
        window.Show();
        try
        {
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            var list = form.GetLogicalDescendants().OfType<ListBox>().Single(box => box.Name == "DungeonExitReplyList");
            Assert.Equal(402, list.Bounds.Height, 1);
            var replyScroll = list.GetVisualDescendants().OfType<ScrollViewer>().First();
            Assert.Equal(400, replyScroll.Viewport.Height, 1);
            Assert.True(replyScroll.Extent.Height > replyScroll.Viewport.Height);
            Assert.True(form.Bounds.Height > 580);
            Assert.True(scroll.Extent.Height > scroll.Viewport.Height);
        }
        finally { window.Close(); }
    }

    [Fact]
    public void Translation_disambiguation_does_not_choose_different_names()
    {
        Assert.Equal("Bibliothèque du Maître Corbac", DungeonNames.Resolve(new[]
            { "Bibliothèque du Maitre Corbac", "Bibliothèque du Maître Corbac" }));
        Assert.Null(DungeonNames.Resolve(new[] { "Antichambre des Gloursons", "Antichambre du Glourséleste" }));
    }

    [Fact]
    public void Current_client_translates_the_lord_crow_dungeon_when_available()
    {
        string french = Paths.ClientTextFile("fr");
        if (!File.Exists(french) || !File.Exists(Paths.DungeonsJson) || !File.Exists(Paths.WorldDb)) return;
        var data = new DungeonEditorData(Paths.DungeonsJson, Paths.ContentFile("world/dungeons.json"),
            Paths.ContentFile("world/dungeon_exits.json"));
        var errors = new List<string>();
        var names = new DungeonNames(data, ClientText.Open(french, GameLanguage.French, errors.Add), errors.Add);
        Assert.Empty(errors);
        Assert.Equal("Bibliothèque du Maître Corbac", names.Of(3));
    }

    private static void SelectMap(Control root, string query)
    {
        var picker = root.GetLogicalDescendants().OfType<MapField>().Single();
        picker.GetLogicalDescendants().OfType<TextBox>().Single().Text = query;
        Dispatcher.UIThread.RunJobs();
        var list = picker.GetLogicalDescendants().OfType<ListBox>().Single();
        list.SelectedIndex = 0;
        Dispatcher.UIThread.RunJobs();
    }

    private static Button ChipButton(MapChip chip, string name)
        => chip.GetLogicalDescendants().OfType<Button>().Single(button => button.Name == name);

    private static StackPanel RosterRoom(Control root, string id)
        => root.GetLogicalDescendants().OfType<StackPanel>().Single(panel => panel.Name == "RosterRoom_" + id);
}
