using System.Runtime.CompilerServices;
using Jondo.Dofus2.Protocol;
using Microsoft.Data.Sqlite;

namespace Jondo.Unity.Server.Dofus2;

/// <summary>Equipment presets: up to eight sets of what is worn, each with its symbol, put on again in one go.</summary>
internal static class Dofus2Presets
{
    private const int Most = 8;

    // The client's enums of results.
    private const int SaveOk = 1, SaveUnknown = 2, SaveTooMany = 3, DeleteOk = 1, DeleteBadId = 3;
    private const int UseOk = 1, UsePartial = 2, UseCriterion = 4, UseBadId = 5;
    private const int UpdateBadId = 2, UpdateBadPosition = 3, UpdateBadObject = 4;

    /// <summary>The worn slots a preset covers: the client shows sixteen, from the amulet to the shield.</summary>
    private const int LastSlot = 15;

    /// <summary>The item the client leaves on a preset's place in the shortcut bar, and the effect that names the preset.</summary>

    private sealed class Kept
    {
        public required int Id { get; init; }
        public int Symbol { get; set; }
        public SortedDictionary<int, (int Gid, long Uid)> Items { get; } = [];
    }

    private static readonly ConditionalWeakTable<Dofus2Player, SortedDictionary<int, Kept>> Loaded = new();

    // ----- storage --------------------------------------------------------------------------------------------

    private static SqliteConnection Open()
    {
        var connection = new SqliteConnection(DatabaseManager.WorldConnectionString);
        connection.Open();
        using var create = connection.CreateCommand();
        create.CommandText = "CREATE TABLE IF NOT EXISTS Dofus2Presets (CharacterId INTEGER NOT NULL, PresetId INTEGER NOT NULL, " +
                             "SymbolId INTEGER NOT NULL, Items TEXT NOT NULL, PRIMARY KEY (CharacterId, PresetId));";
        create.ExecuteNonQuery();
        return connection;
    }

    private static SortedDictionary<int, Kept> Of(Dofus2Player player) => Loaded.GetValue(player, p =>
    {
        var presets = new SortedDictionary<int, Kept>();
        using var connection = Open();
        using var select = connection.CreateCommand();
        select.CommandText = "SELECT PresetId, SymbolId, Items FROM Dofus2Presets WHERE CharacterId = $id;";
        select.Parameters.AddWithValue("$id", p.Character.Id);
        using var reader = select.ExecuteReader();
        while (reader.Read())
        {
            var preset = new Kept { Id = reader.GetInt32(0), Symbol = reader.GetInt32(1) };
            foreach (var item in reader.GetString(2).Split(',', StringSplitOptions.RemoveEmptyEntries))
            {
                var parts = item.Split(':');
                preset.Items[int.Parse(parts[0])] = (int.Parse(parts[1]), long.Parse(parts[2]));
            }
            presets[preset.Id] = preset;
        }
        return presets;
    });

    private static void Save(Dofus2Player player, Kept preset)
    {
        Of(player)[preset.Id] = preset;
        using var connection = Open();
        using var upsert = connection.CreateCommand();
        upsert.CommandText = "INSERT OR REPLACE INTO Dofus2Presets (CharacterId, PresetId, SymbolId, Items) VALUES ($c, $p, $s, $i);";
        upsert.Parameters.AddWithValue("$c", player.Character.Id);
        upsert.Parameters.AddWithValue("$p", preset.Id);
        upsert.Parameters.AddWithValue("$s", preset.Symbol);
        upsert.Parameters.AddWithValue("$i", string.Join(',', preset.Items.Select(i => $"{i.Key}:{i.Value.Gid}:{i.Value.Uid}")));
        upsert.ExecuteNonQuery();
    }

    // ----- what the client sees -------------------------------------------------------------------------------

    public static bool Has(Dofus2Player player, int preset) => Of(player).ContainsKey(preset);

    public static List<Preset> All(Dofus2Player player) => Of(player).Values.Select(p => Shown(player, p)).ToList();

    private static Preset Shown(Dofus2Player player, Kept preset) => new()
    {
        PresetId = (uint)preset.Id, SymbolId = (uint)preset.Symbol, Mount = false,
        Objects = preset.Items.Select(i => Shown(player, i.Key, i.Value)).ToList(),
    };

    /// <summary>An item the character no longer has goes without its number: the client fails on one it does not know.</summary>
    private static PresetItem Shown(Dofus2Player player, int position, (int Gid, long Uid) item) => new()
    {
        Position = (uint)position, ObjGid = (uint)item.Gid, ObjUid = (uint)(Find(player, item)?.Uid ?? 0),
    };

    /// <summary>The preset's item: that very one, or another alike.</summary>
    private static Dofus2Item? Find(Dofus2Player player, (int Gid, long Uid) item) =>
        player.Inventory.FirstOrDefault(i => i.Uid == item.Uid) ?? player.Inventory.FirstOrDefault(i => i.Gid == item.Gid);

    // ----- what the window asks -------------------------------------------------------------------------------

    public static Task SaveAsync(Dofus2Player player, InventoryPresetSaveMessage request)
    {
        int id = (int)request.PresetId;
        if (id is < 0 or >= Most)
            return player.Connection.SendAsync(new InventoryPresetSaveResultMessage { PresetId = request.PresetId, Code = SaveTooMany });
        var old = Of(player).GetValueOrDefault(id);
        if (old is null && !request.SaveEquipment)
            return player.Connection.SendAsync(new InventoryPresetSaveResultMessage { PresetId = request.PresetId, Code = SaveUnknown });
        var preset = new Kept { Id = id, Symbol = (int)request.SymbolId };
        if (request.SaveEquipment)
            foreach (var worn in player.Inventory.Where(i => i.Position is >= 0 and <= LastSlot)) preset.Items[worn.Position] = (worn.Gid, worn.Uid);
        else
            foreach (var (position, item) in old!.Items) preset.Items[position] = item;
        Save(player, preset);
        return player.Connection.SendAsync(
            new InventoryPresetUpdateMessage { Preset = Shown(player, preset) },
            new InventoryPresetSaveResultMessage { PresetId = request.PresetId, Code = SaveOk });
    }

    public static async Task DeleteAsync(Dofus2Player player, int id)
    {
        if (!Of(player).Remove(id))
        {
            await player.Connection.SendAsync(new InventoryPresetDeleteResultMessage { PresetId = (uint)id, Code = DeleteBadId });
            return;
        }
        using (var connection = Open())
        using (var delete = connection.CreateCommand())
        {
            delete.CommandText = "DELETE FROM Dofus2Presets WHERE CharacterId = $c AND PresetId = $p;";
            delete.Parameters.AddWithValue("$c", player.Character.Id);
            delete.Parameters.AddWithValue("$p", id);
            delete.ExecuteNonQuery();
        }
        await player.Connection.SendAsync([.. Dofus2ShortcutBars.WithoutPreset(player, id),
            new InventoryPresetDeleteResultMessage { PresetId = (uint)id, Code = DeleteOk }]);
    }

    /// <summary>One item put in a preset's slot, or taken from it (number 0).</summary>
    public static Task UpdateItemAsync(Dofus2Player player, InventoryPresetItemUpdateRequestMessage request)
    {
        int position = (int)request.Position;
        Task Refuse(uint code) => player.Connection.SendAsync(new InventoryPresetItemUpdateErrorMessage { Code = code });
        if (!Of(player).TryGetValue((int)request.PresetId, out var preset)) return Refuse(UpdateBadId);
        if (position is < 0 or > LastSlot) return Refuse(UpdateBadPosition);
        PresetItem shown;
        if (request.ObjUid == 0)
        {
            preset.Items.Remove(position);
            shown = new PresetItem { Position = request.Position };
        }
        else
        {
            if (player.Inventory.FirstOrDefault(i => i.Uid == request.ObjUid) is not { } item) return Refuse(UpdateBadObject);
            if (!Dofus2Items.SlotsFor(item.Gid).Contains(position) || preset.Items.Any(i => i.Key != position && i.Value.Gid == item.Gid))
                return Refuse(UpdateBadPosition);
            preset.Items[position] = (item.Gid, item.Uid);
            shown = Shown(player, position, preset.Items[position]);
        }
        Save(player, preset);
        return player.Connection.SendAsync(new InventoryPresetItemUpdateMessage { PresetId = request.PresetId, PresetItem = shown });
    }

    /// <summary>Puts the preset on: what it lacks in the inventory is told, and what cannot be worn stays off.</summary>
    public static async Task UseAsync(Dofus2Player player, int id)
    {
        Task Answer(uint code, List<uint>? missing = null) =>
            player.Connection.SendAsync(new InventoryPresetUseResultMessage { PresetId = (uint)id, Code = code, UnlinkedPosition = missing ?? [] });
        if (!Of(player).TryGetValue(id, out var preset))
        {
            await Answer(UseBadId);
            return;
        }
        if (!Dofus2Inventory.CanChange(player))
        {
            await player.Connection.SendAsync(Dofus2Belongings.Line(1, 91));
            await Answer(UseCriterion);
            return;
        }
        var missing = new List<uint>();
        var wanted = new Dictionary<int, Dofus2Item>();
        foreach (var (position, kept) in preset.Items)
        {
            if (Find(player, kept) is { } item) wanted[position] = item;
            else missing.Add((uint)position);
        }
        // Everything else comes off first, so that a ring may change hands.
        foreach (var worn in player.Inventory.Where(i => i.Position is >= 0 and <= LastSlot).ToList())
            if (wanted.GetValueOrDefault(worn.Position) != worn) await Dofus2Inventory.SetPositionAsync(player, worn.Uid, Dofus2Items.Bag, 1);
        bool refused = false;
        foreach (var (position, item) in wanted)
        {
            // Taking it off may have put it in another stack.
            if ((player.Inventory.Contains(item) ? item : Find(player, (item.Gid, item.Uid))) is not { } now) continue;
            if (now.Position == position) continue;
            await Dofus2Inventory.SetPositionAsync(player, now.Uid, position, 1);
            refused |= player.Inventory.All(i => i.Position != position);
        }
        await Answer(missing.Count > 0 ? UsePartial : refused ? wanted.Count > 1 ? UsePartial : (uint)UseCriterion : UseOk, missing);
    }
}
