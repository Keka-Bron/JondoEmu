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
}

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
        Effects = Effects.Select(e => (ObjectEffect)new ObjectEffectInteger { ActionId = (uint)e.EffectId, Value = (uint)Math.Max(0, e.Value) }).ToList(),
        ObjectUID = (uint)Uid,
        Quantity = (uint)Quantity,
    };
}

/// <summary>
/// The 2.x items: templates from the client's Items.d2o, each character's inventory in world.db (Dofus2Items, apart
/// from the 3.x inventories), where each kind of item may go, and what the equipped ones add to a character.
/// </summary>
internal static class Dofus2Items
{
    private const string Tag = "items";

    /// <summary>The bag (CharacterInventoryPositionEnum.INVENTORY_POSITION_NOT_EQUIPED).</summary>
    public const int Bag = 63;

    private static Dictionary<int, Dofus2ItemTemplate> _templates = [];
    private static readonly object Gate = new();
    private static bool _tableReady;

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
            var effects = (item.GetValueOrDefault("possibleEffects") as IList ?? Array.Empty<object>())
                .Cast<Dictionary<string, object?>>()
                .Select(e =>
                {
                    int min = Convert.ToInt32(e["diceNum"]), max = Convert.ToInt32(e["diceSide"]);
                    return (Convert.ToInt32(e["effectId"]), min, Math.Max(min, max));
                }).ToList();
            templates[Convert.ToInt32(item["id"])] = new Dofus2ItemTemplate(
                Convert.ToInt32(item["id"]), typeId, superTypes.GetValueOrDefault(typeId), Convert.ToInt32(item["level"]),
                Convert.ToInt32(item["realWeight"]), Convert.ToInt32(item["appearanceId"]), effects)
            {
                Price = (int)Math.Min(int.MaxValue, Math.Max(0, Convert.ToDouble(item["price"]))),
                ItemSetId = Convert.ToInt32(item.GetValueOrDefault("itemSetId") ?? 0),
            };
        }
        _templates = templates;
        Dofus2Log.Info(Tag, $"{templates.Count} items");
    }

    public static Dofus2ItemTemplate? Template(int gid) => _templates.GetValueOrDefault(gid);

    public static bool Exists(int gid) => _templates.ContainsKey(gid);

    /// <summary>Every item the client knows.</summary>
    public static IEnumerable<Dofus2ItemTemplate> All => _templates.Values;

    /// <summary>
    /// The skin a worn item adds to the character's look. The 2.07 client leaves it out of Items.d2o for nearly
    /// everything (the server kept it), so it comes from the skins measured on the official servers
    /// (equipment_skins.json), and from Items.d2o only where the client has one.
    /// </summary>
    public static int SkinOf(int gid)
    {
        int measured = Managers.EquipmentSkins.SkinOf(gid);
        return measured > 0 ? measured : Template(gid)?.AppearanceId ?? 0;
    }

    /// <summary>The slots an item may go to, empty if it is not something to wear.</summary>
    public static int[] SlotsFor(int gid) =>
        _templates.TryGetValue(gid, out var t) && Slots.TryGetValue(t.SuperType, out var slots) ? slots : [];

    // ----- storage --------------------------------------------------------------------------------------------

    private static SqliteConnection Connect()
    {
        var connection = new SqliteConnection(DatabaseManager.WorldConnectionString);
        connection.Open();
        if (!_tableReady)
        {
            using var create = connection.CreateCommand();
            create.CommandText = "CREATE TABLE IF NOT EXISTS Dofus2Items (Uid INTEGER PRIMARY KEY AUTOINCREMENT, " +
                                 "CharacterId INTEGER NOT NULL, Gid INTEGER NOT NULL, Quantity INTEGER NOT NULL, " +
                                 "Position INTEGER NOT NULL, Effects TEXT NOT NULL DEFAULT '');" +
                                 "CREATE INDEX IF NOT EXISTS Dofus2ItemsByCharacter ON Dofus2Items (CharacterId);";
            create.ExecuteNonQuery();
            _tableReady = true;
        }
        return connection;
    }

    public static List<Dofus2Item> Load(long characterId)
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
                    Position = reader.GetInt32(3), Effects = ParseEffects(reader.GetString(4)),
                });
            }
            return items;
        }
    }

    private static List<(int, int)> ParseEffects(string text) =>
        text.Split(',', StringSplitOptions.RemoveEmptyEntries).Select(p => p.Split(':'))
            .Where(p => p.Length == 2 && int.TryParse(p[0], out _) && int.TryParse(p[1], out _))
            .Select(p => (int.Parse(p[0]), int.Parse(p[1]))).ToList();

    private static string EffectsText(Dofus2Item item) => string.Join(',', item.Effects.Select(e => $"{e.EffectId}:{e.Value}"));

    /// <summary>Writes a new stack and gives it its uid.</summary>
    private static Dofus2Item Insert(long characterId, int gid, int quantity, int position, List<(int, int)> effects)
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

    /// <summary>One item taken from a stack into its own, at a new position.</summary>
    public static Dofus2Item Split(long characterId, Dofus2Item from, int position) =>
        Insert(characterId, from.Gid, 1, position, [.. from.Effects]);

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

    // ----- giving ---------------------------------------------------------------------------------------------

    /// <summary>
    /// Puts items in a character's bag: the item's effects are rolled between their dice, and an identical stack
    /// in the bag grows instead of a new one. Returns the stack that changed and whether it is new.
    /// </summary>
    public static (Dofus2Item Item, bool Created)? Give(long characterId, List<Dofus2Item> inventory, int gid, int quantity)
    {
        if (quantity <= 0 || Template(gid) is not { } template) return null;
        var effects = template.Effects
            .Where(e => Dofus2Stats.IsCharacteristic(e.EffectId))
            .Select(e => (e.EffectId, Random.Shared.Next(e.Min, e.Max + 1))).ToList();
        var same = inventory.FirstOrDefault(i => i.Gid == gid && i.Position == Bag && i.Effects.SequenceEqual(effects));
        if (same is not null)
        {
            same.Quantity += quantity;
            Update(same);
            return (same, false);
        }
        var item = Insert(characterId, gid, quantity, Bag, effects);
        inventory.Add(item);
        return (item, true);
    }

    /// <summary>
    /// Puts items that come from another character in a bag as they are, effects and all: onto an identical stack
    /// when the bag has one. Returns the stack that changed and whether it is new.
    /// </summary>
    public static (Dofus2Item Item, bool Created) Receive(long characterId, List<Dofus2Item> inventory, Dofus2Item from, int quantity)
    {
        var same = inventory.FirstOrDefault(i => i.Gid == from.Gid && i.Position == Bag && i.Effects.SequenceEqual(from.Effects));
        if (same is not null)
        {
            same.Quantity += quantity;
            Update(same);
            return (same, false);
        }
        var item = Insert(characterId, from.Gid, quantity, Bag, [.. from.Effects]);
        inventory.Add(item);
        return (item, true);
    }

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
        [112] = ("damage", 1), [145] = ("damage", -1),
        [138] = ("power", 1), [186] = ("power", -1),
        [182] = ("summons", 1),
        [115] = ("critical", 1), [171] = ("critical", -1),
        [178] = ("heal", 1), [179] = ("heal", -1),
    };

    public static bool IsCharacteristic(int effectId) => Map.ContainsKey(effectId);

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
        return total;
    }
}
