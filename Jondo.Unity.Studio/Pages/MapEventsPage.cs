using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Jondo.Unity.Launcher;
using Jondo.Unity.Studio.Controls;
using Jondo.Unity.Studio.Data;
using Jondo.Unity.Studio.Ui;
using Jondo.Unity.World.Content;
using Jondo.Unity.World.Client;

namespace Jondo.Unity.Studio.Pages
{
    /// <summary>Edits the plate and lever gates implemented by the current server.</summary>
    public sealed class MapEventsPage : IStudioPage
    {
        private readonly WorldData _world;
        private MapGateDocument? _document;
        private MapCatalogue? _maps;
        private InteractiveCatalogue? _elements;
        private string? _loadError;
        private bool _loaded;
        private bool _dirty;
        private long _selectedMap;
        private readonly Dictionary<string, string> _draft = new();
        private bool _draftChanged;
        private int _textRevision = -1;
        private readonly CrossMapEventsPage _crossMap;
        private readonly Func<ClientText?, MapCatalogue> _newMaps;

        public MapEventsPage(WorldData world)
        {
            _world = world;
            _crossMap = new CrossMapEventsPage();
            _newMaps = text => new MapCatalogue(text, world.Complaints.Add);
        }

        internal MapEventsPage(WorldData world, MapGateDocument document, CrossMapEventsPage crossMap,
            Func<ClientText?, MapCatalogue> newMaps, InteractiveCatalogue? elements = null)
        {
            _world = world;
            _document = document;
            _crossMap = crossMap;
            _newMaps = newMaps;
            _elements = elements ?? new InteractiveCatalogue(world.Complaints.Add);
            _loaded = true;
        }
        public string TitleKey => "nav.mapEvents";
        public override string ToString() => Words.T(TitleKey);

        public Control Build()
            => new TabControl
            {
                ItemsSource = new[]
                {
                    new TabItem { Header = Words.T("trigger.plateTab"), Content = BuildPlateGates() },
                    new TabItem { Header = Words.T("trigger.crossTab"), Content = _crossMap.Build(_maps, _elements) },
                }
            };

        private Control BuildPlateGates()
        {
            if (!_loaded)
            {
                _loaded = true;
                try
                {
                    _document = new MapGateDocument(Paths.ContentFile(MapGateDocument.AuthoredFile),
                        Paths.ContentFile(InteractiveTriggerContent.TriggersFile), Paths.ContentFile(InteractiveTriggerContent.GatesFile));
                    _elements = new InteractiveCatalogue(_world.Complaints.Add);
                }
                catch (Exception ex) when (Expected(ex)) { _loadError = ex.Message; }
            }
            if (_document != null && (_maps == null || _textRevision != _world.TextRevision))
            {
                _maps?.Dispose();
                _maps = _newMaps(_world.Text);
                _textRevision = _world.TextRevision;
            }
            if (_document == null || _maps == null || _elements == null)
                return new TextBlock { Text = _loadError ?? "Unable to load gates.", TextWrapping = TextWrapping.Wrap };

            var doc = _document;
            var grid = new CellGrid();
            var status = new TextBlock { Foreground = Skin.WrongBrush, TextWrapping = TextWrapping.Wrap };
            var detail = new TextBox { IsReadOnly = true, AcceptsReturn = true, Height = 110, TextWrapping = TextWrapping.Wrap };
            var save = new Button { Content = Words.T("common.save"), IsEnabled = _dirty };
            var apply = new Button { Content = Words.T("gate.apply"), IsEnabled = false };
            var remove = new Button { Content = Words.T("common.remove"), IsEnabled = false };
            var list = new ListBox { Height = 90 };
            long map = 0;
            var interactive = new ElementField(() => _elements.On(map)) { Name = "PlateElementSearch" };
            var addElement = new Button { Content = Words.T("gate.addElement") };
            var setLever = new Button { Content = Words.T("gate.setLever") };
            var mode = new ComboBox { ItemsSource = new[] { Words.T("gate.plates"), Words.T("gate.obstacles") }, SelectedIndex = 0 };
            var fields = new Dictionary<string, TextBox>
            {
                ["elements"] = new TextBox { Name = "PlateField_elements" },
                ["plates"] = new TextBox { Name = "PlateField_plates" },
                ["obstacles"] = new TextBox { Name = "PlateField_obstacles" },
                ["lever"] = new TextBox { Name = "PlateField_lever" },
                ["openSeconds"] = new TextBox { Name = "PlateField_openSeconds" },
            };
            var original = new Dictionary<string, string>();
            int? index = null;
            bool loading = false;

            void MarkCells()
            {
                var marks = new Dictionary<int, CellMark>();
                try
                {
                    foreach (int cell in ParseNumbers(fields["plates"].Text))
                        marks[cell] = new CellMark { Colour = Skin.AuthoredBrush, Label = "P" };
                    foreach (int cell in ParseNumbers(fields["obstacles"].Text))
                        marks[cell] = new CellMark { Colour = Skin.WrongBrush, Label = marks.ContainsKey(cell) ? "P / O" : "O" };
                }
                catch (FormatException) { }
                grid.Mark(marks);
            }

            void ShowFields(JsonObject? row)
            {
                loading = true;
                foreach (var (key, box) in fields)
                {
                    string value = row?[key] switch
                    {
                        JsonArray array => string.Join(", ", array.Select(n => n?.ToJsonString() ?? "null")),
                        JsonNode scalar => scalar.ToJsonString(),
                        _ => ""
                    };
                    box.Text = value;
                    original[key] = value;
                }
                loading = false;
                MarkCells();
            }

            void SelectMap(long id)
            {
                map = id;
                _selectedMap = id;
                _draft.Clear();
                _draftChanged = false;
                index = null;
                status.Text = "";
                grid.Show(_world.Maps.TryGetValue(map, out var cells) ? cells : null);
                var rows = doc.On(map).ToArray();
                list.ItemsSource = rows.Select(r => Words.T("gate.row", map, r.Index + 1)).ToArray();
                if (rows.Length == 1) index = rows[0].Index;
                if (rows.Length > 1) status.Text = Words.T("gate.conflict");
                ShowFields(index.HasValue ? rows[0].Gate : null);
                detail.Text = index.HasValue ? rows[0].Gate.ToJsonString() : "";
                apply.IsEnabled = rows.Length <= 1;
                remove.IsEnabled = index.HasValue;
                save.IsEnabled = _dirty;
                interactive.Refresh();
            }

            foreach (var (key, box) in fields)
                box.TextChanged += (_, _) =>
                {
                    if (loading || map == 0) return;
                    _draft[key] = box.Text ?? "";
                    _draftChanged = fields.Any(pair => (pair.Value.Text ?? "") != original[pair.Key]);
                    save.IsEnabled = _dirty && !_draftChanged;
                    if (key is "plates" or "obstacles") MarkCells();
                };
            MapIdEditor? mapField = null;
            mapField = new MapIdEditor(_maps, _selectedMap == 0 ? "" : _selectedMap.ToString(), true, value =>
            {
                if (_draftChanged)
                {
                    mapField!.SetValue(map == 0 ? "" : map.ToString());
                    status.Text = Words.T("gate.applyFirst");
                    return;
                }
                SelectMap(long.TryParse(value, out long id) ? id : 0);
            }) { Name = "PlateMap" };
            grid.Clicked += cell =>
            {
                if (map == 0) return;
                string key = mode.SelectedIndex == 1 ? "obstacles" : "plates";
                try
                {
                    var values = ParseNumbers(fields[key].Text).ToList();
                    if (!values.Remove(cell)) values.Add(cell);
                    fields[key].Text = string.Join(", ", values);
                    grid.Select(cell);
                }
                catch (Exception ex) when (Expected(ex)) { status.Text = ex.Message; }
            };
            addElement.Click += (_, _) =>
            {
                if (interactive.SelectedElement is not MapElement choice) return;
                try
                {
                    var values = ParseNumbers(fields["elements"].Text).ToList();
                    int id = checked((int)choice.ElementId);
                    if (!values.Contains(id)) values.Add(id);
                    fields["elements"].Text = string.Join(", ", values);
                }
                catch (Exception ex) when (Expected(ex)) { status.Text = ex.Message; }
            };
            setLever.Click += (_, _) =>
            {
                if (interactive.SelectedElement is MapElement choice) fields["lever"].Text = choice.ElementId.ToString();
            };
            apply.Click += (_, _) =>
            {
                try
                {
                    var changes = new Dictionary<string, JsonNode?>();
                    foreach (var (key, box) in fields)
                    {
                        string value = (box.Text ?? "").Trim();
                        if (value == original[key]) continue;
                        if (value.Length == 0) changes[key] = null;
                        else if (key is "elements" or "plates" or "obstacles")
                            changes[key] = new JsonArray(ParseNumbers(value).Select(n => (JsonNode?)JsonValue.Create(n)).ToArray());
                        else if (int.TryParse(value, out int number)) changes[key] = JsonValue.Create(number);
                        else throw new FormatException($"{key} must be an integer.");
                    }
                    doc.Put(map, index, changes);
                    _dirty = true;
                    save.IsEnabled = true;
                    SelectMap(map);
                    status.Text = Words.T("gate.applied");
                }
                catch (Exception ex) when (Expected(ex)) { status.Text = ex.Message; }
            };
            remove.Click += (_, _) =>
            {
                try
                {
                    if (_draftChanged) { status.Text = Words.T("gate.applyFirst"); return; }
                    if (!index.HasValue) return;
                    doc.Remove(map, index.Value);
                    _dirty = true;
                    save.IsEnabled = true;
                    SelectMap(map);
                    status.Text = Words.T("gate.removed");
                }
                catch (Exception ex) when (Expected(ex)) { status.Text = ex.Message; }
            };
            save.Click += (_, _) =>
            {
                if (_draftChanged) { status.Text = Words.T("gate.applyFirst"); return; }
                try { doc.Save(); _dirty = false; save.IsEnabled = false; status.Text = Words.T("gate.saved"); }
                catch (Exception ex) when (Expected(ex)) { status.Text = ex.Message; }
            };

            if (_selectedMap != 0)
            {
                var savedDraft = new Dictionary<string, string>(_draft);
                bool changed = _draftChanged;
                SelectMap(_selectedMap);
                if (changed)
                    foreach (var (key, value) in savedDraft) fields[key].Text = value;
            }

            var form = new StackPanel { Spacing = 6, Width = 500 };
            form.Children.Add(mapField);
            form.Children.Add(list);
            form.Children.Add(new TextBlock { Text = Words.T("gate.description"), TextWrapping = TextWrapping.Wrap });
            form.Children.Add(interactive);
            form.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Children = { addElement, setLever } });
            form.Children.Add(new TextBlock { Text = Words.T("gate.leverWarning"), TextWrapping = TextWrapping.Wrap, Foreground = Skin.TextSoftBrush });
            foreach (var (key, box) in fields)
            {
                form.Children.Add(Skin.Label(Words.T("gate." + key)));
                form.Children.Add(box);
            }
            form.Children.Add(mode);
            form.Children.Add(new TextBlock { Text = Words.T("gate.click"), TextWrapping = TextWrapping.Wrap });
            form.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Children = { apply, remove, save } });
            form.Children.Add(status);
            form.Children.Add(Skin.Label(Words.T("gate.otherFields")));
            form.Children.Add(detail);
            return new ScrollViewer
            {
                Content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 16, Children = { form, grid } },
                HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto,
                VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto,
            };
        }

        private static IEnumerable<int> ParseNumbers(string? text)
            => (text ?? "").Split(new[] { ',', ' ', '\r', '\n', '\t' }, StringSplitOptions.RemoveEmptyEntries)
                .Select(s => int.TryParse(s, out int n) ? n : throw new FormatException($"Invalid number: {s}")).ToArray();

        private static bool Expected(Exception ex)
            => ex is IOException or UnauthorizedAccessException or JsonException or InvalidDataException or InvalidOperationException
                or FormatException or OverflowException or ArgumentException or KeyNotFoundException;

    }
}
