using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Jondo.Unity.Studio.Data;

namespace Jondo.Unity.Studio.Ui
{
    internal sealed class ElementField : StackPanel
    {
        private readonly TextBox _search;
        private readonly ListBox _found;
        private readonly Func<IReadOnlyList<MapElement>> _elements;
        public MapElement? SelectedElement => _found.SelectedItem as MapElement;
        public event Action<MapElement>? Chosen;

        public ElementField(Func<IReadOnlyList<MapElement>> elements)
        {
            _elements = elements;
            Spacing = 4;
            _search = new TextBox { Watermark = Words.T("gate.elementSearch") };
            _found = new ListBox
            {
                MaxHeight = 160,
                IsVisible = false,
                ItemTemplate = new FuncDataTemplate<MapElement>((element, _) =>
                    new TextBlock { Text = Describe(element) }),
            };
            _search.TextChanged += (_, _) => Refresh();
            _found.SelectionChanged += (_, _) =>
            {
                if (SelectedElement is { } element) Chosen?.Invoke(element);
            };
            Children.Add(_search);
            Children.Add(_found);
        }

        internal void Refresh()
        {
            string text = (_search.Text ?? "").Trim();
            _found.ItemsSource = text.Length == 0 ? Array.Empty<MapElement>() :
                _elements().Where(element => element.ElementId > 0 && element.ElementId <= int.MaxValue &&
                    Describe(element).Contains(text, StringComparison.CurrentCultureIgnoreCase)).Take(50).ToArray();
            _found.IsVisible = text.Length > 0;
        }

        private static string Describe(MapElement element)
            => Words.T("gate.elementResult", element.ElementId, element.Cell, element.GfxId);
    }
}
