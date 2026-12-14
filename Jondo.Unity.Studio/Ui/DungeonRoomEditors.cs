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
    internal static class DungeonRooms
    {
        public static List<long> Parse(string value)
            => value.Split(new[] { ',', ';', ' ', '\r', '\n', '\t' }, StringSplitOptions.RemoveEmptyEntries)
                .Select(text => long.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out long id) ? id : 0)
                .Where(id => id > 0).Distinct().ToList();

        public static string Label(MapCatalogue maps, long id)
        {
            var place = maps.Of(id);
            return place == null ? id.ToString(CultureInfo.InvariantCulture) :
                $"{id}  ·  {place.Where}" + (place.Area.Length > 0 ? $"  ·  {place.Area}" : "");
        }

        public static RoomChoice[] Choices(MapCatalogue maps, IEnumerable<long> rooms)
            => rooms.Select(room => new RoomChoice(room, Label(maps, room))).ToArray();

        internal sealed record RoomChoice(long Id, string Label)
        {
            public override string ToString() => Label;
        }
    }

    internal sealed class DungeonEmptyRoomsEditor : StackPanel
    {
        private readonly MapCatalogue _maps;
        private readonly bool _editable;
        private readonly Action<string> _changed;
        private readonly List<string> _selected;
        private List<long> _rooms;

        public DungeonEmptyRoomsEditor(string value, string rooms, bool editable, MapCatalogue maps, Action<string> changed)
        {
            _maps = maps;
            _editable = editable;
            _changed = changed;
            _selected = value.Split(new[] { ',', ';', ' ', '\r', '\n', '\t' }, StringSplitOptions.RemoveEmptyEntries).ToList();
            _rooms = DungeonRooms.Parse(rooms);
            Spacing = 4;
            Render();
        }

        public void SetRooms(string value) { _rooms = DungeonRooms.Parse(value); Render(); }

        private void Update() { _changed(string.Join(", ", _selected)); Render(); }

        private void Render()
        {
            Children.Clear();
            var tags = new WrapPanel();
            for (int i = 0; i < _selected.Count; i++)
            {
                int index = i;
                string id = _selected[i];
                var tag = new Button
                {
                    Content = id + (_editable ? "  ×" : ""),
                    Margin = new Thickness(0, 0, 4, 4),
                    Padding = new Thickness(8, 3),
                    IsEnabled = _editable,
                };
                if (long.TryParse(id, out long map))
                {
                    ToolTip.SetTip(tag, DungeonRooms.Label(_maps, map));
                    if (!_rooms.Contains(map)) tag.Foreground = Skin.WrongBrush;
                }
                tag.Click += (_, _) => { _selected.RemoveAt(index); Update(); };
                tags.Children.Add(tag);
            }
            Children.Add(tags);
            if (_selected.Any(text => !long.TryParse(text, out long id) || !_rooms.Contains(id)))
                Children.Add(new TextBlock { Text = Words.T("dungeon.rosterNotRoom"), Foreground = Skin.WrongBrush, TextWrapping = TextWrapping.Wrap });
            if (!_editable) return;
            var existing = _selected.Where(text => long.TryParse(text, out _)).Select(long.Parse).ToHashSet();
            var choices = DungeonRooms.Choices(_maps, _rooms.Where(room => !existing.Contains(room)));
            var add = new ComboBox
            {
                Name = "EmptyRoomChoice", PlaceholderText = Words.T("dungeon.rosterAddRoom"),
                ItemsSource = choices, HorizontalAlignment = HorizontalAlignment.Stretch, IsEnabled = choices.Length > 0,
            };
            add.SelectionChanged += (_, _) =>
            {
                if (add.SelectedItem is not DungeonRooms.RoomChoice room) return;
                _selected.Add(room.Id.ToString(CultureInfo.InvariantCulture));
                Update();
            };
            Children.Add(add);
        }
    }

    internal sealed class DungeonNextEditor : StackPanel
    {
        private readonly MapCatalogue _maps;
        private readonly bool _editable;
        private readonly Action<string> _changed;
        private readonly StackPanel _content = new StackPanel { Spacing = 5 };
        private List<long> _rooms;
        private JsonObject? _next;

        public DungeonNextEditor(string value, string rooms, bool editable, MapCatalogue maps, Action<string> changed)
        {
            _maps = maps;
            _editable = editable;
            _changed = changed;
            _rooms = DungeonRooms.Parse(rooms);
            Children.Add(_content);
            Load(value);
        }

        public void SetRooms(string value) { _rooms = DungeonRooms.Parse(value); if (_next != null) Render(); }

        private void Load(string value)
        {
            try
            {
                var next = string.IsNullOrWhiteSpace(value) ? new JsonObject() : JsonNode.Parse(value) as JsonObject;
                if (next == null || next.Any(pair =>
                    !long.TryParse(pair.Key, NumberStyles.None, CultureInfo.InvariantCulture, out long source) || source <= 0 ||
                    pair.Value is not JsonValue id || !id.TryGetValue<long>(out long destination) || destination < 0))
                    throw new InvalidOperationException(Words.T("dungeon.nextRooms"));
                _next = next;
                Render();
            }
            catch (Exception ex) when (ex is JsonException or InvalidOperationException)
            {
                _next = null;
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

        private void Update() { _changed(_next!.ToJsonString()); Render(); }

        private void Render()
        {
            _content.Children.Clear();
            if (_next == null) return;
            foreach (var pair in _next)
            {
                string key = pair.Key;
                long source = long.Parse(key, CultureInfo.InvariantCulture);
                long destination = pair.Value!.GetValue<long>();
                var row = new Grid { Name = "NextRoom_" + key, ColumnDefinitions = new ColumnDefinitions("*,*,Auto") };
                var sourceText = new TextBlock { Text = DungeonRooms.Label(_maps, source), VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap };
                row.Children.Add(sourceText);
                var targets = _rooms.ToList();
                if (destination > 0 && !targets.Contains(destination)) targets.Add(destination);
                var choices = DungeonRooms.Choices(_maps, targets);
                var target = new ComboBox
                {
                    Name = "NextTarget", ItemsSource = choices, IsEnabled = _editable,
                    PlaceholderText = Words.T("dungeon.nextTarget"),
                    SelectedItem = choices.FirstOrDefault(choice => choice.Id == destination),
                    HorizontalAlignment = HorizontalAlignment.Stretch, Margin = new Thickness(6, 0, 6, 0),
                };
                target.SelectionChanged += (_, _) =>
                {
                    if (target.SelectedItem is not DungeonRooms.RoomChoice choice) return;
                    _next[key] = choice.Id;
                    Update();
                };
                Grid.SetColumn(target, 1); row.Children.Add(target);
                var remove = new Button { Name = "NextRemove", Content = "×", IsVisible = _editable };
                ToolTip.SetTip(remove, Words.T("dungeon.rosterRemoveMap"));
                remove.Click += (_, _) => { _next.Remove(key); Update(); };
                Grid.SetColumn(remove, 2); row.Children.Add(remove);
                _content.Children.Add(row);
                if (!_rooms.Contains(source) || destination > 0 && !_rooms.Contains(destination))
                    _content.Children.Add(new TextBlock { Text = Words.T("dungeon.rosterNotRoom"), Foreground = Skin.WrongBrush, TextWrapping = TextWrapping.Wrap });
                if (destination == 0)
                    _content.Children.Add(new TextBlock { Text = Words.T("dungeon.nextTargetRequired"), Foreground = Skin.WrongBrush, TextWrapping = TextWrapping.Wrap });
            }
            if (!_editable) return;
            var existing = _next.Select(pair => long.Parse(pair.Key, CultureInfo.InvariantCulture)).ToHashSet();
            var sources = DungeonRooms.Choices(_maps, _rooms.Where(room => !existing.Contains(room)));
            var add = new ComboBox
            {
                Name = "NextSource", PlaceholderText = Words.T("dungeon.nextSource"), ItemsSource = sources,
                HorizontalAlignment = HorizontalAlignment.Stretch, IsEnabled = sources.Length > 0,
            };
            add.SelectionChanged += (_, _) =>
            {
                if (add.SelectedItem is not DungeonRooms.RoomChoice room) return;
                _next.Add(room.Id.ToString(CultureInfo.InvariantCulture), JsonValue.Create(0L));
                Update();
            };
            _content.Children.Add(add);
        }
    }
}
