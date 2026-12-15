using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using Jondo.Unity.Launcher;
using Jondo.Unity.Studio.Data;
using Jondo.Unity.Studio.Pages;
using Jondo.Unity.Studio.Ui;
using Microsoft.Data.Sqlite;
using Xunit;

namespace Jondo.Unity.Tests.Studio;

public sealed class MonsterGroupsPageTests
{
    [AvaloniaFact]
    public void Selecting_and_editing_groups_keeps_selection_without_replacing_its_source_during_selection()
    {
        if (!File.Exists(Paths.WorldDb)) return;
        using var connection = new SqliteConnection(Paths.WorldConnectionString + ";Mode=ReadOnly");
        connection.Open();
        using var query = connection.CreateCommand();
        query.CommandText = "SELECT MapId FROM MapMobs GROUP BY MapId HAVING COUNT(*) > 1 LIMIT 1";
        long map = Convert.ToInt64(query.ExecuteScalar());
        Assert.True(map > 0);
        var root = new MonsterGroupsPage(new WorldData()).Build();
        var field = root.GetLogicalDescendants().OfType<MapField>().Single();
        var maps = field.GetLogicalDescendants().OfType<ListBox>().Single();
        var place = new MapPlace { MapId = map };
        maps.ItemsSource = new[] { place };
        maps.SelectedItem = place;
        Dispatcher.UIThread.RunJobs();

        var groups = root.GetLogicalDescendants().OfType<ListBox>().Single(list => list.Name == "MonsterGroups");
        var members = root.GetLogicalDescendants().OfType<ListBox>().Single(list => list.Name == "MonsterMembers");
        int groupCount = groups.ItemCount;
        var source = groups.ItemsSource;
        foreach (int index in new[] { 0, 1, 0 })
        {
            groups.SelectedIndex = index;
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(index, groups.SelectedIndex);
            Assert.Same(source, groups.ItemsSource);
            Assert.True(members.ItemCount > 0);
        }

        int count = members.ItemCount;
        var picker = root.GetLogicalDescendants().OfType<AutoCompleteBox>().Single();
        picker.SelectedItem = picker.ItemsSource!.Cast<MonsterSummary>().First();
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(groupCount, groups.ItemCount);
        Assert.NotNull(groups.SelectedItem);
        Assert.Equal(count + 1, members.ItemCount);
        members.SelectedIndex = members.ItemCount - 1;
        root.GetLogicalDescendants().OfType<Button>().Single(button => Equals(button.Content, Words.T("mob.removeFrom")))
            .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Dispatcher.UIThread.RunJobs();
        Assert.NotNull(groups.SelectedItem);
        Assert.Equal(count, members.ItemCount);
    }
}
