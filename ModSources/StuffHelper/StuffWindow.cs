using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using Il2CppCore.UILogic.Components;
using Il2CppCore.UILogic.Components.Figma;
using MelonLoader;
using StuffHelper.Core;
using UnityEngine.UIElements;
using static StuffHelper.Texts;
using static StuffHelper.Ui;

namespace StuffHelper
{
    /// <summary>The window: the current set, the resources it takes, and the way to choose another.</summary>
    internal static class StuffWindow
    {
        private const float Width = 1080f, Height = 800f, IconSize = 72f, SheetHeight = 518f;
        private const float WatchSeconds = 600f;
        private const int LongestAddress = 200, FewestItems = 4;
        private static readonly string[] Tabs = { "stuff", "craft", "search", "import" };

        private static readonly Dictionary<int, string[]> Classes = new Dictionary<int, string[]>
        {
            [1] = new[] { "Feca", "Feca", "Féca", "Кефо" }, [2] = new[] { "Osamodas", "Osamodas", "Osamodas", "Озамодас" },
            [3] = new[] { "Anutrof", "Enutrof", "Enutrof", "Кладопат" }, [4] = new[] { "Sram", "Sram", "Sram", "Рамс" },
            [5] = new[] { "Xelor", "Xelor", "Xélor", "Скелор" }, [6] = new[] { "Zurcarák", "Ecaflip", "Ecaflip", "Орлешка" },
            [7] = new[] { "Aniripsa", "Eniripsa", "Eniripsa", "Анирипса" }, [8] = new[] { "Yopuka", "Iop", "Iop", "Иоп" },
            [9] = new[] { "Ocra", "Cra", "Crâ", "Кул" }, [10] = new[] { "Sadida", "Sadida", "Sadida", "Садида" },
            [11] = new[] { "Sacrógrito", "Sacrier", "Sacrieur", "Жертвор" }, [12] = new[] { "Pandawa", "Pandawa", "Pandawa", "Пандаван" },
            [13] = new[] { "Tymador", "Rogue", "Roublard", "Бандит" }, [14] = new[] { "Zobal", "Masqueraider", "Zobal", "Маскадер" },
            [15] = new[] { "Steamer", "Foggernaut", "Steamer", "Паровик" }, [16] = new[] { "Selatrop", "Eliotrope", "Eliotrope", "Элиотроп" },
            [17] = new[] { "Hipermago", "Huppermage", "Huppermage", "Гиппермаг" }, [18] = new[] { "Uginak", "Ouginak", "Ouginak", "Угинак" },
            [20] = new[] { "Forjalanza", "Forgelance", "Forgelance", "Копейщик" },
        };

        private static WindowFigma _window;
        private static VisualElement _page, _tip;
        private static DofusLabel _say;
        private static int _tab;
        private static readonly List<DofusTab> _tabs = new List<DofusTab>();
        // What has a tip, and what the tip says.
        private static readonly List<(VisualElement Tile, Action Tell)> _tiles = new List<(VisualElement, Action)>();
        private static int _tipOf = -1;

        private static long _character;
        private static SavedStuff _stuff;
        private static bool _subRecipes, _byItem, _missingOnly = true;

        private static int _breed, _minLevel = 1, _maxLevel = Dofusbook.MaxLevel;
        private static readonly bool[] _elements = new bool[Huzounet.Tags.Length];
        private static bool _pvp;
        private static string _budget = Huzounet.Budgets[0];

        // What the last search found, and the addresses of the pages after those.
        private static readonly List<HuzStuff> _found = new List<HuzStuff>();
        private static readonly List<(int Level, int Page)> _further = new List<(int, int)>();
        private static int _search;
        private static bool _drawnOwned;
        // The empty slot an item is being chosen for, or -1; what was typed for it, and the list that follows it.
        private static int _picking = -1;
        private static string _picked;
        private static TextInput _pickField;
        private static VisualElement _pickList;
        private static ScrollView _totals;
        private const int MostPicks = 40;
        private static TextInput _idField, _minField, _maxField;

        // A copy is only looked for after the player went to Dofusbook from here, and for a while.
        private static float _watchUntil;
        private static uint _clipboardSeen;
        private static string _expectedUrl;

        public static bool IsOpen => _window != null;
        public static bool Capturing { get; private set; }

        public static void Toggle()
        {
            if (IsOpen) Close();
            else Open();
        }

        private static void Open()
        {
            try
            {
                var layer = FindLayer();
                if (layer == null) return;
                var window = new WindowFigma(true, "StuffHelper", "", true) { showCloseButton = true, name = "JondoStuffHelper" };
                window.style.position = new StyleEnum<Position>(Position.Absolute);
                window.style.width = new StyleLength(Width);
                window.style.height = new StyleLength(Height);
                float w = layer.resolvedStyle.width, h = layer.resolvedStyle.height;
                window.style.left = new StyleLength(float.IsNaN(w) || w <= 0 ? 400f : Math.Max(0f, (w - Width) / 2f));
                window.style.top = new StyleLength(float.IsNaN(h) || h <= 0 ? 140f : Math.Max(0f, (h - Height) / 2f));

                var tabs = new DofusTabGroup();
                tabs.AddToClassList("SubHeader");
                try { tabs.size = DofusTab.TabSize.large; } catch { }
                _tabs.Clear();
                for (int i = 0; i < Tabs.Length; i++)
                {
                    int index = i;
                    var tab = new DofusTab(Do(() => { _picking = -1; ShowTab(index); }), T("tab." + Tabs[i]), NoIcon());
                    _tabs.Add(tab);
                    tabs.Add(tab);
                }
                window.Add(tabs);

                _say = Label("", true);
                Pad(_say, 24f, 6f);
                window.Add(_say);

                _page = new ScrollView(ScrollViewMode.Vertical);
                _page.style.flexGrow = new StyleFloat(1f);
                Pad(_page, 24f, 8f);
                window.Add(_page);

                _tip = new VisualElement { pickingMode = PickingMode.Ignore };
                _tip.style.position = new StyleEnum<Position>(Position.Absolute);
                _tip.style.width = new StyleLength(360f);
                _tip.style.backgroundColor = new StyleColor(new UnityEngine.Color(0.07f, 0.06f, 0.05f, 0.97f));
                Pad(_tip, 14f, 10f);
                window.Add(_tip);

                layer.Add(window);
                window.BringToFront();
                KeepEvents(window);
                var close = window.header?.rightButton;
                if (close != null) close.add_Clicked(Do(Close));
                Guard(window);
                _window = window;
                Prefill();
                ShowTab(_tab);
                StuffHelperMod.AskNow();
            }
            catch (Exception ex)
            {
                MelonLogger.Warning($"[StuffHelper] The window could not be opened: {ex}");
                Close();
            }
        }

        public static void Close()
        {
            try { _window?.RemoveFromHierarchy(); } catch { }
            Capturing = false;
            _window = null;
            _page = _tip = null;
            _say = null;
            _idField = _minField = _maxField = _pickField = null;
            _pickList = null;
            _totals = null;
            _picking = -1;
            _tiles.Clear();
            Guard(null);
        }

        /// <summary>Every frame while it is open.</summary>
        public static void Tick()
        {
            ShowTip();
            Watch();
            if (_pickField != null && (_pickField.text ?? "") != _picked) ListPicks();
        }

        public static void OwnedChanged()
        {
            var own = StuffHelperMod.Owned;
            bool another = own != null && own.Character != _character;
            if (another)
            {
                _character = own.Character;
                _stuff = SavedStuff.Load(StuffHelperMod.Folder, _character);
                _picking = -1;
                _watchUntil = 0f;
                _expectedUrl = null;
                _found.Clear();
                _further.Clear();
                _search++;
                Prefill();
            }
            // These hold what the player is typing: a new count of the bag does not touch them.
            bool typing = Tabs[_tab] is "search" or "import" || _pickField != null;
            if (!typing || another || own == null || !_drawnOwned) ShowTab(_tab, true);
        }

        private static void Say(string text)
        {
            if (_say != null) _say.text = text;
        }

        private static void ShowTab(int tab, bool keepScroll = false)
        {
            _tab = tab;
            if (_page == null) return;
            // One by one: through the group, the client lights the tab after the one asked for (see AdminItemsUi).
            for (int i = 0; i < _tabs.Count; i++)
                try { _tabs[i].SetValueWithoutNotify(i == tab); } catch { }
            var scroll = _page.TryCast<ScrollView>();
            var at = scroll == null ? default : scroll.scrollOffset;
            var totalsAt = _totals == null ? default : _totals.scrollOffset;
            _totals = null;
            _tiles.Clear();
            HideTip();
            _idField = _minField = _maxField = _pickField = null;
            _pickList = null;
            _page.Clear();
            if (!keepScroll) Say("");

            _drawnOwned = StuffHelperMod.Owned != null;
            if (!_drawnOwned) _page.Add(Label(T(StuffHelperMod.Problem)));
            else if (Tabs[tab] == "search") ShowSearch();
            else if (Tabs[tab] == "import") ShowImport();
            else if (Tabs[tab] == "craft")
            {
                if (_stuff == null || _stuff.Slots.Count == 0) _page.Add(Label(T("none")));
                else ShowCraft();
            }
            else
            {
                _stuff ??= new SavedStuff();
                if (_picking >= 0) ShowPicker();
                else ShowStuff();
                if (_totals != null && keepScroll) _totals.scrollOffset = totalsAt;
            }
            if (scroll != null) scroll.scrollOffset = keepScroll ? at : default;
        }

        private static void Redraw() => ShowTab(_tab, true);

        // ─── The current set ─────────────────────────────────────────────────────────────

        /// <summary>Where each piece is. What is taken from the stock here is no longer there to craft with.</summary>
        private static Dictionary<int, Place> PlacesOf(Stock stock)
            => _stuff.Slots.OrderBy(slot => slot.Key).ToDictionary(slot => slot.Key, slot => stock.TakePiece(slot.Value));

        private static void ShowStuff()
        {
            var places = PlacesOf(StuffHelperMod.Owned.Stock());

            // As on the character sheet: the two columns of worn items, the dofus and trophies under them.
            var worn = new VisualElement();
            worn.style.width = new StyleLength(530f);
            worn.style.flexShrink = new StyleFloat(0f);
            var columns = Row();
            columns.Add(Column(places, StuffSlots.Hat, StuffSlots.Cloak, StuffSlots.Weapon, StuffSlots.Shield, StuffSlots.Pet));
            columns.Add(About(places.Values));
            columns.Add(Column(places, StuffSlots.Amulet, StuffSlots.LeftRing, StuffSlots.RightRing, StuffSlots.Belt, StuffSlots.Boots));
            worn.Add(columns);
            var dofus = Row();
            for (int slot = StuffSlots.FirstDofus; slot <= StuffSlots.LastDofus; slot++) dofus.Add(Tile(slot, places));
            worn.Add(dofus);

            var body = Row();
            body.Add(worn);
            // Only the totals scroll, beside slots that stay put.
            var totals = _totals = new ScrollView(ScrollViewMode.Vertical);
            totals.style.height = new StyleLength(SheetHeight);
            totals.style.flexGrow = new StyleFloat(1f);
            totals.style.flexShrink = new StyleFloat(1f);
            totals.style.backgroundColor = new StyleColor(new UnityEngine.Color(0f, 0f, 0f, 0.35f));
            Pad(totals, 16f, 10f);
            Totals(totals, _stuff.Slots.Values);
            body.Add(totals);
            _page.Add(body);
        }

        private static VisualElement Column(Dictionary<int, Place> places, params int[] slots)
        {
            var column = new VisualElement();
            column.style.flexShrink = new StyleFloat(0f);
            foreach (int slot in slots) column.Add(Tile(slot, places));
            return column;
        }

        /// <summary>Between the two columns: the set's name, how much of it is owned, and what can be done with it.</summary>
        private static VisualElement About(ICollection<Place> places)
        {
            var about = new VisualElement();
            about.style.flexGrow = new StyleFloat(1f);
            about.style.flexShrink = new StyleFloat(1f);
            about.style.alignItems = new StyleEnum<Align>(Align.Center);
            about.style.justifyContent = new StyleEnum<Justify>(Justify.Center);
            Pad(about, 12f, 0f);
            void Say(string text, bool bold)
            {
                var label = Label(text, bold);
                label.style.unityTextAlign = new StyleEnum<UnityEngine.TextAnchor>(UnityEngine.TextAnchor.MiddleCenter);
                about.Add(label);
            }
            Say(_stuff.Name.Length > 0 ? _stuff.Name : T("unnamed"), true);
            if (places.Count == 0)
            {
                Say(T("empty"), false);
                return about;
            }
            Say(T("owned", places.Count(p => p == Place.Worn), places.Count(p => p is Place.Bag or Place.HavenBag or Place.Bank),
                  places.Count(p => p == Place.Missing)), false);
            if (_stuff.Url != null) about.Add(Button(Do(() => Browse(_stuff.Url)), T("page"), false));
            about.Add(Button(Do(Forget), T("forget"), false));
            return about;
        }

        private static VisualElement Tile(int slot, Dictionary<int, Place> places)
        {
            bool filled = _stuff.Slots.TryGetValue(slot, out int gid);
            var tile = new VisualElement();
            tile.style.flexShrink = new StyleFloat(0f);
            tile.style.marginRight = tile.style.marginBottom = new StyleLength(10f);
            var color = filled ? ColorOf(places[slot], false) : new UnityEngine.Color(1f, 1f, 1f, 0.20f);
            Border(tile, color, 3f);
            tile.style.backgroundColor = new StyleColor(filled ? new UnityEngine.Color(color.r, color.g, color.b, 0.22f)
                                                               : new UnityEngine.Color(0f, 0f, 0f, 0.35f));
            tile.Add(filled ? Icon(gid, IconSize) : EmptySlot(slot, IconSize));
            if (filled)
            {
                Clicked(tile, () => Encyclopedia(gid));
                _tiles.Add((tile, () => TellItem(gid, places[slot])));
                tile.Add(Cross(() => Change(slot, 0)));
            }
            else Clicked(tile, () => { _picking = slot; ShowTab(_tab); });
            return tile;
        }

        /// <summary>The small cross in the corner of a slot. Its click does not reach the slot.</summary>
        private static VisualElement Cross(Action empty)
        {
            var cross = new VisualElement();
            cross.style.position = new StyleEnum<Position>(Position.Absolute);
            cross.style.top = cross.style.right = new StyleLength(0f);
            cross.style.width = cross.style.height = new StyleLength(20f);
            cross.style.alignItems = new StyleEnum<Align>(Align.Center);
            cross.style.justifyContent = new StyleEnum<Justify>(Justify.Center);
            cross.style.backgroundColor = new StyleColor(new UnityEngine.Color(0f, 0f, 0f, 0.75f));
            var mark = Label("×", true);
            mark.style.marginBottom = new StyleLength(0f);
            mark.pickingMode = PickingMode.Ignore;
            cross.Add(mark);
            Clicked(cross, empty);
            return cross;
        }

        /// <summary>Puts an item in a slot of the current set, or empties it (0), and keeps the set.</summary>
        private static void Change(int slot, int gid)
        {
            if (gid == 0) _stuff.Slots.Remove(slot);
            else _stuff.Slots[slot] = gid;
            _picking = -1;
            bool saved = Store(() => _stuff.Save(StuffHelperMod.Folder, _character));
            ShowTab(_tab, true);
            Say(saved ? "" : T("save"));
        }

        // ─── Choosing the item of an empty slot ──────────────────────────────────────────

        private static void ShowPicker()
        {
            var head = Row();
            head.style.alignItems = new StyleEnum<Align>(Align.Center);
            head.Add(EmptySlot(_picking, 48f));
            var title = Label(T("pick"), true);
            title.style.marginLeft = title.style.marginRight = new StyleLength(12f);
            head.Add(title);
            _pickField = Field("", 460f);
            _pickField.placeholderText = T("pick.hint");
            head.Add(_pickField);
            head.Add(Button(Do(() => { _picking = -1; ShowTab(_tab); }), T("pick.back"), false));
            _page.Add(head);
            _pickList = new VisualElement();
            _pickList.style.marginTop = new StyleLength(10f);
            _page.Add(_pickList);
            ListPicks();
        }

        /// <summary>What the slot takes among what is typed. The field itself is left as it is.</summary>
        private static void ListPicks()
        {
            _picked = _pickField.text ?? "";
            _pickList.Clear();
            _tiles.Clear();
            HideTip();
            var items = Catalogue.For(_picking);
            if (items == null)
            {
                _pickList.Add(Label(T("loading")));
                return;
            }
            // What another slot has cannot be worn twice, but for a ring of no set.
            bool ring = _picking is StuffSlots.LeftRing or StuffSlots.RightRing;
            var worn = _stuff.Slots.Values.ToHashSet();
            var found = ItemSearch.Find(items.Where(item => !worn.Contains(item.Gid) || ring && Catalogue.OnBothHands(item.Gid)),
                _picked, StuffHelperMod.Owned?.Level ?? Dofusbook.MaxLevel);
            var stock = StuffHelperMod.Owned?.Stock();
            int slot = _picking;
            foreach (var item in found.Take(MostPicks))
            {
                var place = stock?.PlaceOf(item.Gid) ?? Place.Missing;
                var row = Row();
                row.style.alignItems = new StyleEnum<Align>(Align.Center);
                row.style.marginBottom = new StyleLength(4f);
                row.style.backgroundColor = new StyleColor(new UnityEngine.Color(1f, 1f, 1f, 0.05f));
                Pad(row, 6f, 3f);
                row.Add(Icon(item.Gid, 40f));
                string text = T("pick.level", Catalogue.NameOf(item.Gid), item.Level);
                var name = Label(place == Place.Missing ? text : $"{text} — {Of(place)}");
                name.style.marginLeft = new StyleLength(10f);
                if (place != Place.Missing) name.style.color = new StyleColor(ColorOf(place, false));
                row.Add(name);
                Clicked(row, () => Change(slot, item.Gid));
                _tiles.Add((row, () => TellItem(item.Gid, place)));
                _pickList.Add(row);
            }
            if (found.Count == 0) _pickList.Add(Label(T("pick.none")));
            else if (found.Count > MostPicks) _pickList.Add(Label(T("pick.more", found.Count - MostPicks)));
        }

        private static void Encyclopedia(int gid)
        {
            // What is worn always has its own page; a resource leads to the monsters that drop it, when some do.
            if (!Catalogue.IsWorn(gid) && ClientNames.OpenBestiary(gid)) return;
            if (!ClientNames.OpenEncyclopedia(gid)) Say(T("encyclopedia", Catalogue.NameOf(gid)));
        }

        private static void HideTip()
        {
            _tipOf = -1;
            if (_tip != null) _tip.style.display = new StyleEnum<DisplayStyle>(DisplayStyle.None);
        }

        /// <summary>What is under the pointer: an item with where it is, or a found set with what it gives.</summary>
        private static void ShowTip()
        {
            if (_tiles.Count == 0 || !Pointer(out var at) || !_page.worldBound.Contains(at))
            {
                if (_tipOf >= 0) HideTip();
                return;
            }
            int over = _tiles.FindIndex(tile => tile.Tile.worldBound.Contains(at));
            if (over == _tipOf) return;
            HideTip();
            if (over < 0) return;

            var (element, tell) = _tiles[over];
            _tipOf = over;
            _tip.Clear();
            tell();
            Rect(element, out float left, out float top);
            _tip.style.left = new StyleLength(Math.Min(left, Width - 380f));
            _tip.style.top = new StyleLength(top);
            _tip.style.display = new StyleEnum<DisplayStyle>(DisplayStyle.Flex);
        }

        private static void TellItem(int gid, Place place)
        {
            _tip.Add(Label(Catalogue.NameOf(gid), true));
            var where = Label(Of(place), true);
            where.style.color = new StyleColor(ColorOf(place, false));
            _tip.Add(where);
            foreach (var line in Catalogue.EffectsOf(gid)) _tip.Add(Effect(line));
        }

        private static void Totals(VisualElement into, IEnumerable<int> gids)
        {
            into.Add(Label(T("totals"), true));
            foreach (var line in Catalogue.TotalsOf(gids)) into.Add(Effect(line));
        }

        /// <summary>A line of effects in the colours of the client's tooltips. Its icon is in its text.</summary>
        private static DofusLabel Effect(EffectLine line)
        {
            var label = Label(line.Text);
            if (line.Sign != 0) label.style.color = new StyleColor(line.Sign > 0 ? Bonus : Malus);
            return label;
        }

        /// <summary>The place just right of a tile, high enough for a long tip to fit.</summary>
        private static void Rect(VisualElement tile, out float left, out float top)
        {
            var bound = tile.worldBound;
            var window = _window.worldBound;
            left = bound.x + bound.width - window.x + 8f;
            top = Math.Min(bound.y - window.y, 160f);
        }

        // ─── The resources ───────────────────────────────────────────────────────────────

        private static void ShowCraft()
        {
            var options = Row();
            options.style.flexWrap = new StyleEnum<Wrap>(Wrap.Wrap);
            options.Add(Check(T("sub"), _subRecipes, () => _subRecipes = !_subRecipes));
            options.Add(Check(T("byitem"), _byItem, () => _byItem = !_byItem));
            options.Add(Check(T("missing"), _missingOnly, () => _missingOnly = !_missingOnly));
            _page.Add(options);

            var stock = StuffHelperMod.Owned.Stock();
            var places = PlacesOf(stock);
            var pieces = _stuff.Slots.OrderBy(slot => slot.Key).Where(slot => !_missingOnly || places[slot.Key] == Place.Missing).Select(slot => slot.Value);
            var plan = new CraftPlan(pieces, Catalogue.RecipeOf, stock, _subRecipes);

            if (plan.Groups.Count == 0) _page.Add(Label(T("nothing")));
            else if (_byItem)
            {
                foreach (var group in plan.Groups)
                {
                    var head = ItemRow(group.Gid, group.Quantity, null, 44f);
                    head.style.marginTop = new StyleLength(12f);
                    _page.Add(head);
                    var lines = Lines(group.Lines);
                    lines.style.marginLeft = new StyleLength(28f);
                    _page.Add(lines);
                }
            }
            else _page.Add(Lines(plan.Together()));

            if (plan.WithoutRecipe.Count == 0) return;
            var title = Label(T("norecipe"), true);
            title.style.marginTop = new StyleLength(16f);
            _page.Add(title);
            foreach (int gid in plan.WithoutRecipe) _page.Add(ItemRow(gid, 1, null, 36f));
        }

        private static VisualElement Lines(List<CraftLine> lines)
        {
            var list = Row();
            list.style.flexWrap = new StyleEnum<Wrap>(Wrap.Wrap);
            foreach (var line in lines)
            {
                var row = ItemRow(line.Gid, line.Quantity, line.Place, 36f);
                row.style.width = new StyleLength(480f);
                list.Add(row);
            }
            return list;
        }

        private static VisualElement ItemRow(int gid, int quantity, Place? place, float size)
        {
            var row = Row();
            row.style.alignItems = new StyleEnum<Align>(Align.Center);
            row.style.marginBottom = new StyleLength(4f);
            row.style.marginRight = new StyleLength(8f);
            Pad(row, 6f, 3f);
            row.Add(Icon(gid, size));
            string text = $"{quantity} × {Catalogue.NameOf(gid)}";
            var label = Label(place is Place at ? $"{text} — {Of(at)}" : text, place == null);
            label.style.marginLeft = new StyleLength(10f);
            label.style.flexShrink = new StyleFloat(1f);
            if (place is Place where)
            {
                var color = ColorOf(where, true);
                label.style.color = new StyleColor(color);
                row.style.backgroundColor = new StyleColor(new UnityEngine.Color(color.r, color.g, color.b, 0.10f));
            }
            row.Add(label);
            Clicked(row, () => Encyclopedia(gid));
            return row;
        }

        private static VisualElement Check(string text, bool on, Action change)
        {
            var row = Row();
            row.style.alignItems = new StyleEnum<Align>(Align.Center);
            row.style.marginRight = new StyleLength(26f);
            row.style.marginBottom = new StyleLength(10f);
            var box = new VisualElement();
            box.style.width = box.style.height = new StyleLength(20f);
            box.style.marginRight = new StyleLength(8f);
            Border(box, UnityEngine.Color.white, 2f);
            if (on)
            {
                var mark = new VisualElement();
                mark.style.flexGrow = new StyleFloat(1f);
                mark.style.marginLeft = mark.style.marginRight = mark.style.marginTop = mark.style.marginBottom = new StyleLength(3f);
                mark.style.backgroundColor = new StyleColor(UnityEngine.Color.white);
                box.Add(mark);
            }
            row.Add(box);
            row.Add(Label(text, on));
            Clicked(row, () => { change(); Redraw(); });
            return row;
        }

        // ─── Choosing a set ──────────────────────────────────────────────────────────────

        /// <summary>The filters as the character is: its class, twenty levels around its own, the elements it put points in.</summary>
        private static void Prefill()
        {
            var own = StuffHelperMod.Owned;
            if (own == null) return;
            _breed = own.Breed;
            (_minLevel, _maxLevel) = Dofusbook.LevelsAround(own.Level);
            _elements[0] = own.Strength > 0;
            _elements[1] = own.Intelligence > 0;
            _elements[2] = own.Chance > 0;
            _elements[3] = own.Agility > 0;
            for (int i = 4; i < _elements.Length; i++) _elements[i] = false;
        }

        private static void ShowSearch()
        {
            var library = Label(T("library"), true);
            _page.Add(library);
            var classes = Row();
            classes.style.flexWrap = new StyleEnum<Wrap>(Wrap.Wrap);
            foreach (var one in Classes)
                classes.Add(Button(Do(() => { ReadLevels(); _breed = _breed == one.Key ? 0 : one.Key; Redraw(); }), Pick(one.Value), _breed == one.Key));
            _page.Add(classes);

            var elements = Row();
            for (int i = 0; i < _elements.Length; i++)
            {
                int element = i;
                elements.Add(Button(Do(() => { ReadLevels(); _elements[element] = !_elements[element]; Redraw(); }),
                    T("tag." + Huzounet.Tags[i]), _elements[i]));
            }
            _page.Add(elements);

            var kind = Row();
            kind.style.alignItems = new StyleEnum<Align>(Align.Center);
            foreach (bool pvp in new[] { false, true })
                kind.Add(Button(Do(() => { ReadLevels(); _pvp = pvp; Redraw(); }), pvp ? "PvP" : "PvM", _pvp == pvp));
            var price = Label(T("budget"));
            price.style.marginLeft = price.style.marginRight = new StyleLength(12f);
            kind.Add(price);
            foreach (string budget in Huzounet.Budgets)
                if (Huzounet.HasBudget(Dofusbook.MaxLevel, _pvp, budget))
                    kind.Add(Button(Do(() => { ReadLevels(); _budget = budget; Redraw(); }), T("budget." + budget), _budget == budget));
            _page.Add(kind);

            var levels = Row();
            levels.style.alignItems = new StyleEnum<Align>(Align.Center);
            levels.style.marginTop = new StyleLength(8f);
            levels.Add(Label(T("levels") + "  "));
            levels.Add(_minField = Field(_minLevel.ToString(), 90f));
            levels.Add(Label("  –  "));
            levels.Add(_maxField = Field(_maxLevel.ToString(), 90f));
            _minField.isNumbersOnly = _maxField.isNumbersOnly = true;
            _page.Add(levels);

            var actions = Row();
            actions.Add(Button(Do(Search), T("search"), true));
            actions.Add(Button(Do(() => { Prefill(); Redraw(); }), T("reset"), false));
            _page.Add(actions);

            var stock = StuffHelperMod.Owned.Stock();
            foreach (var stuff in _found) _page.Add(Found(stuff, stock));
            if (_further.Count > 0) _page.Add(Button(Do(() => Fetch(_further.ToList())), T("more"), true));
        }

        /// <summary>A set found: its name, its items by colour, and the button that makes it the current one.</summary>
        private static VisualElement Found(HuzStuff stuff, Stock stock)
        {
            var gids = stuff.Items.Select(item => (item.Slot, Gid: Catalogue.Find(item))).Where(item => item.Gid != 0).ToList();
            var card = new VisualElement();
            card.style.marginTop = new StyleLength(10f);
            card.style.backgroundColor = new StyleColor(new UnityEngine.Color(1f, 1f, 1f, 0.05f));
            Pad(card, 10f, 6f);

            var head = Row();
            head.style.alignItems = new StyleEnum<Align>(Align.Center);
            head.style.justifyContent = new StyleEnum<Justify>(Justify.SpaceBetween);
            var name = Label(stuff.Name, true);
            _tiles.Add((name, () => Totals(_tip, gids.Select(item => item.Gid))));
            head.Add(name);
            head.Add(Button(Do(() => Choose(stuff)), T("choose"), true));
            card.Add(head);

            var icons = Row();
            icons.style.flexWrap = new StyleEnum<Wrap>(Wrap.Wrap);
            foreach (var (_, gid) in gids)
            {
                var place = stock.PlaceOf(gid);
                var icon = Icon(gid, 44f);
                icon.pickingMode = PickingMode.Position;
                icon.style.marginRight = new StyleLength(6f);
                Border(icon, ColorOf(place, false), 2f);
                Clicked(icon, () => Encyclopedia(gid));
                _tiles.Add((icon, () => TellItem(gid, place)));
                icons.Add(icon);
            }
            card.Add(icons);
            return card;
        }

        private static void Choose(HuzStuff found)
        {
            var stuff = new SavedStuff { Name = found.Name, Url = found.Link };
            var unknown = new List<string>();
            foreach (var item in found.Items)
            {
                int gid = Catalogue.Find(item);
                if (gid != 0) stuff.Slots[item.Slot] = gid;
                else unknown.Add(item.Name);
            }
            if (stuff.Slots.Count == 0) Say(T("import.none"));
            else Keep(stuff, unknown.Count > 0 ? T("unknown", string.Join(", ", unknown)) : "");
        }

        private static void ShowImport()
        {
            _page.Add(Label(T("byid"), true));
            var byId = Row();
            byId.style.alignItems = new StyleEnum<Align>(Align.Center);
            _idField = Field("", 560f);
            _idField.placeholderText = T("byid.hint");
            byId.Add(_idField);
            byId.Add(Button(Do(LoadById), T("byid.go"), true));
            _page.Add(byId);

            var copied = Label(T("waiting"));
            copied.style.marginTop = new StyleLength(20f);
            _page.Add(copied);
            var last = Row();
            last.Add(Button(Do(() => Import(false)), T("import"), false));
            last.Add(Button(Do(() => { ReadLevels(); Capturing = true; Say(T("key.press")); }), T("key", StuffHelperMod.Key), false));
            _page.Add(last);
        }

        private static TextInput Field(string text, float width)
        {
            var field = new TextInput();
            field.style.width = new StyleLength(width);
            field.style.marginRight = new StyleLength(10f);
            field.SetValueWithoutNotify(text);
            return field;
        }

        public static void EndCapture()
        {
            Capturing = false;
            Say("");
            Redraw();
        }

        private static void ReadLevels()
        {
            if (int.TryParse(_minField?.text, out int min)) _minLevel = Math.Clamp(min, 1, Dofusbook.MaxLevel);
            if (int.TryParse(_maxField?.text, out int max)) _maxLevel = Math.Clamp(max, 1, Dofusbook.MaxLevel);
            if (_minLevel > _maxLevel) (_minLevel, _maxLevel) = (_maxLevel, _minLevel);
        }

        private static void Search()
        {
            ReadLevels();
            _found.Clear();
            Fetch(Huzounet.LevelsIn(_minLevel, _maxLevel, _pvp).Select(level => (level, 1)).ToList());
        }

        private static void Fetch(List<(int Level, int Page)> pages)
        {
            int search = ++_search;
            _further.Clear();
            var tags = Huzounet.Tags.Where((_, i) => _elements[i]).ToList();
            var urls = pages.Select(page => Huzounet.SearchUrl(_breed, page.Level, _pvp, _budget, tags, page.Page)).ToList();
            Redraw();
            Say(T("searching"));
            StuffHelperMod.Fetch(urls, answers =>
            {
                if (search != _search) return; // Another one was started since, or another character came in.
                for (int i = 0; i < answers.Count; i++)
                {
                    if (answers[i] is not { } answer) continue;
                    _found.AddRange(answer.Stuffs);
                    if (answer.More) _further.Add((pages[i].Level, pages[i].Page + 1));
                }
                if (_page == null || Tabs[_tab] != "search") return;
                ReadLevels();
                Redraw();
                Say(answers.Contains(null) ? T("search.failed") : _found.Count == 0 ? T("search.none") : T("search.found", _found.Count));
            });
        }

        private static void LoadById()
        {
            string typed = _idField?.text ?? "", url = Dofusbook.PageOf(typed);
            if (url == null)
            {
                // The page itself was pasted here in place of its address: it is still what was copied last.
                if (typed.Trim().Length > LongestAddress) Import(false);
                else Say(T("byid.bad"));
                return;
            }
            if (!Browse(url)) return;
            Await(url);
            Say(T("waiting"));
        }

        /// <summary>In the player's own browser. Not Application.OpenURL: JondoFix keeps that one for the launcher.</summary>
        private static bool Browse(string url)
        {
            try
            {
                Process.Start(new ProcessStartInfo(url) { UseShellExecute = true })?.Dispose();
                return true;
            }
            catch (Exception ex)
            {
                MelonLogger.Warning($"[StuffHelper] The browser: {ex.Message}");
                Say(T("browser"));
                return false;
            }
        }

        private static void Await(string url)
        {
            _expectedUrl = url;
            _clipboardSeen = Clipboard.Version;
            _watchUntil = UnityEngine.Time.unscaledTime + WatchSeconds;
        }

        private static void Watch()
        {
            if (UnityEngine.Time.unscaledTime >= _watchUntil || StuffHelperMod.Owned == null) return;
            if (Clipboard.Version != _clipboardSeen) Import(true);
        }

        /// <param name="watching">A copy just noticed: it is left alone unless it is a page of Dofusbook or holds a set.</param>
        private static void Import(bool watching)
        {
            uint version = Clipboard.Version;
            if (!Clipboard.TryRead(out string html, out string text))
            {
                if (!watching) Say(T("import.busy"));
                return;
            }
            _clipboardSeen = version;
            string source = Dofusbook.SourceOf(html);
            var catalogue = Catalogue.Wearable();
            if (catalogue == null)
            {
                Say(T("loading"));
                return;
            }
            var found = Dofusbook.ItemNames(html, text, catalogue.Keys).Select(name => catalogue[name]).ToList();
            // Not every browser says where a copy comes from.
            if (watching && source == null && found.Count < FewestItems) return;
            MelonLogger.Msg($"[StuffHelper] Clipboard: {html.Length} characters of page, {text.Length} of text, {found.Count} items named.");
            if (found.Count == 0)
            {
                Say(T("import.none"));
                return;
            }

            string url = Dofusbook.StuffId(source) != null ? source : _expectedUrl ?? Dofusbook.LinkIn(text);
            string title = Dofusbook.TitleIn(text);
            var stuff = new SavedStuff { Url = url, Name = title.Length > 0 ? title : Dofusbook.NameOf(url) };
            var left = StuffSlots.Arrange(found, stuff.Slots, Catalogue.OnBothHands);
            Keep(stuff, left.Count > 0 ? T("left", string.Join(", ", left.Select(Catalogue.NameOf))) : "");
        }

        /// <summary>Makes a set the character's current one and shows it.</summary>
        private static void Keep(SavedStuff stuff, string remark)
        {
            _stuff = stuff;
            _picking = -1;
            _watchUntil = 0f;
            _expectedUrl = null;
            bool saved = Store(() => stuff.Save(StuffHelperMod.Folder, _character));
            ShowTab(0);
            Say(string.Join(" ", new[] { T("imported", stuff.Slots.Count), remark, saved ? "" : T("save") }.Where(part => part.Length > 0)));
        }

        private static void Forget()
        {
            _stuff = null;
            bool saved = Store(() => SavedStuff.Forget(StuffHelperMod.Folder, _character));
            Redraw();
            if (!saved) Say(T("save"));
        }

        private static bool Store(Action write)
        {
            try
            {
                write();
                return true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                MelonLogger.Warning($"[StuffHelper] The set was not saved: {ex.Message}");
                return false;
            }
        }
    }
}
