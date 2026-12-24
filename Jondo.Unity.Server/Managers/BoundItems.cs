using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Threading.Tasks;
using Jondo.Unity.Launcher;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Network;

namespace Jondo.Unity.Server.Managers
{
    /// <summary>
    /// Items that put themselves on when they are given and that their wearer cannot take off, as
    /// content/items/bound.json lists them: only what takes them away (a reply, a lifetime) frees the slot.
    /// </summary>
    /// <remarks>
    /// Olonai's ring, quest 2157 «Présence d'esprits»: accepted, it goes on a finger at once and stays
    /// there until the spirit takes it back.
    /// </remarks>
    public static class BoundItems
    {
        /// <summary>The file, relative to the content root.</summary>
        public const string AuthoredFile = "items/bound.json";

        private static readonly object _lock = new();
        private static HashSet<int>? _items;

        /// <summary>Whether an item of this template holds on to whoever wears it.</summary>
        public static bool Holds(int template)
        {
            lock (_lock) return (_items ??= Read()).Contains(template);
        }

        public static void Forget()
        {
            lock (_lock) _items = null;
        }

        /// <summary>
        /// Whether a move is refused: the item itself is worn and bound, wherever it is wanted, or
        /// the slot it goes to is held by a bound one.
        /// </summary>
        internal static bool Refuses(GameSession session, long uid, int position)
        {
            if (Equipment.ByUid(session, uid) is { } item && Equipment.IsWorn(item.Position) && Holds(item.Template))
                return true;
            if (!Equipment.IsWorn(position)) return false;
            foreach (var worn in Equipment.Occupants(session, position, uid))
                if (Holds(worn.Template)) return true;
            return false;
        }

        /// <summary>Puts on one just given: on a free slot of its own kind, or in place of what the last one holds.</summary>
        internal static async Task PutOnAsync(GameSession session, long uid, int template)
        {
            if (!Holds(template)) return;
            int chosen = -1;
            for (int slot = 0; Equipment.IsWorn(slot); slot++)
            {
                if (!Equipment.MayGoIn(template, slot)) continue;
                var there = Equipment.InSlot(session, slot);
                if (there != null && Holds(there.Template)) continue;
                chosen = slot;
                if (there == null) break;
            }
            if (chosen >= 0) await EquipmentHandler.MoveItemAsync(session, uid, chosen);
        }

        /// <summary>Reads the file's shape: rows of «item», the rest ignored.</summary>
        internal static HashSet<int> Parse(JsonElement root)
        {
            var items = new HashSet<int>();
            if (!root.TryGetProperty("bound", out var rows) || rows.ValueKind != JsonValueKind.Array) return items;
            foreach (var row in rows.EnumerateArray())
                if (row.ValueKind == JsonValueKind.Object && row.TryGetProperty("item", out var item)
                    && item.ValueKind == JsonValueKind.Number && item.TryGetInt32(out int template) && template > 0)
                    items.Add(template);
            return items;
        }

        private static HashSet<int> Read()
        {
            try
            {
                string path = Paths.ContentFile(AuthoredFile);
                if (File.Exists(path))
                {
                    using var doc = JsonDocument.Parse(File.ReadAllText(path));
                    return Parse(doc.RootElement);
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[Content] {AuthoredFile} is unreadable: {ex.Message}");
            }
            return new HashSet<int>();
        }
    }
}
