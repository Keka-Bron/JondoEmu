using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Sockets;
using System.Text.Json;
using System.Threading.Tasks;
using Jondo.Unity.Protocol;
using Game = Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server.Network;

namespace Jondo.Unity.Server.Managers
{
    /// <summary>
    /// What the character is wearing, and what it adds up to.
    ///
    /// The inventory itself still comes out of the capture, in ivx, and every item there carries
    /// its slot and its effects:
    ///
    ///   ivx: f3 (repeated) { f1: slot, f5 { f1: template, f2 (repeated) { f4: value, f11: effect },
    ///                                       f3: how many, f4: uid } }
    ///
    /// Slots 0 to 15 are worn — amulet, weapon, the two rings, belt, boots, hat, cloak, pet, the
    /// six dofus and the shield, one item in each — and 63 is the bag, which holds the other 593.
    ///
    /// Reading it here is what finally puts the equipment on the sheet. Until now an item could be
    /// moved into a slot and nothing happened: no damage, no resistances, not the AP and MP of an
    /// exomaged ring, not the set bonuses. The effects go into field 7 of each characteristic of
    /// the kub, which is the one the client shows as coming from equipment.
    ///
    /// Set bonuses come from ItemSets and are included in BonusesOf for both combat and owner sheets.
    /// </summary>
    public static class Equipment
    {
        /// <summary>
        /// An effect as the item declares it: the fixed value and the pair of dice.
        ///
        /// They are three numbers and not one because the protocol tells them apart. A weapon damage travels as a
        /// range, the spell a dofus gives travels as two ids, and a vitality travels as a loose number; storing
        /// only "the value" was what left weapons without damage. <see cref="EffectFields.Shape"/> decides with
        /// these three how it goes out on the wire.
        /// </summary>
        public readonly struct ItemEffect
        {
            public ItemEffect(int effect, long value, long diceNum, long diceSide, string? text = null)
            {
                Effect = effect; Value = value; DiceNum = diceNum; DiceSide = diceSide; Text = text;
            }

            public int Effect { get; }
            public long Value { get; }
            public long DiceNum { get; }
            public long DiceSide { get; }

            /// <summary>
            /// What the effects that are not a number carry: "Fabricado por: #4" (988) and the two that resemble
            /// it. The client draws them by putting this string where the #4 goes.
            /// </summary>
            public string? Text { get; }

            /// <summary>What it adds to the sheet, which is not the same as what travels.</summary>
            public long Sheet => EffectFields.SheetValue(Effect, Value, DiceNum, DiceSide);
        }

        public sealed class Item
        {
            public long Uid { get; set; }
            public int Template { get; set; }
            public int Position { get; set; }
            public int Quantity { get; set; } = 1;
            /// <summary>The effects the item declares, with their three numbers.</summary>
            public List<ItemEffect> Effects { get; } = new List<ItemEffect>();
        }

        /// <summary>The bag. Anything above the worn slots and not worn.</summary>
        public const int Bag = 63;

        /// <summary>Slots that count as being worn.</summary>
        public const int LastWornSlot = 15;

        private static Dictionary<long, Item> Items => SessionContext.State.EquipmentItems;

        public static System.Collections.Generic.IEnumerable<Item> All => Items.Values;

        /// <summary>The templates of what the character in session wears: the Almanax's «lleven equipado».</summary>
        public static List<int> WornTemplates() => Items.Values.Where(i => IsWorn(i.Position)).Select(i => i.Template).ToList();
        public static int Worn
        {
            get
            {
                int n = 0;
                foreach (var item in Items.Values) if (IsWorn(item.Position)) n++;
                return n;
            }
        }

        public static bool IsWorn(int position) => position >= 0 && position <= LastWornSlot;

        /// <summary>The weapon's slot of the sheet.</summary>
        public const int WeaponSlot = 1;

        /// <summary>Whether the character in session holds a weapon.</summary>
        public static bool HoldsWeapon => Items.Values.Any(i => i.Position == WeaponSlot);

        /// <summary>
        /// The companion's slot, past the worn ones: the client sends iuk { f3: 28 } when one is
        /// dropped on the sheet's «Compagnon». It adds nothing to the sheet, but holds one, as a worn
        /// slot does, and only a companion (super type 23).
        /// </summary>
        public const int CompanionSlot = 28;
        public const int CompanionFamily = 23;

        /// <summary>Whether a slot holds a single item: worn equipment, companions and consumables.</summary>
        public static bool HoldsOne(int position)
            => IsWorn(position) || position == CompanionSlot || position == RideCapture.ConsumableSlot;

        /// <summary>
        /// The client's item type 203, «Objeto invisible» (datos/item_types_3.6.10.11.json: super type
        /// 26, not in the encyclopedia). Ankama uses it for quest progress flags, 3,072 templates,
        /// most of them named like «[!] Quête 2453 Objet 001».
        /// </summary>
        public const int InvisibleType = 203;

        /// <summary>Whether an item type is the invisible one.</summary>
        public static bool IsInvisibleType(int type) => type == InvisibleType;

        /// <summary>
        /// Whether an item is a hidden flag (type 203). The server keeps, counts, tests (the PO criterion)
        /// and removes them like any other item, but the client has no filter of its own and would
        /// list them in the bag and the chat, which the real server never does: nothing about
        /// them goes on the wire (<see cref="InvisibleItems"/>). An unknown template is not invisible.
        /// </summary>
        public static bool IsInvisible(int gid)
            => Forgemagic.TemplateOf(gid) is { } template && IsInvisibleType(template.Type);

        /// <summary>
        /// Whether what is in a slot adds to the sheet: the worn ones, and the bonus slots past them
        /// -- a candy's boost food, a blessing (<see cref="BonusSlots"/>) --, which are worn by nobody
        /// and drawn on nobody but count all the same.
        /// </summary>
        public static bool CountsOnSheet(int position) => IsWorn(position) || BonusSlots.IsBonusSlot(position);

        /// <summary>
        /// The worn slots an item family (super type) goes in: amulet 0, weapon 1, the rings 2 and 4,
        /// belt 3, boots 5, hat 6, cloak 7, pet or mount 8, the dofus and trophies 9 to 14, shield 15
        /// -- the slots the captures' ivx carry them in. A family not here is worn nowhere.
        /// </summary>
        private static readonly Dictionary<int, int[]> SlotsOfFamily = new()
        {
            [1] = new[] { 0 }, [2] = new[] { 1 }, [3] = new[] { 2, 4 }, [4] = new[] { 3 }, [5] = new[] { 5 },
            [7] = new[] { 15 }, [10] = new[] { 6 }, [11] = new[] { 7 }, [12] = new[] { 8 },
            [DofusFamily] = new[] { 9, 10, 11, 12, 13, 14 },
            [CompanionFamily] = new[] { CompanionSlot },
        };

        /// <summary>The family of the dofus, the trophies and the prysmaradites: one of each is worn.</summary>
        public const int DofusFamily = 13;

        /// <summary>
        /// Whether the client may move an item of this template to a position. The slot is the
        /// client's number and nothing looked at it: a ring went on the head, a resource on a
        /// finger, and anything at all into a bonus slot, where nothing is ever thrown out to make
        /// room -- each counted on the sheet. A worn slot takes its own family only; a bonus slot
        /// is filled by the server (BonusItemHandler.PlaceAsync), never by a move. A position that
        /// adds nothing to the sheet -- the nets' 31 -- is left as it was.
        /// </summary>
        public static bool MayGoIn(int template, int position)
        {
            if (BonusSlots.IsBonusSlot(position)) return false;
            if (!IsWorn(position) && position != CompanionSlot) return true;

            int? family = RandomLoot.FamilyOf(Forgemagic.TemplateOf(template)?.Type ?? 0);
            // With no item types read, nothing has a family: refusing then would undress everybody.
            if (family == null) return !RandomLoot.KnowsTypes;
            return SlotsOfFamily.TryGetValue(family.Value, out var slots) && Array.IndexOf(slots, position) >= 0;
        }

        /// <summary>Whether a template is a dofus, a trophy or a prysmaradite.</summary>
        public static bool IsDofus(int template)
            => RandomLoot.FamilyOf(Forgemagic.TemplateOf(template)?.Type ?? 0) == DofusFamily;

        /// <summary>What a character is wearing, by slot, for ANY character and not only for the
        /// one playing.</summary>
        /// <remarks>
        /// <see cref="All"/> reads the session, so it only ever knew about the character at the
        /// other end of that socket. Every other place that has to draw somebody -- the character
        /// selection screen, the other players on a map, the opponent in a fight, the portraits in
        /// the launcher -- is asking about a character who is NOT the one in session, and got an
        /// empty list back: all of them were drawn wearing nothing.
        ///
        /// A position is written to CharacterItems the moment the item is moved, so the database
        /// is current. The session is still preferred when it is its own character: same answer
        /// and no query.
        /// </remarks>
        public static IReadOnlyList<(int Slot, int Template)> WornOf(long characterId)
        {
            var worn = new List<(int Slot, int Template)>();
            if (characterId == 0) return worn;

            if (characterId == SessionContext.State.CharacterId)
            {
                foreach (var item in All)
                {
                    if (IsWorn(item.Position)) worn.Add((item.Position, item.Template));
                }
                // By slot. Not because any capture asks for it -- the order they come out in has not
                // been measured -- but so that they ALWAYS come out in the same one: the session's
                // dictionary promises no order, so the same character could compose two different
                // lists between one session and another.
                worn.Sort((a, b) => a.Slot.CompareTo(b.Slot));
                return worn;
            }

            try
            {
                using var connection = new Microsoft.Data.Sqlite.SqliteConnection(
                    DatabaseManager.WorldConnectionString);
                connection.Open();

                var command = connection.CreateCommand();
                command.CommandText = "SELECT Position, Gid FROM CharacterItems " +
                                      "WHERE CharacterId = $id AND Position BETWEEN 0 AND $last " +
                                      "ORDER BY Position;";
                command.Parameters.AddWithValue("$id", characterId);
                command.Parameters.AddWithValue("$last", LastWornSlot);

                using var reader = command.ExecuteReader();
                while (reader.Read())
                {
                    if (reader.IsDBNull(0) || reader.IsDBNull(1)) continue;
                    worn.Add((reader.GetInt32(0), reader.GetInt32(1)));
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[Equipment] Could not read what {characterId} is wearing: {ex.Message}");
            }

            return worn;
        }

        /// <summary>
        /// What a character wears, read out of the database without touching anybody's session:
        /// the player card's equipment tab, for a character online or not.
        /// </summary>
        public static List<Item> WornItemsOf(long characterId)
        {
            var worn = new List<Item>();
            try
            {
                using var connection = new Microsoft.Data.Sqlite.SqliteConnection(DatabaseManager.WorldConnectionString);
                connection.Open();
                var command = connection.CreateCommand();
                command.CommandText = "SELECT Uid, Gid, Quantity, Position, Effects FROM CharacterItems " +
                                      "WHERE CharacterId = $id AND Position BETWEEN 0 AND $last ORDER BY Position;";
                command.Parameters.AddWithValue("$id", characterId);
                command.Parameters.AddWithValue("$last", LastWornSlot);
                using var reader = command.ExecuteReader();
                while (reader.Read())
                {
                    var item = new Item
                    {
                        Uid = reader.GetInt64(0),
                        Template = reader.GetInt32(1),
                        Quantity = reader.IsDBNull(2) ? 1 : reader.GetInt32(2),
                        Position = reader.GetInt32(3),
                    };
                    if (!reader.IsDBNull(4)) ReadEffects(reader.GetString(4), item);
                    worn.Add(item);
                }
            }
            catch (Exception ex)
            {
                Program.LogDebug($"[Equipment] Could not read what character {characterId} wears: {ex.Message}");
            }
            return worn;
        }

        /// <summary>
        /// Reads the character's inventory out of the database, which is where it belongs.
        ///
        /// Until now the inventory was replayed from the capture, so it was somebody else's: the
        /// items could not be moved for good, they were not the player's to keep, and every uid in
        /// them belonged to another account. This reads CharacterItems, and what the client sees
        /// is what the database says.
        /// </summary>
        public static void LoadFrom(long characterId)
        {
            Items.Clear();
            try
            {
                using var connection = new Microsoft.Data.Sqlite.SqliteConnection(
                    DatabaseManager.WorldConnectionString);
                connection.Open();

                var command = connection.CreateCommand();
                command.CommandText = "SELECT Uid, Gid, Quantity, Position, Effects " +
                                      "FROM CharacterItems WHERE CharacterId = $id;";
                command.Parameters.AddWithValue("$id", characterId);

                using var reader = command.ExecuteReader();
                while (reader.Read())
                {
                    var item = new Item
                    {
                        Uid = reader.GetInt64(0),
                        Template = reader.GetInt32(1),
                        Quantity = reader.IsDBNull(2) ? 1 : reader.GetInt32(2),
                        Position = reader.IsDBNull(3) ? Bag : reader.GetInt32(3),
                    };

                    if (!reader.IsDBNull(4)) ReadEffects(reader.GetString(4), item);

                    if (item.Uid != 0) Items[item.Uid] = item;
                }

                var doubled = RepairDoubledSlots();
                if (doubled.Count > 0)
                {
                    Console.WriteLine($"[Equipment] {doubled.Count} items were sharing a slot " +
                                      "with another; they have been sent back to the bag.");
                }
                var taxCollectors = RepairTaxCollectorPieces();
                if (taxCollectors.Count > 0)
                {
                    Console.WriteLine($"[Equipment] {taxCollectors.Count} tax collector piece(s) were worn " +
                                      "by the character; they have been sent back to the bag.");
                }

                Console.WriteLine($"[Equipment] {Items.Count} items from the database, {Worn} worn.");
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[Equipment] Could not read the inventory: {ex.Message}");
            }
        }

        /// <summary>The effects of a stored string, loose, with no item to hold them.</summary>
        public static IReadOnlyList<ItemEffect> ParseEffects(string? json)
        {
            if (string.IsNullOrEmpty(json)) return Array.Empty<ItemEffect>();

            var prestado = new Item();
            ReadEffects(json, prestado);
            return prestado.Effects;
        }

        /// <summary>
        /// An item's effects, as the database stores them.
        ///
        ///   [[effect, value, diceNum, diceSide], ...]
        ///
        /// The old two-number shape, [[effect, value]], is also accepted, which is how they were stored before
        /// it was known that the protocol distinguishes between value and dice.
        /// </summary>
        private static void ReadEffects(string json, Item item)
        {
            try
            {
                using var doc = JsonDocument.Parse(json);
                Span<long> numbers = stackalloc long[4];
                foreach (var entry in doc.RootElement.EnumerateArray())
                {
                    if (entry.ValueKind != JsonValueKind.Array) continue;

                    numbers.Clear();
                    int n = 0;
                    string? text = null;
                    foreach (var number in entry.EnumerateArray())
                    {
                        // A fifth text element: the effects that are not a number carry it, like 988,
                        // "Fabricado por".
                        if (number.ValueKind == JsonValueKind.String) { text = number.GetString(); continue; }
                        if (n >= 4) break;
                        numbers[n++] = number.TryGetInt64(out long v) ? v : 0;
                    }
                    if (n < 2) continue;

                    item.Effects.Add(new ItemEffect((int)numbers[0], numbers[1],
                                                    n > 2 ? numbers[2] : 0,
                                                    n > 3 ? numbers[3] : 0,
                                                    text));
                }
            }
            catch { }
        }

        /// <summary>
        /// Reads the inventory out of an ivx as it goes past. Kept for the capture's own inventory;
        /// <see cref="LoadFrom"/> is what the emulator uses now.
        /// </summary>
        public static void LearnFrom(byte[] ivx)
        {
            if (ivx == null || ivx.Length == 0) return;

            if (Items.Count > 0) return;   // the database rules over the capture
            var found = new Dictionary<long, Item>();
            foreach (var entry in ProtoMessage.Parse(ivx).Fields)
            {
                if (entry.FieldNumber != 3 || entry.WireType != 2) continue;

                // Position zero and not the bag, for the same reason the amulet could not be put
                // on: its slot IS zero, so proto3 leaves the field out and the item arrives with
                // no position at all. Defaulting to the bag quietly dropped the amulet — thirteen
                // effects of it — out of everything the sheet added up.
                var item = new Item { Position = 0 };
                foreach (var f in ProtoMessage.Parse(entry.BytesValue).Fields)
                {
                    if (f.FieldNumber == 1 && f.WireType == 0) item.Position = (int)f.VarIntValue;
                    else if (f.FieldNumber == 5 && f.WireType == 2) ReadBody(f.BytesValue, item);
                }
                if (item.Uid != 0) found[item.Uid] = item;
            }

            if (found.Count == 0) return;
            Items.Clear();
            foreach (var pair in found) Items[pair.Key] = pair.Value;

            Console.WriteLine($"[Equipment] {Items.Count} items read from the inventory, " +
                              $"{Worn} of them worn.");
        }

        private static void ReadBody(byte[] body, Item item)
        {
            foreach (var f in ProtoMessage.Parse(body).Fields)
            {
                if (f.FieldNumber == 1 && f.WireType == 0) item.Template = (int)f.VarIntValue;
                else if (f.FieldNumber == 4 && f.WireType == 0) item.Uid = f.VarIntValue;
                else if (f.FieldNumber == 2 && f.WireType == 2)
                {
                    long value = 0, diceNum = 0, diceSide = 0;
                    int effect = 0;
                    foreach (var g in ProtoMessage.Parse(f.BytesValue).Fields)
                    {
                        if (g.FieldNumber == 11 && g.WireType == 0) effect = (int)g.VarIntValue;
                        else if (g.FieldNumber == 4 && g.WireType == 0) value = g.VarIntValue;
                        else if (g.FieldNumber == EffectFields.AsRange && g.WireType == 2)
                        {
                            // f5 { f1: maximum, f2: minimum }: it is stored as the range it is.
                            foreach (var h in ProtoMessage.Parse(g.BytesValue).Fields)
                            {
                                if (h.WireType != 0) continue;
                                if (h.FieldNumber == 1) diceSide = h.VarIntValue;
                                else if (h.FieldNumber == 2) diceNum = h.VarIntValue;
                            }
                        }
                        else if (g.FieldNumber == EffectFields.AsDice && g.WireType == 2)
                        {
                            foreach (var h in ProtoMessage.Parse(g.BytesValue).Fields)
                            {
                                if (h.WireType != 0) continue;
                                if (h.FieldNumber == 1) value = h.VarIntValue;
                                else if (h.FieldNumber == 2) diceNum = h.VarIntValue;
                                else if (h.FieldNumber == 3) diceSide = h.VarIntValue;
                            }
                        }
                    }
                    if (effect != 0) item.Effects.Add(new ItemEffect(effect, value, diceNum, diceSide));
                }
            }
        }

        /// <summary>Moves an item, and says whether we knew about it at all.</summary>
        public static bool Move(long uid, int position)
        {
            // The session's older list follows, which some readers still go by: an equip from the
            // client moved this one and the base only, and the hammer put in the hand after
            // logging in was still in the bag there -- its hit went out as «Puñetazo».
            var legacy = GameState.GetInventoryItem(uid);
            if (legacy != null) legacy.Position = position;
            if (!Items.TryGetValue(uid, out var item)) return false;
            item.Position = position;
            return true;
        }

        /// <summary>The item with that identifier, if we have it.</summary>
        public static Item? ByUid(long uid) => Items.TryGetValue(uid, out var item) ? item : null;

        /// <summary>The item worn in a slot, or null.</summary>
        public static Item? InSlot(int position) => Items.Values.FirstOrDefault(i => i.Position == position);

        /// <summary>
        /// Removes from the in-memory inventory what has gone somewhere else -- into the haven bag chest, for
        /// instance --. If units remain, they are subtracted; if not, it disappears.
        /// </summary>
        public static void Remove(long uid, int quantity)
            => Remove(SessionContext.Current, uid, quantity);

        internal static void Remove(GameSession session, long uid, int quantity)
        {
            var items = session.State.EquipmentItems;
            if (!items.TryGetValue(uid, out var item)) return;

            if (quantity <= 0 || quantity >= item.Quantity) items.Remove(uid);
            else item.Quantity -= quantity;
        }

        /// <summary>Puts into the in-memory inventory something that comes from outside.</summary>
        public static Item Add(long uid, int template, int quantity, int position, string? effects)
        {
            if (Items.TryGetValue(uid, out var existing))
            {
                existing.Quantity += Math.Max(1, quantity);
                return existing;
            }

            var item = new Item
            {
                Uid = uid,
                Template = template,
                Quantity = Math.Max(1, quantity),
                Position = position,
            };
            if (!string.IsNullOrEmpty(effects)) ReadEffects(effects, item);

            Items[uid] = item;
            return item;
        }

        /// <summary>
        /// What already takes a slot, not counting the item about to go into it.
        ///
        /// A slot holds one thing. Moving something into a taken slot has to throw out whatever was there, and
        /// that was not done: the new position was stored and that was it, so two mounts -- or three -- both
        /// ended up in slot 8 at once. Since the look is decided by looking at who is in 8, the one ruling was
        /// always the first one found, which is why changing mount changed nothing and taking them all off did
        /// not bring the character down to the ground.
        ///
        /// The bag does not count: a thousand-odd fit there.
        /// </summary>
        public static List<Item> Occupants(int position, long exceptUid = 0)
        {
            var busy = new List<Item>();
            if (!HoldsOne(position)) return busy;

            foreach (var item in Items.Values)
            {
                if (item.Position == position && item.Uid != exceptUid) busy.Add(item);
            }
            return busy;
        }

        /// <summary>
        /// Leaves a single item per slot, and returns the ones it had to send to the bag.
        ///
        /// It is to repair what was left stored while the slot was not being emptied: whoever has three mounts
        /// on in slot 8 will not be able to take them off one by one, because the client only knows about the
        /// last. It is done when loading the inventory and written to the database, so it is paid once.
        /// </summary>
        /// <summary>
        /// Whether an item is a tax collector's equipment: the seven types of superType 69 (tunic,
        /// plate, banner, daggers, saddlebags, chests, horseshoes). The client's data gives that
        /// superType the positions 0 and 2 to 7, the numbers of the character's own slots, so the
        /// client lets them be dragged onto the character; they are only for a tax collector.
        /// </summary>
        public static bool IsTaxCollectorPiece(int template)
            => Network.TaxCollectorProtocol.SlotOfType.ContainsKey(Forgemagic.TemplateOf(template)?.Type ?? 0);

        /// <summary>A tax collector's piece worn by the character goes back to the bag, out of the worn cache.</summary>
        /// <summary>
        /// What the character wears but may not, among the items kept for somebody in particular
        /// (ItemCriteria.IsReserved): back to the bag, on entering the world, once his quests and
        /// achievements are read. A game master's piece the random loot dropped before it stopped
        /// doing so, worn by a player, stops counting here. Other criteria are asked when putting
        /// on, not again: a character keeps what he once could wear.
        /// </summary>
        public static List<Item> TakeOffReserved()
        {
            var moved = Items.Values.Where(i => IsWorn(i.Position)).Where(i =>
            {
                string criterion = DatabaseManager.GetItemTemplateCriterion(i.Template);
                return ItemCriteria.IsReserved(criterion) && !ItemCriteria.Holds(criterion);
            }).ToList();
            foreach (var item in moved)
            {
                Move(item.Uid, Bag);
                DatabaseManager.SaveItemPosition(item.Uid, Bag, SessionContext.State.CharacterId);
                RememberWorn(item.Uid, Bag, (string?)null);
                Console.WriteLine($"[Equipment] {SessionContext.State.CharacterName} may not wear item {item.Uid} " +
                                  $"(template {item.Template}); back to the bag.");
            }
            return moved;
        }

        private static List<Item> RepairTaxCollectorPieces()
        {
            var moved = Items.Values.Where(i => IsWorn(i.Position) && IsTaxCollectorPiece(i.Template)).ToList();
            foreach (var item in moved)
            {
                Move(item.Uid, Bag);
                DatabaseManager.SaveItemPosition(item.Uid, Bag, SessionContext.State.CharacterId);
                RememberWorn(item.Uid, Bag, (string?)null);
            }
            return moved;
        }

        private static List<Item> RepairDoubledSlots()
        {
            var moved = new List<Item>();
            var taken = new HashSet<int>();

            foreach (var item in Items.Values)
            {
                if (!HoldsOne(item.Position)) continue;
                if (taken.Add(item.Position)) continue;

                moved.Add(item);
            }

            foreach (var item in moved)
            {
                if (MergeIntoBag(item) != null) continue;
                Move(item.Uid, Bag);
                DatabaseManager.SaveItemPosition(item.Uid, Bag, SessionContext.State.CharacterId);
            }
            return moved;
        }

        /// <summary>
        /// What everything worn adds up to, characteristic by characteristic, with what sits in the
        /// bonus slots (<see cref="CountsOnSheet"/>). An effect that takes
        /// away counts as taking away: BonusType is -1 on those and the value it carries is
        /// positive, so adding it blind turns a penalty into a bonus.
        ///
        /// The set bonuses go in here too, on top of what each piece gives on its own. Without
        /// them the sheet was short by a fixed amount everywhere: the captured account's strength
        /// came out at 575 against the 745 the real server sends.
        /// </summary>
        public static Dictionary<int, long> Bonuses()
            => BonusesOf(Items.Values.Select(i => (i.Position, i)));

        /// <summary>
        /// The same for items placed in slots of somebody's choosing: a build's (CharacterPresets),
        /// which wears them where it says and not where they are.
        /// </summary>
        public static Dictionary<int, long> BonusesOf(IEnumerable<(int Position, Item Item)> placed)
        {
            var total = new Dictionary<int, long>();
            var wornTemplates = new List<int>();

            foreach (var (position, item) in placed)
            {
                if (!CountsOnSheet(position)) continue;
                if (IsWorn(position)) wornTemplates.Add(item.Template);

                foreach (var entry in item.Effects)
                {
                    if (!EffectTable.TryGet(entry.Effect, out var what)) continue;

                    // What adds to the sheet is not what travels: a compound effect -- a dofus's spell, a
                    // title -- names something, it does not move a characteristic.
                    long value = entry.Sheet;
                    if (value == 0) continue;

                    // Not life. Several effects point at characteristic 0 and adding them up gave
                    // the character twenty-five thousand hit points from its gear; the real kub of
                    // that same account puts nothing in field 7 of characteristic 0 at all. Life
                    // is the base plus vitality and the client works it out.
                    if (what.Characteristic == 0) continue;

                    total.TryGetValue(what.Characteristic, out long had);
                    total[what.Characteristic] = had + what.Sign * value;
                }
            }

            foreach (var (effect, value) in ItemSets.BonusesFor(wornTemplates))
            {
                if (!EffectTable.TryGet(effect, out var what)) continue;
                if (what.Characteristic == 0) continue;

                total.TryGetValue(what.Characteristic, out long had);
                total[what.Characteristic] = had + what.Sign * value;
            }

            return total;
        }
        /// <summary>
        /// Puts one item in the bag: database, memory and the client, in that order.
        /// </summary>
        /// <remarks>
        /// Here rather than in the chat-command handler it grew up in, because it is not about chat
        /// commands: quest rewards hand out items too, and 5,582 of the 6,707 rewards in the game
        /// carry one. Two copies of this would be two answers to "was the client told", and the one
        /// that forgot would show an inventory that only fills in after a relog.
        /// </remarks>
        public static Task<bool> GiveAsync(NetworkStream stream, int gid, int quantity)
            => GiveAsync(SessionContext.Current, gid, quantity);

        public static async Task<bool> GiveAsync(GameSession session, int gid, int quantity)
            => await GrantAsync(session, gid, quantity) != null;

        /// <summary>
        /// The bag's stack an item handed over joins, or null for a new one: the same template with
        /// the same effects, unless it is a pet or a piece worn, each of which is its own.
        /// </summary>
        internal static Item? StackFor(int gid, string effects, long exceptUid = 0)
        {
            if (Pets.IsPet(gid)) return null;
            var template = Forgemagic.TemplateOf(gid);
            if (template != null && RandomLoot.IsWorn(template.Type)) return null;

            string same = Forgemagic.Serialize(ParseEffects(effects));
            return Items.Values.FirstOrDefault(i => i.Uid != exceptUid && i.Position == Bag && i.Template == gid
                                                    && Forgemagic.Serialize(i.Effects) == same);
        }

        /// <summary>Returns an item to a compatible bag stack, atomically, or null when none exists.</summary>
        internal static Item? MergeIntoBag(Item item, long exceptUid = 0)
        {
            if (item.Position == Bag) return null;
            var onto = StackFor(item.Template, Forgemagic.Serialize(item.Effects), exceptUid);
            if (onto == null) return null;

            int total = checked(onto.Quantity + item.Quantity);
            long character = SessionContext.State.CharacterId;
            using var connection = new Microsoft.Data.Sqlite.SqliteConnection(DatabaseManager.WorldConnectionString);
            connection.Open();
            using var transaction = connection.BeginTransaction();
            using (var update = connection.CreateCommand())
            {
                update.Transaction = transaction;
                update.CommandText = "UPDATE CharacterItems SET Quantity = $total WHERE CharacterId = $c AND Uid = $uid " +
                                     "AND Gid = $gid AND Position = $bag AND IFNULL(Quantity, 1) = $quantity;";
                update.Parameters.AddWithValue("$total", total);
                update.Parameters.AddWithValue("$c", character);
                update.Parameters.AddWithValue("$uid", onto.Uid);
                update.Parameters.AddWithValue("$gid", item.Template);
                update.Parameters.AddWithValue("$bag", Bag);
                update.Parameters.AddWithValue("$quantity", onto.Quantity);
                if (update.ExecuteNonQuery() != 1)
                    throw new InvalidOperationException($"[Equipment] Bag stack {onto.Uid} changed before merging item {item.Uid}.");
            }
            using (var remove = connection.CreateCommand())
            {
                remove.Transaction = transaction;
                remove.CommandText = "DELETE FROM CharacterItems WHERE CharacterId = $c AND Uid = $uid " +
                                     "AND Gid = $gid AND IFNULL(Quantity, 1) = $quantity;";
                remove.Parameters.AddWithValue("$c", character);
                remove.Parameters.AddWithValue("$uid", item.Uid);
                remove.Parameters.AddWithValue("$gid", item.Template);
                remove.Parameters.AddWithValue("$quantity", item.Quantity);
                if (remove.ExecuteNonQuery() != 1)
                    throw new InvalidOperationException($"[Equipment] Item {item.Uid} changed before merging into bag stack {onto.Uid}.");
            }
            transaction.Commit();

            onto.Quantity = total;
            if (GameState.GetInventoryItem(onto.Uid) is { } legacy) legacy.Quantity = total;
            GameState.SetInventory(GameState.GetInventoryCopy().Where(i => i.Uid != item.Uid).ToList());
            Remove(item.Uid, 0);
            RememberWorn(item.Uid, Bag, item.Effects);
            return onto;
        }

        /// <summary>
        /// The same, giving back what was created instead of only whether it worked.
        /// </summary>
        /// <remarks>
        /// For the callers that have to say WHAT they handed over — the live administration API
        /// answers with the uid and the effects — and it is the same method rather than a second
        /// one so that the two can never disagree about whether the client was told.
        /// </remarks>
        public static async Task<HavenBagStore.StoredItem?> GrantAsync(GameSession session, int gid, int quantity)
        {
            using var context = SessionContext.Push(session);
            if (!DatabaseManager.TryGetItemTemplateEffects(gid, out string effects)) return null;

            // A pet comes into the world at level 0, and grows (Pets).
            if (Pets.IsPet(gid)) effects = Forgemagic.Serialize(Pets.Fresh(gid));

            // Onto the bag's stack of the same thing, as the loot goes (DatabaseManager.AddItemsToInventory):
            // six Tamiter larvae caught one by one are one stack of six, told to the client as its
            // new total (ivj, the client adds an iua's quantity to a stack it already shows). Not a
            // pet nor a piece worn, which are each their own.
            var onto = StackFor(gid, effects);
            if (onto != null && Rewrite(onto, onto.Quantity + quantity, onto.Effects))
            {
                if (!InvisibleItems.Conceal(gid, onto.Uid))
                    await session.SendAsync(new Jondo.Unity.Protocol.Game.ObjectQuantityEvent(
                        Jondo.Unity.Protocol.Game.ObjectOrigin.OriginUndefined, new(checked((int)onto.Uid), onto.Quantity), []));
                Arrived(gid);
                return new HavenBagStore.StoredItem { Uid = onto.Uid, Gid = gid, Quantity = quantity, Effects = effects };
            }

            long uid = DatabaseManager.NextItemUid();
            if (!DatabaseManager.InsertCharacterItem(uid, SessionContext.State.CharacterId, gid, quantity,
                                                     Bag, effects))
                return null;

            Add(uid, gid, quantity, Bag, effects);

            var legacy = new PlayerItem
            {
                Uid = uid,
                ItemId = gid,
                Quantity = quantity,
                Position = Bag,
                RawEffects = effects,
            };
            foreach (var effect in ParseEffects(effects))
            {
                legacy.Effects.TryGetValue(effect.Effect, out int had);
                legacy.Effects[effect.Effect] = had + (int)effect.Value;
            }
            GameState.AddInventoryItem(legacy);

            var granted = new HavenBagStore.StoredItem
            {
                Uid = uid,
                Gid = gid,
                Quantity = quantity,
                Effects = effects,
            };

            if (!InvisibleItems.Conceal(gid, uid))
                await session.SendAsync(new Jondo.Unity.Protocol.Game.ObjectAddedEvent(
                    Jondo.Unity.Protocol.Game.ObjectOrigin.OriginUndefined, InventoryMessages.FromCatalogue.InventoryItem(Items[uid])));
            Arrived(gid);
            return granted;
        }

        /// <summary>Notes the moment a template came into the bag, for an item with no date of its own.</summary>
        private static void Arrived(int gid) => SessionContext.State.ItemsArrived[gid] = DateTimeOffset.UtcNow;

        /// <summary>
        /// Creates an item in the bag, with the effects given, and tells nobody: the caller owns
        /// the wire. The database and both inventory caches get it, the way <see cref="GrantAsync"/>
        /// does it.
        /// </summary>
        public static Item? Create(int gid, int quantity, IReadOnlyList<ItemEffect> effects)
        {
            string stored = Forgemagic.Serialize(effects);
            long uid = DatabaseManager.NextItemUid();
            if (!DatabaseManager.InsertCharacterItem(uid, SessionContext.State.CharacterId, gid, quantity,
                                                     Bag, stored))
                return null;

            return CacheCreatedItem(uid, gid, quantity, Bag, effects, stored);
        }

        private static Item CacheCreatedItem(long uid, int gid, int quantity, int position,
                                             IReadOnlyList<ItemEffect> effects, string stored)
        {
            var item = Add(uid, gid, quantity, position, stored);
            var legacy = new PlayerItem
            {
                Uid = uid,
                ItemId = gid,
                Quantity = quantity,
                Position = position,
                RawEffects = stored,
            };
            foreach (var effect in effects)
            {
                if (effect.Effect <= 0) continue;
                legacy.Effects.TryGetValue(effect.Effect, out int had);
                legacy.Effects[effect.Effect] = had + (int)effect.Value;
            }
            GameState.AddInventoryItem(legacy);
            return item;
        }

        /// <summary>
        /// Rewrites how many there are of an item and what it carries -- a stack a craft adds to, an
        /// item a rune changed, a signature -- in the database and in both caches.
        /// </summary>
        public static bool Rewrite(Item item, int quantity, IReadOnlyList<ItemEffect> effects)
        {
            string stored = Forgemagic.Serialize(effects);
            if (!DatabaseManager.UpdateCharacterItem(SessionContext.State.CharacterId, item.Uid, quantity, stored))
                return false;

            ApplyCachedRewrite(item, quantity, effects, stored);
            return true;
        }

        private static void ApplyCachedRewrite(Item item, int quantity, IReadOnlyList<ItemEffect> effects, string stored)
        {
            item.Quantity = quantity;
            var copy = new List<ItemEffect>(effects);
            item.Effects.Clear();
            item.Effects.AddRange(copy);

            var legacy = GameState.GetInventoryItem(item.Uid);
            if (legacy != null)
            {
                legacy.Quantity = quantity;
                legacy.RawEffects = stored;
                legacy.Effects.Clear();
                foreach (var effect in copy)
                {
                    if (effect.Effect <= 0) continue;
                    legacy.Effects.TryGetValue(effect.Effect, out int had);
                    legacy.Effects[effect.Effect] = had + (int)effect.Value;
                }
            }
        }

        internal static void ApplySoulStoneChanges(IReadOnlyList<SoulCapture.StoneChange> changes)
        {
            foreach (var change in changes)
            {
                var original = change.Original;
                if (change.Remaining.Count == 0)
                {
                    Remove(original.Uid, original.Quantity);
                    GameState.SetInventory(GameState.GetInventoryCopy().Where(i => i.Uid != original.Uid).ToList());
                    continue;
                }

                var first = change.Remaining[0];
                ApplyCachedRewrite(original, first.Quantity, first.Effects, Forgemagic.Serialize(first.Effects));
                foreach (var part in change.Remaining.Skip(1))
                    CacheCreatedItem(part.Uid, original.Template, part.Quantity, part.Position, part.Effects,
                        Forgemagic.Serialize(part.Effects));
            }
        }

        /// <summary>
        /// One taken off a stack as an item of its own, in the bag; the stack keeps the rest. A slot
        /// holds one: equipping a ring from a stack of two put both on the finger.
        /// </summary>
        public static Item? SplitOne(Item stack)
        {
            if (stack.Quantity <= 1) return stack;
            var effects = new List<ItemEffect>(stack.Effects);
            var one = Create(stack.Template, 1, effects);
            if (one == null) return null;
            Rewrite(stack, stack.Quantity - 1, effects);
            return one;
        }


        /// <summary>
        /// The one place the worn-item cache is written.
        /// </summary>
        /// <remarks>
        /// This retains the older worn-item view for remaining legacy consumers. Combat and the
        /// owner characteristic sheet now both use <see cref="BonusesOf"/> over EquipmentItems;
        /// neither calculation depends on the older cache.
        ///
        /// It exists because there were THREE places filling that one dictionary — character
        /// selection, the inventory handler and the equipment handler — and the three disagreed
        /// about both of the things that matter:
        ///
        ///   what counts as worn   two said "0 to 62", which is the whole bag, so an item sitting
        ///                         in slot 35 counted towards combat stats until it was moved
        ///   which value           two summed the raw parameter and one summed <c>Sheet</c>. An
        ///                         item stored as [[100, 0, 2, 7]] is worth 0 by one and 7 by the
        ///                         other, so the same ring gave different stats depending on
        ///                         whether it had been re-equipped since logging in — and went
        ///                         back to the first answer on the next relog.
        ///
        /// <c>Sheet</c> is the right one: it is what <see cref="Bonuses"/> uses, so the combat
        /// sheet and the characteristic sheet finally agree about the same item.
        /// </remarks>
        public static void RememberWorn(long uid, int position, IEnumerable<ItemEffect>? effects)
        {
            if (!CountsOnSheet(position))
            {
                SessionContext.State.RemoveEquippedItem(uid);
                return;
            }

            if (effects == null)
            {
                // Worn, but nothing known about it. Leaving the cache alone beats writing an entry
                // with no stats, which would silently strip whatever the item was giving.
                return;
            }

            var worn = new EquippedItemInfo { Slot = position };
            foreach (var effect in effects)
            {
                worn.Stats.TryGetValue(effect.Effect, out int had);
                worn.Stats[effect.Effect] = had + (int)Math.Clamp(effect.Sheet, int.MinValue, int.MaxValue);
            }

            SessionContext.State.SetEquippedItem(uid, worn);
        }

        /// <summary>The same, from the effects as the database stored them.</summary>
        /// <remarks>
        /// For the two callers that run before <see cref="LoadFrom"/> has read this character's
        /// inventory — character selection is one — and therefore have a <c>PlayerItem</c> rather
        /// than an <see cref="Item"/>. It parses the raw json so that they arrive at the same
        /// numbers as everybody else instead of at the summed parameter.
        /// </remarks>
        public static void RememberWorn(long uid, int position, string? rawEffects)
            => RememberWorn(uid, position, string.IsNullOrEmpty(rawEffects) ? null : ParseEffects(rawEffects));

        /// <summary>
        /// How many of a template the character is carrying, counting every stack of it.
        /// </summary>
        /// <remarks>
        /// Every stack, because the same template can sit in several: <see cref="Add"/> merges by
        /// uid and not by template, so two arrivals of the same thing from different places are two
        /// entries. Counting only the first would tell a player who has five that they have three.
        ///
        /// Worn items count. A quest that asks for a ring the player is wearing is asking for the
        /// ring, and refusing it because it is on a finger would be a rule nobody wrote.
        /// </remarks>
        /// <summary>«Recibido el #1»: the date an item was received, in seconds, in its value.</summary>
        public const int ReceivedOn = 805;

        /// <summary>
        /// Whole days since the item of that template the character holds was received (its 805),
        /// the latest one; 0 when he holds none. One with no date at all was received before the
        /// dates were kept, so long ago.
        /// </summary>
        public static long DaysSinceReceived(int template, DateTimeOffset now) => (long)SinceReceived(template, now).TotalDays;

        /// <summary>The same in hours, «DH&gt;12,32105», and in minutes, «DM&gt;29,32113».</summary>
        public static long HoursSinceReceived(int template, DateTimeOffset now) => (long)SinceReceived(template, now).TotalHours;

        public static long MinutesSinceReceived(int template, DateTimeOffset now) => (long)SinceReceived(template, now).TotalMinutes;

        private static TimeSpan SinceReceived(int template, DateTimeOffset now)
        {
            long? latest = null;
            foreach (var item in Items.Values)
            {
                if (item.Template != template) continue;
                long seconds = item.Effects.Where(e => e.Effect == ReceivedOn).Select(e => e.Value).DefaultIfEmpty(0).Max();
                if (latest == null || seconds > latest) latest = seconds;
            }
            if (latest == null) return TimeSpan.Zero;
            var received = DateTimeOffset.FromUnixTimeSeconds(latest.Value);
            // What came in this session is as old as its arrival, even with no 805 of its own: the
            // Second Clue of «L'allégorie de la taverne» is fresh for two minutes («DM<2,18322»).
            if (SessionContext.State.ItemsArrived.TryGetValue(template, out var arrived) && arrived > received)
                received = arrived;
            return now - received;
        }

        /// <summary>
        /// How many of a template are equipped, out of the bag: the bonus slots too, where a potion's
        /// look stays -- «Nativo del signo Bworka» (13347) is what the Trool fair's restless goblin
        /// asks to see on («POE13347»).
        /// </summary>
        public static int HowManyWorn(int template)
            => Items.Values.Where(i => i.Template == template && (CountsOnSheet(i.Position) || i.Position == RideCapture.ConsumableSlot)).Sum(i => i.Quantity);

        public static int HowMany(int template)
        {
            int total = 0;
            foreach (var item in Items.Values)
            {
                if (item.Template == template) total += item.Quantity;
            }

            return total;
        }

        /// <summary>
        /// Takes a number of one template away and tells the client, or takes nothing at all.
        /// </summary>
        /// <remarks>
        /// All or nothing on purpose. A quest handover that ate three of the five ortie it wanted
        /// and then found there was no fifth would leave the player poorer and the quest where it
        /// was, so the count is checked before anything is touched.
        ///
        /// The wire half mirrors <see cref="Handlers.DestroyItemHandler"/> rather than inventing a
        /// second answer to "was the client told": a stack that goes entirely is <c>ium</c>, one
        /// that is only reduced is sent again with its new quantity. Getting that backwards leaves
        /// a phantom in the bag until the next relog.
        /// </remarks>
        /// <summary>
        /// A single ordinary item template deposited by an explicit useMarks binding.
        /// Inventory and mark commit together. A notification failure cannot erase that
        /// committed state: a new session reloads both before offering the follow-up reply.
        /// </summary>
        internal static async Task<bool> TakeAndRememberUseAsync(GameSession session, int template, int count, int mark)
        {
            using var context = SessionContext.Push(session);
            if (template <= 0 || count <= 0 || mark >= 0 || QuestFollowers.IsFollower(template) ||
                CarriedFollowers.IsCarried(template) || session.State.ElementsUsed.Contains(mark) ||
                HowMany(template) < count)
                return false;

            var taking = new List<(long Uid, int Quantity)>();
            int left = count;
            foreach (var item in Items.Values.Where(i => i.Template == template && i.Quantity > 0).ToList())
            {
                int amount = Math.Min(left, item.Quantity);
                taking.Add((item.Uid, amount));
                left -= amount;
                if (left == 0) break;
            }
            if (left != 0 || !DatabaseManager.SpendItemAndRememberUse(session.CharacterId, template, count, mark, taking))
                return false;

            // All memory changes precede the first await/packet, matching the committed DB.
            foreach (var item in taking) Remove(item.Uid, item.Quantity);
            session.State.ElementsUsed.Add(mark);
            foreach (var item in taking)
            {
                if (!Items.ContainsKey(item.Uid))
                    await session.SendAsync(new Game.ObjectDeletedEvent(checked((int)item.Uid)));
                else
                {
                    var rest = HavenBagStore.FromInventory(session.CharacterId, item.Uid);
                    if (rest != null)
                        await session.SendAsync(new Game.ObjectAddedEvent(Game.ObjectOrigin.OriginUndefined,
                            InventoryMessages.FromCatalogue.StoredItem(rest)));
                }
            }
            return true;
        }

        public static Task<bool> TakeAsync(NetworkStream stream, int template, int count)
            => TakeAsync(SessionContext.Current, template, count);

        public static Task<bool> TakeAsync(GameSession session, int template, int count)
            => TakeAsync(session, template, count, uid => session.SendAsync(new Game.ObjectDeletedEvent(checked((int)uid))),
                rest => session.SendAsync(new Game.ObjectAddedEvent(Game.ObjectOrigin.OriginUndefined, InventoryMessages.FromCatalogue.StoredItem(rest))));

        private static async Task<bool> TakeAsync(GameSession session, int template, int count, Func<long, Task> removed, Func<HavenBagStore.StoredItem, Task> reduced)
        {
            using var context = SessionContext.Push(session);
            if (count <= 0) return true;
            if (HowMany(template) < count) return false;

            long characterId = session.CharacterId;
            int left = count;

            // A copy, because the loop removes from the dictionary it would otherwise be walking.
            var stacks = new List<Item>(Items.Values);
            foreach (var item in stacks)
            {
                if (left <= 0) break;
                if (item.Template != template) continue;

                int taking = Math.Min(left, item.Quantity);
                bool whole = taking >= item.Quantity;

                if (!DatabaseManager.DestroyCharacterItem(characterId, item.Uid, taking)) return false;
                Equipment.Remove(item.Uid, taking);
                left -= taking;

                if (whole)
                {
                    await removed(item.Uid);
                    continue;
                }

                var rest = HavenBagStore.FromInventory(characterId, item.Uid);
                if (rest != null) await reduced(rest);
            }

            return left == 0;
        }
    }
}
