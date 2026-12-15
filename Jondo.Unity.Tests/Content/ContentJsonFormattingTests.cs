using System.Text;
using System.Text.Json;
using Jondo.Unity.World.Content;
using Xunit;

namespace Jondo.Unity.Tests.Content
{
    public sealed class ContentJsonFormattingTests
    {
        private static string Preserve(string original, string updated)
            => Encoding.UTF8.GetString(ContentJsonFormatting.Preserve(
                Encoding.UTF8.GetBytes(original), Encoding.UTF8.GetBytes(updated)));

        [Fact]
        public void Appended_nested_entries_use_single_CRLF_line_endings_across_repeated_saves()
        {
            const string original = "{\r\n  \"spawns\": [\r\n    { \"map\": 2, \"npc\": 3, \"cell\": 4 }\r\n  ]\r\n}\r\n";
            const string updated = """{"spawns":[{"map":2,"npc":3,"cell":4},{"map":1,"npc":783,"cell":356,"details":{"x":1,"y":[1,2]}}]}""";
            byte[] Save(byte[] before) => ContentJsonFormatting.Preserve(before, Encoding.UTF8.GetBytes(updated),
                "spawns", new[] { "map", "npc", "cell" });
            byte[] saved = Save(Encoding.UTF8.GetBytes(original));
            string text = Encoding.UTF8.GetString(saved);

            Assert.DoesNotContain("\r\r\n", text);
            Assert.DoesNotContain("\n", text.Replace("\r\n", ""));
            Assert.Contains("{ \"map\": 2, \"npc\": 3, \"cell\": 4 },\r\n", text);
            Assert.Equal(saved, Save(saved));
            using var json = JsonDocument.Parse(saved);
            Assert.Equal(2, json.RootElement.GetProperty("spawns").GetArrayLength());
        }

        [Fact]
        public void Property_insertions_and_deletions_leave_other_values_and_escapes_untouched()
        {
            const string original = "{\n\t\"keep\" : \"caf\\u00e9\", \n\t\"delete\": 1,\n\t\"nested\": { \"x\": 2, \"y\": 3 }\n}\n";
            string saved = Preserve(original, """{"nested":{"x":4},"keep":"café","added":true}""");
            Assert.Equal("{\n\t\"keep\" : \"caf\\u00e9\",\n\t\"nested\": { \"x\": 4 },\n\t\"added\" : true\n}\n", saved);
            using var json = JsonDocument.Parse(saved);
            Assert.Equal(3, json.RootElement.EnumerateObject().Count());
        }

        [Theory]
        [InlineData("[ { \"a\": 1 }, {\"a\":2}, { \"a\" : 3 } ]", "[{\"a\":1},{\"a\":3}]",
            "[ { \"a\": 1 }, { \"a\" : 3 } ]")]
        [InlineData("[ { \"a\": 1 }, {\"a\":2} ]", "[{\"a\":0},{\"a\":1},{\"a\":2}]",
            "[ {\"a\":0}, { \"a\": 1 }, {\"a\":2} ]")]
        [InlineData("[ { \"a\": 1 }, {\"a\":2} ]", "[{\"a\":2},{\"a\":1}]",
            "[ {\"a\":2}, { \"a\": 1 } ]")]
        [InlineData("[1,2]", "[]", "[]")]
        [InlineData("[]", "[1,2]", "[1,2]")]
        [InlineData("[ 1 \t, 2 , 3 ]", "[1,4,3]", "[ 1 \t, 4 , 3 ]")]
        public void Ordered_arrays_keep_the_requested_order_and_reuse_unchanged_items(
            string original, string updated, string expected)
        {
            Assert.Equal(expected, Preserve(original, updated));
        }
    }
}
