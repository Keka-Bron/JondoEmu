using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using Jondo.Unity.Studio.Data;
using Jondo.Unity.Studio.Pages;
using Jondo.Unity.Studio.Ui;
using Jondo.Unity.World.Client;
using Xunit;

namespace Jondo.Unity.Tests.Studio;

public sealed class MapEventsLanguageTests
{
    [AvaloniaFact]
    public void Plate_searches_add_elements_set_a_lever_and_block_map_changes_with_a_draft()
    {
        string dir = Path.Combine(Directory.GetCurrentDirectory(), "plate-search-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            string plates = Path.Combine(dir, "plates.json"), triggers = Path.Combine(dir, "triggers.json"), gates = Path.Combine(dir, "gates.json");
            File.WriteAllText(plates, """{"gates":[{"map":1,"elements":[10],"plates":[2],"why":"keep"}]}""");
            var doc = new MapGateDocument(plates, triggers, gates);
            using var elements = new InteractiveCatalogue(new[]
            {
                new MapElement { MapId = 1, ElementId = 11, Cell = 100, GfxId = 300 },
                new MapElement { MapId = 1, ElementId = 12, Cell = 101, GfxId = 301 },
            });
            var page = new MapEventsPage(new WorldData(), doc,
                new CrossMapEventsPage(new MapTriggerDocument(triggers, gates, plates)),
                _ => new MapCatalogue(new[] { new MapPlace { MapId = 1, Area = "Library" }, new MapPlace { MapId = 2 } }), elements);
            var tabs = (TabControl)page.Build();
            var root = (Control)tabs.Items.Cast<TabItem>().First().Content!;
            var map = root.GetLogicalDescendants().OfType<MapIdEditor>().Single();
            map.SetValue("1");
            var search = root.GetLogicalDescendants().OfType<ElementField>().Single();
            var input = search.GetLogicalDescendants().OfType<TextBox>().Single();
            var found = search.GetLogicalDescendants().OfType<ListBox>().Single();
            input.Text = "300";
            Pump();
            Assert.Single(found.Items);
            found.SelectedIndex = 0;
            Click("gate.addElement");
            Assert.Equal("10, 11", Field(root, "PlateField_elements").Text);
            input.Text = "301";
            Pump();
            found.SelectedIndex = 0;
            Click("gate.setLever");
            Assert.Equal("12", Field(root, "PlateField_lever").Text);
            map.SetValue("2");
            Assert.Equal("1", map.Value);
            Assert.Equal("12", Field(root, "PlateField_lever").Text);
            Click("gate.apply");
            Assert.Equal(12, MapGateDocument.Long(doc.On(1).Single().Gate["lever"]));
            Assert.Equal("keep", doc.On(1).Single().Gate["why"]!.GetValue<string>());
            map.SetValue("2");
            Assert.Equal("2", map.Value);
            Assert.Empty(found.Items);

            void Click(string key)
            {
                root.GetLogicalDescendants().OfType<Button>().Single(button => Equals(button.Content, Words.T(key)))
                    .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Pump();
            }
        }
        finally { Directory.Delete(dir, true); }
    }

    [AvaloniaFact]
    public void Language_refresh_rebuilds_map_catalogue_and_keeps_both_drafts()
    {
        string dir = Path.Combine(Directory.GetCurrentDirectory(), "event-language-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            string spanish = Path.Combine(dir, "es.bin"), french = Path.Combine(dir, "fr.bin");
            WriteText(spanish, "Nombre");
            WriteText(french, "Nom");
            var world = new WorldData(language => language == GameLanguage.French ? french : spanish);
            world.UseLanguage(GameLanguage.Spanish);
            string plates = Path.Combine(dir, "plates.json"), triggers = Path.Combine(dir, "triggers.json"), gates = Path.Combine(dir, "gates.json");
            File.WriteAllText(plates, """{"gates":[{"map":1,"elements":[10],"plates":[2],"why":"keep"}]}""");
            var gateDoc = new MapGateDocument(plates, triggers, gates);
            var cross = new CrossMapEventsPage(new MapTriggerDocument(triggers, gates, plates));
            var seen = new List<ClientText?>();
            var page = new MapEventsPage(world, gateDoc, cross, text =>
            {
                seen.Add(text);
                return new MapCatalogue(text);
            });

            var first = (TabControl)page.Build();
            var firstTabs = first.Items.Cast<TabItem>().ToArray();
            var plateView = (Control)firstTabs[0].Content!;
            var crossView = (Control)firstTabs[1].Content!;
            var mapField = plateView.GetLogicalDescendants().OfType<MapField>().Single();
            var mapList = mapField.GetLogicalDescendants().OfType<ListBox>().Single();
            var place = new MapPlace { MapId = 1 };
            mapList.ItemsSource = new[] { place };
            mapList.SelectedItem = place;
            Pump();
            Field(plateView, "PlateField_plates").Text = "3";
            crossView.GetLogicalDescendants().OfType<MapIdEditor>().Single(box => box.Name == "TriggerField_map").SetValue("1");
            Field(crossView, "TriggerField_lever").Text = "44";
            Field(crossView, "TriggerField_state").Text = "1";
            Pump();

            Assert.NotNull(seen.Single());
            world.UseLanguage(GameLanguage.French);
            var rebuilt = (TabControl)page.Build();
            Pump();
            Assert.Equal(2, seen.Count);
            Assert.NotNull(seen[1]);
            Assert.NotSame(seen[0], seen[1]);
            var tabs = rebuilt.Items.Cast<TabItem>().ToArray();
            Assert.Equal("3", Field((Control)tabs[0].Content!, "PlateField_plates").Text);
            Assert.Equal("44", Field((Control)tabs[1].Content!, "TriggerField_lever").Text);
            Assert.Equal("1", Field((Control)tabs[1].Content!, "TriggerField_state").Text);
            Assert.Equal("keep", gateDoc.On(1).Single().Gate["why"]!.GetValue<string>());
            page.Build();
            Assert.Equal(2, seen.Count);
        }
        finally { Directory.Delete(dir, true); }
    }

    private static TextBox Field(Control page, string name)
        => page.GetLogicalDescendants().OfType<TextBox>().Single(box => box.Name == name);
    private static void Pump() => Dispatcher.UIThread.RunJobs();
    private static void WriteText(string path, string text)
    {
        using var writer = new BinaryWriter(File.Create(path));
        writer.Write((byte)2);
        writer.Write((byte)'e');
        writer.Write((byte)'s');
        writer.Write(1);
        writer.Write(12345);
        writer.Write(15);
        writer.Write(text);
    }
}
