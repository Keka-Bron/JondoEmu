using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace Jondo.Unity.World.Content
{
    /// <summary>One monster of a group: which it is, and how hard.</summary>
    public sealed class MobMemberSpec
    {
        public JsonElement Raw { get; init; }

        public int MonsterId { get; init; }

        /// <summary>
        /// Which of its grades, from 0.
        /// </summary>
        /// <remarks>
        /// Up to the sixth. Five was the cap, measured on three hundred wild monsters that never
        /// went past it; then the kanojedo's level-200 Puch Ingball turned up in two captures
        /// travelling as grade 6 -- <c>f2=200 f4=6</c> -- drawn and hoverable, because the
        /// client's own data gives that monster six grades. The cap is the monster's, not a
        /// number: what the client knows for it, it accepts.
        /// </remarks>
        public int Grade { get; init; }

        public override string ToString() => $"{MonsterId} grade {Grade}";
    }

    /// <summary>A group of monsters standing on a cell.</summary>
    public sealed class MobGroupSpawn
    {
        /// <summary>Original authored fields, including metadata not edited by Studio.</summary>
        public JsonElement Raw { get; init; }

        public long MapId { get; init; }

        /// <summary>Its id. Stable, because a tombstone has to be able to name it next time.</summary>
        public long GroupId { get; init; }

        public int Cell { get; init; }

        /// <summary>
        /// Which way it faces, 1 to 7; south-east when the file does not say.
        /// </summary>
        /// <remarks>
        /// A generated group faces 1 and nobody notices; the six Puch Ingball of the kanojedo are
        /// measured facing 5, 1, 3, 3, 1 and 3, and a training dummy that stands where the
        /// capture put it but looks the other way is the kind of wrong that is visible.
        /// </remarks>
        public int Orientation { get; init; } = 1;

        /// <summary>
        /// How long a character's turn lasts in a fight against this group, in tenths of a second;
        /// 0 when the file does not say, and the fight's rules decide (FightHandler.TurnDeciseconds).
        /// </summary>
        /// <remarks>
        /// The guided tutorial's Puch celestial gives 6000, ten minutes, in the capture of the whole
        /// tutorial, where its other two fights give 300: the player reads the tutorial's bubbles
        /// in his first turns.
        /// </remarks>
        public int PlayerTurn { get; init; }

        /// <summary>Use the existing dungeon-size scaling for this authored world encounter.</summary>
        public bool Modular { get; init; }

        public IReadOnlyList<MobMemberSpec> Members { get; init; } = Array.Empty<MobMemberSpec>();

        /// <summary>
        /// Who sees the group, in the client's criterion language; empty for everyone.
        /// </summary>
        /// <remarks>
        /// Judged per character: a group only some can see is shown to them alone and only they
        /// can attack it. Pandala's dead tanukis (quest 2198) are there for whoever holds the
        /// Souffle d'airgile blessing and has not beaten them in the last hour:
        /// <c>PO=23635&amp;PO!23631</c>.
        /// </remarks>
        public string Criterion { get; init; } = "";

        /// <summary>
        /// Items each winner is given when the fight against this group is won, one of each.
        /// </summary>
        /// <remarks>
        /// The markers a per-player respawn is made of: the item is held, the criterion says
        /// <c>PO!</c> it, the group is gone for that character until the item's lifetime ends
        /// (items/lifetimes.json).
        /// </remarks>
        public IReadOnlyList<int> WinItems { get; init; } = Array.Empty<int>();

        /// <summary>
        /// Monsters that fight on the character's side when this group is attacked («allies»):
        /// the robot prototypes of «Faut pas pousser» (1704). Empty for a plain group.
        /// </summary>
        public IReadOnlyList<MobMemberSpec> Allies { get; init; } = Array.Empty<MobMemberSpec>();

        /// <summary>Why the group is where it is, kept across a save.</summary>
        public string Why { get; init; } = "";

        public MobGroupKey Key => new MobGroupKey(MapId, GroupId);

        public override string ToString()
            => $"{Members.Count} monster(s) on map {MapId}, cell {Cell}";
    }

    /// <summary>Which group this is: one map, one id.</summary>
    public readonly struct MobGroupKey : IEquatable<MobGroupKey>
    {
        public MobGroupKey(long mapId, long groupId)
        {
            MapId = mapId;
            GroupId = groupId;
        }

        public long MapId { get; }

        public long GroupId { get; }

        public bool Equals(MobGroupKey other) => MapId == other.MapId && GroupId == other.GroupId;
        public override bool Equals(object? obj) => obj is MobGroupKey other && Equals(other);
        public override int GetHashCode() => HashCode.Combine(MapId, GroupId);
        public override string ToString() => $"{MapId}/{GroupId}";
    }

    /// <summary>
    /// Monster groups put somewhere on purpose, and Ankama's own taken away.
    /// </summary>
    /// <remarks>
    /// The 38,744 groups in <c>world.db</c> are Ankama's placement and are regenerated with it, so
    /// neither adding to them nor removing from them can be done in that file. Both are wanted:
    /// custom content needs groups where the client's data has none, and the veto that keeps
    /// monsters out of houses and off zaaps is a rule, not a judgement about any particular group.
    ///
    /// The level of each member is deliberately <em>not</em> stored. It follows from the monster
    /// and the grade, the server already works it out, and writing it down would be a second copy
    /// of a derived number that goes stale the day a grade table changes.
    /// </remarks>
    public static class MobGroupContent
    {
        /// <summary>The authored file, relative to the content root.</summary>
        public const string AuthoredFile = "monsters/groups.json";

        /// <summary>
        /// Where ids for groups placed by hand start, going down.
        /// </summary>
        /// <remarks>
        /// The measured groups run from -1,000,000 to -1,038,743, and the runtime hands out more
        /// from the same band as maps are generated. Starting here leaves room for nearly a million
        /// more of Ankama's before the two could ever meet, and it means a glance at an id says
        /// which kind it is.
        /// </remarks>
        public const long FirstAuthoredId = -2_000_000;

        /// <summary>
        /// The highest grade index a written group may ask for: the sixth. See
        /// <see cref="MobMemberSpec.Grade"/> for why six and not five.
        /// </summary>
        public const int MaxGrade = 5;

        public static ContentStore<MobGroupKey, MobGroupSpawn> Load(string? authoredPath,
                                                                    Action<string>? report = null)
        {
            var store = new ContentStore<MobGroupKey, MobGroupSpawn>();
            if (string.IsNullOrEmpty(authoredPath) || !File.Exists(authoredPath)) return store;

            var from = Origin.Authored(Path.GetFileName(authoredPath));
            try
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(authoredPath));
                if (!doc.RootElement.TryGetProperty("groups", out var list)) return store;

                foreach (var entry in list.EnumerateArray())
                {
                    long mapId = Number(entry, "map");
                    long groupId = Number(entry, "group");
                    if (mapId == 0 || groupId == 0) continue;

                    var key = new MobGroupKey(mapId, groupId);

                    if (entry.TryGetProperty("remove", out var gone) && gone.ValueKind == JsonValueKind.True)
                    {
                        store.Erase(key, from);
                        continue;
                    }

                    var members = new List<MobMemberSpec>();
                    if (entry.TryGetProperty("members", out var array) && array.ValueKind == JsonValueKind.Array)
                    {
                        foreach (var member in array.EnumerateArray())
                        {
                            int monsterId = (int)Number(member, "monster");
                            if (monsterId == 0) continue;

                            members.Add(new MobMemberSpec
                            {
                                Raw = member.Clone(),
                                MonsterId = monsterId,
                                Grade = Math.Clamp((int)Number(member, "grade"), 0, MaxGrade),
                            });
                        }
                    }

                    var allies = new List<MobMemberSpec>();
                    if (entry.TryGetProperty("allies", out var besideArray) && besideArray.ValueKind == JsonValueKind.Array)
                    {
                        foreach (var member in besideArray.EnumerateArray())
                        {
                            int monsterId = (int)Number(member, "monster");
                            if (monsterId == 0) continue;
                            allies.Add(new MobMemberSpec { Raw = member.Clone(), MonsterId = monsterId, Grade = Math.Clamp((int)Number(member, "grade"), 0, MaxGrade) });
                        }
                    }

                    if (members.Count == 0)
                    {
                        report?.Invoke($"[Content] the group {groupId} on map {mapId} has no monsters " +
                                       "in it; skipped.");
                        continue;
                    }

                    store.Put(key, new MobGroupSpawn
                    {
                        Raw = entry.Clone(),
                        MapId = mapId,
                        GroupId = groupId,
                        Cell = (int)Number(entry, "cell"),
                        Orientation = entry.TryGetProperty("orientation", out var facing)
                            ? Math.Clamp(facing.GetInt32(), 0, 7) : 1,
                        PlayerTurn = (int)Math.Clamp(Number(entry, "playerTurn"), 0, int.MaxValue),
                        Members = members,
                        Allies = allies,
                        Modular = entry.TryGetProperty("modular", out var modular) && modular.ValueKind == JsonValueKind.True,
                        Criterion = Text(entry, "criterion"),
                        WinItems = Numbers(entry, "winItems"),
                        Why = Text(entry, "why"),
                    }, from);
                }
            }
            catch (Exception ex)
            {
                report?.Invoke($"[Content] {Path.GetFileName(authoredPath)} is unreadable: {ex.Message}");
            }

            return store;
        }

        /// <summary>An id no group in this set is using yet.</summary>
        public static long NextId(IEnumerable<MobGroupSpawn> already)
        {
            long lowest = FirstAuthoredId + 1;
            foreach (var group in already)
            {
                if (group.GroupId < lowest) lowest = group.GroupId;
            }

            return lowest - 1;
        }

        public static void Save(string path, IEnumerable<MobGroupSpawn> groups,
                                IEnumerable<MobGroupKey> removed, IEnumerable<string>? comment = null)
        {
            var tombstoneFields = new Dictionary<MobGroupKey, JsonElement>();
            if (File.Exists(path))
            {
                using var original = JsonDocument.Parse(File.ReadAllText(path));
                if (original.RootElement.TryGetProperty("groups", out var entries))
                    foreach (var entry in entries.EnumerateArray())
                        if (entry.TryGetProperty("remove", out var gone) && gone.ValueKind == JsonValueKind.True)
                            tombstoneFields[new MobGroupKey(Number(entry, "map"), Number(entry, "group"))] = entry.Clone();
            }
            var ordered = new List<MobGroupSpawn>(groups);
            ordered.Sort((a, b) =>
            {
                int byMap = a.MapId.CompareTo(b.MapId);
                return byMap != 0 ? byMap : b.GroupId.CompareTo(a.GroupId);
            });

            var tombstones = new List<MobGroupKey>(removed);
            tombstones.Sort((a, b) =>
            {
                int byMap = a.MapId.CompareTo(b.MapId);
                return byMap != 0 ? byMap : b.GroupId.CompareTo(a.GroupId);
            });

            using var buffer = new MemoryStream();
            using (var writer = new Utf8JsonWriter(buffer, new JsonWriterOptions
            {
                Indented = true,
                Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
            }))
            {
                writer.WriteStartObject();

                writer.WritePropertyName("_comment");
                writer.WriteStartArray();
                foreach (string line in comment ?? DefaultComment) writer.WriteStringValue(line);
                writer.WriteEndArray();

                writer.WritePropertyName("groups");
                writer.WriteStartArray();

                foreach (var group in ordered)
                {
                    writer.WriteStartObject();
                    WriteUnknown(writer, group.Raw, GroupFields);
                    writer.WriteNumber("map", group.MapId);
                    writer.WriteNumber("group", group.GroupId);
                    writer.WriteNumber("cell", group.Cell);
                    // Saved as read: a save from the Studio used to drop them.
                    if (group.Orientation != 1 || HasField(group.Raw, "orientation")) writer.WriteNumber("orientation", group.Orientation);
                    if (group.PlayerTurn > 0 || HasField(group.Raw, "playerTurn")) writer.WriteNumber("playerTurn", group.PlayerTurn);
                    if (group.Modular || HasField(group.Raw, "modular")) writer.WriteBoolean("modular", group.Modular);
                    if (group.Criterion.Length > 0 || HasField(group.Raw, "criterion")) writer.WriteString("criterion", group.Criterion);
                    if (group.WinItems.Count > 0 || HasField(group.Raw, "winItems"))
                    {
                        writer.WritePropertyName("winItems");
                        writer.WriteStartArray();
                        foreach (int item in group.WinItems) writer.WriteNumberValue(item);
                        writer.WriteEndArray();
                    }

                    if (group.Allies.Count > 0 || HasField(group.Raw, "allies"))
                    {
                        writer.WritePropertyName("allies");
                        writer.WriteStartArray();
                        foreach (var ally in group.Allies)
                        {
                            writer.WriteStartObject();
                            WriteUnknown(writer, ally.Raw, MemberFields);
                            writer.WriteNumber("monster", ally.MonsterId);
                            writer.WriteNumber("grade", ally.Grade);
                            writer.WriteEndObject();
                        }
                        writer.WriteEndArray();
                    }

                    if (group.Why.Length > 0 || HasField(group.Raw, "why")) writer.WriteString("why", group.Why);

                    writer.WritePropertyName("members");
                    writer.WriteStartArray();
                    foreach (var member in group.Members)
                    {
                        writer.WriteStartObject();
                        WriteUnknown(writer, member.Raw, MemberFields);
                        writer.WriteNumber("monster", member.MonsterId);
                        writer.WriteNumber("grade", member.Grade);
                        writer.WriteEndObject();
                    }

                    writer.WriteEndArray();
                    writer.WriteEndObject();
                }

                foreach (var key in tombstones)
                {
                    writer.WriteStartObject();
                    if (tombstoneFields.TryGetValue(key, out var raw)) WriteUnknown(writer, raw, TombstoneFields);
                    writer.WriteNumber("map", key.MapId);
                    writer.WriteNumber("group", key.GroupId);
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
                "groups", new[] { "map", "group" }, preserveComment: comment == null));
            File.Move(temporary, path, overwrite: true);
        }

        private static readonly HashSet<string> GroupFields = new(StringComparer.Ordinal)
        {
            "map", "group", "cell", "orientation", "playerTurn", "modular", "criterion",
            "winItems", "allies", "why", "members", "remove",
        };
        private static readonly HashSet<string> MemberFields = new(StringComparer.Ordinal) { "monster", "grade" };
        private static readonly HashSet<string> TombstoneFields = new(StringComparer.Ordinal) { "map", "group", "remove" };

        private static bool HasField(JsonElement raw, string name)
            => raw.ValueKind == JsonValueKind.Object && raw.TryGetProperty(name, out _);

        private static void WriteUnknown(Utf8JsonWriter writer, JsonElement raw, HashSet<string> known)
        {
            if (raw.ValueKind != JsonValueKind.Object) return;
            foreach (var property in raw.EnumerateObject())
                if (!known.Contains(property.Name)) property.WriteTo(writer);
        }

        private static long Number(JsonElement element, string name)
            => element.TryGetProperty(name, out var value) && value.TryGetInt64(out long number) ? number : 0;

        private static string Text(JsonElement element, string name)
            => element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
                ? (value.GetString() ?? "").Trim() : "";

        private static IReadOnlyList<int> Numbers(JsonElement element, string name)
        {
            if (!element.TryGetProperty(name, out var array) || array.ValueKind != JsonValueKind.Array)
                return Array.Empty<int>();

            var numbers = new List<int>();
            foreach (var value in array.EnumerateArray())
            {
                if (value.TryGetInt32(out int number) && number > 0) numbers.Add(number);
            }

            return numbers;
        }

        private static readonly string[] DefaultComment =
        {
            "Monster groups put somewhere on purpose, and Ankama's own taken away.",
            "",
            "The 38,744 groups in world.db are Ankama's placement and are regenerated with it, so",
            "neither adding to them nor removing from them can be done in that file.",
            "",
            "  { \"map\": 241438721, \"group\": -2000000, \"cell\": 327,",
            "    \"members\": [ { \"monster\": 2549, \"grade\": 0 } ] }",
            "  { \"map\": 241438721, \"group\": -1000000, \"remove\": true }",
            "",
            "Ids for groups placed by hand start at -2000000 and go down. The measured ones run",
            "from -1000000 to -1038743, so the two bands cannot meet and an id says which kind it",
            "is at a glance.",
            "",
            "The level of a member is not written down. It follows from the monster and the grade,",
            "the server works it out, and a second copy of a derived number goes stale the day a",
            "grade table changes.",
            "",
            "Optional per group:",
            "  \"criterion\": \"PO=23635&PO!23631\"  who sees it, judged per character; the others",
            "                                    are not sent it and cannot attack it.",
            "  \"winItems\": [ 23631 ]             given to each winner; with a PO! criterion and a",
            "                                    lifetime in items/lifetimes.json, a per-player respawn.",
            "  \"why\": \"...\"                     where the placement comes from.",
        };
    }
}
