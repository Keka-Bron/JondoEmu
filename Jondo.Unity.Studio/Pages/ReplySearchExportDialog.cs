using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Jondo.Unity.Studio.Data;
using Jondo.Unity.Studio.Ui;

namespace Jondo.Unity.Studio.Pages
{
    /// <summary>Search all client replies and export the matching ids and text.</summary>
    public sealed class ReplySearchExportDialog : Window
    {
        private readonly IReadOnlyList<NpcReplyText> _allReplies;
        private readonly TextBox _search;
        private readonly ListBox _results;
        private readonly TextBlock _status;
        private List<NpcReplyText> _matching = new List<NpcReplyText>();

        public ReplySearchExportDialog(NpcCatalogue catalogue)
        {
            Title = Words.T("dlg.exportReplies");
            Width = 760;
            Height = 620;
            MinWidth = 480;
            MinHeight = 360;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;

            _allReplies = catalogue.NpcReplies();
            _search = new TextBox { Watermark = Words.T("dlg.searchReplies"), MinHeight = 30 };
            _results = new ListBox();
            _status = new TextBlock { Foreground = Skin.TextSoftBrush, TextWrapping = TextWrapping.Wrap };

            var searchArea = new StackPanel { Spacing = 6, Margin = new Thickness(12) };
            searchArea.Children.Add(_search);
            searchArea.Children.Add(_status);

            var json = new Button { Content = Words.T("dlg.exportJson"), IsEnabled = false };
            var csv = new Button { Content = Words.T("dlg.exportCsv"), IsEnabled = false };
            var close = new Button { Content = Words.T("dlg.close") };
            json.Click += async (_, _) => await Export(isJson: true);
            csv.Click += async (_, _) => await Export(isJson: false);
            close.Click += (_, _) => Close();

            var buttons = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right,
                Spacing = 8,
                Margin = new Thickness(12),
            };
            buttons.Children.Add(json);
            buttons.Children.Add(csv);
            buttons.Children.Add(close);

            var layout = new DockPanel { LastChildFill = true };
            DockPanel.SetDock(searchArea, Dock.Top);
            DockPanel.SetDock(buttons, Dock.Bottom);
            layout.Children.Add(searchArea);
            layout.Children.Add(buttons);
            layout.Children.Add(_results);
            Content = layout;

            void Refresh()
            {
                _matching = ReplySearchExport.Search(_allReplies, _search.Text);
                _results.ItemsSource = _matching;
                _status.Text = Words.T("dlg.replyResults", _matching.Count.ToString("N0"));
                json.IsEnabled = csv.IsEnabled = _matching.Count > 0;
            }

            _search.TextChanged += (_, _) => Refresh();
            Refresh();
        }

        private async Task Export(bool isJson)
        {
            string extension = isJson ? "json" : "csv";
            try
            {
                var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
                {
                    Title = Words.T(isJson ? "dlg.exportJson" : "dlg.exportCsv"),
                    SuggestedFileName = "npc-replies." + extension,
                    DefaultExtension = extension,
                    FileTypeChoices = new[]
                    {
                        new FilePickerFileType(isJson ? "JSON" : "CSV")
                        {
                            Patterns = new[] { "*." + extension },
                        },
                    },
                });
                if (file == null) return;

                await using Stream stream = await file.OpenWriteAsync();
                using var writer = new StreamWriter(stream, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
                await writer.WriteAsync(isJson
                    ? ReplySearchExport.Json(_matching)
                    : ReplySearchExport.Csv(_matching));
                _status.Text = Words.T("dlg.exported", Path.GetFileName(file.Name));
            }
            catch (IOException ex)
            {
                _status.Text = Words.T("common.couldNotSave", ex.Message);
            }
            catch (UnauthorizedAccessException ex)
            {
                _status.Text = Words.T("common.couldNotSave", ex.Message);
            }
            catch (JsonException ex)
            {
                _status.Text = Words.T("common.couldNotSave", ex.Message);
            }
        }
    }
}
