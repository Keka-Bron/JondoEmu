using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Jondo.Unity.World.Content
{
    /// <summary>Reuses the original JSON text around edited values, without adding metadata.</summary>
    public static class ContentJsonFormatting
    {
        private static readonly JsonSerializerOptions Formatting = new()
        {
            WriteIndented = true,
            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        };

        public static byte[] Prepare(string path, byte[] updated, string? collection = null,
                                     string[]? keys = null, bool preserveComment = false)
            => Preserve(File.Exists(path) ? File.ReadAllBytes(path) : null, updated,
                        collection, keys, preserveComment);

        public static byte[] Preserve(byte[]? original, byte[] updated, string? collection = null,
                                      string[]? keys = null, bool preserveComment = false)
        {
            if (original == null || original.Length == 0) return updated;
            var source = WithoutBom(original);
            int bom = original.Length - source.Length;
            using var before = JsonDocument.Parse(source);
            if (collection != null)
            {
                var root = JsonNode.Parse(updated)!.AsObject();
                foreach (var property in before.RootElement.EnumerateObject())
                    if (!root.ContainsKey(property.Name) || (preserveComment && property.Name == "_comment"))
                        root[property.Name] = JsonNode.Parse(property.Value.GetRawText());
                // A default comment is only for a new file.
                if (preserveComment && !before.RootElement.TryGetProperty("_comment", out _))
                    root.Remove("_comment");
                updated = JsonSerializer.SerializeToUtf8Bytes(root, Formatting);
            }
            using var after = JsonDocument.Parse(updated);
            var reader = new Utf8JsonReader(source.Span);
            reader.Read();
            var syntax = Read(ref reader, before.RootElement);
            string Text(int start, int end) => Encoding.UTF8.GetString(source.Span[start..end]);
            string Raw(Node node) => Text(node.Start, node.End);

            string Render(Node node, JsonElement desired, string? name)
            {
                if (JsonElement.DeepEquals(node.Value, desired)) return Raw(node);
                // The dialogue model represents [effect] and effect identically.
                if (name == "param" && node.Value.ValueKind == JsonValueKind.Array &&
                    node.Children.Count == 1 && JsonElement.DeepEquals(node.Children[0].Value, desired))
                    return Raw(node);
                if (node.Value.ValueKind != desired.ValueKind ||
                    desired.ValueKind is not (JsonValueKind.Object or JsonValueKind.Array))
                    return desired.GetRawText();

                var entries = new List<(Node? Original, string Text)>();
                if (desired.ValueKind == JsonValueKind.Object)
                {
                    var properties = desired.EnumerateObject().ToDictionary(p => p.Name, p => p.Value);
                    foreach (var child in node.Children)
                        if (properties.Remove(child.Name!, out var value))
                            entries.Add((child, Text(child.EntryStart, child.Start) + Render(child, value, child.Name)));
                    foreach (var property in properties)
                        entries.Add((null, JsonSerializer.Serialize(property.Key) + Colon(node) +
                            NewValue(property.Value, node)));
                }
                else
                {
                    var values = desired.EnumerateArray().ToList();
                    string[]? identity = name == collection ? keys : name == "lines" ? new[] { "message" } : null;
                    if (identity != null)
                    {
                        var remaining = values.GroupBy(v => Key(v, identity))
                            .ToDictionary(g => g.Key, g => new Queue<JsonElement>(g));
                        foreach (var child in node.Children)
                            if (remaining.TryGetValue(Key(child.Value, identity), out var matches) && matches.Count > 0)
                                entries.Add((child, Render(child, matches.Dequeue(), null)));
                        foreach (var value in values)
                        {
                            var matches = remaining[Key(value, identity)];
                            if (matches.Count > 0 && JsonElement.DeepEquals(matches.Peek(), value))
                                entries.Add((null, NewValue(matches.Dequeue(), node)));
                        }
                    }
                    else
                    {
                        // Match unchanged items first so insertions/deletions do not rewrite their neighbours.
                        var matched = new Node?[values.Count];
                        var unused = new HashSet<Node>(node.Children);
                        for (int i = 0; i < values.Count; i++)
                        {
                            matched[i] = node.Children.FirstOrDefault(c => unused.Contains(c) &&
                                JsonElement.DeepEquals(c.Value, values[i]));
                            if (matched[i] != null) unused.Remove(matched[i]!);
                        }
                        for (int i = 0; i < values.Count; i++)
                        {
                            var child = matched[i];
                            if (child == null && i < node.Children.Count && unused.Remove(node.Children[i]))
                                child = node.Children[i];
                            entries.Add((child, child == null ? NewValue(values[i], node) :
                                Render(child, values[i], name == "params" ? "param" : null)));
                        }
                    }
                }
                var result = new StringBuilder(Text(node.Start, node.Start + 1));
                for (int i = 0; i < entries.Count; i++)
                {
                    if (i > 0) result.Append(',');
                    result.Append(entries[i].Original is Node child ? Leading(child) : NewLeading(node));
                    result.Append(entries[i].Text);
                    if (i < entries.Count - 1 && entries[i].Original is Node previous)
                    {
                        int comma = previous.End;
                        while (comma < source.Length && source.Span[comma] is (byte)' ' or (byte)'\t' or 13 or 10) comma++;
                        if (comma < source.Length && source.Span[comma] == ',')
                            result.Append(Text(previous.End, comma));
                    }
                }
                int tail = node.Children.Count == 0 ? node.Start + 1 : node.Children[^1].End;
                result.Append(Text(tail, node.End));
                return result.ToString();
            }

            string Leading(Node child)
            {
                string gap = Text(child.LeadingStart, child.EntryStart);
                int comma = gap.IndexOf(',');
                return comma < 0 ? gap : gap[(comma + 1)..];
            }

            string NewLeading(Node parent)
            {
                if (parent.Children.Count > 0) return Leading(parent.Children[^1]);
                string gap = Text(parent.Start + 1, parent.End - 1);
                if (!gap.Contains('\n')) return gap;
                return NewLine() + Indent(parent.Start) + "  ";
            }

            string Colon(Node parent)
            {
                if (parent.Children.Count == 0) return ": ";
                var child = parent.Children[0];
                string prefix = Text(child.EntryStart, child.Start);
                int colon = prefix.LastIndexOf(':');
                if (colon < 0) return ": ";
                while (colon > 0 && char.IsWhiteSpace(prefix[colon - 1])) colon--;
                return prefix[colon..];
            }

            string NewLine() => source.Span.IndexOf(new byte[] { 13, 10 }) >= 0 ? "\r\n" : "\n";

            string Indent(int position)
            {
                int start = position;
                while (start > 0 && source.Span[start - 1] != '\n' && source.Span[start - 1] != '\r') start--;
                int end = start;
                while (end < position && source.Span[end] is (byte)' ' or (byte)'\t') end++;
                return Text(start, end);
            }

            string NewValue(JsonElement value, Node parent)
            {
                string leading = NewLeading(parent);
                if (!leading.Contains('\n'))
                    return JsonSerializer.Serialize(value, new JsonSerializerOptions { Encoder = Formatting.Encoder });
                string indent = leading[(leading.LastIndexOf('\n') + 1)..];
                return JsonSerializer.Serialize(value, Formatting).Replace("\r\n", "\n")
                    .Replace("\n", NewLine() + indent);
            }

            string rendered = Text(0, syntax.Start) + Render(syntax, after.RootElement, null) +
                              Text(syntax.End, source.Length);
            byte[] bytes = Encoding.UTF8.GetBytes(rendered);
            return bom == 0 ? bytes : original[..bom].Concat(bytes).ToArray();
        }

        internal static ReadOnlyMemory<byte> WithoutBom(byte[] bytes)
            => bytes.AsMemory(bytes.AsSpan().StartsWith(new byte[] { 0xef, 0xbb, 0xbf }) ? 3 : 0);

        private static string Key(JsonElement value, string[] fields)
            => JsonSerializer.Serialize(fields.Select(field => value.TryGetProperty(field, out var part)
                ? part.GetRawText() : field == "shape" ? JsonSerializer.Serialize(PacketShapeKey.AnyShape) : "0"));

        private sealed class Node
        {
            internal int Start, End, EntryStart, LeadingStart;
            internal string? Name;
            internal JsonElement Value;
            internal readonly List<Node> Children = new();
        }

        private static Node Read(ref Utf8JsonReader reader, JsonElement value)
        {
            var node = new Node { Start = (int)reader.TokenStartIndex, Value = value };
            node.EntryStart = node.Start;
            if (value.ValueKind == JsonValueKind.Object)
            {
                foreach (var property in value.EnumerateObject())
                {
                    reader.Read();
                    int entry = (int)reader.TokenStartIndex;
                    reader.Read();
                    var child = Read(ref reader, property.Value);
                    child.Name = property.Name;
                    child.EntryStart = entry;
                    child.LeadingStart = node.Children.Count == 0 ? node.Start + 1 : node.Children[^1].End;
                    node.Children.Add(child);
                }
                reader.Read();
            }
            else if (value.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in value.EnumerateArray())
                {
                    reader.Read();
                    var child = Read(ref reader, item);
                    child.LeadingStart = node.Children.Count == 0 ? node.Start + 1 : node.Children[^1].End;
                    node.Children.Add(child);
                }
                reader.Read();
            }
            node.End = (int)reader.BytesConsumed;
            return node;
        }
    }
}
