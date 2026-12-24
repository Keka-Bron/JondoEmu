using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Jondo.Unity.Launcher;
using Jondo.Unity.Server.Network;

namespace Jondo.Unity.Server.Managers
{
    /// <summary>
    /// The quest items that tire (content/quests/tired_items.json): after every so many of the quest's
    /// objectives the item becomes its tired self, and a double-click on that one, once rested, gives the
    /// first back. The dictionary spirit of «Il était une fois des esprits» (2157) is the one there is.
    /// </summary>
    public static class TiredItems
    {
        public const string File = "quests/tired_items.json";

        /// <param name="Item">The item in good shape.</param>
        /// <param name="Becomes">What it turns into when tired.</param>
        /// <param name="Quest">The quest whose objectives tire it.</param>
        /// <param name="Objectives">The objectives that count.</param>
        /// <param name="Every">How many of them tire it.</param>
        /// <param name="Rested">The criterion under which the tired one can be woken.</param>
        public sealed record Row(int Item, int Becomes, int Quest, int[] Objectives, int Every, string Rested);

        private static List<Row>? _rows;
        private static readonly object _lock = new object();

        private static List<Row> Rows
        {
            get { lock (_lock) return _rows ??= Read(); }
        }

        /// <summary>Reads the file again, for a content reload.</summary>
        public static void Reload()
        {
            lock (_lock) _rows = null;
        }

        /// <summary>The row whose tired item this is, or null.</summary>
        public static Row? Tired(int item) => Rows.FirstOrDefault(row => row.Becomes == item);

        /// <summary>The row an objective just done tires, or null: it counts, and it fills the number.</summary>
        public static Row? TiredBy(IEnumerable<Row> rows, int quest, int objective, Func<int, bool> done)
            => rows.FirstOrDefault(row => row.Quest == quest && row.Objectives.Contains(objective)
                                          && row.Objectives.Count(done) % row.Every == 0);

        /// <summary>An objective has just been done: what it tires is swapped for its tired self.</summary>
        public static async Task ObjectiveDoneAsync(GameSession session, int quest, int objective, Func<int, bool> done)
        {
            if (TiredBy(Rows, quest, objective, done) is { } row && Equipment.HowMany(session, row.Item) > 0)
                await SwapAsync(session, row.Item, row.Becomes);
        }

        /// <summary>A double-click on a tired item: false when the item is not one.</summary>
        public static async Task<bool> TryWakeAsync(GameSession session, int item)
        {
            if (Tired(item) is not { } row) return false;
            if (session.State.IsInFight || session.State.FightId != 0) return true;
            if (row.Rested.Length != 0 && !PlayerCriteria.Met(row.Rested, session.State.MapId))
                await session.SendAsync(InfoMessages.Error(InfoMessages.RequirementsNotMet));
            else
                await SwapAsync(session, row.Becomes, row.Item);
            return true;
        }

        private static async Task SwapAsync(GameSession session, int from, int to)
        {
            if (!await Equipment.TakeAsync(session, from, 1)) return;
            await session.SendAsync(InfoMessages.ItemChange(InfoMessages.ItemLost, 1, from));
            if (await Equipment.GiveAsync(session, to, 1))
                await session.SendAsync(InfoMessages.ItemChange(InfoMessages.ItemGained, 1, to));
        }

        private static List<Row> Read()
        {
            string path = Paths.ContentFile(File);
            try
            {
                return System.IO.File.Exists(path) ? Parse(System.IO.File.ReadAllText(path)) : new();
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[TiredItems] Could not read {File}: {ex.Message}");
                return new();
            }
        }

        /// <summary>The rows of the file's text; one short of an item, a quest or a number is left out.</summary>
        public static List<Row> Parse(string json)
        {
            var rows = new List<Row>();
            using var doc = JsonDocument.Parse(json);
            if (!doc.RootElement.TryGetProperty("tired", out var list) || list.ValueKind != JsonValueKind.Array) return rows;
            foreach (var row in list.EnumerateArray())
            {
                int Number(string name) => row.TryGetProperty(name, out var v) && v.TryGetInt32(out int n) ? n : 0;
                var objectives = row.TryGetProperty("objectives", out var o) && o.ValueKind == JsonValueKind.Array
                    ? o.EnumerateArray().Select(v => v.GetInt32()).ToArray() : Array.Empty<int>();
                string rested = row.TryGetProperty("rested", out var r) ? r.GetString() ?? "" : "";
                var read = new Row(Number("item"), Number("becomes"), Number("quest"), objectives, Number("every"), rested);
                if (read.Item > 0 && read.Becomes > 0 && read.Quest > 0 && read.Every > 0 && objectives.Length > 0) rows.Add(read);
            }
            return rows;
        }
    }
}
