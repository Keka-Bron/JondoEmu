using System.Collections;
using Jondo.Dofus2.Data;
using Jondo.Dofus2.Protocol;
using Microsoft.Data.Sqlite;

namespace Jondo.Unity.Server.Dofus2;

/// <summary>An item as the 2.07 client's Items.d2o describes it.</summary>
internal sealed record Dofus2ItemTemplate(int Id, int TypeId, int SuperType, int Level, int Weight, int AppearanceId,
                                          IReadOnlyList<(int EffectId, int Min, int Max)> Effects)
{
    /// <summary>What a shop asks for it, in kamas (Items.d2o price).</summary>
    public int Price { get; init; }

    /// <summary>The set it belongs to (ItemSets.d2o), 0 for none.</summary>
    public int ItemSetId { get; init; }

    /// <summary>The item's effects as the client's file writes them, with their three numbers.</summary>
    public IReadOnlyList<Dofus2EffectLine> Lines { get; init; } = [];

    /// <summary>What it asks of who wears or uses it, empty for nothing.</summary>
    public string Criteria { get; init; } = "";

    public bool Usable { get; init; }
    public bool Targetable { get; init; }
    public bool TwoHanded { get; init; }

    /// <summary>How it strikes, for a weapon.</summary>
    public Dofus2WeaponStats? Weapon { get; init; }
    public int NameId { get; init; }
    public int DescriptionId { get; init; }
}

/// <summary>One effect of an item: EffectInstanceDice's diceNum, diceSide and value.</summary>
internal readonly record struct Dofus2EffectLine(int Id, int Num, int Side, int Value);

/// <summary>One stack of items a character owns: where it is and the effects it rolled.</summary>
internal sealed class Dofus2Item
{
    public long Uid { get; init; }
    public int Gid { get; init; }
    public int Quantity { get; set; }
    public int Position { get; set; } = Dofus2Items.Bag;
    public List<(int EffectId, int Value)> Effects { get; init; } = [];

    public ObjectItem ToObjectItem() => new()
    {
        Position = (uint)Position,
        ObjectGID = (uint)Gid,
        PowerRate = 0,
        OverMax = false,
        Effects = Dofus2ItemEffects.Shown(this),
        ObjectUID = (uint)Uid,
        Quantity = (uint)Quantity,
    };
}

/// <summary>
/// The 2.x items: templates from the client's Items.d2o, each character's inventory in dofus2.db (Dofus2Items, apart
/// from the 3.x inventories), where each kind of item may go, and what the equipped ones add to a character.
/// </summary>
internal static class Dofus2Items
{
    private const string Tag = "items";

    /// <summary>The bag (CharacterInventoryPositionEnum.INVENTORY_POSITION_NOT_EQUIPED).</summary>
    public const int Bag = 63;

    private static Dictionary<int, Dofus2ItemTemplate> _templates = [];
    private static readonly object Gate = Dofus2Ledger.Gate;

    /// <summary>Where each equipment super type (ItemTypes.d2o) may be worn, in the client's slot numbers.</summary>
    private static readonly Dictionary<int, int[]> Slots = new()
    {
        [1] = [0], [2] = [1], [3] = [2, 4], [4] = [3], [5] = [5], [7] = [15], [8] = [1],
        [10] = [6], [11] = [7], [12] = [8], [13] = [9, 10, 11, 12, 13, 14],
    };

    public static void Open(string clientFolder)
    {
        var common = Path.Combine(clientFolder, "data", "common");
        var superTypes = D2oFile.Open(Path.Combine(common, "ItemTypes.d2o")).ReadAll()
            .ToDictionary(t => Convert.ToInt32(t["id"]), t => Convert.ToInt32(t["superTypeId"]));
        var templates = new Dictionary<int, Dofus2ItemTemplate>();
        foreach (var item in D2oFile.Open(Path.Combine(common, "Items.d2o")).ReadAll())
        {
            int typeId = Convert.ToInt32(item["typeId"]);
            var lines = (item.GetValueOrDefault("possibleEffects") as IList ?? Array.Empty<object>())
                .Cast<Dictionary<string, object?>>()
                .Select(e => new Dofus2EffectLine(Convert.ToInt32(e["effectId"]), Convert.ToInt32(e["diceNum"]),
                    Convert.ToInt32(e["diceSide"]), Convert.ToInt32(e["value"]))).ToList();
            var effects = lines.Select(l => (l.Id, l.Num, Math.Max(l.Num, l.Side))).ToList();
            string criteria = item.GetValueOrDefault("criteria") as string ?? "";
            templates[Convert.ToInt32(item["id"])] = new Dofus2ItemTemplate(
                Convert.ToInt32(item["id"]), typeId, superTypes.GetValueOrDefault(typeId), Convert.ToInt32(item["level"]),
                Convert.ToInt32(item["realWeight"]), Convert.ToInt32(item["appearanceId"]), effects)
            {
                Price = (int)Math.Min(int.MaxValue, Math.Max(0, Convert.ToDouble(item["price"]))),
                ItemSetId = Convert.ToInt32(item.GetValueOrDefault("itemSetId") ?? 0),
                Lines = lines,
                Criteria = criteria == "null" ? "" : criteria,
                Usable = Convert.ToBoolean(item.GetValueOrDefault("usable") ?? false),
                Targetable = Convert.ToBoolean(item.GetValueOrDefault("targetable") ?? false),
                TwoHanded = Convert.ToBoolean(item.GetValueOrDefault("twoHanded") ?? false),
                Weapon = Dofus2WeaponStats.Read(item),
                NameId = Convert.ToInt32(item.GetValueOrDefault("nameId") ?? 0),
                DescriptionId = Convert.ToInt32(item.GetValueOrDefault("descriptionId") ?? 0),
            };
        }
        _templates = templates;
        _clientSkins = ReadClientSkins(clientFolder);
        Dofus2Belongings.Open(clientFolder);
        Dofus2Weapons.Open(clientFolder);
        Dofus2Log.Info(Tag, $"{templates.Count} items");
    }

    public static Dofus2ItemTemplate? Template(int gid) => _templates.GetValueOrDefault(gid);

    internal static IReadOnlyDictionary<int, Dofus2ItemTemplate> ById => _templates;

    public static bool Exists(int gid) => _templates.ContainsKey(gid);

    /// <summary>Every item the client knows.</summary>
    public static IEnumerable<Dofus2ItemTemplate> All => _templates.Values;

    /// <summary>
    /// The skin a worn item adds to the character's look. The 2.07 client leaves it out of Items.d2o for nearly
    /// everything (the server kept it), so it comes from the skins measured on the official servers
    /// (equipment_skins.json), then from item_skins.json, and from Items.d2o only where the client has one. A row of
    /// item_skins.json marked "over" goes first of all.
    /// </summary>
    public static int SkinOf(int gid)
    {
        int measured = Dofus2ItemSkins.Over(gid) ? 0 : Managers.EquipmentSkins.SkinOf(gid);
        if (measured > 0 && HasSkin(measured)) return measured;
        int listed = Dofus2ItemSkins.Of(gid);
        int skin = listed > 0 && HasSkin(listed) ? listed : Template(gid)?.AppearanceId ?? 0;
        return HasSkin(skin) ? skin : 0;
    }

    /// <summary>
    /// The skins this client can draw. A few items were measured with a newer client whose skin the 2.07 one does
    /// not have, and one missing skin makes a mounted character vanish. Null: the files are not there, so any is let through.
    /// </summary>
    private static HashSet<int>? _clientSkins;

    private static bool HasSkin(int skin) => _clientSkins?.Contains(skin) ?? true;

    /// <summary>The names in the index of the client's skins*.d2p: big-endian, its place in the last 24 bytes.</summary>
    private static HashSet<int>? ReadClientSkins(string clientFolder)
    {
        string folder = Path.Combine(clientFolder, "content", "gfx", "sprites");
        if (!Directory.Exists(folder)) return null;
        var skins = new HashSet<int>();
        foreach (string path in Directory.GetFiles(folder, "skins*.d2p"))
        {
            using var file = File.OpenRead(path);
            if (file.Length < 24) continue;
            var tail = new byte[24];
            file.Seek(-24, SeekOrigin.End);
            file.ReadExactly(tail);
            int start = System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(tail.AsSpan(8));
            int count = System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(tail.AsSpan(12));
            file.Seek(start, SeekOrigin.Begin);
            var index = new byte[file.Length - start];
            file.ReadExactly(index);
            for (int at = 0; count > 0; count--)
            {
                int length = System.Buffers.Binary.BinaryPrimitives.ReadUInt16BigEndian(index.AsSpan(at));
                string name = System.Text.Encoding.UTF8.GetString(index, at + 2, length);
                at += 2 + length + 8;
                if (int.TryParse(Path.GetFileNameWithoutExtension(name), out int id)) skins.Add(id);
            }
        }
        return skins.Count > 0 ? skins : null;
    }

    /// <summary>The slots an item may go to, empty if it is not something to wear.</summary>
    public static int[] SlotsFor(int gid) =>
        _templates.TryGetValue(gid, out var t) && Slots.TryGetValue(t.SuperType, out var slots) ? slots : [];

    // ----- storage --------------------------------------------------------------------------------------------

    private const string Tables =
        "CREATE TABLE IF NOT EXISTS Dofus2Items (Uid INTEGER PRIMARY KEY AUTOINCREMENT, " +
        "CharacterId INTEGER NOT NULL, Gid INTEGER NOT NULL, Quantity INTEGER NOT NULL, " +
        "Position INTEGER NOT NULL, Effects TEXT NOT NULL DEFAULT '');" +
        "CREATE INDEX IF NOT EXISTS Dofus2ItemsByCharacter ON Dofus2Items (CharacterId);";

    private static SqliteConnection Connect() => Dofus2Ledger.Open(Tables);

    public static Dofus2Bag Load(long characterId)
    {
        lock (Gate)
        {
            using var connection = Connect();
            using var select = connection.CreateCommand();
            select.CommandText = "SELECT Uid, Gid, Quantity, Position, Effects FROM Dofus2Items WHERE CharacterId = $id ORDER BY Uid;";
            select.Parameters.AddWithValue("$id", characterId);
            using var reader = select.ExecuteReader();
            var items = new List<Dofus2Item>();
            while (reader.Read())
            {
                items.Add(new Dofus2Item
                {
                    Uid = reader.GetInt64(0), Gid = reader.GetInt32(1), Quantity = reader.GetInt32(2),
                    Position = reader.GetInt32(3), Effects = Dofus2ItemEffects.Kept(reader.GetInt32(1), ParseEffects(reader.GetString(4))),
                });
            }
            return new Dofus2Bag(items);
        }
    }

    private static List<(int, int)> ParseEffects(string text) =>
        text.Split(',', StringSplitOptions.RemoveEmptyEntries).Select(p => p.Split(':'))
            .Where(p => p.Length == 2 && int.TryParse(p[0], out _) && int.TryParse(p[1], out _))
            .Select(p => (int.Parse(p[0]), int.Parse(p[1]))).ToList();

    private static string EffectsText(Dofus2Item item) => string.Join(',', item.Effects.Select(e => $"{e.EffectId}:{e.Value}"));

    /// <summary>Writes a new stack and gives it its uid.</summary>
    internal static Dofus2Item Insert(long characterId, int gid, int quantity, int position, List<(int, int)> effects)
    {
        lock (Gate)
        {
            using var connection = Connect();
            using var insert = connection.CreateCommand();
            insert.CommandText = "INSERT INTO Dofus2Items (CharacterId, Gid, Quantity, Position, Effects) " +
                                 "VALUES ($c, $g, $q, $p, $e); SELECT last_insert_rowid();";
            insert.Parameters.AddWithValue("$c", characterId);
            insert.Parameters.AddWithValue("$g", gid);
            insert.Parameters.AddWithValue("$q", quantity);
            insert.Parameters.AddWithValue("$p", position);
            insert.Parameters.AddWithValue("$e", string.Join(',', effects.Select(e => $"{e.Item1}:{e.Item2}")));
            long uid = (long)insert.ExecuteScalar()!;
            return new Dofus2Item { Uid = uid, Gid = gid, Quantity = quantity, Position = position, Effects = effects };
        }
    }

    /// <summary>Items taken from a stack into their own, at a new position.</summary>
    public static Dofus2Item Split(long characterId, Dofus2Item from, int position, int quantity = 1) =>
        Insert(characterId, from.Gid, quantity, position, [.. from.Effects]);

    /// <summary>
    /// One item to change by itself: out of a stack of equal ones when it lies in one, and the others stay as they
    /// were. What the client has to know of the split goes in the messages.
    /// </summary>
    public static Dofus2Item Single(long characterId, Dofus2Bag inventory, Dofus2Item item, List<NetworkMessage>? messages = null)
    {
        Dofus2Item? one = null;
        Dofus2Ledger.Together(() =>
        {
            if (item.Quantity <= 1) return;
            Dofus2Ledger.Keep(inventory);
            item.Quantity--;
            Update(item);
            one = Split(characterId, item, Bag);
            inventory.Add(one);
        });
        if (one is null) return item;
        messages?.Add(new ObjectQuantityMessage { ObjectUID = (uint)item.Uid, Quantity = (uint)item.Quantity });
        messages?.Add(new ObjectAddedMessage { Object = one.ToObjectItem() });
        return one;
    }

    public static void Update(Dofus2Item item)
    {
        lock (Gate)
        {
            using var connection = Connect();
            using var update = connection.CreateCommand();
            update.CommandText = item.Quantity > 0
                ? "UPDATE Dofus2Items SET Quantity = $q, Position = $p, Effects = $e WHERE Uid = $u;"
                : "DELETE FROM Dofus2Items WHERE Uid = $u;";
            update.Parameters.AddWithValue("$u", item.Uid);
            update.Parameters.AddWithValue("$q", item.Quantity);
            update.Parameters.AddWithValue("$p", item.Position);
            update.Parameters.AddWithValue("$e", EffectsText(item));
            update.ExecuteNonQuery();
        }
    }

    /// <summary>The whole stack is gone, whatever held it.</summary>
    public static void Consume(Dofus2Item item)
    {
        lock (Gate)
        {
            Dofus2Ledger.Keep(item);
            item.Quantity = 0;
            Update(item);
        }
    }

    // ----- giving ---------------------------------------------------------------------------------------------

    /// <summary>
    /// Puts items in a character's bag: the item's effects are rolled between their dice, and an identical stack
    /// in the bag grows instead of a new one. Returns the stack that changed and whether it is new.
    /// </summary>
    /// <param name="best">The best of each roll instead of one at random.</param>
    public static (Dofus2Item Item, bool Created)? Give(long characterId, Dofus2Bag inventory, int gid, int quantity, bool best = false)
    {
        if (quantity <= 0 || Template(gid) is not { } template) return null;
        var effects = Dofus2ItemEffects.Fresh(template, best);
        return Dofus2Ledger.Together(() =>
        {
            if (quantity == 1 && !Dofus2Captures.Fill(characterId, gid, effects)) Dofus2MountItems.Fill(characterId, gid, effects);
            return Put(characterId, inventory, gid, effects, quantity);
        });
    }

    /// <summary>Onto an identical stack of the bag, or as a new one. A write that fails leaves the bag as it was.</summary>
    private static (Dofus2Item Item, bool Created) Put(long characterId, Dofus2Bag inventory, int gid, List<(int, int)> effects, int quantity)
    {
        lock (Gate)
        {
            var same = inventory.FirstOrDefault(i => i.Gid == gid && i.Position == Bag && i.Effects.SequenceEqual(effects));
            if (same is not null)
            {
                same.Quantity += quantity;
                try { Update(same); }
                catch
                {
                    same.Quantity -= quantity;
                    throw;
                }
                return (same, false);
            }
            var item = Insert(characterId, gid, quantity, Bag, effects);
            inventory.Add(item);
            return (item, true);
        }
    }

    /// <summary>
    /// Puts items that come from another character in a bag as they are, effects and all: onto an identical stack
    /// when the bag has one. Returns the stack that changed and whether it is new.
    /// </summary>
    public static (Dofus2Item Item, bool Created) Receive(long characterId, Dofus2Bag inventory, Dofus2Item from, int quantity) =>
        Put(characterId, inventory, from.Gid, [.. from.Effects], quantity);

    public static int Weight(IEnumerable<Dofus2Item> items) =>
        items.Sum(i => (Template(i.Gid)?.Weight ?? 0) * i.Quantity);
}

/// <summary>The characteristic effects of items (Effects.d2o ids) and what a character's equipment adds up to.</summary>
internal static class Dofus2Stats
{
    // effect id -> (characteristic, sign)
    private static readonly Dictionary<int, (string Stat, int Sign)> Map = new()
    {
        [125] = ("vitality", 1), [153] = ("vitality", -1), [110] = ("vitality", 1),
        [118] = ("strength", 1), [157] = ("strength", -1),
        [126] = ("intelligence", 1), [155] = ("intelligence", -1),
        [123] = ("chance", 1), [152] = ("chance", -1),
        [119] = ("agility", 1), [154] = ("agility", -1),
        [124] = ("wisdom", 1), [156] = ("wisdom", -1),
        [111] = ("ap", 1), [168] = ("ap", -1),
        [128] = ("mp", 1), [169] = ("mp", -1),
        [117] = ("range", 1), [116] = ("range", -1),
        [174] = ("initiative", 1), [175] = ("initiative", -1),
        [176] = ("prospecting", 1), [177] = ("prospecting", -1),
        [158] = ("pods", 1), [159] = ("pods", -1),
        [112] = ("damage", 1), [145] = ("damage", -1),
        [138] = ("power", 1), [186] = ("power", -1),
        [182] = ("summons", 1),
        [115] = ("critical", 1), [171] = ("critical", -1),
        [178] = ("heal", 1), [179] = ("heal", -1),
        [210] = ("earthResist", 1), [211] = ("waterResist", 1), [212] = ("airResist", 1), [213] = ("fireResist", 1), [214] = ("neutralResist", 1),
        [215] = ("earthResist", -1), [216] = ("waterResist", -1), [217] = ("airResist", -1), [218] = ("fireResist", -1), [219] = ("neutralResist", -1),
        [240] = ("earthReduction", 1), [241] = ("waterReduction", 1), [242] = ("airReduction", 1), [243] = ("fireReduction", 1), [244] = ("neutralReduction", 1),
        [245] = ("earthReduction", -1), [246] = ("waterReduction", -1), [247] = ("airReduction", -1), [248] = ("fireReduction", -1), [249] = ("neutralReduction", -1),
        // Only against another player.
        [250] = ("pvpEarthResist", 1), [251] = ("pvpWaterResist", 1), [252] = ("pvpAirResist", 1), [253] = ("pvpFireResist", 1), [254] = ("pvpNeutralResist", 1),
        [260] = ("pvpEarthReduction", 1), [261] = ("pvpWaterReduction", 1), [262] = ("pvpAirReduction", 1), [263] = ("pvpFireReduction", 1), [264] = ("pvpNeutralReduction", 1),
        [422] = ("earthDamage", 1), [423] = ("earthDamage", -1), [424] = ("fireDamage", 1), [425] = ("fireDamage", -1), [426] = ("waterDamage", 1),
        [427] = ("waterDamage", -1), [428] = ("airDamage", 1), [429] = ("airDamage", -1), [430] = ("neutralDamage", 1), [431] = ("neutralDamage", -1),
        [752] = ("tackleEvade", 1), [754] = ("tackleEvade", -1), [753] = ("tackleBlock", 1), [755] = ("tackleBlock", -1),
        [160] = ("dodgeAp", 1), [162] = ("dodgeAp", -1), [161] = ("dodgeMp", 1), [163] = ("dodgeMp", -1),
        [410] = ("removeAp", 1), [411] = ("removeAp", -1), [412] = ("removeMp", 1), [413] = ("removeMp", -1),
        [414] = ("pushDamage", 1), [415] = ("pushDamage", -1), [416] = ("pushResist", 1), [417] = ("pushResist", -1),
        [418] = ("criticalDamage", 1), [419] = ("criticalDamage", -1), [420] = ("criticalResist", 1), [421] = ("criticalResist", -1),
        [142] = ("physicalDamage", 1), [122] = ("fumble", 1), [220] = ("reflect", 1), [225] = ("trapDamage", 1), [226] = ("trapPower", 1),
    };

    public static bool IsCharacteristic(int effectId) => Map.ContainsKey(effectId);

    /// <summary>The characteristic an effect adds to (sign 1) or takes from, or null for any other effect.</summary>
    public static (string Stat, int Sign)? StatOf(int effectId) => Map.TryGetValue(effectId, out var stat) ? stat : null;

    /// <summary>What everything a character wears adds, per characteristic.</summary>
    public static Dictionary<string, int> Of(IEnumerable<Dofus2Item> items)
    {
        var total = new Dictionary<string, int>();
        foreach (var item in items.Where(i => i.Position != Dofus2Items.Bag))
        {
            foreach (var (effectId, value) in item.Effects)
            {
                if (!Map.TryGetValue(effectId, out var stat)) continue;
                total[stat.Stat] = total.GetValueOrDefault(stat.Stat) + stat.Sign * value;
            }
        }
        foreach (var (effectId, value) in Dofus2ItemSets.BonusOf(items))
            if (Map.TryGetValue(effectId, out var stat)) total[stat.Stat] = total.GetValueOrDefault(stat.Stat) + stat.Sign * value;
        return total;
    }
}
