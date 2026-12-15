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

namespace Jondo.Unity.Studio.Ui
{
    internal sealed record DungeonItem(int Id, string Name);

    internal sealed class DungeonRequiredItemsEditor : StackPanel
    {
        private readonly IReadOnlyList<DungeonItem> _items;
        private readonly bool _editable;
        private readonly Action<string> _changed;
        private readonly StackPanel _content = new StackPanel { Spacing = 5 };
        private List<RequiredItem>? _rows;

        private sealed class RequiredItem
        {
            public int Id { get; init; }
            public string Count { get; set; } = "1";
            public bool ExplicitCount { get; set; }
        }

        public DungeonRequiredItemsEditor(string value, bool editable, IReadOnlyList<DungeonItem> items, Action<string> changed)
        {
            _items = items;
            _editable = editable;
            _changed = changed;
            Children.Add(_content);
            Load(value);
        }

        private void Load(string value)
        {
            try
            {
                var required = string.IsNullOrWhiteSpace(value) ? new JsonArray() : JsonNode.Parse(value) as JsonArray;
                if (required == null || required.Any(node =>
                    node is not JsonArray pair || pair.Count is < 1 or > 2 ||
                    pair[0] is not JsonValue id || !id.TryGetValue<int>(out int n) || n <= 0 ||
                    (pair.Count == 2 && (pair[1] is not JsonValue count ||
                        (!count.TryGetValue<int>(out _) && !count.TryGetValue<string>(out _))))))
                    throw new InvalidOperationException(Words.T("dungeon.requiredPairs"));
                _rows = required.Select(node =>
                {
                    var pair = (JsonArray)node!;
                    return new RequiredItem
                    {
                        Id = pair[0]!.GetValue<int>(),
                        Count = pair.Count < 2 ? "1" : pair[1] is JsonValue count && count.TryGetValue<int>(out int quantity)
                            ? quantity.ToString(CultureInfo.InvariantCulture) : pair[1]!.GetValue<string>(),
                        ExplicitCount = pair.Count == 2,
                    };
                }).ToList();
                Render();
            }
            catch (Exception ex) when (ex is JsonException or InvalidOperationException)
            {
                _rows = null;
                _content.Children.Clear();
                _content.Children.Add(new TextBlock { Text = ex.Message, Foreground = Skin.WrongBrush, TextWrapping = TextWrapping.Wrap });
                var raw = new TextBox { Text = value, IsReadOnly = !_editable, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap };
                raw.PropertyChanged += (_, e) => { if (e.Property == TextBox.TextProperty) _changed(raw.Text ?? ""); };
                _content.Children.Add(raw);
                var refresh = new Button { Content = Words.T("dungeon.refreshItems"), IsEnabled = _editable };
                refresh.Click += (_, _) => Load(raw.Text ?? "");
                _content.Children.Add(refresh);
            }
        }

        private void Update()
        {
            var result = new JsonArray();
            foreach (var row in _rows!)
            {
                var pair = new JsonArray { row.Id };
                if (row.ExplicitCount)
                    pair.Add(int.TryParse(row.Count, NumberStyles.Integer, CultureInfo.InvariantCulture, out int count)
                        ? JsonValue.Create(count) : JsonValue.Create(row.Count));
                result.Add(pair);
            }
            _changed(result.ToJsonString());
        }

        private void Add(int id)
        {
            _rows!.Add(new RequiredItem { Id = id, ExplicitCount = true });
            Update();
            Render();
        }

        private void Render()
        {
            _content.Children.Clear();
            if (_rows == null) return;
            for (int i = 0; i < _rows.Count; i++)
            {
                int index = i;
                var item = _rows[i];
                string name = _items.FirstOrDefault(found => found.Id == item.Id)?.Name ?? "";
                var row = new Grid { Name = "RequiredItem_" + index, ColumnDefinitions = new ColumnDefinitions("*,90,Auto") };
                row.Children.Add(new TextBlock { Text = name.Length > 0 ? $"{item.Id}  {name}" : item.Id.ToString(CultureInfo.InvariantCulture),
                    VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap });
                var count = new TextBox { Name = "RequiredItemCount", Text = item.Count, IsReadOnly = !_editable, Margin = new Thickness(6, 0, 6, 0) };
                ToolTip.SetTip(count, Words.T("dungeon.itemCount"));
                count.PropertyChanged += (_, e) =>
                {
                    if (e.Property != TextBox.TextProperty) return;
                    item.Count = count.Text ?? "";
                    item.ExplicitCount = true;
                    Update();
                };
                Grid.SetColumn(count, 1); row.Children.Add(count);
                var remove = new Button { Name = "RequiredItemRemove", Content = "×", IsVisible = _editable };
                ToolTip.SetTip(remove, Words.T("dungeon.removeItem"));
                remove.Click += (_, _) => { _rows.RemoveAt(index); Update(); Render(); };
                Grid.SetColumn(remove, 2); row.Children.Add(remove);
                _content.Children.Add(row);
            }
            if (!_editable) return;
            var search = Picker.Of(_items, item => item.Name, item => item.Id, Words.T("dungeon.itemSearch"),
                item => Add(item.Id), double.NaN);
            search.Name = "RequiredItemSearch";
            _content.Children.Add(Picker.WithManualId(search, "RequiredItemAddId", Words.T("dungeon.addItemId"),
                _ => true, Add));
        }
    }
}
