using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using Jondo.Unity.Studio.Controls;
using Jondo.Unity.Studio.Data;
using Jondo.Unity.Studio.Pages;
using Jondo.Unity.Studio.Ui;
using Jondo.Unity.World.Content;
using Jondo.Unity.World.Maps;
using Xunit;

namespace Jondo.Unity.Tests.Studio;

public sealed class PassagesPageTests
{
    [AvaloniaFact]
    public void Map_cell_and_list_selection_do_not_crash_and_enable_passage_actions()
    {
        string directory = Path.Combine(Path.GetTempPath(), "passage-page-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        string path = Path.Combine(directory, "teleports.json");
        using var maps = new MapCatalogue(new[] { new MapPlace { MapId = 101 }, new MapPlace { MapId = 202 } });
        using var elements = new InteractiveCatalogue(new[]
        {
            new MapElement { MapId = 101, ElementId = 11, Cell = 2, GfxId = 1 },
            new MapElement { MapId = 202, ElementId = 22, Cell = 3, GfxId = 2 },
        });
        var root = new PassagesPage(new WorldData(), path, elements, maps).Build();
        var window = new Window { Width = 1800, Height = 1100, Content = root };
        window.Show();
        try
        {
            ChooseMap(root, "PassageSourceMap", "101");
            ChooseMap(root, "PassageTargetMap", "202");
            window.UpdateLayout();
            var tie = Find<Button>(root, "PassageTie");
            var oneWay = Find<Button>(root, "PassageOneWay");
            Assert.False(tie.IsEnabled);
            Assert.False(oneWay.IsEnabled);

            ClickCell(window, Find<CellGrid>(root, "PassageSourceGrid"), 2);
            Assert.NotNull(Find<ListBox>(root, "PassageSourceList").SelectedItem);
            Assert.False(oneWay.IsEnabled);
            ClickCell(window, Find<CellGrid>(root, "PassageTargetGrid"), 4);
            Assert.True(oneWay.IsEnabled);
            Assert.False(tie.IsEnabled);
            Find<ListBox>(root, "PassageTargetList").SelectedIndex = 0;
            Assert.True(oneWay.IsEnabled);
            Assert.True(tie.IsEnabled);

            tie.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.NotNull(Find<ListBox>(root, "PassageSourceList").SelectedItem);
            Assert.NotNull(Find<ListBox>(root, "PassageTargetList").SelectedItem);
            var save = root.GetLogicalDescendants().OfType<Button>().Single(button => Equals(button.Content, Words.T("common.save")));
            save.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            var saved = TeleportContent.Load(path);
            Assert.Equal(4, saved.Rows.Single(pair => pair.Key.Equals(new PassageKey(101, 11))).Value.Value.DestinationCell);
            Assert.Equal(101, saved.Rows.Single(pair => pair.Key.Equals(new PassageKey(202, 22))).Value.Value.DestinationMapId);
        }
        finally
        {
            window.Close();
            Directory.Delete(directory, true);
        }
    }

    [AvaloniaFact]
    public void One_way_passage_to_an_empty_target_cell_can_be_saved()
    {
        string directory = Path.Combine(Path.GetTempPath(), "passage-page-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        string path = Path.Combine(directory, "teleports.json");
        using var maps = new MapCatalogue(new[] { new MapPlace { MapId = 101 }, new MapPlace { MapId = 202 } });
        using var elements = new InteractiveCatalogue(new[] { new MapElement { MapId = 101, ElementId = 11, Cell = 2, GfxId = 1 } });
        var root = new PassagesPage(new WorldData(), path, elements, maps).Build();
        var window = new Window { Width = 1800, Height = 1100, Content = root };
        window.Show();
        try
        {
            ChooseMap(root, "PassageSourceMap", "101");
            ChooseMap(root, "PassageTargetMap", "202");
            window.UpdateLayout();
            ClickCell(window, Find<CellGrid>(root, "PassageSourceGrid"), 5);
            ClickCell(window, Find<CellGrid>(root, "PassageTargetGrid"), 4);
            var oneWay = Find<Button>(root, "PassageOneWay");
            Assert.False(oneWay.IsEnabled);
            Find<ListBox>(root, "PassageSourceList").SelectedIndex = 0;
            Assert.True(oneWay.IsEnabled);
            Assert.False(Find<Button>(root, "PassageTie").IsEnabled);
            oneWay.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            root.GetLogicalDescendants().OfType<Button>().Single(button => Equals(button.Content, Words.T("common.save")))
                .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            var saved = TeleportContent.Load(path).Rows.Single(pair => pair.Key.Equals(new PassageKey(101, 11))).Value.Value;
            Assert.Equal(202, saved.DestinationMapId);
            Assert.Equal(4, saved.DestinationCell);
        }
        finally
        {
            window.Close();
            Directory.Delete(directory, true);
        }
    }

    [Fact]
    public void Retargeting_preserves_the_existing_route_metadata_and_alternatives()
    {
        var old = new Passage
        {
            SourceMapId = 1, ElementId = 2, NpcId = 3, SkillId = 77, InteractiveType = 8,
            Criterion = "Qa=10", InsteadMapId = 11, InsteadCell = 12, InsteadWhen = "Qf=10",
            Refusal = 13, RefusalType = 1, Alternatives = new[] { new Passage { DestinationMapId = 99 } },
            DestinationMapId = 4, DestinationCell = 5, AllowBorderLanding = true,
        };
        var from = new MapElement { MapId = 1, ElementId = 2, Cell = 6, GfxId = 7, MeasuredType = 9 };

        var updated = PassagesPage.Retarget(from, old, 20, 21);

        Assert.Equal(20, updated.DestinationMapId);
        Assert.Equal(21, updated.DestinationCell);
        Assert.Equal(3, updated.NpcId);
        Assert.Equal(77, updated.SkillId);
        Assert.Equal(8, updated.InteractiveType);
        Assert.Equal("Qa=10", updated.Criterion);
        Assert.Equal(11, updated.InsteadMapId);
        Assert.Equal("Qf=10", updated.InsteadWhen);
        Assert.Equal(13, updated.Refusal);
        Assert.Equal(1, updated.RefusalType);
        Assert.Single(updated.Alternatives!);
        Assert.False(updated.AllowBorderLanding);
        Assert.True(PassagesPage.Retarget(from, old, 4, 5).AllowBorderLanding);
    }

    private static T Find<T>(Control root, string name) where T : Control
        => root.GetLogicalDescendants().OfType<T>().Single(control => control.Name == name);

    private static void ChooseMap(Control root, string name, string id)
    {
        var field = Find<MapField>(root, name);
        field.SearchInput.Text = id;
        Dispatcher.UIThread.RunJobs();
        field.GetLogicalDescendants().OfType<ListBox>().Single().SelectedIndex = 0;
        Dispatcher.UIThread.RunJobs();
    }

    private static void ClickCell(Window window, CellGrid grid, int cell)
    {
        int row = cell / MapGeometry.MapWidth;
        int column = cell % MapGeometry.MapWidth;
        double width = 40 * grid.Zoom, height = 20 * grid.Zoom;
        var position = new Point(column * width + (row % 2) * width / 2 + width / 2, row * height / 2 + height / 2);
        var point = grid.TranslatePoint(position, window)!.Value;
        window.MouseDown(point, MouseButton.Left, RawInputModifiers.None);
        window.MouseUp(point, MouseButton.Left, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();
    }
}
