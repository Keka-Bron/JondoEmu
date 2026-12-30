using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace Jondo.Unity.World.Content
{
    /// <summary>
    /// One passage: an element you click on one map, and where it puts you on another.
    /// </summary>
    /// <remarks>
    /// <see cref="ElementId"/> is not ours to invent. The client draws interactive elements from
    /// its own map data, so a passage can only hang off an element that is already standing there —
    /// 46,309 of them across 9,840 maps. Writing a passage on a cell with no element gives a door
    /// nobody can see or click.
    /// An actor-owned passage sets <see cref="NpcId"/>: ElementId then only identifies the route
    /// referenced by the actor's dialogue and is never declared as a map interactive.
    /// </remarks>
    public readonly struct Passage
    {
        public long SourceMapId { get; init; }

        /// <summary>The native map element, or a route key when <see cref="NpcId"/> is set.</summary>
        public long ElementId { get; init; }

        /// <summary>An actor that owns this passage, instead of a map interactive. Zero for normal passages.</summary>
        public int NpcId { get; init; }

        public int SourceCell { get; init; }

        /// <summary>Which drawing the element uses. Kept so the editor can show what it looks like.</summary>
        public int GfxId { get; init; }

        public int InteractiveType { get; init; }

        public int SkillId { get; init; }

        /// <summary>Client display skills in the order they precede the traversal skill.</summary>
        public IReadOnlyList<int>? MarkerSkills { get; init; }

        public long DestinationMapId { get; init; }

        public int DestinationCell { get; init; }

        /// <summary>Allow this passage to land on a walkable edge connected to the map interior.</summary>
        public bool AllowBorderLanding { get; init; }

        /// <summary>
        /// What whoever takes it has to meet, in the criterion language; empty for anybody. A
        /// vilinsekt's hideout opens only to the rikiki wand worn: «POE15990,1».
        /// </summary>
        public string Criterion { get; init; }

        /// <summary>
        /// Where it leads instead while <see cref="InsteadWhen"/> holds («insteadToMap», «insteadToCell»,
        /// «insteadWhen»): the bank's door into the smoke-filled bank of «The Tymador Job» once the
        /// smoke fairy is hidden. Zero when the door always leads to the same place.
        /// </summary>
        public long InsteadMapId { get; init; }

        public int InsteadCell { get; init; }

        public string InsteadWhen { get; init; }

        /// <summary>
        /// The information message said when <see cref="Criterion"/> does not hold, or zero for the
        /// generic refusal («refusal»): Astrub's holes for the shrunk say 449 on the official server,
        /// the same as every other way in for the small; Bonta's stair for the highest ranks, 811.
        /// </summary>
        public int Refusal { get; init; }

        /// <summary>
        /// The refusal's message type («refusalType»), as the official server sent it: 449 came as an
        /// error (1), Bonta's 811 as information (0, the default). Measured 2026-11-21.
        /// </summary>
        public int RefusalType { get; init; }

        /// <summary>The kamas taken from whoever travels («fare»): a ship's crossing. Zero for free.</summary>
        public int Fare { get; init; }

        /// <summary>
        /// Further rows on the same element, each with its own criterion, in the file's order: one
        /// element that leads to a different place at each step (Yova Etna's crystal ball, a vision
        /// per step of «Los senderos de la guerra»). The first whose criterion holds leads.
        /// </summary>
        public IReadOnlyList<Passage>? Alternatives { get; init; }

        public override string ToString()
            => $"{SourceMapId}/{ElementId} → {DestinationMapId}@{DestinationCell}";
    }

    /// <summary>
    /// What identifies a passage: the element it hangs off.
    /// </summary>
    /// <remarks>
    /// The element and not the cell, because the element is what the player clicks and what the
    /// client sends back. Two elements can share a cell; one element is one door.
    /// </remarks>
    public readonly struct PassageKey : IEquatable<PassageKey>
    {
        public PassageKey(long sourceMapId, long elementId)
        {
            SourceMapId = sourceMapId;
            ElementId = elementId;
        }

        public long SourceMapId { get; }

        public long ElementId { get; }

        public bool Equals(PassageKey other)
            => SourceMapId == other.SourceMapId && ElementId == other.ElementId;

        public override bool Equals(object? obj) => obj is PassageKey other && Equals(other);
        public override int GetHashCode() => HashCode.Combine(SourceMapId, ElementId);
        public override string ToString() => $"{SourceMapId}/{ElementId}";
    }

    /// <summary>
    /// The passages somebody decided on, kept apart from the ones that were extracted.
    /// </summary>
    /// <remarks>
    /// The 3,815 passages in <c>world.db</c> came out of two community catalogues for older client
    /// versions, and the table is rebuilt whenever the database is. So a passage added there would
    /// vanish on the next regeneration, silently — which is the whole reason this layer exists.
    ///
    /// This is the piece the architecture document calls the highest value per hour in the project,
    /// and the reason is concrete: <b>a house with its own interior is two passages</b>, and there
    /// is no other way to make one.
    /// </remarks>
    public static class TeleportContent
    {
        /// <summary>The authored file, relative to the content root.</summary>
        public const string AuthoredFile = "interactives/teleports.json";

        public static ContentStore<PassageKey, Passage> Load(string? authoredPath,
                                                             Action<string>? report = null)
        {
            var store = new ContentStore<PassageKey, Passage>();
            if (string.IsNullOrEmpty(authoredPath) || !File.Exists(authoredPath)) return store;

            var from = Origin.Authored(Path.GetFileName(authoredPath));
            try
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(authoredPath));
                if (doc.RootElement.ValueKind != JsonValueKind.Object ||
                    !doc.RootElement.TryGetProperty("passages", out var list) ||
                    list.ValueKind != JsonValueKind.Array)
                    throw new InvalidDataException("The passage file must contain a passages array.");

                foreach (var entry in list.EnumerateArray())
                {
                    long map = Long(entry, "map");
                    long element = Long(entry, "element");
                    if (map == 0 || element == 0)
                        throw new InvalidDataException("A passage row has no valid map or element.");

                    var key = new PassageKey(map, element);

                    if (entry.TryGetProperty("remove", out var gone) &&
                        gone.ValueKind == JsonValueKind.True)
                    {
                        store.Erase(key, from);
                        continue;
                    }

                    int skillId = entry.TryGetProperty("skill", out var skill) && skill.TryGetInt32(out int id)
                        ? id : DefaultSkill;
                    var passage = new Passage
                    {
                        SourceMapId = map,
                        ElementId = element,
                        NpcId = (int)Long(entry, "npc"),
                        SourceCell = (int)Long(entry, "cell"),
                        GfxId = (int)Long(entry, "gfx"),
                        InteractiveType = (int)Long(entry, "type"),
                        SkillId = skillId,
                        MarkerSkills = ReadMarkerSkills(entry, skillId),
                        DestinationMapId = Long(entry, "toMap"),
                        DestinationCell = (int)Long(entry, "toCell"),
                        AllowBorderLanding = entry.TryGetProperty("allowBorderLanding", out var border)
                            && border.ValueKind == JsonValueKind.True,
                        Criterion = entry.TryGetProperty("criterion", out var criterion) &&
                                    criterion.ValueKind == JsonValueKind.String ? criterion.GetString() ?? "" : "",
                        InsteadMapId = Long(entry, "insteadToMap"),
                        InsteadCell = (int)Long(entry, "insteadToCell"),
                        InsteadWhen = entry.TryGetProperty("insteadWhen", out var instead) &&
                                      instead.ValueKind == JsonValueKind.String ? instead.GetString() ?? "" : "",
                        Refusal = (int)Long(entry, "refusal"),
                        RefusalType = (int)Long(entry, "refusalType"),
                        Fare = (int)Long(entry, "fare"),
                    };

                    // A second row on an element, both with a criterion, is another way the same
                    // element leads, not a replacement of the first.
                    if (store.TryGet(key, out var held) && held.Value is var first
                        && !string.IsNullOrEmpty(first.Criterion) && !string.IsNullOrEmpty(passage.Criterion))
                    {
                        var more = new List<Passage>(first.Alternatives ?? Array.Empty<Passage>()) { passage };
                        store.Put(key, first with { Alternatives = more }, from);
                        continue;
                    }

                    store.Put(key, passage, from);
                }
            }
            catch (Exception ex)
            {
                report?.Invoke($"[Content] {Path.GetFileName(authoredPath)} is unreadable: {ex.Message}");
            }

            return store;
        }

        /// <summary>
        /// The skill a passage offers: <b>184</b>, and not the 114 every extracted row declares.
        /// </summary>
        /// <remarks>
        /// Measured three independent ways, and they agree:
        ///
        /// <code>
        ///   Ankama's own world graph   5,629 of 5,719 interactive transitions use 184.
        ///                              114 appears ZERO times.
        ///   401 real captures          184 on 420 elements over 2,456 occurrences.
        ///                              114 on 23, and every one of them is a zaap.
        ///   what the server then does  skill 184 is followed by a map change 178 times;
        ///                              114 is followed by the zaap list 14 times.
        /// </code>
        ///
        /// 114 is not a passage at all — it is <em>Utilizar</em> on a zaap, which is why the client
        /// answers it with the zaap window. Our own log shows us emitting the pair (type 0, skill
        /// 114) 84 times: a pair that occurs <b>zero</b> times in the captures and zero times in
        /// Ankama's graph.
        ///
        /// 339 and 361 are real and are not alternatives: they are signpost skills — "Indicar una
        /// salida", "Panneau directionnel" — that ride alongside 184 on the same element and are
        /// never answered with a map change.
        /// </remarks>
        public const int DefaultSkill = 184;

        private static IReadOnlyList<int>? ReadMarkerSkills(JsonElement entry, int traversalSkill)
        {
            if (!entry.TryGetProperty("markerSkills", out var values) || values.ValueKind != JsonValueKind.Array)
                return null;
            var markers = new List<int>();
            foreach (var value in values.EnumerateArray())
            {
                if (value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out int id)
                    && id > 0 && id != traversalSkill && !markers.Contains(id))
                    markers.Add(id);
            }
            return markers;
        }

        /// <summary>
        /// The interactive type: <b>-1</b>, meaning the element has no special type.
        /// </summary>
        /// <remarks>
        /// Type 0 appears zero times in the 154 distinct types observed across the captures. The
        /// most common pair in the whole corpus is <c>(-1, 184)</c>, at 764 occurrences.
        /// </remarks>
        public const int DefaultType = -1;

        /// <summary>What every extracted row declares, which is what this replaces.</summary>
        public const int ExtractedSkill = 114;

        public static void Save(string path, IEnumerable<Passage> passages,
                                IEnumerable<PassageKey> removed, IEnumerable<string>? comment = null,
                                Action? beforeReplace = null)
        {
            using var original = File.Exists(path)
                ? JsonDocument.Parse(ContentJsonFormatting.WithoutBom(File.ReadAllBytes(path))) : null;
            var originalRows = new Dictionary<PassageKey, Queue<JsonElement>>();
            if (original != null)
            {
                if (original.RootElement.ValueKind != JsonValueKind.Object ||
                    !original.RootElement.TryGetProperty("passages", out var entries) ||
                    entries.ValueKind != JsonValueKind.Array)
                    throw new InvalidDataException("The passage file must contain a passages array.");

                var rootFields = new HashSet<string>(StringComparer.Ordinal);
                foreach (var property in original.RootElement.EnumerateObject())
                {
                    if (!rootFields.Add(property.Name))
                        throw new InvalidDataException($"The passage file contains {property.Name} more than once.");
                }

                foreach (var entry in entries.EnumerateArray())
                {
                    if (entry.ValueKind != JsonValueKind.Object ||
                        !entry.TryGetProperty("map", out var map) || map.ValueKind != JsonValueKind.Number ||
                        !map.TryGetInt64(out long mapId) || mapId == 0 ||
                        !entry.TryGetProperty("element", out var element) || element.ValueKind != JsonValueKind.Number ||
                        !element.TryGetInt64(out long elementId) || elementId == 0)
                        throw new InvalidDataException("The passage file contains a row without a valid map and element.");

                    ValidateFields(entry);
                    var key = new PassageKey(mapId, elementId);
                    if (!originalRows.TryGetValue(key, out var rows))
                        originalRows[key] = rows = new Queue<JsonElement>();
                    else if (!HasCriterion(entry) || rows.Any(row => !HasCriterion(row)))
                        throw new InvalidDataException($"The passage file has ambiguous duplicate rows for {key}.");
                    rows.Enqueue(entry);
                }
            }

            var ordered = new List<Passage>();
            foreach (var passage in passages)
            {
                ordered.Add(passage with { Alternatives = null });
                if (passage.Alternatives != null) ordered.AddRange(passage.Alternatives);
            }
            ordered = ordered.OrderBy(p => p.SourceMapId).ThenBy(p => p.ElementId).ToList();

            var tombstones = new List<PassageKey>(removed);
            tombstones.Sort((a, b) =>
            {
                int byMap = a.SourceMapId.CompareTo(b.SourceMapId);
                return byMap != 0 ? byMap : a.ElementId.CompareTo(b.ElementId);
            });

            using var buffer = new MemoryStream();
            using (var writer = new Utf8JsonWriter(buffer, new JsonWriterOptions
            {
                Indented = true,
                Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
            }))
            {
                writer.WriteStartObject();

                if (comment == null && original != null &&
                    original.RootElement.TryGetProperty("_comment", out var oldComment))
                {
                    writer.WritePropertyName("_comment");
                    oldComment.WriteTo(writer);
                }
                else
                {
                    writer.WritePropertyName("_comment");
                    writer.WriteStartArray();
                    foreach (string line in comment ?? DefaultComment) writer.WriteStringValue(line);
                    writer.WriteEndArray();
                }

                if (original != null)
                {
                    foreach (var property in original.RootElement.EnumerateObject())
                    {
                        if (property.Name is "_comment" or "passages") continue;
                        property.WriteTo(writer);
                    }
                }

                writer.WritePropertyName("passages");
                writer.WriteStartArray();

                foreach (var passage in ordered)
                {
                    writer.WriteStartObject();
                    writer.WriteNumber("map", passage.SourceMapId);
                    writer.WriteNumber("element", passage.ElementId);
                    if (passage.NpcId != 0) writer.WriteNumber("npc", passage.NpcId);
                    writer.WriteNumber("cell", passage.SourceCell);
                    if (passage.GfxId != 0) writer.WriteNumber("gfx", passage.GfxId);
                    writer.WriteNumber("type", passage.InteractiveType);
                    writer.WriteNumber("skill", passage.SkillId);
                    if (passage.MarkerSkills is { Count: > 0 } markers)
                    {
                        writer.WriteStartArray("markerSkills");
                        foreach (int marker in markers) writer.WriteNumberValue(marker);
                        writer.WriteEndArray();
                    }
                    writer.WriteNumber("toMap", passage.DestinationMapId);
                    writer.WriteNumber("toCell", passage.DestinationCell);
                    if (passage.AllowBorderLanding) writer.WriteBoolean("allowBorderLanding", true);
                    if (!string.IsNullOrEmpty(passage.Criterion)) writer.WriteString("criterion", passage.Criterion);
                    if (passage.InsteadMapId != 0)
                    {
                        writer.WriteNumber("insteadToMap", passage.InsteadMapId);
                        writer.WriteNumber("insteadToCell", passage.InsteadCell);
                        writer.WriteString("insteadWhen", passage.InsteadWhen ?? "");
                    }
                    if (passage.Refusal != 0) writer.WriteNumber("refusal", passage.Refusal);
                    if (passage.RefusalType != 0) writer.WriteNumber("refusalType", passage.RefusalType);
                    if (passage.Fare != 0) writer.WriteNumber("fare", passage.Fare);
                    WriteAdditionalFields(writer, originalRows, new PassageKey(passage.SourceMapId, passage.ElementId));
                    writer.WriteEndObject();
                }

                foreach (var key in tombstones)
                {
                    writer.WriteStartObject();
                    writer.WriteNumber("map", key.SourceMapId);
                    writer.WriteNumber("element", key.ElementId);
                    writer.WriteBoolean("remove", true);
                    WriteAdditionalFields(writer, originalRows, key);
                    writer.WriteEndObject();
                }

                writer.WriteEndArray();
                writer.WriteEndObject();
            }

            string? folder = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(folder)) Directory.CreateDirectory(folder);

            string temporary = path + "." + Guid.NewGuid().ToString("N") + ".writing";
            try
            {
                File.WriteAllBytes(temporary, ContentJsonFormatting.Prepare(path, buffer.ToArray(),
                    "passages", new[] { "map", "element" }, preserveComment: comment == null));
                beforeReplace?.Invoke();
                File.Move(temporary, path, overwrite: true);
            }
            finally
            {
                if (File.Exists(temporary)) File.Delete(temporary);
            }
        }

        private static readonly HashSet<string> PassageFields = new HashSet<string>(StringComparer.Ordinal)
        {
            "map", "element", "npc", "cell", "gfx", "type", "skill", "markerSkills",
            "toMap", "toCell", "allowBorderLanding", "criterion", "insteadToMap",
            "insteadToCell", "insteadWhen", "refusal", "refusalType", "fare", "remove",
        };

        private static bool HasCriterion(JsonElement entry)
            => entry.TryGetProperty("criterion", out var criterion) &&
               criterion.ValueKind == JsonValueKind.String && !string.IsNullOrEmpty(criterion.GetString());

        private static void ValidateFields(JsonElement entry)
        {
            var names = new HashSet<string>(StringComparer.Ordinal);
            foreach (var property in entry.EnumerateObject())
            {
                if (!names.Add(property.Name))
                    throw new InvalidDataException($"A passage contains the field {property.Name} more than once.");

                var value = property.Value;
                bool valid = property.Name switch
                {
                    "map" or "element" or "toMap" or "insteadToMap" =>
                        value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out _),
                    "npc" or "cell" or "gfx" or "type" or "skill" or "toCell" or
                    "insteadToCell" or "refusal" or "refusalType" or "fare" =>
                        value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out _),
                    "remove" or "allowBorderLanding" => value.ValueKind is JsonValueKind.True or JsonValueKind.False,
                    "criterion" or "insteadWhen" => value.ValueKind == JsonValueKind.String,
                    "markerSkills" => ValidMarkerSkills(entry, value),
                    _ => true,
                };
                if (!valid)
                    throw new InvalidDataException($"A passage contains an invalid {property.Name} field.");
            }
        }

        private static bool ValidMarkerSkills(JsonElement entry, JsonElement value)
        {
            if (value.ValueKind != JsonValueKind.Array) return false;
            int skill = entry.TryGetProperty("skill", out var given) &&
                        given.ValueKind == JsonValueKind.Number && given.TryGetInt32(out int id)
                ? id : DefaultSkill;
            var seen = new HashSet<int>();
            foreach (var marker in value.EnumerateArray())
            {
                if (marker.ValueKind != JsonValueKind.Number || !marker.TryGetInt32(out int markerId) ||
                    markerId <= 0 || markerId == skill || !seen.Add(markerId)) return false;
            }
            return true;
        }

        private static void WriteAdditionalFields(Utf8JsonWriter writer,
            Dictionary<PassageKey, Queue<JsonElement>> originalRows, PassageKey key)
        {
            if (!originalRows.TryGetValue(key, out var rows) || rows.Count == 0) return;
            foreach (var property in rows.Dequeue().EnumerateObject())
            {
                if (!PassageFields.Contains(property.Name)) property.WriteTo(writer);
            }
        }

        /// <summary>
        /// What is wrong with a set of passages, in words.
        /// </summary>
        /// <remarks>
        /// Checked before saving rather than after, because a passage that leads nowhere is a
        /// player standing in a doorway that does nothing, and it would be found on somebody else's
        /// machine days later.
        /// </remarks>
        public static IEnumerable<string> Complaints(IEnumerable<Passage> passages)
        {
            var byKey = new Dictionary<PassageKey, Passage>();
            foreach (var passage in passages) byKey[new PassageKey(passage.SourceMapId, passage.ElementId)] = passage;

            foreach (var passage in byKey.Values)
            {
                if (passage.DestinationMapId == 0)
                {
                    yield return $"the passage on map {passage.SourceMapId} leads nowhere.";
                    continue;
                }

                // A passage whose two ends are on the same map is NOT a mistake: there are 12 of
                // them in the extracted set. Warning about it would be an editor refusing real
                // content because it looked odd.

                if (passage.DestinationCell < 0 || passage.DestinationCell >= 560)
                {
                    yield return $"the passage on map {passage.SourceMapId} lands on cell " +
                                 $"{passage.DestinationCell}, which is not a cell.";
                }
            }
        }

        private static long Long(JsonElement element, string name)
            => element.TryGetProperty(name, out var value) && value.TryGetInt64(out long number) ? number : 0;

        private static readonly string[] DefaultComment =
        {
            "The authored layer for passages between maps. Nothing regenerates this file.",
            "",
            "A passage hangs off an interactive ELEMENT, and the element cannot be invented: the",
            "client draws them from its own map data, so a passage on a cell with no element is a",
            "door nobody can see. Pick from what the map already has.",
            "",
            "  { \"map\": 135169, \"element\": 499181, \"cell\": 224, \"type\": 0, \"skill\": 114,",
            "    \"toMap\": 135170, \"toCell\": 305 }        a passage",
            "  { \"map\": 135169, \"element\": 499181, \"remove\": true }   take one away",
            "",
            "The 3,815 passages in world.db came out of two community catalogues and are rebuilt",
            "with the database, so a passage added there would vanish on the next regeneration.",
            "That is what this file is for.",
        };
    }
}
