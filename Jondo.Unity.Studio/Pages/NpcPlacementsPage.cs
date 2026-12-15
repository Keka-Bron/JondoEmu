using Jondo.Unity.Sprites;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.IO;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using Avalonia.Media;
using Jondo.Unity.Launcher;
using Jondo.Unity.Studio.Controls;
using Jondo.Unity.Studio.Data;
using Jondo.Unity.Studio.Ui;
using Jondo.Unity.World.Content;

namespace Jondo.Unity.Studio.Pages
{
    /// <summary>
    /// Where every NPC stands — and where it is put.
    /// </summary>
    /// <remarks>
    /// The provenance column is not decoration. Six months from now nobody will remember whether a
    /// cell number was measured off a capture or typed in by hand, and without it on screen the two
    /// become indistinguishable.
    ///
    /// What is saved is the <em>difference</em> from what the captures measured, never a copy of
    /// everything shown. See <see cref="NpcSpawnContent.Delta"/> for why that rule is load-bearing:
    /// a file with all 422 rows in it would shadow the measured file for ever, and nobody would
    /// notice the day a regeneration stopped reaching the world.
    /// </remarks>
    public sealed class NpcPlacementsPage : IStudioPage
    {
        private readonly WorldData _world;

        /// <summary>
        /// What the generated files say, on their own. The floor the delta is measured against.
        /// </summary>
        /// <remarks>
        /// Both regenerable layers, not just the captured one, and that is the whole reason this
        /// field exists. The authored file is a set of deltas from whatever a tool already writes;
        /// if the derived placements were left out of this floor, then every one of the 2,009 of
        /// them would count as a change the moment anything else on the page was saved, and the
        /// authored file would swallow the lot. From then on re-running the derivation would never
        /// reach the world again — the exact silent shadowing the layers exist to prevent.
        /// </remarks>
        private readonly Dictionary<NpcSpawnKey, NpcSpawn> _generated = new Dictionary<NpcSpawnKey, NpcSpawn>();

        /// <summary>
        /// Which of those came from the derived file: right map, guessed cell.
        /// </summary>
        /// <remarks>
        /// Kept apart only so the map can paint them differently. A captured placement is where an
        /// NPC was actually seen standing; a derived one is where the quest catalogue says the NPC
        /// belongs, on a cell nobody has ever measured. Same layer behaviour, very different
        /// confidence, and the person dragging them around should be able to tell at a glance.
        /// </remarks>
        private readonly HashSet<NpcSpawnKey> _guessed = new HashSet<NpcSpawnKey>();

        /// <summary>What the world should look like when this is saved.</summary>
        private readonly Dictionary<NpcSpawnKey, NpcSpawn> _wanted = new Dictionary<NpcSpawnKey, NpcSpawn>();
        private readonly Dictionary<NpcSpawnKey, NpcSpawn> _saved = new Dictionary<NpcSpawnKey, NpcSpawn>();
        private readonly Dictionary<NpcSpawnKey, NpcSpawnKey> _moves = new Dictionary<NpcSpawnKey, NpcSpawnKey>();
        private readonly HashSet<long> _officialMaps = new HashSet<long>();
        private ContentFileSnapshot? _snapshot;
        private readonly List<ContentFileSnapshot> _contentSnapshots = new List<ContentFileSnapshot>();
        private string? _loadError;

        private readonly MonsterIcons _icons = new MonsterIcons();

        /// <summary>The NPCs themselves, drawn out of the client's bones.</summary>
        private readonly NpcSprites _sprites = new NpcSprites();

        /// <summary>Monster id to the drawing it uses. The picture is filed under the drawing.</summary>
        private Dictionary<int, int> _gfx = new Dictionary<int, int>();

        private NpcCatalogue? _npcNames;
        private NpcDetails? _details;
        private MonsterCatalogue? _monsters;
        private MapCatalogue? _maps;
        private List<NpcSummary> _all = new List<NpcSummary>();
        private Dictionary<int, string> _byId = new Dictionary<int, string>();
        private Dictionary<int, string> _looks = new Dictionary<int, string>();

        private bool _loaded;
        private bool _dirty;
        private int _textRevision;

        public NpcPlacementsPage(WorldData world) => _world = world;

        public string TitleKey => "nav.placements";

        public event Action<int, long>? OpenDialogues;

        public override string ToString() => Words.T(TitleKey);

        private sealed record Row(NpcSpawnKey Key, long Map, int Npc, string Name, int Cell,
                                  int Facing, string From, bool Authored);

        public Control Build()
        {
            if (!_loaded || _textRevision != _world.TextRevision) Load();

            var list = new ListBox
            {
                ItemTemplate = new FuncDataTemplate<Row>((row, _) => Line(row), supportsRecycling: true),
            };
            ScrollViewer.SetHorizontalScrollBarVisibility(list, ScrollBarVisibility.Disabled);

            var grid = new CellGrid();
            var search = new TextBox { Watermark = Words.T("common.search"), Width = 210, FontSize = 12.5 };
            var status = new TextBlock { Foreground = Skin.TextSoftBrush, VerticalAlignment = VerticalAlignment.Center };
            var save = new Button { Content = Words.T("common.save"), IsEnabled = _dirty };
            var undo = new Button { Content = Words.T("npc.undoSave"), IsEnabled = _dirty };
            var criterion = new Button { Content = Words.T("npc.editCriterion"), IsEnabled = false };
            var dialogue = new Button { Content = Words.T("npc.openDialogues"), IsEnabled = false };

            var mapField = new MapField(_maps!, 330);
            var facing = new ComboBox
            {
                Width = 118,
                ItemsSource = new[] { "0 ↘", "1 ↓", "2 ↙", "3 ←", "4 ↖", "5 ↑", "6 ↗", "7 →" },
                SelectedIndex = 1,
            };

            var drop = new Button { Content = Words.T("common.remove"), IsEnabled = false };
            var reset = new Button { Content = Words.T("npc.reset"), IsEnabled = false };
            var resetAll = new Button { Content = Words.T("npc.resetAll"), IsEnabled = false };
            var deselect = new Button { Content = Words.T("common.deselect"), IsEnabled = false };
            var hint = new TextBlock { Foreground = Skin.TextSoftBrush, TextWrapping = TextWrapping.Wrap };

            var portrait = new Image { Width = 84, Height = 108, VerticalAlignment = VerticalAlignment.Top };
            var card = new SelectableTextBlock
            {
                FontFamily = Skin.Mono,
                FontSize = 12.5,
                Foreground = Skin.TextBrush,
                TextWrapping = TextWrapping.Wrap,
                Text = Words.T("npc.pickToSee"),
            };

            var view = new ToggleButton
            {
                Content = Words.T("common.editView"),
                MinWidth = 132,
                IsChecked = false,
            };

            long drawn = 0;
            Row? chosen = null;
            NpcSummary? toPlace = null;

            var picker = Picker.Of(_all, npc => npc.Name.Length > 0 ? npc.Name : npc.Id.ToString(),
                                   npc => npc.Id, Words.T("npc.pickToPlace"),
                                   npc => { toPlace = npc; Hint(); }, 280,
                                   loadPicture: async (npc, token) => await _sprites.OfAsync(npc.Look, token));

            void Hint()
            {
                if (_loadError != null) hint.Text = Words.T("npc.contentUnavailable", _loadError);
                else if (drawn == 0) hint.Text = Words.T("npc.hintNoMap");
                else if (chosen != null) hint.Text = Words.T("npc.hintMove", chosen.Name.Length > 0 ? chosen.Name : chosen.Npc.ToString());
                else if (toPlace != null) hint.Text = Words.T("npc.hintPlace", toPlace.Name.Length > 0 ? toPlace.Name : toPlace.Id.ToString());
                else hint.Text = Words.T("npc.hintPick");
            }

            void Describe(Row? row)
            {
                if (row == null)
                {
                    card.Text = Words.T("npc.pickToSee");
                    portrait.Source = null;
                    return;
                }

                portrait.Source = _sprites.Of(LookOf(row.Npc));

                var detail = _details?.Of(row.Npc);
                var text = new StringBuilder();
                text.AppendLine($"{row.Name}   ·   {row.Npc}");
                text.AppendLine();
                text.AppendLine($"{Words.T("common.map")}    {row.Map}");
                text.AppendLine($"{Words.T("common.cell")}    {row.Cell}   {Words.T("common.facing")} {row.Facing}");
                text.AppendLine($"{Words.T("common.name")}    {row.From}");
                if (_wanted.TryGetValue(row.Key, out var placement))
                    text.AppendLine($"{Words.T("npc.criterion")}    {(!string.IsNullOrEmpty(placement.Criterion) ? placement.Criterion : Words.T("npc.always"))}");
                if (_officialMaps.Contains(row.Map)) text.AppendLine(Words.T("npc.officialReadOnly"));

                if (detail != null)
                {
                    text.AppendLine();

                    var does = new List<string>();
                    foreach (int action in detail.Actions)
                    {
                        string said = NpcDetails.Say(action);
                        does.Add(said.Length > 0 ? $"{action} {said}" : action.ToString());
                    }

                    text.AppendLine($"{Words.T("npc.does")}    " +
                                    (does.Count > 0 ? string.Join(", ", does) : Words.T("npc.nothing")));

                    text.AppendLine($"{Words.T("npc.says")}    " +
                                    (detail.Messages > 0 || detail.Replies > 0
                                        ? Words.T("npc.linesReplies", detail.Messages, detail.Replies)
                                        : Words.T("npc.nothing")));

                    if (detail.SellsCount > 0)
                    {
                        text.AppendLine();
                        text.AppendLine($"{Words.T("npc.sells")}   {detail.SellsCount}");
                        foreach (string item in detail.Sells) text.AppendLine("   · " + item);

                        int rest = detail.SellsCount - detail.Sells.Count;
                        if (rest > 0) text.AppendLine("   " + Words.T("npc.andMore", rest));
                    }

                    if (detail.Look.Length > 0)
                    {
                        text.AppendLine();
                        text.AppendLine(detail.Look);
                    }
                }

                card.Text = text.ToString();
            }

            void Redraw()
            {
                grid.Show(drawn != 0 && _world.Maps.TryGetValue(drawn, out var cells) ? cells : null);

                var marks = new Dictionary<int, List<CellMark>>();
                void Mark(int cell, CellMark mark)
                {
                    if (!marks.TryGetValue(cell, out var onCell)) marks[cell] = onCell = new List<CellMark>();
                    onCell.Add(mark);
                }

                // The monster groups too, and not as a courtesy: putting an NPC on a cell a group
                // already stands on is a mistake that only shows up in the game.
                if (drawn != 0 && _monsters is { Ready: true })
                {
                    foreach (var group in _monsters.GroupsOn(drawn))
                    {
                        Mark(group.Cell, new CellMark
                        {
                            Colour = new SolidColorBrush(Color.FromArgb(0xAA, 0xE0, 0x70, 0x5F)),
                            Label = "×" + group.Members.Count,
                            Icon = group.Members.Count > 0 ? _icons.Of(Gfx(group.Members[0].Monster)) : null,
                        });
                    }
                }

                foreach (var pair in _wanted)
                {
                    if (pair.Key.MapId != drawn) continue;

                    bool generated = _generated.ContainsKey(pair.Key);
                    Mark(pair.Key.Cell, new CellMark
                    {
                        // Three colours, because there are three things worth telling apart: a
                        // person put it here, a capture saw it here, or the quest catalogue says
                        // it belongs on this map and the cell underneath it is a placeholder.
                        Colour = !generated ? Skin.AuthoredBrush
                               : _guessed.Contains(pair.Key) ? Skin.DerivedBrush
                               : Skin.MeasuredBrush,
                        Label = Short(Name(pair.Key.NpcId)),
                        Icon = _sprites.Of(LookOf(pair.Key.NpcId)),
                    });
                }

                grid.MarkMultiple(marks);
                grid.Select(chosen != null && chosen.Map == drawn ? chosen.Cell : -1);

                // What would land where the pointer is. Placing something you cannot see until
                // after you have clicked is guessing, and on a grid of 560 cells it is guessing
                // three times.
                int ghost = chosen?.Npc ?? toPlace?.Id ?? 0;

                grid.Preview(ghost == 0 || drawn == 0
                    ? null
                    : new CellMark
                    {
                        Colour = Skin.AuthoredBrush,
                        Label = Short(Name(ghost)),
                        Icon = _sprites.Of(LookOf(ghost)),
                    });
            }

            List<Row>? cachedRows = null;
            int deltaRows = 0, deltaRemoved = 0;
            void Show(bool refresh = true)
            {
                string needle = (search.Text ?? "").Trim();
                if (refresh || cachedRows == null)
                {
                    cachedRows = Rows();
                    var delta = NpcSpawnContent.Delta(
                        _generated.Where(p => !_officialMaps.Contains(p.Key.MapId)).ToDictionary(p => p.Key, p => p.Value),
                        _wanted.Where(p => !_officialMaps.Contains(p.Key.MapId)).ToDictionary(p => p.Key, p => p.Value));
                    deltaRows = delta.Rows.Count;
                    deltaRemoved = delta.Removed.Count;
                }
                var all = cachedRows;
                var shown = needle.Length == 0
                    ? all
                    : all.Where(row => row.Map.ToString().Contains(needle, StringComparison.Ordinal)
                                    || row.Npc.ToString().Contains(needle, StringComparison.Ordinal)
                                    || row.Name.Contains(needle, StringComparison.CurrentCultureIgnoreCase))
                         .ToList();

                list.ItemsSource = shown;

                var text = new StringBuilder();
                text.Append(shown.Count == all.Count
                    ? Words.T("npc.placements", all.Count.ToString("N0"))
                    : Words.T("npc.someOf", shown.Count.ToString("N0"), all.Count.ToString("N0")));

                if (deltaRows > 0 || deltaRemoved > 0)
                {
                    text.Append("   ·   ").Append(Words.T("npc.delta", deltaRows, deltaRemoved));
                }

                if (_dirty) text.Append("   ·   ").Append(Words.T("common.unsaved"));
                if (_loadError != null) text.Append("   ·   ").Append(Words.T("npc.contentUnavailable", _loadError));
                status.Text = text.ToString();
                save.IsEnabled = _dirty && _loadError == null;
                undo.IsEnabled = _dirty;
                resetAll.IsEnabled = _loadError == null && (deltaRows > 0 || deltaRemoved > 0);
                if (chosen != null) reset.IsEnabled = _loadError == null && !_officialMaps.Contains(chosen.Map) && Moved(chosen.Npc).HasValue;
            }

            void Touch()
            {
                _dirty = true;
                Show();
                Redraw();
            }

            void Open(long mapId)
            {
                drawn = mapId;
                mapField.Set(mapId);
                Redraw();
                Hint();
            }

            mapField.Chosen += place => Open(place.MapId);

            view.IsCheckedChanged += (_, _) =>
            {
                bool game = view.IsChecked == true;
                grid.View = game ? GridView.Game : GridView.Editing;
                view.Content = game ? Words.T("common.gameView") : Words.T("common.editView");
            };

            list.SelectionChanged += (_, _) =>
            {
                chosen = list.SelectedItem as Row;
                Describe(chosen);
                drop.IsEnabled = chosen != null;
                deselect.IsEnabled = chosen != null;
                dialogue.IsEnabled = chosen != null;
                criterion.IsEnabled = _loadError == null && chosen != null && !_officialMaps.Contains(chosen.Map);
                drop.IsEnabled = criterion.IsEnabled;

                // Only offer to put it back when there is something to put it back to, and when it
                // is not already there. A button that does nothing is worse than no button.
                reset.IsEnabled = _loadError == null && chosen != null && !_officialMaps.Contains(chosen.Map) && Moved(chosen.Npc).HasValue;

                if (chosen != null)
                {
                    if (chosen.Map != drawn) Open(chosen.Map);
                    facing.SelectedIndex = Math.Clamp(chosen.Facing, 0, 7);
                }

                Redraw();
                Hint();
            };

            grid.Clicked += cell =>
            {
                if (drawn == 0 || _loadError != null) return;
                if (_officialMaps.Contains(drawn) || (chosen != null && _officialMaps.Contains(chosen.Map)))
                {
                    status.Text = Words.T("npc.officialReadOnly");
                    return;
                }

                int orientation = Math.Max(facing.SelectedIndex, 0);

                if (chosen != null)
                {
                    // Moving is a remove plus an add, because the cell is part of what identifies a
                    // placement: the same NPC can stand several times on one map, and 18 of them do.
                    var old = _wanted[chosen.Key];
                    var destination = new NpcSpawnKey(drawn, chosen.Npc, cell);
                    if (!destination.Equals(chosen.Key) && _wanted.ContainsKey(destination))
                    {
                        status.Text = Words.T("npc.occupied");
                        return;
                    }
                    _wanted.Remove(chosen.Key);
                    _wanted[destination] = new NpcSpawn { MapId = drawn, NpcId = old.NpcId, Cell = cell,
                        Orientation = orientation, Criterion = old.Criterion };
                    var source = _moves.FirstOrDefault(p => p.Value.Equals(chosen.Key));
                    if (!source.Equals(default(KeyValuePair<NpcSpawnKey, NpcSpawnKey>)))
                        _moves.Remove(source.Key);
                    else source = new KeyValuePair<NpcSpawnKey, NpcSpawnKey>(chosen.Key, destination);
                    if (!source.Key.Equals(destination)) _moves[source.Key] = destination;
                    chosen = null;
                    list.SelectedItem = null;
                    drop.IsEnabled = false;
                    deselect.IsEnabled = false;
                    Touch();
                    Hint();
                    return;
                }

                if (toPlace == null) return;

                if (!TryPut(_wanted, toPlace.Id, drawn, cell, orientation))
                {
                    status.Text = Words.T("npc.occupied");
                    return;
                }
                Touch();
            };

            reset.Click += (_, _) =>
            {
                if (chosen == null || _loadError != null) return;

                var was = Moved(chosen.Npc);
                if (was == null) return;

                // Put back means exactly that: whatever this NPC's authored rows say, drop them and
                // let the measured placements stand again.
                foreach (var key in _wanted.Keys.Where(k => k.NpcId == chosen.Npc && !_officialMaps.Contains(k.MapId)).ToList())
                {
                    if (!_generated.ContainsKey(key)) _wanted.Remove(key);
                }

                foreach (var pair in _generated.Where(p => p.Key.NpcId == chosen.Npc && !_officialMaps.Contains(p.Key.MapId)))
                {
                    _wanted[pair.Key] = pair.Value;
                }
                foreach (var key in _moves.Keys.Where(k => k.NpcId == chosen.Npc).ToList()) _moves.Remove(key);

                chosen = null;
                list.SelectedItem = null;
                drop.IsEnabled = false;
                reset.IsEnabled = false;
                deselect.IsEnabled = false;
                Touch();
                Hint();
            };

            resetAll.Click += (_, _) =>
            {
                if (_loadError != null) return;
                foreach (var key in _wanted.Keys.Where(k => !_officialMaps.Contains(k.MapId)).ToList())
                    _wanted.Remove(key);
                foreach (var pair in _generated.Where(p => !_officialMaps.Contains(p.Key.MapId)))
                    _wanted[pair.Key] = pair.Value;
                _moves.Clear();

                chosen = null;
                list.SelectedItem = null;
                drop.IsEnabled = false;
                reset.IsEnabled = false;
                deselect.IsEnabled = false;
                Touch();
                Hint();
            };

            drop.Click += (_, _) =>
            {
                if (chosen == null || _loadError != null) return;

                _wanted.Remove(chosen.Key);
                chosen = null;
                list.SelectedItem = null;
                drop.IsEnabled = false;
                deselect.IsEnabled = false;
                Touch();
                Hint();
            };

            deselect.Click += (_, _) =>
            {
                chosen = null;
                toPlace = null;
                list.SelectedItem = null;
                Describe(null);
                Picker.Clear(picker);
                drop.IsEnabled = false;
                deselect.IsEnabled = false;
                Redraw();
                Hint();
            };

            search.TextChanged += (_, _) => Show(refresh: false);

            dialogue.Click += (_, _) =>
            {
                if (chosen != null) OpenDialogues?.Invoke(chosen.Npc, chosen.Map);
            };

            criterion.Click += async (_, _) =>
            {
                if (_loadError != null || chosen == null || !_wanted.TryGetValue(chosen.Key, out var before)) return;
                var key = chosen.Key;
                string? result = await CriterionEditor.Open(criterion, before.Criterion, _world);
                if (result == null || result == (before.Criterion ?? "")) return;
                _wanted[key] = new NpcSpawn { MapId = before.MapId, NpcId = before.NpcId,
                    Cell = before.Cell, Orientation = before.Orientation, Criterion = result };
                Describe(chosen);
                Touch();
            };

            undo.Click += (_, _) =>
            {
                _wanted.Clear();
                foreach (var pair in _saved) _wanted[pair.Key] = pair.Value;
                _moves.Clear();
                _dirty = false;
                chosen = null;
                list.SelectedItem = null;
                Describe(null);
                criterion.IsEnabled = false;
                drop.IsEnabled = false;
                reset.IsEnabled = false;
                deselect.IsEnabled = false;
                Show();
                Redraw();
                Hint();
            };

            save.Click += (_, _) =>
            {
                void Failed(Exception ex) => status.Text = Words.T("common.couldNotSave", ex.Message);
                try
                {
                    if (_loadError != null) throw new InvalidOperationException(_loadError);
                    foreach (var snapshot in _contentSnapshots) snapshot.EnsureUnchanged();
                    var changes = new Dictionary<NpcSpawnKey, NpcSpawn?>();
                    var tombstones = new HashSet<NpcSpawnKey>();
                    foreach (var key in _saved.Keys.Union(_wanted.Keys))
                    {
                        bool had = _saved.TryGetValue(key, out var before);
                        bool has = _wanted.TryGetValue(key, out var after);
                        if (had == has && (!had || Same(before, after))) continue;
                        if (has && (!_generated.TryGetValue(key, out var below) || !Same(below, after)))
                            changes[key] = after;
                        else
                        {
                            changes[key] = null;
                            if (!has && _generated.ContainsKey(key)) tombstones.Add(key);
                        }
                    }
                    NpcSpawnContent.SaveChanges(Paths.ContentFile(NpcSpawnContent.AuthoredFile), changes,
                        tombstones, _moves, () =>
                        {
                            foreach (var snapshot in _contentSnapshots) snapshot.EnsureUnchanged();
                        });
                    _snapshot!.Refresh();
                    _world.ReloadNpcPlacements();
                    _saved.Clear();
                    foreach (var pair in _wanted) _saved[pair.Key] = pair.Value;
                    _moves.Clear();
                    _dirty = false;
                    Show();
                    status.Text += "   ·   " + Words.T("common.saved");
                }
                catch (IOException ex) { Failed(ex); }
                catch (InvalidDataException ex) { Failed(ex); }
                catch (UnauthorizedAccessException ex) { Failed(ex); }
                catch (JsonException ex) { Failed(ex); }
                catch (InvalidOperationException ex) { Failed(ex); }
                catch (ArgumentException ex) { Failed(ex); }
            };

            var top = new WrapPanel { Margin = new Thickness(0, 0, 0, 12) };
            foreach (var control in new Control[] { save, undo, search, picker, facing, criterion, dialogue, drop, reset,
                                                    resetAll, deselect, view, status })
            {
                control.Margin = new Thickness(0, 0, 12, 6);
                if (control is not TextBox) control.VerticalAlignment = VerticalAlignment.Center;
                top.Children.Add(control);
            }

            var above = new WrapPanel();
            mapField.Margin = new Thickness(0, 0, 12, 6);
            above.Children.Add(mapField);
            above.Children.Add(Zoomer.For(grid));

            var board = new DockPanel { LastChildFill = true, Margin = new Thickness(12, 0, 0, 0) };
            DockPanel.SetDock(above, Dock.Top);
            hint.Margin = new Thickness(0, 6, 0, 8);
            DockPanel.SetDock(hint, Dock.Top);

            var key = Legend();
            key.Margin = new Thickness(0, 8, 0, 0);
            DockPanel.SetDock(key, Dock.Bottom);

            board.Children.Add(above);
            board.Children.Add(hint);
            board.Children.Add(key);
            board.Children.Add(new ScrollViewer
            {
                Content = grid,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            });

            // The list on the left with the card under it, and the map taking the rest. The map is
            // what the screen is for; the list is how you find something on it.
            var whatItIs = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,10,*") };
            Grid.SetColumn(portrait, 0);
            var cardScroll = new ScrollViewer { Content = card };
            Grid.SetColumn(cardScroll, 2);
            whatItIs.Children.Add(portrait);
            whatItIs.Children.Add(cardScroll);

            var left = new Grid { RowDefinitions = new RowDefinitions("*,10,250") };
            Grid.SetRow(list, 0);
            var cardBox = Skin.Card(whatItIs, 10);
            Grid.SetRow(cardBox, 2);
            left.Children.Add(list);
            left.Children.Add(cardBox);

            var split = new Grid { ColumnDefinitions = new ColumnDefinitions("470,8,*") };
            Grid.SetColumn(left, 0);
            Grid.SetColumn(board, 2);
            split.Children.Add(left);
            split.Children.Add(board);

            var layout = new DockPanel { LastChildFill = true };
            DockPanel.SetDock(top, Dock.Top);
            layout.Children.Add(top);
            layout.Children.Add(split);

            Show();
            Hint();
            Redraw();
            return layout;
        }

        private void Load()
        {
            _npcNames?.Dispose();
            _details?.Dispose();
            _monsters?.Dispose();
            _maps?.Dispose();
            _npcNames = new NpcCatalogue(_world.Text, _world.Complaints.Add);
            _details = new NpcDetails(_world.Text, _world.Complaints.Add);
            _monsters = new MonsterCatalogue(_world.Text, _world.Complaints.Add);
            _maps = new MapCatalogue(_world.Text, _world.Complaints.Add, _world.NpcsPerMap());

            _all = _npcNames.Ready ? _npcNames.All() : new List<NpcSummary>();
            _gfx = _monsters.Ready ? _monsters.GfxByMonster() : new Dictionary<int, int>();
            _byId = new Dictionary<int, string>();
            _looks = new Dictionary<int, string>();
            foreach (var npc in _all)
            {
                _byId[npc.Id] = npc.Name;
                _looks[npc.Id] = npc.Look;
            }

            // The two regenerable layers without the authored one on top, which is what the delta
            // is worked out against. Read separately from the merged store on purpose: the merged
            // one cannot say which rows came from where once an authored row has replaced one.
            if (!_loaded)
            {
                string authoredPath = Paths.ContentFile(NpcSpawnContent.AuthoredFile);
                string officialPath = Paths.ContentFile(NpcSpawnContent.OfficialFile);
                void Failed(Exception ex)
                {
                    _loadError = ex.Message;
                    _generated.Clear();
                    _guessed.Clear();
                    _wanted.Clear();
                    _saved.Clear();
                    _officialMaps.Clear();
                }
                try
                {
                    foreach (string path in new[] { authoredPath, officialPath, Paths.WorldNpcsJson, Paths.WorldNpcsDerivedJson })
                    {
                        if (!File.Exists(path)) throw new FileNotFoundException($"Required placement content is missing or inaccessible: {path}", path);
                        _contentSnapshots.Add(new ContentFileSnapshot(path));
                    }
                    _snapshot = _contentSnapshots[0];
                    ValidateRows(authoredPath, "spawns", "map", "cell");
                    ValidateRows(Paths.WorldNpcsJson, "npcs", "mapa", "casilla");
                    ValidateRows(Paths.WorldNpcsDerivedJson, "spawns", "map", "cell");
                    _officialMaps.UnionWith(ValidateOfficialRows(officialPath));
                    void Report(string message) => throw new InvalidDataException(message);
                    var generated = NpcSpawnContent.Load(Paths.WorldNpcsJson, null, Report,
                                                         Paths.WorldNpcsDerivedJson);
                    foreach (var pair in generated.Rows)
                    {
                        _generated[pair.Key] = pair.Value.Value;
                        if (pair.Value.From.Layer == ContentLayer.Base) _guessed.Add(pair.Key);
                    }

                    var merged = NpcSpawnContent.Load(Paths.WorldNpcsJson, authoredPath, Report,
                        Paths.WorldNpcsDerivedJson, officialPath);
                    foreach (var pair in merged.Rows) _wanted[pair.Key] = _saved[pair.Key] = pair.Value.Value;
                    foreach (var snapshot in _contentSnapshots) snapshot.EnsureUnchanged();
                }
                catch (IOException ex) { Failed(ex); }
                catch (InvalidDataException ex) { Failed(ex); }
                catch (UnauthorizedAccessException ex) { Failed(ex); }
                catch (JsonException ex) { Failed(ex); }
                catch (InvalidOperationException ex) { Failed(ex); }
                catch (KeyNotFoundException ex) { Failed(ex); }
                catch (FormatException ex) { Failed(ex); }
                catch (ArgumentException ex) { Failed(ex); }
            }

            _textRevision = _world.TextRevision;
            _loaded = true;
        }

        internal static void ValidateRows(string path, string property, string map, string cell)
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(path));
            ValidateRows(doc.RootElement.GetProperty(property), map, cell, true);
        }

        internal static HashSet<long> ValidateOfficialRows(string path)
        {
            var maps = new HashSet<long>();
            using var official = JsonDocument.Parse(File.ReadAllText(path));
            foreach (var map in official.RootElement.GetProperty("maps").EnumerateArray())
            {
                long id = map.GetProperty("map").GetInt64();
                if (id == 0) throw new InvalidDataException("An official map has no ID.");
                maps.Add(id);
                ValidateRows(map.GetProperty("spawns"), "map", "cell", false);
            }
            return maps;
        }

        private static void ValidateRows(JsonElement rows, string map, string cell, bool requireMap)
        {
            foreach (var row in rows.EnumerateArray())
            {
                if ((requireMap && (!row.TryGetProperty(map, out var mapValue) ||
                    !mapValue.TryGetInt64(out long mapId) || mapId == 0)) ||
                    !row.TryGetProperty("npc", out var npc) || !npc.TryGetInt32(out int npcId) || npcId == 0 ||
                    !row.TryGetProperty(cell, out var cellValue) || !cellValue.TryGetInt32(out _) ||
                    (row.TryGetProperty("criterion", out var criterion) && criterion.ValueKind != JsonValueKind.String) ||
                    (row.TryGetProperty("orientation", out var orientation) && !orientation.TryGetInt32(out _)) ||
                    (row.TryGetProperty("remove", out var remove) &&
                     remove.ValueKind != JsonValueKind.True && remove.ValueKind != JsonValueKind.False))
                    throw new InvalidDataException("Invalid placement row.");
            }
        }

        private int Gfx(int monsterId) => _gfx.TryGetValue(monsterId, out int id) ? id : 0;

        private static bool Same(NpcSpawn a, NpcSpawn b)
            => a.Orientation == b.Orientation &&
               string.Equals(a.Criterion ?? "", b.Criterion ?? "", StringComparison.Ordinal);

        private string LookOf(int npcId) => _looks.TryGetValue(npcId, out string? look) ? look : "";

        /// <summary>
        /// Where the captures put this NPC, when that is not where it is now.
        /// </summary>
        /// <remarks>
        /// Asked per NPC rather than per placement because a move is a remove plus an add — the
        /// cell is part of what identifies a placement — so after moving one there is no row left
        /// that knows where it came from. The measured layer does.
        /// </remarks>
        private NpcSpawnKey? Moved(int npcId)
        {
            var wasThere = new List<NpcSpawnKey>();
            foreach (var pair in _generated)
            {
                if (pair.Key.NpcId == npcId && !_officialMaps.Contains(pair.Key.MapId)) wasThere.Add(pair.Key);
            }

            if (wasThere.Count == 0) return null;

            bool allStillThere = wasThere.TrueForAll(key => _wanted.TryGetValue(key, out var current) &&
                Same(_generated[key], current));
            int nowHasRows = _wanted.Keys.Count(key => key.NpcId == npcId && !_officialMaps.Contains(key.MapId));

            return allStillThere && nowHasRows == wasThere.Count ? null : wasThere[0];
        }

        private string Name(int npcId)
            => _byId.TryGetValue(npcId, out string? name) && name.Length > 0 ? name : npcId.ToString();

        private static string Short(string name)
            => name.Length <= 14 ? name : name[..13] + "…";

        internal static bool TryPut(Dictionary<NpcSpawnKey, NpcSpawn> wanted, int npcId, long mapId, int cell, int orientation)
        {
            var key = new NpcSpawnKey(mapId, npcId, cell);
            return wanted.TryAdd(key, new NpcSpawn
            {
                MapId = mapId,
                NpcId = npcId,
                Cell = cell,
                Orientation = orientation,
            });
        }

        private List<Row> Rows()
        {
            var rows = new List<Row>(_wanted.Count);
            foreach (var pair in _wanted)
            {
                bool generated = _generated.TryGetValue(pair.Key, out var was);
                string from = !generated
                    ? Words.T("common.authored")
                    : was.Orientation != pair.Value.Orientation ? Words.T("npc.reFaced")
                    : _guessed.Contains(pair.Key) ? Words.T("common.derived")
                    : Words.T("common.measured");

                rows.Add(new Row(pair.Key, pair.Value.MapId, pair.Value.NpcId, Name(pair.Value.NpcId),
                                 pair.Value.Cell, pair.Value.Orientation, from, !generated));
            }

            rows.Sort((a, b) =>
            {
                int byMap = a.Map.CompareTo(b.Map);
                return byMap != 0 ? byMap : a.Cell.CompareTo(b.Cell);
            });

            return rows;
        }

        private static Control Legend()
        {
            var row = new WrapPanel();
            row.Children.Add(Skin.Key(Skin.MeasuredBrush, Words.T("common.measured")));
            row.Children.Add(Skin.Key(Skin.AuthoredBrush, Words.T("common.authored")));
            row.Children.Add(Skin.Key(Skin.WrongBrush, Words.T("cells.mobHere")));
            return row;
        }

        private static Control Line(Row row)
        {
            var line = new Grid { ColumnDefinitions = new ColumnDefinitions("104,58,*,50,38,110") };

            Add(line, 0, row.Map.ToString(), Skin.TextFaintBrush);
            Add(line, 1, row.Npc.ToString(), Skin.TextFaintBrush);

            var name = new TextBlock
            {
                Text = row.Name,
                Foreground = Skin.TextBrush,
                FontSize = 12.5,
                TextTrimming = TextTrimming.CharacterEllipsis,
            };
            Grid.SetColumn(name, 2);
            line.Children.Add(name);

            Add(line, 3, row.Cell.ToString(), Skin.TextBrush);
            Add(line, 4, row.Facing.ToString(), Skin.TextFaintBrush);
            Add(line, 5, row.From, row.Authored ? Skin.AuthoredBrush : Skin.MeasuredBrush);
            return line;
        }

        private static void Add(Grid line, int column, string text, IBrush colour)
        {
            var block = Skin.Fixed(text, colour);
            Grid.SetColumn(block, column);
            line.Children.Add(block);
        }
    }
}
