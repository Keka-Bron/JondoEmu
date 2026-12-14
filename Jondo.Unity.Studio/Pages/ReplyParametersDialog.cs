using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Jondo.Unity.Studio.Ui;
using Jondo.Unity.World.Content;

namespace Jondo.Unity.Studio.Pages
{
    /// <summary>Edit modeled reply fields, with criterion text handled by the shared criterion editor.</summary>
    public sealed class ReplyParametersDialog : Window
    {
        private readonly DialogueChoice _choice;
        private readonly Dictionary<PropertyInfo, Control> _fields = new Dictionary<PropertyInfo, Control>();
        private readonly TextBlock _error;

        public DialogueChoice? Result { get; private set; }

        public ReplyParametersDialog(DialogueChoice choice)
        {
            _choice = choice;
            Title = Words.T("dlg.parameters");
            Width = 620;
            Height = 720;
            MinWidth = 440;
            MinHeight = 380;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;

            var content = new StackPanel { Spacing = 8, Margin = new Thickness(12) };
            foreach (var field in DialogueChoiceParameters.Fields()
                         .Where(field => field.Name != nameof(DialogueChoice.Criterion)))
            {
                var panel = new StackPanel { Spacing = 3 };
                string labelKey = "dlg.field." + field.Name;
                string label = Words.T(labelKey);
                panel.Children.Add(new TextBlock
                {
                    Text = label == labelKey ? field.Name : $"{label} ({field.Name})",
                    Foreground = Skin.TextSoftBrush,
                    FontSize = 12,
                    TextWrapping = TextWrapping.Wrap,
                });
                string? helpKey = field.Name switch
                {
                    nameof(DialogueChoice.TeachesEmotes) => "dlg.parameter.emotesHelp",
                    nameof(DialogueChoice.HidesNpcs) => "dlg.parameter.hidesNpcsHelp",
                    nameof(DialogueChoice.RestoresLife) => "dlg.parameter.restoresLifeHelp",
                    _ => null,
                };
                if (helpKey != null)
                    panel.Children.Add(new TextBlock
                    {
                        Text = Words.T(helpKey),
                        Foreground = Skin.TextSoftBrush,
                        FontSize = 12,
                        TextWrapping = TextWrapping.Wrap,
                    });

                Control input;
                if (field.Name == nameof(DialogueChoice.Door))
                {
                    var doors = new List<string> { "", DialogueChoice.KeyDoor, DialogueChoice.KeyringDoor };
                    if (!doors.Contains(choice.Door)) doors.Add(choice.Door);
                    var door = new ComboBox
                    {
                        ItemsSource = doors,
                        SelectedItem = choice.Door,
                    };
                    input = door;
                }
                else if (field.PropertyType == typeof(bool))
                {
                    bool opaque = field.Name == nameof(DialogueChoice.AfterQuest) && choice.OpaqueAfterQuest != null;
                    input = new CheckBox { IsChecked = (bool)field.GetValue(choice)!, IsEnabled = !opaque };
                    if (opaque)
                        panel.Children.Add(new TextBlock
                        {
                            Text = Words.T("dlg.opaqueAfterQuest", choice.OpaqueAfterQuest!),
                            Foreground = Skin.TextSoftBrush,
                            TextWrapping = TextWrapping.Wrap,
                        });
                }
                else
                {
                    input = new TextBox
                    {
                        Text = DialogueChoiceParameters.Format(field, choice),
                        Watermark = field.PropertyType == typeof(string) ? "" : Words.T("dlg.jsonValue"),
                        AcceptsReturn = field.PropertyType != typeof(string),
                        MinHeight = field.PropertyType == typeof(string) ? 28 : 48,
                    };
                }

                input.Name = field.Name;
                _fields.Add(field, input);
                panel.Children.Add(input);
                content.Children.Add(panel);
            }

            _error = new TextBlock
            {
                Foreground = Skin.WrongBrush,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 4),
            };

            var save = new Button { Content = Words.T("common.save"), MinWidth = 90 };
            var cancel = new Button { Content = Words.T("dlg.cancel"), MinWidth = 90 };
            save.Click += (_, _) => Save();
            cancel.Click += (_, _) => Close();

            var buttons = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right,
                Spacing = 8,
            };
            buttons.Children.Add(cancel);
            buttons.Children.Add(save);

            var footer = new StackPanel { Spacing = 4, Margin = new Thickness(12) };
            footer.Children.Add(_error);
            footer.Children.Add(buttons);

            var layout = new DockPanel { LastChildFill = true };
            DockPanel.SetDock(footer, Dock.Bottom);
            layout.Children.Add(footer);
            layout.Children.Add(new ScrollViewer
            {
                Content = content,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            });
            Content = layout;
        }

        private void Save()
        {
            try
            {
                Result = DialogueChoiceParameters.Apply(_choice, field =>
                {
                    if (field.Name == nameof(DialogueChoice.Criterion))
                        return _choice.Criterion;
                    if (_fields[field] is ComboBox door)
                        return door.SelectedItem as string ?? "";
                    if (_fields[field] is CheckBox checkbox)
                        return checkbox.IsChecked == true ? "true" : "false";
                    return ((TextBox)_fields[field]).Text ?? "";
                });
                Close();
            }
            catch (FormatException ex)
            {
                string message = ex.Message;
                int start = message.IndexOf("for ", StringComparison.Ordinal);
                int colon = message.IndexOf(": ", start < 0 ? 0 : start, StringComparison.Ordinal);
                string field = start >= 0 && colon > start ? message[(start + 4)..colon] : "";
                string reason = ex.InnerException?.Message ?? message;
                _error.Text = Words.T("dlg.badParameter", field, reason);
            }
        }
    }
}
