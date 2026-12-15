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
using Jondo.Unity.Studio.Data;
using Jondo.Unity.Studio.Ui;
using Jondo.Unity.World.Content;

namespace Jondo.Unity.Studio.Pages
{
    internal sealed class CrossMapEventsPage
    {
        private readonly Dictionary<string, string> _values = new();
        private readonly Dictionary<string, string> _baseline = new();
        private readonly HashSet<string> _changedFields = new();
        private MapTriggerDocument? _doc;
        private string? _error;
        private bool _loaded, _draftChanged, _hasSelection;
        private (long Map, int Lever, long TargetMap, int Element)? _selectedAction;
        private (long Map, int Element)? _selectedGate;

        internal CrossMapEventsPage() { }
        internal CrossMapEventsPage(MapTriggerDocument document)
        {
            _doc = document;
            _loaded = true;
        }

        private sealed record Choice(long Map, int Lever, long TargetMap, int Element, JsonObject Row)
        {
            public override string ToString() => $"{Map}/#{Lever} → {TargetMap}/#{Element}";
        }
        private sealed record GateChoice(long Map, int Element, JsonObject Row)
        {
            public override string ToString() => $"{Map}/#{Element}";
        }

        internal Control Build(MapCatalogue? maps, InteractiveCatalogue? elements)
        {
            if (!_loaded)
            {
                _loaded = true;
                try
                {
                    _doc = new MapTriggerDocument(Paths.ContentFile(InteractiveTriggerContent.TriggersFile),
                        Paths.ContentFile(InteractiveTriggerContent.GatesFile), Paths.ContentFile(MapGateDocument.AuthoredFile));
                }
                catch (Exception ex) when (Expected(ex)) { _error = ex.Message; }
            }
            if (_doc == null) return new TextBlock { Text = _error, TextWrapping = TextWrapping.Wrap };
            var doc = _doc;
            string[] keys = ["map", "lever", "targetMap", "element", "state", "timeout", "obstacles", "cells"];
            var fields = new Dictionary<string, Control>();
            var setters = new Dictionary<string, Action<string>>();
            foreach (string key in keys)
            {
                _baseline.TryAdd(key, "");
                _values.TryAdd(key, "");
            }
            var actions = new ListBox { Name = "TriggerActions", Height = 110 };
            var gates = new ListBox { Name = "TriggerGates", Height = 90 };
            var status = new TextBlock { TextWrapping = TextWrapping.Wrap, Foreground = Skin.WrongBrush };
            var show = new Button { Name = "TriggerShow", Content = Words.T("trigger.show") };
            var apply = new Button { Name = "TriggerApply", Content = Words.T("trigger.applyAction") };
            var delete = new Button { Name = "TriggerDelete", Content = Words.T("trigger.deleteAction") };
            var applyGate = new Button { Name = "TriggerApplyGate", Content = Words.T("trigger.applyGate") };
            var deleteGate = new Button { Name = "TriggerDeleteGate", Content = Words.T("trigger.deleteGate") };
            var discard = new Button { Name = "TriggerDiscard", Content = Words.T("trigger.discard") };
            var save = new Button { Name = "TriggerSave", Content = Words.T("common.save"), IsEnabled = doc.Dirty && !_draftChanged };
            bool loading = false;
            bool changingSelection = false;

            long Number(string key, bool optional = false)
            {
                string text = _values[key].Trim();
                if (optional && text.Length == 0) return 0;
                return long.TryParse(text, out long value) ? value : throw new FormatException($"{key}: invalid number.");
            }
            int Int(string key, bool optional = false) => checked((int)Number(key, optional));
            int[] Cells(string key) => _values[key]
                .Split(new[] { ',', ' ', '\t', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries)
                .Select(s => int.TryParse(s, out int n) ? n : throw new FormatException($"{key}: invalid cell {s}.")).ToArray();
            long TargetMap()
            {
                long target = Number("targetMap", true);
                return target != 0 ? target : Number("map");
            }
            void Set(string key, object? value)
            {
                string text = value?.ToString() ?? "";
                setters[key](text);
                _values[key] = text;
            }
            void RememberBaseline()
            {
                foreach (string key in keys) _baseline[key] = _values[key];
            }
            void TrackDraft()
            {
                _changedFields.Clear();
                foreach (string key in keys)
                {
                    string value = _values[key];
                    if (value != _baseline[key]) _changedFields.Add(key);
                }
                _draftChanged = _changedFields.Count > 0;
            }
            void Populate(bool restoring = false)
            {
                long map = restoring ? (long.TryParse(_baseline["map"], out long originalMap) ? originalMap : 0) : Number("map", true);
                long targetMap = restoring ? (long.TryParse(_baseline["targetMap"], out long originalTarget) ? originalTarget : 0) : Number("targetMap", true);
                if (targetMap == 0) targetMap = map;
                var actionRows = doc.TriggersOn(map).SelectMany(t =>
                {
                    int lever = checked((int)MapGateDocument.Long(t["element"]));
                    return ((JsonArray)t["targets"]!).OfType<JsonObject>().Select(a => new Choice(map, lever,
                        a["targetMap"] == null ? map : MapGateDocument.Long(a["targetMap"]),
                        checked((int)MapGateDocument.Long(a["element"])), a));
                }).ToArray();
                var gateRows = doc.GatesOn(targetMap).Select(g => new GateChoice(targetMap,
                    checked((int)MapGateDocument.Long(g["element"])), g)).ToArray();
                changingSelection = true;
                try
                {
                    actions.ItemsSource = actionRows;
                    gates.ItemsSource = gateRows;
                    actions.SelectedItem = actionRows.FirstOrDefault(c =>
                        _selectedAction == (c.Map, c.Lever, c.TargetMap, c.Element));
                    gates.SelectedItem = gateRows.FirstOrDefault(c => _selectedGate == (c.Map, c.Element));
                }
                finally { changingSelection = false; }
            }
            void SetList(string key, JsonNode? node)
                => Set(key, node is JsonArray array ? string.Join(", ", array.Select(n => n?.ToJsonString())) : "");
            bool Selected(Action load)
            {
                TrackDraft();
                if (_draftChanged && (_hasSelection || _changedFields.Any(k => k is not ("map" or "targetMap"))))
                {
                    status.Text = Words.T("trigger.applyFirst");
                    return false;
                }
                loading = true;
                try
                {
                    load();
                    _hasSelection = true;
                    _draftChanged = false;
                    _changedFields.Clear();
                    RememberBaseline();
                    save.IsEnabled = doc.Dirty;
                }
                finally { loading = false; }
                return true;
            }
            var sourceElements = new ElementField(() => elements?.On(
                long.TryParse(_values["map"], out long id) ? id : 0) ?? Array.Empty<MapElement>())
            { Name = "TriggerLeverSearch" };
            var targetElements = new ElementField(() =>
            {
                long.TryParse(_values["targetMap"], out long id);
                if (id == 0) long.TryParse(_values["map"], out id);
                return elements?.On(id) ?? Array.Empty<MapElement>();
            }) { Name = "TriggerElementSearch" };
            void FieldChanged(string key, string text)
            {
                if (_values[key] == text) return;
                _values[key] = text;
                if (key is "map" or "targetMap")
                {
                    sourceElements.Refresh();
                    targetElements.Refresh();
                }
                if (loading) return;
                if (text == _baseline[key]) _changedFields.Remove(key);
                else _changedFields.Add(key);
                _draftChanged = _changedFields.Count > 0;
                save.IsEnabled = doc.Dirty && !_draftChanged;
            }
            foreach (string key in keys)
            {
                if (maps != null && key is "map" or "targetMap")
                {
                    var editor = new MapIdEditor(maps, _values[key], true,
                        value => FieldChanged(key, value), allowClear: true) { Name = "TriggerField_" + key };
                    fields[key] = editor;
                    setters[key] = editor.SetValue;
                }
                else
                {
                    var box = new TextBox { Name = "TriggerField_" + key, Text = _values[key] };
                    box.PropertyChanged += (_, e) =>
                    {
                        if (e.Property == TextBox.TextProperty) FieldChanged(key, box.Text ?? "");
                    };
                    fields[key] = box;
                    setters[key] = value => box.Text = value;
                }
            }
            sourceElements.Chosen += element => Set("lever", element.ElementId);
            targetElements.Chosen += element => Set("element", element.ElementId);
            show.Click += (_, _) =>
            {
                try
                {
                    TrackDraft();
                    if (_draftChanged && _hasSelection) { status.Text = Words.T("trigger.applyFirst"); return; }
                    Populate();
                    status.Text = "";
                }
                catch (Exception ex) when (Expected(ex)) { status.Text = ex.Message; }
            };
            actions.SelectionChanged += (_, _) =>
            {
                if (changingSelection) return;
                if (actions.SelectedItem is not Choice c)
                {
                    if (_selectedAction.HasValue)
                    {
                        changingSelection = true;
                        try { actions.SelectedItem = actions.Items.Cast<Choice>().FirstOrDefault(old =>
                            _selectedAction == (old.Map, old.Lever, old.TargetMap, old.Element)); }
                        finally { changingSelection = false; }
                    }
                    return;
                }
                if (Selected(() =>
                {
                    Set("map", c.Map); Set("lever", c.Lever); Set("targetMap", c.TargetMap);
                    Set("element", c.Element); Set("state", MapGateDocument.Long(c.Row["state"]));
                    Set("timeout", MapGateDocument.Long(c.Row["timeoutSeconds"]));
                    SetList("obstacles", c.Row["obstacles"]);
                }))
                {
                    _selectedAction = (c.Map, c.Lever, c.TargetMap, c.Element);
                    _selectedGate = null;
                    changingSelection = true;
                    try { gates.SelectedItem = null; }
                    finally { changingSelection = false; }
                }
                else
                {
                    changingSelection = true;
                    try { actions.SelectedItem = actions.Items.Cast<Choice>().FirstOrDefault(old =>
                        _selectedAction == (old.Map, old.Lever, old.TargetMap, old.Element)); }
                    finally { changingSelection = false; }
                }
            };
            gates.SelectionChanged += (_, _) =>
            {
                if (changingSelection) return;
                if (gates.SelectedItem is not GateChoice c)
                {
                    if (_selectedGate.HasValue)
                    {
                        changingSelection = true;
                        try { gates.SelectedItem = gates.Items.Cast<GateChoice>().FirstOrDefault(old =>
                            _selectedGate == (old.Map, old.Element)); }
                        finally { changingSelection = false; }
                    }
                    return;
                }
                if (Selected(() => { Set("targetMap", c.Map); Set("element", c.Element); SetList("cells", c.Row["cells"]); }))
                {
                    _selectedGate = (c.Map, c.Element);
                    _selectedAction = null;
                    changingSelection = true;
                    try { actions.SelectedItem = null; }
                    finally { changingSelection = false; }
                }
                else
                {
                    changingSelection = true;
                    try { gates.SelectedItem = gates.Items.Cast<GateChoice>().FirstOrDefault(old =>
                        _selectedGate == (old.Map, old.Element)); }
                    finally { changingSelection = false; }
                }
            };
            void Mutate(Action operation, params string[] fieldsUsed)
            {
                try
                {
                    TrackDraft();
                    if (_changedFields.Any(key => !fieldsUsed.Contains(key)))
                        throw new InvalidOperationException(Words.T("trigger.otherDraft"));
                    operation();
                    _draftChanged = false;
                    _changedFields.Clear();
                    _hasSelection = false;
                    _selectedAction = null;
                    _selectedGate = null;
                    RememberBaseline();
                    save.IsEnabled = doc.Dirty;
                    Populate();
                    status.Text = Words.T("trigger.applied");
                }
                catch (Exception ex) when (Expected(ex)) { status.Text = ex.Message; }
            }
            string[] actionFields = ["map", "lever", "targetMap", "element", "state", "timeout", "obstacles"];
            string[] gateFields = ["map", "targetMap", "element", "cells"];
            apply.Click += (_, _) => Mutate(() => doc.PutAction(Number("map"), Int("lever"), TargetMap(),
                Int("element"), Int("state"), Int("timeout", true), Cells("obstacles")), actionFields);
            applyGate.Click += (_, _) => Mutate(() => doc.PutGate(TargetMap(), Int("element"), Cells("cells")), gateFields);
            delete.Click += (_, _) =>
            {
                TrackDraft();
                if (_draftChanged) { status.Text = Words.T("trigger.applyFirst"); return; }
                if (!_selectedAction.HasValue) { status.Text = Words.T("trigger.selectAction"); return; }
                var selected = _selectedAction.Value;
                Mutate(() => doc.RemoveAction(selected.Map, selected.Lever, selected.TargetMap, selected.Element), actionFields);
            };
            deleteGate.Click += (_, _) =>
            {
                TrackDraft();
                if (_draftChanged) { status.Text = Words.T("trigger.applyFirst"); return; }
                if (!_selectedGate.HasValue) { status.Text = Words.T("trigger.selectGate"); return; }
                var selected = _selectedGate.Value;
                Mutate(() => doc.RemoveGate(selected.Map, selected.Element), gateFields);
            };
            discard.Click += (_, _) =>
            {
                loading = true;
                try { foreach (var (key, value) in _baseline) Set(key, value); }
                finally { loading = false; }
                _draftChanged = false;
                _changedFields.Clear();
                save.IsEnabled = doc.Dirty;
                status.Text = "";
            };
            save.Click += (_, _) =>
            {
                TrackDraft();
                if (_draftChanged) { status.Text = Words.T("trigger.applyFirst"); return; }
                try { doc.Save(); save.IsEnabled = false; status.Text = Words.T("gate.saved"); }
                catch (Exception ex) when (Expected(ex)) { status.Text = ex.Message; }
            };

            if (_hasSelection)
            {
                try { Populate(restoring: true); }
                catch (Exception ex) when (Expected(ex)) { status.Text = ex.Message; }
            }

            var panel = new StackPanel { Spacing = 6, MaxWidth = 720, HorizontalAlignment = HorizontalAlignment.Left };
            panel.Children.Add(new TextBlock { Text = Words.T("trigger.explain"), TextWrapping = TextWrapping.Wrap });
            panel.Children.Add(new TextBlock { Text = Words.T("trigger.keys"), TextWrapping = TextWrapping.Wrap });
            foreach (var (key, box) in fields)
            {
                panel.Children.Add(Skin.Label(Words.T("trigger." + key)));
                panel.Children.Add(box);
                if (key == "lever") panel.Children.Add(sourceElements);
                if (key == "element") panel.Children.Add(targetElements);
            }
            panel.Children.Add(show);
            panel.Children.Add(Skin.Label(Words.T("trigger.actions")));
            panel.Children.Add(actions);
            panel.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Children = { apply, delete } });
            panel.Children.Add(Skin.Label(Words.T("trigger.gates")));
            panel.Children.Add(gates);
            panel.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Children = { applyGate, deleteGate } });
            panel.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Children = { discard, save } });
            panel.Children.Add(status);
            return new ScrollViewer { Content = panel };
        }

        private static bool Expected(Exception ex)
            => ex is IOException or UnauthorizedAccessException or JsonException or InvalidDataException or InvalidOperationException
                or FormatException or OverflowException or ArgumentException or KeyNotFoundException;
    }
}
