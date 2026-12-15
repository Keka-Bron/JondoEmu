using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.Input;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using Jondo.Unity.Studio.Data;
using Jondo.Unity.Studio.Pages;
using Jondo.Unity.Studio.Ui;
using Xunit;

namespace Jondo.Unity.Tests.Studio;

public sealed class CrossMapEventsPageTests : IDisposable
{
    private readonly MapCatalogue _maps = new(new[]
    {
        new MapPlace { MapId = 1, Area = "Library", X = 4, Y = 5 },
        new MapPlace { MapId = 2, Area = "Annex", X = 6, Y = 7 },
    });
    private readonly InteractiveCatalogue _elements = new(new[]
    {
        new MapElement { MapId = 1, ElementId = 10, Cell = 100, GfxId = 300 },
        new MapElement { MapId = 2, ElementId = 20, Cell = 200, GfxId = 400 },
        new MapElement { MapId = 2, ElementId = 21, Cell = 201, GfxId = 401 },
    });

    public void Dispose() { _maps.Dispose(); _elements.Dispose(); }

    [AvaloniaFact]
    public void Map_and_element_searches_follow_source_target_and_blank_target_fallback()
    {
        string dir = NewDirectory();
        try
        {
            var doc = CreateDocument(dir);
            var page = new CrossMapEventsPage(doc).Build(_maps, _elements);
            var source = Find<MapIdEditor>(page, "TriggerField_map");
            var target = Find<MapIdEditor>(page, "TriggerField_targetMap");
            var sourceMap = source.GetLogicalDescendants().OfType<MapField>().Single();
            sourceMap.SearchInput.Text = "Library";
            Pump();
            sourceMap.GetLogicalDescendants().OfType<ListBox>().Single().SelectedIndex = 0;
            Assert.Equal("1", source.Value);
            Assert.Contains("Library", source.Description.Text);

            var levers = Find<ElementField>(page, "TriggerLeverSearch");
            SearchElement(levers, "300");
            Assert.Equal("10", Field(page, "lever").Text);
            var targets = Find<ElementField>(page, "TriggerElementSearch");
            SearchElement(targets, "100");
            Assert.Equal("10", Field(page, "element").Text);

            var targetMap = target.GetLogicalDescendants().OfType<MapField>().Single();
            targetMap.SearchInput.Text = "6,7";
            Pump();
            targetMap.GetLogicalDescendants().OfType<ListBox>().Single().SelectedIndex = 0;
            Assert.Equal("2", target.Value);
            SearchElement(targets, "400");
            Assert.Equal("20", Field(page, "element").Text);
            Field(page, "state").Text = "0";
            Click(page, "TriggerApply");
            Assert.True(doc.Dirty);
            Assert.True(Find<Button>(page, "TriggerSave").IsEnabled);
            Assert.Equal(20, MapGateDocument.Long(doc.TriggersOn(1).Single()["targets"]![0]!["element"]));

            Assert.IsType<Button>(targetMap.SearchInput.InnerRightContent).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.Equal("", target.Value);
            SearchElement(targets, "300");
            Assert.Equal("10", Field(page, "element").Text);
            Click(page, "TriggerDiscard");
            Assert.Equal("2", target.Value);
            Assert.Equal("20", Field(page, "element").Text);
            Assert.Contains("Annex", target.Description.Text);

            targetMap.SearchInput.Text = "999";
            targetMap.SearchInput.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Enter });
            Assert.Equal("999", target.Value);
            var results = targets.GetLogicalDescendants().OfType<ListBox>().Single();
            Assert.Empty(results.Items);
        }
        finally { Directory.Delete(dir, true); }
    }

    private static void SearchElement(ElementField field, string text)
    {
        field.GetLogicalDescendants().OfType<TextBox>().Single().Text = text;
        Pump();
        var found = field.GetLogicalDescendants().OfType<ListBox>().Single();
        Assert.Single(found.Items);
        found.SelectedIndex = 0;
        Pump();
    }

    [AvaloniaFact]
    public void Blocked_action_selection_reverts_and_discard_restores_loaded_fields_before_delete()
    {
        string dir = NewDirectory();
        try
        {
            var doc = CreateDocument(dir);
            var page = new CrossMapEventsPage(doc).Build(_maps, _elements);
            LoadLists(page);
            var actions = Find<ListBox>(page, "TriggerActions");
            actions.SelectedIndex = 0;
            Pump();
            Assert.Equal("10", Field(page, "lever").Text);
            Assert.Equal("20", Field(page, "element").Text);

            Field(page, "lever").Text = "999";
            Field(page, "element").Text = "21";
            Pump();
            actions.SelectedIndex = 1;
            Pump();
            Assert.Equal(0, actions.SelectedIndex);
            Assert.Equal("999", Field(page, "lever").Text);
            Assert.Equal("21", Field(page, "element").Text);
            Click(page, "TriggerDelete");
            Assert.Equal(2, ((System.Text.Json.Nodes.JsonArray)doc.TriggersOn(1).Single()["targets"]!).Count);

            Click(page, "TriggerDiscard");
            Assert.Equal("1", Find<MapIdEditor>(page, "TriggerField_map").Value);
            Assert.Equal("10", Field(page, "lever").Text);
            Assert.Equal("2", Find<MapIdEditor>(page, "TriggerField_targetMap").Value);
            Assert.Equal("20", Field(page, "element").Text);
            Assert.Equal(0, actions.SelectedIndex);

            Click(page, "TriggerDelete");
            var trigger = doc.TriggersOn(1).Single();
            Assert.Equal(10, MapGateDocument.Long(trigger["element"]));
            Assert.Equal("keep", trigger["why"]!.GetValue<string>());
            var targets = (System.Text.Json.Nodes.JsonArray)trigger["targets"]!;
            Assert.Single(targets);
            Assert.Equal(21, targets[0]!["element"]!.GetValue<int>());
        }
        finally { Directory.Delete(dir, true); }
    }

    [AvaloniaFact]
    public void Blocked_gate_selection_is_reverted_and_discard_restores_cells_and_source()
    {
        string dir = NewDirectory();
        try
        {
            var doc = CreateDocument(dir);
            var page = new CrossMapEventsPage(doc).Build(_maps, _elements);
            LoadLists(page);
            var actions = Find<ListBox>(page, "TriggerActions");
            var gates = Find<ListBox>(page, "TriggerGates");
            actions.SelectedIndex = 0;
            Pump();
            Field(page, "element").Text = "21";
            Pump();
            gates.SelectedIndex = 1;
            Pump();
            Assert.Equal(-1, gates.SelectedIndex);
            Assert.Equal(0, actions.SelectedIndex);
            Click(page, "TriggerDiscard");

            gates.SelectedIndex = 0;
            Pump();
            Assert.Equal(-1, actions.SelectedIndex);
            Assert.Equal("10", Field(page, "lever").Text);
            Assert.Equal("10", Field(page, "cells").Text);
            Field(page, "cells").Text = "77";
            Pump();
            gates.SelectedIndex = 1;
            Pump();
            Assert.Equal(0, gates.SelectedIndex);
            Click(page, "TriggerDiscard");
            Assert.Equal("10", Field(page, "cells").Text);
            Assert.Equal("10", Field(page, "lever").Text);
            Assert.Equal("20", Field(page, "element").Text);

            Click(page, "TriggerDeleteGate");
            Assert.Equal(21, MapGateDocument.Long(doc.GatesOn(2).Single()["element"]));
        }
        finally { Directory.Delete(dir, true); }
    }

    [AvaloniaFact]
    public void Rebuilding_keeps_selection_and_draft_then_discard_restores_loaded_action()
    {
        string dir = NewDirectory();
        try
        {
            var editor = new CrossMapEventsPage(CreateDocument(dir));
            var first = editor.Build(_maps, _elements);
            LoadLists(first);
            Find<ListBox>(first, "TriggerActions").SelectedIndex = 0;
            Pump();
            Field(first, "state").Text = "7";
            Pump();

            var rebuilt = editor.Build(_maps, _elements);
            Assert.Equal(0, Find<ListBox>(rebuilt, "TriggerActions").SelectedIndex);
            Assert.Equal("7", Field(rebuilt, "state").Text);
            Click(rebuilt, "TriggerDiscard");
            Assert.Equal("1", Field(rebuilt, "state").Text);
            Assert.Equal("20", Field(rebuilt, "element").Text);
        }
        finally { Directory.Delete(dir, true); }
    }

    private static string NewDirectory()
    {
        string path = Path.Combine(Directory.GetCurrentDirectory(), "event-ui-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(path);
        return path;
    }

    private static MapTriggerDocument CreateDocument(string dir)
    {
        string triggers = Path.Combine(dir, "triggers.json"), gates = Path.Combine(dir, "gates.json");
        File.WriteAllText(triggers, """
            {"triggers":[{"map":1,"element":10,"why":"keep","targets":[
              {"targetMap":2,"element":20,"state":1,"extra":"keep"},
              {"targetMap":2,"element":21,"state":0}]}]}
            """);
        File.WriteAllText(gates, """{"gates":[{"map":2,"element":20,"cells":[10]},{"map":2,"element":21,"cells":[11]}]}""");
        return new MapTriggerDocument(triggers, gates, Path.Combine(dir, "plates.json"));
    }

    private static void LoadLists(Control page)
    {
        Find<MapIdEditor>(page, "TriggerField_map").SetValue("1");
        Find<MapIdEditor>(page, "TriggerField_targetMap").SetValue("2");
        Pump();
        Click(page, "TriggerShow");
    }

    private static T Find<T>(Control page, string name) where T : Control
        => page.GetLogicalDescendants().OfType<T>().Single(x => x.Name == name);
    private static TextBox Field(Control page, string name) => Find<TextBox>(page, "TriggerField_" + name);
    private static void Click(Control page, string name)
    {
        Find<Button>(page, name).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Pump();
    }
    private static void Pump() => Dispatcher.UIThread.RunJobs();
}
