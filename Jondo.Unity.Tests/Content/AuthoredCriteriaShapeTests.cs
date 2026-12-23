using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using Jondo.Unity.World.Quests;
using Xunit;

namespace Jondo.Unity.Tests.Content
{
    /// <summary>
    /// content/quests/criteria.json holds two lists: quest start conditions ("criteria", by quest) and objective
    /// conditions ("objectives", by objective). A quest row written into the objectives list is not read at all,
    /// so every row has to carry the key of the list it stands in.
    /// </summary>
    public class AuthoredCriteriaShapeTests
    {
        [Fact]
        public void Every_row_stands_in_the_list_its_key_belongs_to()
        {
            string path = Jondo.Unity.Launcher.Paths.ContentFile(QuestCriteria.AuthoredFile);
            Assert.True(File.Exists(path), path);
            using var doc = JsonDocument.Parse(File.ReadAllText(path));
            var wrong = new List<string>();
            foreach (var row in doc.RootElement.GetProperty("criteria").EnumerateArray())
                if (!row.TryGetProperty("quest", out var quest) || quest.ValueKind != JsonValueKind.Number
                    || !row.TryGetProperty("criterion", out _))
                    wrong.Add("criteria: " + row.GetRawText());
            if (doc.RootElement.TryGetProperty("objectives", out var objectives))
                foreach (var row in objectives.EnumerateArray())
                    if (!row.TryGetProperty("objective", out var objective) || objective.ValueKind != JsonValueKind.Number
                        || !row.TryGetProperty("criterion", out _))
                        wrong.Add("objectives: " + row.GetRawText());
            Assert.True(wrong.Count == 0, string.Join("\n", wrong));
        }

        /// <summary>
        /// «PO=item,n» holds with exactly n of the item: whoever carries one more loses the reply. The
        /// client's own criteria ask for a quantity with «PO&gt;item,n-1», and so does the content.
        /// </summary>
        [Fact]
        public void No_authored_criterion_asks_for_an_exact_quantity_of_an_item()
        {
            string content = Path.GetDirectoryName(Path.GetDirectoryName(Jondo.Unity.Launcher.Paths.ContentFile(QuestCriteria.AuthoredFile)))!;
            var exact = new System.Text.RegularExpressions.Regex(@"PO=\d+,[1-9]\d*");
            var wrong = new List<string>();
            foreach (string file in Directory.EnumerateFiles(content, "*.json", SearchOption.AllDirectories))
                foreach (System.Text.RegularExpressions.Match match in exact.Matches(File.ReadAllText(file)))
                    wrong.Add(Path.GetFileName(file) + ": " + match.Value);
            Assert.True(wrong.Count == 0, string.Join("\n", wrong));
        }
    }
}
