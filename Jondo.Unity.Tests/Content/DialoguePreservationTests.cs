using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using Jondo.Unity.Launcher;
using Jondo.Unity.Studio.Pages;
using Jondo.Unity.World.Content;
using Xunit;

namespace Jondo.Unity.Tests.Content
{
    public sealed class DialoguePreservationTests : IDisposable
    {
        private readonly string _path = Path.Combine(Environment.CurrentDirectory, $"dialogue-test-{Guid.NewGuid():N}.json");
        private const string Document = """
        {"_comment":[],"extraRoot":{"keep":true},"dialogues":[
          {"npc":7,"map":9,"opening":10,"_byHand":false,"extraTree":[1,2],"openings":[
            {"message":10,"criterion":"Qa=1","afterObjective":123,"beforeElement":456,"extraOpening":{"x":1}},
            {"message":11,"criterion":"Qa=3","extraOpening":"second"}
          ],"pushes":[{"afterStep":4,"message":10,"extraPush":"yes"}],
           "lines":[{"message":10,"names":false,"extraLine":true,"choices":[
             {"reply":20,"next":null,"afterQuest":false,"params":[],"custom":{"value":8}}
           ]}]}
        ]}
        """;

        public void Dispose()
        {
            File.Delete(_path);
        }

        [Theory]
        [InlineData("utf-8")]
        [InlineData("utf-16")]
        [InlineData("utf-32")]
        public void Loading_authored_dialogues_recognises_the_text_encoding(string encoding)
        {
            const string text = """{"dialogues":[{"npc":7,"why":"Café","lines":[]}]}""";
            File.WriteAllText(_path, text, Encoding.GetEncoding(encoding));
            var tree = NpcDialogueContent.Load(_path).Rows.Single().Value.Value;
            Assert.Equal("Café", tree.Why);
        }

        [Fact]
        public void A_quest_branch_and_one_with_an_extra_field_keep_the_same_effects_and_defaults()
        {
            const string branch = """
                "reply":20,"next":4294967297,"quest":4,"criterion":"Qa=4","afterObjective":2,
                "beforeObjective":8,"completes":5,"params":[[34,2511],42],"startsQuest":7,"beforeQuest":9
                """;
            string original = $$$"""
                {"dialogues":[{"npc":7,"lines":[{"message":10,"choices":[
                  { {{{branch}}} },
                  { {{{branch}}}, "extra":{"id":17} },
                  {"reply":21,"next":null,"afterObjective":null}
                ]}]}]}
                """;
            File.WriteAllText(_path, original);
            var tree = NpcDialogueContent.Load(_path).Rows.Single().Value.Value;
            var choices = tree.Lines.Single().Choices;
            Assert.Equal(3, choices.Count);
            foreach (var choice in choices.Take(2))
            {
                Assert.Equal(4294967297L, choice.Next);
                Assert.Equal(4, choice.Quest);
                Assert.Equal("Qa=4", choice.Criterion);
                Assert.Equal(2, choice.AfterObjective);
                Assert.Equal(8, choice.BeforeObjective);
                Assert.Equal(5, choice.Completes);
                Assert.Equal(new long[] { 34, 42 }, choice.Parameters);
                Assert.Equal(2511L, Assert.Single(choice.ParameterArgs[0]));
                Assert.Empty(choice.ParameterArgs[1]);
                Assert.Equal(7, choice.StartsQuest);
                Assert.Equal(9, choice.BeforeQuest);
                Assert.Equal(-1, choice.OtherPlayerCell);
                Assert.Equal(1, choice.GiftPicks);
            }
            Assert.Empty(choices[0].ExtensionFields);
            Assert.Equal(17, choices[1].ExtensionFields["extra"].GetProperty("id").GetInt32());
            Assert.Equal(JsonValueKind.Null, choices[2].ExtensionFields["next"].ValueKind);
            Assert.Equal(JsonValueKind.Null, choices[2].ExtensionFields["afterObjective"].ValueKind);
            NpcDialogueContent.Save(_path, new[] { tree });
            Assert.Equal(original, File.ReadAllText(_path));
        }

        [Fact]
        public void Round_trip_keeps_unknown_fields_at_every_level_and_opening_conditions()
        {
            File.WriteAllText(_path, Document);
            var tree = NpcDialogueContent.LoadStrict(File.ReadAllBytes(_path), _path).Rows.Single().Value.Value;
            var draft = DialogueDraft.From(tree);
            draft.SetOpeningCriterion(0, "Qf=2");
            NpcDialogueContent.Save(_path, new[] { draft.Freeze() });

            using var json = JsonDocument.Parse(File.ReadAllText(_path));
            Assert.True(json.RootElement.GetProperty("extraRoot").GetProperty("keep").GetBoolean());
            Assert.Equal(0, json.RootElement.GetProperty("_comment").GetArrayLength());
            var saved = json.RootElement.GetProperty("dialogues")[0];
            Assert.Equal(2, saved.GetProperty("extraTree")[1].GetInt32());
            Assert.False(saved.GetProperty("_byHand").GetBoolean());
            var opening = saved.GetProperty("openings")[0];
            Assert.Equal("Qf=2", opening.GetProperty("criterion").GetString());
            Assert.Equal(123, opening.GetProperty("afterObjective").GetInt32());
            Assert.Equal(456, opening.GetProperty("beforeElement").GetInt32());
            Assert.Equal(1, opening.GetProperty("extraOpening").GetProperty("x").GetInt32());
            Assert.Equal("Qa=3", saved.GetProperty("openings")[1].GetProperty("criterion").GetString());
            Assert.Equal("yes", saved.GetProperty("pushes")[0].GetProperty("extraPush").GetString());
            var line = saved.GetProperty("lines")[0];
            Assert.True(line.GetProperty("extraLine").GetBoolean());
            Assert.False(line.GetProperty("names").GetBoolean());
            Assert.Equal(8, line.GetProperty("choices")[0].GetProperty("custom").GetProperty("value").GetInt32());
            Assert.False(line.GetProperty("choices")[0].GetProperty("afterQuest").GetBoolean());
            Assert.Equal(0, line.GetProperty("choices")[0].GetProperty("params").GetArrayLength());
            Assert.Equal(JsonValueKind.Null, line.GetProperty("choices")[0].GetProperty("next").ValueKind);
            Assert.Equal(Document.Replace("\"Qa=1\"", "\"Qf=2\""), File.ReadAllText(_path));
        }

        [Fact]
        public void Saving_retains_tree_order_and_appends_new_trees_without_reformatting_existing_text()
        {
            const string original = "{\r\n  \"dialogues\" : [\r\n    { \"npc\": 9, \"lines\": [] },\r\n    {\"npc\":2,\"lines\":[]}\r\n  ]\r\n}\r\n";
            File.WriteAllText(_path, original, new UTF8Encoding(true));
            var trees = NpcDialogueContent.LoadStrict(Encoding.UTF8.GetBytes(original), _path)
                .Rows.Select(row => DialogueDraft.From(row.Value.Value).Freeze()).ToList();
            byte[] before = File.ReadAllBytes(_path);
            NpcDialogueContent.Save(_path, trees);
            Assert.Equal(before, File.ReadAllBytes(_path));

            trees.Insert(0, new NpcDialogue { NpcId = 1 });
            NpcDialogueContent.Save(_path, trees);
            string saved = File.ReadAllText(_path);
            Assert.StartsWith(original[..original.LastIndexOf("\r\n  ]", StringComparison.Ordinal)], saved);
            Assert.EndsWith("\r\n  ]\r\n}\r\n", saved);
            Assert.DoesNotContain("\n", saved.Replace("\r\n", ""));
            using var json = JsonDocument.Parse(saved);
            Assert.Equal(new[] { 9, 2, 1 }, json.RootElement.GetProperty("dialogues")
                .EnumerateArray().Select(row => row.GetProperty("npc").GetInt32()));
            Assert.Equal(new byte[] { 0xef, 0xbb, 0xbf }, File.ReadAllBytes(_path)[..3]);
        }

        [Theory]
        [InlineData("teachesEmotes", "[9,10]")]
        [InlineData("hidesNpcs", "[12,13]")]
        [InlineData("title", "259")]
        [InlineData("restoresLife", "true")]
        [InlineData("spendsEnergy", "9999")]
        [InlineData("unmarks", "[-2157648]")]
        public void Upstream_reply_effects_pass_strict_loading_and_preserve_the_original_document(string field, string value)
        {
            string original = Document.Replace("\"params\":[]", $"\"params\":[],\"{field}\":{value}", StringComparison.Ordinal);
            File.WriteAllText(_path, original);
            var tree = NpcDialogueContent.LoadStrict(File.ReadAllBytes(_path), _path).Rows.Single().Value.Value;
            NpcDialogueContent.Save(_path, new[] { DialogueDraft.From(tree).Freeze() });
            Assert.Equal(original, File.ReadAllText(_path));
        }

        [Theory]
        [InlineData("{\"dialogues\":[],\"dialogues\":[]}")]
        [InlineData("{\"dialogues\":[{\"npc\":1,\"map\":0,\"lines\":[]},{\"npc\":1,\"map\":0,\"lines\":[]}]}")]
        [InlineData("{\"dialogues\":[{\"npc\":1,\"lines\":[{\"message\":2,\"choices\":[{\"reply\":3,\"afterQuest\":\"525\"}]}]}]}")]
        [InlineData("{\"dialogues\":[{\"npc\":1,\"lines\":[{\"message\":2,\"choices\":[{\"reply\":3,\"params\":[null]}]}]}]}")]
        [InlineData("{\"dialogues\":[{\"npc\":1,\"lines\":[{\"message\":2,\"choices\":[{\"reply\":3,\"teachesEmotes\":9}]}]}]}")]
        [InlineData("{\"dialogues\":[{\"npc\":1,\"lines\":[{\"message\":2,\"choices\":[{\"reply\":3,\"hidesNpcs\":12}]}]}]}")]
        [InlineData("{\"dialogues\":[{\"npc\":1,\"lines\":[{\"message\":2,\"choices\":[{\"reply\":3,\"restoresLife\":1}]}]}]}")]
        public void Malformed_or_ambiguous_documents_are_rejected(string json)
        {
            Assert.Throws<JsonException>(() => NpcDialogueContent.LoadStrict(Encoding.UTF8.GetBytes(json), _path));
        }

        [Fact]
        public void Saving_to_an_existing_empty_file_creates_a_valid_document()
        {
            File.WriteAllBytes(_path, Array.Empty<byte>());

            NpcDialogueContent.Save(_path, new[] { new NpcDialogue { NpcId = 7, MapId = 9 } });

            var store = NpcDialogueContent.LoadStrict(File.ReadAllBytes(_path), _path);
            Assert.Equal(1, store.Count);
        }

        [Theory]
        [InlineData(" ")]
        [InlineData("{\"dialogues\":")]
        [InlineData("{\"dialogues\":{}}")]
        [InlineData("{\"dialogues\":[],\"dialogues\":[]}")]
        public void Saving_does_not_replace_malformed_nonempty_files(string contents)
        {
            File.WriteAllText(_path, contents);

            Assert.ThrowsAny<JsonException>(() =>
                NpcDialogueContent.Save(_path, new[] { new NpcDialogue { NpcId = 7 } }));

            Assert.Equal(contents, File.ReadAllText(_path));
        }

        [Fact]
        public void Empty_content_is_still_rejected_as_an_editor_source()
        {
            Assert.ThrowsAny<JsonException>(() => NpcDialogueContent.LoadStrict(Array.Empty<byte>(), _path));
        }

        [Fact]
        public void A_previously_empty_file_changed_before_replace_is_not_overwritten()
        {
            File.WriteAllBytes(_path, Array.Empty<byte>());

            Assert.Throws<IOException>(() => NpcDialogueContent.Save(_path,
                new[] { new NpcDialogue { NpcId = 7 } },
                beforeReplace: () => File.WriteAllText(_path, "external change")));

            Assert.Equal("external change", File.ReadAllText(_path));
        }

        [Fact]
        public void Numeric_afterQuest_values_round_trip_as_opaque_data_with_unchanged_server_behavior()
        {
            const string data = """
            {"dialogues":[
              {"npc":6405,"map":217062400,"lines":[{"message":48059,"choices":[
                {"reply":63989,"next":49090,"afterQuest":525,"criterion":"Qa!526&Qf!526&Qa!527&Qf!527"}]}]},
              {"npc":6383,"map":0,"lines":[{"message":47368,"choices":[
                {"reply":62873,"next":47369,"afterQuest":525,"criterion":"Qa!526&Qf!526&Qa!527&Qf!527"}]}]},
              {"npc":1236,"map":54175012,"lines":[{"message":7702,"choices":[
                {"reply":7758,"afterQuest":612,"teleport":167380484}]}]}
            ]}
            """;
            File.WriteAllText(_path, data);
            var read = NpcDialogueContent.LoadStrict(File.ReadAllBytes(_path), _path)
                .Rows.Select(row => row.Value.Value).ToArray();
            Assert.All(read, tree => Assert.False(tree.Lines[0].Choices[0].AfterQuest));
            Assert.All(read, tree => Assert.True(DialogueLine.Shows(tree.Lines[0].Choices[0],
                _ => false, _ => false, (_, _) => false)));

            var drafts = read.Select(DialogueDraft.From).ToArray();
            var edited = drafts.Single(draft => draft.NpcId == 1236);
            var editedChoice = edited.Lines[7702][0];
            var originalChoice = editedChoice.Freeze();
            editedChoice.Source = DialogueChoiceParameters.Apply(originalChoice, field =>
                field.Name == nameof(DialogueChoice.TeleportPassage)
                    ? "12" : DialogueChoiceParameters.Format(field, originalChoice));
            editedChoice.Next = 7703;
            edited.Lines[7703] = new System.Collections.Generic.List<DraftChoice>();
            NpcDialogueContent.Save(_path, drafts.Select(draft => draft.Freeze()));
            using var saved = JsonDocument.Parse(File.ReadAllText(_path));
            var values = saved.RootElement.GetProperty("dialogues").EnumerateArray()
                .ToDictionary(tree => tree.GetProperty("npc").GetInt32(),
                    tree => tree.GetProperty("lines")[0].GetProperty("choices")[0].GetProperty("afterQuest").GetInt32());
            Assert.Equal(525, values[6405]);
            Assert.Equal(525, values[6383]);
            Assert.Equal(612, values[1236]);

            var reloaded = NpcDialogueContent.LoadStrict(File.ReadAllBytes(_path), _path);
            Assert.All(reloaded.Rows, row => Assert.False(row.Value.Value.Lines[0].Choices[0].AfterQuest));
        }

        [Fact]
        public void Current_shipped_dialogues_pass_strict_loading_and_save()
        {
            string path = Paths.ContentFile(NpcDialogueContent.AuthoredFile);
            if (!File.Exists(path)) return;
            File.Copy(path, _path);
            byte[] originalBytes = File.ReadAllBytes(_path);
            using var original = JsonDocument.Parse(File.ReadAllBytes(_path));
            var store = NpcDialogueContent.LoadStrict(File.ReadAllBytes(_path), _path);
            Assert.True(store.Count > 0);
            NpcDialogueContent.Save(_path, store.Rows.Select(row => DialogueDraft.From(row.Value.Value).Freeze()));
            Assert.Equal(store.Count, NpcDialogueContent.LoadStrict(File.ReadAllBytes(_path), _path).Count);
            using var saved = JsonDocument.Parse(File.ReadAllBytes(_path));
            AssertDialogueDocumentEquivalent(original.RootElement, saved.RootElement);
            Assert.Equal(originalBytes, File.ReadAllBytes(_path));
        }

        [Fact]
        public void Editing_one_reply_in_shipped_dialogues_changes_only_its_existing_value()
        {
            string path = Paths.ContentFile(NpcDialogueContent.AuthoredFile);
            Assert.True(File.Exists(path));
            File.Copy(path, _path);
            string original = File.ReadAllText(_path);
            var trees = NpcDialogueContent.LoadStrict(File.ReadAllBytes(_path), _path).Rows
                .Select(row => DialogueDraft.From(row.Value.Value)).ToArray();
            var tree = trees.First(draft => draft.Lines.Values.Any(choices => choices.Any(choice => choice.Next > 0)));
            var choice = tree.Lines.Values.SelectMany(choices => choices).First(item => item.Next > 0);
            using var json = JsonDocument.Parse(original);
            var rawTree = json.RootElement.GetProperty("dialogues").EnumerateArray()
                .Single(row => row.GetProperty("npc").GetInt32() == tree.NpcId &&
                    (row.TryGetProperty("map", out var map) ? map.GetInt64() : 0) == tree.MapId);
            var rawChoice = rawTree.GetProperty("lines").EnumerateArray()
                .SelectMany(line => line.GetProperty("choices").EnumerateArray())
                .First(row => row.GetProperty("reply").GetInt64() == choice.Reply &&
                    row.TryGetProperty("next", out var next) && next.ValueKind == JsonValueKind.Number &&
                    next.GetInt64() == choice.Next).GetRawText();
            string edited = System.Text.RegularExpressions.Regex.Replace(rawChoice,
                "(\"next\"\\s*:\\s*)\\d+", match => match.Groups[1].Value + (choice.Next + 1));
            int treeStart = original.IndexOf(rawTree.GetRawText(), StringComparison.Ordinal);
            int start = original.IndexOf(rawChoice, treeStart, StringComparison.Ordinal);
            string expected = original[..start] + edited + original[(start + rawChoice.Length)..];
            choice.Next++;

            NpcDialogueContent.Save(_path, trees.Select(draft => draft.Freeze()));

            Assert.Equal(expected, File.ReadAllText(_path));
            Assert.Equal(trees.Length, NpcDialogueContent.LoadStrict(File.ReadAllBytes(_path), _path).Count);
        }

        [Fact]
        public void Round_trip_comparison_matches_keys_and_detects_nested_metadata_loss()
        {
            using var original = JsonDocument.Parse("""
                {"dialogues":[
                  {"npc":1,"map":2,"lines":[{"message":3,"choices":[{"reply":4,"params":[[9]],"extra":{"value":5}}]}]},
                  {"npc":6,"map":0,"lines":[]}
                ]}
                """);
            using var reordered = JsonDocument.Parse("""
                {"dialogues":[
                  {"lines":[],"map":0,"npc":6},
                  {"lines":[{"choices":[{"extra":{"value":5},"params":[9],"reply":4}],"message":3}],"map":2,"npc":1}
                ]}
                """);
            using var missing = JsonDocument.Parse("""
                {"dialogues":[
                  {"npc":1,"map":2,"lines":[{"message":3,"choices":[{"reply":4,"params":[9]}]}]},
                  {"npc":6,"map":0,"lines":[]}
                ]}
                """);
            AssertDialogueDocumentEquivalent(original.RootElement, reordered.RootElement);
            Assert.Throws<Xunit.Sdk.XunitException>(() =>
                AssertDialogueDocumentEquivalent(original.RootElement, missing.RootElement));
        }

        private static void AssertDialogueDocumentEquivalent(JsonElement original, JsonElement saved)
        {
            var before = original.EnumerateObject().ToDictionary(property => property.Name, property => property.Value);
            var after = saved.EnumerateObject().ToDictionary(property => property.Name, property => property.Value);
            Assert.Equal(before.Keys.OrderBy(key => key), after.Keys.OrderBy(key => key));
            foreach (string name in before.Keys.Where(name => name != "dialogues"))
                AssertJsonEquivalent(before[name], after[name], "$." + name);

            static Dictionary<(int, long), JsonElement> Trees(JsonElement list)
                => list.EnumerateArray().ToDictionary(
                    tree => (tree.GetProperty("npc").GetInt32(),
                             tree.TryGetProperty("map", out var map) ? map.GetInt64() : 0L));

            var originalTrees = Trees(before["dialogues"]);
            var savedTrees = Trees(after["dialogues"]);
            Assert.Equal(originalTrees.Count, savedTrees.Count);
            foreach (var pair in originalTrees)
            {
                Assert.True(savedTrees.TryGetValue(pair.Key, out var savedTree), $"Missing dialogue {pair.Key}");
                AssertJsonEquivalent(pair.Value, savedTree, $"dialogue {pair.Key}");
            }
        }

        private static void AssertJsonEquivalent(JsonElement original, JsonElement saved, string path, bool parameters = false)
        {
            if (original.ValueKind != saved.ValueKind)
                throw new Xunit.Sdk.XunitException($"{path}: expected {original.GetRawText()}, got {saved.GetRawText()}");
            switch (original.ValueKind)
            {
                case JsonValueKind.Object:
                    var fields = saved.EnumerateObject().ToDictionary(property => property.Name, property => property.Value);
                    foreach (var property in original.EnumerateObject())
                    {
                        if (!fields.Remove(property.Name, out var value))
                            throw new Xunit.Sdk.XunitException($"{path}: missing {property.Name}");
                        AssertJsonEquivalent(property.Value, value, $"{path}.{property.Name}", property.Name == "params");
                    }
                    if (fields.Count > 0)
                        throw new Xunit.Sdk.XunitException($"{path}: unexpected {string.Join(", ", fields.Keys)}");
                    break;
                case JsonValueKind.Array:
                    if (original.GetArrayLength() != saved.GetArrayLength())
                        throw new Xunit.Sdk.XunitException($"{path}: array length changed");
                    for (int i = 0; i < original.GetArrayLength(); i++)
                    {
                        var left = original[i];
                        var right = saved[i];
                        if (parameters && left.ValueKind == JsonValueKind.Array && left.GetArrayLength() == 1
                            && right.ValueKind == JsonValueKind.Number) left = left[0];
                        if (parameters && right.ValueKind == JsonValueKind.Array && right.GetArrayLength() == 1
                            && left.ValueKind == JsonValueKind.Number) right = right[0];
                        AssertJsonEquivalent(left, right, $"{path}[{i}]");
                    }
                    break;
                default:
                    if (!JsonElement.DeepEquals(original, saved))
                        throw new Xunit.Sdk.XunitException($"{path}: expected {original.GetRawText()}, got {saved.GetRawText()}");
                    break;
            }
        }

        [Fact]
        public void External_change_immediately_before_replace_keeps_the_external_file()
        {
            File.WriteAllText(_path, Document);
            var trees = NpcDialogueContent.LoadStrict(File.ReadAllBytes(_path), _path).Rows.Select(row => row.Value.Value).ToArray();
            Assert.Throws<IOException>(() => NpcDialogueContent.Save(_path, trees, beforeReplace: () =>
            {
                File.WriteAllText(_path, "{\"dialogues\":[],\"external\":true}");
            }));
            Assert.Contains("\"external\":true", File.ReadAllText(_path));
            Assert.Empty(Directory.GetFiles(Path.GetDirectoryName(_path)!, Path.GetFileName(_path) + ".*.writing"));
        }
    }
}
