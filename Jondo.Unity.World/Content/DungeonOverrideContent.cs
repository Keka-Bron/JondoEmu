using System;
using System.Collections.Generic;
using System.IO;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Jondo.Unity.World.Content
{
    /// <summary>Sparse catalogue patches applied before the server derives room order and boss rooms.</summary>
    /// <remarks>
    /// One content tree serves every client version, so a patch may name a dungeon the running
    /// client's catalogue does not have: La Source's 208-225 exist from client 3.8 on, and a 3.6
    /// catalogue ends at 205. Such a patch is reported (<see cref="MissingTargets"/>) and left out,
    /// never thrown on; a malformed id or field still is.
    /// </remarks>
    public static class DungeonOverrideContent
    {
        public const string Property = "_overrides";

        /// <summary>The most monsters a written room size (<c>sizes</c>) asks beside its bosses.</summary>
        public const int MaxRoomSize = 8;

        private static readonly HashSet<string> Fields = new(StringComparer.Ordinal)
        {
            "name", "minLevel", "optimalLevel", "difficulty", "entrance", "exit", "rooms",
            "bosses", "keyring", "required", "autoGroup", "quarry", "roster", "empty", "sizes", "lineups",
        };
        private static readonly HashSet<string> AuthoredOnly = new(StringComparer.Ordinal)
        {
            "door", "doorMap", "bossAlone", "next", "hub", "alone", "lingering", "colours", "apart",
        };

        public static bool IsSupportedField(string field) => Fields.Contains(field);

        public static JsonObject? Overrides(JsonObject authored)
        {
            if (!authored.ContainsKey(Property)) return null;
            if (authored[Property] is not JsonObject overrides)
                throw new InvalidDataException($"{Property} must be an object.");
            ValidateEntries(overrides);
            return overrides;
        }

        private static void ValidateEntries(JsonObject overrides)
        {
            foreach (var pair in overrides)
            {
                if (!IsNumericKey(pair.Key)) continue;
                if (!int.TryParse(pair.Key, NumberStyles.None, CultureInfo.InvariantCulture, out int id) ||
                    id <= 0 || pair.Key != id.ToString(CultureInfo.InvariantCulture) || pair.Value is not JsonObject)
                    throw new InvalidDataException($"{Property}.{pair.Key} must use a positive canonical ID and an object.");
                ValidatePatch(pair.Key, (JsonObject)pair.Value);
            }
        }

        private static bool Int(JsonNode? node, int minimum)
            => node is JsonValue value && value.GetValueKind() == JsonValueKind.Number &&
               ((value.TryGetValue<int>(out int n) && n >= minimum) ||
                (value.TryGetValue<long>(out long l) && l >= minimum && l <= int.MaxValue));

        private static bool Long(JsonNode? node, long minimum)
            => node is JsonValue value && value.GetValueKind() == JsonValueKind.Number &&
               ((value.TryGetValue<long>(out long n) && n >= minimum) ||
                (value.TryGetValue<int>(out int i) && i >= minimum));

        private static bool MonsterRooms(JsonNode node)
        {
            if (node is not JsonObject rooms) return false;
            foreach (var room in rooms)
                if (!long.TryParse(room.Key, NumberStyles.None, CultureInfo.InvariantCulture, out long map) ||
                    map <= 0 || room.Value is not JsonArray monsters || monsters.Any(monster => !Int(monster, 1)))
                    return false;
            return true;
        }

        /// <summary>Ordered groups of [monster, grade] pairs. The sixth grade is used by Skeunk's sisters.</summary>
        private static bool RoomLineups(JsonNode node)
        {
            if (node is not JsonObject rooms) return false;
            foreach (var room in rooms)
                if (!long.TryParse(room.Key, NumberStyles.None, CultureInfo.InvariantCulture, out long map) ||
                    map <= 0 || room.Value is not JsonArray group || group.Count is < 1 or > MaxRoomSize ||
                    group.Any(pair => pair is not JsonArray member || member.Count != 2 || !Int(member[0], 1)
                        || !Int(member[1], 1) || !member[1]!.AsValue().TryGetValue<int>(out int grade) || grade > 6))
                    return false;
            return true;
        }

        /// <summary>Room → monsters beside its bosses by fighters (1, 2, ..., the last repeating), each 1 to <see cref="MaxRoomSize"/>.</summary>
        private static bool RoomSizes(JsonNode node)
        {
            if (node is not JsonObject rooms) return false;
            foreach (var room in rooms)
                if (!long.TryParse(room.Key, NumberStyles.None, CultureInfo.InvariantCulture, out long map) ||
                    map <= 0 || room.Value is not JsonArray sizes || sizes.Count == 0 ||
                    sizes.Any(size => !Int(size, 1) || !(size is JsonValue value &&
                        value.TryGetValue<int>(out int count) && count <= MaxRoomSize)))
                    return false;
            return true;
        }

        private static bool Requirements(JsonNode node)
            => node is JsonArray pairs && pairs.All(pair => pair is JsonArray numbers &&
                numbers.Count is >= 1 and <= 2 && numbers.All(n => Int(n, 1)));

        private static void ValidatePatch(string id, JsonObject patch)
        {
            foreach (var field in patch)
            {
                if (AuthoredOnly.Contains(field.Key))
                    throw new InvalidDataException($"{Property}.{id}.{field.Key} requires a whole authored record.");
                if (field.Value == null || !Fields.Contains(field.Key)) continue;
                bool valid = field.Key switch
                {
                    "name" => field.Value is JsonValue text && text.GetValueKind() == JsonValueKind.String,
                    "entrance" or "exit" => Long(field.Value, 0),
                    "rooms" or "empty" => field.Value is JsonArray rooms && rooms.All(room => Long(room, 1)),
                    "sizes" => RoomSizes(field.Value),
                    "lineups" => RoomLineups(field.Value),
                    "bosses" => field.Value is JsonArray bosses && bosses.All(boss => Int(boss, 1)),
                    "required" => Requirements(field.Value),
                    "quarry" or "roster" => MonsterRooms(field.Value),
                    _ => Int(field.Value, 0),
                };
                if (!valid)
                    throw new InvalidDataException($"{Property}.{id}.{field.Key} has an invalid value.");
            }
        }

        private static bool IsNumericKey(string key)
        {
            int start = key.Length > 0 && (key[0] == '-' || key[0] == '+') ? 1 : 0;
            if (start == key.Length) return false;
            for (int i = start; i < key.Length; i++)
                if (key[i] < '0' || key[i] > '9') return false;
            return true;
        }

        /// <summary>
        /// Checks every patch's shape and returns the ids of the ones whose dungeon this catalogue
        /// does not have: another client's dungeons, left out by <see cref="ApplyCatalogue"/>.
        /// </summary>
        public static IReadOnlyList<string> ValidateTargets(JsonObject catalogue, JsonObject? overrides)
        {
            if (overrides == null) return Array.Empty<string>();
            ValidateEntries(overrides);
            return MissingTargets(catalogue, overrides);
        }

        /// <summary>
        /// The patches' ids with no dungeon in this catalogue, in file order: La Source's 208-225
        /// on a 3.6 catalogue, which ends at 205.
        /// </summary>
        public static IReadOnlyList<string> MissingTargets(JsonObject catalogue, JsonObject? overrides)
        {
            var missing = new List<string>();
            if (overrides == null) return missing;
            foreach (var pair in overrides)
                if (IsNumericKey(pair.Key) && catalogue[pair.Key] is not JsonObject) missing.Add(pair.Key);
            return missing;
        }

        /// <summary>Fields replace whole values; null removes a field. Non-numeric metadata is ignored.</summary>
        public static JsonObject ApplyRecord(JsonObject source, JsonObject patch)
        {
            var result = (JsonObject)source.DeepClone();
            foreach (var pair in patch)
            {
                if (pair.Value == null) result.Remove(pair.Key);
                else result[pair.Key] = pair.Value.DeepClone();
            }
            return result;
        }

        /// <summary>
        /// The catalogue with the patches applied. A patch for a dungeon the catalogue does not
        /// have is left out (<see cref="MissingTargets"/>; the caller logs it).
        /// </summary>
        public static JsonObject ApplyCatalogue(JsonObject catalogue, JsonObject? overrides)
        {
            ValidateTargets(catalogue, overrides);
            var result = (JsonObject)catalogue.DeepClone();
            if (overrides == null) return result;
            foreach (var pair in overrides)
            {
                if (!int.TryParse(pair.Key, out int id) || id <= 0 ||
                    pair.Value is not JsonObject patch || result[pair.Key] is not JsonObject source) continue;
                result[pair.Key] = ApplyRecord(source, patch);
            }
            return result;
        }
    }
}
