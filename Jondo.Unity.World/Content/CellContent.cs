using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace Jondo.Unity.World.Content
{
    /// <summary>
    /// A change to one cell of one map. Anything left null is left alone.
    /// </summary>
    /// <remarks>
    /// Three layers, because the game really does keep three and none of them follows from the
    /// others: a cell can be walked on outside a fight and blocked inside one, and a cell can be
    /// seen through without being walkable at all.
    /// </remarks>
    public readonly struct CellPatch
    {
        public long MapId { get; init; }

        public int Cell { get; init; }

        /// <summary>Can be stood on outside a fight.</summary>
        public bool? Walkable { get; init; }

        /// <summary>Can be stood on during a fight. Not the same list.</summary>
        public bool? WalkableInFight { get; init; }

        /// <summary>Stops a spell being traced through.</summary>
        public bool? BlocksSight { get; init; }

        /// <summary>
        /// Why somebody made this change, in their words. Carried through load and save untouched
        /// so that editing a cell in the Studio does not erase the explanation of its neighbours.
        /// </summary>
        public string? Why { get; init; }

        /// <summary>True when the patch says nothing at all, which should never be written.</summary>
        public bool Empty => Walkable == null && WalkableInFight == null && BlocksSight == null;

        public override string ToString() => $"{MapId}@{Cell}";
    }

    public readonly struct CellKey : IEquatable<CellKey>
    {
        public CellKey(long mapId, int cell)
        {
            MapId = mapId;
            Cell = cell;
        }

        public long MapId { get; }

        public int Cell { get; }

        public bool Equals(CellKey other) => MapId == other.MapId && Cell == other.Cell;
        public override bool Equals(object? obj) => obj is CellKey other && Equals(other);
        public override int GetHashCode() => HashCode.Combine(MapId, Cell);
        public override string ToString() => $"{MapId}@{Cell}";
    }

    /// <summary>
    /// Hand-made changes to a map's cells.
    /// </summary>
    /// <remarks>
    /// <b>Deltas, never copies.</b> A map has 560 cells and this file holds the ones that were
    /// changed — three, usually. Writing all 560 would shadow the generated file for that map for
    /// ever, so the next time the extractor learned something about it nobody would ever see it,
    /// and nothing would say so. That is the failure this whole content layer exists to prevent,
    /// and cells are where it would be easiest to get wrong.
    ///
    /// The three generated files disagree on purpose and it is worth knowing which is which:
    /// <c>map_walkable_cells.json</c> <em>trims the map borders</em> so that monsters do not get
    /// placed in the outer ring during roleplay, while <c>map_fight_cells.json</c> keeps the whole
    /// map and is the one that carries the sight-blocking flag. So a cell missing from the first is
    /// not necessarily a wall.
    ///
    /// <b>Rows.</b> A row names one cell (<c>"cell": 250</c>) or several (<c>"cells": [250, "260-266"]</c>,
    /// where a string <c>"a-b"</c> is every cell from a to b). The Studio writes one row for all the
    /// cells of a map that say the same thing, so painting a border does not add a line per cell.
    /// </remarks>
    public static class CellContent
    {
        /// <summary>The authored file, relative to the content root.</summary>
        public const string AuthoredFile = "maps/cells.json";

        /// <summary>The board is 14 cells wide; a range never crosses from one board row to the next.</summary>
        private const int Columns = 14;

        public static ContentStore<CellKey, CellPatch> Load(string? authoredPath,
                                                            Action<string>? report = null)
        {
            var store = new ContentStore<CellKey, CellPatch>();
            if (string.IsNullOrEmpty(authoredPath) || !File.Exists(authoredPath)) return store;

            var from = Origin.Authored(Path.GetFileName(authoredPath));
            try
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(authoredPath));
                if (!doc.RootElement.TryGetProperty("cells", out var list)) return store;

                foreach (var entry in list.EnumerateArray())
                {
                    long map = entry.TryGetProperty("map", out var m) && m.TryGetInt64(out long id) ? id : 0;
                    if (map == 0) continue;

                    bool remove = entry.TryGetProperty("remove", out var gone) &&
                                  gone.ValueKind == JsonValueKind.True;
                    string? why = entry.TryGetProperty("why", out var w) && w.ValueKind == JsonValueKind.String
                        ? w.GetString()
                        : null;

                    foreach (int cell in CellsOf(entry))
                    {
                        var key = new CellKey(map, cell);

                        if (remove)
                        {
                            store.Erase(key, from);
                            continue;
                        }

                        var patch = new CellPatch
                        {
                            MapId = map,
                            Cell = cell,
                            Walkable = Flag(entry, "walk"),
                            WalkableInFight = Flag(entry, "fight"),
                            BlocksSight = Flag(entry, "sight"),
                            Why = why,
                        };

                        // A row that says nothing is not a change; keeping it would only make the
                        // file grow every time somebody clicked a cell twice.
                        if (patch.Empty) continue;

                        store.Put(key, patch, from);
                    }
                }
            }
            catch (Exception ex)
            {
                report?.Invoke($"[Content] {Path.GetFileName(authoredPath)} is unreadable: {ex.Message}");
            }

            return store;
        }

        /// <summary>
        /// Writes the file the way people write it by hand: one row per line, a space after every
        /// comma and colon, the <c>why</c> of each row kept, and the cells of a map that say the
        /// same thing gathered into one row.
        /// </summary>
        /// <remarks>
        /// Not <see cref="Utf8JsonWriter"/> with <c>Indented</c>: that puts every attribute on its
        /// own line, which makes a diff of a hand-edited file unreadable. When no comment is given
        /// and the file already exists, its own header is kept (under the key it used), so saving
        /// from the Studio does not replace the header somebody wrote.
        ///
        /// Cells are gathered when map, the three layers and the <c>why</c> are all equal. A cell
        /// painted with another <c>why</c> gets a row of its own.
        /// </remarks>
        public static void Save(string path, IEnumerable<CellPatch> patches,
                                IEnumerable<string>? comment = null)
        {
            var ordered = new List<CellPatch>();
            foreach (var patch in patches)
            {
                if (!patch.Empty) ordered.Add(patch);
            }

            ordered.Sort((a, b) =>
            {
                int byMap = a.MapId.CompareTo(b.MapId);
                return byMap != 0 ? byMap : a.Cell.CompareTo(b.Cell);
            });

            string headerKey = "_comment";
            IEnumerable<string> header = comment ?? DefaultComment;
            if (comment == null && TryReadHeader(path, out string existingKey, out var existing))
            {
                headerKey = existingKey;
                header = existing;
            }

            // One row per (map, layers, why); the order is that of each group's first cell.
            var groups = new List<(CellPatch First, List<int> Cells)>();
            var index = new Dictionary<(long, bool?, bool?, bool?, string?), int>();
            foreach (var patch in ordered)
            {
                var key = (patch.MapId, patch.Walkable, patch.WalkableInFight, patch.BlocksSight, patch.Why);
                if (!index.TryGetValue(key, out int at))
                {
                    at = groups.Count;
                    index[key] = at;
                    groups.Add((patch, new List<int>()));
                }
                groups[at].Cells.Add(patch.Cell);
            }

            var text = new System.Text.StringBuilder();
            text.Append("{\n");

            text.Append("  ").Append(Quote(headerKey)).Append(": [\n");
            var lines = new List<string>(header);
            for (int i = 0; i < lines.Count; i++)
            {
                text.Append("    ").Append(Quote(lines[i])).Append(i < lines.Count - 1 ? ",\n" : "\n");
            }
            text.Append("  ],\n");

            text.Append("  \"cells\": [\n");
            for (int i = 0; i < groups.Count; i++)
            {
                var (first, cells) = groups[i];
                text.Append("    { \"map\": ").Append(first.MapId);
                if (cells.Count == 1) text.Append(", \"cell\": ").Append(cells[0]);
                else text.Append(", \"cells\": ").Append(CompressCells(cells));
                if (first.Walkable.HasValue) text.Append(", \"walk\": ").Append(Bool(first.Walkable.Value));
                if (first.WalkableInFight.HasValue) text.Append(", \"fight\": ").Append(Bool(first.WalkableInFight.Value));
                if (first.BlocksSight.HasValue) text.Append(", \"sight\": ").Append(Bool(first.BlocksSight.Value));
                if (!string.IsNullOrEmpty(first.Why)) text.Append(", \"why\": ").Append(Quote(first.Why));
                text.Append(" }").Append(i < groups.Count - 1 ? ",\n" : "\n");
            }
            text.Append("  ]\n");
            text.Append("}\n");

            string? folder = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(folder)) Directory.CreateDirectory(folder);

            File.WriteAllText(path, text.ToString(), new System.Text.UTF8Encoding(false));
        }

        private static string Bool(bool value) => value ? "true" : "false";

        /// <summary>A JSON string literal. Accents stay as they are, as in the hand-written rows.</summary>
        private static string Quote(string value) =>
            JsonSerializer.Serialize(value, QuoteOptions);

        private static readonly JsonSerializerOptions QuoteOptions = new()
        {
            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        };

        /// <summary>
        /// The cells a row names: <c>"cell": 250</c>, or <c>"cells": [250, 251, "260-266"]</c> where
        /// a string <c>"a-b"</c> is every cell from a to b.
        /// </summary>
        private static IEnumerable<int> CellsOf(JsonElement entry)
        {
            if (entry.TryGetProperty("cell", out var one) && one.TryGetInt32(out int single))
                yield return single;

            if (!entry.TryGetProperty("cells", out var list) || list.ValueKind != JsonValueKind.Array)
                yield break;

            foreach (var item in list.EnumerateArray())
            {
                if (item.ValueKind == JsonValueKind.Number && item.TryGetInt32(out int n))
                {
                    yield return n;
                }
                else if (item.ValueKind == JsonValueKind.String)
                {
                    string text = item.GetString() ?? "";
                    int dash = text.IndexOf('-', 1); // from 1: a cell is never negative
                    if (dash > 0 && int.TryParse(text[..dash], out int a) && int.TryParse(text[(dash + 1)..], out int b))
                    {
                        for (int c = a; c <= b; c++) yield return c;
                    }
                    else if (int.TryParse(text, out int parsed))
                    {
                        yield return parsed;
                    }
                }
            }
        }

        /// <summary>Sorted cells as a JSON array: runs of three or more on one board row become "a-b".</summary>
        private static string CompressCells(List<int> cells)
        {
            cells.Sort();
            var parts = new List<string>();
            int i = 0;
            while (i < cells.Count)
            {
                int j = i;
                while (j + 1 < cells.Count
                       && cells[j + 1] == cells[j] + 1
                       && cells[j + 1] / Columns == cells[i] / Columns) j++;

                if (j - i + 1 >= 3) parts.Add("\"" + cells[i] + "-" + cells[j] + "\"");
                else for (int k = i; k <= j; k++) parts.Add(cells[k].ToString());
                i = j + 1;
            }
            return "[" + string.Join(", ", parts) + "]";
        }

        /// <summary>
        /// The header of an existing file: the first property holding an array of strings, whatever
        /// it is called. The shipped file says <c>"_"</c>, an older Studio wrote <c>"_comment"</c>.
        /// </summary>
        private static bool TryReadHeader(string path, out string key, out List<string> lines)
        {
            key = "_comment";
            lines = new List<string>();
            try
            {
                if (!File.Exists(path)) return false;

                using var doc = JsonDocument.Parse(File.ReadAllText(path));
                foreach (var property in doc.RootElement.EnumerateObject())
                {
                    if (property.Name != "_" && property.Name != "_comment") continue;
                    if (property.Value.ValueKind != JsonValueKind.Array) continue;

                    foreach (var line in property.Value.EnumerateArray())
                    {
                        if (line.ValueKind == JsonValueKind.String) lines.Add(line.GetString() ?? "");
                    }

                    key = property.Name;
                    return true;
                }
            }
            catch (Exception)
            {
                // An unreadable file is about to be overwritten anyway; fall back to the default header.
            }

            return false;
        }

        /// <summary>
        /// Lays the patches over the three generated sets, in place.
        /// </summary>
        /// <remarks>
        /// Written here rather than in the server and the editor separately, because the two have
        /// to agree about what a saved file means and the cheapest way to guarantee that is for
        /// there to be one implementation of it.
        /// </remarks>
        public static void Apply(IEnumerable<CellPatch> patches,
                                 IDictionary<long, HashSet<int>> walkable,
                                 IDictionary<long, HashSet<int>> inFight,
                                 IDictionary<long, HashSet<int>> blocksSight)
        {
            foreach (var patch in patches)
            {
                Set(walkable, patch.MapId, patch.Cell, patch.Walkable);
                Set(inFight, patch.MapId, patch.Cell, patch.WalkableInFight);
                Set(blocksSight, patch.MapId, patch.Cell, patch.BlocksSight);
            }
        }

        private static void Set(IDictionary<long, HashSet<int>> into, long mapId, int cell, bool? on)
        {
            if (on == null) return;

            if (!into.TryGetValue(mapId, out var set))
            {
                // A map with no generated entry can still be given one. Editing a map nobody
                // extracted is a legitimate thing to want.
                set = new HashSet<int>();
                into[mapId] = set;
            }

            if (on.Value) set.Add(cell);
            else set.Remove(cell);
        }

        private static bool? Flag(JsonElement element, string name)
        {
            if (!element.TryGetProperty(name, out var value)) return null;

            return value.ValueKind switch
            {
                JsonValueKind.True => true,
                JsonValueKind.False => false,
                _ => null,
            };
        }

        private static readonly string[] DefaultComment =
        {
            "Hand-made changes to map cells. Nothing regenerates this file.",
            "",
            "DELTAS, NOT COPIES. A map has 560 cells; this holds the ones that were changed.",
            "Writing all 560 would shadow the generated file for that map for ever.",
            "",
            "  { \"map\": 191106562, \"cell\": 250, \"walk\": true }        can be walked on",
            "  { \"map\": 191106562, \"cell\": 251, \"fight\": false }      blocked in a fight",
            "  { \"map\": 191106562, \"cell\": 252, \"sight\": true }       stops a spell",
            "  { \"map\": 191106562, \"cell\": 253, \"remove\": true }      drop the change",
            "  { \"map\": 191106562, \"cells\": [250, \"260-266\"], \"walk\": true }   several cells; \"a-b\" is a run on one row",
            "",
            "Anything left out is left alone, so a row can change one layer and not the others.",
        };
    }
}