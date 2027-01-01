using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using Jondo.Unity.Launcher;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Network;

namespace Jondo.Unity.Server.Managers
{
    /// <summary>
    /// The curses that come back with every fight while a quest lasts (content/items/recurring_curses.json).
    /// </summary>
    /// <remarks>
    /// Kalisto's blind look (18257) is a curse of one fight, and the quest of its cure has every fight
    /// played with it: «votre malédiction disparait (finit les combats à -6PO)» (Dofus pour les noobs,
    /// «Un remède draconien»). Rosal tells how: it leaves the character, «puis ressurgit sans crier gare».
    /// The guide's pictures agree: no curse on the map where Razarbok waits, and its icon in his fight.
    /// </remarks>
    public static class RecurringCurses
    {
        public const string File = "items/recurring_curses.json";

        private static List<(int Item, string Criterion)>? _rows;
        private static readonly object _lock = new object();

        /// <summary>The curses a character enters a fight with, for a log of quests.</summary>
        public static IReadOnlyList<int> Due()
            => Rows().Where(r => Equipment.HowMany(SessionContext.Current, r.Item) == 0 && ItemCriteria.Holds(r.Criterion)).Select(r => r.Item).ToList();

        /// <summary>Puts them on the character of the session, who is about to have his sheet read for a fight.</summary>
        public static void CastForFight(GameSession session)
        {
            if (session.Stream == null) return;
            using var context = SessionContext.Push(session); // Quest criteria and QuestFollowers still use the bound character.
            foreach (int item in Due())
            {
                if (!QuestFollowers.GiveAsync(session.Stream, item, 1).GetAwaiter().GetResult()) continue;
                Console.WriteLine($"[RecurringCurses] Item {item} is back for the fight.");
            }
        }

        /// <summary>Reads the file again, for a content reload.</summary>
        public static void Reload()
        {
            lock (_lock) _rows = null;
        }

        private static List<(int Item, string Criterion)> Rows()
        {
            lock (_lock)
            {
                if (_rows != null) return _rows;
                string path = Paths.ContentFile(File);
                try
                {
                    _rows = System.IO.File.Exists(path) ? Parse(System.IO.File.ReadAllText(path)) : new();
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"[RecurringCurses] Could not read {File}: {ex.Message}");
                    _rows = new();
                }
                return _rows;
            }
        }

        /// <summary>The rows of the file's text; one without an item or a criterion is left out, as it would never end.</summary>
        public static List<(int Item, string Criterion)> Parse(string json)
        {
            var rows = new List<(int, string)>();
            using var doc = JsonDocument.Parse(json);
            if (!doc.RootElement.TryGetProperty("curses", out var list) || list.ValueKind != JsonValueKind.Array) return rows;
            foreach (var row in list.EnumerateArray())
            {
                int item = row.TryGetProperty("item", out var i) && i.TryGetInt32(out int value) ? value : 0;
                string criterion = row.TryGetProperty("criterion", out var c) ? c.GetString() ?? "" : "";
                if (item > 0 && criterion.Length > 0) rows.Add((item, criterion));
            }
            return rows;
        }
    }
}
