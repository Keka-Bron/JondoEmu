using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using Jondo.Unity.Launcher;
using Jondo.Unity.Studio.Data;
using Jondo.Unity.Studio.Pages;
using Jondo.Unity.Studio.Ui;
using Jondo.Unity.World.Content;
using Microsoft.Data.Sqlite;
using Xunit;

namespace Jondo.Unity.Tests.Studio;

public sealed class MonsterGroupsPageTests
{
    [AvaloniaFact]
    public void Selecting_and_editing_groups_keeps_selection_without_replacing_its_source_during_selection()
    {
        Assert.True(File.Exists(Paths.WorldDb), $"Missing test data: {Paths.WorldDb}");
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
        var picker = root.GetLogicalDescendants().OfType<AutoCompleteBox>().Single(box => box.Name == "MonsterMemberPicker");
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

    [AvaloniaFact]
    public void Monster_search_lists_all_maps_and_opens_results_without_losing_the_search()
    {
        Assert.True(File.Exists(Paths.WorldDb), $"Missing test data: {Paths.WorldDb}");
        using var connection = new SqliteConnection(Paths.WorldConnectionString + ";Mode=ReadOnly");
        connection.Open();
        using var query = connection.CreateCommand();
        query.CommandText = """
            SELECT json_extract(member.value, '$.id')
            FROM MapMobs, json_each(MembersJson) member
            GROUP BY json_extract(member.value, '$.id')
            HAVING COUNT(DISTINCT MapId) > 1
            LIMIT 1
            """;
        int monsterId = Convert.ToInt32(query.ExecuteScalar());
        var page = new MonsterGroupsPage(new WorldData());
        var root = page.Build();
        var search = root.GetLogicalDescendants().OfType<AutoCompleteBox>().Single(box => box.Name == "MonsterGroupSearch");
        Assert.True(search.ItemFilter!("  " + monsterId + "  ", search.ItemsSource!.Cast<MonsterSummary>()
            .Single(monster => monster.Id == monsterId)));
        var monster = search.ItemsSource!.Cast<MonsterSummary>().Single(monster => monster.Id == monsterId);
        search.SelectedItem = monster;
        Dispatcher.UIThread.RunJobs();

        var groups = root.GetLogicalDescendants().OfType<ListBox>().Single(list => list.Name == "MonsterGroups");
        var field = root.GetLogicalDescendants().OfType<MapField>().Single();
        var rows = groups.ItemsSource!.Cast<MonsterGroupsPage.Row>().ToList();
        Assert.True(rows.Select(row => row.Key.MapId).Distinct().Count() > 1);
        Assert.All(rows, row => Assert.Contains(row.Members, member => member.MonsterId == monsterId));
        using var catalogue = new MonsterCatalogue();
        Assert.All(catalogue.GroupsContaining(monsterId), group =>
        {
            var row = Assert.Single(rows, row => row.Key.Equals(new MobGroupKey(group.MapId, group.GroupId)));
            Assert.Equal(group.Members.Select(member => (member.Monster, member.Grade)),
                row.Members.Select(member => (member.MonsterId, member.Grade)));
        });

        var source = groups.ItemsSource;
        foreach (var row in rows.Where(row => !row.Removed).GroupBy(row => row.Key.MapId).Take(2).Select(map => map.First()))
        {
            groups.SelectedItem = row;
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(row.Key.MapId, field.Current);
            Assert.Same(source, groups.ItemsSource);
            Assert.Same(row, groups.SelectedItem);
            var line = page.GroupRow(row);
            Assert.Contains(line.GetLogicalDescendants().OfType<TextBlock>(),
                text => text.Text?.Contains(row.Key.MapId.ToString()) == true);
        }

        var removedKey = ((MonsterGroupsPage.Row)groups.SelectedItem!).Key;
        root.GetLogicalDescendants().OfType<Button>().Single(button => Equals(button.Content, Words.T("mob.takeAway")))
            .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        var currentRows = groups.ItemsSource!.Cast<MonsterGroupsPage.Row>().ToList();
        groups.SelectedItem = currentRows.First(row => !row.Removed && row.Key.MapId != removedKey.MapId);
        var members = root.GetLogicalDescendants().OfType<ListBox>().Single(list => list.Name == "MonsterMembers");
        Assert.True(members.ItemCount > 0);
        groups.SelectedItem = currentRows.Single(row => row.Key.Equals(removedKey));
        Assert.Equal(removedKey.MapId, field.Current);
        Assert.Equal(0, members.ItemCount);

        field.SearchInput.Text = removedKey.MapId.ToString();
        Dispatcher.UIThread.RunJobs();
        Assert.Same(monster, search.SelectedItem);
        Assert.NotEmpty(groups.ItemsSource!.Cast<MonsterGroupsPage.Row>());
        Assert.All(groups.ItemsSource!.Cast<MonsterGroupsPage.Row>(), row => Assert.Equal(removedKey.MapId, row.Key.MapId));
        field.SearchInput.Text = "no-such-map";
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(0, groups.ItemCount);
        field.SearchInput.Text = "";
        Dispatcher.UIThread.RunJobs();
        Assert.True(groups.ItemsSource!.Cast<MonsterGroupsPage.Row>().Select(row => row.Key.MapId).Distinct().Count() > 1);

        var maps = field.GetLogicalDescendants().OfType<ListBox>().Single();
        var place = new MapPlace { MapId = removedKey.MapId };
        maps.ItemsSource = new[] { place };
        maps.SelectedItem = place;
        Dispatcher.UIThread.RunJobs();
        Assert.Same(monster, search.SelectedItem);
        Assert.All(groups.ItemsSource!.Cast<MonsterGroupsPage.Row>(), row => Assert.Equal(place.MapId, row.Key.MapId));
        Picker.Clear(search);
        Dispatcher.UIThread.RunJobs();
        Assert.Null(search.SelectedItem);
        Assert.All(groups.ItemsSource!.Cast<MonsterGroupsPage.Row>(), row => Assert.Equal(field.Current, row.Key.MapId));
        field.SearchInput.Text = "";
        Dispatcher.UIThread.RunJobs();

        var authored = MobGroupContent.Load(Paths.ContentFile(MobGroupContent.AuthoredFile)).Rows.First().Value.Value;
        search.SelectedItem = search.ItemsSource!.Cast<MonsterSummary>()
            .Single(monster => monster.Id == authored.Members[0].MonsterId);
        Dispatcher.UIThread.RunJobs();
        var authoredRow = Assert.Single(groups.ItemsSource!.Cast<MonsterGroupsPage.Row>(),
            row => row.Key.Equals(authored.Key));
        Assert.True(authoredRow.Authored);
        Assert.Equal(authored.Criterion, authoredRow.Criterion);
    }

    [AvaloniaFact]
    public void Group_tooltip_includes_map_composition_and_authored_conditions()
    {
        var row = new MonsterGroupsPage.Row(new MobGroupKey(123456, -2000001), 327,
            new[] { new MobMemberSpec { MonsterId = 3683, Grade = 2 } }, true, false,
            "Qa=1497&Qo<8420", new[] { 6602 }, "Quest encounter");
        var tip = new MonsterGroupsPage(new WorldData()).GroupTooltip(row);
        var text = string.Join("\n", tip.GetLogicalDescendants().OfType<TextBlock>().Select(block => block.Text));
        Assert.Contains("123456", text);
        Assert.Contains("-2000001", text);
        Assert.Contains("327", text);
        Assert.Contains("3683", text);
        Assert.Contains(Words.T("mob.grade", 3), text);
        Assert.Contains(row.Criterion, text);
        Assert.Contains("6602", text);
        Assert.Contains(row.Why, text);
        Assert.Contains(Words.T("criterion.code.Qa"), text);
    }

    [AvaloniaFact]
    public async Task The_advanced_criterion_editor_forks_a_group_and_keeps_the_criterion_when_members_change()
    {
        Assert.True(File.Exists(Paths.WorldDb), $"Missing test data: {Paths.WorldDb}");
        using var connection = new SqliteConnection(Paths.WorldConnectionString + ";Mode=ReadOnly");
        connection.Open();
        using var query = connection.CreateCommand();
        query.CommandText = "SELECT MapId FROM MapMobs GROUP BY MapId HAVING COUNT(*) > 1 LIMIT 1";
        long map = Convert.ToInt64(query.ExecuteScalar());
        var root = new MonsterGroupsPage(new WorldData()).Build();
        var field = root.GetLogicalDescendants().OfType<MapField>().Single();
        var maps = field.GetLogicalDescendants().OfType<ListBox>().Single();
        var place = new MapPlace { MapId = map };
        maps.ItemsSource = new[] { place };
        maps.SelectedItem = place;
        var groups = root.GetLogicalDescendants().OfType<ListBox>().Single(list => list.Name == "MonsterGroups");
        var original = groups.ItemsSource!.Cast<MonsterGroupsPage.Row>().First(row => !row.Authored && !row.Removed);
        groups.SelectedItem = original;
        var button = root.GetLogicalDescendants().OfType<Button>().Single(control => control.Name == "MonsterGroupCriterion");
        Assert.True(button.IsEnabled);
        var owner = new Window { Content = root, Width = 1280, Height = 900 };
        owner.Show();
        try
        {
            Dispatcher.UIThread.RunJobs();
            var search = root.GetLogicalDescendants().OfType<AutoCompleteBox>().Single(control => control.Name == "MonsterGroupSearch");
            Assert.Same(field.Parent, search.Parent);
            Assert.Equal(field.Bounds.Bottom + 6, search.Bounds.Top, precision: 2);
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            var cancelled = Assert.IsType<CriterionEditor>(Assert.Single(owner.OwnedWindows));
            cancelled.Close();
            await Dispatcher.UIThread.InvokeAsync(() => { });
            Assert.Same(original, groups.SelectedItem);

            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            var editor = Assert.IsType<CriterionEditor>(Assert.Single(owner.OwnedWindows));
            editor.GetLogicalDescendants().OfType<TextBox>().Single(control => control.Name == "CriterionRaw")
                .Text = "Qa=1497&Qo<8420";
            Assert.Contains(editor.GetLogicalDescendants().OfType<TextBlock>(),
                text => text.Name == "CriterionConditionDescription" && text.Text!.Contains("1497"));
            editor.GetLogicalDescendants().OfType<Button>().Single(control => control.Name == "CriterionAccept")
                .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await Dispatcher.UIThread.InvokeAsync(() => { });

            var changed = Assert.IsType<MonsterGroupsPage.Row>(groups.SelectedItem);
            Assert.True(changed.Authored);
            Assert.NotEqual(original.Key, changed.Key);
            Assert.Equal(original.Key.MapId, changed.Key.MapId);
            Assert.Equal("Qa=1497&Qo<8420", changed.Criterion);
            Assert.DoesNotContain(groups.ItemsSource!.Cast<MonsterGroupsPage.Row>(), row => row.Key.Equals(original.Key));
            var picker = root.GetLogicalDescendants().OfType<AutoCompleteBox>().Single(control => control.Name == "MonsterMemberPicker");
            picker.SelectedItem = picker.ItemsSource!.Cast<MonsterSummary>().First();
            Assert.Equal(changed.Criterion, Assert.IsType<MonsterGroupsPage.Row>(groups.SelectedItem).Criterion);
        }
        finally
        {
            foreach (var window in owner.OwnedWindows.ToArray()) window.Close();
            owner.Close();
        }
    }
}
