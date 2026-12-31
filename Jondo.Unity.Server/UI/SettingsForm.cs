using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Jondo.Unity.Launcher;
using Jondo.Unity.Launcher.UI;

namespace Jondo.Unity.Server.UI;

/// <summary>What the settings of every game are shown with: cards of numbers, switches, choices and lines of text.</summary>
internal abstract class SettingsForm(Language language) : UserControl
{
    private readonly List<NumericUpDown> _numbers = new();
    private protected readonly SettingsCardsPanel Cards = new() { Name = "SettingsCards", Margin = new Thickness(24, 0, 24, 16) };
    private protected Language Shown => language;
    private protected string T(string key) => ServerSettingsTexts.Get(language, key);
    private protected System.Globalization.CultureInfo Culture => System.Globalization.CultureInfo.GetCultureInfo(
        language switch { Language.En => "en-GB", Language.Fr => "fr-FR", Language.Pt => "pt-BR", Language.Ru => "ru-RU", _ => "es-ES" });

    /// <summary>Something of the form is not as it was.</summary>
    private protected abstract void Changed();

    private protected bool ValidNumbers() => _numbers.All(ValidNumber);

    /// <summary>The cards, that scroll when the window is too low for them.</summary>
    private protected ScrollViewer Scroll()
    {
        var scroll = new ScrollViewer { Name = "SettingsScroll", Content = Cards, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled };
        scroll.SizeChanged += (_, _) =>
        {
            Cards.ViewportHeight = Math.Max(0, scroll.Bounds.Height - Cards.Margin.Top - Cards.Margin.Bottom);
            Cards.InvalidateMeasure();
        };
        return scroll;
    }

    private protected TextBox Line(string name, string value, string placeholder, Action<string> set)
    {
        var line = new TextBox { Name = name, Text = value, Watermark = T(placeholder), MaxLength = 300 };
        line.PropertyChanged += (_, e) => { if (e.Property == TextBox.TextProperty) { set(line.Text ?? ""); Changed(); } };   // TextChanged comes later
        return line;
    }

    /// <summary>One of a few, in a list that opens.</summary>
    private protected Control Choice<TValue>(string label, string? hint, IReadOnlyList<(TValue Value, string Text)> from, TValue value, Action<TValue> set)
    {
        var list = new ComboBox { Name = label, Width = 190, ItemsSource = from.Select(f => T(f.Text)).ToList(), VerticalAlignment = VerticalAlignment.Center };
        list.SelectedIndex = Math.Max(0, from.ToList().FindIndex(f => EqualityComparer<TValue>.Default.Equals(f.Value, value)));
        list.SelectionChanged += (_, _) =>
        {
            if (list.SelectedIndex < 0) return;
            set(from[list.SelectedIndex].Value);
            Changed();
        };
        return Row(label, hint, list);
    }

    private protected TextBlock Note(string key)
    {
        var note = ServerTheme.Text(T(key), 12, LauncherPalette.MutedGold);
        note.TextWrapping = TextWrapping.Wrap;
        return note;
    }

    /// <summary>
    /// A card's explanation, which goes with the rows' hints: hidden when the cards are compacted to
    /// fit the window, and then the card's tooltip.
    /// </summary>
    private protected TextBlock CardHint(string key)
    {
        var note = Note(key);
        Cards.Hints.Add(note);
        return note;
    }

    private TextBlock Heading(string title)
    {
        var heading = ServerTheme.Text(T(title), 14, LauncherPalette.LightGold);
        heading.FontWeight = FontWeight.Bold; heading.TextWrapping = TextWrapping.Wrap;
        heading.VerticalAlignment = VerticalAlignment.Center;
        return heading;
    }

    /// <summary>A card whose title carries its switch, named after it: what is under it only shows while it is on.</summary>
    private protected Border SwitchCard(string title, string hint, bool on, Action<bool> set, params Control[] children)
    {
        var options = new StackPanel { Spacing = 14, IsVisible = on };
        options.Children.Add(CardHint(hint));
        options.Children.AddRange(children);
        var toggle = Switch(title, on, value => { set(value); options.IsVisible = value; });
        toggle.Margin = new Thickness(12, 0, 0, 0);
        Grid.SetColumn(toggle, 1);
        var head = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Children = { Heading(title), toggle } };
        var card = ServerTheme.Card(new StackPanel { Spacing = 14, Children = { head, options } });
        ToolTip.SetTip(card, T(hint));
        return card;
    }

    private protected Border Card(string title, params Control[] children)
    {
        var stack = new StackPanel { Spacing = 14 };
        stack.Children.Add(Heading(title));
        foreach (var child in children) stack.Children.Add(child);
        var card = ServerTheme.Card(stack);
        var tips = children.OfType<TextBlock>().Where(Cards.Hints.Contains).Select(t => t.Text).ToList();
        if (tips.Count > 0) ToolTip.SetTip(card, string.Join(Environment.NewLine, tips));
        return card;
    }

    private protected Control Row(string label, string? hint, Control input)
    {
        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        input.Margin = new Thickness(12, 0, 0, 0);
        var labels = new StackPanel { Spacing = 4, VerticalAlignment = VerticalAlignment.Center };
        var text = ServerTheme.Text(T(label)); text.TextWrapping = TextWrapping.Wrap;
        labels.Children.Add(text);
        if (hint != null)
        {
            string explanation = T(hint);
            var note = ServerTheme.Text(explanation, 12, LauncherPalette.MutedGold);
            note.TextWrapping = TextWrapping.Wrap;
            labels.Children.Add(note);
            Cards.Hints.Add(note);
            ToolTip.SetTip(row, explanation);
        }
        row.Children.Add(labels); Grid.SetColumn(input, 1); row.Children.Add(input);
        return row;
    }

    private protected Control Number(string label, string? hint, decimal value, decimal min, decimal max, decimal step,
        string unit, Action<decimal> set, int decimals = 0)
    {
        var number = new NumericUpDown
        {
            Name = label, Minimum = min, Maximum = max, Increment = step, Value = Math.Clamp(value, min, max),
            FormatString = decimals == 0 ? "0" : "0.##", Width = max >= 1_000_000 ? 200 : max >= 1000 ? 140 : 114,   // the arrows take most of the narrow one
            NumberFormat = Culture.NumberFormat,
        };
        number.Text = number.Value.Value.ToString(Culture.NumberFormat);
        _numbers.Add(number);
        // Clamped legacy file values must agree with what is displayed and will be saved.
        set(number.Value.Value);
        number.ValueChanged += (_, _) =>
        {
            if (number.Value is decimal v) set(v);
            Changed();
        };
        number.PropertyChanged += (_, e) => { if (e.Property == NumericUpDown.TextProperty) Changed(); };
        var input = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, VerticalAlignment = VerticalAlignment.Center };
        input.Children.Add(number);
        if (unit.Length > 0) input.Children.Add(ServerTheme.Text(ServerSettingsTexts.Unit(language, unit), 12, LauncherPalette.MutedGold));
        return Row(label, hint, input);
    }

    /// <summary>Puts another value in a number already drawn, by its label.</summary>
    private protected void Show(string label, decimal value)
    {
        if (_numbers.FirstOrDefault(n => n.Name == label) is { } number) number.Value = value;
    }

    private protected Control Toggle(string label, string? hint, bool value, Action<bool> set) => Toggle(label, hint, value, set, out _);

    private protected Control Toggle(string label, string? hint, bool value, Action<bool> set, out ToggleSwitch toggle)
    {
        toggle = Switch(label, value, set);
        return Row(label, hint, toggle);
    }

    private ToggleSwitch Switch(string name, bool value, Action<bool> set)
    {
        var toggle = new ToggleSwitch { Name = name, IsChecked = value, OnContent = "", OffContent = "", VerticalAlignment = VerticalAlignment.Center };
        toggle.IsCheckedChanged += (_, _) => { set(toggle.IsChecked == true); Changed(); };
        return toggle;
    }

    private static bool ValidNumber(NumericUpDown number) => number.Value != null &&
        decimal.TryParse(number.Text, System.Globalization.NumberStyles.Number, number.NumberFormat, out var parsed) &&
        parsed >= number.Minimum && parsed <= number.Maximum &&
        (number.FormatString != "0" || parsed == decimal.Truncate(parsed));
}
