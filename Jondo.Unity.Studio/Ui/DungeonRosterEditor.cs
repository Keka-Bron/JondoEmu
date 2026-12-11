using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Jondo.Unity.Studio.Data;

namespace Jondo.Unity.Studio.Ui
{
    internal sealed class DungeonRosterEditor : StackPanel
    {
        private readonly MapCatalogue _maps;
        private readonly IReadOnlyList<MonsterSummary> _monsters;
        private readonly string _field;
        private readonly bool _editable;
        private readonly Action<string> _changed;
        private readonly StackPanel _content = new StackPanel { Spacing = 6 };
        private JsonObject? _roster;
        private List<long> _rooms = new();

        public DungeonRosterEditor(string value, string rooms, bool editable, MapCatalogue maps,
            IReadOnlyList<MonsterSummary> monsters, Action<string> changed, string field = "roster")
        {
            _maps = maps;
            _monsters = monsters;
            _field = field;
            _editable = editable;
            _changed = changed;
            Children.Add(_content);
            SetRooms(rooms, render: false);
            Load(value);
        }

        public void SetRooms(string value) => SetRooms(value, render: true);

        private void SetRooms(string value, bool render)
        {
            _rooms = DungeonRooms.Parse(value);
            if (render && _roster != null) Render();
        }

        private void Load(string value)
        {
            try
            {
                var roster = string.IsNullOrWhiteSpace(value) ? new JsonObject() : JsonNode.Parse(value) as JsonObject;
                if (roster == null || roster.Any(pair =>
                    !long.TryParse(pair.Key, NumberStyles.None, CultureInfo.InvariantCulture, out long map) || map <= 0 ||
                    pair.Value is not JsonArray list || list.Any(node =>
                        node is not JsonValue id || !id.TryGetValue<int>(out int monster) || monster <= 0)))
                    throw new InvalidOperationException(Words.T("dungeon.roomMonsters", _field));
                _roster = roster;
                Render();
            }
            catch (Exception ex) when (ex is JsonException or InvalidOperationException)
            {
                _roster = null;
                _content.Children.Clear();
                _content.Children.Add(new TextBlock { Text = ex.Message, Foreground = Skin.WrongBrush, TextWrapping = TextWrapping.Wrap });
                var raw = new TextBox { Text = value, IsReadOnly = !_editable, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap };
                raw.PropertyChanged += (_, e) => { if (e.Property == TextBox.TextProperty) _changed(raw.Text ?? ""); };
                _content.Children.Add(raw);
                var refresh = new Button { Content = Words.T("dungeon.refreshMaps"), IsEnabled = _editable };
                refresh.Click += (_, _) => Load(raw.Text ?? "");
                _content.Children.Add(refresh);
            }
        }

        private void Update()
        {
            _changed(_roster!.ToJsonString());
            Render();
        }

        private void Render()
        {
            _content.Children.Clear();
            if (_roster == null) return;
            foreach (var pair in _roster)
            {
                string key = pair.Key;
                long map = long.Parse(key, CultureInfo.InvariantCulture);
                var monsters = (JsonArray)pair.Value!;
                var row = new StackPanel { Name = "RosterRoom_" + key, Spacing = 4 };
                var header = new DockPanel();
                var remove = new Button { Name = "RosterRemoveRoom", Content = "×", IsVisible = _editable, HorizontalAlignment = HorizontalAlignment.Right };
                ToolTip.SetTip(remove, Words.T("dungeon.rosterRemoveMap"));
                remove.Click += (_, _) => { _roster.Remove(key); Update(); };
                DockPanel.SetDock(remove, Dock.Right);
                header.Children.Add(remove);
                header.Children.Add(new TextBlock { Text = DungeonRooms.Label(_maps, map), VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap });
                row.Children.Add(header);
                if (!_rooms.Contains(map))
                    row.Children.Add(new TextBlock { Text = Words.T("dungeon.rosterNotRoom"), Foreground = Skin.WrongBrush, TextWrapping = TextWrapping.Wrap });
                var editor = new MonsterTagsEditor(string.Join(", ", monsters.Select(node => node!.GetValue<int>())),
                    _editable, _monsters, text =>
                {
                    monsters.Clear();
                    foreach (string id in text.Split(new[] { ", " }, StringSplitOptions.RemoveEmptyEntries))
                        monsters.Add(int.Parse(id, CultureInfo.InvariantCulture));
                    Update();
                }, allowDuplicates: _field == "alone");
                row.Children.Add(editor);
                if (_field == "roster" && monsters.Count == 0)
                    row.Children.Add(new TextBlock { Text = Words.T("dungeon.rosterEmpty"), Foreground = Skin.TextSoftBrush, TextWrapping = TextWrapping.Wrap });
                _content.Children.Add(row);
            }
            if (_editable)
            {
                var existing = _roster.Select(pair => long.Parse(pair.Key, CultureInfo.InvariantCulture)).ToHashSet();
                var choices = DungeonRooms.Choices(_maps, _rooms.Where(room => !existing.Contains(room)));
                var add = new ComboBox
                {
                    Name = "RosterRoomChoice",
                    PlaceholderText = Words.T("dungeon.rosterAddRoom"),
                    ItemsSource = choices,
                    HorizontalAlignment = HorizontalAlignment.Stretch,
                    IsEnabled = choices.Length > 0,
                };
                add.SelectionChanged += (_, _) =>
                {
                    if (add.SelectedItem is not DungeonRooms.RoomChoice room) return;
                    _roster.Add(room.Id.ToString(CultureInfo.InvariantCulture), new JsonArray());
                    Update();
                };
                _content.Children.Add(add);
            }
        }

    }
}
