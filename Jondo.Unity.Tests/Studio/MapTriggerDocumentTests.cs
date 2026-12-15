using System;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using Jondo.Unity.Studio.Data;
using Xunit;

namespace Jondo.Unity.Tests.Studio
{
    public sealed class MapTriggerDocumentTests
    {
        [Fact]
        public void Updating_one_cross_map_action_preserves_shared_targets_and_unknown_data()
        {
            string dir = Path.Combine(Directory.GetCurrentDirectory(), "trigger-test-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                string triggers = Path.Combine(dir, "triggers.json"), gates = Path.Combine(dir, "gates.json");
                File.WriteAllText(triggers, """
                    {"other":true,"triggers":[{"map":1,"element":10,"why":"keep","targets":[
                      {"targetMap":2,"element":20,"state":1,"timeoutSeconds":null,"obstacles":[],"custom":{"a":1}},
                      {"element":30,"state":1,"other":"keep"}]}]}
                    """);
                File.WriteAllText(gates, """{"gates":[{"map":2,"element":20,"cells":[10],"why":"gate"}]}""");
                var doc = new MapTriggerDocument(triggers, gates, Path.Combine(dir, "plate-gates.json"));
                doc.PutAction(1, 10, 2, 20, 0, 0, []);
                doc.Save();
                var json = JsonNode.Parse(File.ReadAllText(triggers))!;
                Assert.True(json["other"]!.GetValue<bool>());
                Assert.Equal("keep", json["triggers"]![0]!["why"]!.GetValue<string>());
                Assert.Equal(1, json["triggers"]![0]!["targets"]![0]!["custom"]!["a"]!.GetValue<int>());
                var action = (JsonObject)json["triggers"]![0]!["targets"]![0]!;
                Assert.True(action.ContainsKey("timeoutSeconds"));
                Assert.Null(action["timeoutSeconds"]);
                Assert.Empty((JsonArray)action["obstacles"]!);
                Assert.Equal(2, action["targetMap"]!.GetValue<int>());
                Assert.Equal("keep", json["triggers"]![0]!["targets"]![1]!["other"]!.GetValue<string>());
                Assert.Equal(0, json["triggers"]![0]!["targets"]![0]!["state"]!.GetValue<int>());
                Assert.Equal("gate", JsonNode.Parse(File.ReadAllText(gates))!["gates"]![0]!["why"]!.GetValue<string>());
            }
            finally { Directory.Delete(dir, true); }
        }

        [Fact]
        public void Conflicts_or_external_changes_do_not_overwrite_either_file()
        {
            string dir = Path.Combine(Directory.GetCurrentDirectory(), "trigger-test-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                string triggers = Path.Combine(dir, "triggers.json"), gates = Path.Combine(dir, "gates.json");
                File.WriteAllText(triggers, """{"triggers":[]}""");
                File.WriteAllText(gates, """{"gates":[{"map":2,"element":20,"cells":[10]}]}""");
                var doc = new MapTriggerDocument(triggers, gates, Path.Combine(dir, "plate-gates.json"));
                Assert.Throws<InvalidDataException>(() => doc.PutGate(2, 21, [10]));
                Assert.Single(doc.GatesOn(2));
                doc.PutAction(1, 10, 2, 20, 1, 5, []);
                Assert.Throws<InvalidOperationException>(() => doc.PutGate(2, 20, [11]));
                const string external = """{"gates":[],"external":true}""";
                File.WriteAllText(gates, external);
                Assert.Throws<IOException>(() => doc.Save());
                Assert.Equal(external, File.ReadAllText(gates));
                Assert.Equal("""{"triggers":[]}""", File.ReadAllText(triggers));
            }
            finally { Directory.Delete(dir, true); }
        }

        [Theory]
        [InlineData("""{"gates":[{"map":2,"elements":[20],"plates":[88]}]}""")]
        [InlineData("""{"gates":[{"map":2,"elements":[99],"lever":20,"plates":[88]}]}""")]
        [InlineData("""{"gates":[{"map":2,"elements":[99],"plates":[88],"obstacles":[10]}]}""")]
        [InlineData("""{"gates":[{"map":2,"elements":[99],"plates":[10]}]}""")]
        public void Refuses_cross_map_save_when_target_conflicts_with_plate_gate(string plateJson)
        {
            string dir = Path.Combine(Directory.GetCurrentDirectory(), "trigger-test-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                string triggers = Path.Combine(dir, "triggers.json"), gates = Path.Combine(dir, "gates.json");
                string plates = Path.Combine(dir, "plates.json");
                File.WriteAllText(plates, plateJson);
                File.WriteAllText(gates, """{"gates":[{"map":2,"element":20,"cells":[10]}]}""");
                var doc = new MapTriggerDocument(triggers, gates, plates);
                doc.PutAction(1, 1, 2, 20, 1, 0, []);
                Assert.Throws<InvalidDataException>(() => doc.Save());
                Assert.False(File.Exists(triggers));
                Assert.Equal(plateJson, File.ReadAllText(plates));
            }
            finally { Directory.Delete(dir, true); }
        }

        [Fact]
        public void Refuses_gate_file_save_when_new_gate_cells_conflict_with_plate()
        {
            string dir = Path.Combine(Directory.GetCurrentDirectory(), "trigger-test-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                string triggers = Path.Combine(dir, "triggers.json"), gates = Path.Combine(dir, "gates.json"), plates = Path.Combine(dir, "plates.json");
                const string original = """{"triggers":[{"map":1,"element":1,"targets":[{"targetMap":2,"element":20,"state":1}]}]}""";
                File.WriteAllText(triggers, original);
                File.WriteAllText(plates, """{"gates":[{"map":2,"elements":[99],"plates":[10]}]}""");
                var doc = new MapTriggerDocument(triggers, gates, plates);
                doc.PutGate(2, 20, [10]);
                Assert.Throws<InvalidDataException>(() => doc.Save());
                Assert.False(File.Exists(gates));
                Assert.Equal(original, File.ReadAllText(triggers));
            }
            finally { Directory.Delete(dir, true); }
        }

        [Theory]
        [InlineData(0)]
        [InlineData(1)]
        [InlineData(2)]
        public void Refuses_save_if_plate_file_was_created_modified_or_deleted(int change)
        {
            string dir = Path.Combine(Directory.GetCurrentDirectory(), "trigger-test-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                string triggers = Path.Combine(dir, "triggers.json"), gates = Path.Combine(dir, "gates.json");
                string plates = Path.Combine(dir, "plates.json");
                if (change != 0) File.WriteAllText(plates, """{"gates":[]}""");
                var doc = new MapTriggerDocument(triggers, gates, plates);
                doc.PutAction(1, 1, 2, 20, 1, 0, []);
                if (change == 2) File.Delete(plates);
                else File.WriteAllText(plates, """{"gates":[],"external":true}""");
                Assert.Throws<IOException>(() => doc.Save());
                Assert.False(File.Exists(triggers));
            }
            finally { Directory.Delete(dir, true); }
        }
    }
}
