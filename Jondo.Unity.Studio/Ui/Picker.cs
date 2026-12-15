using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia;

namespace Jondo.Unity.Studio.Ui
{
    /// <summary>
    /// A field you type into to find one thing out of thousands.
    /// </summary>
    /// <remarks>
    /// The first version of these screens used a plain drop-down. With 6,468 NPCs and 5,134
    /// monsters in it, finding "Milubo Grankrok" meant scrolling a list the height of a book —
    /// which is not a small annoyance, it is the difference between the screen being usable and
    /// not.
    ///
    /// Matching is on the name <em>and</em> on the id, because both are how people refer to these
    /// things here: a name when reading, an id when it came out of a log or a capture.
    /// </remarks>
    public static class Picker
    {
        /// <summary>How many matches are offered at once. More is a wall, fewer is a guess.</summary>
        private const int Shown = 40;

        /// <summary>
        /// Builds the field.
        /// </summary>
        /// <param name="items">Everything it can find.</param>
        /// <param name="line">What one item reads as.</param>
        /// <param name="key">The id, matched as well as the name.</param>
        /// <param name="chosen">Called with the item once one is picked.</param>
        public static AutoCompleteBox Of<T>(IEnumerable<T> items, Func<T, string> line, Func<T, long> key,
                                            string placeholder, Action<T> chosen, double width = 300,
                                            Func<T, IImage?>? picture = null,
                                            Func<T, CancellationToken, Task<IImage?>>? loadPicture = null)
            where T : class
        {
            var choices = new List<T>(items);
            var labels = new Dictionary<T, (string Name, string Id)>(ReferenceEqualityComparer.Instance);
            foreach (var item in choices) labels[item] = (line(item), key(item).ToString());
            var box = new AutoCompleteBox
            {
                ItemsSource = choices,
                Width = width,
                Watermark = placeholder,
                MinimumPrefixLength = 1,
                MinimumPopulateDelay = TimeSpan.FromMilliseconds(120),
                MaxDropDownHeight = 420,
                FilterMode = AutoCompleteFilterMode.None,
                VerticalAlignment = VerticalAlignment.Center,
            };

            // Matching is done here rather than by FilterMode so that the id counts too, and so
            // that the list is cut off before it becomes a wall.
            int matched = 0;
            string? previousSearch = null;
            box.ItemFilter = (search, item) =>
            {
                if (!string.Equals(previousSearch, search, StringComparison.Ordinal))
                {
                    previousSearch = search;
                    matched = 0;
                }
                if (matched >= Shown || item is not T typed) return false;

                search = (search ?? "").Trim();
                if (search.Length == 0) return false;

                var label = labels[typed];
                bool hit = label.Name.Contains(search, StringComparison.CurrentCultureIgnoreCase)
                        || label.Id.Contains(search, StringComparison.Ordinal);

                if (!hit) return false;
                return matched++ < Shown;
            };

            box.Populating += (_, _) => matched = 0;

            box.ItemTemplate = new FuncDataTemplate<T>((item, _) =>
            {
                var row = new Grid { ColumnDefinitions = new ColumnDefinitions("30,58,*") };

                // The picture when there is one, and nothing at all when there is not: a row of
                // empty boxes reads as a list that failed to load.
                var image = picture?.Invoke(item);
                if (image != null || loadPicture != null)
                {
                    var shown = new Image
                    {
                        Source = image,
                        Width = 24,
                        Height = 24,
                        VerticalAlignment = VerticalAlignment.Center,
                    };
                    Grid.SetColumn(shown, 0);
                    row.Children.Add(shown);
                    if (loadPicture != null) LoadPicture(shown, token => loadPicture(item, token));
                }

                var id = Skin.Fixed(labels[item].Id, Skin.TextFaintBrush);
                Grid.SetColumn(id, 1);
                row.Children.Add(id);

                var name = new TextBlock
                {
                    Text = labels[item].Name,
                    Foreground = Skin.TextBrush,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                    VerticalAlignment = VerticalAlignment.Center,
                };
                Grid.SetColumn(name, 2);
                row.Children.Add(name);

                return row;
            }, supportsRecycling: true);

            box.SelectionChanged += (_, _) =>
            {
                if (box.SelectedItem is T picked) chosen(picked);
            };

            return box;
        }

        internal static void LoadPicture(Image target, Func<CancellationToken, Task<IImage?>> load)
        {
            CancellationTokenSource? pending = null;
            target.AttachedToVisualTree += async (_, _) =>
            {
                pending?.Cancel();
                using var cancellation = new CancellationTokenSource();
                pending = cancellation;
                try
                {
                    var image = await load(cancellation.Token);
                    if (!cancellation.IsCancellationRequested) target.Source = image;
                }
                catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
                finally
                {
                    if (ReferenceEquals(pending, cancellation)) pending = null;
                }
            };
            target.DetachedFromVisualTree += (_, _) => pending?.Cancel();
        }

        /// <summary>Empties the field, so the next search starts clean.</summary>
        public static void Clear(AutoCompleteBox box)
        {
            box.SelectedItem = null;
            box.Text = "";
        }

        internal static Grid WithManualId(AutoCompleteBox search, string buttonName, string tooltip,
                                          Func<int, bool> canAdd, Action<int> chosen)
        {
            var add = new Button { Name = buttonName, Content = "+", IsEnabled = false, Margin = new Thickness(4, 0, 0, 0) };
            ToolTip.SetTip(add, tooltip);
            search.PropertyChanged += (_, e) =>
            {
                if (e.Property != AutoCompleteBox.TextProperty) return;
                add.IsEnabled = int.TryParse(search.Text, out int id) && id > 0 && canAdd(id);
            };
            add.Click += (_, _) =>
            {
                if (!int.TryParse(search.Text, out int id) || id <= 0 || !canAdd(id)) return;
                chosen(id);
            };
            var line = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), HorizontalAlignment = HorizontalAlignment.Stretch };
            Grid.SetColumn(add, 1);
            line.Children.Add(search);
            line.Children.Add(add);
            return line;
        }
    }
}
