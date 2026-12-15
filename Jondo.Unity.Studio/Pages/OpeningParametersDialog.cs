using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Jondo.Unity.Studio.Ui;
using Jondo.Unity.World.Content;

namespace Jondo.Unity.Studio.Pages
{
    internal static class OpeningParameters
    {
        public static readonly PropertyInfo[] Fields = typeof(DialogueOpening).GetProperties()
            .Where(p => p.SetMethod != null && p.Name != nameof(DialogueOpening.ExtensionFields)
                         && p.Name != nameof(DialogueOpening.Criterion))
            .ToArray();

        public static string Format(PropertyInfo field, DialogueOpening opening)
            => JsonSerializer.Serialize(field.GetValue(opening), field.PropertyType);

        public static DialogueOpening Apply(DialogueOpening opening, Func<PropertyInfo, string> read)
        {
            var edited = opening.Copy();
            foreach (var field in Fields)
            {
                try
                {
                    object? value = JsonSerializer.Deserialize(read(field), field.PropertyType);
                    if (value == null || HasNull(value)) throw new FormatException("Null values are not allowed.");
                    field.SetValue(edited, value);
                }
                catch (JsonException ex) { throw new FormatException($"{field.Name}: {ex.Message}", ex); }
                catch (FormatException ex) { throw new FormatException($"{field.Name}: {ex.Message}", ex); }
            }
            return edited;
        }

        private static bool HasNull(object value)
        {
            if (value is string || value is not IEnumerable items) return false;
            foreach (object? item in items)
                if (item == null || HasNull(item)) return true;
            return false;
        }
    }

    internal sealed class OpeningParametersDialog : Window
    {
        private readonly DialogueOpening _opening;
        private readonly Dictionary<PropertyInfo, TextBox> _fields = new Dictionary<PropertyInfo, TextBox>();
        private readonly TextBlock _error = new TextBlock { Foreground = Skin.WrongBrush, TextWrapping = TextWrapping.Wrap };
        public DialogueOpening? Result { get; private set; }

        public OpeningParametersDialog(DialogueOpening opening)
        {
            _opening = opening;
            Title = Words.T("dlg.openingParameters");
            Width = 620;
            Height = 720;
            MinWidth = 440;
            MinHeight = 380;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            var fields = new StackPanel { Spacing = 8, Margin = new Thickness(12) };
            foreach (var field in OpeningParameters.Fields)
            {
                var input = new TextBox { Text = OpeningParameters.Format(field, opening) };
                _fields.Add(field, input);
                fields.Children.Add(new TextBlock
                {
                    Text = Words.T("dlg.opening." + field.Name),
                    Foreground = Skin.TextSoftBrush,
                    TextWrapping = TextWrapping.Wrap,
                });
                fields.Children.Add(input);
            }
            var save = new Button { Content = Words.T("common.save") };
            var cancel = new Button { Content = Words.T("dlg.cancel") };
            save.Click += (_, _) =>
            {
                try
                {
                    Result = OpeningParameters.Apply(_opening, field => _fields[field].Text ?? "");
                    Close();
                }
                catch (FormatException ex) { _error.Text = ex.Message; }
            };
            cancel.Click += (_, _) => Close();
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right };
            buttons.Children.Add(cancel);
            buttons.Children.Add(save);
            var footer = new StackPanel { Spacing = 6, Margin = new Thickness(12) };
            footer.Children.Add(_error);
            footer.Children.Add(buttons);
            var layout = new DockPanel();
            DockPanel.SetDock(footer, Dock.Bottom);
            layout.Children.Add(footer);
            layout.Children.Add(new ScrollViewer { Content = fields, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
            Content = layout;
        }
    }
}
