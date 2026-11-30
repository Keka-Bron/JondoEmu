using Jondo.Unity.Protocol.Game;
using Microsoft.Data.Sqlite;

namespace Jondo.Unity.Server.Database;

/// <summary>World storage for the general bar. Kind names belong to the database, not a wire profile.</summary>
internal static class ShortcutRows
{
    internal const string CreateTable = """
        CREATE TABLE CharacterItemShortcuts (
            CharacterId INTEGER NOT NULL, Slot INTEGER NOT NULL CHECK (Slot BETWEEN 0 AND 2147483647),
            Kind TEXT NOT NULL CHECK (Kind IN ('item','preset','spell','smiley','emote','cosmetic','outfit')),
            ItemGid INTEGER, ItemUid INTEGER, PresetUuid TEXT, SpellId INTEGER, SmileyId INTEGER,
            EmoteId INTEGER, Enable INTEGER CHECK (Enable IN (0,1)), ObjectGid INTEGER, OutfitUuid TEXT,
            PRIMARY KEY (CharacterId, Slot),
            CHECK ((ItemGid IS NOT NULL) = (Kind = 'item') AND (ItemUid IS NOT NULL) = (Kind = 'item')),
            CHECK ((PresetUuid IS NOT NULL) = (Kind = 'preset')),
            CHECK ((SpellId IS NOT NULL) = (Kind = 'spell')),
            CHECK ((SmileyId IS NOT NULL) = (Kind = 'smiley')),
            CHECK ((EmoteId IS NOT NULL) = (Kind = 'emote')),
            CHECK ((Enable IS NOT NULL) = (Kind = 'cosmetic') AND (ObjectGid IS NOT NULL) = (Kind = 'cosmetic')),
            CHECK ((OutfitUuid IS NOT NULL) = (Kind = 'outfit'))
        ) STRICT;
        """;

    internal static void Put(SqliteConnection db, SqliteTransaction? tx, long characterId, Shortcut shortcut)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(shortcut.SlotId);
        using var cmd = db.CreateCommand();
        cmd.Transaction = tx;
        (string kind, string columns, string values) = shortcut.ShortcutCase switch
        {
            ShortcutCaseShortcutObjectItem item => ("item", "ItemGid,ItemUid", Pair(item.Value.ItemGid, item.Value.ItemUid)),
            ShortcutCaseShortcutPreset preset => ("preset", "PresetUuid", One(preset.Value.PresetUuid)),
            ShortcutCaseShortcutSpell spell => ("spell", "SpellId", One(spell.Value.SpellId)),
            ShortcutCaseShortcutSmiley smiley => ("smiley", "SmileyId", One(smiley.Value.SmileyId)),
            ShortcutCaseShortcutEmote emote => ("emote", "EmoteId", One(emote.Value.EmoteId)),
            ShortcutCaseShortcutCosmeticObject cosmetic => ("cosmetic", "Enable,ObjectGid", Pair(cosmetic.Value.Enable, cosmetic.Value.ObjectGid)),
            ShortcutCaseShortcutOutfit outfit => ("outfit", "OutfitUuid", One(outfit.Value.OutfitUuid)),
            _ => throw new InvalidDataException("Cannot store an empty or unsupported shortcut.")
        };
        cmd.CommandText = $"INSERT OR REPLACE INTO CharacterItemShortcuts (CharacterId,Slot,Kind,{columns}) VALUES ($c,$s,$k,{values});";
        cmd.Parameters.AddWithValue("$c", characterId);
        cmd.Parameters.AddWithValue("$s", shortcut.SlotId);
        cmd.Parameters.AddWithValue("$k", kind);
        cmd.ExecuteNonQuery();

        string One(object value) { cmd.Parameters.AddWithValue("$v", value); return "$v"; }
        string Pair(object first, object second) { One(first); cmd.Parameters.AddWithValue("$w", second); return "$v,$w"; }
    }

    internal static SortedDictionary<int, Shortcut> Read(SqliteConnection db, long characterId, SqliteTransaction? tx = null)
    {
        using var cmd = db.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            SELECT Slot, Kind, ItemGid, ItemUid, PresetUuid, SpellId, SmileyId, EmoteId, Enable, ObjectGid, OutfitUuid
            FROM CharacterItemShortcuts WHERE CharacterId = $c ORDER BY Slot;
            """;
        cmd.Parameters.AddWithValue("$c", characterId);
        using var row = cmd.ExecuteReader();
        var slots = new SortedDictionary<int, Shortcut>();
        while (row.Read())
        {
            int slot = Int(0);
            ShortcutCase content = row.GetString(1) switch
            {
                "item" => new ShortcutCaseShortcutObjectItem(new(Int(2), Int(3))),
                "preset" => new ShortcutCaseShortcutPreset(new(row.GetString(4))),
                "spell" => new ShortcutCaseShortcutSpell(new(Int(5))),
                "smiley" => new ShortcutCaseShortcutSmiley(new(Int(6))),
                "emote" => new ShortcutCaseShortcutEmote(new(Int(7))),
                "cosmetic" => new ShortcutCaseShortcutCosmeticObject(new(row.GetBoolean(8), Int(9))),
                "outfit" => new ShortcutCaseShortcutOutfit(new(row.GetString(10))),
                var kind => throw new InvalidDataException($"Unknown shortcut kind '{kind}' for character {characterId}, slot {slot}.")
            };
            slots.Add(slot, new(slot, content));
        }
        return slots;

        int Int(int ordinal) => checked((int)row.GetInt64(ordinal));
    }
}
