using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Input;
using Jondo.Unity.Studio.Data;

namespace Jondo.Unity.Studio.Ui
{
    internal sealed class MapIdEditor : StackPanel
    {
        public string Value { get; private set; }
        public TextBlock Description { get; }
        public event Action? ValueChanged;
        private readonly Action<string> _setValue;

        internal void SetValue(string value) => _setValue(value);

        public MapIdEditor(MapCatalogue maps, string value, bool editable, Action<string> changed, bool allowClear = false)
        {
            Value = value;
            Description = new TextBlock { Name = "MapDescription", Foreground = Skin.TextSoftBrush,
                VerticalAlignment = VerticalAlignment.Top, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(8, 8, 0, 0) };
            void Describe()
            {
                var place = long.TryParse(Value, out long id) && id > 0 ? maps.Of(id) : null;
                Description.Text = place == null ? Value : place.Area.Length > 0
                    ? $"{place.MapId} {place.Area} {place.Where}" : $"{place.MapId} {place.Where}";
            }
            Describe();
            _setValue = next => { Value = next; Describe(); };
            if (editable)
            {
                var search = new MapField(maps, double.NaN, compact: true);
                if (long.TryParse(value, out long initial)) search.Set(initial);
                Button? clear = null;
                void SetValue(string next)
                {
                    if (Value == next) return;
                    Value = next;
                    search.Set(long.TryParse(next, out long id) ? id : 0);
                    Describe();
                    if (clear != null) clear.IsVisible = Value.Length > 0;
                    changed(Value);
                    ValueChanged?.Invoke();
                }
                _setValue = SetValue;
                search.Chosen += place => SetValue(place.MapId.ToString());
                ToolTip.SetTip(search.SearchInput, Words.T("dungeon.mapIdEnter"));
                search.SearchInput.KeyDown += (_, e) =>
                {
                    if (e.Key != Key.Enter || !long.TryParse(search.SearchInput.Text, out long id) || id <= 0) return;
                    SetValue(id.ToString());
                    search.ClearSearch();
                    e.Handled = true;
                };
                if (allowClear)
                {
                    clear = new Button { Name = "ClearMap", Content = "×", IsVisible = Value.Length > 0,
                        Padding = new Thickness(4, 0), VerticalAlignment = VerticalAlignment.Center };
                    ToolTip.SetTip(clear, Words.T("dungeon.clearMap"));
                    clear.Click += (_, _) => { SetValue(""); search.ClearSearch(); };
                    search.SearchInput.InnerRightContent = clear;
                }
                var line = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*") };
                Grid.SetColumn(Description, 1);
                line.Children.Add(search);
                line.Children.Add(Description);
                Children.Add(line);
            }
            else
            {
                Children.Add(Description);
            }
        }
    }

    internal sealed class MapTagsEditor : StackPanel
    {
        private readonly List<string> _ids;
        private readonly WrapPanel _tags = new WrapPanel();
        private readonly MapCatalogue _maps;
        private readonly Action<string> _changed;
        private readonly bool _editable;

        public MapTagsEditor(MapCatalogue maps, string value, bool editable, Action<string> changed)
        {
            _maps = maps;
            _changed = changed;
            _editable = editable;
            _ids = value.Split(new[] { ',', ';', ' ', '\r', '\n', '\t' }, StringSplitOptions.RemoveEmptyEntries).ToList();
            Spacing = 4;
            Children.Add(_tags);
            if (editable)
            {
                var search = new MapField(maps, double.NaN, compact: true);
                search.Chosen += place =>
                {
                    string id = place.MapId.ToString();
                    if (_ids.Contains(id)) return;
                    _ids.Add(id);
                    Update();
                };
                Children.Add(search);
            }
            Render();
        }

        private void Update()
        {
            _changed(string.Join(", ", _ids));
            Render();
        }

        private void Render()
        {
            _tags.Children.Clear();
            for (int i = 0; i < _ids.Count; i++)
            {
                int index = i;
                string id = _ids[i];
                var button = new Button
                {
                    Content = _editable ? id + "  ×" : id,
                    Margin = new Thickness(0, 0, 4, 4),
                    Padding = new Thickness(8, 3),
                    VerticalAlignment = VerticalAlignment.Center,
                };
                if (long.TryParse(id, out long map) && _maps.Of(map) is MapPlace place)
                    ToolTip.SetTip(button, $"{place.Area}  {place.Where}".Trim());
                else ToolTip.SetTip(button, id);
                button.Click += (_, _) => { if (_editable) { _ids.RemoveAt(index); Update(); } };
                _tags.Children.Add(button);
            }
        }
    }
}
