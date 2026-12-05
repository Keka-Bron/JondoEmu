using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using Jondo.Unity.Launcher;

namespace Jondo.Unity.Server.Managers
{
    /// <summary>
    /// Quest items that walk behind the character while he carries them in the bag: they are not of
    /// a follower's type (32) and carry no «148», so nothing on the item tells the client to draw
    /// them; content/quests/followers.json («carried») names what each one looks like. Rad Max
    /// (18342, a quest item Rad Max himself drops) in «Rad, Bad, and Totally Mad» (1803):
    /// «combattre pour l'obtenir comme personnage suiveur» (Dofus pour les noobs).
    /// </summary>
    /// <remarks>
    /// <see cref="SlotLooks"/> draws each one as if it sat in the follower's slot, with a «148» of
    /// the kind and id written here.
    /// </remarks>
    public static class CarriedFollowers
    {
        public sealed record Carried(int Item, int Kind, int Id);

        private static Dictionary<int, Carried>? _byItem;
        private static readonly object _lock = new();

        /// <summary>The carried followers, by item template.</summary>
        public static IReadOnlyDictionary<int, Carried> All
        {
            get
            {
                lock (_lock)
                {
                    return _byItem ??= Load();
                }
            }
        }

        /// <summary>Whether carrying this item makes someone walk behind the character.</summary>
        public static bool IsCarried(int template) => All.ContainsKey(template);

        /// <summary>The «148» the item would carry if it were a follower's.</summary>
        public static Equipment.ItemEffect EffectOf(Carried carried)
            => new(SlotLooks.Follows, carried.Id, carried.Kind, 0);

        private static Dictionary<int, Carried> Load()
        {
            var byItem = new Dictionary<int, Carried>();
            try
            {
                string path = Paths.ContentFile(FollowerLifetimes.AuthoredFile);
                if (!File.Exists(path)) return byItem;
                using var doc = JsonDocument.Parse(File.ReadAllText(path));
                if (!doc.RootElement.TryGetProperty("carried", out var rows)) return byItem;
                foreach (var row in rows.EnumerateArray())
                {
                    if (!row.TryGetProperty("item", out var item)) continue;
                    int kind = row.TryGetProperty("monster", out var monster) ? SlotLooks.FollowerMonster
                             : row.TryGetProperty("npc", out _) ? SlotLooks.FollowerNpc : 0;
                    int id = kind == SlotLooks.FollowerMonster ? monster.GetInt32()
                           : kind == SlotLooks.FollowerNpc ? row.GetProperty("npc").GetInt32() : 0;
                    if (kind == 0 || id <= 0)
                    {
                        Console.WriteLine($"[Content] {FollowerLifetimes.AuthoredFile}: carried item {item} names no monster or npc.");
                        continue;
                    }
                    byItem[item.GetInt32()] = new Carried(item.GetInt32(), kind, id);
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[Content] {FollowerLifetimes.AuthoredFile} is unreadable: {ex.Message}");
            }
            return byItem;
        }
    }
}
