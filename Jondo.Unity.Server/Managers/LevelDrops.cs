using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Jondo.Unity.Launcher;

namespace Jondo.Unity.Server.Managers
{
    /// <summary>
    /// Items that every monster of a level band may drop (content/fights/level_drops.json): the soul
    /// splinters. Their own notice text says «all monsters level 1 to 50, at a rate from 1% to 4%»,
    /// and no monster's table carries them, so nothing dropped.
    /// </summary>
    /// <remarks>
    /// The rate runs linearly from <c>minPercent</c> at <c>minLevel</c> to <c>maxPercent</c> at
    /// <c>maxLevel</c>. That reading is INFERRED from the text; the game does not state the curve.
    /// </remarks>
    public static class LevelDrops
    {
        /// <summary>The file, relative to the content root.</summary>
        public const string AuthoredFile = "fights/level_drops.json";

        /// <summary>One band: monsters of levels minLevel..maxLevel roll <see cref="Item"/>.</summary>
        public sealed class Row
        {
            public int MinLevel { get; init; }
            public int MaxLevel { get; init; }
            public int Item { get; init; }
            public double MinPercent { get; init; }
            public double MaxPercent { get; init; }

            /// <summary>The chance in percent for a monster of this level, 0 outside the band.</summary>
            public double ChanceAt(int level)
            {
                if (level < MinLevel || level > MaxLevel) return 0;
                if (MaxLevel <= MinLevel) return MaxPercent;
                double t = (level - MinLevel) / (double)(MaxLevel - MinLevel);
                return MinPercent + (MaxPercent - MinPercent) * t;
            }
        }

        private static List<Row>? _rows;
        private static readonly object _lock = new();

        /// <summary>The rows, read once.</summary>
        public static IReadOnlyList<Row> All
        {
            get
            {
                lock (_lock)
                {
                    if (_rows != null) return _rows;
                    var rows = new List<Row>();
                    try
                    {
                        string path = Paths.ContentFile(AuthoredFile);
                        if (File.Exists(path))
                        {
                            using var doc = JsonDocument.Parse(File.ReadAllText(path));
                            foreach (var row in doc.RootElement.GetProperty("drops").EnumerateArray())
                            {
                                rows.Add(new Row
                                {
                                    MinLevel = row.GetProperty("minLevel").GetInt32(),
                                    MaxLevel = row.GetProperty("maxLevel").GetInt32(),
                                    Item = row.GetProperty("item").GetInt32(),
                                    MinPercent = row.GetProperty("minPercent").GetDouble(),
                                    MaxPercent = row.GetProperty("maxPercent").GetDouble(),
                                });
                            }
                        }
                    }
                    catch (Exception ex)
                    {
                        Console.WriteLine($"[Content] {AuthoredFile} is unreadable: {ex.Message}");
                    }
                    _rows = rows;
                    return _rows;
                }
            }
        }

        /// <summary>The (item, percent) rows a monster of this level rolls.</summary>
        public static IEnumerable<(int Item, double Percent)> For(int level)
            => All.Select(r => (r.Item, Percent: r.ChanceAt(level))).Where(r => r.Percent > 0);

        /// <summary>For the tests and the harness's reload: read the file again.</summary>
        internal static void Forget()
        {
            lock (_lock) _rows = null;
        }
    }
}
