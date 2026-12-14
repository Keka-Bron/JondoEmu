using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using Jondo.Unity.Studio.Data;
using Xunit;

namespace Jondo.Unity.Tests.Studio
{
    public class MapGateDocumentTests
    {
        private static string NewDirectory()
        {
            string path = Path.Combine(Directory.GetCurrentDirectory(), "gate-test-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(path);
            return path;
        }

        [Fact]
        public void Editing_a_gate_preserves_other_rows_and_unknown_fields()
        {
            string dir = NewDirectory();
            try
            {
                string path = Path.Combine(dir, "gates.json");
                File.WriteAllText(path, """
                    {"_comment":["keep"],"future":{"flag":true},"gates":[
                      {"map":1,"elements":[10],"plates":[2],"criterion":"Qf=4","future":{"nested":[1,2]}},
                      {"map":2,"elements":[20],"plates":[3],"why":"other"}
                    ]}
                    """);
                string original = File.ReadAllText(path);
                var doc = new MapGateDocument(path, Path.Combine(dir, "triggers.json"), Path.Combine(dir, "interactive-gates.json"));
                doc.Put(1, doc.On(1).Single().Index, new Dictionary<string, JsonNode?>
                {
                    ["plates"] = new JsonArray(4, 5)
                });
                doc.Save();
                Assert.Equal(original.Replace("\"plates\":[2]", "\"plates\":[4,5]"), File.ReadAllText(path));
                var root = JsonNode.Parse(File.ReadAllText(path))!;
                Assert.True(root["future"]!["flag"]!.GetValue<bool>());
                Assert.Equal("keep", root["_comment"]![0]!.GetValue<string>());
                Assert.Equal("Qf=4", root["gates"]![0]!["criterion"]!.GetValue<string>());
                Assert.Equal(2, root["gates"]![0]!["future"]!["nested"]![1]!.GetValue<int>());
                Assert.Equal(5, root["gates"]![0]!["plates"]![1]!.GetValue<int>());
                Assert.Equal("other", root["gates"]![1]!["why"]!.GetValue<string>());
            }
            finally { Directory.Delete(dir, true); }
        }

        [Fact]
        public void Refuses_duplicate_map_and_invalid_gate_without_changing_document()
        {
            string dir = NewDirectory();
            try
            {
                string path = Path.Combine(dir, "gates.json");
                File.WriteAllText(path, """{"gates":[{"map":1,"elements":[10],"plates":[2]},{"map":1,"elements":[11],"plates":[3]}]}""");
                var doc = new MapGateDocument(path, Path.Combine(dir, "triggers.json"), Path.Combine(dir, "interactive-gates.json"));
                Assert.Throws<InvalidDataException>(() => doc.Put(1, 0, new Dictionary<string, JsonNode?>()));
                Assert.Throws<InvalidDataException>(() => doc.Remove(1, 0));
                Assert.Throws<InvalidDataException>(() => doc.Put(2, null, new Dictionary<string, JsonNode?>
                {
                    ["elements"] = new JsonArray(12), ["plates"] = new JsonArray(560)
                }));
                Assert.Equal(2, doc.On(1).Count());
                Assert.Empty(doc.On(2));
            }
            finally { Directory.Delete(dir, true); }
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void Refuses_external_creation_or_modification(bool existed)
        {
            string dir = NewDirectory();
            try
            {
                string path = Path.Combine(dir, "gates.json");
                if (existed) File.WriteAllText(path, """{"gates":[]}""");
                var doc = new MapGateDocument(path, Path.Combine(dir, "triggers.json"), Path.Combine(dir, "interactive-gates.json"));
                doc.Put(1, null, new Dictionary<string, JsonNode?>
                {
                    ["elements"] = new JsonArray(10), ["plates"] = new JsonArray(2)
                });
                const string external = """{"gates":[],"external":true}""";
                File.WriteAllText(path, external);
                Assert.Throws<IOException>(() => doc.Save());
                Assert.Equal(external, File.ReadAllText(path));
            }
            finally { Directory.Delete(dir, true); }
        }

        [Theory]
        [InlineData("elements", 20)]
        [InlineData("lever", 20)]
        [InlineData("obstacles", 10)]
        [InlineData("plates", 10)]
        public void Refuses_plate_edits_that_conflict_with_cross_map_targets(string field, int value)
        {
            string dir = NewDirectory();
            try
            {
                string path = Path.Combine(dir, "plates.json");
                string triggers = Path.Combine(dir, "triggers.json"), gates = Path.Combine(dir, "interactive-gates.json");
                const string original = """{"gates":[{"map":2,"elements":[99],"plates":[88],"lever":98,"obstacles":[87],"why":"keep"}]}""";
                File.WriteAllText(path, original);
                File.WriteAllText(gates, """{"gates":[{"map":2,"element":20,"cells":[10]}]}""");
                var doc = new MapGateDocument(path, triggers, gates);
                doc.Put(2, 0, new Dictionary<string, JsonNode?>
                {
                    [field] = field == "lever" ? JsonValue.Create(value) : new JsonArray(value)
                });
                Assert.Throws<InvalidDataException>(() => doc.Save());
                Assert.Equal(original, File.ReadAllText(path));
            }
            finally { Directory.Delete(dir, true); }
        }

        [Fact]
        public void Refuses_save_if_cross_map_content_changed_externally()
        {
            string dir = NewDirectory();
            try
            {
                string path = Path.Combine(dir, "plates.json"), triggers = Path.Combine(dir, "triggers.json");
                var doc = new MapGateDocument(path, triggers, Path.Combine(dir, "interactive-gates.json"));
                doc.Put(2, null, new Dictionary<string, JsonNode?>
                {
                    ["elements"] = new JsonArray(99), ["plates"] = new JsonArray(88)
                });
                File.WriteAllText(triggers, """{"triggers":[]}""");
                Assert.Throws<IOException>(() => doc.Save());
                Assert.False(File.Exists(path));
            }
            finally { Directory.Delete(dir, true); }
        }

        [Fact]
        public void Refuses_plate_overlap_with_legacy_inline_obstacle()
        {
            string dir = NewDirectory();
            try
            {
                string path = Path.Combine(dir, "plates.json"), triggers = Path.Combine(dir, "triggers.json");
                File.WriteAllText(triggers, """{"triggers":[{"map":1,"element":1,"targets":[{"targetMap":2,"element":20,"state":1,"obstacles":[10]}]}]}""");
                var doc = new MapGateDocument(path, triggers, Path.Combine(dir, "interactive-gates.json"));
                doc.Put(2, null, new Dictionary<string, JsonNode?>
                {
                    ["elements"] = new JsonArray(99), ["plates"] = new JsonArray(10)
                });
                Assert.Throws<InvalidDataException>(() => doc.Save());
                Assert.False(File.Exists(path));
            }
            finally { Directory.Delete(dir, true); }
        }
    }
}
