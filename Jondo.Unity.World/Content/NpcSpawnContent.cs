using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Jondo.Unity.World.Content
{
    /// <summary>Where one NPC stands. The first domain to go through the content layers.</summary>
    public readonly struct NpcSpawn
    {
        public long MapId { get; init; }
        public int NpcId { get; init; }
        public int Cell { get; init; }
        public int Orientation { get; init; }

        /// <summary>
        /// When the NPC is there for a character, in the quests' own terms (Qa, Qf, Qo...); empty
        /// for always. The tutorial's Ganymed comes into the combat room only once Master Darmas
        /// has been told the fight is won: «Qa=1630&amp;Qo=10016».
        /// </summary>
        public string Criterion { get; init; }

        /// <summary>
        /// The NPC that stands here instead in a world that has it; 0 for none. A newer client may
        /// give the same person another id: Ani N'Hubb is 1045 in 3.6 and 8086 in 3.8.
        /// </summary>
        public int ReplacedBy { get; init; }

        /// <summary>Who stands here in a world with those NPC templates.</summary>
        public int NpcIn(IReadOnlySet<long> templates)
            => ReplacedBy != 0 && templates.Contains(ReplacedBy) ? ReplacedBy : NpcId;

        public override string ToString() => $"npc {NpcId} on map {MapId}, cell {Cell}";
    }

    /// <summary>
    /// What identifies a placement: one NPC, on one map, on one cell.
    /// </summary>
    /// <remarks>
    /// The cell has to be in the key, and leaving it out was a real bug for about ten minutes: the
    /// same NPC can stand more than once on the same map. Measured over the 422 captured
    /// placements — 18 pairs of (map, npc) carry more than one row, worth 26 placements in total,
    /// and NPC 7629 stands three times on map 99090957, on cells 248, 263 and 277. Keyed by
    /// (map, npc) those 26 collapsed into their neighbours and vanished from the world; keyed with
    /// the cell there are exactly 422 distinct keys and no collisions at all.
    ///
    /// The cost is that moving an NPC is two authored rows — erase the old placement, add the new
    /// one — rather than one. That is the right trade: an ambiguous key silently loses data, and a
    /// wordier one only makes the editor write one more line.
    /// </remarks>
    public readonly struct NpcSpawnKey : IEquatable<NpcSpawnKey>
    {
        public NpcSpawnKey(long mapId, int npcId, int cell)
        {
            MapId = mapId;
            NpcId = npcId;
            Cell = cell;
        }

        public long MapId { get; }
        public int NpcId { get; }
        public int Cell { get; }

        public bool Equals(NpcSpawnKey other)
            => MapId == other.MapId && NpcId == other.NpcId && Cell == other.Cell;

        public override bool Equals(object? obj) => obj is NpcSpawnKey other && Equals(other);
        public override int GetHashCode() => HashCode.Combine(MapId, NpcId, Cell);
        public override string ToString() => $"{MapId}/{NpcId}@{Cell}";
    }

    /// <summary>
    /// Reads NPC placements out of the layers and merges them.
    /// </summary>
    /// <remarks>
    /// Three files today:
    ///
    ///   base       datos/npc_spawns_derived.json   1,744 placements worked out from the client's
    ///                                              quest catalogue by tools/derive_npc_spawns.py,
    ///                                              66 of them with a cell somebody placed by hand
    ///                                              in another emulator. Regenerable.
    ///   measured   datos/npcs_reales.json          422 placements over 202 maps, read off the
    ///                                              captures by tools/extraer_npcs_reales.py.
    ///                                              Regenerable.
    ///   authored   content/npcs/spawns.json        what a person decided. Never regenerated.
    ///
    /// The base file exists because the captures cover 327 NPCs out of 6,468 templates, and an NPC
    /// nobody has walked past does not exist in the world at all — so the quest that needs them
    /// cannot be started. The quest data puts 2,098 of them on a map, which is worth having even
    /// though the cell that comes with it is a placeholder. Where both the base and the measured
    /// file have an opinion about an NPC, they agree on the map 92.7% of the time; those overlaps
    /// are dropped at generation time so a guessed cell cannot stand next to a captured one.
    ///
    /// The files do not share a spelling because they do not share a life: the measured file is
    /// written by a Python tool that has always used Spanish keys, and renaming them would break
    /// the tool for nothing. The other two are new, so they are in English like the rest of the
    /// code from now on, and the authored one is the only one anybody types into.
    /// </remarks>
    public static class NpcSpawnContent
    {
        /// <summary>The authored file, relative to the content root.</summary>
        public const string AuthoredFile = "npcs/spawns.json";

        /// <summary>
        /// What the OFFICIAL server shows on the maps somebody walked through with a packet capture
        /// running: every NPC its map contents listed, with cell and facing. Read last: on those
        /// maps it is the whole truth.
        /// </summary>
        public const string OfficialFile = "npcs/official.json";

        /// <summary>Facing south-east, which is what a placement with no orientation gets.</summary>
        private const int DefaultOrientation = 1;

        /// <summary>
        /// Reads the layers and merges them.
        /// </summary>
        /// <remarks>
        /// <paramref name="derivedPath"/> is last and optional even though its layer is the lowest,
        /// which reads backwards. That is on purpose: <c>Load</c> already had two dozen call sites
        /// when the base layer arrived, and reordering the parameters would have silently changed
        /// what every one of them means — a measured file quietly read as authored is exactly the
        /// kind of mistake the layers exist to prevent. The order they are read in does not matter
        /// anyway; <see cref="ContentStore{TKey,TValue}"/> decides by layer, not by arrival.
        /// </remarks>
        public static ContentStore<NpcSpawnKey, NpcSpawn> Load(string? measuredPath, string? authoredPath,
                                                               Action<string>? report = null,
                                                               string? derivedPath = null,
                                                               string? officialPath = null)
        {
            var store = new ContentStore<NpcSpawnKey, NpcSpawn>();

            // Lowest layer first only for readability: ContentStore does not care about the order,
            // precisely so that a change in startup order cannot silently undo an authored row.
            ReadDerived(store, derivedPath, report);
            ReadMeasured(store, measuredPath, report);
            ReadAuthored(store, authoredPath, report);
            // This one DOES depend on coming last: it replaces whole maps.
            ReadOfficial(store, officialPath, report);
            return store;
        }

        /// <summary>
        /// <c>{"maps":[{"map":id,"spawns":[{"npc","cell","orientation","criterion"?}]}]}</c>.
        /// Every placement on a listed map that the list does not hold is taken out; the listed
        /// ones are put exactly as given. The generator keeps the quest-gated NPCs the capturing
        /// character could not see ("kept"), so a list is complete as written. Such a row is no
        /// capture but a copy of what was known when the list was made: once spawns.json says for
        /// which step of a quest that NPC stands there, and where, it is spawns.json that counts.
        /// </summary>
        private static void ReadOfficial(ContentStore<NpcSpawnKey, NpcSpawn> store, string? path,
                                         Action<string>? report)
        {
            if (string.IsNullOrEmpty(path) || !File.Exists(path)) return;

            var from = Origin.Authored(Path.GetFileName(path));
            try
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(path));
                if (!doc.RootElement.TryGetProperty("maps", out var maps)) return;

                // Each override changes only its own map. Keep the store's iteration order:
                // erasing the same keys in a different order can change later spawn ids.
                var byMap = store.Rows.ToLookup(row => row.Key.MapId);
                var visited = new HashSet<long>();
                foreach (var map in maps.EnumerateArray())
                {
                    long mapId = Long(map, "map");
                    if (mapId == 0 || !map.TryGetProperty("spawns", out var list)) continue;

                    // A repeated map must see the previous override, not the initial layer.
                    var here = visited.Add(mapId) ? byMap[mapId]
                        : store.Rows.Where(row => row.Key.MapId == mapId).ToArray();
                    var seen = new HashSet<int>();
                    foreach (var entry in list.EnumerateArray())
                        if (!entry.TryGetProperty("kept", out _)) seen.Add((int)Long(entry, "npc"));
                    var placed = new HashSet<int>();
                    foreach (var (key, row) in here)
                        if (row.From.Layer == ContentLayer.Authored &&
                            NamesAQuestState(row.Value.Criterion)) placed.Add(key.NpcId);

                    var wanted = new Dictionary<NpcSpawnKey, NpcSpawn>();
                    foreach (var entry in list.EnumerateArray())
                    {
                        int npcId = (int)Long(entry, "npc");
                        int cell = (int)Long(entry, "cell");
                        if (npcId == 0) continue;
                        if (!seen.Contains(npcId) && placed.Contains(npcId)) continue;
                        wanted[new NpcSpawnKey(mapId, npcId, cell)] = new NpcSpawn
                        {
                            MapId = mapId,
                            NpcId = npcId,
                            Cell = cell,
                            Orientation = entry.TryGetProperty("orientation", out var o) && o.TryGetInt32(out int f)
                                ? f : DefaultOrientation,
                            Criterion = entry.TryGetProperty("criterion", out var shown) && shown.ValueKind == JsonValueKind.String
                                ? shown.GetString() ?? ""
                                : "",
                            ReplacedBy = (int)Long(entry, "replacedBy"),
                        };
                    }

                    var listed = new HashSet<int>();
                    foreach (var key in wanted.Keys) listed.Add(key.NpcId);
                    var there = new List<NpcSpawnKey>();
                    foreach (var (key, row) in here)
                    {
                        if (wanted.ContainsKey(key)) continue;
                        // The captures were walked outside the yearly events, so an NPC that only
                        // comes with one -- the Kwismas boatman in Madrestam's port, «Sc=90001» --
                        // could not be in them: an authored placement behind an event stays.
                        if (row.From.Layer == ContentLayer.Authored && NamesAnEvent(row.Value.Criterion)) continue;
                        // Nor could they see an NPC who only stands there for one step of a quest
                        // (Mistigris on the Sramvil cliff, «Qa=1935&Qo>13431&Qo<13434»): the walking
                        // character was not on that step, so the map's contents left him out. When the
                        // official map does list that NPC, its own cell wins and the hand guess goes.
                        if (row.From.Layer == ContentLayer.Authored && NamesAQuestState(row.Value.Criterion) &&
                            !listed.Contains(key.NpcId)) continue;
                        there.Add(key);
                    }
                    foreach (var key in there) store.Erase(key, from);
                    foreach (var (key, spawn) in wanted) store.Override(key, spawn, from);
                }
            }
            catch (Exception ex)
            {
                report?.Invoke($"[Content] {Path.GetFileName(path)} is unreadable: {ex.Message}");
            }
        }

        /// <summary>
        /// A criterion met when either one is: «(a)|(b)». An empty one is «always», and so is
        /// whatever it is joined to.
        /// </summary>
        internal static string EitherCriterion(string? first, string? second)
        {
            first ??= ""; second ??= "";
            if (first.Length == 0 || second.Length == 0) return "";
            if (first == second) return first;
            return $"({first})|({second})";
        }

        /// <summary>Whether a criterion asks for a yearly event or content switch, «Sc=…».</summary>
        internal static bool NamesAnEvent(string? criterion)
            => !string.IsNullOrEmpty(criterion) && criterion.Contains("Sc=", StringComparison.Ordinal);

        /// <summary>
        /// Whether a criterion asks for a quest's state: active «Qa», on an objective «Qo»,
        /// finished «Qf» or completable «Qc».
        /// </summary>
        internal static bool NamesAQuestState(string? criterion)
            => !string.IsNullOrEmpty(criterion) &&
               System.Text.RegularExpressions.Regex.IsMatch(criterion, @"(?<![A-Za-z])Q[aofc][=!<>]");

        /// <summary>
        /// The base layer: placements worked out from the quest catalogue.
        /// </summary>
        /// <remarks>
        /// Deliberately strict about the cell. A row without one is dropped rather than defaulted,
        /// because the cell is part of the key: a placement that fell back to cell 0 would key
        /// differently from the same NPC placed properly, and the map would show them both.
        /// </remarks>
        private static void ReadDerived(ContentStore<NpcSpawnKey, NpcSpawn> store, string? path,
                                        Action<string>? report)
        {
            if (string.IsNullOrEmpty(path) || !File.Exists(path)) return;

            var from = Origin.Base(Path.GetFileName(path));
            try
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(path));
                if (!doc.RootElement.TryGetProperty("spawns", out var list)) return;

                foreach (var entry in list.EnumerateArray())
                {
                    long mapId = Long(entry, "map");
                    int npcId = (int)Long(entry, "npc");
                    if (mapId == 0 || npcId == 0) continue;

                    if (!entry.TryGetProperty("cell", out var c) || !c.TryGetInt32(out int cell))
                    {
                        continue;
                    }

                    store.Put(new NpcSpawnKey(mapId, npcId, cell), new NpcSpawn
                    {
                        MapId = mapId,
                        NpcId = npcId,
                        Cell = cell,
                        Orientation = entry.TryGetProperty("orientation", out var o) && o.TryGetInt32(out int f)
                            ? f : DefaultOrientation,
                        // A quest giver stands there only once one of its quests is open to the
                        // character, under way or done (tools/derived_npc_criteria.py).
                        Criterion = entry.TryGetProperty("criterion", out var shown) && shown.ValueKind == JsonValueKind.String
                            ? shown.GetString() ?? ""
                            : "",
                    }, from);
                }
            }
            catch (Exception ex)
            {
                report?.Invoke($"[Content] {Path.GetFileName(path)} is unreadable: {ex.Message}");
            }
        }

        private static void ReadMeasured(ContentStore<NpcSpawnKey, NpcSpawn> store, string? path,
                                         Action<string>? report)
        {
            if (string.IsNullOrEmpty(path) || !File.Exists(path)) return;

            var from = Origin.Measured(Path.GetFileName(path));
            try
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(path));
                if (!doc.RootElement.TryGetProperty("npcs", out var list)) return;

                foreach (var entry in list.EnumerateArray())
                {
                    long mapId = Long(entry, "mapa");
                    int npcId = (int)Long(entry, "npc");
                    int cell = (int)Long(entry, "casilla");
                    if (mapId == 0 || npcId == 0) continue;

                    store.Put(new NpcSpawnKey(mapId, npcId, cell), new NpcSpawn
                    {
                        MapId = mapId,
                        NpcId = npcId,
                        Cell = cell,
                        Orientation = entry.TryGetProperty("orientacion", out var o) && o.TryGetInt32(out int f)
                            ? f : DefaultOrientation,
                    }, from);
                }
            }
            catch (Exception ex)
            {
                report?.Invoke($"[Content] {Path.GetFileName(path)} is unreadable: {ex.Message}");
            }
        }

        private static void ReadAuthored(ContentStore<NpcSpawnKey, NpcSpawn> store, string? path,
                                         Action<string>? report)
        {
            if (string.IsNullOrEmpty(path) || !File.Exists(path)) return;

            var from = Origin.Authored(Path.GetFileName(path));
            try
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(path));
                if (!doc.RootElement.TryGetProperty("spawns", out var list)) return;

                // The placements this file has already written, for two rows on one key.
                var written = new HashSet<NpcSpawnKey>();
                foreach (var entry in list.EnumerateArray())
                {
                    long mapId = Long(entry, "map");
                    int npcId = (int)Long(entry, "npc");
                    if (mapId == 0 || npcId == 0) continue;

                    if (!entry.TryGetProperty("cell", out var c) || !c.TryGetInt32(out int cell))
                    {
                        report?.Invoke($"[Content] npc {npcId} on map {mapId} has no cell; skipped. " +
                                       "The cell is part of what identifies a placement, because the " +
                                       "same NPC can stand several times on one map.");
                        continue;
                    }

                    var key = new NpcSpawnKey(mapId, npcId, cell);

                    // A tombstone: the row exists to say that Ankama's placement is not wanted. It
                    // has to be expressible without editing the generated file it came from,
                    // because that file is rewritten by a tool. Moving an NPC is one of these plus
                    // a plain row on the new cell.
                    if (entry.TryGetProperty("remove", out var gone) &&
                        gone.ValueKind == JsonValueKind.True)
                    {
                        store.Erase(key, from);
                        written.Remove(key);
                        continue;
                    }

                    // Whatever the row leaves out is taken from the placement underneath, if there
                    // is one: a row that only turns an NPC around does not have to repeat the rest.
                    store.TryGet(key, out var below);
                    string criterion = entry.TryGetProperty("criterion", out var shown) && shown.ValueKind == JsonValueKind.String
                        ? shown.GetString() ?? ""
                        : below.Value.Criterion ?? "";
                    // A second row of this file on the same NPC and cell is another time he stands
                    // there, not a correction of the first: NPC 6682 on map 220729859 stands on
                    // 426 «Qf=2446|Qa=2447» and again «Qf=2447». One NPC cannot stand twice on one
                    // cell, so the two become one placement shown when either criterion holds;
                    // the later row overwriting the earlier hid him for the whole of 2447.
                    if (written.Contains(key) && shown.ValueKind == JsonValueKind.String)
                        criterion = EitherCriterion(below.Value.Criterion, criterion);
                    store.Put(key, new NpcSpawn
                    {
                        MapId = mapId,
                        NpcId = npcId,
                        Cell = cell,
                        Orientation = entry.TryGetProperty("orientation", out var o) && o.TryGetInt32(out int f)
                            ? f
                            : (below.Value.Orientation != 0 ? below.Value.Orientation : DefaultOrientation),
                        Criterion = criterion,
                        ReplacedBy = entry.TryGetProperty("replacedBy", out _)
                            ? (int)Long(entry, "replacedBy")
                            : below.Value.ReplacedBy,
                    }, from);
                    written.Add(key);
                }
            }
            catch (Exception ex)
            {
                report?.Invoke($"[Content] {Path.GetFileName(path)} is unreadable: {ex.Message}");
            }
        }

        /// <summary>
        /// What the authored file has to say so that the world comes out the way somebody wants it.
        /// </summary>
        /// <remarks>
        /// This is the rule that keeps the authored layer a set of deltas instead of a copy, and it
        /// is a rule rather than a convention because getting it wrong is invisible. An editor that
        /// wrote out every placement it was showing would produce a file with 422 rows in it, and
        /// from that moment the measured file would never reach the world again: re-running
        /// <c>tools/extraer_npcs_reales.py</c> would fix a cell, and the fix would be shadowed by a
        /// copy nobody remembered making.
        ///
        /// So only three things are written: rows that are not in the measured layer at all, rows
        /// that are there but different, and tombstones for rows that were there and are not
        /// wanted. Everything the two agree on is left to the measured file, where it belongs.
        /// </remarks>
        public static (List<NpcSpawn> Rows, List<NpcSpawnKey> Removed) Delta(
            IReadOnlyDictionary<NpcSpawnKey, NpcSpawn> measured,
            IReadOnlyDictionary<NpcSpawnKey, NpcSpawn> wanted)
        {
            var rows = new List<NpcSpawn>();
            var removed = new List<NpcSpawnKey>();

            foreach (var pair in wanted)
            {
                if (measured.TryGetValue(pair.Key, out var already) &&
                    already.Orientation == pair.Value.Orientation &&
                    string.Equals(already.Criterion ?? "", pair.Value.Criterion ?? "", StringComparison.Ordinal))
                {
                    continue;
                }

                rows.Add(pair.Value);
            }

            foreach (var pair in measured)
            {
                if (!wanted.ContainsKey(pair.Key)) removed.Add(pair.Key);
            }

            return (rows, removed);
        }

        /// <summary>
        /// Applies only edited keys, preserving other rows and metadata. Null removes an override;
        /// tombstones remove generated rows.
        /// </summary>
        public static void SaveChanges(string path, IReadOnlyDictionary<NpcSpawnKey, NpcSpawn?> changes,
                                       ISet<NpcSpawnKey> tombstones,
                                       IReadOnlyDictionary<NpcSpawnKey, NpcSpawnKey>? moves = null,
                                       Action? beforeReplace = null)
        {
            var root = JsonNode.Parse(File.ReadAllText(path)) as JsonObject
                ?? throw new InvalidDataException("NPC spawn file must be a JSON object.");
            if (root["spawns"] is not JsonArray)
                throw new InvalidDataException("NPC spawn file must contain a spawns array.");

            var original = (JsonArray)root["spawns"]!;
            var grouped = new Dictionary<NpcSpawnKey, List<JsonObject>>();
            foreach (var node in original)
            {
                if (node is not JsonObject row || !TryKey(row, out var key)) continue;
                if (!grouped.TryGetValue(key, out var list)) grouped[key] = list = new List<JsonObject>();
                list.Add(row);
            }

            var output = new JsonArray();
            foreach (var node in original)
            {
                if (node is JsonObject row && TryKey(row, out var key) && changes.ContainsKey(key))
                    continue;
                output.Add(node?.DeepClone());
            }
            foreach (var (key, value) in changes)
            {
                if (value == null && !tombstones.Contains(key)) continue;
                NpcSpawnKey source = key;
                if (moves != null)
                    foreach (var move in moves)
                        if (move.Value.Equals(key)) { source = move.Key; break; }

                grouped.TryGetValue(source, out var originals);
                if (originals is { Count: > 1 })
                {
                    if (value is NpcSpawn moved && !source.Equals(key))
                    {
                        string? combined = null;
                        foreach (var originalRow in originals)
                        {
                            if (originalRow["criterion"] is not JsonValue cv ||
                                !cv.TryGetValue<string>(out string? text) || text == null ||
                                originalRow["remove"]?.GetValue<bool>() == true)
                                throw new InvalidDataException($"Cannot safely move duplicate placement {source}; edit it in JSON.");
                            combined = combined == null ? text : EitherCriterion(combined, text);
                        }
                        if (!string.Equals(combined ?? "", moved.Criterion ?? "", StringComparison.Ordinal))
                            throw new InvalidDataException($"Cannot rewrite duplicate authored placement {source}; edit it in JSON.");
                        foreach (var originalRow in originals)
                        {
                            var copy = (JsonObject)originalRow.DeepClone();
                            copy["map"] = key.MapId;
                            copy["npc"] = key.NpcId;
                            copy["cell"] = key.Cell;
                            copy["orientation"] = moved.Orientation;
                            output.Add(copy);
                        }
                        continue;
                    }
                    // A move retains the originals at the destination, not on its tombstone.
                    if (value == null && moves != null && moves.ContainsKey(key))
                        originals = null;
                    else
                        throw new InvalidDataException($"Cannot rewrite duplicate authored placement {source}; edit it in JSON.");
                }

                var entry = originals is { Count: 1 }
                    ? (JsonObject)originals[0].DeepClone() : new JsonObject();
                entry["map"] = key.MapId;
                entry["npc"] = key.NpcId;
                entry["cell"] = key.Cell;
                if (value is NpcSpawn spawn)
                {
                    entry.Remove("remove");
                    entry["orientation"] = spawn.Orientation;
                    entry["criterion"] = spawn.Criterion ?? "";
                }
                else
                {
                    entry.Remove("orientation");
                    entry.Remove("criterion");
                    entry["remove"] = true;
                }
                output.Add(entry);
            }
            root["spawns"] = output;
            var options = new JsonSerializerOptions
            {
                WriteIndented = true,
                Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
            };
            string? folder = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(folder)) Directory.CreateDirectory(folder);
            string temporary = path + ".writing." + Guid.NewGuid().ToString("N");
            try
            {
                File.WriteAllBytes(temporary, ContentJsonFormatting.Prepare(path,
                    System.Text.Encoding.UTF8.GetBytes(root.ToJsonString(options)),
                    "spawns", new[] { "map", "npc", "cell" }));
                beforeReplace?.Invoke();
                File.Move(temporary, path, overwrite: true);
            }
            finally
            {
                if (File.Exists(temporary)) File.Delete(temporary);
            }
        }

        private static bool TryKey(JsonObject row, out NpcSpawnKey key)
        {
            key = default;
            if (row["map"] is not JsonValue map || !map.TryGetValue<long>(out long m) ||
                row["npc"] is not JsonValue npc || !npc.TryGetValue<int>(out int n) ||
                row["cell"] is not JsonValue cell || !cell.TryGetValue<int>(out int c))
                return false;
            key = new NpcSpawnKey(m, n, c);
            return true;
        }

        /// <summary>
        /// Writes the authored file: the rows a person added or changed, and the tombstones.
        /// </summary>
        /// <remarks>
        /// Preserved order and a temporary file, for the same two reasons as every other authored file:
        /// a one-line change should give a one-line diff, and closing the editor mid-write must not
        /// leave half a JSON file where the server will look for one.
        /// </remarks>
        public static void Save(string path, IEnumerable<NpcSpawn> rows, IEnumerable<NpcSpawnKey> removed,
                                IEnumerable<string>? comment = null)
        {
            var ordered = new List<NpcSpawn>(rows);
            ordered.Sort((a, b) =>
            {
                int byMap = a.MapId.CompareTo(b.MapId);
                if (byMap != 0) return byMap;
                int byCell = a.Cell.CompareTo(b.Cell);
                return byCell != 0 ? byCell : a.NpcId.CompareTo(b.NpcId);
            });

            var tombstones = new List<NpcSpawnKey>(removed);
            tombstones.Sort((a, b) =>
            {
                int byMap = a.MapId.CompareTo(b.MapId);
                if (byMap != 0) return byMap;
                int byCell = a.Cell.CompareTo(b.Cell);
                return byCell != 0 ? byCell : a.NpcId.CompareTo(b.NpcId);
            });

            using var buffer = new MemoryStream();
            using (var writer = new Utf8JsonWriter(buffer, new JsonWriterOptions
            {
                Indented = true,
                Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
            }))
            {
                writer.WriteStartObject();

                writer.WritePropertyName("_comment");
                writer.WriteStartArray();
                foreach (string line in comment ?? DefaultComment) writer.WriteStringValue(line);
                writer.WriteEndArray();

                writer.WritePropertyName("spawns");
                writer.WriteStartArray();

                foreach (var spawn in ordered)
                {
                    writer.WriteStartObject();
                    writer.WriteNumber("map", spawn.MapId);
                    writer.WriteNumber("npc", spawn.NpcId);
                    writer.WriteNumber("cell", spawn.Cell);
                    writer.WriteNumber("orientation", spawn.Orientation);
                    writer.WriteString("criterion", spawn.Criterion ?? "");
                    writer.WriteEndObject();
                }

                foreach (var key in tombstones)
                {
                    writer.WriteStartObject();
                    writer.WriteNumber("map", key.MapId);
                    writer.WriteNumber("npc", key.NpcId);
                    writer.WriteNumber("cell", key.Cell);
                    writer.WriteBoolean("remove", true);
                    writer.WriteEndObject();
                }

                writer.WriteEndArray();
                writer.WriteEndObject();
            }

            string? folder = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(folder)) Directory.CreateDirectory(folder);

            string temporary = path + ".writing";
            File.WriteAllBytes(temporary, ContentJsonFormatting.Prepare(path, buffer.ToArray(),
                "spawns", new[] { "map", "npc", "cell" }, preserveComment: comment == null));
            File.Move(temporary, path, overwrite: true);
        }

        private static readonly string[] DefaultComment =
        {
            "The authored layer for NPC placements. Nothing regenerates this file: it is the only",
            "one a person edits by hand, and it wins over datos/npcs_reales.json, which a tool",
            "rewrites.",
            "",
            "One row per placement: map, npc AND cell. The cell identifies it because the same NPC",
            "can stand several times on one map - 18 of them do. Moving one is a remove plus a new",
            "row.",
            "",
            "  { \"map\": 241438721, \"npc\": 1088, \"cell\": 260, \"orientation\": 3 }   place or re-face",
            "  { \"map\": 241438721, \"npc\": 1088, \"cell\": 260, \"remove\": true }    take that one out",
            "",
            "Only what differs from the measured file is here. A copy of everything would mean the",
            "next regeneration never reached the world again, and nobody would notice.",
        };

        private static long Long(JsonElement element, string name)
            => element.TryGetProperty(name, out var value) && value.TryGetInt64(out long number) ? number : 0;
    }
}
