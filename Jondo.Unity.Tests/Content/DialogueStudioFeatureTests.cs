using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using Jondo.Unity.Studio.Data;
using Jondo.Unity.Studio.Pages;
using Jondo.Unity.World.Content;
using Xunit;

namespace Jondo.Unity.Tests.Content
{
    public sealed class DialogueStudioFeatureTests
    {
        [Fact]
        public void A_map_copy_keeps_the_source_tree_and_changes_only_its_scope()
        {
            var source = new NpcDialogue
            {
                NpcId = 42,
                MapId = 100,
                Opening = 10,
                Why = "authored reason",
                ByHand = true,
                SourceNote = "capture",
                Lines = new[]
                {
                    new DialogueLine
                    {
                        Message = 10,
                        NamesTheCharacter = true,
                        Choices = new[] { new DialogueChoice { Reply = 20, Next = 11, Quest = 7 } },
                    },
                    new DialogueLine { Message = 11 },
                },
            };

            var copy = DialogueDraft.From(source).CopyToMap(200).Freeze();

            Assert.Equal(200L, copy.MapId);
            Assert.Equal(source.NpcId, copy.NpcId);
            Assert.Equal(source.Opening, copy.Opening);
            Assert.Equal(source.Why, copy.Why);
            Assert.Equal(source.ByHand, copy.ByHand);
            Assert.Equal(source.SourceNote, copy.SourceNote);
            Assert.Equal(source.Lines[0].NamesTheCharacter, copy.Lines[0].NamesTheCharacter);
            Assert.Equal(source.Lines[0].Choices[0].Quest, copy.Lines[0].Choices[0].Quest);
            Assert.Equal(source.Lines[0].Choices[0].Next, copy.Lines[0].Choices[0].Next);

            var fresh = new DialogueDraft { NpcId = 42, MapId = 300, Opening = 10 };
            fresh.Lines[10] = new List<DraftChoice>();
            Assert.Equal(300L, fresh.Freeze().MapId);
        }

        [Fact]
        public void Reply_parameter_edits_use_current_model_fields_and_preserve_unmodeled_data()
        {
            using var extension = JsonDocument.Parse("\"keep-me\"");
            var original = new DialogueChoice
            {
                Reply = 20,
                Next = 30,
                Criterion = "Qa=7",
                Parameters = new long[] { 1, 2 },
                ParameterArgs = new IReadOnlyList<long>[] { new long[] { 9 } },
                ReturnsHome = false,
                ExtensionFields = new Dictionary<string, JsonElement>
                {
                    ["custom"] = extension.RootElement.Clone(),
                },
            };

            var values = DialogueChoiceParameters.Fields()
                .ToDictionary(field => field.Name, field => DialogueChoiceParameters.Format(field, original));
            values[nameof(DialogueChoice.Criterion)] = "Qa=8";
            values[nameof(DialogueChoice.Parameters)] = "[3, 5, 8]";
            values[nameof(DialogueChoice.ParameterArgs)] = "[[10, 11]]";
            values[nameof(DialogueChoice.ReturnsHome)] = "true";

            var edited = DialogueChoiceParameters.Apply(original, field => values[field.Name]);

            Assert.Equal(original.Reply, edited.Reply);
            Assert.Equal(original.Next, edited.Next);
            Assert.Equal("Qa=8", edited.Criterion);
            Assert.Equal(new long[] { 3, 5, 8 }, edited.Parameters);
            Assert.Equal(new long[] { 10, 11 }, edited.ParameterArgs[0]);
            Assert.True(edited.ReturnsHome);
            Assert.Equal("keep-me", edited.ExtensionFields["custom"].GetString());
        }

        [Fact]
        public void Invalid_reply_parameter_json_is_rejected_with_the_field_name()
        {
            var choice = new DialogueChoice();

            var error = Assert.Throws<FormatException>(() =>
                DialogueChoiceParameters.Apply(choice, field =>
                    field.Name == nameof(DialogueChoice.Parameters) ? "[invalid" :
                    DialogueChoiceParameters.Format(field, choice)));

            Assert.Contains(nameof(DialogueChoice.Parameters), error.Message);
        }

        [Fact]
        public void Reply_search_and_exports_keep_text_and_escape_csv()
        {
            var replies = new[]
            {
                new NpcReplyText { NpcId = 1, NpcName = "NPC one", ReplyId = 12, ReplyText = "A \"quoted\" reply" },
                new NpcReplyText { NpcId = 2, NpcName = "NPC two", ReplyId = 12, ReplyText = "A \"quoted\" reply" },
                new NpcReplyText { NpcId = 3, NpcName = "NPC three", ReplyId = 34, ReplyText = "Other words" },
            };

            var matching = ReplySearchExport.Search(replies, "quoted");

            Assert.Equal(2, matching.Count);
            Assert.Equal(12L, matching[0].ReplyId);
            Assert.Contains("\"A \"\"quoted\"\" reply\"", ReplySearchExport.Csv(matching));
            using var json = JsonDocument.Parse(ReplySearchExport.Json(matching));
            Assert.Equal(2, json.RootElement.GetArrayLength());
            Assert.Equal(1, json.RootElement[0].GetProperty("NpcId").GetInt32());
            Assert.Equal("NPC one", json.RootElement[0].GetProperty("NpcName").GetString());
            Assert.Equal(12L, json.RootElement[0].GetProperty("ReplyId").GetInt64());
            Assert.Equal("A \"quoted\" reply", json.RootElement[0].GetProperty("ReplyText").GetString());
        }

        [Theory]
        [InlineData(nameof(DialogueChoice.Parameters), "null")]
        [InlineData(nameof(DialogueChoice.Parameters), "[null]")]
        [InlineData(nameof(DialogueChoice.ParameterArgs), "[null]")]
        [InlineData(nameof(DialogueChoice.ParameterArgs), "[[null]]")]
        public void Null_parameter_arrays_or_elements_are_rejected(string name, string input)
        {
            var choice = new DialogueChoice();
            Assert.Throws<FormatException>(() => DialogueChoiceParameters.Apply(choice, field =>
                field.Name == name ? input : DialogueChoiceParameters.Format(field, choice)));
        }
    }
}
