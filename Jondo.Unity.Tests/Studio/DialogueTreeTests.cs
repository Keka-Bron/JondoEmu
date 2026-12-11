using System.Text;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Jondo.Unity.Launcher;
using Jondo.Unity.Studio.Data;
using Jondo.Unity.Studio.Pages;
using Jondo.Unity.Studio.Ui;
using Jondo.Unity.World.Content;
using Xunit;

namespace Jondo.Unity.Tests.Studio;

public sealed class DialogueTreeTests
{
    [Fact]
    public void Tree_marks_cycles_and_shared_messages_without_expanding_them_twice()
    {
        var draft = new DialogueDraft { NpcId = 1, Opening = 1 };
        draft.Lines[1] = new List<DraftChoice> { new() { Reply = 11, Next = 2 }, new() { Reply = 12, Next = 2 } };
        draft.Lines[2] = new List<DraftChoice> { new() { Reply = 13, Next = 1 } };
        draft.Lines[3] = new List<DraftChoice>();
        draft.AddOpening(new DialogueOpening { Message = 2, ByBreed = new Dictionary<int, long> { [4] = 4 } });

        var rows = DialogueTree.Build(draft);

        Assert.Contains(rows, row => row.Message == 1 && row.Recursive);
        Assert.Contains(rows, row => row.Message == 2 && row.Repeated);
        Assert.Contains(rows, row => row.Kind == DialogueNodeKind.Opening && row.Repeated);
        Assert.Contains(rows, row => row.Kind == DialogueNodeKind.Breed && row.Breed == 4 && row.Message == 4);
        Assert.Contains(rows, row => row.Kind == DialogueNodeKind.Orphan && row.Message == 3);
        Assert.Single(rows, row => row.Kind == DialogueNodeKind.Reply && row.Choice!.Reply == 13);
    }

    [Fact]
    public void Opening_edits_and_removal_preserve_other_metadata_when_saved()
    {
        const string json = """
        {"dialogues":[{"npc":7,"opening":10,"openings":[
          {"message":10,"quest":4,"criterion":"Qa=4","extra":"first"},
          {"message":11,"quest":6,"byBreed":{"2":12},"extra":"keep"}],
          "lines":[{"message":10,"choices":[]},{"message":11,"choices":[]}]}]}
        """;
        string path = Path.Combine(Environment.CurrentDirectory, $"dialogue-tree-{Guid.NewGuid():N}.json");
        try
        {
            File.WriteAllText(path, json);
            var original = NpcDialogueContent.LoadStrict(Encoding.UTF8.GetBytes(json), path).Rows.Single().Value.Value;
            var draft = DialogueDraft.From(original);
            draft.RemoveOpening(0);
            var opening = draft.Openings[0];
            draft.SetOpening(0, OpeningParameters.Apply(opening, field =>
                field.Name == nameof(DialogueOpening.Quest) ? "9" : OpeningParameters.Format(field, opening)));
            draft.AddOpening(new DialogueOpening { Message = 10, Cells = new[] { 5 } });
            NpcDialogueContent.Save(path, new[] { draft.Freeze() });

            var reloaded = NpcDialogueContent.LoadStrict(File.ReadAllBytes(path), path).Rows.Single().Value.Value;
            Assert.Equal(2, reloaded.Openings.Count);
            Assert.Equal(9, reloaded.Openings[0].Quest);
            Assert.Equal(12, reloaded.Openings[0].ByBreed[2]);
            Assert.Equal("keep", reloaded.Openings[0].ExtensionFields["extra"].GetString());
            Assert.Equal(new[] { 5 }, reloaded.Openings[1].Cells);
        }
        finally { File.Delete(path); }
    }

    [AvaloniaFact]
    public void Removing_a_message_link_keeps_other_links_and_the_message_definition()
    {
        if (!File.Exists(Paths.WorldDb)) return;
        const string json = """
        {"dialogues":[{"npc":1088,"opening":18562,"lines":[
          {"message":18562,"choices":[{"reply":11,"next":2},{"reply":12,"next":2}]},
          {"message":2,"choices":[{"reply":13}]},{"message":6169,"choices":[]}]},
          {"npc":1088,"map":999,"opening":5,"lines":[{"message":5,"choices":[]}]}]}
        """;
        string path = Path.Combine(Environment.CurrentDirectory, $"dialogue-link-{Guid.NewGuid():N}.json");
        try
        {
            File.WriteAllText(path, json);
            var page = new NpcDialoguesPage(new WorldData(), path);
            page.OpenAt(1088, 0);
            var view = page.Build();
            var window = new Window { Width = 1400, Height = 900, Content = view };
            window.Show();
            Dispatcher.UIThread.RunJobs();
            var npcList = view.GetLogicalDescendants().OfType<ListBox>()
                .Single(box => box.ItemsSource is IEnumerable<NpcDialoguesPage.DialogueTarget>);
            var tree = view.GetLogicalDescendants().OfType<ListBox>().Single(box => box.Name == "DialogueTree");
            var actions = view.GetLogicalDescendants().OfType<Button>()
                .Single(button => Equals(button.Content, Words.T("dlg.manageOpenings")));
            var npcPosition = npcList.TranslatePoint(new Point(), view)!.Value;
            var treePosition = tree.TranslatePoint(new Point(), view)!.Value;
            var actionsPosition = actions.TranslatePoint(new Point(), view)!.Value;
            Assert.True(npcList.Bounds.Width > 0 && npcList.Bounds.Height > 0);
            Assert.True(tree.Bounds.Width > 0 && tree.Bounds.Height > 0);
            Assert.True(npcPosition.X + npcList.Bounds.Width <= treePosition.X);
            Assert.True(treePosition.Y + tree.Bounds.Height <= actionsPosition.Y);

            var search = view.GetLogicalDescendants().OfType<TextBox>()
                .Single(box => box.Watermark == Words.T("common.search"));
            search.Text = "1088";
            var targets = (IEnumerable<NpcDialoguesPage.DialogueTarget>)npcList.ItemsSource!;
            var perMap = targets.Single(target => target.Key.MapId == 999);
            var anyMap = targets.Single(target => target.Key.MapId == 0 && target.Npc.Id == 1088);
            npcList.SelectedItem = perMap;
            Assert.Contains((IEnumerable<DialogueNode>)tree.ItemsSource!, node => node.Message == 5);
            npcList.SelectedItem = anyMap;
            Dispatcher.UIThread.RunJobs();
            using var catalogue = new NpcCatalogue();
            string messageText = catalogue.LineText(18562);
            Assert.NotEmpty(messageText);
            Assert.Contains(view.GetVisualDescendants().OfType<TextBlock>(),
                text => (text.Text ?? "").Contains(messageText, StringComparison.Ordinal));
            Assert.Contains(tree.GetVisualDescendants().OfType<TextBlock>(),
                text => (text.Text ?? "").Contains($"18562  ·  {Words.T("dlg.messageType")}  ·", StringComparison.Ordinal));
            Assert.Contains(tree.GetVisualDescendants().OfType<TextBlock>(),
                text => (text.Text ?? "").Contains($"11  ·  {Words.T("dlg.replyType")}  ·", StringComparison.Ordinal));
            var rows = (IEnumerable<DialogueNode>)tree.ItemsSource!;
            var suggestions = view.GetLogicalDescendants().OfType<ListBox>().Single(box => box.Name == "DialogueSuggestions");
            var source = catalogue.Source(1088)!;
            Assert.Equal(source.Replies.Select(reply => reply.Id),
                ((IEnumerable<NpcDialoguesPage.DialogueSuggestion>)suggestions.ItemsSource!).Select(reply => reply.Entry.Id));
            suggestions.SelectedIndex = 0;
            long replyId = source.Replies[0].Id;
            Assert.False(((IEnumerable<NpcDialoguesPage.DialogueSuggestion>)suggestions.ItemsSource!)
                .First(item => item.Entry.Id == replyId).InTree);
            var replyPicker = view.GetLogicalDescendants().OfType<AutoCompleteBox>()
                .Single(box => box.Watermark == Words.T("dlg.everyReply"));
            Assert.Equal(replyId.ToString(), replyPicker.Text);
            var add = view.GetLogicalDescendants().OfType<Button>()
                .Single(button => Equals(button.Content, Words.T("dlg.addLine")));
            Assert.True(add.IsEnabled);
            replyPicker.Text = "999999";
            Dispatcher.UIThread.RunJobs();
            Assert.Null(suggestions.SelectedItem);
            suggestions.SelectedIndex = 0;
            add.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.True(((IEnumerable<NpcDialoguesPage.DialogueSuggestion>)suggestions.ItemsSource!)
                .First(item => item.Entry.Id == replyId).InTree);
            Dispatcher.UIThread.RunJobs();
            Assert.Contains(suggestions.GetVisualDescendants().OfType<TextBlock>(),
                text => text.DataContext is NpcDialoguesPage.DialogueSuggestion item && item.Entry.Id == replyId
                    && Equals(text.Foreground, Skin.DoneBrush));
            rows = (IEnumerable<DialogueNode>)tree.ItemsSource!;
            tree.SelectedItem = rows.Single(row => row.Kind == DialogueNodeKind.Reply && row.Choice!.Reply == replyId);
            view.GetLogicalDescendants().OfType<Button>().Single(button => Equals(button.Content, Words.T("dlg.dropLine")))
                .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            rows = (IEnumerable<DialogueNode>)tree.ItemsSource!;
            tree.SelectedItem = rows.Single(row => row.Kind == DialogueNodeKind.DefaultOpening);
            Assert.False(((IEnumerable<NpcDialoguesPage.DialogueSuggestion>)suggestions.ItemsSource!)
                .First(item => item.Entry.Id == replyId).InTree);

            var replyNode = rows.First(row => row.Kind == DialogueNodeKind.Reply);
            tree.SelectedItem = replyNode;
            Assert.Equal(source.Messages.Select(message => message.Id),
                ((IEnumerable<NpcDialoguesPage.DialogueSuggestion>)suggestions.ItemsSource!).Select(message => message.Entry.Id));
            Assert.True(((IEnumerable<NpcDialoguesPage.DialogueSuggestion>)suggestions.ItemsSource!)
                .Single(item => item.Entry.Id == 6169).InTree);
            suggestions.SelectedIndex = 0;
            var messagePicker = view.GetLogicalDescendants().OfType<AutoCompleteBox>()
                .Single(box => box.Watermark == Words.T("dlg.everyLine"));
            Assert.Equal(source.Messages[0].Id.ToString(), messagePicker.Text);

            var occurrences = rows.Where(row => row.Kind == DialogueNodeKind.Message && row.Message == 2).ToArray();
            Assert.Equal(2, occurrences.Length);
            foreach (var occurrence in occurrences)
            {
                tree.SelectedItem = occurrence;
                Dispatcher.UIThread.RunJobs();
                var markers = tree.GetVisualDescendants().OfType<Border>()
                    .Where(border => border.Name == "DialogueOccurrence"
                        && border.DataContext is DialogueNode node && node.Kind == DialogueNodeKind.Message && node.Message == 2)
                    .ToArray();
                Assert.Equal(2, markers.Length);
                Assert.All(markers, marker => Assert.Equal(Color.Parse("#664A326D"),
                    Assert.IsAssignableFrom<ISolidColorBrush>(marker.Background).Color));
            }
            tree.SelectedItem = replyNode;
            Dispatcher.UIThread.RunJobs();
            Assert.DoesNotContain(tree.GetVisualDescendants().OfType<Border>(),
                marker => marker.Name == "DialogueOccurrence" && marker.Background is ISolidColorBrush brush
                    && brush.Color == Color.Parse("#664A326D"));

            tree.SelectedItem = occurrences.Single(row => row.Repeated);
            view.GetLogicalDescendants().OfType<Button>().Single(button => Equals(button.Content, Words.T("dlg.dropLine")))
                .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            view.GetLogicalDescendants().OfType<AutoCompleteBox>()
                .Single(box => box.Watermark == Words.T("dlg.everyLine")).Text = "3";
            view.GetLogicalDescendants().OfType<Button>().Single(button => Equals(button.Content, Words.T("dlg.addOpening")))
                .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            view.GetLogicalDescendants().OfType<Button>().Single(button => Equals(button.Content, Words.T("dlg.save")))
                .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            var saved = NpcDialogueContent.LoadStrict(File.ReadAllBytes(path), path).Rows
                .Single(row => row.Key.MapId == 0).Value.Value;
            Assert.Equal(2, saved.Lines.Single(line => line.Message == 18562).Choices[0].Next);
            Assert.Equal(0, saved.Lines.Single(line => line.Message == 18562).Choices[1].Next);
            Assert.Equal(13, saved.Lines.Single(line => line.Message == 2).Choices[0].Reply);
            Assert.Equal(3, Assert.Single(saved.Openings).Message);
            window.Close();
        }
        finally { File.Delete(path); }
    }
}
