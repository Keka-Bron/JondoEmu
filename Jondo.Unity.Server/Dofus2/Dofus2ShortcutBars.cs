using System.Runtime.CompilerServices;
using Jondo.Dofus2.Protocol;
using Microsoft.Data.Sqlite;

namespace Jondo.Unity.Server.Dofus2;

/// <summary>
/// The two shortcut bars: the general one (items, presets, emotes, smileys) and the spells'. Kept per character in
/// Dofus2Shortcuts; a class spell takes the first free place when its level comes, once. The first place is the blow's:
/// the client shows the spell 0 as the weapon held, or as the fists, and only on a bar that has it.
/// </summary>
internal static class Dofus2ShortcutBars
{
    public const int General = 0, Spells = 1;

    /// <summary>Five pages of twenty (the client's shortcut bar).</summary>
    private const int Slots = 100;

    private enum Kind { Item, Preset, Emote, Smiley, Spell }

    private readonly record struct Entry(Kind Kind, int Value, int Gid);

    private sealed class Bars
    {
        public readonly SortedDictionary<int, Entry>[] Entries = [new(), new()];
    }

    private static readonly ConditionalWeakTable<Dofus2Player, Bars> Loaded = new();

    // ----- storage --------------------------------------------------------------------------------------------

    private static SqliteConnection Open() =>
        Dofus2Ledger.Open("CREATE TABLE IF NOT EXISTS Dofus2Shortcuts (CharacterId INTEGER NOT NULL, Bar INTEGER NOT NULL, " +
                          "Slot INTEGER NOT NULL, Kind INTEGER NOT NULL, Value INTEGER NOT NULL, Gid INTEGER NOT NULL, " +
                          "PRIMARY KEY (CharacterId, Bar, Slot));");

    private static Bars Of(Dofus2Player player) => Loaded.GetValue(player, p =>
    {
        var bars = new Bars();
        using var connection = Open();
        using var select = connection.CreateCommand();
        select.CommandText = "SELECT Bar, Slot, Kind, Value, Gid FROM Dofus2Shortcuts WHERE CharacterId = $id;";
        select.Parameters.AddWithValue("$id", p.Character.Id);
        using var reader = select.ExecuteReader();
        while (reader.Read())
            bars.Entries[reader.GetInt32(0) == Spells ? Spells : General][reader.GetInt32(1)] =
                new Entry((Kind)reader.GetInt32(2), reader.GetInt32(3), reader.GetInt32(4));
        return bars;
    });

    /// <summary>Puts an entry in a slot, or empties it, here and in the database.</summary>
    private static void Put(Dofus2Player player, int bar, int slot, Entry? entry)
    {
        if (entry is { } kept) Of(player).Entries[bar][slot] = kept;
        else Of(player).Entries[bar].Remove(slot);
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = entry is null
            ? "DELETE FROM Dofus2Shortcuts WHERE CharacterId = $id AND Bar = $bar AND Slot = $slot;"
            : "INSERT OR REPLACE INTO Dofus2Shortcuts (CharacterId, Bar, Slot, Kind, Value, Gid) VALUES ($id, $bar, $slot, $kind, $value, $gid);";
        command.Parameters.AddWithValue("$id", player.Character.Id);
        command.Parameters.AddWithValue("$bar", bar);
        command.Parameters.AddWithValue("$slot", slot);
        if (entry is { } e)
        {
            command.Parameters.AddWithValue("$kind", (int)e.Kind);
            command.Parameters.AddWithValue("$value", e.Value);
            command.Parameters.AddWithValue("$gid", e.Gid);
        }
        command.ExecuteNonQuery();
    }

    // ----- to and from the client -----------------------------------------------------------------------------

    private static Shortcut Shown(Dofus2Player player, int slot, Entry entry) => entry.Kind switch
    {
        // An item that is gone stays greyed on the bar: the client draws it from its template.
        Kind.Item => new ShortcutObjectItem
        {
            Slot = (uint)slot, ItemGID = entry.Gid, ItemUID = player.Inventory.Any(i => i.Uid == entry.Value) ? entry.Value : 0,
        },
        Kind.Preset => new ShortcutObjectPreset { Slot = (uint)slot, PresetId = (uint)entry.Value },
        Kind.Emote => new ShortcutEmote { Slot = (uint)slot, EmoteId = (uint)entry.Value },
        Kind.Smiley => new ShortcutSmiley { Slot = (uint)slot, SmileyId = (uint)entry.Value },
        _ => new ShortcutSpell { Slot = (uint)slot, SpellId = (uint)entry.Value },
    };

    /// <summary>What a shortcut the client sends stands for, null when the character has no such thing.</summary>
    private static Entry? Read(Dofus2Player player, int bar, Shortcut shortcut) => (bar, shortcut) switch
    {
        (Spells, ShortcutSpell s) when Dofus2Belongings.SpellsOf(player).Contains((int)s.SpellId) || s.SpellId == Dofus2Spells.Punch
            => new Entry(Kind.Spell, (int)s.SpellId, 0),
        (General, ShortcutObjectItem i) when player.Inventory.FirstOrDefault(o => o.Uid == i.ItemUID) is { } item
            => new Entry(Kind.Item, i.ItemUID, item.Gid),
        (General, ShortcutObjectPreset p) when Dofus2Presets.Has(player, (int)p.PresetId) => new Entry(Kind.Preset, (int)p.PresetId, 0),
        (General, ShortcutEmote e) when Dofus2ItemUse.HasEmote(player, (int)e.EmoteId) => new Entry(Kind.Emote, (int)e.EmoteId, 0),
        (General, ShortcutSmiley s) => new Entry(Kind.Smiley, (int)s.SmileyId, 0),
        _ => null,
    };

    public static ShortcutBarContentMessage Content(Dofus2Player player, int bar) => new()
    {
        BarType = (uint)bar, Shortcuts = Of(player).Entries[bar].Select(e => Shown(player, e.Key, e.Value)).ToList(),
    };

    // ----- what changes them ----------------------------------------------------------------------------------

    public static Task AddAsync(Dofus2Player player, ShortcutBarAddRequestMessage request)
    {
        int bar = (int)request.BarType, slot = (int)request.Shortcut.Slot;
        if (bar is not (General or Spells) || slot is < 0 or >= Slots || Read(player, bar, request.Shortcut) is not { } entry)
            return player.Connection.SendAsync(new ShortcutBarAddErrorMessage());
        Put(player, bar, slot, entry);
        return player.Connection.SendAsync(new ShortcutBarRefreshMessage { BarType = (uint)bar, Shortcut = Shown(player, slot, entry) });
    }

    public static Task RemoveAsync(Dofus2Player player, ShortcutBarRemoveRequestMessage request)
    {
        int bar = (int)request.BarType, slot = (int)request.Slot;
        if (bar is not (General or Spells) || !Of(player).Entries[bar].ContainsKey(slot))
            return player.Connection.SendAsync(new ShortcutBarRemoveErrorMessage());
        Put(player, bar, slot, null);
        return player.Connection.SendAsync(new ShortcutBarRemovedMessage { BarType = (uint)bar, Slot = (uint)slot });
    }

    public static Task SwapAsync(Dofus2Player player, ShortcutBarSwapRequestMessage request)
    {
        int bar = (int)request.BarType, first = (int)request.FirstSlot, second = (int)request.SecondSlot;
        if (bar is not (General or Spells) || first is < 0 or >= Slots || second is < 0 or >= Slots || first == second
            || !Of(player).Entries[bar].TryGetValue(first, out var moved))
            return player.Connection.SendAsync(new ShortcutBarSwapErrorMessage());
        Entry? other = Of(player).Entries[bar].TryGetValue(second, out var there) ? there : null;
        Put(player, bar, second, moved);
        Put(player, bar, first, other);
        return player.Connection.SendAsync(
            other is { } swapped
                ? new ShortcutBarRefreshMessage { BarType = (uint)bar, Shortcut = Shown(player, first, swapped) }
                : new ShortcutBarRemovedMessage { BarType = (uint)bar, Slot = (uint)first },
            new ShortcutBarRefreshMessage { BarType = (uint)bar, Shortcut = Shown(player, second, moved) });
    }

    /// <summary>The spells that opened since the bar was last filled take its first free places.</summary>
    public static void Fill(Dofus2Player player)
    {
        var extras = Dofus2CharacterExtras.Of(player.Character.Id);
        PutBlow(player, extras);
        if (player.Level <= extras.BarLevel) return;
        var had = extras.BarLevel == 0 ? [] : Dofus2Spells.Known(player.Character.Breed, extras.BarLevel);
        foreach (int spell in Dofus2Spells.Known(player.Character.Breed, player.Level).Except(had)) PutSpell(player, spell);
        extras.BarLevel = player.Level;
        extras.Save();
    }

    /// <summary>
    /// The blow takes the first place, once. On a bar filled before it had one, only what the server laid there gives way:
    /// all of it moves one place on when nobody has touched it, the first spell alone when somebody has. What a player has
    /// put in the first place stays, and the blow goes to the first free one.
    /// </summary>
    private static void PutBlow(Dofus2Player player, Dofus2CharacterExtras extras)
    {
        if (extras.Armed) return;
        var bar = Of(player).Entries[Spells];
        var laid = Dofus2Spells.Known(player.Character.Breed, extras.BarLevel);
        bool AsLaid(int slot) => slot < laid.Count && bar.TryGetValue(slot, out var entry) && entry.Value == laid[slot];
        if (bar.Values.All(e => e.Value != Dofus2Spells.Punch) && AsLaid(0))
        {
            bool untouched = Enumerable.Range(0, laid.Count).All(AsLaid) && !bar.ContainsKey(laid.Count);
            var first = bar[0];
            if (untouched)
                for (int slot = laid.Count; slot > 0; slot--) Put(player, Spells, slot, bar[slot - 1]);
            Put(player, Spells, 0, null);
            if (!untouched && FreePlace(bar, 1) is >= 0 and var place) Put(player, Spells, place, first);
        }
        PutSpell(player, Dofus2Spells.Punch);
        extras.Armed = true;
        extras.Save();
    }

    private static int FreePlace(SortedDictionary<int, Entry> bar, int from = 0) =>
        Enumerable.Range(from, Slots - from).FirstOrDefault(s => !bar.ContainsKey(s), -1);

    public static void PutSpell(Dofus2Player player, int spell)
    {
        var bar = Of(player).Entries[Spells];
        if (bar.Values.Any(e => e.Value == spell)) return;
        if (FreePlace(bar) is >= 0 and var free) Put(player, Spells, free, new Entry(Kind.Spell, spell, 0));
    }

    /// <summary>
    /// After the inventory changed: a shortcut whose item is gone follows another stack of the same item, and goes
    /// grey when there is none. What is sent, for the caller to add to its own messages.
    /// </summary>
    public static List<NetworkMessage> Follow(Dofus2Player player)
    {
        var messages = new List<NetworkMessage>();
        foreach (var (slot, entry) in Of(player).Entries[General].ToList())
        {
            if (entry.Kind != Kind.Item || player.Inventory.Any(i => i.Uid == entry.Value)) continue;
            // None left: still sent, with no uid. ObjectDeleted does not touch the client's bar
            // (InventoryManagementFrame), so without this refresh the icon keeps its old quantity instead of greying.
            var again = player.Inventory.FirstOrDefault(i => i.Gid == entry.Gid) is { } other
                ? entry with { Value = (int)other.Uid }
                : entry;
            if (again != entry) Put(player, General, slot, again);
            messages.Add(new ShortcutBarRefreshMessage { BarType = General, Shortcut = Shown(player, slot, again) });
        }
        return messages;
    }

    /// <summary>A preset thrown away leaves the bar with it.</summary>
    public static List<NetworkMessage> WithoutPreset(Dofus2Player player, int preset)
    {
        var messages = new List<NetworkMessage>();
        foreach (var (slot, entry) in Of(player).Entries[General].ToList())
        {
            if (entry.Kind != Kind.Preset || entry.Value != preset) continue;
            Put(player, General, slot, null);
            messages.Add(new ShortcutBarRemovedMessage { BarType = General, Slot = (uint)slot });
        }
        return messages;
    }
}
