using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Jondo.Unity.Launcher;
using Jondo.Unity.Launcher.UI;
using Jondo.Unity.Server.Mods;

namespace Jondo.Unity.Server.UI;

/// <summary>
/// A package's settings, drawn from its manifest. Without tabs the fields stand in one column, as the first manifests
/// expect; with tabs, a list on the left and sub-tabs above the content. Edits go to a working copy: Apply keeps, in the
/// owner's settings, only what differs from the package's defaults.
/// </summary>
internal sealed class ModSettingsDialog : Window
{
    /// <param name="game">Whose settings they are, for a mod that has some for each of its games.</param>
    internal static bool HasFields(ServerModConfiguration schema, GameVersion? game = null) => schema.For(game).Fields.Any(field => IsEditable(schema, field) || field.IsDisplay);

    internal static string? Localize(LocalizedModText? text, Language language) => language switch
    {
        Language.En => text?.En ?? text?.Es,
        Language.Fr => text?.Fr ?? text?.En ?? text?.Es,
        Language.Pt => text?.Pt ?? text?.En ?? text?.Es,
        Language.Ru => text?.Ru ?? text?.En ?? text?.Es,
        _ => text?.Es ?? text?.En,
    };

    private readonly Language _language;
    // The first is what is saved, whole; the second, what of it is shown.
    private readonly ServerModConfiguration _schema, _shown;
    private readonly JsonObject _values;
    private readonly CultureInfo _culture;
    private readonly HashSet<string> _invalid = new(StringComparer.Ordinal);
    private readonly List<(Control Control, ServerModCondition Condition)> _conditional = [];
    private readonly StackPanel _tabList = new() { Spacing = 2 };
    private readonly StackPanel _subTabs = new() { Orientation = Orientation.Horizontal, Spacing = 4 };
    private readonly StackPanel _header = new() { Spacing = 4, Margin = new Thickness(0, 0, 0, 12) };
    private readonly StackPanel _content = new() { Spacing = 14 };
    private readonly TextBlock _status = ServerTheme.Text("", 12, LauncherPalette.Red);
    private readonly Button _apply;
    private readonly Func<ServerModLoader?> _live;
    private string _tab = "";

    internal ModSettingsDialog(Language language, string name, ServerModConfiguration schema, ServerSettings edited,
        Func<ServerModLoader?>? live = null, bool saves = false, GameVersion? game = null)
    {
        _language = language;
        _live = live ?? (() => null);
        _schema = schema;
        _shown = schema.For(game);
        _culture = CultureInfo.GetCultureInfo(language switch { Language.En => "en-GB", Language.Fr => "fr-FR", Language.Pt => "pt-BR", Language.Ru => "ru-RU", _ => "es-ES" });
        _values = ServerModConfiguration.Editable(edited, schema);
        var original = _values.DeepClone();
        bool tabbed = _shown.Tabs is { Length: > 0 };

        Title = name;
        ShowInTaskbar = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ServerTheme.Window(this);
        if (tabbed) { Width = 1100; Height = 760; MinWidth = 760; MinHeight = 480; }
        else { Width = 560; MinWidth = 380; MaxHeight = 650; SizeToContent = SizeToContent.Height; }

        var cancel = ServerTheme.Button(T("Cancel"), () => Close(false));
        cancel.Name = "CancelModSettings";
        _apply = ServerTheme.Button(T(saves ? "Save" : "Apply"), () =>
        {
            if (_invalid.Count > 0) return;
            bool changed = !JsonNode.DeepEquals(_values, original);
            if (changed && _live()?.ValidateSettings(schema.Id, JsonSerializer.SerializeToElement(_values), LanguageCode) is { } refusal)
            {
                _status.Text = refusal;
                return;
            }
            if (changed) ServerModConfiguration.Store(edited, schema, _values);
            Close(changed);
        });
        _apply.Name = "ApplyModSettings";
        _apply.IsDefault = true;

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Spacing = 8 };
        buttons.Children.Add(cancel);
        buttons.Children.Add(_apply);
        var footer = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Margin = new Thickness(24, 0, 24, 18) };
        footer.Children.Add(_status);
        Grid.SetColumn(buttons, 1);
        footer.Children.Add(buttons);

        var scroller = new ScrollViewer { Content = _content, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Padding = new Thickness(0, 0, 12, 0) };
        Control body;
        if (tabbed)
        {
            var side = new Border
            {
                Child = new ScrollViewer { Content = _tabList }, Width = 220, Padding = new Thickness(12, 16),
                BorderBrush = ServerTheme.Brush(LauncherPalette.Hairline), BorderThickness = new Thickness(0, 0, 1, 0),
            };
            var main = new Grid { RowDefinitions = new RowDefinitions("Auto,Auto,*"), Margin = new Thickness(24, 16, 12, 12) };
            main.Children.Add(_header);
            Grid.SetRow(_subTabs, 1);
            main.Children.Add(_subTabs);
            Grid.SetRow(scroller, 2);
            scroller.Margin = new Thickness(0, 12, 0, 0);
            main.Children.Add(scroller);
            var columns = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*") };
            columns.Children.Add(side);
            Grid.SetColumn(main, 1);
            columns.Children.Add(main);
            body = columns;
            _tab = _shown.Tabs![0].Id;
        }
        else
        {
            scroller.Margin = new Thickness(24, 20);
            body = scroller;
        }

        var layout = new Grid { RowDefinitions = new RowDefinitions("*,Auto") };
        layout.Children.Add(body);
        Grid.SetRow(footer, 1);
        layout.Children.Add(footer);
        Content = layout;
        KeyDown += (_, e) => { if (e.Key == Key.Escape) { Close(false); e.Handled = true; } };
        Render();
    }

    private string T(string key) => ServerSettingsTexts.Get(_language, key);
    private string LanguageCode => LauncherTexts.Code(_language);
    private string? L(LocalizedModText? text) => Localize(text, _language);

    private static bool IsEditable(ServerModConfiguration schema, ServerModSetting field) =>
        field.IsEditable && !string.Equals(field.Key, schema.ActivationSetting, StringComparison.OrdinalIgnoreCase);

    // ─── Layout ────────────────────────────────────────────────────────────────

    private void Render()
    {
        _content.Children.Clear();
        _conditional.Clear();
        IEnumerable<ServerModSetting> fields = _shown.Fields.Where(field => IsEditable(_schema, field) || field.IsDisplay);
        if (_shown.Tabs is { Length: > 0 } tabs)
        {
            RenderTabs(tabs);
            fields = fields.Where(field => string.Equals(field.Tab ?? tabs[0].Id, _tab, StringComparison.OrdinalIgnoreCase));
            // A sub-tab's description opens its content.
            var parts = _tab.Split('/');
            if (parts.Length > 1 && tabs.FirstOrDefault(t => t.Id == parts[0])?.Tabs?.FirstOrDefault(t => t.Id == parts[1]) is { Hint: { } subHint })
            {
                var intro = ServerTheme.Text(L(subHint) ?? "", 13);
                intro.TextWrapping = TextWrapping.Wrap;
                _content.Children.Add(intro);
            }
        }
        string? group = null;
        StackPanel? card = null;
        foreach (var field in fields)
        {
            string? title = L(field.Group);
            if (card == null || title != group)
            {
                group = title;
                card = new StackPanel { Spacing = 14 };
                if (title != null) card.Children.Add(ServerTheme.Heading(title));
                _content.Children.Add(_shown.Tabs is { Length: > 0 } ? ServerTheme.Card(card) : card);
            }
            var row = Field(field);
            if (field.VisibleWhen is { } condition) _conditional.Add((row, condition));
            card.Children.Add(row);
        }
        RefreshVisibility();
    }

    private void RenderTabs(ServerModTab[] tabs)
    {
        string top = _tab.Split('/')[0];
        _tabList.Children.Clear();
        foreach (var tab in tabs)
        {
            var button = TabButton(L(tab.Label) ?? tab.Id, string.Equals(tab.Id, top, StringComparison.OrdinalIgnoreCase), vertical: true);
            button.Click += (_, _) => { _tab = tab.Tabs is { Length: > 0 } children ? tab.Id + "/" + children[0].Id : tab.Id; Render(); };
            _tabList.Children.Add(button);
        }
        _subTabs.Children.Clear();
        var current = tabs.FirstOrDefault(tab => string.Equals(tab.Id, top, StringComparison.OrdinalIgnoreCase));
        // The tab's title and description, above its sub-tabs.
        _header.Children.Clear();
        _header.IsVisible = current?.Hint != null;
        if (current?.Hint is { } hint)
        {
            var heading = ServerTheme.Text(L(current.Label) ?? current.Id, 18);
            heading.FontWeight = FontWeight.SemiBold;
            heading.Name = $"{_schema.Id}_tab_title";
            var description = ServerTheme.Text(L(hint) ?? "", 13, LauncherPalette.MutedGold);
            description.TextWrapping = TextWrapping.Wrap;
            _header.Children.Add(heading);
            _header.Children.Add(description);
        }
        _subTabs.IsVisible = current?.Tabs is { Length: > 0 };
        foreach (var sub in current?.Tabs ?? [])
        {
            string path = current!.Id + "/" + sub.Id;
            var button = TabButton(L(sub.Label) ?? sub.Id, string.Equals(path, _tab, StringComparison.OrdinalIgnoreCase), vertical: false);
            button.Click += (_, _) => { _tab = path; Render(); };
            _subTabs.Children.Add(button);
        }
    }

    private static Button TabButton(string text, bool selected, bool vertical) => new()
    {
        Content = text, FontSize = 14, FontWeight = selected ? FontWeight.SemiBold : FontWeight.Normal,
        Foreground = ServerTheme.Brush(selected ? LauncherPalette.SoftGold : LauncherPalette.BaseText),
        Background = ServerTheme.Brush(selected ? LauncherPalette.SurfaceRaised : 0x00000000),
        BorderThickness = new Thickness(0), CornerRadius = new CornerRadius(6), Padding = new Thickness(12, 9),
        HorizontalAlignment = vertical ? HorizontalAlignment.Stretch : HorizontalAlignment.Left,
        HorizontalContentAlignment = HorizontalAlignment.Left,
    };

    private void RefreshVisibility()
    {
        foreach (var (control, condition) in _conditional)
        {
            control.IsVisible = condition.Holds(ServerModConfiguration.GetPath(_values, condition.Key));
        }
        _apply.IsEnabled = _invalid.Count == 0;
        _status.Foreground = ServerTheme.Brush(LauncherPalette.Red);
        _status.Text = _invalid.Count == 0 ? "" : T("ModSettingsInvalid");
    }

    private void Changed()
    {
        RefreshVisibility();
    }

    // ─── Fields ────────────────────────────────────────────────────────────────

    private Control Field(ServerModSetting field)
    {
        string label = L(field.Label) ?? field.Key;
        var labels = new StackPanel { Spacing = 4, VerticalAlignment = VerticalAlignment.Center };
        var title = ServerTheme.Text(label, 14);
        title.TextWrapping = TextWrapping.Wrap;
        // A table or a list without a label shows only its content (and its hint), not its key.
        if (field.Label != null || field.Kind is not ("table" or "order" or "list" or "multichoice")) labels.Children.Add(title);
        if (L(field.Hint) is { } hint)
        {
            var description = ServerTheme.Text(hint, 12, LauncherPalette.MutedGold);
            description.TextWrapping = TextWrapping.Wrap;
            labels.Children.Add(description);
        }
        if (field.Kind == "note") return labels;
        if (field.Kind == "status") return StatusLines(field, labels);
        if (field.Kind == "action") return ActionButton(field, label, labels);

        Control input = field.Kind switch
        {
            "bool" => Toggle(field.Key, field),
            "integer" or "number" => Number(field.Key, field, v => ServerModConfiguration.SetPath(_values, field.Key, v)),
            "text" => TextInput(field.Key, field, v => ServerModConfiguration.SetPath(_values, field.Key, v)),
            "choice" => Choice(field.Key, field, ServerModConfiguration.GetPath(_values, field.Key), v => ServerModConfiguration.SetPath(_values, field.Key, v)),
            "multichoice" => MultiChoice(field),
            "list" => ListInput(field),
            "table" => Table(field),
            "order" => OrderInput(field),
            _ => ServerTheme.Text(""),
        };
        input.Name = $"{_schema.Id}_{field.Key}";
        AutomationProperties.SetName(input, label);

        if (field.Kind is "multichoice" or "list" or "table" or "order")
        {
            var stacked = new StackPanel { Spacing = 8 };
            stacked.Children.Add(labels);
            stacked.Children.Add(input);
            return stacked;
        }
        var controls = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, VerticalAlignment = VerticalAlignment.Center };
        controls.Children.Add(input);
        if (!string.IsNullOrEmpty(field.Unit)) controls.Children.Add(ServerTheme.Text(ServerSettingsTexts.Unit(_language, field.Unit), 12, LauncherPalette.MutedGold));
        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,12,Auto") };
        Grid.SetColumn(controls, 2);
        row.Children.Add(labels);
        row.Children.Add(controls);
        return row;
    }

    private Control StatusLines(ServerModSetting field, StackPanel labels)
    {
        var lines = _live()?.Status(_schema.Id, field.Key, LanguageCode) ?? [];
        var panel = new StackPanel { Spacing = 6 };
        if (field.Label != null) panel.Children.Add(labels);
        if (lines.Count == 0) panel.Children.Add(ServerTheme.Text(T("ModSettingsNotRunning"), 12, LauncherPalette.MutedGold));
        foreach (var line in lines)
        {
            var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,12,Auto") };
            row.Children.Add(ServerTheme.Text(line.Label, 13, LauncherPalette.MutedGold));
            var value = ServerTheme.Text(line.Value, 13);
            value.TextWrapping = TextWrapping.Wrap;
            Grid.SetColumn(value, 2);
            row.Children.Add(value);
            panel.Children.Add(row);
        }
        panel.Name = $"{_schema.Id}_status_{field.Key}";
        return panel;
    }

    private Control ActionButton(ServerModSetting field, string label, StackPanel labels)
    {
        var button = ServerTheme.Button(label, async () =>
        {
            if (L(field.Confirm) is { } question
                && !await ServerTheme.Confirm(this, question, label, T("Cancel"))) return;
            var loader = _live();
            string? message = loader == null || !loader.IsRunning(_schema.Id)
                ? T("ModSettingsNotRunning")
                : loader.RunAction(_schema.Id, field.Key, LanguageCode);
            _status.Text = message ?? "";
            _status.Foreground = ServerTheme.Brush(LauncherPalette.HighlightText);
        });
        button.Name = $"{_schema.Id}_action_{field.Key}";
        AutomationProperties.SetName(button, label);
        if (field.Hint == null) return button;
        labels.Children.RemoveAt(0);
        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,12,Auto") };
        row.Children.Add(labels);
        Grid.SetColumn(button, 2);
        row.Children.Add(button);
        return row;
    }

    private Control Toggle(string key, ServerModSetting field)
    {
        if (field.IsMembership)
        {
            var member = JsonNode.Parse(field.Member.GetRawText());
            bool Has() => (ServerModConfiguration.GetPath(_values, key) as JsonArray)?.Any(item => JsonNode.DeepEquals(item, member)) == true;
            var switcher = new ToggleSwitch { IsChecked = Has(), OnContent = "", OffContent = "" };
            switcher.PropertyChanged += (_, e) =>
            {
                if (e.Property != ToggleButton.IsCheckedProperty) return;
                var array = ServerModConfiguration.GetPath(_values, key) as JsonArray ?? new JsonArray();
                var kept = new JsonArray(array.Where(item => !JsonNode.DeepEquals(item, member)).Select(item => item?.DeepClone()).ToArray());
                if (switcher.IsChecked == true) kept.Add(member?.DeepClone());
                ServerModConfiguration.SetPath(_values, key, kept);
                Changed();
            };
            return switcher;
        }
        var toggle = new ToggleSwitch { IsChecked = ServerModConfiguration.GetPath(_values, key)?.GetValue<bool>() == true, OnContent = "", OffContent = "" };
        toggle.PropertyChanged += (_, e) =>
        {
            if (e.Property != ToggleButton.IsCheckedProperty) return;
            ServerModConfiguration.SetPath(_values, key, JsonValue.Create(toggle.IsChecked == true));
            Changed();
        };
        return toggle;
    }

    private Control Number(string id, ServerModSetting field, Action<JsonNode> write, JsonNode? current = null, bool compact = false)
    {
        current ??= ServerModConfiguration.GetPath(_values, id);
        bool absent = current == null;
        bool integer = field.Kind == "integer";
        decimal scale = field.Scale is > 0 and var s ? s : 1;
        decimal value = current is JsonValue v && decimal.TryParse(v.ToJsonString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? d * scale : 0;
        var number = new NumericUpDown
        {
            Minimum = field.Minimum * scale ?? decimal.MinValue, Maximum = field.Maximum * scale ?? decimal.MaxValue,
            Increment = field.Step ?? 1, FormatString = integer ? "#,0" : "#,0.######", NumberFormat = _culture.NumberFormat, Width = compact ? (field.Maximum * scale is <= 100000 ? 72 : 104) : 150,
            Value = absent ? null : value, Text = absent ? "" : value.ToString(integer ? "#,0" : "#,0.######", _culture),
            // In a table the arrows would hide the digits.
            ShowButtonSpinner = !compact,
        };
        number.PropertyChanged += (_, e) =>
        {
            if (e.Property != NumericUpDown.TextProperty) return;
            // A value never set stays unset while its box is empty.
            if (absent && string.IsNullOrWhiteSpace(number.Text)) { _invalid.Remove(id); Changed(); return; }
            bool ok = decimal.TryParse(new string((number.Text ?? "").Where(c => !char.IsWhiteSpace(c)).ToArray()), NumberStyles.Number, _culture, out var read)
                && read >= number.Minimum && read <= number.Maximum && (!integer || read == decimal.Truncate(read));
            if (ok) { _invalid.Remove(id); write(integer ? JsonValue.Create((long)read) : JsonValue.Create(read / scale)); }
            else _invalid.Add(id);
            Changed();
        };
        return number;
    }

    private Control TextInput(string id, ServerModSetting field, Action<JsonNode> write, JsonNode? current = null)
    {
        current ??= ServerModConfiguration.GetPath(_values, id);
        var box = new TextBox { Text = current?.GetValue<string>() ?? "", MinWidth = 220, TextWrapping = TextWrapping.Wrap };
        box.TextChanged += (_, _) => { write(JsonValue.Create(box.Text ?? "")); Changed(); };
        return box;
    }

    private Control Choice(string id, ServerModSetting field, JsonNode? current, Action<JsonNode?> write)
    {
        var options = field.Options ?? [];
        int selected = Array.FindIndex(options, option => JsonNode.DeepEquals(JsonNode.Parse(option.Value.GetRawText()), current));
        if (options.Length <= 3)
        {
            var segmented = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 0 };
            string group = id + "#" + Guid.NewGuid().ToString("N");
            for (int i = 0; i < options.Length; i++)
            {
                var option = options[i];
                var radio = new RadioButton { Content = L(option.Label) ?? option.Value.ToString(), GroupName = group, IsChecked = i == selected, Margin = new Thickness(0, 0, 14, 0) };
                radio.PropertyChanged += (_, e) =>
                {
                    if (e.Property != ToggleButton.IsCheckedProperty || radio.IsChecked != true) return;
                    write(JsonNode.Parse(option.Value.GetRawText()));
                    Changed();
                };
                segmented.Children.Add(radio);
            }
            return segmented;
        }
        var combo = new ComboBox { MinWidth = 180, ItemsSource = options.Select(option => L(option.Label) ?? option.Value.ToString()).ToArray(), SelectedIndex = selected };
        combo.SelectionChanged += (_, _) =>
        {
            if (combo.SelectedIndex < 0) return;
            write(JsonNode.Parse(options[combo.SelectedIndex].Value.GetRawText()));
            Changed();
        };
        return combo;
    }

    private Control MultiChoice(ServerModSetting field)
    {
        var panel = new WrapPanel { Orientation = Orientation.Horizontal };
        foreach (var option in field.Options ?? [])
        {
            var value = JsonNode.Parse(option.Value.GetRawText());
            bool Has() => (ServerModConfiguration.GetPath(_values, field.Key) as JsonArray)?.Any(item => JsonNode.DeepEquals(item, value)) == true;
            var box = new CheckBox { Content = L(option.Label) ?? option.Value.ToString(), IsChecked = Has(), Margin = new Thickness(0, 0, 16, 6) };
            box.PropertyChanged += (_, e) =>
            {
                if (e.Property != ToggleButton.IsCheckedProperty) return;
                var array = ServerModConfiguration.GetPath(_values, field.Key) as JsonArray ?? new JsonArray();
                var kept = new JsonArray(array.Where(item => !JsonNode.DeepEquals(item, value)).Select(item => item?.DeepClone()).ToArray());
                if (box.IsChecked == true) kept.Add(value?.DeepClone());
                ServerModConfiguration.SetPath(_values, field.Key, kept);
                Changed();
            };
            panel.Children.Add(box);
        }
        return panel;
    }

    private Control ListInput(ServerModSetting field)
    {
        var panel = new StackPanel { Spacing = 6 };
        void Draw()
        {
            panel.Children.Clear();
            var array = ServerModConfiguration.GetPath(_values, field.Key) as JsonArray ?? new JsonArray();
            for (int i = 0; i < array.Count; i++)
            {
                int index = i;
                var line = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
                string shown = array[i]?.ToString() ?? "";
                if (field.Labels != null && _live()?.Label(_schema.Id, field.Labels, shown, LanguageCode) is { Length: > 0 } label) shown += " — " + label;
                line.Children.Add(ServerTheme.Text(shown, 13));
                line.Children.Add(ServerTheme.Button("×", () =>
                {
                    var current = (JsonArray)ServerModConfiguration.GetPath(_values, field.Key)!;
                    current.RemoveAt(index);
                    Draw();
                    Changed();
                }, LauncherPalette.MutedGold));
                panel.Children.Add(line);
            }
            var entry = new TextBox { MinWidth = 220 };
            var add = ServerTheme.Button(T("ModSettingsAdd"), () =>
            {
                string text = (entry.Text ?? "").Trim();
                if (text.Length == 0) return;
                JsonNode item = field.ItemType == "integer" && long.TryParse(text, NumberStyles.Integer, _culture, out long n) ? JsonValue.Create(n) : JsonValue.Create(text);
                if (field.ItemType == "integer" && item.GetValueKind() != JsonValueKind.Number) return;
                var current = ServerModConfiguration.GetPath(_values, field.Key) as JsonArray;
                if (current == null) ServerModConfiguration.SetPath(_values, field.Key, current = new JsonArray());
                current.Add(item);
                Draw();
                Changed();
            });
            var adder = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            adder.Children.Add(entry);
            adder.Children.Add(add);
            panel.Children.Add(adder);
        }
        Draw();
        return panel;
    }

    /// <summary>
    /// Rows are the objects of an array, or the entries of an object (a column of type label with key "$key" shows the
    /// entry's name, translated through its options). Units go in the column titles.
    /// </summary>
    private Control Table(ServerModSetting field)
    {
        var columns = field.Columns ?? [];
        bool editable = !field.FixedRows;
        // Labels share the room left; a value column takes what its box or its title needs.
        // The first label column takes the room left; other labels, values and switches take what they need.
        int firstLabel = Array.FindIndex(columns, c => c.Type == "label");
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions(string.Join(",", columns.Select((c, i) => c.Type == "label" ? (i == firstLabel ? "2*" : "Auto") : "Auto")) + (editable ? ",Auto" : "")) };
        var panel = new StackPanel { Spacing = 8 };
        panel.Children.Add(grid);
        if (editable)
            panel.Children.Add(ServerTheme.Button(T("ModSettingsAdd"), () =>
            {
                var array = ServerModConfiguration.GetPath(_values, field.Key) as JsonArray;
                if (array == null) ServerModConfiguration.SetPath(_values, field.Key, array = new JsonArray());
                var row = new JsonObject();
                foreach (var column in columns.Where(c => c.Type != "label"))
                    row[column.Key] = column.Default.ValueKind != JsonValueKind.Undefined ? JsonNode.Parse(column.Default.GetRawText())
                        : column.Kind switch
                        {
                            "bool" => JsonValue.Create(false),
                            "integer" or "number" => JsonValue.Create(0),
                            "choice" when column.Options is { Length: > 0 } options => JsonNode.Parse(options[0].Value.GetRawText()),
                            _ => JsonValue.Create(""),
                        };
                array.Add(row);
                Draw();
                Changed();
            }));
        void Draw()
        {
            grid.Children.Clear();
            grid.RowDefinitions.Clear();
            grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            for (int c = 0; c < columns.Length; c++)
            {
                string head = L(columns[c].Label) ?? columns[c].Key;
                if (!string.IsNullOrEmpty(columns[c].Unit)) head += $" ({ServerSettingsTexts.Unit(_language, columns[c].Unit!)})";
                var cell = ServerTheme.Text(head, 12, LauncherPalette.MutedGold);
                cell.Margin = new Thickness(0, 0, 10, 6);
                // A long title wraps above its value instead of widening the column.
                if (columns[c].Type != "label") { cell.TextWrapping = TextWrapping.Wrap; cell.MaxWidth = 110; cell.VerticalAlignment = VerticalAlignment.Bottom; }
                Grid.SetColumn(cell, c);
                grid.Children.Add(cell);
            }
            var node = ServerModConfiguration.GetPath(_values, field.Key);
            var rows = node switch
            {
                JsonArray array => array.Select((row, i) => (Key: i.ToString(CultureInfo.InvariantCulture), Row: row as JsonObject)).ToList(),
                JsonObject obj => obj.Select(entry => (Key: entry.Key, Row: entry.Value as JsonObject)).ToList(),
                _ => [],
            };
            int r = 1;
            foreach (var (rowKey, row) in rows)
            {
                if (row == null || field.Rows is { } filter && !filter.Keeps(row, rowKey)) continue;
                grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
                for (int c = 0; c < columns.Length; c++)
                {
                    var column = columns[c];
                    string id = $"{field.Key}[{rowKey}].{column.Key}";
                    Control cell = column.Type == "label"
                        ? LabelCell(column, column.Key == "$key" ? rowKey : row[column.Key]?.ToString() ?? "")
                        : column.Kind switch
                        {
                            "bool" => CellToggle(row, column),
                            "integer" or "number" => Number(id, column, v => row[column.Key] = v, row[column.Key], compact: true),
                            "choice" => Narrow(Choice(id, column, row[column.Key], v => row[column.Key] = v)),
                            _ => Narrow(TextInput(id, column, v => row[column.Key] = v, row[column.Key])),
                        };
                    cell.Margin = new Thickness(0, 2, 10, 2);
                    cell.VerticalAlignment = VerticalAlignment.Center;
                    Grid.SetRow(cell, r);
                    Grid.SetColumn(cell, c);
                    grid.Children.Add(cell);
                }
                if (editable && node is JsonArray owner)
                {
                    var target = row;
                    var remove = ServerTheme.Button("×", () => { owner.Remove(target); Draw(); Changed(); }, LauncherPalette.MutedGold);
                    remove.Name = $"{_schema.Id}_{field.Key}_remove_{rowKey}";
                    Grid.SetRow(remove, r);
                    Grid.SetColumn(remove, columns.Length);
                    grid.Children.Add(remove);
                }
                r++;
            }
        }
        Draw();
        return panel;
    }

    /// <summary>
    /// The options in the owner's order: rank, name, the value that goes with the rank (<see cref="ServerModSetting.RankValues"/>),
    /// and arrows that swap an option with its neighbour.
    /// </summary>
    private Control OrderInput(ServerModSetting field)
    {
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto,Auto,Auto") };
        void Draw()
        {
            grid.Children.Clear();
            grid.RowDefinitions.Clear();
            var array = ServerModConfiguration.GetPath(_values, field.Key) as JsonArray ?? new JsonArray();
            for (int i = 0; i < array.Count; i++)
            {
                int index = i;
                grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
                string value = array[i] is JsonValue v && v.GetValueKind() == JsonValueKind.String ? v.GetValue<string>() : array[i]?.ToJsonString() ?? "";
                var up = ServerTheme.Button("▲", () => Move(index, -1), LauncherPalette.MutedGold);
                var down = ServerTheme.Button("▼", () => Move(index, 1), LauncherPalette.MutedGold);
                up.IsEnabled = i > 0;
                down.IsEnabled = i < array.Count - 1;
                up.Name = $"{_schema.Id}_{field.Key}_up_{i}";
                down.Name = $"{_schema.Id}_{field.Key}_down_{i}";
                string rank = field.RankValues is { } values && i < values.Length ? values[i].ToString("0.00", _culture) : "";
                Control[] cells = [ServerTheme.Text((i + 1).ToString(_culture), 13, LauncherPalette.MutedGold), ServerTheme.Text(Translated(field, value), 13),
                    ServerTheme.Text(rank, 13, LauncherPalette.MutedGold), up, down];
                for (int c = 0; c < cells.Length; c++)
                {
                    cells[c].Margin = new Thickness(0, 2, 12, 2);
                    cells[c].VerticalAlignment = VerticalAlignment.Center;
                    Grid.SetRow(cells[c], i);
                    Grid.SetColumn(cells[c], c);
                    grid.Children.Add(cells[c]);
                }
            }
        }
        void Move(int index, int delta)
        {
            var items = (ServerModConfiguration.GetPath(_values, field.Key) as JsonArray ?? new JsonArray()).Select(item => item?.DeepClone()).ToList();
            int other = index + delta;
            if (other < 0 || other >= items.Count) return;
            (items[index], items[other]) = (items[other], items[index]);
            ServerModConfiguration.SetPath(_values, field.Key, new JsonArray(items.ToArray()));
            Draw();
            Changed();
        }
        Draw();
        return grid;
    }

    /// <summary>
    /// A label column's cell: the mod's label when the column names a kind of <c>labels</c>, else the value through its options,
    /// with the option's hint as a second line.
    /// </summary>
    private Control LabelCell(ServerModSetting column, string value)
    {
        string text = column.Labels != null && _live()?.Label(_schema.Id, column.Labels, value, LanguageCode) is { Length: > 0 } label ? label : Translated(column, value);
        var option = column.Options?.FirstOrDefault(o => (o.Value.ValueKind == JsonValueKind.String ? o.Value.GetString() : o.Value.GetRawText()) == value);
        var main = ServerTheme.Text(text, 13);
        main.TextWrapping = TextWrapping.Wrap;
        if (L(option?.Hint) is not { } hint) return main;
        var lines = new StackPanel { Spacing = 1 };
        lines.Children.Add(main);
        var under = ServerTheme.Text(hint, 11, LauncherPalette.MutedGold);
        under.TextWrapping = TextWrapping.Wrap;
        lines.Children.Add(under);
        return lines;
    }

    /// <summary>A text box or a list in a table cell: narrower than in a row of its own.</summary>
    private static Control Narrow(Control control)
    {
        if (control is TextBox box) box.MinWidth = 130;
        if (control is ComboBox combo) combo.MinWidth = 150;
        return control;
    }

    /// <summary>A label column's value through its options, when one matches; else the value itself.</summary>
    private string Translated(ServerModSetting column, string value)
        => L(column.Options?.FirstOrDefault(o => (o.Value.ValueKind == JsonValueKind.String ? o.Value.GetString() : o.Value.GetRawText()) == value)?.Label) ?? value;

    private Control CellToggle(JsonObject row, ServerModSetting column)
    {
        var box = new CheckBox { IsChecked = row[column.Key]?.GetValue<bool>() == true };
        box.PropertyChanged += (_, e) =>
        {
            if (e.Property != ToggleButton.IsCheckedProperty) return;
            row[column.Key] = JsonValue.Create(box.IsChecked == true);
            Changed();
        };
        return box;
    }
}
