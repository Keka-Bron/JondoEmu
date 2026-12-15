using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;
using Jondo.Unity.Studio.Controls;
using Jondo.Unity.Studio.Data;
using Jondo.Unity.Studio.Ui;
using Microsoft.Data.Sqlite;

namespace Jondo.Unity.Studio.Pages
{
    internal sealed class DungeonExitForm : UserControl
    {
        public DungeonExitForm(DungeonExitDraft draft, WorldData world, MapCatalogue maps,
            Func<int, NpcDialogueSource?> npcSource, IReadOnlyList<NpcSummary> catalogue, string catalogueProblems, Action changed)
        {
            var fields = new StackPanel { Width = 500, Spacing = 5 };
            TextBox Field(string key, string value, Action<string> update)
            {
                fields.Children.Add(Skin.Label(Words.T(key)));
                var box = new TextBox { Name = "DungeonExitField_" + key.Substring("dungeon.".Length), Text = value };
                box.PropertyChanged += (_, e) =>
                {
                    if (e.Property != TextBox.TextProperty) return;
                    update(box.Text ?? "");
                    changed();
                };
                fields.Children.Add(box);
                return box;
            }

            fields.Children.Add(Skin.Label(Words.T("dungeon.bossRoom")));
            var boss = new MapIdEditor(maps, draft.BossRoom, true, value => { draft.BossRoom = value; changed(); })
            { Name = "DungeonExitField_bossRoom" };
            fields.Children.Add(boss);
            fields.Children.Add(Skin.Label(Words.T("dungeon.exitRoom")));
            var exitRoom = new MapIdEditor(maps, draft.Room, true, value => { draft.Room = value; changed(); })
            { Name = "DungeonExitField_exitRoom" };
            fields.Children.Add(exitRoom);
            var cell = Field("dungeon.cell", draft.Cell, value => draft.Cell = value);
            var npc = Field("dungeon.npc", draft.Npc, value => draft.Npc = value);
            fields.Children.Add(new TextBlock { Text = Words.T("dungeon.npcHint"), TextWrapping = TextWrapping.Wrap, Foreground = Skin.TextSoftBrush });
            fields.Children.Add(new TextBlock { Text = catalogueProblems, TextWrapping = TextWrapping.Wrap, Foreground = Skin.WrongBrush });
            var npcSearch = new TextBox { Watermark = Words.T("dungeon.npcSearch") };
            var npcDescription = new TextBlock { Name = "DungeonNpcDescription", Foreground = Skin.TextSoftBrush,
                VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(8, 0, 0, 0) };
            void DescribeNpc()
            {
                string id = npc.Text ?? "";
                var selected = int.TryParse(id, out int number) ? catalogue.FirstOrDefault(item => item.Id == number) : null;
                npcDescription.Text = selected == null || selected.Name.Length == 0 ? id : $"{id}  {selected.Name}";
            }
            var npcLine = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*") };
            Grid.SetColumn(npcDescription, 1);
            npcLine.Children.Add(npcSearch);
            npcLine.Children.Add(npcDescription);
            var npcList = new ListBox { MaxHeight = 120 };
            fields.Children.Add(npcLine);
            fields.Children.Add(npcList);
            npcSearch.TextChanged += (_, _) =>
            {
                string text = (npcSearch.Text ?? "").Trim();
                npcList.ItemsSource = text.Length == 0 ? Array.Empty<NpcSummary>() :
                    catalogue.Where(n => n.ToString().Contains(text, StringComparison.CurrentCultureIgnoreCase)).Take(50).ToArray();
            };
            npcList.SelectionChanged += (_, _) =>
            {
                if (npcList.SelectedItem is NpcSummary selected) npc.Text = selected.Id.ToString();
            };
            npc.PropertyChanged += (_, e) => { if (e.Property == TextBox.TextProperty) DescribeNpc(); };
            DescribeNpc();
            var replies = Field("dungeon.replies", draft.Replies, value => draft.Replies = value);
            fields.Children.Add(Skin.Label(Words.T("dungeon.replyCatalog")));
            var replyList = new ListBox
            {
                Name = "DungeonExitReplyList",
                SelectionMode = SelectionMode.Multiple | SelectionMode.Toggle,
                MaxHeight = 402,
                BorderThickness = new Thickness(1),
                Padding = new Thickness(0),
                ItemTemplate = new FuncDataTemplate<DialogueText>((reply, _) =>
                {
                    var text = new TextBlock
                    {
                        Text = reply == null ? "" : reply.Text.Length == 0 ? reply.Id.ToString() : $"{reply.Id}  {reply.Text.Replace('\n', ' ').Replace('\r', ' ')}",
                        TextTrimming = TextTrimming.CharacterEllipsis,
                    };
                    if (reply != null) ToolTip.SetTip(text, reply.Text);
                    return text;
                }, supportsRecycling: false),
            };
            var replyStyle = new Style(selector => selector.OfType<ListBoxItem>());
            replyStyle.Setters.Add(new Setter(ListBoxItem.HorizontalContentAlignmentProperty, HorizontalAlignment.Stretch));
            replyStyle.Setters.Add(new Setter(ListBoxItem.HeightProperty, 40.0));
            replyList.Styles.Add(replyStyle);
            ScrollViewer.SetVerticalScrollBarVisibility(replyList, Avalonia.Controls.Primitives.ScrollBarVisibility.Auto);
            fields.Children.Add(replyList);
            var replyError = new TextBlock { Foreground = Skin.WrongBrush, TextWrapping = TextWrapping.Wrap };
            fields.Children.Add(replyError);
            bool syncingReplies = false;
            string[] ReplyTokens() => (replies.Text ?? "").Split(new[] { ',', ';', ' ', '\r', '\n', '\t' }, StringSplitOptions.RemoveEmptyEntries);
            void SyncReplies()
            {
                var ids = ReplyTokens().Where(token => long.TryParse(token, out _)).Select(long.Parse).ToHashSet();
                syncingReplies = true;
                try
                {
                    foreach (var reply in replyList.Items.OfType<DialogueText>())
                    {
                        bool selected = replyList.SelectedItems!.Contains(reply);
                        if (ids.Contains(reply.Id) && !selected) replyList.SelectedItems.Add(reply);
                        else if (!ids.Contains(reply.Id) && selected) replyList.SelectedItems.Remove(reply);
                    }
                }
                finally { syncingReplies = false; }
            }
            void LoadReplies()
            {
                syncingReplies = true;
                try
                {
                    replyError.Text = "";
                    if (int.TryParse(npc.Text, out int id) && id > 0)
                    {
                        var source = npcSource(id);
                        replyList.ItemsSource = source?.Replies ?? Array.Empty<DialogueText>();
                        if (source == null) replyError.Text = Words.T("dungeon.npcNotFound");
                    }
                    else replyList.ItemsSource = Array.Empty<DialogueText>();
                }
                catch (SqliteException ex)
                {
                    replyList.ItemsSource = Array.Empty<DialogueText>();
                    replyError.Text = ex.Message;
                }
                finally { syncingReplies = false; }
                SyncReplies();
            }
            npc.PropertyChanged += (_, e) => { if (e.Property == TextBox.TextProperty) LoadReplies(); };
            replies.PropertyChanged += (_, e) =>
            {
                if (e.Property == TextBox.TextProperty && !syncingReplies) SyncReplies();
            };
            replyList.SelectionChanged += (_, e) =>
            {
                if (syncingReplies) return;
                var tokens = ReplyTokens().ToList();
                foreach (var removed in e.RemovedItems.OfType<DialogueText>())
                    tokens.RemoveAll(token => long.TryParse(token, out long id) && id == removed.Id);
                foreach (var added in e.AddedItems.OfType<DialogueText>())
                    if (!tokens.Any(token => long.TryParse(token, out long id) && id == added.Id)) tokens.Add(added.Id.ToString());
                replies.Text = string.Join(", ", tokens);
            };
            var why = Field("dungeon.why", draft.Why, value => draft.Why = value);
            why.AcceptsReturn = true;
            why.TextWrapping = TextWrapping.Wrap;
            why.MinHeight = 70;
            LoadReplies();

            var right = new StackPanel { Spacing = 6, Margin = new Thickness(12, 0, 0, 0) };
            right.Children.Add(new TextBlock { Text = Words.T("dungeon.mapHint"), TextWrapping = TextWrapping.Wrap, Foreground = Skin.TextSoftBrush, MaxWidth = 390 });
            var warning = new TextBlock { Foreground = Skin.WrongBrush, TextWrapping = TextWrapping.Wrap, MaxWidth = 390 };
            right.Children.Add(warning);
            var placementWarning = new TextBlock { Foreground = Skin.WrongBrush, TextWrapping = TextWrapping.Wrap, MaxWidth = 390 };
            right.Children.Add(placementWarning);
            var grid = new CellGrid { Zoom = 0.6 };
            right.Children.Add(grid);
            void Draw()
            {
                long.TryParse(exitRoom.Value, out long mapId);
                int.TryParse(cell.Text, out int selected);
                var marks = world.NpcPlacements.Rows.Where(p => p.Key.MapId == mapId && p.Key.Cell >= 0 && p.Key.Cell < 560)
                    .GroupBy(p => p.Key.Cell).ToDictionary(g => g.Key, g => new CellMark
                    {
                        Colour = Skin.MeasuredBrush,
                        Label = Words.T("dungeon.marker") + " " + string.Join(", ", g.Select(p => p.Key.NpcId)),
                    });
                grid.Mark(marks);
                bool knownNpc = int.TryParse(npc.Text, out int npcId) && npcId > 0;
                placementWarning.Text = knownNpc && mapId > 0 &&
                    !world.NpcPlacements.Rows.Any(p => p.Key.MapId == mapId && p.Key.NpcId == npcId)
                    ? Words.T("dungeon.noNpcPlacement") : "";
                if (world.Maps.TryGetValue(mapId, out var cells))
                {
                    grid.Show(cells);
                    warning.Text = selected >= 0 && selected < 560 && !cells.Walkable.Contains(selected)
                        ? Words.T("dungeon.blockedCell") : "";
                }
                else
                {
                    grid.Show(null);
                    warning.Text = Words.T("dungeon.noCells");
                }
                grid.Select(int.TryParse(cell.Text, out selected) && selected >= 0 && selected < 560 ? selected : -1);
            }
            exitRoom.ValueChanged += Draw;
            cell.PropertyChanged += (_, e) => { if (e.Property == TextBox.TextProperty) Draw(); };
            npc.PropertyChanged += (_, e) => { if (e.Property == TextBox.TextProperty) Draw(); };
            grid.Clicked += chosen => cell.Text = chosen.ToString();
            Draw();

            var panel = new StackPanel { Orientation = Orientation.Horizontal };
            panel.Children.Add(fields);
            panel.Children.Add(right);
            Content = panel;
        }
    }
}
