using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Jondo.Unity.Launcher;
using Jondo.Unity.Studio.Data;
using Jondo.Unity.Studio.Ui;
using Microsoft.Data.Sqlite;

namespace Jondo.Unity.Studio.Pages
{
    public sealed class DungeonsPage : IStudioPage
    {
        private DungeonEditorData? _data;
        private readonly WorldData _world;
        private MapCatalogue? _maps;
        private NpcCatalogue? _npcs;
        private IReadOnlyList<NpcSummary>? _npcList;
        private IReadOnlyList<MonsterSummary>? _monsterList;
        private IReadOnlyList<DungeonItem>? _itemList;
        private DungeonNames? _names;
        private string _catalogueProblems = "", _nameProblems = "";
        private int _catalogueRevision = -1, _namesRevision = -1;
        private int _selected = -1, _exitIndex = -1;
        private bool _newDungeon, _newExit, _exitDirty;
        private DungeonRecordDraft? _record;
        private DungeonExitDraft? _exit;
        private string _search = "", _newId = "";

        public DungeonsPage(WorldData world) => _world = world;
        internal DungeonsPage(WorldData world, DungeonEditorData data) { _world = world; _data = data; }
        public string TitleKey => "nav.dungeons";

        public Control Build()
        {
            try
            {
                _data ??= new DungeonEditorData(Paths.DungeonsJson,
                    Paths.ContentFile("world/dungeons.json"), Paths.ContentFile("world/dungeon_exits.json"));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidDataException or ArgumentException)
            {
                return new TextBlock { Text = ex.Message, Foreground = Skin.WrongBrush, TextWrapping = TextWrapping.Wrap };
            }
            var data = _data;
            var status = new TextBlock { Foreground = Skin.WrongBrush, TextWrapping = TextWrapping.Wrap };
            var search = new TextBox { Name = "DungeonSearch", Text = _search, Watermark = Words.T("dungeon.search") };
            var list = new ListBox { Name = "DungeonList" };
            var nameProblems = new TextBlock { Foreground = Skin.WrongBrush, TextWrapping = TextWrapping.Wrap };
            var idBox = new TextBox { Text = _newId, Watermark = "ID", Width = 100 };
            var add = new Button { Content = Words.T("dungeon.new") };
            var host = new ContentControl();
            bool updating = false;
            bool confirmingRemoval = false;

            bool Dirty() => (_record?.Dirty ?? false) || _newDungeon || _exitDirty;
            void ShowStatus(string message = "")
                => status.Text = message.Length > 0 ? message : Dirty() ? Words.T("common.unsaved") : "";

            void LoadExit(int index)
            {
                _exitIndex = index;
                _newExit = false;
                _exitDirty = false;
                _exit = index < 0 ? null : new DungeonExitDraft(data.Exits[index]);
            }

            void SelectDungeon(int id)
            {
                _selected = id;
                _newDungeon = false;
                _record = id < 0 ? null : new DungeonRecordDraft(data.Dungeon(id), data.IsAuthored(id));
                var exits = id < 0 ? Array.Empty<(int Index, JsonObject Exit)>() : data.ExitsFor(id);
                LoadExit(exits.Count == 1 ? exits[0].Index : -1);
            }

            void EnsureNames()
            {
                if (_names != null && _namesRevision == _world.TextRevision) return;
                var problems = new List<string>();
                _names = new DungeonNames(data, _world.Text, problems.Add);
                _nameProblems = string.Join(Environment.NewLine, problems);
                _namesRevision = _world.TextRevision;
            }

            void EnsureCatalogues()
            {
                if (_maps != null && _npcs != null && _catalogueRevision == _world.TextRevision) return;
                _maps?.Dispose();
                _npcs?.Dispose();
                var problems = new List<string>();
                _maps = new MapCatalogue(_world.Text, problems.Add, _world.NpcsPerMap());
                _npcs = new NpcCatalogue(_world.Text, problems.Add);
                try { _maps.All(); }
                catch (SqliteException ex) { problems.Add(ex.Message); }
                try { _npcList = _npcs.All(); }
                catch (SqliteException ex) { problems.Add(ex.Message); _npcList = Array.Empty<NpcSummary>(); }
                using (var monsters = new MonsterCatalogue(_world.Text, problems.Add))
                {
                    try { _monsterList = monsters.All(); }
                    catch (SqliteException ex) { problems.Add(ex.Message); _monsterList = Array.Empty<MonsterSummary>(); }
                }
                using (var details = new NpcDetails(_world.Text, problems.Add))
                {
                    try
                    {
                        _itemList = details.ItemNames().Select(item => new DungeonItem(item.Key, item.Value))
                            .OrderBy(item => item.Name, StringComparer.CurrentCultureIgnoreCase).ThenBy(item => item.Id).ToArray();
                    }
                    catch (SqliteException ex) { problems.Add(ex.Message); _itemList = Array.Empty<DungeonItem>(); }
                }
                _catalogueProblems = string.Join(Environment.NewLine, problems);
                _catalogueRevision = _world.TextRevision;
            }

            void Render()
            {
                if (_record == null) { host.Content = null; ShowStatus(); return; }
                EnsureCatalogues();
                var section = new StackPanel { Spacing = 8, Margin = new Thickness(12, 0, 0, 0) };
                section.Children.Add(new TextBlock
                {
                    Text = Words.T("dungeon.recordTitle", _selected),
                    FontWeight = FontWeight.Bold, FontSize = 17,
                });
                var recordSave = new Button { Name = "DungeonSave", Content = Words.T("common.save"), IsEnabled = _record.Dirty || _newDungeon };
                var recordDiscard = new Button { Name = "DungeonDiscard", Content = Words.T("dungeon.discard"), IsEnabled = recordSave.IsEnabled };
                section.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { recordSave, recordDiscard } });
                section.Children.Add(new TextBlock { Text = Words.T("dungeon.fieldsHint"), Foreground = Skin.TextSoftBrush, TextWrapping = TextWrapping.Wrap });
                if (_catalogueProblems.Length > 0)
                    section.Children.Add(new TextBlock { Text = _catalogueProblems, Foreground = Skin.WrongBrush, TextWrapping = TextWrapping.Wrap });
                var fields = new Grid { ColumnDefinitions = new ColumnDefinitions("190,*") };
                int rowNumber = 0;
                var roomDependents = new List<Action<string>>();
                Border Divider() => new Border { Name = "DungeonSectionSeparator", Background = Skin.LineBrush,
                    Height = 1, Margin = new Thickness(0, 8, 0, 8) };
                void Separate()
                {
                    if (fields.Children.LastOrDefault() is Border { Name: "DungeonSectionSeparator" }) return;
                    fields.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
                    var separator = Divider();
                    Grid.SetRow(separator, rowNumber++);
                    Grid.SetColumnSpan(separator, 2);
                    fields.Children.Add(separator);
                }
                foreach (string field in _record.Fields)
                {
                    bool multiline = field is "rooms" or "bosses" or "required" or "empty" or "quarry" or "roster"
                        or "alone" or "next" or "hub" or "colours" or "lingering" or "why";
                    if (multiline) Separate();
                    fields.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
                    var label = new TextBlock { Text = FieldLabel(field), VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 8, 5) };
                    void SetValue(string value)
                    {
                        _record.Set(field, value);
                        recordSave.IsEnabled = _record.Dirty || _newDungeon;
                        recordDiscard.IsEnabled = recordSave.IsEnabled;
                        ShowStatus();
                    }
                    Control input;
                    if (field is "entrance" or "exit")
                    {
                        var map = new MapIdEditor(_maps!, _record.Value(field), _record.Editable(field), SetValue, allowClear: true)
                        { Name = "DungeonField_" + field };
                        input = map;
                    }
                    else if (field == "rooms")
                        input = new MapTagsEditor(_maps!, _record.Value(field), _record.Editable(field), value =>
                        {
                            SetValue(value);
                            foreach (var update in roomDependents) update(value);
                        })
                        { Name = "DungeonField_" + field };
                    else if (field == "empty")
                    {
                        var empty = new DungeonEmptyRoomsEditor(_record.Value(field), _record.Value("rooms"),
                            _record.Editable(field), _maps!, SetValue) { Name = "DungeonField_" + field };
                        roomDependents.Add(empty.SetRooms);
                        input = empty;
                    }
                    else if (field == "bosses")
                        input = new MonsterTagsEditor(_record.Value(field), _record.Editable(field), _monsterList!, SetValue)
                        { Name = "DungeonField_" + field };
                    else if (field == "required")
                        input = new DungeonRequiredItemsEditor(_record.Value(field), _record.Editable(field), _itemList!, SetValue)
                        { Name = "DungeonField_" + field };
                    else if (field is "keyring" or "autoGroup" or "door" or "bossAlone" or "lobby")
                    {
                        string value = _record.Value(field);
                        if (value is "" or "0" or "1")
                        {
                            var check = new CheckBox { Name = "DungeonField_" + field, IsChecked = value == "1", IsEnabled = _record.Editable(field) };
                            check.IsCheckedChanged += (_, _) => SetValue(check.IsChecked == true ? "1" : "0");
                            input = check;
                        }
                        else
                        {
                            var invalid = new TextBox { Name = "DungeonField_" + field, Text = value, IsReadOnly = !_record.Editable(field) };
                            invalid.TextChanged += (_, _) => SetValue(invalid.Text ?? "");
                            input = invalid;
                        }
                    }
                    else if (field is "roster" or "quarry" or "alone")
                    {
                        var editor = new DungeonRosterEditor(_record.Value(field), _record.Value("rooms"),
                            _record.Editable(field), _maps!, _monsterList!, SetValue, field) { Name = "DungeonField_" + field };
                        roomDependents.Add(editor.SetRooms);
                        input = editor;
                    }
                    else if (field == "next")
                    {
                        var next = new DungeonNextEditor(_record.Value(field), _record.Value("rooms"),
                            _record.Editable(field), _maps!, SetValue) { Name = "DungeonField_" + field };
                        roomDependents.Add(next.SetRooms);
                        input = next;
                    }
                    else
                    {
                        var box = new TextBox { Name = "DungeonField_" + field, Text = _record.Value(field), IsReadOnly = !_record.Editable(field) };
                        if (field is "why" or "hub" or "lingering" or "colours")
                        { box.AcceptsReturn = true; box.TextWrapping = TextWrapping.Wrap; box.MinHeight = 65; }
                        box.TextChanged += (_, _) => SetValue(box.Text ?? "");
                        if (field == "name")
                        {
                            string translated = _names?.Of(_selected) ?? "";
                            var translation = new TextBlock { Name = "DungeonTranslatedName",
                                Text = translated.Length > 0 ? translated : Words.T("dungeon.translationUnavailable"),
                                Foreground = Skin.TextSoftBrush, TextWrapping = TextWrapping.Wrap,
                                VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0) };
                            var names = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*") };
                            Grid.SetColumn(translation, 1);
                            names.Children.Add(box);
                            names.Children.Add(translation);
                            input = names;
                        }
                        else input = box;
                    }
                    input.Margin = new Thickness(0, 0, 0, 5);
                    Grid.SetRow(label, rowNumber); Grid.SetRow(input, rowNumber); Grid.SetColumn(input, 1);
                    fields.Children.Add(label); fields.Children.Add(input); rowNumber++;
                    if (multiline) Separate();
                }
                section.Children.Add(fields);

                recordSave.Click += (_, _) =>
                {
                    try
                    {
                        data.SaveDungeon(_selected, _record.Build());
                        _newDungeon = false;
                        _record = new DungeonRecordDraft(data.Dungeon(_selected), data.IsAuthored(_selected));
                        Find(); Render(); ShowStatus(Words.T("common.saved"));
                    }
                    catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or JsonException or InvalidOperationException or ArgumentException)
                    { ShowStatus(ex.Message); }
                };
                recordDiscard.Click += (_, _) =>
                {
                    if (_newDungeon)
                    {
                        if (_exitDirty) { ShowStatus(Words.T("dungeon.saveFirst")); return; }
                        SelectDungeon(-1); Find(); Render(); return;
                    }
                    _record = new DungeonRecordDraft(data.Dungeon(_selected), data.IsAuthored(_selected));
                    Render();
                };

                section.Children.Add(Divider());
                section.Children.Add(new TextBlock { Text = Words.T("dungeon.exitTitle"), FontWeight = FontWeight.Bold, FontSize = 17, Margin = new Thickness(0, 14, 0, 0) });
                bool multipleExits = data.ExitsFor(_selected).Count > 1;
                var exitAdd = new Button { Name = "DungeonExitAdd", Content = Words.T("dungeon.addExit"),
                    IsVisible = _exit == null && !multipleExits, IsEnabled = !_newDungeon && !multipleExits };
                var exitSave = new Button { Name = "DungeonExitSave", Content = Words.T("common.save"), IsEnabled = _exitDirty };
                var exitDiscard = new Button { Name = "DungeonExitDiscard", Content = Words.T("dungeon.discard"), IsEnabled = _exitDirty };
                var exitRemove = new Button { Name = "DungeonExitRemove", Content = Words.T("dungeon.removeExit"), IsEnabled = _exit != null && !_newExit && !_exitDirty };
                section.Children.Add(new WrapPanel { Children = { exitAdd, exitSave, exitDiscard, exitRemove } });
                if (multipleExits)
                    section.Children.Add(new TextBlock { Name = "DungeonMultipleExits", Text = Words.T("dungeon.multipleExits", _selected),
                        Foreground = Skin.WrongBrush, TextWrapping = TextWrapping.Wrap });
                else if (_exit == null)
                    section.Children.Add(new TextBlock { Text = Words.T("dungeon.noExits"), Foreground = Skin.TextSoftBrush });
                else
                {
                    var form = new DungeonExitForm(_exit, _world, _maps!, _npcs!.Source, _npcList!, _catalogueProblems, () =>
                    {
                        confirmingRemoval = false;
                        _exitDirty = true;
                        exitSave.IsEnabled = exitDiscard.IsEnabled = true;
                        exitRemove.IsEnabled = false;
                        ShowStatus();
                    });
                    section.Children.Add(form);
                }
                exitAdd.Click += (_, _) =>
                {
                    if (_exitDirty || _exit != null || multipleExits) { ShowStatus(Words.T("dungeon.saveFirst")); return; }
                    _exitIndex = -1; _newExit = true; _exitDirty = true;
                    _exit = new DungeonExitDraft(new JsonObject { ["dungeon"] = _selected, ["npc"] = 0, ["replies"] = new JsonArray() });
                    Render();
                };
                exitDiscard.Click += (_, _) =>
                {
                    LoadExit(_newExit ? -1 : _exitIndex);
                    Render();
                };
                exitSave.Click += (_, _) =>
                {
                    try
                    {
                        if (_exit == null) throw new InvalidOperationException(Words.T("dungeon.noExit"));
                        var result = _exit.Build();
                        result["dungeon"] = _selected;
                        data.SaveExit(_newExit ? null : _exitIndex, result);
                        int savedIndex = _newExit ? data.Exits.Count - 1 : _exitIndex;
                        LoadExit(savedIndex);
                        Render(); ShowStatus(Words.T("common.saved"));
                    }
                    catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or JsonException or InvalidOperationException or FormatException or ArgumentException)
                    { ShowStatus(ex.Message); }
                };
                exitRemove.Click += (_, _) =>
                {
                    if (!confirmingRemoval) { confirmingRemoval = true; ShowStatus(Words.T("dungeon.confirmRemove")); return; }
                    try
                    {
                        data.RemoveExit(_exitIndex);
                        confirmingRemoval = false;
                        LoadExit(-1);
                        Render(); ShowStatus(Words.T("common.saved"));
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
                    { confirmingRemoval = false; ShowStatus(ex.Message); }
                };
                section.Children.Add(Divider());
                host.Content = new ScrollViewer { Content = section, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto };
                ShowStatus();
            }

            void Find()
            {
                _search = search.Text ?? "";
                EnsureNames();
                nameProblems.Text = _nameProblems;
                var rows = data.DungeonIds.Select(id =>
                {
                    var dungeon = data.Dungeon(id);
                    string translated = _names!.Of(id);
                    string translation = translated.Length > 0 ? $"  ·  {translated}" : "";
                    return new Item(id, $"{id}  ·  {dungeon["name"]}{translation}  {(data.IsAuthored(id) || data.IsOverridden(id) ? "✎" : "")}", dungeon.ToJsonString());
                }).Where(item => item.Matches(_search)).ToArray();
                updating = true;
                list.ItemsSource = rows;
                list.SelectedItem = rows.FirstOrDefault(item => item.Id == _selected);
                updating = false;
            }
            search.TextChanged += (_, _) => Find();
            list.SelectionChanged += (_, _) =>
            {
                if (updating || list.SelectedItem is not Item item || item.Id == _selected) return;
                if (Dirty())
                {
                    updating = true; list.SelectedItem = list.Items.Cast<Item>().FirstOrDefault(row => row.Id == _selected); updating = false;
                    ShowStatus(Words.T("dungeon.saveFirst")); return;
                }
                confirmingRemoval = false;
                SelectDungeon(item.Id); Render();
            };
            add.Click += (_, _) =>
            {
                if (Dirty()) { ShowStatus(Words.T("dungeon.saveFirst")); return; }
                _newId = idBox.Text ?? "";
                if (!int.TryParse(_newId, out int id) || id <= 0 || data.DungeonIds.Contains(id))
                { ShowStatus(Words.T("dungeon.newId")); return; }
                _selected = id; _newDungeon = true; LoadExit(-1);
                _record = new DungeonRecordDraft(new JsonObject { ["name"] = "", ["rooms"] = new JsonArray() }, true);
                Find(); Render();
            };
            var controls = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { idBox, add } };
            var left = new DockPanel { MinWidth = 250 };
            DockPanel.SetDock(search, Dock.Top); left.Children.Add(search);
            DockPanel.SetDock(nameProblems, Dock.Top); left.Children.Add(nameProblems);
            left.Children.Add(list);
            var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("300,*") };
            grid.Children.Add(left); Grid.SetColumn(host, 1); grid.Children.Add(host);
            var panel = new DockPanel { LastChildFill = true };
            var notice = new TextBlock { Text = Words.T("dungeon.notice"), Foreground = Skin.TextSoftBrush, TextWrapping = TextWrapping.Wrap };
            DockPanel.SetDock(notice, Dock.Top); panel.Children.Add(notice);
            DockPanel.SetDock(controls, Dock.Top); panel.Children.Add(controls);
            DockPanel.SetDock(status, Dock.Bottom); panel.Children.Add(status);
            panel.Children.Add(grid);
            Find(); Render();
            return panel;
        }

        private static string FieldLabel(string field)
        {
            string key = "dungeon.field." + field;
            string translated = Words.T(key);
            return translated == key ? field : translated;
        }

        private sealed record Item(int Id, string Label, string Details)
        {
            public bool Matches(string query) => $"{Label} {Details}".Contains(query.Trim(), StringComparison.CurrentCultureIgnoreCase);
            public override string ToString() => Label;
        }
    }
}
