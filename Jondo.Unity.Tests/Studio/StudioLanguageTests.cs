using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using Jondo.Unity.Launcher;
using Jondo.Unity.Studio.Data;
using Jondo.Unity.Studio.Pages;
using Jondo.Unity.Studio.Ui;
using Jondo.Unity.World.Client;
using Microsoft.Data.Sqlite;
using Xunit;

namespace Jondo.Unity.Tests.Studio;

public sealed class StudioLanguageTests
{
    [AvaloniaFact]
    public void Dialogue_editor_rejects_an_existing_empty_file()
    {
        string path = Path.Combine(Environment.CurrentDirectory, $"dialogues-empty-{Guid.NewGuid():N}.json");
        try
        {
            File.WriteAllBytes(path, Array.Empty<byte>());
            var page = new NpcDialoguesPage(new WorldData(), path).Build();

            Assert.Contains(page.GetLogicalDescendants().OfType<TextBlock>(),
                text => (text.Text ?? "").Contains(Words.T("dlg.unreadable", "").Trim(), StringComparison.Ordinal));
            Assert.DoesNotContain(page.GetLogicalDescendants().OfType<Button>(),
                button => Equals(button.Content, Words.T("dlg.save")));
            Assert.Empty(File.ReadAllBytes(path));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [AvaloniaFact]
    public void Dialogue_catalogue_follows_language_without_discarding_unsaved_changes()
    {
        if (!File.Exists(Paths.WorldDb)) return;

        using var catalogue = new NpcCatalogue();
        var npc = catalogue.WithDialogue().First(n => n.Messages > 0 && n.Replies > 0);
        using var connection = new SqliteConnection(Paths.WorldConnectionString + ";Mode=ReadOnly");
        connection.Open();
        using var query = connection.CreateCommand();
        query.CommandText = "SELECT NameId FROM NpcTemplates WHERE Id = $id";
        query.Parameters.AddWithValue("$id", npc.Id);
        int nameId = Convert.ToInt32(query.ExecuteScalar());

        string spanish = Path.GetTempFileName();
        string french = Path.GetTempFileName();
        string english = Path.Combine(Path.GetTempPath(), $"jondo-i18n-{Guid.NewGuid():N}.bin");
        string dialogues = Path.Combine(Environment.CurrentDirectory, $"dialogues-i18n-{Guid.NewGuid():N}.json");
        try
        {
            File.WriteAllText(dialogues, "{\"dialogues\":[]}");
            WriteText(spanish, nameId, "Nombre de prueba");
            WriteText(french, nameId, "Nom de test");
            var world = new WorldData(language => language switch
            {
                GameLanguage.French => french,
                GameLanguage.English => english,
                _ => spanish,
            });
            world.UseLanguage(GameLanguage.Spanish);
            var page = new NpcDialoguesPage(world, dialogues);
            var first = page.Build();
            var list = NpcList(first);
            var row = ((IEnumerable<NpcDialoguesPage.DialogueTarget>)list.ItemsSource!)
                .Single(n => n.Npc.Id == npc.Id && n.Key.IsForEveryMap);
            Assert.Equal("Nombre de prueba", row.Npc.Name);

            list.SelectedItem = row;
            var source = catalogue.Source(npc.Id)!;
            var messageSearch = first.GetLogicalDescendants().OfType<AutoCompleteBox>()
                .Single(box => box.Watermark == Words.T("dlg.everyLine"));
            messageSearch.Text = source.Messages[0].Id.ToString();
            first.GetLogicalDescendants().OfType<Button>()
                .Single(b => Equals(b.Content, Words.T("dlg.setDefault")))
                .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.True(SaveButton(first).IsEnabled);
            Assert.Equal(row, list.SelectedItem);
            var tree = DialogueTreeList(first);
            var replySearch = first.GetLogicalDescendants().OfType<AutoCompleteBox>()
                .Single(box => box.Watermark == Words.T("dlg.everyReply"));
            replySearch.Text = source.Replies[0].Id.ToString();
            first.GetLogicalDescendants().OfType<Button>()
                .Single(button => Equals(button.Content, Words.T("dlg.addLine")))
                .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.Equal(row, list.SelectedItem);
            Assert.Contains((IEnumerable<DialogueNode>)tree.ItemsSource!,
                node => node.Kind == DialogueNodeKind.Reply && node.Choice!.Reply == source.Replies[0].Id);

            world.UseLanguage(GameLanguage.French);
            var translated = page.Build();
            var translatedRow = ((IEnumerable<NpcDialoguesPage.DialogueTarget>)NpcList(translated).ItemsSource!)
                .Single(n => n.Npc.Id == npc.Id && n.Key.IsForEveryMap);
            Assert.Equal("Nom de test", translatedRow.Npc.Name);
            Assert.True(SaveButton(translated).IsEnabled);
            NpcList(translated).SelectedItem = translatedRow;
            Assert.Contains((IEnumerable<DialogueNode>)DialogueTreeList(translated).ItemsSource!,
                node => node.Kind == DialogueNodeKind.Reply && node.Choice!.Reply == source.Replies[0].Id);

            world.UseLanguage(GameLanguage.Spanish);
            var restored = page.Build();
            Assert.Equal("Nombre de prueba", ((IEnumerable<NpcDialoguesPage.DialogueTarget>)NpcList(restored).ItemsSource!)
                .Single(n => n.Npc.Id == npc.Id && n.Key.IsForEveryMap).Npc.Name);
            Assert.True(SaveButton(restored).IsEnabled);

            world.UseLanguage(GameLanguage.English);
            Assert.Null(world.Text);
            page.Build();
            WriteText(english, nameId, "Test name");
            world.UseLanguage(GameLanguage.English);
            var retried = page.Build();
            Assert.Equal("Test name", ((IEnumerable<NpcDialoguesPage.DialogueTarget>)NpcList(retried).ItemsSource!)
                .Single(n => n.Npc.Id == npc.Id && n.Key.IsForEveryMap).Npc.Name);
            Assert.True(SaveButton(retried).IsEnabled);

            page.OpenAt(npc.Id, 12345);
            var linked = page.Build();
            var selected = Assert.IsType<NpcDialoguesPage.DialogueTarget>(NpcList(linked).SelectedItem);
            Assert.Equal(npc.Id, selected.Npc.Id);
            Assert.Equal(12345L, selected.Key.MapId);
            Assert.True(SaveButton(linked).IsEnabled);

            page.OpenAt(int.MaxValue, 12346);
            var unknown = page.Build();
            var unknownTarget = Assert.IsType<NpcDialoguesPage.DialogueTarget>(NpcList(unknown).SelectedItem);
            Assert.Equal(int.MaxValue, unknownTarget.Npc.Id);
            Assert.Equal(12346L, unknownTarget.Key.MapId);
            Assert.True(SaveButton(unknown).IsEnabled);

            world.UseLanguage(GameLanguage.Spanish);
            page.OpenAt(int.MaxValue, 12346);
            var unknownAfterLanguageChange = page.Build();
            Assert.Equal(unknownTarget.Key,
                Assert.IsType<NpcDialoguesPage.DialogueTarget>(NpcList(unknownAfterLanguageChange).SelectedItem).Key);
            Assert.True(SaveButton(unknownAfterLanguageChange).IsEnabled);

            var silent = catalogue.All().FirstOrDefault(n => n.Messages == 0 && n.Replies == 0);
            if (silent != null)
            {
                page.OpenAt(silent.Id, 12347);
                var silentPage = page.Build();
                var silentTarget = Assert.IsType<NpcDialoguesPage.DialogueTarget>(NpcList(silentPage).SelectedItem);
                Assert.Equal(silent.Id, silentTarget.Npc.Id);
                Assert.Equal(12347L, silentTarget.Key.MapId);
            }

            page.OpenAt(npc.Id, 0);
            var reopened = page.Build();
            Assert.Contains((IEnumerable<DialogueNode>)DialogueTreeList(reopened).ItemsSource!,
                node => node.Kind == DialogueNodeKind.Reply && node.Choice!.Reply == source.Replies[0].Id);
            Assert.True(SaveButton(reopened).IsEnabled);
        }
        finally
        {
            File.Delete(spanish);
            File.Delete(french);
            File.Delete(english);
            File.Delete(dialogues);
        }
    }

    [AvaloniaFact]
    public void Spell_search_uses_the_new_language_after_the_page_was_opened()
    {
        if (!File.Exists(Paths.WorldDb)) return;

        using var connection = new SqliteConnection(Paths.WorldConnectionString + ";Mode=ReadOnly");
        connection.Open();
        using var query = connection.CreateCommand();
        query.CommandText = "SELECT NameId FROM Spells WHERE NameId > 0 LIMIT 1";
        int nameId = Convert.ToInt32(query.ExecuteScalar());

        string spanish = Path.GetTempFileName();
        string french = Path.GetTempFileName();
        try
        {
            WriteText(spanish, nameId, "Nombre de prueba");
            WriteText(french, nameId, "Nom de test");
            var world = new WorldData(language => language == GameLanguage.French ? french : spanish);
            world.UseLanguage(GameLanguage.Spanish);
            var page = new SpellsPage(world);
            AssertSpellSearch(page.Build(), "Nombre de prueba");

            world.UseLanguage(GameLanguage.French);
            AssertSpellSearch(page.Build(), "Nom de test");
        }
        finally
        {
            File.Delete(spanish);
            File.Delete(french);
        }
    }

    private static void AssertSpellSearch(Control page, string name)
    {
        var search = page.GetLogicalDescendants().OfType<TextBox>()
            .Single(box => box.Width == 190 && box.Watermark == Words.T("common.search"));
        search.Text = name;
        Dispatcher.UIThread.RunJobs();
        Assert.Contains(page.GetLogicalDescendants().OfType<ListBox>(),
            list => list.Items.Cast<object>().Any(item => item.ToString()!.Contains(name, StringComparison.Ordinal)));
    }

    private static ListBox NpcList(Control page)
        => page.GetLogicalDescendants().OfType<ListBox>()
            .Single(list => list.ItemsSource is IEnumerable<NpcDialoguesPage.DialogueTarget>);

    private static ListBox DialogueTreeList(Control page)
        => page.GetLogicalDescendants().OfType<ListBox>().Single(list => list.Name == "DialogueTree");

    private static Button SaveButton(Control page)
        => page.GetLogicalDescendants().OfType<Button>()
            .Single(button => Equals(button.Content, Words.T("dlg.save")));

    private static void WriteText(string path, int key, string text)
    {
        using var writer = new BinaryWriter(File.Create(path));
        writer.Write((byte)2);
        writer.Write((byte)'e');
        writer.Write((byte)'s');
        writer.Write(1);
        writer.Write(key);
        writer.Write(15);
        writer.Write(text);
    }
}
