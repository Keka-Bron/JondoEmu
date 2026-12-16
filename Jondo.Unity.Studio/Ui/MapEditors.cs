using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Input;
using Jondo.Unity.Studio.Data;

namespace Jondo.Unity.Studio.Ui
{
    internal static class MapCopy
    {
        internal static TextBlock Error() => new TextBlock
        {
            Name = "MapCopyError", Foreground = Skin.WrongBrush, TextWrapping = TextWrapping.Wrap, IsVisible = false,
        };

        internal static void Bind(TextBlock text, Func<string> value, TextBlock error)
        {
            text.Background = Brushes.Transparent;
            text.Cursor = new Cursor(StandardCursorType.Hand);
            ToolTip.SetTip(text, Words.T("maps.copyId"));
            text.PointerPressed += async (_, e) =>
            {
                if (!e.GetCurrentPoint(text).Properties.IsLeftButtonPressed) return;
                e.Handled = true;
                await Copy(text, value(), error);
            };
        }

        internal static async Task Copy(Control source, string value, TextBlock error)
        {
            if (!long.TryParse(value, out long id) || id <= 0) return;
            try
            {
                var clipboard = TopLevel.GetTopLevel(source)?.Clipboard
                    ?? throw new InvalidOperationException(Words.T("maps.clipboardUnavailable"));
                await clipboard.SetTextAsync(id.ToString(System.Globalization.CultureInfo.InvariantCulture));
                error.Text = "";
                error.IsVisible = false;
            }
            catch (Exception ex)
            {
                error.Text = Words.T("maps.copyFailed", ex.Message);
                error.IsVisible = true;
            }
        }
    }

    internal sealed class MapChip : Border
    {
        public MapChip(string id, string tooltip, bool editable, TextBlock error, Action remove, bool invalid = false)
        {
            Name = "MapChip_" + id;
            Margin = new Thickness(0, 0, 4, 4);
            Background = Skin.RaisedBrush;
            CornerRadius = new CornerRadius(Skin.Radius);
            var copy = new Button
            {
                Name = "MapChipCopy", Content = id, Padding = new Thickness(8, 3),
                Background = Brushes.Transparent, Foreground = invalid ? Skin.WrongBrush : Skin.TextBrush,
            };
            ToolTip.SetTip(copy, tooltip + Environment.NewLine + Words.T("maps.copyId"));
            copy.Click += async (_, _) => await MapCopy.Copy(copy, id, error);
            var content = new StackPanel { Orientation = Orientation.Horizontal, Children = { copy } };
            if (editable)
            {
                var cross = new Button
                {
                    Name = "MapChipRemove", Content = "×", Padding = new Thickness(5, 3),
                    Background = Brushes.Transparent,
                };
                ToolTip.SetTip(cross, Words.T("maps.removeId"));
                cross.Click += (_, _) => remove();
                content.Children.Add(cross);
            }
            Child = content;
        }
    }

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
            var copyError = MapCopy.Error();
            MapCopy.Bind(Description, () => Value, copyError);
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
            Children.Add(copyError);
        }
    }

    internal sealed class MapTagsEditor : StackPanel
    {
        private readonly List<string> _ids;
        private readonly WrapPanel _tags = new WrapPanel();
        private readonly MapCatalogue _maps;
        private readonly Action<string> _changed;
        private readonly bool _editable;
        private readonly TextBlock _copyError = MapCopy.Error();

        public MapTagsEditor(MapCatalogue maps, string value, bool editable, Action<string> changed)
        {
            _maps = maps;
            _changed = changed;
            _editable = editable;
            _ids = value.Split(new[] { ',', ';', ' ', '\r', '\n', '\t' }, StringSplitOptions.RemoveEmptyEntries).ToList();
            Spacing = 4;
            Children.Add(_tags);
            Children.Add(_copyError);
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
                string tooltip = id;
                if (long.TryParse(id, out long map) && _maps.Of(map) is MapPlace place)
                    tooltip = $"{place.Area}  {place.Where}".Trim();
                _tags.Children.Add(new MapChip(id, tooltip, _editable, _copyError,
                    () => { _ids.RemoveAt(index); Update(); }));
            }
        }
    }
}
