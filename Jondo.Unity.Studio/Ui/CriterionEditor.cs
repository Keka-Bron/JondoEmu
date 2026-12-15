using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Jondo.Unity.Studio.Data;

namespace Jondo.Unity.Studio.Ui
{
    /// <summary>A reusable, non-destructive editor for the engine's criterion text.</summary>
    public sealed class CriterionEditor : Window
    {
        private readonly TextBox _text;
        private readonly StackPanel _groups;
        private readonly TextBlock _error;
        private readonly Button _ok;
        private readonly string _initial;
        private readonly List<Action> _descriptions = new();
        private readonly List<string> _lookupErrors = new();
        private readonly CriterionValueCatalogue _values;
        private CriterionGroup _root = new();
        private bool _updatingText;
        private string? _result;

        internal CriterionEditor(string? criterion, CriterionValueCatalogue? values = null, WorldData? world = null)
        {
            _values = values ?? new CriterionValueCatalogue(world?.Text, message =>
            {
                _lookupErrors.Add(message);
                world?.Complaints.Add(message);
            });
            _initial = criterion ?? "";
            Title = Words.T("criterion.title");
            Width = 1000;
            Height = 720;
            MinWidth = 680;
            MinHeight = 450;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;

            _text = new TextBox { Name = "CriterionRaw", Text = _initial, Watermark = "Qa=1630&Qo=10016" };
            _groups = new StackPanel { Name = "CriterionGroups", Spacing = 8 };
            _error = new TextBlock { Foreground = Skin.WrongBrush, TextWrapping = TextWrapping.Wrap };
            _ok = new Button { Name = "CriterionAccept", Content = Words.T("criterion.ok") };
            var cancel = new Button { Content = Words.T("criterion.cancel") };
            cancel.Click += (_, _) => Close(null);
            _ok.Click += (_, _) =>
            {
                string text = _text.Text ?? "";
                if (!CriterionSyntax.IsValid(text) && text != _initial) { Validate(); return; }
                _result = text;
                Close(_result);
            };
            _text.PropertyChanged += (_, e) =>
            {
                if (e.Property != TextBox.TextProperty || _updatingText) return;
                RebuildFromText();
            };

            var top = new StackPanel { Spacing = 6, Margin = new Thickness(0, 0, 0, 10) };
            top.Children.Add(new TextBlock { Text = Words.T("criterion.hint"), TextWrapping = TextWrapping.Wrap });
            top.Children.Add(new TextBlock { Text = Words.T("criterion.contextHint"), Foreground = Skin.TextSoftBrush, TextWrapping = TextWrapping.Wrap });
            var bottom = new StackPanel { Spacing = 6, Margin = new Thickness(0, 10, 0, 0) };
            bottom.Children.Add(Skin.Label(Words.T("criterion.raw")));
            bottom.Children.Add(_text);
            bottom.Children.Add(_error);
            bottom.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { _ok, cancel } });
            var layout = new DockPanel { Margin = new Thickness(16), LastChildFill = true };
            DockPanel.SetDock(top, Dock.Top); layout.Children.Add(top);
            DockPanel.SetDock(bottom, Dock.Bottom); layout.Children.Add(bottom);
            layout.Children.Add(new ScrollViewer
            {
                Content = _groups,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            });
            Content = layout;
            RebuildFromText();
        }

        private void Validate()
        {
            string text = _text.Text ?? "";
            bool valid = CriterionSyntax.IsValid(text);
            _ok.IsEnabled = valid || text == _initial;
            _error.Text = string.Join("\n", valid ? _lookupErrors : _lookupErrors.Prepend(Words.T("criterion.invalid")));
        }

        private void RebuildFromText()
        {
            bool valid = CriterionSyntax.TryParse(_text.Text, out _root);
            _groups.Children.Clear();
            _descriptions.Clear();
            if (valid) _groups.Children.Add(Group(_root, null));
            else _groups.Children.Add(new TextBlock { Text = Words.T("criterion.rawOnly"), TextWrapping = TextWrapping.Wrap });
            Validate();
        }

        private void Commit()
        {
            _updatingText = true;
            try { _text.Text = CriterionSyntax.Write(_root); }
            finally { _updatingText = false; }
            foreach (var describe in _descriptions) describe();
            Validate();
        }

        private void Render()
        {
            _groups.Children.Clear();
            _descriptions.Clear();
            _groups.Children.Add(Group(_root, null));
            Commit();
        }

        private Control Group(CriterionGroup group, CriterionGroup? parent)
        {
            var panel = new StackPanel { Spacing = 6 };
            var header = new WrapPanel();
            var join = new ComboBox
            {
                Name = "CriterionGroupJoin",
                ItemsSource = new[] { Words.T("criterion.all"), Words.T("criterion.any") },
                SelectedIndex = group.Join == '&' ? 0 : 1,
                MinWidth = 180,
            };
            var explanation = new TextBlock { Name = "CriterionGroupDescription", TextWrapping = TextWrapping.Wrap, Foreground = Skin.TextSoftBrush };
            void DescribeGroup() => explanation.Text = (group.Children.Count == 0 ? "" : Words.T(
                group.Join == '&' ? "criterion.allDescription" : "criterion.anyDescription") + " ") +
                CriterionCatalog.DescribeGroup(group, _values.DescribeValue);
            _descriptions.Add(DescribeGroup);
            DescribeGroup();
            join.SelectionChanged += (_, _) =>
            {
                group.Join = join.SelectedIndex == 1 ? '|' : '&';
                DescribeGroup();
                Commit();
            };
            header.Children.Add(join);
            if (parent != null)
            {
                var remove = new Button { Name = "CriterionRemoveGroup", Content = "×", Margin = new Thickness(8, 0, 0, 0) };
                ToolTip.SetTip(remove, Words.T("criterion.removeGroup"));
                remove.Click += (_, _) => { parent.Children.Remove(group); Render(); };
                header.Children.Add(remove);
            }
            panel.Children.Add(header);
            panel.Children.Add(explanation);
            foreach (var child in group.Children)
            {
                if (child is CriterionGroup nested) panel.Children.Add(Group(nested, group));
                else if (child is CriterionCondition condition) panel.Children.Add(Condition(condition, group));
            }
            var addCondition = new Button { Name = "CriterionAddCondition", Content = Words.T("criterion.addCondition") };
            var addGroup = new Button { Name = "CriterionAddGroup", Content = Words.T("criterion.addGroup") };
            addCondition.Click += (_, _) => { group.Children.Add(new CriterionCondition { Code = "Qa" }); Render(); };
            addGroup.Click += (_, _) => { group.Children.Add(new CriterionGroup()); Render(); };
            panel.Children.Add(new WrapPanel { Children = { addCondition, addGroup } });
            return new Border
            {
                Name = "CriterionGroup",
                BorderBrush = Skin.LineBrush,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(5),
                Padding = new Thickness(10),
                Child = panel,
            };
        }

        private Control Condition(CriterionCondition condition, CriterionGroup parent)
        {
            var panel = new StackPanel { Name = "CriterionCondition", Spacing = 3 };
            var choices = CriterionCatalog.Choices();
            var types = new ComboBox { Name = "CriterionType", ItemsSource = choices, Width = 250,
                SelectedIndex = Array.IndexOf(CriterionCatalog.Codes, condition.Code) };
            var code = new TextBox { Name = "CriterionCode", Text = condition.Code, Width = 75, Watermark = Words.T("criterion.code") };
            var operators = new[] { "=", "!", "<", ">", "~", "E", "X" };
            var op = new ComboBox { Name = "CriterionOperator", Width = 70, ItemsSource = operators,
                SelectedIndex = Array.IndexOf(operators, condition.Operator.ToString()) };
            var valueHost = new ContentControl();
            var remove = new Button { Name = "CriterionRemoveCondition", Content = "×" };
            ToolTip.SetTip(remove, Words.T("criterion.removeCondition"));
            var description = new TextBlock { Name = "CriterionConditionDescription", TextWrapping = TextWrapping.Wrap,
                Foreground = Skin.TextSoftBrush, Text = CriterionCatalog.Describe(condition, _values.DescribeValue) };
            void Update()
            {
                description.Text = CriterionCatalog.Describe(condition, _values.DescribeValue);
                Commit();
            }
            void ValueEditor()
            {
                var value = Picker.Of(_values.Choices(condition.Code), choice => choice.Name, choice => choice.Id,
                    Words.T("criterion.searchValue"), choice =>
                    {
                        string selected = CriterionValueCatalogue.Select(condition.Code, condition.Value, choice.Id);
                        if (valueHost.Content is AutoCompleteBox box) box.Text = selected;
                    }, 260);
                value.Name = "CriterionValue";
                var filter = value.ItemFilter;
                value.ItemFilter = (search, item) => filter?.Invoke(
                    CriterionValueCatalogue.SearchText(condition.Code, search), item) == true;
                value.ItemSelector = (text, item) => item is CriterionValue choice
                    ? CriterionValueCatalogue.Select(condition.Code, condition.Value, choice.Id) : text;
                value.Text = condition.Value;
                value.PropertyChanged += (_, e) =>
                {
                    if (e.Property != AutoCompleteBox.TextProperty) return;
                    condition.Value = value.Text ?? "";
                    Update();
                };
                valueHost.Content = value;
            }
            ValueEditor();
            bool updatingType = false;
            types.SelectionChanged += (_, _) =>
            {
                if (updatingType || types.SelectedIndex < 0) return;
                code.Text = CriterionCatalog.Codes[types.SelectedIndex];
            };
            code.PropertyChanged += (_, e) =>
            {
                if (e.Property != TextBox.TextProperty) return;
                condition.Code = code.Text ?? "";
                ValueEditor();
                updatingType = true;
                try { types.SelectedIndex = Array.IndexOf(CriterionCatalog.Codes, condition.Code); }
                finally { updatingType = false; }
                Update();
            };
            op.SelectionChanged += (_, _) =>
            {
                if (op.SelectedItem is not string selected || selected.Length == 0) return;
                condition.Operator = selected[0];
                Update();
            };
            remove.Click += (_, _) => { parent.Children.Remove(condition); Render(); };
            var line = new WrapPanel();
            foreach (var control in new Control[] { types, code, op, valueHost, remove })
            {
                control.Margin = new Thickness(0, 0, 6, 0);
                line.Children.Add(control);
            }
            panel.Children.Add(line);
            panel.Children.Add(description);
            return panel;
        }

        /// <summary>Returns null on cancel, otherwise the exact edited expression.</summary>
        public static Task<string?> Open(Control from, string? criterion, WorldData? world = null)
        {
            var editor = new CriterionEditor(criterion, world: world);
            if (TopLevel.GetTopLevel(from) is Window owner) return editor.ShowDialog<string?>(owner);
            var result = new TaskCompletionSource<string?>();
            editor.Closed += (_, _) => result.TrySetResult(editor._result);
            editor.Show();
            return result.Task;
        }
    }
}
