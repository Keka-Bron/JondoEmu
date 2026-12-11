using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using Jondo.Unity.Studio.Ui;

namespace Jondo.Unity.Studio.Data
{
    /// <summary>A typed exit draft that retains the complete source object, including unknown metadata.</summary>
    public sealed class DungeonExitDraft
    {
        private readonly JsonObject _source;
        private readonly string _originalWhy;
        public string Dungeon { get; set; }
        public string BossRoom { get; set; }
        public string Room { get; set; }
        public string Cell { get; set; }
        public string Npc { get; set; }
        public string Replies { get; set; }
        public string Why { get; set; }

        public DungeonExitDraft(JsonObject source)
        {
            _source = (JsonObject)source.DeepClone();
            Dungeon = Scalar(source, "dungeon");
            BossRoom = Scalar(source, "bossRoom");
            Room = Scalar(source, "room");
            Cell = Scalar(source, "cell");
            Npc = Scalar(source, "npc", "0");
            if (source["replies"] is JsonArray replies)
                Replies = string.Join(", ", replies.Select(r => r?.ToJsonString() ?? ""));
            else if (source["replies"] == null) Replies = "";
            else throw new InvalidDataException(Words.T("dungeon.badReplies"));
            Why = source["why"] is JsonValue why && why.TryGetValue<string>(out string? text) ? text : "";
            _originalWhy = Why;
        }

        private static string Scalar(JsonObject source, string key, string fallback = "")
            => source[key]?.ToJsonString() ?? fallback;

        private static long Parse(string value, string name, long min, long max)
        {
            if (!long.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out long n) || n < min || n > max)
                throw new InvalidDataException(Words.T("dungeon.invalidNumber", Words.T("dungeon." + name), min, max));
            return n;
        }

        public JsonObject Build()
        {
            var row = (JsonObject)_source.DeepClone();
            row["dungeon"] = Parse(Dungeon, "dungeon", 1, int.MaxValue);
            row["bossRoom"] = Parse(BossRoom, "bossRoom", 1, long.MaxValue);
            row["room"] = Parse(Room, "room", 1, long.MaxValue);
            row["cell"] = Parse(Cell, "cell", 0, 559);
            long npc = Parse(Npc, "npc", 0, int.MaxValue);
            row["npc"] = npc;
            var replies = Replies.Split(new[] { ',', ';', ' ', '\r', '\n', '\t' }, StringSplitOptions.RemoveEmptyEntries)
                .Select(s => Parse(s, "reply", 1, long.MaxValue)).ToArray();
            if (replies.Distinct().Count() != replies.Length) throw new InvalidDataException(Words.T("dungeon.duplicateReply"));
            if (replies.Length > 0 && npc == 0) throw new InvalidDataException(Words.T("dungeon.replyNeedsNpc"));
            row["replies"] = new JsonArray(replies.Select(id => (JsonNode?)JsonValue.Create(id)).ToArray());
            if (Why != _originalWhy) row["why"] = Why;
            return row;
        }
    }
}
