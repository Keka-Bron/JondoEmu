using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Data;
using Avalonia.Data.Converters;
using Avalonia.Layout;
using Avalonia.Media;
using Jondo.Unity.Launcher;
using Jondo.Unity.Studio.Data;
using Jondo.Unity.Studio.Ui;
using Jondo.Unity.World.Content;
using Jondo.Unity.World.Quests;

namespace Jondo.Unity.Studio.Pages
{
    public sealed class NpcDialoguesPage : IStudioPage
    {
        private readonly WorldData _world;
        private readonly string _contentPath;
        private readonly Dictionary<NpcDialogueKey, NpcDialogue> _saved = new Dictionary<NpcDialogueKey, NpcDialogue>();
        private readonly Dictionary<NpcDialogueKey, DialogueDraft> _drafts = new Dictionary<NpcDialogueKey, DialogueDraft>();
        private ContentFileSnapshot? _snapshot;
        private NpcCatalogue? _catalogue;
        private MapCatalogue? _maps;
        private QuestCatalogue? _quests;
        private IReadOnlyDictionary<long, string>? _effects;
        private readonly ClientUiIcons _icons;
        private string? _loadError;
        private bool _loaded;
        private bool _dirty;
        private int _textRevision;
        private NpcDialogueKey? _requestedTarget;

        public NpcDialoguesPage(WorldData world) : this(world, Paths.ContentFile(NpcDialogueContent.AuthoredFile)) { }
        internal NpcDialoguesPage(WorldData world, string contentPath)
        {
            _world = world;
            _contentPath = contentPath;
            _icons = new ClientUiIcons(world.Complaints.Add);
        }
        public string TitleKey => "nav.dialogues";
        public override string ToString() => Words.T(TitleKey);
        public void OpenAt(int npcId, long mapId) => _requestedTarget = new NpcDialogueKey(npcId, mapId);

        internal sealed record DialogueTarget(NpcSummary Npc, NpcDialogueKey Key)
        {
            public override string ToString()
                => $"{Npc.Id}  {Npc.Name}  ·  {(Key.IsForEveryMap ? Words.T("dlg.anyMap") : $"{Words.T("common.map")} {Key.MapId}")}";
        }

        internal sealed record DialogueSuggestion(DialogueText Entry, bool InTree);

        internal sealed record MapOption(long MapId, MapPlace? Place)
        {
            public override string ToString() => MapLabel(MapId, Place);
        }

        public Control Build()
        {
            if (!_loaded || _textRevision != _world.TextRevision) Load();
            if (_loadError != null)
                return Skin.Card(new TextBlock { Text = _loadError, Foreground = Skin.WrongBrush, TextWrapping = TextWrapping.Wrap });
            if (_catalogue == null || !_catalogue.Ready)
                return Skin.Card(new TextBlock { Text = Words.T("missing.world"), Foreground = Skin.WrongBrush });

            var catalogue = _catalogue;
            var npcs = catalogue.WithDialogue();
            var known = new HashSet<int>(npcs.Select(npc => npc.Id));
            var needed = new HashSet<int>(_drafts.Keys.Select(key => key.NpcId));
            if (_requestedTarget is NpcDialogueKey requestedNpc) needed.Add(requestedNpc.NpcId);
            needed.ExceptWith(known);
            var allNpcs = catalogue.All();
            foreach (var npc in allNpcs)
                if (needed.Remove(npc.Id)) npcs.Add(npc);
            foreach (int id in needed) npcs.Add(new NpcSummary { Id = id });
            var npcNames = allNpcs.ToDictionary(npc => npc.Id, npc => npc.Name);
            var targets = BuildTargets(npcs);
            if (_requestedTarget is NpcDialogueKey requested && !targets.Any(target => target.Key.Equals(requested)))
            {
                var npc = npcs.FirstOrDefault(item => item.Id == requested.NpcId);
                if (npc != null) { targets.Add(new DialogueTarget(npc, requested)); targets.Sort(TargetOrder); }
            }

            var npcList = new ListBox
            {
                ItemTemplate = new FuncDataTemplate<DialogueTarget>((target, _) => NpcLine(target), supportsRecycling: true),
            };
            var search = new TextBox { Watermark = Words.T("common.search"), Width = 200 };
            var counts = new TextBlock { Foreground = Skin.TextSoftBrush, VerticalAlignment = VerticalAlignment.Center };
            var save = new Button { Content = Words.T("dlg.save") };
            var undo = new Button { Content = Words.T("dlg.undo") };
            var duplicateMap = new ComboBox
            {
                Width = 360, MaxDropDownHeight = 300, PlaceholderText = Words.T("dlg.duplicateMap"),
                ItemTemplate = new FuncDataTemplate<MapOption>((option, _) =>
                    new TextBlock { Text = option?.ToString(), TextWrapping = TextWrapping.Wrap }),
            };
            var duplicate = new Button { Content = Words.T("dlg.duplicate") };
            var extract = new Button { Content = Words.T("dlg.exportReplies") };
            var tree = new ListBox { Name = "DialogueTree" };
            ScrollViewer.SetHorizontalScrollBarVisibility(tree, ScrollBarVisibility.Disabled);
            var suggestions = new ListBox { Name = "DialogueSuggestions" };
            ScrollViewer.SetHorizontalScrollBarVisibility(suggestions, ScrollBarVisibility.Disabled);
            var suggestionsTitle = Skin.Heading(Words.T("dlg.suggestedMessages"));
            var messagePicker = Picker.Of(catalogue.EveryLine(), line => line.Short(110), line => line.Id,
                Words.T("dlg.everyLine"), _ => { }, width: 400);
            var replyPicker = Picker.Of(catalogue.EveryReply(), line => line.Short(110), line => line.Id,
                Words.T("dlg.everyReply"), _ => { }, width: 400);
            var add = new Button { Content = Words.T("dlg.addLine") };
            var defaultOpening = new Button { Content = Words.T("dlg.setDefault") };
            var conditionalOpening = new Button { Content = Words.T("dlg.addOpening") };
            var roots = new Button { Content = Words.T("dlg.manageOpenings") };
            var remove = new Button { Content = Words.T("dlg.dropLine") };
            var parameters = new Button { Content = Words.T("dlg.parameters") };
            var openingParameters = new Button { Content = Words.T("dlg.openingParameters") };
            var criterion = new Button { Content = Words.T("npc.editCriterion") };
            var hint = new TextBlock { Foreground = Skin.TextSoftBrush, TextWrapping = TextWrapping.Wrap };
            var complaints = new TextBlock { Foreground = Skin.WrongBrush, TextWrapping = TextWrapping.Wrap };
            DialogueDraft? draft = null;
            NpcDialogueSource? source = null;
            bool choosingSuggestion = false;

            string TextFor(long id, bool reply)
            {
                var local = reply ? source?.Replies : source?.Messages;
                string text = local?.FirstOrDefault(item => item.Id == id)?.Text ?? "";
                if (text.Length == 0) text = reply ? catalogue.ReplyText(id) : catalogue.LineText(id);
                return text;
            }

            tree.ItemTemplate = new FuncDataTemplate<DialogueNode>((node, _) =>
            {
                if (node == null) return new TextBlock();
                string label = node.Kind switch
                {
                    DialogueNodeKind.DefaultOpening => Words.T("dlg.defaultOpening"),
                    DialogueNodeKind.Opening => Words.T("dlg.openingCondition") + $" {node.OpeningIndex + 1}",
                    DialogueNodeKind.Breed => Words.T("dlg.breed", node.Breed),
                    DialogueNodeKind.Orphan => Words.T("dlg.orphan"),
                    DialogueNodeKind.Reply => "↳",
                    _ => "›",
                };
                bool isReply = node.Kind == DialogueNodeKind.Reply;
                long id = isReply ? node.Choice!.Reply : node.Message;
                string text = id == 0 ? Words.T("dlg.noDefaultMessage") : TextFor(id, isReply);
                string type = Words.T(isReply ? "dlg.replyType" : "dlg.messageType");
                string suffix = node.Recursive ? "  " + Words.T("dlg.recursive")
                    : node.Repeated ? "  " + Words.T("dlg.repeated") : "";
                var foreground = node.Recursive || node.Repeated ? new SolidColorBrush(Color.Parse("#D989DA"))
                    : node.Kind == DialogueNodeKind.DefaultOpening ? new SolidColorBrush(Color.Parse("#FFA23A"))
                    : node.Kind == DialogueNodeKind.Opening || node.Kind == DialogueNodeKind.Breed
                        ? new SolidColorBrush(Color.Parse("#C87927")) : Skin.TextBrush;
                string prefix = id == 0 ? $"{label}  " : $"{label}  {id}  ·  {type}  ·  ";
                string rowText = prefix + text + suffix;
                var block = new TextBlock
                {
                    Inlines = new InlineCollection { new Run(prefix) },
                    Foreground = foreground,
                    TextWrapping = TextWrapping.Wrap,
                    Margin = new Thickness(Math.Min(node.Depth * 22, 440), 3, 3, 3),
                };
                AutomationProperties.SetName(block, rowText);
                if (draft != null)
                    foreach (var badge in DialoguePresentation.Badges(node, draft))
                    {
                        var image = _icons.Of(badge.Icon);
                        if (image == null) continue;
                        var icon = new Image
                        {
                            Name = "DialoguePropertyIcon", Source = image, Width = 22, Height = 22,
                            Margin = new Thickness(0, 0, 3, 0),
                        };
                        AutomationProperties.SetName(icon, badge.Label);
                        ToolTip.SetTip(icon, badge.Label);
                        block.Inlines.Add(new InlineUIContainer(icon) { BaselineAlignment = BaselineAlignment.Center });
                    }
                block.Inlines.Add(new Run(text + suffix));
                var row = new Border { Name = "DialogueOccurrence", Child = block };
                row.Bind(Border.BackgroundProperty, new Binding(nameof(ListBox.SelectedItem))
                {
                    Source = tree,
                    Converter = new FuncValueConverter<object?, IBrush?>(selected =>
                        selected is DialogueNode current && current.Kind != DialogueNodeKind.Reply
                        && node.Kind != DialogueNodeKind.Reply && node.Message != 0 && current.Message == node.Message
                            ? new SolidColorBrush(Color.Parse("#664A326D")) : Brushes.Transparent),
                });
                ToolTip.SetTip(row, rowText);
                row.PointerEntered += (_, _) =>
                {
                    if (draft != null)
                        ToolTip.SetTip(row, DialoguePresentation.Tooltip(node, draft, rowText,
                            () => _quests ??= new QuestCatalogue(_world.Text, _world.Complaints.Add),
                            mapId => MapLabel(mapId, mapId == NpcDialogueKey.AnyMap ? null : _maps?.Of(mapId)),
                            npcId => npcNames.GetValueOrDefault(npcId, ""), _icons.Of,
                            effect => (_effects ??= ClientEffectCatalogue.Load(_world.Text, _world.Complaints.Add))
                                .GetValueOrDefault(effect, "")));
                };
                return row;
            }, supportsRecycling: false);

            suggestions.ItemTemplate = new FuncDataTemplate<DialogueSuggestion>((item, _) =>
            {
                if (item == null) return new TextBlock();
                var entry = item.Entry;
                var text = new TextBlock
                {
                    Text = entry.Text.Length == 0 ? entry.Id.ToString() : $"{entry.Id}  {entry.Text}",
                    Foreground = item.InTree ? Skin.DoneBrush : Skin.TextBrush,
                    TextWrapping = TextWrapping.Wrap,
                };
                ToolTip.SetTip(text, item.InTree ? $"{Words.T("dlg.inTree")} · {entry.Text}" : entry.Text);
                return text;
            }, supportsRecycling: false);

            long Picked(AutoCompleteBox picker)
                => picker.SelectedItem is DialogueText picked ? picked.Id
                    : long.TryParse(picker.Text, out long id) && id > 0 ? id : 0;

            void Controls()
            {
                var selected = tree.SelectedItem as DialogueNode;
                bool hasDraft = draft != null;
                bool rootMode = selected == null;
                bool isReply = selected?.Kind == DialogueNodeKind.Reply;
                bool isMessage = selected != null && !isReply && selected.Message != 0;
                bool isOpening = selected?.Kind == DialogueNodeKind.Opening || selected?.Kind == DialogueNodeKind.Breed;
                messagePicker.IsVisible = rootMode || isReply;
                replyPicker.IsVisible = isMessage;
                add.IsVisible = !rootMode;
                add.IsEnabled = hasDraft && ((isReply && Picked(messagePicker) != 0) || (isMessage && Picked(replyPicker) != 0));
                add.Content = isReply && selected!.Choice!.Next != 0 ? Words.T("dlg.replaceNext") : Words.T("dlg.addLine");
                defaultOpening.IsVisible = conditionalOpening.IsVisible = rootMode;
                defaultOpening.IsEnabled = conditionalOpening.IsEnabled = hasDraft && Picked(messagePicker) != 0;
                roots.IsEnabled = hasDraft;
                remove.IsEnabled = selected != null && (isReply || selected.Kind == DialogueNodeKind.Message
                    || selected.Kind == DialogueNodeKind.Opening || selected.Kind == DialogueNodeKind.Breed);
                parameters.IsEnabled = isReply;
                openingParameters.IsEnabled = isOpening;
                criterion.IsEnabled = isReply || isOpening;
                hint.Text = !hasDraft ? Words.T("dlg.pickNpc")
                    : rootMode ? Words.T("dlg.rootHint")
                    : selected!.Kind == DialogueNodeKind.DefaultOpening ? Words.T("dlg.defaultHint")
                    : selected.Kind == DialogueNodeKind.Orphan ? Words.T("dlg.orphanHint")
                    : Words.T("dlg.sharedHint");
            }

            void ShowSuggestions()
            {
                var selected = tree.SelectedItem as DialogueNode;
                bool messages = selected == null || selected.Kind == DialogueNodeKind.Reply;
                bool available = selected == null || selected.Kind == DialogueNodeKind.Reply || selected.Message != 0;
                suggestionsTitle.Text = Words.T(messages ? "dlg.suggestedMessages" : "dlg.suggestedReplies");
                var used = new HashSet<long>();
                if (tree.ItemsSource is IEnumerable<DialogueNode> rows)
                    foreach (var row in rows)
                        if (messages && row.Kind != DialogueNodeKind.Reply) used.Add(row.Message);
                        else if (!messages && row.Kind == DialogueNodeKind.Reply && row.Choice != null) used.Add(row.Choice.Reply);
                var entries = !available || source == null
                    ? Array.Empty<DialogueText>() : messages ? source.Messages : source.Replies;
                suggestions.ItemsSource = entries.Select(entry => new DialogueSuggestion(entry, used.Contains(entry.Id))).ToList();
            }

            void ShowTree(DialogueNode? keep = null)
            {
                var rows = draft == null ? new List<DialogueNode>() : DialogueTree.Build(draft);
                tree.ItemsSource = rows;
                if (keep != null)
                    tree.SelectedItem = rows.FirstOrDefault(row => row.Kind == keep.Kind
                        && row.Message == keep.Message && ReferenceEquals(row.Choice, keep.Choice)
                        && row.OpeningIndex == keep.OpeningIndex && row.Breed == keep.Breed);
                complaints.Text = draft == null || draft.Empty ? ""
                    : string.Join(Environment.NewLine, NpcDialogueContent.Complaints(draft.Freeze()));
                Controls();
            }

            void Count()
            {
                counts.Text = Words.T("dlg.counts", npcs.Count.ToString("N0"),
                    _drafts.Values.Count(d => !d.Empty).ToString("N0")) + (_dirty ? "   ·   " + Words.T("common.unsaved") : "");
                save.IsEnabled = undo.IsEnabled = _dirty;
            }

            void Touch(DialogueNode? keep = null)
            {
                _dirty = true;
                Count();
                ShowTree(keep);
                ShowSuggestions();
                duplicate.IsEnabled = duplicateMap.IsEnabled = draft != null && !draft.Empty && duplicateMap.Items.Count > 0;
            }

            void Pick(DialogueTarget? target)
            {
                source = target == null ? null : catalogue.Source(target.Npc.Id);
                draft = target == null ? null : DraftFor(target.Key);
                duplicateMap.ItemsSource = target == null ? null : DuplicateTargets(target);
                duplicateMap.SelectedIndex = duplicateMap.Items.Count > 0 ? 0 : -1;
                duplicate.IsEnabled = duplicateMap.IsEnabled = draft != null && !draft.Empty && duplicateMap.Items.Count > 0;
                Picker.Clear(messagePicker);
                Picker.Clear(replyPicker);
                ShowTree();
                if (tree.Items.Count > 0) tree.SelectedIndex = 0;
                ShowSuggestions();
                Controls();
            }

            void EnsureLine(long id)
            {
                if (draft != null && !draft.Has(id)) draft.Lines.Add(id, new List<DraftChoice>());
            }

            npcList.SelectionChanged += (_, _) => Pick(npcList.SelectedItem as DialogueTarget);
            tree.SelectionChanged += (_, _) =>
            {
                Picker.Clear(messagePicker);
                Picker.Clear(replyPicker);
                ShowSuggestions();
                Controls();
            };
            suggestions.SelectionChanged += (_, _) =>
            {
                if (suggestions.SelectedItem is not DialogueSuggestion selected) return;
                var node = tree.SelectedItem as DialogueNode;
                var picker = node == null || node.Kind == DialogueNodeKind.Reply ? messagePicker : replyPicker;
                choosingSuggestion = true;
                try
                {
                    Picker.Clear(picker);
                    picker.Text = selected.Entry.Id.ToString();
                }
                finally { choosingSuggestion = false; }
                Controls();
            };
            void PickerChanged(AutoCompleteBox picker)
            {
                if (!choosingSuggestion && suggestions.SelectedItem is DialogueSuggestion selected
                    && picker.Text != selected.Entry.Id.ToString()
                    && !(picker.SelectedItem is DialogueText picked && picked.Id == selected.Entry.Id
                         && picker.Text == picked.ToString()))
                    suggestions.SelectedItem = null;
                Controls();
            }
            messagePicker.SelectionChanged += (_, _) => PickerChanged(messagePicker);
            replyPicker.SelectionChanged += (_, _) => PickerChanged(replyPicker);
            messagePicker.PropertyChanged += (_, e) =>
            {
                if (e.Property == AutoCompleteBox.TextProperty) PickerChanged(messagePicker);
            };
            replyPicker.PropertyChanged += (_, e) =>
            {
                if (e.Property == AutoCompleteBox.TextProperty) PickerChanged(replyPicker);
            };
            roots.Click += (_, _) => { tree.SelectedItem = null; Controls(); };
            search.TextChanged += (_, _) => npcList.ItemsSource = Filter(targets, search.Text);

            defaultOpening.Click += (_, _) =>
            {
                long id = Picked(messagePicker);
                if (draft == null || id == 0) return;
                EnsureLine(id);
                draft.Opening = id;
                Picker.Clear(messagePicker);
                Touch();
                tree.SelectedIndex = 0;
            };
            conditionalOpening.Click += (_, _) =>
            {
                long id = Picked(messagePicker);
                if (draft == null || id == 0) return;
                EnsureLine(id);
                draft.AddOpening(new DialogueOpening { Message = id });
                Picker.Clear(messagePicker);
                Touch();
                tree.SelectedItem = ((IEnumerable<DialogueNode>)tree.ItemsSource!).FirstOrDefault(
                    node => node.Kind == DialogueNodeKind.Opening && node.OpeningIndex == draft.Openings.Count - 1);
            };
            add.Click += (_, _) =>
            {
                if (draft == null || tree.SelectedItem is not DialogueNode node) return;
                if (node.Kind == DialogueNodeKind.Reply && node.Choice != null)
                {
                    long id = Picked(messagePicker);
                    if (id == 0) return;
                    EnsureLine(id);
                    node.Choice.Next = id;
                }
                else if (node.Message != 0)
                {
                    long id = Picked(replyPicker);
                    if (id == 0) return;
                    EnsureLine(node.Message);
                    draft.Lines[node.Message].Add(new DraftChoice { Reply = id });
                }
                else return;
                Picker.Clear(messagePicker);
                Picker.Clear(replyPicker);
                Touch(node);
            };
            remove.Click += (_, _) =>
            {
                if (draft == null || tree.SelectedItem is not DialogueNode node) return;
                if (node.Kind == DialogueNodeKind.Reply && node.Choice != null)
                    draft.Lines[node.Message].Remove(node.Choice);
                else if (node.Kind == DialogueNodeKind.Message && node.Choice != null)
                    node.Choice.Next = 0;
                else if (node.Kind == DialogueNodeKind.Opening)
                    draft.RemoveOpening(node.OpeningIndex);
                else if (node.Kind == DialogueNodeKind.Breed)
                {
                    var opening = draft.Openings[node.OpeningIndex];
                    var breeds = opening.ByBreed.Where(pair => pair.Key != node.Breed).ToDictionary(pair => pair.Key, pair => pair.Value);
                    draft.SetOpening(node.OpeningIndex, OpeningParameters.Apply(opening, field =>
                        field.Name == nameof(DialogueOpening.ByBreed) ? JsonSerializer.Serialize(breeds) : OpeningParameters.Format(field, opening)));
                }
                else return;
                Touch();
            };
            openingParameters.Click += async (_, _) =>
            {
                if (draft == null || tree.SelectedItem is not DialogueNode node || node.OpeningIndex < 0
                    || TopLevel.GetTopLevel(openingParameters) is not Window owner) return;
                var editedDraft = draft;
                var original = draft.Openings[node.OpeningIndex];
                var dialog = new OpeningParametersDialog(original);
                await dialog.ShowDialog(owner);
                if (dialog.Result == null || !ReferenceEquals(draft, editedDraft)
                    || node.OpeningIndex >= draft.Openings.Count || !ReferenceEquals(draft.Openings[node.OpeningIndex], original)) return;
                draft.SetOpening(node.OpeningIndex, dialog.Result);
                Touch(node);
            };
            parameters.Click += async (_, _) =>
            {
                if (draft == null || tree.SelectedItem is not DialogueNode node || node.Choice == null
                    || TopLevel.GetTopLevel(parameters) is not Window owner) return;
                var editedDraft = draft;
                var choice = node.Choice;
                var dialog = new ReplyParametersDialog(choice.Freeze());
                await dialog.ShowDialog(owner);
                if (dialog.Result == null || !ReferenceEquals(draft, editedDraft) || !draft.Under(node.Message).Contains(choice)) return;
                choice.Source = dialog.Result.Leading(choice.Reply, choice.Next);
                Touch(node);
            };
            criterion.Click += async (_, _) =>
            {
                if (draft == null || tree.SelectedItem is not DialogueNode node) return;
                var editedDraft = draft;
                var originalOpening = node.OpeningIndex >= 0 ? draft.Openings[node.OpeningIndex] : null;
                var choice = node.Kind == DialogueNodeKind.Reply ? node.Choice : null;
                if (originalOpening == null && choice == null) return;
                string? value = await CriterionEditor.Open(criterion, originalOpening?.Criterion ?? choice!.Freeze().Criterion, _world);
                if (value == null || !ReferenceEquals(draft, editedDraft)) return;
                if (originalOpening != null)
                {
                    if (node.OpeningIndex >= draft.Openings.Count || !ReferenceEquals(draft.Openings[node.OpeningIndex], originalOpening)) return;
                    draft.SetOpeningCriterion(node.OpeningIndex, value);
                }
                else
                {
                    if (!draft.Under(node.Message).Contains(choice!)) return;
                    var existing = choice!.Freeze();
                    choice.Source = DialogueChoiceParameters.Apply(existing, field =>
                        field.Name == nameof(DialogueChoice.Criterion) ? value : DialogueChoiceParameters.Format(field, existing));
                }
                Touch(node);
            };

            undo.Click += (_, _) =>
            {
                var previous = npcList.SelectedItem as DialogueTarget;
                try { _snapshot!.EnsureUnchanged(); }
                catch (IOException ex) { complaints.Text = ex.Message; return; }
                catch (UnauthorizedAccessException ex) { complaints.Text = ex.Message; return; }
                _drafts.Clear();
                foreach (var saved in _saved.Values) Adopt(saved);
                _dirty = false;
                targets.Clear();
                targets.AddRange(BuildTargets(npcs));
                npcList.ItemsSource = Filter(targets, search.Text);
                if (previous != null) npcList.SelectedItem = targets.FirstOrDefault(target => target.Key.Equals(previous.Key));
                Pick(npcList.SelectedItem as DialogueTarget);
                Count();
            };
            duplicate.Click += (_, _) =>
            {
                if (npcList.SelectedItem is not DialogueTarget selected || draft == null || draft.Empty
                    || duplicateMap.SelectedItem is not MapOption destination) return;
                var key = new NpcDialogueKey(selected.Npc.Id, destination.MapId);
                if (_drafts.TryGetValue(key, out var existing) && (existing.HasSource || !existing.Empty)) return;
                _drafts[key] = draft.CopyToMap(destination.MapId);
                _dirty = true;
                var copy = new DialogueTarget(selected.Npc, key);
                if (!targets.Any(target => target.Key.Equals(key))) targets.Add(copy);
                targets.Sort(TargetOrder);
                Count();
                npcList.ItemsSource = Filter(targets, search.Text);
                npcList.SelectedItem = copy;
            };
            extract.Click += async (_, _) =>
            {
                if (TopLevel.GetTopLevel(extract) is Window owner)
                    await new ReplySearchExportDialog(catalogue).ShowDialog(owner);
            };
            save.Click += (_, _) =>
            {
                var trees = new List<NpcDialogue>();
                var wrong = new List<string>();
                foreach (var pair in _drafts)
                {
                    if (pair.Value.Empty && !pair.Value.HasSource) continue;
                    var frozen = pair.Value.Freeze();
                    wrong.AddRange(NpcDialogueContent.Complaints(frozen).Select(text => $"{frozen}: {text}"));
                    trees.Add(frozen);
                }
                if (wrong.Count > 0) { complaints.Text = Words.T("dlg.notSaved", string.Join(" ", wrong)); return; }
                var previous = npcList.SelectedItem as DialogueTarget;
                try
                {
                    _snapshot!.EnsureUnchanged();
                    NpcDialogueContent.Save(_contentPath, trees, beforeReplace: _snapshot.EnsureUnchanged);
                    _snapshot.Refresh();
                    _saved.Clear();
                    foreach (var saved in trees) _saved.Add(saved.Key, saved);
                    if (_contentPath == Paths.ContentFile(NpcDialogueContent.AuthoredFile)) _world.ReloadNpcDialogues();
                    _drafts.Clear();
                    foreach (var saved in _saved.Values) Adopt(saved);
                    targets.Clear();
                    targets.AddRange(BuildTargets(npcs));
                    npcList.ItemsSource = Filter(targets, search.Text);
                    _dirty = false;
                    if (previous != null) npcList.SelectedItem = targets.FirstOrDefault(target => target.Key.Equals(previous.Key));
                    Pick(npcList.SelectedItem as DialogueTarget);
                    Count();
                    counts.Text += "   ·   " + Words.T("common.saved");
                }
                catch (IOException ex) { complaints.Text = Words.T("common.couldNotSave", ex.Message); }
                catch (UnauthorizedAccessException ex) { complaints.Text = Words.T("common.couldNotSave", ex.Message); }
                catch (JsonException ex) { complaints.Text = Words.T("common.couldNotSave", ex.Message); }
            };

            npcList.ItemsSource = Filter(targets, null);
            if (_requestedTarget is NpcDialogueKey initial)
            {
                npcList.SelectedItem = targets.FirstOrDefault(target => target.Key.Equals(initial));
                _requestedTarget = null;
            }
            Count();
            if (npcList.SelectedItem == null) ShowTree();

            var top = Bar(save, undo, duplicateMap, duplicate, extract, search, counts);
            var actions = Bar(roots, remove, openingParameters, parameters, criterion);
            var insert = Bar(messagePicker, replyPicker, add, defaultOpening, conditionalOpening);
            var controls = new StackPanel { Spacing = 4 };
            controls.Children.Add(actions);
            controls.Children.Add(insert);
            controls.Children.Add(hint);
            controls.Children.Add(complaints);
            var right = new DockPanel { LastChildFill = true };
            DockPanel.SetDock(controls, Dock.Bottom);
            right.Children.Add(controls);
            var suggestedPanel = new DockPanel { LastChildFill = true };
            DockPanel.SetDock(suggestionsTitle, Dock.Top);
            suggestedPanel.Children.Add(suggestionsTitle);
            suggestedPanel.Children.Add(suggestions);
            var editor = new Grid { RowDefinitions = new RowDefinitions("2*,8,*") };
            Grid.SetRow(suggestedPanel, 2);
            editor.Children.Add(tree);
            editor.Children.Add(suggestedPanel);
            right.Children.Add(editor);
            var npcHeader = new Grid { ColumnDefinitions = new ColumnDefinitions("52,*,68,84"), Margin = new Thickness(10, 0, 10, 6) };
            var idHeader = Skin.Fixed(Words.T("common.id"), Skin.TextFaintBrush);
            var nameHeader = Skin.Fixed(Words.T("common.name"), Skin.TextFaintBrush);
            var mapHeader = Skin.Fixed(Words.T("common.map"), Skin.TextFaintBrush);
            var countsHeader = Skin.Fixed(Words.T("dlg.columns"), Skin.TextFaintBrush);
            Grid.SetColumn(nameHeader, 1); Grid.SetColumn(mapHeader, 2); Grid.SetColumn(countsHeader, 3);
            npcHeader.Children.Add(idHeader); npcHeader.Children.Add(nameHeader);
            npcHeader.Children.Add(mapHeader); npcHeader.Children.Add(countsHeader);
            var left = new DockPanel { LastChildFill = true };
            DockPanel.SetDock(npcHeader, Dock.Top);
            left.Children.Add(npcHeader);
            left.Children.Add(npcList);
            var split = new Grid { ColumnDefinitions = new ColumnDefinitions("300,10,*") };
            Grid.SetColumn(left, 0);
            var card = Skin.Card(right);
            Grid.SetColumn(card, 2);
            split.Children.Add(left);
            split.Children.Add(card);
            var layout = new DockPanel { LastChildFill = true };
            DockPanel.SetDock(top, Dock.Top);
            layout.Children.Add(top);
            layout.Children.Add(split);
            return layout;
        }

        private void Load()
        {
            _quests = null;
            _effects = null;
            _catalogue?.Dispose();
            _catalogue = new NpcCatalogue(_world.Text, _world.Complaints.Add);
            _maps?.Dispose();
            _maps = new MapCatalogue(_world.Text, _world.Complaints.Add, _world.NpcsPerMap());
            _maps.All();
            if (!_loaded)
            {
                try
                {
                    _snapshot = new ContentFileSnapshot(_contentPath);
                    byte[] bytes = File.ReadAllBytes(_contentPath);
                    _snapshot.EnsureUnchanged();
                    var store = NpcDialogueContent.LoadStrict(bytes, _contentPath);
                    _snapshot.EnsureUnchanged();
                    foreach (var pair in store.Rows) { _saved.Add(pair.Key, pair.Value.Value); Adopt(pair.Value.Value); }
                    _loadError = null;
                }
                catch (IOException ex) { _loadError = Words.T("dlg.unreadable", ex.Message); }
                catch (UnauthorizedAccessException ex) { _loadError = Words.T("dlg.unreadable", ex.Message); }
                catch (JsonException ex) { _loadError = Words.T("dlg.unreadable", ex.Message); }
            }
            _textRevision = _world.TextRevision;
            _loaded = true;
        }

        private void Adopt(NpcDialogue dialogue) => _drafts[dialogue.Key] = DialogueDraft.From(dialogue);
        private DialogueDraft DraftFor(NpcDialogueKey key)
        {
            if (!_drafts.TryGetValue(key, out var draft))
                _drafts[key] = draft = new DialogueDraft { NpcId = key.NpcId, MapId = key.MapId };
            return draft;
        }
        private List<MapOption> DuplicateTargets(DialogueTarget target)
        {
            var maps = new HashSet<long> { NpcDialogueKey.AnyMap };
            foreach (var placement in _world.NpcPlacements.Rows)
                if (placement.Key.NpcId == target.Npc.Id) maps.Add(placement.Key.MapId);
            foreach (var key in _drafts.Keys)
                if (key.NpcId == target.Npc.Id) maps.Add(key.MapId);
            return maps.Where(id => id != target.Key.MapId)
                .Where(id => !_drafts.TryGetValue(new NpcDialogueKey(target.Npc.Id, id), out var d) || (!d.HasSource && d.Empty))
                .OrderBy(id => id).Select(id => new MapOption(id, id == NpcDialogueKey.AnyMap ? null : _maps?.Of(id))).ToList();
        }
        private List<DialogueTarget> BuildTargets(List<NpcSummary> npcs)
        {
            var byId = npcs.ToDictionary(npc => npc.Id);
            var targets = new Dictionary<NpcDialogueKey, DialogueTarget>();
            foreach (var npc in npcs)
            {
                var key = new NpcDialogueKey(npc.Id, NpcDialogueKey.AnyMap);
                targets[key] = new DialogueTarget(npc, key);
            }
            foreach (var placement in _world.NpcPlacements.Rows)
                if (byId.TryGetValue(placement.Key.NpcId, out var npc))
                {
                    var key = new NpcDialogueKey(npc.Id, placement.Key.MapId);
                    targets[key] = new DialogueTarget(npc, key);
                }
            foreach (var key in _drafts.Keys)
                if (byId.TryGetValue(key.NpcId, out var npc)) targets[key] = new DialogueTarget(npc, key);
            var result = targets.Values.ToList();
            result.Sort(TargetOrder);
            return result;
        }
        private static int TargetOrder(DialogueTarget left, DialogueTarget right)
        {
            int name = string.Compare(left.Npc.Name, right.Npc.Name, StringComparison.CurrentCultureIgnoreCase);
            if (name != 0) return name;
            int id = left.Npc.Id.CompareTo(right.Npc.Id);
            return id != 0 ? id : left.Key.MapId.CompareTo(right.Key.MapId);
        }
        private static List<DialogueTarget> Filter(List<DialogueTarget> all, string? needle)
        {
            needle = (needle ?? "").Trim();
            return needle.Length == 0 ? all : all.Where(target =>
                target.Npc.Name.Contains(needle, StringComparison.CurrentCultureIgnoreCase)
                || target.Npc.Id.ToString().Contains(needle, StringComparison.Ordinal)
                || target.Key.MapId.ToString().Contains(needle, StringComparison.Ordinal)).ToList();
        }
        private Control NpcLine(DialogueTarget? target)
        {
            if (target == null) return new TextBlock();
            var row = new Grid { ColumnDefinitions = new ColumnDefinitions("52,*,68,84"), Background = Brushes.Transparent };
            var id = Skin.Fixed(target.Npc.Id.ToString(), Skin.TextFaintBrush);
            var name = new TextBlock { Text = target.Npc.Name, Foreground = Skin.TextBrush, TextTrimming = TextTrimming.CharacterEllipsis };
            var map = Skin.Fixed(target.Key.IsForEveryMap ? "*" : target.Key.MapId.ToString(), Skin.TextFaintBrush);
            var counts = Skin.Fixed($"{target.Npc.Messages} / {target.Npc.Replies}", Skin.TextFaintBrush);
            Grid.SetColumn(name, 1); Grid.SetColumn(map, 2); Grid.SetColumn(counts, 3);
            row.Children.Add(id); row.Children.Add(name); row.Children.Add(map); row.Children.Add(counts);
            row.PointerEntered += (_, _) =>
            {
                _drafts.TryGetValue(target.Key, out var draft);
                _drafts.TryGetValue(new NpcDialogueKey(target.Npc.Id, NpcDialogueKey.AnyMap), out var fallback);
                ToolTip.SetTip(row, DialogueTooltip(target, target.Key.IsForEveryMap ? null : _maps?.Of(target.Key.MapId),
                    draft, target.Key.IsForEveryMap ? null : fallback));
            };
            ToolTip.SetTip(row, target.ToString());
            return row;
        }

        internal static string MapLabel(long mapId, MapPlace? place)
            => mapId == NpcDialogueKey.AnyMap ? Words.T("dlg.anyMap")
                : place == null ? $"{mapId}  {Words.T("dlg.unknownMap")}"
                : place.Area.Length == 0 ? $"{mapId}  {place.Where}"
                : $"{mapId}  {place.Area}  {place.Where}";

        internal static Control DialogueTooltip(DialogueTarget target, MapPlace? place,
                                                DialogueDraft? draft, DialogueDraft? fallback = null)
        {
            var tip = new StackPanel { Spacing = 8, MaxWidth = 460 };
            void Section(string title, params string[] lines)
            {
                var section = new StackPanel { Spacing = 3 };
                section.Children.Add(new TextBlock { Text = Words.T(title) + " :", FontWeight = FontWeight.Bold });
                foreach (string line in lines)
                    section.Children.Add(new TextBlock { Text = line, TextWrapping = TextWrapping.Wrap });
                tip.Children.Add(section);
            }
            Section("dlg.infoNpc", $"{target.Npc.Id}  {target.Npc.Name}",
                Words.T("npc.linesReplies", target.Npc.Messages, target.Npc.Replies));
            Section("dlg.infoMap", MapLabel(target.Key.MapId, place));
            bool hasDialogue = draft != null && (draft.HasSource || !draft.Empty);
            bool usesDefault = !hasDialogue && fallback != null && (fallback.HasSource || !fallback.Empty);
            var shown = hasDialogue ? draft : usesDefault ? fallback : null;
            if (shown == null) Section("dlg.infoDialogues", Words.T("dlg.noDialogue"));
            else
            {
                var lines = new List<string>();
                if (usesDefault) lines.Add(Words.T("dlg.usingDefault"));
                lines.Add(Words.T("npc.linesReplies", shown.Lines.Count, shown.Lines.Values.Sum(choices => choices.Count)));
                lines.Add(shown.Opening == 0 ? Words.T("dlg.noDefaultMessage")
                    : $"{Words.T("dlg.defaultOpening")} : {shown.Opening}");
                lines.Add(Words.T("dlg.openingCount", shown.Openings.Count));
                Section("dlg.infoDialogues", lines.ToArray());
            }
            return tip;
        }
        private static Control Bar(params Control[] controls)
        {
            var bar = new WrapPanel { Margin = new Thickness(0, 0, 0, 8) };
            foreach (var control in controls)
            {
                control.Margin = new Thickness(0, 0, 8, 4);
                bar.Children.Add(control);
            }
            return bar;
        }
    }
}
